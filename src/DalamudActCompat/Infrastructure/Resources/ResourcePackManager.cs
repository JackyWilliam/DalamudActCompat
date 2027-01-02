using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Infrastructure.Storage;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DalamudActCompat.Infrastructure.Resources;

public sealed class ResourcePackManager : IDisposable
{
    public const string ManifestFileName = "resource-packs.json";
    private const int DownloadAttemptsPerSource = 2;
    private const int InstallLockAttempts = 1200;
    private const string InstallLockFileName = ".install.lock";
    private const string CorruptSuffix = ".corrupt-";
    private const int Sha256NameLength = 64;
    private const string HexDigits = "0123456789abcdefABCDEF";
    private readonly string pluginDirectory;
    private readonly string cacheDirectory;
    private readonly PluginLogger logger;
    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;
    private readonly ResourcePackCatalog? catalog;

    public ResourcePackManager(
        string pluginDirectory,
        string cacheDirectory,
        PluginLogger logger,
        HttpClient? httpClient = null)
    {
        this.pluginDirectory = Path.GetFullPath(pluginDirectory);
        this.cacheDirectory = Path.GetFullPath(cacheDirectory);
        this.logger = logger;
        ownsHttpClient = httpClient is null;
        this.httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        Directory.CreateDirectory(this.cacheDirectory);
        var manifestPath = Path.Combine(this.pluginDirectory, ManifestFileName);
        catalog = File.Exists(manifestPath) ? LoadCatalog(manifestPath) : null;
    }

