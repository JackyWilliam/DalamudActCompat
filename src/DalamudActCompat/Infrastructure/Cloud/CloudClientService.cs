using System.Security.Cryptography;
using Raynording.Accounts;
using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.Infrastructure.Cloud;

internal sealed record CloudClientSnapshot(
    bool IsSignedIn,
    bool IsBusy,
    string? Username,
    DateTimeOffset? SessionExpiresAt,
    IReadOnlyList<CloudBackupVersion> Backups,
    string StatusMessage,
    bool StatusIsError,
    string? RecoveryKeyToSave,
    PortableConfigurationBackupPreview? RestorePreview,
    string? LastRollbackPath,
    CloudInvitationSummary? Invitations = null,
    string? InvitationKeyToShare = null,
    CloudBanNotice? ActiveBan = null,
    bool HasSavedRecoveryKey = false,
    CloudAdministratorStatus? Administrator = null,
    CloudSponsorStatus? Sponsor = null,
    CloudRecoveryStatus? Recovery = null,
    CloudDiscordLinkCode? DiscordLinkCode = null,
    string? RecoveryStatusError = null,
    string? SkinAccountId = null,
    bool UltimateSkinsUnlocked = false,
    bool UltimateSkinsConfirmed = false,
    bool UltimateSkinSyncPending = false,
    string? SkinSyncError = null,
    // Set when sign-in was refused because the account is on its device limit; the login
    // page then asks which devices to sign out (ResolveDeviceLimitAsync).
    CloudDeviceLimit? DeviceLimit = null)
{
    // A remembered login proves identity, not Discord ownership. Only a status
    // returned for this session may release the runtime and its functional UI.
    public bool CanUseDact => IsSignedIn && ActiveBan is null && Recovery?.DiscordBound == true;

    public static CloudClientSnapshot SignedOut(string message = "请登录或注册账号。")
        => new(
            false,
            false,
            null,
            null,
            Array.Empty<CloudBackupVersion>(),
            message,
            false,
            null,
            null,
            null);
}

internal sealed partial class CloudClientService : IDisposable, ICloudFriendsSession
{
    private readonly object stateLock = new();
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly CloudApiClient apiClient;
    private readonly CloudCredentialStore credentialStore;
    private readonly CloudBanStore banStore;
    private readonly CloudMachineIdentity machineIdentity;
    private readonly CloudKeyEnvelopeService envelopeService;
    private readonly PortableConfigurationBackupService backupService;
    private readonly PluginPaths paths;
    private readonly CancellationTokenSource monitorShutdown = new();
    private readonly object monitorLock = new();
    private readonly List<Task> monitorTasks = [];
    private CancellationTokenSource? sessionMonitorCancellation;
    private CloudStoredCredentials? storedAccount;
    private CloudStoredCredentials? credentials;
    private long friendsSessionGeneration;
    private CloudBanNotice? activeBan;
    private bool persistCurrentAccount;
    private CloudClientSnapshot snapshot;
    private long administratorStateVersion;

    public CloudClientService(PluginPaths paths)
        : this(
            paths,
            new CloudApiClient(),
            new CloudCredentialStore(paths.CloudCredentialFile),
            new CloudBanStore(paths.CloudBanFile),
            new CloudMachineIdentity(paths.CloudDeviceFile),
            new CloudKeyEnvelopeService(),
            new PortableConfigurationBackupService(),
            new SharedAccountStore(SharedAccountStore.PathForPlugin(paths.ConfigDirectory)))
    {
    }

    internal CloudClientService(
        PluginPaths paths,
        CloudApiClient apiClient,
        CloudCredentialStore credentialStore,
        CloudBanStore banStore,
        CloudMachineIdentity machineIdentity,
        CloudKeyEnvelopeService envelopeService,
        PortableConfigurationBackupService backupService,
        SharedAccountStore? sharedAccountStore = null)
    {
        this.paths = paths;
        skinUnlockStore = new CloudSkinUnlockStore(Path.Combine(paths.ConfigDirectory, "account-skin-unlocks"));
        this.apiClient = apiClient;
        this.credentialStore = credentialStore;
        this.banStore = banStore;
        this.machineIdentity = machineIdentity;
        this.envelopeService = envelopeService;
        this.backupService = backupService;
        this.sharedAccountStore = sharedAccountStore;
        storedAccount = TryLoadStoredAccount();
        persistCurrentAccount = storedAccount is not null;
        credentials = storedAccount is { } candidate && candidate.Token.Length > 0 &&
                      candidate.ExpiresAt > DateTimeOffset.UtcNow
            ? candidate
            : null;
        activeBan = TryLoadBan();
        // A protected token is only a candidate for auto-login. DACT must remain locked
        // until the server has validated that token and its current ban state.
        // While banned there is no startup sign-in to end a busy state, and a busy ban window
        // would keep 重新验证解封 disabled for good once the server drops the saved login.
        var validating = credentials is not null && activeBan is null;
        snapshot = CloudClientSnapshot.SignedOut(
            activeBan is not null ? FormatBanMessage(activeBan) :
            validating ? "正在验证已保存的登录状态…" : "请登录或注册账号。") with
        {
            IsBusy = validating,
            Username = credentials?.Username,
            SessionExpiresAt = credentials?.ExpiresAt,
            LastRollbackPath = FindLatestRollbackPath(),
            ActiveBan = activeBan,
            HasSavedRecoveryKey = storedAccount is not null,
        };
        monitorTasks.Add(Task.Run(() => RunBanMarkerMonitorAsync(monitorShutdown.Token)));
    }

    public event Action<CloudBanNotice>? BanReceived;

    public event Action<CloudBanNotice?>? BanLifted;

    public CloudBanNotice? ActiveBan
    {
        get
        {
            lock (stateLock)
            {
                return activeBan;
            }
        }
    }

    public CloudClientSnapshot Snapshot
    {
        get
        {
            lock (stateLock)
            {
                return snapshot;
            }
        }
    }

