using Dalamud.Plugin;

namespace DalamudActCompat.Infrastructure.Storage;

public sealed class PluginPaths
{
    public PluginPaths(IDalamudPluginInterface pluginInterface, string? actPluginDirectory = null)
        : this(pluginInterface.ConfigDirectory.FullName, actPluginDirectory)
    {
    }

    public PluginPaths(string configDirectory, string? actPluginDirectory = null)
    {
        ConfigDirectory = Path.GetFullPath(configDirectory);
        HistoryFile = Path.Combine(ConfigDirectory, "encounters.json");
        ProgressionFile = Path.Combine(ConfigDirectory, "progression.json");
        DefaultLogDirectory = Path.Combine(ConfigDirectory, "logs");
        LogDirectory = DefaultLogDirectory;
        // Always the default's: the player chooses the folder for raw logs on its own.
        CombatLogDirectory = Path.Combine(DefaultLogDirectory, "ffxiv");
        FflogsCacheFile = Path.Combine(ConfigDirectory, "fflogs-estimates.json");
        HostDirectory = Path.Combine(ConfigDirectory, "host");
        ActPluginDirectory = string.IsNullOrWhiteSpace(actPluginDirectory)
            ? Path.Combine(ConfigDirectory, "act-plugins")
            : Path.GetFullPath(actPluginDirectory);
        CactbotDirectory = Path.Combine(ConfigDirectory, "cactbot");
        PluginStagingDirectory = Path.Combine(ConfigDirectory, ".plugin-staging");
        PluginBackupDirectory = Path.Combine(ConfigDirectory, "plugin-backups");
        BundledPluginUpdateCacheDirectory = Path.Combine(
            ConfigDirectory,
            "bundled-plugin-updates");
        ResourcePackCacheDirectory = Path.Combine(ConfigDirectory, "resource-packs");
        AiKeyFile = Path.Combine(ConfigDirectory, "ai-key.dat");
        AiKeyDirectory = Path.Combine(ConfigDirectory, "ai-keys");
        FflogsUploadCredentialFile = Path.Combine(ConfigDirectory, "fflogs-upload.dat");
        FflogsParserCacheDirectory = Path.Combine(ConfigDirectory, "fflogs-parser");
        CloudRollbackDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DalamudActCompat",
            "CloudRollbacks");
    }

    public string ConfigDirectory { get; }

    public string HistoryFile { get; }

    // 战斗记录 · 开荒进度; kept apart from encounters.json because the history limit would
    // otherwise cut a long progression down to the last few pulls.
    public string ProgressionFile { get; }

    public string DefaultLogDirectory { get; }

    public string LogDirectory { get; private set; }

    public string CombatLogDirectory { get; }

    public string EncounterLogDirectory => Path.Combine(LogDirectory, "encounters");

    public string FflogsCacheFile { get; }

    public string HostDirectory { get; }

    public string ActPluginDirectory { get; private set; }

    public string CactbotDirectory { get; }

    public string PluginStagingDirectory { get; }

    public string PluginBackupDirectory { get; }

    public string BundledPluginUpdateCacheDirectory { get; }

    public string ResourcePackCacheDirectory { get; }

    // The AI 助手 API key, DPAPI-protected for the current Windows user.
    // The single-key file of builds before per-provider keys; only read to migrate it.
    public string AiKeyFile { get; }

    public string AiKeyDirectory { get; }

    public string FflogsUploadCredentialFile { get; }

    // The FF Logs parser script the upload helper downloads; refreshed daily by the helper.
    public string FflogsParserCacheDirectory { get; }

    public string CloudRollbackDirectory { get; }

    public void SetActPluginDirectory(string directory)
        => ActPluginDirectory = Path.GetFullPath(directory);

    public void SetLogDirectory(string directory)
        => LogDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(CombatLogDirectory);
        Directory.CreateDirectory(EncounterLogDirectory);
        Directory.CreateDirectory(HostDirectory);
        Directory.CreateDirectory(ActPluginDirectory);
        Directory.CreateDirectory(CactbotDirectory);
        Directory.CreateDirectory(PluginStagingDirectory);
        Directory.CreateDirectory(PluginBackupDirectory);
        Directory.CreateDirectory(BundledPluginUpdateCacheDirectory);
        Directory.CreateDirectory(ResourcePackCacheDirectory);
        Directory.CreateDirectory(CloudRollbackDirectory);
    }
}
