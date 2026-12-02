using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace DalamudActCompat.Infrastructure.Cloud;

internal sealed record CloudApiUser(string Id, string Username, bool IsAdmin = false, int SponsorTier = 0);

internal sealed record CloudAuthenticationResponse(
    string Token,
    string TokenType,
    DateTimeOffset ExpiresAt,
    CloudApiUser User,
    CloudKeyEnvelope? KeyEnvelope,
    bool WasBanRevoked = false);

internal sealed record CloudBackupVersion(
    string Id,
    DateTimeOffset CreatedAt,
    long SizeBytes,
    string Sha256,
    string? ContentId = null,
    // Game region the version was uploaded from (see CloudBackupRegions); null for versions
    // stored before the server recorded it.
    string? GameRegion = null);

internal sealed record CloudAccessStatus(
    bool Banned,
    bool SessionActive,
    bool WasBanRevoked,
    string? BanType,
    DateTimeOffset? BannedAt,
    DateTimeOffset? BanExpiresAt,
    string? BanReason);

internal sealed record RecoveryVerifierResponse(bool RecoveryEnabled);

internal sealed record CloudInvitation(
    string Id,
    string CodeHint,
    string Name,
    string? InviteeContact,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? UsedAt);

internal sealed record CloudInvitationSummary(
    int Quota,
    int Used,
    int Remaining,
    IReadOnlyList<CloudInvitation> Invitations,
    bool IsAdmin = false,
    string? AdminGrantId = null,
    bool AdminNoticePending = false,
    int? QuotaUsed = null,
    CloudSponsorStatus? Sponsor = null)
{
    public CloudAdministratorStatus Administrator => new(IsAdmin, AdminGrantId, AdminNoticePending);
    public bool CanGenerate => IsAdmin || Remaining > 0;
}

internal sealed record CloudAdministratorStatus(
    bool IsAdmin = false,
    string? AdminGrantId = null,
    bool AdminNoticePending = false);

internal sealed record CloudSponsorStatus(int Tier = 0, string? SponsorGrantId = null, bool SponsorNoticePending = false);
internal sealed record CloudAccountStatus(CloudAdministratorStatus? Administrator = null, CloudSponsorStatus? Sponsor = null,
    CloudRecoveryStatus? Recovery = null, CloudApiUser? User = null, CloudSkinUnlockStatus? Skins = null);
internal sealed record CloudSkinUnlockStatus(bool Ultimate = false, DateTimeOffset? UltimateUnlockedAt = null);
internal sealed record CloudRecoveryStatus(bool Available = false, bool Protected = false, bool DiscordBound = false,
    int BindingLimit = 3, int BoundAccounts = 0, bool DiscordAvailable = false);
internal sealed record CloudDiscordLinkCode(string Code, DateTimeOffset ExpiresAt);

internal sealed record CloudCreatedInvitation(
    string Id,
    string ActivationKey,
    string CodeHint,
    string Name,
    string InviteeContact,
    string Status,
    DateTimeOffset CreatedAt);

// A device the account is signed in on, as the device-limit prompt shows it. Id is an opaque
// handle the server derives from its device record; Name is that PC's computer name (null
// for devices signed in by builds that did not report one).
internal sealed record CloudSignedInDevice(string Id, string? Name, DateTimeOffset SignedInAt, DateTimeOffset? FirstSeenAt);

internal sealed record CloudDeviceLimit(int Limit, IReadOnlyList<CloudSignedInDevice> Devices);

internal sealed class CloudApiException(
    HttpStatusCode statusCode,
    string code,
    string message,
    string? banType = null,
    DateTimeOffset? bannedAt = null,
    DateTimeOffset? banExpiresAt = null,
    string? banReason = null,
    long? nextSendSequence = null,
    int? retryAfterSeconds = null,
    CloudDeviceLimit? deviceLimit = null) : Exception(message)
{
    public CloudDeviceLimit? DeviceLimit { get; } = deviceLimit;

    public HttpStatusCode StatusCode { get; } = statusCode;

    public string Code { get; } = code;

    public string? BanType { get; } = banType;

    public DateTimeOffset? BannedAt { get; } = bannedAt;

    public DateTimeOffset? BanExpiresAt { get; } = banExpiresAt;

    public string? BanReason { get; } = banReason;

    public long? NextSendSequence { get; } = nextSendSequence;

    public int? RetryAfterSeconds { get; } = retryAfterSeconds;

    public CloudBanNotice? ToBanNotice()
        => Code is "account_banned" or "device_banned" &&
           !string.IsNullOrWhiteSpace(BanType) &&
           BannedAt is { } effectiveBannedAt
            ? new CloudBanNotice(
                Code,
                BanType,
                effectiveBannedAt,
                BanExpiresAt,
                BanReason)
            : null;
}