    // allowPreviousVersion: whether a failed download may fall back to another version's verified
    // pack. Cactbot and the bundled extensions work across versions, so they do; the Host must
    // match this plugin exactly. In 1.0.0.0 a failed Host download (GitHub 504, gh-proxy 500) fell
    // back to the previous version's Host, whose rewriter could not load Triggernometry 2.4.3.0,
    // and nothing told the player. Without that fallback the caller reports the failure instead.
    // allowDownload: false for a player who does not want the core components. What an earlier
    // version left here stays in use, and nothing newer is fetched.
    public async Task<string> ResolveDirectoryAsync(
        string packId,
        string localDirectoryName,
        CancellationToken cancellationToken,
        IProgress<ResourcePackDownloadProgress>? progress = null,
        bool allowPreviousVersion = true,
        bool allowDownload = true)
    {
        var localDirectory = Path.Combine(pluginDirectory, localDirectoryName);
        var entry = catalog?.Packs.FirstOrDefault(candidate => string.Equals(
            candidate.Id,
            packId,
            StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            if (Directory.Exists(localDirectory))
            {
                return localDirectory;
            }

            throw new FileNotFoundException(
                $"Resource pack '{packId}' and local directory '{localDirectoryName}' are both missing.");
        }

        ValidateEntry(entry);
        var exact = GetContentDirectory(entry);
        if (IsInstalledPackValid(entry, exact))
        {
            UpdateState(entry.Id, entry.Sha256);
            return Path.Combine(exact, entry.ContentDirectory);
        }

        await using var installLock = await AcquireInstallLockAsync(entry.Id, cancellationToken)
            .ConfigureAwait(false);
        if (IsInstalledPackValid(entry, exact))
        {
            UpdateState(entry.Id, entry.Sha256);
            return Path.Combine(exact, entry.ContentDirectory);
        }

        if (Directory.Exists(localDirectory) &&
            string.Equals(
                ComputeDirectoryHash(localDirectory),
                entry.ContentSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            InstallDirectoryAtomically(entry, localDirectory);
            UpdateState(entry.Id, entry.Sha256);
            logger.Information($"Migrated existing {entry.Id} resources into the immutable pack cache.");
            return Path.Combine(exact, entry.ContentDirectory);
        }

        if (!allowDownload)
        {
            return (allowPreviousVersion ? TryResolvePrevious(entry.Id, entry.Sha256) : null)
                   ?? throw new FileNotFoundException($"Resource pack {entry.Id} is not installed, and the player chose not to download it.");
        }

        try
        {
            await DownloadAndInstallAsync(entry, cancellationToken, progress).ConfigureAwait(false);
            UpdateState(entry.Id, entry.Sha256);
            return Path.Combine(exact, entry.ContentDirectory);
        }
        catch (Exception ex) when (
            ex is not OperationCanceledException ||
            !cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as TaskCanceledException. Only the caller's
            // cancellation is terminal; transport timeouts still get cache fallback handling.
            if (!allowPreviousVersion)
            {
                logger.Warning(
                    $"Resource pack {entry.Id} {entry.Version} could not be downloaded and must match this version, so no older cache is used: {ex.GetBaseException().Message}");
                throw;
            }
            var fallback = TryResolvePrevious(entry.Id, entry.Sha256);
            if (fallback is not null)
            {
                logger.Warning(
                    $"Resource pack {entry.Id} could not be updated; the previous verified cache is being used: {ex.GetBaseException().Message}");
                return fallback;
            }

            throw;
        }
    }

    // For archives DACT does not publish itself (the FFLogs parser engine is Microsoft's own NuGet
    // package): the entry is pinned in code instead of read from this version's manifest. The
    // pinned archive is the only acceptable content, so there is neither a local directory to
    // migrate nor another version to fall back to; and because the pin does not change between
    // DACT versions, the verified cache is reused across updates.
    public async Task<string> ResolvePinnedAsync(
        ResourcePackEntry entry,
        CancellationToken cancellationToken,
        IProgress<ResourcePackDownloadProgress>? progress = null)
    {
        ValidateEntry(entry);
        var exact = GetContentDirectory(entry);
        if (IsInstalledPackValid(entry, exact))
        {
            return Path.Combine(exact, entry.ContentDirectory);
        }

        await using var installLock = await AcquireInstallLockAsync(entry.Id, cancellationToken)
            .ConfigureAwait(false);
        if (!IsInstalledPackValid(entry, exact))
        {
            await DownloadAndInstallAsync(entry, cancellationToken, progress).ConfigureAwait(false);
        }

        return Path.Combine(exact, entry.ContentDirectory);
    }

    public bool TryResolveAvailableDirectory(
        string packId,
        string localDirectoryName,
        out string directory,
        bool allowPreviousVersion = true)
    {
        var localDirectory = Path.Combine(pluginDirectory, localDirectoryName);
        var entry = catalog?.Packs.FirstOrDefault(candidate => string.Equals(
            candidate.Id,
            packId,
            StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            directory = Directory.Exists(localDirectory) ? localDirectory : string.Empty;
            return directory.Length > 0;
        }

        ValidateEntry(entry);
        var exact = GetContentDirectory(entry);
        if (IsInstalledPackValid(entry, exact))
        {
            UpdateState(entry.Id, entry.Sha256);
            directory = Path.Combine(exact, entry.ContentDirectory);
            return true;
        }

        if (Directory.Exists(localDirectory) &&
            string.Equals(
                ComputeDirectoryHash(localDirectory),
                entry.ContentSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            // Existing monolithic installations remain usable immediately; the background
            // resolver migrates this directory into the immutable cache without blocking load.
            directory = localDirectory;
            return true;
        }

        directory = allowPreviousVersion ? TryResolvePrevious(entry.Id, entry.Sha256) ?? string.Empty : string.Empty;
        return directory.Length > 0;
    }

    /// <summary>How many bytes are still to be downloaded for these packs.</summary>
    public long DownloadSize(params string[] packIds)
        => (catalog?.Packs ?? [])
            .Where(entry => packIds.Contains(entry.Id, StringComparer.OrdinalIgnoreCase))
            .Where(entry => !IsInstalledPackValid(entry, GetContentDirectory(entry)))
            .Sum(static entry => entry.Size);

    // Only packs listed in this version's manifest are cleaned. Pinned archives
    // (ResolvePinnedAsync) are not in it: they are shared by every DACT version.
    public void RemoveOldVersions(CancellationToken cancellationToken)
    {
        foreach (var entry in catalog?.Packs ?? [])
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var idRoot = Path.Combine(cacheDirectory, Sanitize(entry.Id));
            // Holding the install lock keeps another window from installing, or falling back to,
            // a version while this one is choosing what to remove.
            OldVersionDirectories.RemoveUnused(
                idRoot,
                InstallLockFileName,
                () => SelectUnusedVersions(entry, idRoot),
                logger,
                cancellationToken);
        }
    }

    private IEnumerable<DirectoryInfo> SelectUnusedVersions(ResourcePackEntry entry, string idRoot)
    {
        var state = LoadState(idRoot);
        if (!string.Equals(state?.CurrentSha, entry.Sha256, StringComparison.OrdinalIgnoreCase) ||
            LoadCompletionMarker(GetContentDirectory(entry)) is null)
        {
            // Until this version's own pack is installed, any older one may still be needed as
            // the fallback (TryResolvePrevious).
            return [];
        }

        var others = new DirectoryInfo(idRoot).GetDirectories()
            .Where(directory =>
                IsVersionDirectoryName(directory.Name) &&
                !string.Equals(directory.Name, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        // state.json can name a version that is damaged or no longer on disk, or none at all after
        // it was lost and written anew. The newest intact pack is then the one to fall back to.
        var previous = others
            .Where(directory => directory.Name.Length == Sha256NameLength)
            .OrderByDescending(directory => string.Equals(
                directory.Name,
                state!.PreviousSha,
                StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(directory => directory.LastWriteTimeUtc)
            .FirstOrDefault(directory => FindVerifiedContent(directory.FullName, entry.Id) is not null);
        return others.Where(directory => directory != previous);
    }

    // "<sha256>", or "<sha256>.corrupt-..." for a damaged pack CommitStaging moved aside.
    private static bool IsVersionDirectoryName(string name)
        => name.Length >= Sha256NameLength &&
           name.AsSpan(0, Sha256NameLength).IndexOfAnyExcept(HexDigits) < 0 &&
           (name.Length == Sha256NameLength ||
            name.AsSpan(Sha256NameLength).StartsWith(CorruptSuffix, StringComparison.Ordinal));

    private async Task DownloadAndInstallAsync(
        ResourcePackEntry entry,
        CancellationToken cancellationToken,
        IProgress<ResourcePackDownloadProgress>? progress)
    {
        var downloadDirectory = Path.Combine(cacheDirectory, ".downloads");
        Directory.CreateDirectory(downloadDirectory);
        var partialPath = Path.Combine(downloadDirectory, $"{entry.Id}-{entry.Sha256}.partial");
        if (File.Exists(partialPath))
        {
            var partialLength = new FileInfo(partialPath).Length;
            if (partialLength == entry.Size)
            {
                try
                {
                    // A process may stop after the final byte reaches disk but before install.
                    // Reusing that verified archive avoids a Range request beyond EOF (HTTP 416).
                    cancellationToken.ThrowIfCancellationRequested();
                    ValidateArchive(entry, partialPath);
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new ResourcePackDownloadProgress(entry.Size, entry.Size));
                    ExtractAndInstallAtomically(entry, partialPath);
                    TryDeleteFile(partialPath);
                    return;
                }
                catch (InvalidDataException)
                {
                    TryDeleteFile(partialPath);
                }
            }
            else if (partialLength > entry.Size)
            {
                TryDeleteFile(partialPath);
            }
        }

        Exception? lastFailure = null;
        foreach (var url in entry.Urls)
        {
            for (var attempt = 1; attempt <= DownloadAttemptsPerSource; attempt++)
            {
                try
                {
                    await DownloadWithResumeAsync(
                            url,
                            partialPath,
                            entry.Size,
                            cancellationToken,
                            progress)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    ValidateArchive(entry, partialPath);
                    cancellationToken.ThrowIfCancellationRequested();
                    ExtractAndInstallAtomically(entry, partialPath);
                    TryDeleteFile(partialPath);
                    return;
                }
                catch (Exception ex) when (
                    ex is not OperationCanceledException ||
                    !cancellationToken.IsCancellationRequested)
                {
                    lastFailure = ex;
                    logger.Warning(
                        $"Resource pack {entry.Id} source failed (attempt {attempt}/{DownloadAttemptsPerSource}): {url}: {ex.GetBaseException().Message}");
                    if (ex is InvalidDataException)
                    {
                        // A bad archive cannot be resumed safely from another mirror.
                        TryDeleteFile(partialPath);
                    }
                }
            }
        }

        throw new InvalidDataException(
            $"Every download source failed for resource pack {entry.Id}.",
            lastFailure);
    }

    private async Task DownloadWithResumeAsync(
        string url,
        string partialPath,
        long expectedLength,
        CancellationToken cancellationToken,
        IProgress<ResourcePackDownloadProgress>? progress)
    {
        var existingLength = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existingLength > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingLength, null);
        }

        using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var append = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var destination = new FileStream(
            partialPath,
            append ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var received = append ? existingLength : 0;
        progress?.Report(new ResourcePackDownloadProgress(received, expectedLength));
        var buffer = new byte[128 * 1024];
        while (true)
        {
            var count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken)
                .ConfigureAwait(false);
            received += count;
            // Progress is based on the signed manifest size rather than response headers,
            // because mirrors and resumed Range responses report different content lengths.
            progress?.Report(new ResourcePackDownloadProgress(received, expectedLength));
        }
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        destination.Flush(flushToDisk: true);
    }

    private void ExtractAndInstallAtomically(ResourcePackEntry entry, string archivePath)
    {
        var stagingRoot = Path.Combine(cacheDirectory, ".staging");
        Directory.CreateDirectory(stagingRoot);
        var staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            foreach (var item in archive.Entries)
            {
                var destination = Path.GetFullPath(Path.Combine(staging, item.FullName));
                var prefix = staging.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Resource pack entry escapes its root: {item.FullName}");
                }

                if (string.IsNullOrEmpty(item.Name))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                item.ExtractToFile(destination, overwrite: false);
            }

            var content = Path.Combine(staging, entry.ContentDirectory);
            ValidateExtractedContent(entry, content);
            WriteCompletionMarker(staging, entry);
            CommitStaging(entry, staging);
            staging = string.Empty;
        }
        finally
        {
            if (!string.IsNullOrEmpty(staging) && Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private void InstallDirectoryAtomically(ResourcePackEntry entry, string sourceDirectory)
    {
        var stagingRoot = Path.Combine(cacheDirectory, ".staging");
        Directory.CreateDirectory(stagingRoot);
        var staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        try
        {
            var destinationContent = Path.Combine(staging, entry.ContentDirectory);
            CopyDirectory(sourceDirectory, destinationContent);
            WriteCompletionMarker(staging, entry);
            CommitStaging(entry, staging);
            staging = string.Empty;
        }
        finally
        {
            // A failed migration must not leave a half-populated directory that a later
            // startup could mistake for a usable immutable pack.
            if (!string.IsNullOrEmpty(staging) && Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    public void Dispose()
    {
        if (ownsHttpClient)
        {
            httpClient.Dispose();
        }
    }

    private void CommitStaging(ResourcePackEntry entry, string staging)
    {
        var target = GetContentDirectory(entry);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (Directory.Exists(target))
        {
            if (IsInstalledPackValid(entry, target))
            {
                Directory.Delete(staging, recursive: true);
                return;
            }

            var quarantine = target + $"{CorruptSuffix}{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            Directory.Move(target, quarantine);
        }
        Directory.Move(staging, target);
    }

    private string? TryResolvePrevious(string packId, string expectedSha)
    {
        var idRoot = Path.Combine(cacheDirectory, Sanitize(packId));
        if (!Directory.Exists(idRoot))
        {
            return null;
        }

        var state = LoadState(idRoot);
        var candidates = new[] { state?.PreviousSha, state?.CurrentSha }
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Concat(Directory.GetDirectories(idRoot)
                .Select(Path.GetFileName)
                .Where(static value => !string.IsNullOrWhiteSpace(value)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(value => !string.Equals(value, expectedSha, StringComparison.OrdinalIgnoreCase));
        foreach (var sha in candidates)
        {
            if (FindVerifiedContent(Path.Combine(idRoot, sha!), packId) is { } content)
            {
                return content;
            }
        }
        return null;
    }

    // Shared by the fallback and the cleanup, so the version that is kept is one the fallback accepts.
    private static string? FindVerifiedContent(string root, string packId)
    {
        var marker = LoadCompletionMarker(root);
        if (marker is null || !string.Equals(marker.Id, packId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var content = Path.Combine(root, marker.ContentDirectory);
        return Directory.Exists(content) && string.Equals(
            ComputeDirectoryHash(content),
            marker.ContentSha256,
            StringComparison.OrdinalIgnoreCase)
            ? content
            : null;
    }

    private bool IsInstalledPackValid(ResourcePackEntry entry, string root)
    {
        var marker = LoadCompletionMarker(root);
        var content = Path.Combine(root, entry.ContentDirectory);
        return marker is not null &&
               string.Equals(marker.Id, entry.Id, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(marker.Sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase) &&
               Directory.Exists(content) &&
               string.Equals(
                   ComputeDirectoryHash(content),
                   entry.ContentSha256,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateExtractedContent(ResourcePackEntry entry, string content)
    {
        if (!Directory.Exists(content) || !string.Equals(
                ComputeDirectoryHash(content),
                entry.ContentSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Extracted resource pack content hash is invalid: {entry.Id}");
        }
    }

    private static void ValidateArchive(ResourcePackEntry entry, string archivePath)
    {
        var file = new FileInfo(archivePath);
        if (file.Length != entry.Size)
        {
            throw new InvalidDataException(
                $"Resource pack {entry.Id} size mismatch. Expected {entry.Size}, got {file.Length}.");
        }
        using var stream = file.OpenRead();
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!string.Equals(hash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Resource pack {entry.Id} SHA-256 mismatch.");
        }
    }

    private async Task<FileStream> AcquireInstallLockAsync(
        string packId,
        CancellationToken cancellationToken)
    {
        var idRoot = Path.Combine(cacheDirectory, Sanitize(packId));
        Directory.CreateDirectory(idRoot);
        var lockPath = Path.Combine(idRoot, InstallLockFileName);
        for (var attempt = 0; attempt < InstallLockAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < InstallLockAttempts - 1)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }
        throw new IOException($"Timed out waiting for the resource pack lock: {packId}");
    }

    private void UpdateState(string packId, string sha)
    {
        var idRoot = Path.Combine(cacheDirectory, Sanitize(packId));
        Directory.CreateDirectory(idRoot);
        var current = LoadState(idRoot);
        if (string.Equals(current?.CurrentSha, sha, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var next = new ResourcePackState(sha, current?.CurrentSha ?? current?.PreviousSha ?? string.Empty);
        var path = Path.Combine(idRoot, "state.json");
        WriteJsonAtomically(path, next);
    }

    private static ResourcePackState? LoadState(string idRoot)
        => ReadJson<ResourcePackState>(Path.Combine(idRoot, "state.json"));

    private static ResourcePackEntry? LoadCompletionMarker(string root)
        => ReadJson<ResourcePackEntry>(Path.Combine(root, ".complete.json"));

    private static void WriteCompletionMarker(string root, ResourcePackEntry entry)
        => WriteJsonAtomically(Path.Combine(root, ".complete.json"), entry);

    private string GetContentDirectory(ResourcePackEntry entry)
        => Path.Combine(cacheDirectory, Sanitize(entry.Id), entry.Sha256.ToLowerInvariant());

    private static ResourcePackCatalog LoadCatalog(string path)
    {
        using var stream = File.OpenRead(path);
        var result = JsonSerializer.Deserialize<ResourcePackCatalog>(stream, JsonOptions)
                     ?? throw new InvalidDataException("Resource pack manifest is empty.");
        if (result.SchemaVersion != 1 || string.IsNullOrWhiteSpace(result.Version))
        {
            throw new InvalidDataException("Resource pack manifest metadata is invalid.");
        }
        return result;
    }

    private static void ValidateEntry(ResourcePackEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id) ||
            string.IsNullOrWhiteSpace(entry.Version) ||
            string.IsNullOrWhiteSpace(entry.FileName) ||
            entry.Size <= 0 ||
            entry.Sha256.Length != 64 ||
            entry.ContentSha256.Length != 64 ||
            string.IsNullOrWhiteSpace(entry.ContentDirectory) ||
            entry.ContentDirectory.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0 ||
            entry.Urls.Count < 1)
        {
            throw new InvalidDataException($"Resource pack manifest entry is invalid: {entry.Id}");
        }
    }

    public static string ComputeDirectoryHash(string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var aggregate = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                     .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase))
        {
            var relative = file[root.Length..].Replace(Path.DirectorySeparatorChar, '/');
            aggregate.AppendData(Encoding.UTF8.GetBytes(relative));
            aggregate.AppendData([0]);
            using var stream = File.OpenRead(file);
            aggregate.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexString(aggregate.GetHashAndReset()).ToLowerInvariant();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
        }
    }

    private static T? ReadJson<T>(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    private static void WriteJsonAtomically<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            TryDeleteFile(temporary);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string Sanitize(string value)
        => new(value.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_'
            ? character
            : '_').ToArray());

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}

public sealed record ResourcePackCatalog(
    int SchemaVersion,
    string Version,
    IReadOnlyList<ResourcePackEntry> Packs);

public sealed record ResourcePackEntry(
    string Id,
    string Version,
    string FileName,
    long Size,
    string Sha256,
    string ContentDirectory,
    string ContentSha256,
    IReadOnlyList<string> Urls);

public sealed record ResourcePackState(string CurrentSha, string PreviousSha);
