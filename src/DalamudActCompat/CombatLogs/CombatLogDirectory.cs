using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.CombatLogs;

// Knows which folder the raw logs for FFLogs go to: the one the player saved, and the one that is
// really written to, which can be another one while a change waits for the parser to restart.
internal sealed class CombatLogDirectory(
    string defaultPath,
    Func<string> readSetting,
    Action<string> writeSetting,
    Func<bool> trySaveSettings,
    Func<string?> writerPath)
{
    public string Default => defaultPath;

    public string Saved
    {
        get
        {
            var saved = readSetting();
            return string.IsNullOrWhiteSpace(saved) ? defaultPath : saved;
        }
    }

    public string Active => writerPath() ?? Saved;

    // Returns false when the setting could not be written to disk; the folder before stays saved.
    public bool TrySave(string path)
    {
        var previous = Saved;
        writeSetting(path);
        if (trySaveSettings())
        {
            return true;
        }
        writeSetting(previous);
        return false;
    }

    // The setting may come from another PC or an edited file. Returns whether it had to be changed;
    // saving is left to the caller, which has more to save at startup.
    public bool Repair(PluginLogger logger)
    {
        var usable = CombatLogPath.UsableOrDefault(readSetting(), defaultPath, out var problem);
        if (problem is not null)
        {
            logger.Warning($"Configured FFLogs upload log directory is invalid; using the default directory. {problem}");
        }
        if (string.Equals(readSetting(), usable, StringComparison.Ordinal))
        {
            return false;
        }
        writeSetting(usable);
        return true;
    }
}
