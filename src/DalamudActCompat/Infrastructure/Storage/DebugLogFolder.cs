namespace DalamudActCompat.Infrastructure.Storage;

/// <summary>
/// The folder for diagnostic logs and the saved JSON of each fight. Nothing keeps a file open in
/// it, so another folder is used from the next file on. Files already written stay where they are.
/// </summary>
internal sealed class DebugLogFolder(PluginPaths paths, Action<string> writeSetting, Func<bool> trySaveSettings)
{
    public string Current => paths.LogDirectory;

    public bool IsDefault => paths.LogDirectory.Equals(paths.DefaultLogDirectory, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns false when the setting could not be written to disk; the old folder stays in use.</summary>
    public bool TryUse(string directory)
    {
        var previous = paths.LogDirectory;
        Apply(directory);
        if (trySaveSettings()) return true;
        Apply(previous);
        return false;
    }

    public bool TryUseDefault() => TryUse(paths.DefaultLogDirectory);

    private void Apply(string directory)
    {
        paths.SetLogDirectory(directory);
        // Empty means default, so the setting keeps following the default folder.
        writeSetting(IsDefault ? string.Empty : paths.LogDirectory);
    }
}