internal sealed partial class CloudApiClient : IDisposable
{
    internal static readonly Uri DefaultBaseAddress =
        new("https://admin.localhost2019.com/");
    private const long MaximumBackupBytes = 65L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient httpClient;
    private readonly bool ownsClient;

    public CloudApiClient()
        : this(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = DefaultBaseAddress }, ownsClient: true)
    {
    }

    internal CloudApiClient(HttpClient httpClient, bool ownsClient = false)
    {
        this.httpClient = httpClient;
        this.ownsClient = ownsClient;
        this.httpClient.Timeout = TimeSpan.FromSeconds(90);
    }

    public Task<CloudAuthenticationResponse> RegisterAsync(
        string username,
        string password,
        string activationKey,
        string deviceId,
        CloudKeyEnvelope keyEnvelope,
        string recoveryVerifier,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudAuthenticationResponse>(
            HttpMethod.Post,
            "api/v1/auth/register",
            new
            {
                username,
                password,
                activationKey,
                deviceId,
                deviceName = CloudMachineIdentity.GetDeviceName(),
                keyEnvelope,
                recoveryVerifier,
            },
            null,
            cancellationToken);

    // signOutDevices / signOutAllDevices answer a device_limit error (see CloudDeviceLimit);
    // the server checks the password again before ending those sessions.
    public Task<CloudAuthenticationResponse> LoginAsync(
        string username,
        string password,
        string deviceId,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? signOutDevices = null,
        bool signOutAllDevices = false)
        => SendJsonAsync<CloudAuthenticationResponse>(
            HttpMethod.Post,
            "api/v1/auth/login",
            new
            {
                username,
                password,
                deviceId,
                deviceName = CloudMachineIdentity.GetDeviceName(),
                signOutDevices = signOutDevices ?? [],
                signOutAllDevices,
            },
            null,
            cancellationToken);

    public Task<CloudAuthenticationResponse> ResetPasswordAsync(
        string username,
        string resetCode,
        string newPassword,
        string deviceId,
        CloudKeyEnvelope? keyEnvelope,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudAuthenticationResponse>(
            HttpMethod.Post,
            "api/v1/auth/reset-password",
            new { username, resetCode, newPassword, deviceId, deviceName = CloudMachineIdentity.GetDeviceName(), keyEnvelope, recoverCloudKey = keyEnvelope is null },
            null,
            cancellationToken);

    public Task<CloudRecoveryStatus> ProtectRecoveryKeyAsync(string token, string recoveryKey, CancellationToken cancellationToken)
        => SendJsonAsync<CloudRecoveryStatus>(HttpMethod.Put, "api/v1/auth/recovery-protection",
            new { recoveryKey }, token, cancellationToken);

    public Task<CloudDiscordLinkCode> CreateDiscordLinkCodeAsync(string token, string recoveryVerifier, CancellationToken cancellationToken)
        => SendJsonAsync<CloudDiscordLinkCode>(HttpMethod.Post, "api/v1/auth/discord/link-code",
            new { recoveryVerifier }, token, cancellationToken);

    public Task<CloudAuthenticationResponse> ResetPasswordWithRecoveryAsync(
        string username,
        string recoveryVerifier,
        string newPassword,
        string deviceId,
        CloudKeyEnvelope keyEnvelope,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudAuthenticationResponse>(
            HttpMethod.Post,
            "api/v1/auth/reset-password-with-recovery",
            new { username, recoveryVerifier, newPassword, deviceId, deviceName = CloudMachineIdentity.GetDeviceName(), keyEnvelope },
            null,
            cancellationToken);

    public async Task ValidateSessionAsync(string token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/v1/auth/me", token);
        using var response = await httpClient.SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CloudAdministratorStatus> GetAdministratorStatusAsync(string token, CancellationToken cancellationToken)
    {
        var response = await SendJsonAsync<SessionAdministratorResponse>(
            HttpMethod.Get, "api/v1/auth/me", null, token, cancellationToken).ConfigureAwait(false);
        // Older servers have no role field; absence must never grant permission.
        return response.Administrator ?? new();
    }

    private sealed record SessionAdministratorResponse(CloudAdministratorStatus? Administrator = null);

    public Task<CloudSponsorStatus> AcknowledgeSponsorAsync(string token, string grantId, CancellationToken cancellationToken)
        => SendJsonAsync<CloudSponsorStatus>(HttpMethod.Post,
            "api/v1/auth/sponsor-notice/ack", new { sponsorGrantId = grantId }, token, cancellationToken);

    public Task<CloudFeedbackReceipt> SubmitFeedbackAsync(string token, CloudFeedbackRequest request, CancellationToken cancellationToken)
        => SendJsonAsync<CloudFeedbackReceipt>(HttpMethod.Post, "api/v1/feedback", request, token, cancellationToken);

    public async Task<IReadOnlyList<CloudFeedbackItem>> ListFeedbackAsync(string token, CancellationToken cancellationToken)
        => (await SendJsonAsync<CloudFeedbackList>(HttpMethod.Get, "api/v1/feedback", null, token, cancellationToken).ConfigureAwait(false)).Items ?? [];

    public Task<CloudAccountStatus> GetAccountStatusAsync(string token, CancellationToken cancellationToken)
        => SendJsonAsync<CloudAccountStatus>(HttpMethod.Get, "api/v1/auth/me", null, token, cancellationToken);

    public Task<CloudSkinUnlockStatus> UnlockUltimateSkinsAsync(string token, uint instanceContentId, CancellationToken cancellationToken)
        => SendJsonAsync<CloudSkinUnlockStatus>(HttpMethod.Put, "api/v1/auth/skins/ultimate",
            new { instanceContentId }, token, cancellationToken);

    public Task<CloudAdministratorStatus> AcknowledgeAdministratorAsync(
        string token, string adminGrantId, CancellationToken cancellationToken)
        => SendJsonAsync<CloudAdministratorStatus>(HttpMethod.Post,
            "api/v1/auth/administrator-notice/ack", new { adminGrantId }, token, cancellationToken);

    public async Task ValidateSharedSessionAsync(string token, string username, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/v1/auth/me", token);
        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        // Shared metadata is never authority for the account represented by a token.
        if (!document.RootElement.TryGetProperty("user", out var user) ||
            !user.TryGetProperty("username", out var name) || name.GetString() != username)
            throw new CloudApiException(HttpStatusCode.Unauthorized, "account_mismatch", "共用账号与服务器不一致，请重新登录。");
    }

    public Task<CloudAccessStatus> GetAccessStatusAsync(
        string token,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudAccessStatus>(
            HttpMethod.Get,
            "api/v1/auth/access-status",
            null,
            token,
            cancellationToken);

    public Task UpdateKeyEnvelopeAsync(
        string token,
        CloudKeyEnvelope keyEnvelope,
        CancellationToken cancellationToken)
        => SendJsonAsync<KeyEnvelopeResponse>(
            HttpMethod.Put,
            "api/v1/auth/key-envelope",
            new { keyEnvelope },
            token,
            cancellationToken);

    public Task UpdateRecoveryVerifierAsync(
        string token,
        string recoveryVerifier,
        CancellationToken cancellationToken)
        => SendJsonAsync<RecoveryVerifierResponse>(
            HttpMethod.Put,
            "api/v1/auth/recovery-verifier",
            new { recoveryVerifier },
            token,
            cancellationToken);

    public async Task ListenForBanEventsAsync(
        string token,
        Func<CloudBanNotice, Task> onBan,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/v1/auth/events", token);
        using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        string? eventName = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                return;
            }
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventName = line[7..];
                continue;
            }
            if (eventName == "ban" && line.StartsWith("data: ", StringComparison.Ordinal))
            {
                var notice = JsonSerializer.Deserialize<CloudBanNotice>(line[6..], JsonOptions)
                             ?? throw new InvalidDataException(
                                 "Cloud service returned an empty ban event.");
                await onBan(notice).ConfigureAwait(false);
                return;
            }
            if (line.Length == 0)
            {
                eventName = null;
            }
        }
    }

    public async Task LogoutAsync(string token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, "api/v1/auth/logout", token);
        using var response = await httpClient.SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CloudBackupVersion>> ListBackupsAsync(
        string token,
        CancellationToken cancellationToken)
    {
        var response = await SendJsonAsync<BackupListResponse>(
                HttpMethod.Get,
                "api/v1/backups",
                null,
                token,
                cancellationToken)
            .ConfigureAwait(false);
        return response.Backups;
    }

    public Task<CloudInvitationSummary> ListInvitationsAsync(
        string token,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudInvitationSummary>(
            HttpMethod.Get,
            "api/v1/invitations",
            null,
            token,
            cancellationToken);

    public Task<CloudCreatedInvitation> CreateInvitationAsync(
        string token,
        string inviteeContact,
        CancellationToken cancellationToken)
        => SendJsonAsync<CloudCreatedInvitation>(
            HttpMethod.Post,
            "api/v1/invitations",
            new { inviteeContact },
            token,
            cancellationToken);

    public async Task<CloudBackupVersion> UploadBackupAsync(
        string token,
        string path,
        string contentId,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            useAsync: true);
        if (input.Length <= 0 || input.Length > MaximumBackupBytes)
        {
            throw new InvalidDataException("Encrypted cloud backup has an invalid size.");
        }
        using var content = new StreamContent(input);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Headers.ContentLength = input.Length;
        using var request = CreateRequest(HttpMethod.Post, "api/v1/backups", token);
        request.Headers.Add("X-DACT-Content-Id", contentId);
        request.Content = content;
        using var response = await httpClient.SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync<CloudBackupVersion>(response, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DownloadBackupAsync(
        string token,
        CloudBackupVersion backup,
        string destination,
        CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(destination);
        var temporary = $"{target}.tmp-{Guid.NewGuid():N}";
        using var request = CreateRequest(
            HttpMethod.Get,
            $"api/v1/backups/{Uri.EscapeDataString(backup.Id)}",
            token);
        using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var declaredLength = response.Content.Headers.ContentLength;
        if (declaredLength is <= 0 or > MaximumBackupBytes ||
            declaredLength != backup.SizeBytes)
        {
            throw new InvalidDataException("Cloud backup length does not match its metadata.");
        }
        var expectedHash = response.Headers.TryGetValues("X-Content-SHA256", out var values)
            ? values.SingleOrDefault()
            : null;
        if (string.IsNullOrWhiteSpace(expectedHash) ||
            !expectedHash.Equals(backup.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cloud backup hash header does not match its metadata.");
        }

        Directory.CreateDirectory(
            Path.GetDirectoryName(target)
            ?? throw new InvalidOperationException("Download path has no parent directory."));
        long total = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken)
                             .ConfigureAwait(false))
            await using (var output = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaximumBackupBytes)
                    {
                        throw new InvalidDataException("Cloud backup exceeds the client size limit.");
                    }
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                        .ConfigureAwait(false);
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            var actualHash = Convert.ToHexString(hash.GetHashAndReset());
            if (total != backup.SizeBytes ||
                !actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Downloaded cloud backup failed integrity checking.");
            }
            File.Move(temporary, target);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    public void Dispose()
    {
        if (ownsClient)
        {
            httpClient.Dispose();
        }
    }

    private async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string relativeUri,
        object? body,
        string? token,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(method, relativeUri, token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }
        using var response = await httpClient.SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string relativeUri,
        string? token)
    {
        var request = new HttpRequestMessage(method, relativeUri);
        // Use the loaded plugin assembly so support sees the installed client,
        // including downgrades, rather than a separately maintained version string.
        if (typeof(CloudApiClient).Assembly.GetName().Version is { } version)
            request.Headers.Add("X-DACT-Version", version.ToString(4));
        // Sent on every request, like the version: the server files uploaded backups under
        // this region and shows it to support. It is not a credential and grants nothing.
        if (CloudBackupRegions.Current is { } region)
            request.Headers.Add("X-DACT-Region", region);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return request;
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        try
        {
            var error = await ReadJsonAsync<ApiError>(response, cancellationToken)
                .ConfigureAwait(false);
            throw new CloudApiException(
                response.StatusCode,
                error.Error,
                error.Message,
                error.BanType,
                error.BannedAt,
                error.BanExpiresAt,
                error.BanReason,
                error.NextSendSequence,
                error.RetryAfterSeconds,
                error.Error == "device_limit" && error.Devices is { } devices
                    ? new CloudDeviceLimit(error.DeviceLimit ?? devices.Count, devices)
                    : null);
        }
        catch (CloudApiException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Cancellation during error-body IO still belongs to the caller's lifetime.
            throw;
        }
        catch
        {
            throw new CloudApiException(
                response.StatusCode,
                "http_error",
                $"云服务请求失败（HTTP {(int)response.StatusCode}）。");
        }
    }

    private static async Task<T> ReadJsonAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
        => await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
               .ConfigureAwait(false)
           ?? throw new InvalidDataException("Cloud service returned an empty JSON response.");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // A failed temporary cleanup must not replace the integrity error.
        }
    }

    private sealed record BackupListResponse(IReadOnlyList<CloudBackupVersion> Backups);

    private sealed record KeyEnvelopeResponse(CloudKeyEnvelope KeyEnvelope);

    private sealed record ApiError(
        string Error,
        string Message,
        string? BanType,
        DateTimeOffset? BannedAt,
        DateTimeOffset? BanExpiresAt,
        string? BanReason,
        long? NextSendSequence,
        int? RetryAfterSeconds,
        int? DeviceLimit = null,
        IReadOnlyList<CloudSignedInDevice>? Devices = null);
}
