using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DalamudActCompat.Infrastructure.Storage;

internal sealed class PortableConfigurationBackupService
{
    private const string ProductDirectoryName = "DalamudActCompat";
    private const string MainConfigurationFileName = "DalamudActCompat.json";
    private static readonly IReadOnlyList<string> PortableScopes = Array.AsReadOnly(
        new[]
        {
            MainConfigurationFileName,
            "DalamudActCompat/RainbowMage.OverlayPlugin.config.json",
            "DalamudActCompat/Config/Triggernometry.config.xml",
            "DalamudActCompat/Config/Cafe.Matcha.config",
            "DalamudActCompat/Config/PostNamazu.config.xml",
            "DalamudActCompat/Config/ACT.FoxTTS.config.xml",
            "DalamudActCompat/SilverDasher/config.json",
            "DalamudActCompat/cactbot_user",
        });

    private readonly PortableConfigurationArchiveService archiveService;

    public PortableConfigurationBackupService()
        : this(new PortableConfigurationArchiveService())
    {
    }

    internal PortableConfigurationBackupService(PortableConfigurationArchiveService archiveService)
        => this.archiveService = archiveService;

    public IReadOnlyList<string> IncludedPaths => PortableScopes;

    // The archive is plaintext: the account program encrypts it before it leaves this computer.
    // The caller owns the file and deletes it as soon as the upload is over.
    public async Task<PortableConfigurationBackupExportResult> ExportAsync(
        string pluginConfigurationDirectory,
        string archivePath,
        CancellationToken cancellationToken)
    {
        var layout = ResolveLayout(pluginConfigurationDirectory);
        if (!File.Exists(layout.MainConfigurationFile))
        {
            throw new FileNotFoundException(
                "The DACT main configuration file was not found.",
                layout.MainConfigurationFile);
        }

        var destination = EnsureArchiveOutsideConfigurationRoot(
            layout.ConfigurationRoot,
            archivePath);
        var scopePaths = MovedConfigScopes.Resolve(layout.PluginConfigurationDirectory, PortableScopes,
            CactbotUserDirectoryStorage.ScopePaths(layout.ConfigurationRoot));
        PortableConfigurationArchiveService.EnsureArchiveOutsideScopes(destination, scopePaths);
        var exported = await archiveService.ExportAsync(
                layout.ConfigurationRoot,
                destination,
                PortableScopes,
                cancellationToken,
                scopePaths)
            .ConfigureAwait(false);
        return new PortableConfigurationBackupExportResult(
            exported.ScopeCount,
            exported.FileCount,
            exported.ContentFingerprint,
            PortableConfigurationDefaults.IsDefaultArchive(destination));
    }