    private async Task InitializeLegacyAsync(CancellationToken cancellationToken)
    {
        var saved = storedAccount;
        if (saved is null || string.IsNullOrWhiteSpace(saved.Token))
        {
            return;
        }
        if (ActiveBan is not null)
        {
            await RunExclusiveAsync("正在确认封禁状态…", async token =>
            {
                var access = await apiClient.GetAccessStatusAsync(saved.Token, token)
                    .ConfigureAwait(false);
                if (access.Banned)
                {
                    ApplyBan(ToBanNotice(access));
                    return;
                }
                LiftBanAfterServerConfirmation();
                InvalidateSessionPreservingRecoveryKey(
                    "封禁已解除。请重启游戏或重载 DACT，然后重新登录。",
                    isError: false);
            }, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (credentials is null)
        {
            return;
        }
        await RunExclusiveAsync("正在验证登录状态…", async token =>
        {
            var current = RequireCredentials();
            if (current.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                ClearCredentials("登录已过期，请重新登录。", isError: false);
                return;
            }
            var recoveryVersion = NextRecoveryStatusRequest();
            var accountStatus = await apiClient.GetAccountStatusAsync(current.Token, token).ConfigureAwait(false);
            ApplyRecoveryStatus(current, accountStatus.Recovery, recoveryVersion);
            ApplySkinUnlockStatus(current, accountStatus);
            var recoveryWarning = await TryEnableRecoveryResetAsync(current, token)
                .ConfigureAwait(false);
            StartSessionMonitor(current);
            var backups = await apiClient.ListBackupsAsync(current.Token, token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(current.Token, token)
                .ConfigureAwait(false);
            LiftBanAfterServerConfirmation();
            SetSignedIn(
                current,
                backups,
                invitations,
                recoveryWarning is null
                    ? "云账号已连接。"
                    : $"云账号已连接，但{recoveryWarning}。",
                recoveryWarning is not null);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task RegisterAsync(
        string username,
        string password,
        string activationKey,
        bool rememberLogin,
        CancellationToken cancellationToken)
        => RunExclusiveAsync("正在注册账号…", async token =>
        {
            var recoveryKey = backupService.GenerateRecoveryKey();
            var envelope = envelopeService.Create(recoveryKey, password);
            var recoveryVerifier = envelopeService.CreateRecoveryVerifier(recoveryKey);
            var response = await apiClient.RegisterAsync(
                    username.Trim(),
                    password,
                    activationKey.Trim(),
                    machineIdentity.GetDeviceId(),
                    envelope,
                    recoveryVerifier,
                    token)
                .ConfigureAwait(false);
            ValidateReturnedEnvelope(response, password, recoveryKey);
            var authentication = SaveAuthentication(response, recoveryKey, rememberLogin);
            var saved = authentication.Credentials;
            LiftBanAfterServerConfirmation();
            var registrationMessage = authentication.PersistenceWarning is null
                ? "注册成功。请立即抄下恢复密钥；它只在本次注册后显示。"
                : $"注册成功，但{authentication.PersistenceWarning}。请立即抄下恢复密钥；它只在本次注册后显示。";
            // Registration is already committed remotely. Publish the recovery key before
            // the optional version-list refresh so a transient read failure cannot hide it.
            SetSignedIn(
                saved,
                Array.Empty<CloudBackupVersion>(),
                null,
                registrationMessage,
                authentication.PersistenceWarning is not null,
                recoveryKey);
            StartSessionMonitor(saved);
            var backups = await apiClient.ListBackupsAsync(saved.Token, token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(saved.Token, token)
                .ConfigureAwait(false);
            SetSignedIn(
                saved,
                backups,
                invitations,
                registrationMessage,
                authentication.PersistenceWarning is not null,
                recoveryKey);
        }, cancellationToken, authenticate: true);

    public Task LoginAsync(
        string username,
        string password,
        string suppliedRecoveryKey,
        bool rememberLogin,
        CancellationToken cancellationToken)
        => LoginCoreAsync(new PendingLogin(username, password, suppliedRecoveryKey, rememberLogin), [], false, cancellationToken);

    // The answer to the device-limit prompt: sign the chosen devices (or all others) out and
    // finish the sign-in that was refused, with the credentials typed for it.
    public Task ResolveDeviceLimitAsync(IReadOnlyList<string> deviceIds, bool signOutAll, CancellationToken cancellationToken)
    {
        var pending = Interlocked.Exchange(ref pendingLogin, null);
        if (pending is null)
        {
            UpdateSnapshot(value => value with { DeviceLimit = null, StatusMessage = "请重新登录。", StatusIsError = true });
            return Task.CompletedTask;
        }
        return LoginCoreAsync(pending, deviceIds, signOutAll, cancellationToken);
    }

    public void CancelDeviceLimit()
    {
        Interlocked.Exchange(ref pendingLogin, null);
        UpdateSnapshot(value => value with { DeviceLimit = null, StatusMessage = "已取消登录。", StatusIsError = false });
    }

    // Kept in memory only while the device-limit prompt is open, so choosing a device does not
    // ask for the password again; cleared on answer, cancel and sign-out.
    private sealed record PendingLogin(string Username, string Password, string RecoveryKey, bool RememberLogin);

    private PendingLogin? pendingLogin;

    private Task LoginCoreAsync(PendingLogin login, IReadOnlyList<string> signOutDevices, bool signOutAll, CancellationToken cancellationToken)
        => RunExclusiveAsync("正在登录…", async token =>
        {
            var (username, password, suppliedRecoveryKey, rememberLogin) = login;
            UpdateSnapshot(value => value with { DeviceLimit = null });
            CloudAuthenticationResponse response;
            try
            {
                response = await apiClient.LoginAsync(
                        username.Trim(),
                        password,
                        machineIdentity.GetDeviceId(),
                        token,
                        signOutDevices,
                        signOutAll)
                    .ConfigureAwait(false);
            }
            catch (CloudApiException limit) when (limit.DeviceLimit is { } devices)
            {
                pendingLogin = login;
                UpdateSnapshot(value => value with { DeviceLimit = devices, StatusMessage = limit.Message, StatusIsError = true });
                return;
            }
            if (response.KeyEnvelope is null)
            {
                throw new InvalidDataException("账号缺少云端加密密钥，无法安全读取备份。");
            }
            string effectiveRecoveryKey;
            try
            {
                effectiveRecoveryKey = envelopeService.Open(response.KeyEnvelope, password);
            }
            catch (CryptographicException ex)
            {
                effectiveRecoveryKey = ResolveRecoveryKey(username, suppliedRecoveryKey);
                var replacementEnvelope = envelopeService.Create(effectiveRecoveryKey, password);
                if (!string.Equals(
                        replacementEnvelope.KeyId,
                        response.KeyEnvelope.KeyId,
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "恢复密钥与该账号不匹配，无法重新封装云备份密钥。",
                        ex);
                }
                await apiClient.UpdateKeyEnvelopeAsync(
                        response.Token,
                        replacementEnvelope,
                        token)
                    .ConfigureAwait(false);
            }
            var recoveryWarning = await TryEnableRecoveryResetAsync(
                    response.Token,
                    effectiveRecoveryKey,
                    token)
                .ConfigureAwait(false);
            var authentication = SaveAuthentication(
                response,
                effectiveRecoveryKey,
                rememberLogin);
            var saved = authentication.Credentials;
            LiftBanAfterServerConfirmation(response.WasBanRevoked);
            var loginWarning = CombineWarnings(
                authentication.PersistenceWarning,
                recoveryWarning);
            var loginMessage = loginWarning is null
                ? "登录成功。请选择版本后预览或恢复。"
                : $"登录成功，但{loginWarning}。";
            SetSignedIn(
                saved,
                Array.Empty<CloudBackupVersion>(),
                null,
                loginWarning is null
                    ? "登录成功，正在读取云端版本…"
                    : loginMessage,
                loginWarning is not null);
            StartSessionMonitor(saved);
            var backups = await apiClient.ListBackupsAsync(saved.Token, token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(saved.Token, token)
                .ConfigureAwait(false);
            SetSignedIn(
                saved,
                backups,
                invitations,
                loginMessage,
                loginWarning is not null);
        }, cancellationToken, authenticate: true);

    public Task ResetPasswordAsync(
        string username,
        string resetCode,
        string newPassword,
        string recoveryKey,
        bool rememberLogin,
        CloudPasswordResetMethod method,
        CancellationToken cancellationToken)
        => RunExclusiveAsync("正在重置密码…", async token =>
        {
            // A bot/support code authorizes recovery of the protected original key.
            // Only the legacy key flow requires a locally available key up front.
            var effectiveRecoveryKey = method == CloudPasswordResetMethod.RecoveryKey ||
                                       !string.IsNullOrWhiteSpace(recoveryKey) || HasRecoveryKeyFor(username)
                ? ResolveRecoveryKey(username, recoveryKey) : null;
            var envelope = effectiveRecoveryKey is null ? null : envelopeService.Create(effectiveRecoveryKey, newPassword);
            var deviceId = machineIdentity.GetDeviceId();
            var response = method == CloudPasswordResetMethod.RecoveryKey
                ? await apiClient.ResetPasswordWithRecoveryAsync(
                        username.Trim(),
                        envelopeService.CreateRecoveryVerifier(effectiveRecoveryKey!),
                        newPassword,
                        deviceId,
                        envelope!,
                        token)
                    .ConfigureAwait(false)
                : await apiClient.ResetPasswordAsync(
                        username.Trim(),
                        resetCode.Trim(),
                        newPassword,
                        deviceId,
                        envelope,
                        token)
                    .ConfigureAwait(false);
            if (effectiveRecoveryKey is null)
                effectiveRecoveryKey = envelopeService.Open(response.KeyEnvelope ??
                    throw new InvalidOperationException("服务器未返回原有云备份的恢复凭据，无法完成登录。"), newPassword);
            ValidateReturnedEnvelope(response, newPassword, effectiveRecoveryKey);
            var authentication = SaveAuthentication(
                response,
                effectiveRecoveryKey,
                rememberLogin);
            var saved = authentication.Credentials;
            LiftBanAfterServerConfirmation();
            var resetMessage = authentication.PersistenceWarning is null
                ? "密码已重置，其他设备的旧登录已失效。"
                : $"密码已重置，但{authentication.PersistenceWarning}。";
            SetSignedIn(
                saved,
                Array.Empty<CloudBackupVersion>(),
                null,
                authentication.PersistenceWarning is null
                    ? "密码已重置，正在读取云端版本…"
                    : resetMessage,
                authentication.PersistenceWarning is not null);
            StartSessionMonitor(saved);
            var backups = await apiClient.ListBackupsAsync(saved.Token, token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(saved.Token, token)
                .ConfigureAwait(false);
            SetSignedIn(
                saved,
                backups,
                invitations,
                resetMessage,
                authentication.PersistenceWarning is not null);
        }, cancellationToken, authenticate: true);

    public Task LogoutAsync(CancellationToken cancellationToken)
        => RunExclusiveAsync("正在退出登录…", async token =>
        {
            pendingLogin = null;
            var current = credentials;
            Exception? localCleanupFailure = null;
            try
            {
                // Revoke local access before the network request so a slow or unavailable
                // server cannot leave DACT usable after the user pressed Sign out.
                ClearCredentials("已退出登录。", isError: false);
            }
            catch (Exception ex)
            {
                localCleanupFailure = ex;
            }
            if (current is not null)
            {
                try
                {
                    await apiClient.LogoutAsync(current.Token, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (localCleanupFailure is not null)
                {
                    throw new AggregateException(localCleanupFailure, ex);
                }
            }
            if (localCleanupFailure is not null)
            {
                throw localCleanupFailure;
            }
        }, cancellationToken);

    // Feedback does not change the sync state, so it runs outside the exclusive cloud operations.
    public Task<CloudFeedbackReceipt> SubmitFeedbackAsync(CloudFeedbackRequest request, CancellationToken cancellationToken)
        => apiClient.SubmitFeedbackAsync(RequireCredentials().Token, request, cancellationToken);

    public Task<IReadOnlyList<CloudFeedbackItem>> ListFeedbackAsync(CancellationToken cancellationToken)
        => apiClient.ListFeedbackAsync(RequireCredentials().Token, cancellationToken);

    public Task RefreshBackupsAsync(CancellationToken cancellationToken)
        => RunExclusiveAsync("正在刷新云端版本…", async token =>
        {
            var current = RequireCredentials();
            var backups = await apiClient.ListBackupsAsync(current.Token, token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(current.Token, token)
                .ConfigureAwait(false);
            SetSignedIn(
                current,
                backups,
                invitations,
                $"已刷新，共 {backups.Count} 个云端版本。",
                false);
        }, cancellationToken);

    public Task CreateInvitationAsync(
        string inviteeContact,
        CancellationToken cancellationToken)
        => RunExclusiveAsync("正在生成好友激活码…", async token =>
        {
            var current = RequireCredentials();
            var created = await apiClient.CreateInvitationAsync(
                    current.Token,
                    inviteeContact,
                    token)
                .ConfigureAwait(false);
            var invitations = await apiClient.ListInvitationsAsync(current.Token, token)
                .ConfigureAwait(false);
            SetSignedIn(
                current,
                Snapshot.Backups,
                invitations,
                "好友激活码已生成；完整激活码只显示这一次。",
                false,
                invitationKeyToShare: created.ActivationKey);
        }, cancellationToken);

    public Task AcknowledgeAdministratorAsync(string username, string grantId, CancellationToken cancellationToken)
        => RunExclusiveAsync("正在确认管理员通知…", async token =>
        {
            var current = RequireCredentials();
            // A confirmation belongs to the displayed account and grant, even if
            // shared login changed while the UI callback was waiting for the gate.
            if (current.Username != username || Snapshot.Administrator?.AdminGrantId != grantId) return;
            var status = await apiClient.AcknowledgeAdministratorAsync(current.Token, grantId, token).ConfigureAwait(false);
            ApplyAdministratorStatus(current, status);
            if (IsCurrentSession(current))
                UpdateSnapshot(value => value with { StatusMessage = "管理员通知已确认。", StatusIsError = false });
        }, cancellationToken);

    public Task AcknowledgeSponsorAsync(string username, string grantId, CancellationToken cancellationToken)
        => RunExclusiveAsync("正在确认赞助者通知…", async token =>
        {
            var current = RequireCredentials();
            if (current.Username != username || Snapshot.Sponsor?.SponsorGrantId != grantId) return;
            var status = await apiClient.AcknowledgeSponsorAsync(current.Token, grantId, token).ConfigureAwait(false);
            // Apply under the same session/version guard as administrator notices,
            // so a late heartbeat cannot bring back an acknowledged celebration.
            ApplyAccountStatus(current, null, null, status);
            if (IsCurrentSession(current))
                UpdateSnapshot(value => value with { StatusMessage = "赞助者通知已确认。", StatusIsError = false });
        }, cancellationToken);

    private void ApplyAdministratorStatus(CloudStoredCredentials current, CloudAdministratorStatus status, long? expectedVersion = null)
        => ApplyAccountStatus(current, status, expectedVersion, null);

    private void ApplyAccountStatus(CloudStoredCredentials current, CloudAdministratorStatus? status, long? expectedVersion, CloudSponsorStatus? sponsor)
    {
        if (sharedAccountStore is not null && sharedAccountStore.Read().Revision != sharedRevision) return;
        lock (stateLock)
        {
            if (credentials?.Token != current.Token || !snapshot.IsSignedIn || activeBan is not null) return;
            if (expectedVersion is { } version && version != administratorStateVersion) return;
            status ??= snapshot.Administrator ?? new();
            administratorStateVersion++;
            snapshot = snapshot with { Administrator = status, Sponsor = sponsor ?? snapshot.Sponsor,
                Invitations = snapshot.Invitations is { } invitations ? invitations with
                {
                    IsAdmin = status.IsAdmin, AdminGrantId = status.AdminGrantId,
                    AdminNoticePending = status.AdminNoticePending,
                    Sponsor = sponsor ?? invitations.Sponsor,
                } : null };
        }
    }

    public Task<bool> UploadAsync(
        string pluginConfigurationDirectory,
        CancellationToken cancellationToken)
        => UploadCoreAsync(
            pluginConfigurationDirectory,
            skipIfUnchanged: false,
            "正在加密并上传配置…",
            cancellationToken);

    public Task<bool> AutoUploadIfChangedAsync(
        string pluginConfigurationDirectory,
        CancellationToken cancellationToken)
        => UploadCoreAsync(
            pluginConfigurationDirectory,
            skipIfUnchanged: true,
            "正在自动同步配置…",
            cancellationToken);

    public bool IsPortableConfigurationPath(string path)
        => backupService.IsIncludedPath(paths.ConfigDirectory, path);

    private Task<bool> UploadCoreAsync(
        string pluginConfigurationDirectory,
        bool skipIfUnchanged,
        string busyMessage,
        CancellationToken cancellationToken)
        => RunExclusiveWithResultAsync(busyMessage, async token =>
        {
            var current = RequireCredentials();
            var temporary = CreateTemporaryCloudPath();
            try
            {
                var exported = await backupService.ExportEncryptedAsync(
                        pluginConfigurationDirectory,
                        temporary,
                        current.RecoveryKey,
                        token)
                    .ConfigureAwait(false);
                var currentBackups = Snapshot.Backups;
                if (exported.IsDefaultConfiguration)
                {
                    // A fresh/reset installation must not displace the account's
                    // latest usable backup, including on a manual upload click.
                    SetSignedIn(current, currentBackups, Snapshot.Invitations,
                        "当前是默认配置，已跳过云同步；云端备份保持不变。", false);
                    return false;
                }
                // Compare with this region's own latest version: the newest version overall
                // may be the other region's, and it must neither hide a change made here
                // nor be re-uploaded every time the player switches clients.
                if (skipIfUnchanged &&
                    CloudBackupRegions.HasUnchangedVersion(
                        currentBackups,
                        CloudBackupRegions.Current,
                        exported.ContentId))
                {
                    SetSignedIn(
                        current,
                        currentBackups,
                        Snapshot.Invitations,
                        "自动同步检查完成：配置没有变化。",
                        false);
                    return false;
                }
                var uploaded = await apiClient.UploadBackupAsync(
                        current.Token,
                        temporary,
                        exported.ContentId,
                        token)
                    .ConfigureAwait(false);
                var backups = await apiClient.ListBackupsAsync(current.Token, token)
                    .ConfigureAwait(false);
                SetSignedIn(
                    current,
                    backups,
                    Snapshot.Invitations,
                    $"上传完成：{uploaded.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}。",
                    false);
                return true;
            }
            finally
            {
                TryDelete(temporary);
            }
        }, cancellationToken);

    public Task PreviewRestoreAsync(string backupId, CancellationToken cancellationToken)
        => RunExclusiveAsync("正在下载并检查恢复内容…", async token =>
        {
            var current = RequireCredentials();
            var backup = RequireBackup(backupId);
            var temporary = CreateTemporaryCloudPath();
            try
            {
                await apiClient.DownloadBackupAsync(current.Token, backup, temporary, token)
                    .ConfigureAwait(false);
                var preview = await backupService.PreviewRestoreAsync(
                        temporary,
                        paths.ConfigDirectory,
                        current.RecoveryKey,
                        token)
                    .ConfigureAwait(false);
                UpdateSnapshot(value => value with
                {
                    IsBusy = true,
                    RestorePreview = preview,
                    StatusMessage = "预览完成；确认后才会覆盖本机配置。",
                    StatusIsError = false,
                });
            }
            finally
            {
                TryDelete(temporary);
            }
        }, cancellationToken);

    public Task<bool> RestoreAsync(string backupId, CancellationToken cancellationToken)
        => RunExclusiveWithResultAsync("正在恢复配置…", async token =>
        {
            var current = RequireCredentials();
            var backup = RequireBackup(backupId);
            var download = CreateTemporaryCloudPath();
            var rollback = CreateRollbackPath("before-cloud-restore");
            try
            {
                await apiClient.DownloadBackupAsync(current.Token, backup, download, token)
                    .ConfigureAwait(false);
                var result = await backupService.RestoreEncryptedAsync(
                        download,
                        paths.ConfigDirectory,
                        rollback,
                        current.RecoveryKey,
                        token)
                    .ConfigureAwait(false);
                UpdateSnapshot(value => value with
                {
                    IsBusy = true,
                    RestorePreview = null,
                    LastRollbackPath = result.RollbackArchivePath,
                    StatusMessage = "恢复完成。请重载 DACT，使全部配置安全生效。",
                    StatusIsError = false,
                });
                return true;
            }
            finally
            {
                TryDelete(download);
            }
        }, cancellationToken);

    public Task<bool> RollbackAsync(CancellationToken cancellationToken)
        => RunExclusiveWithResultAsync("正在回滚上次恢复…", async token =>
        {
            var current = RequireCredentials();
            var source = Snapshot.LastRollbackPath ?? FindLatestRollbackPath();
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            {
                throw new FileNotFoundException("没有可用的本地恢复快照。", source);
            }
            var rollbackOfRollback = CreateRollbackPath("before-manual-rollback");
            var result = await backupService.RestoreEncryptedAsync(
                    source,
                    paths.ConfigDirectory,
                    rollbackOfRollback,
                    current.RecoveryKey,
                    token)
                .ConfigureAwait(false);
            UpdateSnapshot(value => value with
            {
                IsBusy = true,
                RestorePreview = null,
                LastRollbackPath = result.RollbackArchivePath,
                StatusMessage = "已回滚。请重载 DACT，使全部配置安全生效。",
                StatusIsError = false,
            });
            return true;
        }, cancellationToken);

    public void ReportExternalFailure(Exception exception)
        => SetFailure(exception.GetBaseException().Message, true);

    public void Dispose()
    {
        monitorShutdown.Cancel();
        CancelSessionMonitor();
        Task[] tasks;
        lock (monitorLock)
        {
            tasks = monitorTasks.ToArray();
        }
        try
        {
            Task.WhenAll(tasks).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        sessionMonitorCancellation?.Dispose();
        monitorShutdown.Dispose();
        operationGate.Dispose();
        skinSyncGate.Dispose();
        apiClient.Dispose();
    }

    private async Task RunExclusiveAsync(
        string operationMessage,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken,
        bool authenticate = false)
    {
        if (!await TryBeginOperationAsync(operationMessage, cancellationToken, authenticate).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            await operation(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (ActiveBan is null)
            {
                SetFailure("操作已取消。", false);
            }
        }
        catch (Exception ex)
        {
            HandleOperationFailure(ex);
        }
        finally
        {
            FinishOperation();
        }
    }

    private async Task<bool> RunExclusiveWithResultAsync(
        string operationMessage,
        Func<CancellationToken, Task<bool>> operation,
        CancellationToken cancellationToken)
    {
        if (!await TryBeginOperationAsync(operationMessage, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }
        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (ActiveBan is null)
            {
                SetFailure("操作已取消。", false);
            }
            return false;
        }
        catch (Exception ex)
        {
            HandleOperationFailure(ex);
            return false;
        }
        finally
        {
            FinishOperation();
        }
    }

    private async Task<bool> TryBeginOperationAsync(
        string message,
        CancellationToken cancellationToken,
        bool authenticate = false)
    {
        if (!await operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }
        try
        {
            // A revoked token may invalidate locally before the next shared-store poll.
            // An explicit new login starts against the actual current shared revision.
            operationSharedAuthentication = authenticate ? sharedAccountStore?.PrepareAuthentication() : null;
            operationSharedRevision = operationSharedAuthentication?.Revision ?? sharedAccountStore?.Read().Revision ?? sharedRevision;
            UpdateSnapshot(value => value with
            {
                IsBusy = true,
                StatusMessage = message,
                StatusIsError = false,
            });
            return true;
        }
        catch { operationGate.Release(); throw; }
    }

    private void FinishOperation()
    {
        UpdateSnapshot(value => value with { IsBusy = false });
        operationGate.Release();
    }

    private void HandleOperationFailure(Exception exception)
    {
        if (exception is CloudApiException apiException &&
            apiException.ToBanNotice() is { } ban)
        {
            ApplyBan(ban);
            return;
        }
        if (exception is CloudApiException unauthorized &&
            unauthorized.StatusCode == System.Net.HttpStatusCode.Unauthorized &&
            unauthorized.Code is "unauthorized" or "session_expired")
        {
            InvalidateSessionPreservingRecoveryKey("登录已失效，请重新登录。", isError: true);
            return;
        }
        SetFailure(exception.GetBaseException().Message, true);
    }

    private Task<string?> TryEnableRecoveryResetAsync(
        CloudStoredCredentials current,
        CancellationToken cancellationToken)
        => TryEnableRecoveryResetAsync(
            current.Token,
            current.RecoveryKey,
            cancellationToken);

    private async Task<string?> TryEnableRecoveryResetAsync(
        string token,
        string recoveryKey,
        CancellationToken cancellationToken)
    {
        try
        {
            await apiClient.UpdateRecoveryVerifierAsync(
                    token,
                    envelopeService.CreateRecoveryVerifier(recoveryKey),
                    cancellationToken)
                .ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            // Login already succeeded remotely. A verifier-enrollment failure should
            // disable only self-service recovery, not hide the usable account session.
            return $"恢复密钥自助改密暂未启用：{ex.GetBaseException().Message}";
        }
    }

    private static string? CombineWarnings(params string?[] warnings)
    {
        var message = string.Join(
            "；",
            warnings.Where(static warning => !string.IsNullOrWhiteSpace(warning)));
        return message.Length == 0 ? null : message;
    }

    private (CloudStoredCredentials Credentials, string? PersistenceWarning) SaveAuthentication(
        CloudAuthenticationResponse response,
        string recoveryKey,
        bool rememberLogin)
    {
        var saved = new CloudStoredCredentials(
            response.User.Username,
            response.Token,
            response.ExpiresAt,
            recoveryKey);
        if (sharedAccountStore is not null)
        {
            var published = sharedAccountStore.PublishAuthenticated(
                operationSharedAuthentication ?? new SharedAuthenticationState(operationSharedRevision),
                ToSharedAccount(saved), rememberLogin);
            Interlocked.Exchange(ref sharedRevision, published.Revision);
        }
        string? persistenceWarning = null;
        var persisted = false;
        try
        {
            if (rememberLogin)
            {
                credentialStore.Save(saved);
                persisted = true;
            }
            else
            {
                credentialStore.Clear();
            }
        }
        catch (Exception ex)
        {
            // Authentication has already committed remotely. Keep the usable in-memory
            // session and surface the local persistence failure instead of hiding success.
            credentialStore.TryClear();
            persistenceWarning = rememberLogin
                ? $"自动登录状态未能保存：{ex.GetBaseException().Message}"
                : $"旧的自动登录状态未能清除：{ex.GetBaseException().Message}";
        }
        lock (stateLock)
        {
            credentials = saved;
            // A fresh authentication must fetch its own grant, even when the
            // username is unchanged (the administrator may have revoked it).
            snapshot = snapshot with { Sponsor = null, Recovery = null, DiscordLinkCode = null, RecoveryStatusError = null,
                SkinAccountId = null, UltimateSkinsUnlocked = false, UltimateSkinsConfirmed = false,
                UltimateSkinSyncPending = false, SkinSyncError = null };
            friendsSessionGeneration++;
            storedAccount = persisted ? saved : null;
            persistCurrentAccount = persisted;
        }
        return (saved, persistenceWarning);
    }

    private void ValidateReturnedEnvelope(
        CloudAuthenticationResponse response,
        string password,
        string expectedRecoveryKey)
    {
        if (response.KeyEnvelope is null ||
            !string.Equals(
                envelopeService.Open(response.KeyEnvelope, password),
                expectedRecoveryKey,
                StringComparison.Ordinal))
        {
            throw new InvalidDataException("云服务返回了不匹配的账号加密密钥。");
        }
    }

    private string ResolveRecoveryKey(string username, string supplied)
    {
        if (!string.IsNullOrWhiteSpace(supplied))
        {
            _ = PortableConfigurationEncryptionService.ParseRecoveryKey(supplied.Trim());
            return supplied.Trim();
        }
        lock (stateLock)
        {
            var candidate = credentials ?? storedAccount;
            if (candidate is not null &&
                candidate.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return candidate.RecoveryKey;
            }
        }
        throw new InvalidOperationException("此方式需要原恢复密钥；已绑定 Discord 的账号也可以使用机器人重置码找回。");
    }

    private CloudStoredCredentials RequireCredentials()
    {
        lock (stateLock)
        {
            return credentials
                   ?? throw new InvalidOperationException("请先登录云账号。");
        }
    }

    private CloudBackupVersion RequireBackup(string backupId)
        => Snapshot.Backups.FirstOrDefault(backup => backup.Id == backupId)
           ?? throw new InvalidOperationException("请选择仍存在的云端版本。");

    private CloudStoredCredentials? TryLoadStoredAccount()
    {
        try
        {
            return credentialStore.Load();
        }
        catch
        {
            credentialStore.TryClear();
            return null;
        }
    }

    private void ClearCredentials(string message, bool isError)
    {
        Exception? cleanupFailure = null;
        try
        {
            ClearSharedAccount(credentials);
            credentialStore.Clear();
        }
        catch (Exception ex)
        {
            cleanupFailure = ex;
        }
        lock (stateLock)
        {
            credentials = null;
            friendsSessionGeneration++;
            storedAccount = null;
            persistCurrentAccount = false;
            snapshot = CloudClientSnapshot.SignedOut(message) with
            {
                IsBusy = snapshot.IsBusy,
                StatusIsError = isError,
            };
        }
        CancelSessionMonitor();
        if (cleanupFailure is not null)
        {
            // The server session may already be revoked, so the in-memory state must still
            // become signed out even when Windows cannot remove the protected local file.
            throw new IOException("无法删除本机保存的云账号凭据。", cleanupFailure);
        }
    }

    private void InvalidateSessionPreservingRecoveryKey(string message, bool isError)
    {
        // Revoke the matching shared token only: a late 401 must not erase a newer
        // account published by RPets while this request was in flight.
        try { ClearSharedAccount(credentials); }
        catch (Exception ex) { message += $"（共用登录同步失败：{ex.GetBaseException().Message}）"; }
        CloudStoredCredentials? recovery;
        bool shouldPersist;
        lock (stateLock)
        {
            recovery = credentials ?? storedAccount;
            shouldPersist = persistCurrentAccount;
            credentials = null;
            friendsSessionGeneration++;
            if (recovery is not null && shouldPersist)
            {
                storedAccount = recovery with
                {
                    Token = string.Empty,
                    ExpiresAt = DateTimeOffset.MinValue,
                };
            }
            snapshot = CloudClientSnapshot.SignedOut(message) with
            {
                StatusIsError = isError,
                ActiveBan = activeBan,
                HasSavedRecoveryKey = storedAccount is not null,
            };
        }
        if (recovery is not null && shouldPersist)
        {
            try
            {
                credentialStore.Save(recovery with
                {
                    Token = string.Empty,
                    ExpiresAt = DateTimeOffset.MinValue,
                });
            }
            catch (Exception ex)
            {
                // Authentication must still become invalid in memory when Windows cannot
                // refresh the optional recovery-only copy on disk.
                SetFailure($"{message}（无法保存本机恢复密钥：{ex.GetBaseException().Message}）", true);
            }
        }
        CancelSessionMonitor();
    }

    private void StartSessionMonitor(CloudStoredCredentials current)
    {
        CancellationTokenSource? previous;
        CancellationTokenSource next;
        lock (monitorLock)
        {
            previous = sessionMonitorCancellation;
            next = CancellationTokenSource.CreateLinkedTokenSource(monitorShutdown.Token);
            sessionMonitorCancellation = next;
            monitorTasks.Add(Task.Run(
                () => RunSessionMonitorAsync(current, next.Token),
                CancellationToken.None));
        }
        previous?.Cancel();
    }

    private void CancelSessionMonitor()
    {
        lock (monitorLock)
        {
            sessionMonitorCancellation?.Cancel();
        }
    }

    private bool IsCurrentSession(CloudStoredCredentials candidate)
    {
        lock (stateLock)
        {
            // A late 401 from a cancelled monitor belongs to its original token and
            // must not sign out a newer session established on the same client object.
            return credentials is { } current &&
                   string.Equals(current.Token, candidate.Token, StringComparison.Ordinal);
        }
    }

    private bool ShouldApplyBan(
        CloudStoredCredentials monitoredSession,
        CloudBanNotice notice)
        => notice.BanType == "device" || IsCurrentSession(monitoredSession);

    private async Task RunSessionMonitorAsync(
        CloudStoredCredentials current,
        CancellationToken cancellationToken)
    {
        await Task.WhenAll(
                RunRecoveryProtectionMonitorAsync(current, cancellationToken),
                RunSkinUnlockMonitorAsync(current, cancellationToken),
                RunEventMonitorAsync(current, cancellationToken),
                RunHeartbeatMonitorAsync(current, cancellationToken),
                RunFriendConnectionAsync(current, cancellationToken))
            .ConfigureAwait(false);
    }

    private async Task RunEventMonitorAsync(
        CloudStoredCredentials current,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await apiClient.ListenForBanEventsAsync(
                        current.Token,
                        notice =>
                        {
                            if (ShouldApplyBan(current, notice))
                            {
                                ApplyBan(notice);
                            }
                            return Task.CompletedTask;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (CloudApiException ex) when (ex.ToBanNotice() is { } ban)
            {
                if (ShouldApplyBan(current, ban))
                {
                    ApplyBan(ban);
                }
                return;
            }
            catch (CloudApiException ex) when (
                ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                if (IsCurrentSession(current))
                {
                    InvalidateSessionPreservingRecoveryKey(
                        "登录已失效，请重新登录。",
                        isError: true);
                }
                return;
            }
            catch
            {
                // A dropped real-time connection is expected on network changes;
                // heartbeat validation remains the authoritative fallback.
            }
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RunHeartbeatMonitorAsync(
        CloudStoredCredentials current,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            // A slow heartbeat must not block logout or foreground operations.
            // Ignore its role response if a newer operation already updated it.
            var roleVersion = Interlocked.Read(ref administratorStateVersion);
            var recoveryVersion = NextRecoveryStatusRequest();
            try
            {
                var status = await apiClient.GetAccountStatusAsync(current.Token, cancellationToken).ConfigureAwait(false);
                // Old servers grant no sponsor skins. Apply both authorities under
                // the same token/version guard so a late response cannot cross accounts.
                ApplyAccountStatus(current, status.Administrator ?? new(), roleVersion, status.Sponsor ?? new());
                ApplyRecoveryStatus(current, status.Recovery, recoveryVersion);
                ApplySkinUnlockStatus(current, status);
            }
            catch (CloudApiException ex) when (ex.ToBanNotice() is { } ban)
            {
                if (ShouldApplyBan(current, ban))
                {
                    ApplyBan(ban);
                }
                return;
            }
            catch (CloudApiException ex) when (
                ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                if (IsCurrentSession(current))
                {
                    InvalidateSessionPreservingRecoveryKey(
                        "登录已失效，请重新登录。",
                        isError: true);
                }
                return;
            }
            catch when (!cancellationToken.IsCancellationRequested)
            {
                // Temporary server failures do not erase a valid local session. The
                // next heartbeat and SSE reconnect retry independently.
            }
        }
    }

    private async Task RunBanMarkerMonitorAsync(CancellationToken cancellationToken)
    {
        var nextServerCheck = DateTimeOffset.MinValue;
        while (!cancellationToken.IsCancellationRequested)
        {
            CloudBanNotice? ban;
            CloudStoredCredentials? account;
            lock (stateLock)
            {
                ban = activeBan;
                account = credentials ?? storedAccount;
            }
            if (ban is not null)
            {
                try
                {
                    // Verification can clear the marker while this loop holds an old
                    // snapshot. Never recreate that snapshot after confirmed removal.
                    lock (stateLock)
                    {
                        if (activeBan == ban) banStore.EnsurePresent(ban);
                    }
                }
                catch (Exception ex)
                {
                    SetFailure($"无法恢复本地封禁标记：{ex.GetBaseException().Message}", true);
                }

                if (account is not null && account.Token.Length > 0 &&
                    DateTimeOffset.UtcNow >= nextServerCheck)
                {
                    nextServerCheck = DateTimeOffset.UtcNow.AddSeconds(15);
                    try
                    {
                        var access = await apiClient.GetAccessStatusAsync(
                                account.Token,
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (await operationGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
                        {
                            try
                            {
                                // Serialize with password verification/shared import without
                                // holding stateLock while acquiring the shared-file mutex.
                                if (ActiveBan == ban)
                                {
                                    if (access.Banned) ApplyBan(ToBanNotice(access));
                                    else if (access.WasBanRevoked || access.SessionActive)
                                    {
                                        LiftBanAfterServerConfirmation();
                                        InvalidateSessionPreservingRecoveryKey(
                                            "封禁已解除。请重启游戏或重载 DACT，然后重新登录。",
                                            isError: false);
                                    }
                                }
                            }
                            finally { operationGate.Release(); }
                        }
                    }
                    catch (CloudApiException ex) when (
                        ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        // Only an authenticated server confirmation can remove a local
                        // ban marker; a missing token leaves it fail-closed.
                    }
                    catch when (!cancellationToken.IsCancellationRequested)
                    {
                    }
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }
    }

    private void ApplyBan(CloudBanNotice notice)
    {
        Exception? markerFailure = null;
        try
        {
            banStore.EnsurePresent(notice);
        }
        catch (Exception ex)
        {
            markerFailure = ex;
        }
        var changed = false;
        lock (stateLock)
        {
            changed = activeBan != notice;
            activeBan = notice;
            var message = FormatBanMessage(notice);
            if (markerFailure is not null)
            {
                // Server authority wins even if the redundant disk marker cannot be
                // persisted; the current process must still shut every DACT capability down.
                message += $"（本地封禁标记写入失败：{markerFailure.GetBaseException().Message}）";
            }
            snapshot = CloudClientSnapshot.SignedOut(message) with
            {
                StatusIsError = true,
                ActiveBan = notice,
                HasSavedRecoveryKey = storedAccount is not null,
            };
        }
        CancelSessionMonitor();
        if (changed)
        {
            BanReceived?.Invoke(notice);
        }
    }

    private void LiftBanAfterServerConfirmation(bool serverReportedRevocation = false)
    {
        CloudBanNotice? liftedBan = null;
        var shouldNotify = serverReportedRevocation;
        lock (stateLock)
        {
            if (activeBan is not null)
            {
                liftedBan = activeBan;
                banStore.Clear();
                activeBan = null;
                snapshot = snapshot with { ActiveBan = null };
                shouldNotify = true;
            }
        }
        if (shouldNotify)
        {
            BanLifted?.Invoke(liftedBan);
        }
    }

    private CloudBanNotice? TryLoadBan()
    {
        try
        {
            return banStore.Load();
        }
        catch
        {
            if (!File.Exists(paths.CloudBanFile) && !Directory.Exists(paths.CloudBanFile))
            {
                return null;
            }
            DateTimeOffset detectedAt;
            try
            {
                detectedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(paths.CloudBanFile));
            }
            catch
            {
                detectedAt = DateTimeOffset.UtcNow;
            }
            // Corruption is not proof that a server-issued marker is safe to ignore. Keep
            // the client fail-closed until a preserved authenticated session confirms unban.
            return new CloudBanNotice(
                "local_ban_marker",
                "unknown",
                detectedAt,
                null,
                null);
        }
    }

    private static CloudBanNotice ToBanNotice(CloudAccessStatus access)
        => access.BannedAt is { } bannedAt && !string.IsNullOrWhiteSpace(access.BanType)
            ? new CloudBanNotice(
                access.BanType == "device" ? "device_banned" : "account_banned",
                access.BanType,
                bannedAt,
                access.BanExpiresAt,
                access.BanReason)
            : throw new InvalidDataException("Cloud access status omitted ban details.");

    private static string FormatBanMessage(CloudBanNotice notice)
    {
        var subject = string.Equals(notice.BanType, "device", StringComparison.Ordinal)
            ? "您的账号及关联机器已经被封禁"
            : "您的账号已经被封禁";
        var message = $"{subject}（封禁时间：{notice.BannedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}）";
        return string.IsNullOrWhiteSpace(notice.BanReason)
            ? message
            : $"{message} 封禁原因：{notice.BanReason}";
    }

    private void SetSignedIn(
        CloudStoredCredentials current,
        IReadOnlyList<CloudBackupVersion> backups,
        CloudInvitationSummary? invitations,
        string message,
        bool isError,
        string? recoveryKeyToSave = null,
        string? invitationKeyToShare = null)
    {
        if (sharedAccountStore is not null && sharedAccountStore.Read().Revision != sharedRevision)
            return;
        var rollbackPath = FindLatestRollbackPath();
        lock (stateLock)
        {
            // A stale backup/login refresh must not revive access revoked by a ban,
            // heartbeat 401, logout, or a newer login while the response was in flight.
            if (activeBan is not null || credentials is null ||
                !string.Equals(credentials.Token, current.Token, StringComparison.Ordinal))
            {
                return;
            }
            administratorStateVersion++;
            snapshot = new CloudClientSnapshot(
                true,
                true,
                current.Username,
                current.ExpiresAt,
                backups.ToArray(),
                message,
                isError,
                recoveryKeyToSave,
                null,
                rollbackPath,
                invitations,
                invitationKeyToShare,
                null,
                storedAccount is not null,
                invitations?.Administrator ?? (snapshot.Username == current.Username ? snapshot.Administrator : null),
                invitations is not null ? invitations.Sponsor ?? new() :
                    snapshot.Username == current.Username ? snapshot.Sponsor : null,
                // SaveAuthentication clears the old session's recovery state. A
                // fast monitor may already have populated the new session before
                // remembered login finishes loading backups and publishes its name.
                snapshot.Recovery,
                snapshot.DiscordLinkCode,
                snapshot.RecoveryStatusError,
                snapshot.SkinAccountId, snapshot.UltimateSkinsUnlocked, snapshot.UltimateSkinsConfirmed,
                snapshot.UltimateSkinSyncPending, snapshot.SkinSyncError);
        }
    }

    private void SetFailure(string message, bool isError)
        => UpdateSnapshot(value => value with { StatusMessage = message, StatusIsError = isError });

    private void UpdateSnapshot(Func<CloudClientSnapshot, CloudClientSnapshot> update)
    {
        lock (stateLock)
        {
            // Merge UI status into the latest session: a late busy/error update
            // must not overwrite concurrent binding confirmation or revocation.
            snapshot = update(snapshot);
        }
    }

    private string? FindLatestRollbackPath()
    {
        try
        {
            return Directory.Exists(paths.CloudRollbackDirectory)
                ? Directory.EnumerateFiles(paths.CloudRollbackDirectory, "*.dactcloud")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private string CreateRollbackPath(string label)
    {
        Directory.CreateDirectory(paths.CloudRollbackDirectory);
        return Path.Combine(
            paths.CloudRollbackDirectory,
            $"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{label}-{Guid.NewGuid():N}.dactcloud");
    }

    private static string CreateTemporaryCloudPath()
        => Path.Combine(Path.GetTempPath(), $"dact-cloud-{Guid.NewGuid():N}.dactcloud");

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
            // The authenticated archive remains unreadable without the local key;
            // cleanup failure must not hide the real cloud operation result.
        }
    }
}