    public bool IsIncludedPath(string pluginConfigurationDirectory, string path)
    {
        var layout = ResolveLayout(pluginConfigurationDirectory);
        var fullPath = Path.GetFullPath(path);
        var customDirectory = CactbotUserDirectoryStorage.LocalPath(CactbotUserDirectoryStorage.Read(layout.ConfigurationRoot));
        if (customDirectory is not null && (fullPath.Equals(customDirectory, StringComparison.OrdinalIgnoreCase) ||
            fullPath.StartsWith(customDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return true;
        var relative = Path.GetRelativePath(layout.ConfigurationRoot, fullPath)
            .Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
        {
            return false;
        }
        return PortableScopes.Any(scope =>
            relative.Equals(scope, StringComparison.OrdinalIgnoreCase) ||
            scope.Equals("DalamudActCompat/cactbot_user", StringComparison.OrdinalIgnoreCase) &&
            relative.StartsWith(scope + "/", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<PortableConfigurationBackupPreview> PreviewRestoreAsync(
        string archivePath,
        string pluginConfigurationDirectory,
        CancellationToken cancellationToken)
    {
        var layout = ResolveLayout(pluginConfigurationDirectory);
        var operationRoot = CreateOperationRoot();
        try
        {
            var extracted = await ExtractAsync(
                    archivePath,
                    layout,
                    operationRoot,
                    cancellationToken)
                .ConfigureAwait(false);
            await PreserveLocalMachinePathsAsync(
                    extracted.Directory,
                    layout,
                    cancellationToken)
                .ConfigureAwait(false);
            var cactbotPaths = CactbotUserDirectoryStorage.ScopePaths(layout.ConfigurationRoot, restoring: true, extracted.Directory);
            await CactbotUserDirectoryStorage.PreserveLocalPathAsync(extracted.Directory, layout.ConfigurationRoot, cactbotPaths, cancellationToken).ConfigureAwait(false);
            var scopePaths = MovedConfigScopes.Resolve(layout.PluginConfigurationDirectory, PortableScopes, cactbotPaths);
            return await BuildPreviewAsync(
                    extracted.Directory,
                    layout.ConfigurationRoot,
                    extracted.Inspection,
                    cancellationToken,
                    scopePaths)
                .ConfigureAwait(false);
        }
        finally
        {
            TryDeleteDirectory(operationRoot);
        }
    }

    // protectRollback receives a plaintext archive of the files about to be replaced and must
    // store it before returning. If it throws, nothing on this computer has been changed yet.
    public async Task<PortableConfigurationBackupRestoreResult> RestoreAsync(
        string archivePath,
        string pluginConfigurationDirectory,
        Func<string, CancellationToken, Task> protectRollback,
        CancellationToken cancellationToken)
    {
        var layout = ResolveLayout(pluginConfigurationDirectory);
        var operationRoot = CreateOperationRoot();
        var materializedArchive = Path.Combine(operationRoot, "materialized.dactbackup");
        var plaintextRollback = Path.Combine(operationRoot, "rollback.dactbackup");
        try
        {
            var extracted = await ExtractAsync(
                    archivePath,
                    layout,
                    operationRoot,
                    cancellationToken)
                .ConfigureAwait(false);
            await PreserveLocalMachinePathsAsync(
                    extracted.Directory,
                    layout,
                    cancellationToken)
                .ConfigureAwait(false);

            var cactbotPaths = CactbotUserDirectoryStorage.ScopePaths(layout.ConfigurationRoot, restoring: true, extracted.Directory);
            await CactbotUserDirectoryStorage.PreserveLocalPathAsync(extracted.Directory, layout.ConfigurationRoot, cactbotPaths, cancellationToken).ConfigureAwait(false);
            var scopePaths = MovedConfigScopes.Resolve(layout.PluginConfigurationDirectory, PortableScopes, cactbotPaths);

            PortableConfigurationArchiveService.EnsureArchiveOutsideScopes(archivePath, scopePaths);
            await archiveService.ExportAsync(
                    extracted.Directory,
                    materializedArchive,
                    PortableScopes,
                    cancellationToken)
                .ConfigureAwait(false);
            var restored = await archiveService.RestoreAsync(
                    materializedArchive,
                    layout.ConfigurationRoot,
                    plaintextRollback,
                    cancellationToken,
                    protectRollback,
                    scopePaths)
                .ConfigureAwait(false);
            return new PortableConfigurationBackupRestoreResult(
                restored.ScopeCount,
                restored.FileCount);
        }
        finally
        {
            TryDeleteDirectory(operationRoot);
        }
    }

    private async Task<ExtractedArchive> ExtractAsync(
        string archivePath,
        ConfigurationLayout layout,
        string operationRoot,
        CancellationToken cancellationToken)
    {
        var extractedDirectory = Path.Combine(operationRoot, "extracted");
        var inspection = await archiveService.ExtractVerifiedAsync(
                archivePath,
                layout.ConfigurationRoot,
                extractedDirectory,
                cancellationToken)
            .ConfigureAwait(false);
        ValidateProductScopes(inspection);
        return new ExtractedArchive(extractedDirectory, inspection);
    }

    private static void ValidateProductScopes(
        PortableConfigurationArchiveInspection inspection)
    {
        var actualScopes = inspection.Scopes
            .Select(static scope => scope.RelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (inspection.Scopes.Count != PortableScopes.Count ||
            !actualScopes.SetEquals(PortableScopes))
        {
            throw new InvalidDataException(
                "Configuration archive does not match the DACT backup whitelist.");
        }

        var mainConfiguration = inspection.Scopes.Single(scope =>
            scope.RelativePath.Equals(
                MainConfigurationFileName,
                StringComparison.OrdinalIgnoreCase));
        if (mainConfiguration.Kind != ArchiveScopeKind.File)
        {
            throw new InvalidDataException(
                "Configuration archive has no DACT main configuration.");
        }
    }

    private static async Task PreserveLocalMachinePathsAsync(
        string extractedRoot,
        ConfigurationLayout layout,
        CancellationToken cancellationToken)
    {
        var restoredConfigurationPath = Path.Combine(
            extractedRoot,
            MainConfigurationFileName);
        var restoredConfiguration = JObject.Parse(
            await File.ReadAllTextAsync(restoredConfigurationPath, cancellationToken)
                .ConfigureAwait(false));
        JObject? currentConfiguration = null;
        if (File.Exists(layout.MainConfigurationFile))
        {
            currentConfiguration = JObject.Parse(
                await File.ReadAllTextAsync(layout.MainConfigurationFile, cancellationToken)
                    .ConfigureAwait(false));
        }

        // Absolute paths and what the player allowed on this computer stay here. Everything
        // else remains the exact authenticated cloud snapshot, including third-party credentials.
        SetStringProperty(
            restoredConfiguration,
            "LogDirectory",
            ReadStringProperty(currentConfiguration, "LogDirectory")
            ?? Path.Combine(layout.PluginConfigurationDirectory, "logs", "ffxiv"));
        SetStringProperty(
            restoredConfiguration,
            "DebugLogDirectory",
            ReadStringProperty(currentConfiguration, "DebugLogDirectory") ?? string.Empty);
        SetStringProperty(
            restoredConfiguration,
            "ActPluginDirectory",
            ReadStringProperty(currentConfiguration, "ActPluginDirectory") ?? string.Empty);
        // The region override describes the game client on this computer. A backup made
        // beside a CN client must not pin an international one to the CN parser tables, or
        // the other way round; without a local choice the backup's override is dropped (Auto).
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "GameRegionMode");
        // Whether to download the core components was asked on this computer, and the tour for new
        // players belongs to the account that was registered here.
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "CoreComponents");
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "NewcomerTourPending");
        // Whoever controls the account or the server could otherwise use a backup to send this
        // computer's AI key to another address, or to let an ACT plugin run scripts and game
        // commands the player never allowed here. The AI key itself is never backed up, so a
        // new computer has to set the AI assistant up again anyway.
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "Ai");
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "ActPluginPermissions");
        KeepLocalProperty(restoredConfiguration, currentConfiguration, "TrustedGenericActPluginIds");

        await File.WriteAllTextAsync(
                restoredConfigurationPath,
                restoredConfiguration.ToString(Formatting.Indented),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? ReadStringProperty(JObject? document, string name)
    {
        if (document is null ||
            !document.TryGetValue(name, StringComparison.OrdinalIgnoreCase, out var token) ||
            token.Type != JTokenType.String)
        {
            return null;
        }
        return token.Value<string>();
    }

    private static void KeepLocalProperty(JObject restored, JObject? current, string name)
    {
        restored.Properties()
            .Where(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToList()
            .ForEach(property => property.Remove());
        if (current is not null && current.TryGetValue(name, StringComparison.OrdinalIgnoreCase, out var token))
            restored.Add(name, token.DeepClone());
    }

    private static void SetStringProperty(JObject document, string name, string value)
    {
        var property = document.Properties().FirstOrDefault(property =>
            property.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (property is null)
        {
            document.Add(name, value);
        }
        else
        {
            property.Value = value;
        }
    }

    private static async Task<PortableConfigurationBackupPreview> BuildPreviewAsync(
        string extractedRoot,
        string configurationRoot,
        PortableConfigurationArchiveInspection inspection,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? scopePaths = null)
    {
        var scopes = new List<PortableConfigurationScopePreview>();
        PortableConfigurationArchiveService.ValidateScopePaths(configurationRoot,
            inspection.Scopes.Select(scope => scope.RelativePath).ToArray(), scopePaths);
        foreach (var scope in inspection.Scopes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = GetPath(extractedRoot, scope.RelativePath);
            var target = PortableConfigurationArchiveService.ResolveScopePath(configurationRoot, scope.RelativePath, scopePaths);
            scopes.Add(await CompareScopeAsync(
                    scope.RelativePath,
                    scope.Kind,
                    source,
                    target,
                    cancellationToken)
                .ConfigureAwait(false));
        }

        return new PortableConfigurationBackupPreview(
            inspection.CreatedAtUtc,
            inspection.Files.Count,
            inspection.Files.Sum(static file => file.Length),
            scopes);
    }

    private static async Task<PortableConfigurationScopePreview> CompareScopeAsync(
        string relativePath,
        ArchiveScopeKind sourceKind,
        string source,
        string target,
        CancellationToken cancellationToken)
    {
        if (sourceKind == ArchiveScopeKind.Missing)
        {
            var removed = CountEntries(target);
            return new PortableConfigurationScopePreview(
                relativePath,
                sourceKind,
                AddedFiles: 0,
                ChangedFiles: 0,
                RemovedFiles: removed,
                UnchangedFiles: removed == 0 ? 1 : 0);
        }

        if (sourceKind == ArchiveScopeKind.File)
        {
            if (!File.Exists(target))
            {
                return new PortableConfigurationScopePreview(
                    relativePath,
                    sourceKind,
                    AddedFiles: 1,
                    ChangedFiles: 0,
                    RemovedFiles: Directory.Exists(target) ? CountEntries(target) : 0,
                    UnchangedFiles: 0);
            }

            var unchanged = await FilesEqualAsync(source, target, cancellationToken)
                .ConfigureAwait(false);
            return new PortableConfigurationScopePreview(
                relativePath,
                sourceKind,
                AddedFiles: 0,
                ChangedFiles: unchanged ? 0 : 1,
                RemovedFiles: 0,
                UnchangedFiles: unchanged ? 1 : 0);
        }

        var sourceFiles = EnumerateFilesSafely(source)
            .ToDictionary(
                file => NormalizeRelativePath(Path.GetRelativePath(source, file)),
                StringComparer.OrdinalIgnoreCase);
        var targetFiles = Directory.Exists(target)
            ? EnumerateFilesSafely(target).ToDictionary(
                file => NormalizeRelativePath(Path.GetRelativePath(target, file)),
                StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var changed = File.Exists(target) ? 1 : 0;
        var unchangedFiles = 0;
        foreach (var (path, sourceFile) in sourceFiles)
        {
            if (!targetFiles.TryGetValue(path, out var targetFile))
            {
                added++;
                continue;
            }

            if (await FilesEqualAsync(sourceFile, targetFile, cancellationToken)
                    .ConfigureAwait(false))
            {
                unchangedFiles++;
            }
            else
            {
                changed++;
            }
        }

        var removedFiles = targetFiles.Keys.Count(path => !sourceFiles.ContainsKey(path));
        if (sourceFiles.Count == 0 && !Directory.Exists(target))
        {
            added = 1;
        }
        else if (sourceFiles.Count == 0 && Directory.Exists(target) && targetFiles.Count == 0)
        {
            unchangedFiles = 1;
        }

        return new PortableConfigurationScopePreview(
            relativePath,
            sourceKind,
            added,
            changed,
            removedFiles,
            unchangedFiles);
    }

    private static IEnumerable<string> EnumerateFilesSafely(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            RejectReparsePoint(current);
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                RejectReparsePoint(entry);
                if (Directory.Exists(entry))
                {
                    pending.Push(entry);
                }
                else if (File.Exists(entry))
                {
                    files.Add(entry);
                }
            }
        }
        return files;
    }

    private static int CountEntries(string path)
    {
        if (File.Exists(path))
        {
            return 1;
        }
        if (!Directory.Exists(path))
        {
            return 0;
        }
        var files = EnumerateFilesSafely(path).Count();
        return Math.Max(files, 1);
    }

    private static async Task<bool> FilesEqualAsync(
        string left,
        string right,
        CancellationToken cancellationToken)
    {
        if (new FileInfo(left).Length != new FileInfo(right).Length)
        {
            return false;
        }

        var leftHash = await ComputeSha256Async(left, cancellationToken).ConfigureAwait(false);
        var rightHash = await ComputeSha256Async(right, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    private static async Task<byte[]> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private static ConfigurationLayout ResolveLayout(string pluginConfigurationDirectory)
    {
        var configurationDirectory = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(pluginConfigurationDirectory));
        if (!Path.GetFileName(configurationDirectory).Equals(
                ProductDirectoryName,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"DACT configuration directory must be named '{ProductDirectoryName}'.");
        }

        var root = Path.GetDirectoryName(configurationDirectory)
                   ?? throw new InvalidOperationException(
                       "DACT configuration directory has no parent directory.");
        return new ConfigurationLayout(
            root,
            configurationDirectory,
            Path.Combine(root, MainConfigurationFileName));
    }

    private static string EnsureArchiveOutsideConfigurationRoot(
        string configurationRoot,
        string archivePath)
    {
        var destination = Path.GetFullPath(archivePath);
        var rootPrefix = Path.TrimEndingDirectorySeparator(configurationRoot) +
                         Path.DirectorySeparatorChar;
        if (destination.Equals(configurationRoot, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Configuration archives must be stored outside the plugin configuration root.");
        }
        return destination;
    }

    private static string CreateOperationRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"DalamudActCompat-cloud-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string GetPath(string root, string relativePath)
        => Path.GetFullPath(Path.Combine(
            root,
            relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static string NormalizeRelativePath(string path)
        => path.Replace(Path.DirectorySeparatorChar, '/');

    private static void RejectReparsePoint(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException(
                $"Configuration preview cannot follow links or reparse points: {path}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Temporary plaintext must normally be removed, but cleanup failure must
            // not replace the restore result. The caller can report the leftover path.
        }
    }

    private sealed record ConfigurationLayout(
        string ConfigurationRoot,
        string PluginConfigurationDirectory,
        string MainConfigurationFile);

    private sealed record ExtractedArchive(
        string Directory,
        PortableConfigurationArchiveInspection Inspection);
}

// ContentFingerprint stays the same for identical settings, so the account program can tell
// whether anything changed since the last upload.
internal sealed record PortableConfigurationBackupExportResult(
    int ScopeCount,
    int FileCount,
    string ContentFingerprint,
    bool IsDefaultConfiguration);

internal sealed record PortableConfigurationBackupRestoreResult(
    int ScopeCount,
    int FileCount);

internal sealed record PortableConfigurationBackupPreview(
    DateTimeOffset CreatedAtUtc,
    int FileCount,
    long UncompressedBytes,
    IReadOnlyList<PortableConfigurationScopePreview> Scopes)
{
    public int AddedFiles => Scopes.Sum(static scope => scope.AddedFiles);

    public int ChangedFiles => Scopes.Sum(static scope => scope.ChangedFiles);

    public int RemovedFiles => Scopes.Sum(static scope => scope.RemovedFiles);

    public int UnchangedFiles => Scopes.Sum(static scope => scope.UnchangedFiles);
}

internal sealed record PortableConfigurationScopePreview(
    string RelativePath,
    ArchiveScopeKind SourceKind,
    int AddedFiles,
    int ChangedFiles,
    int RemovedFiles,
    int UnchangedFiles);
