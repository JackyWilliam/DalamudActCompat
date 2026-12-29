namespace DalamudActCompat.CombatLogs;

// Whether a folder can take the raw logs, asked before it is saved and again when DACT starts.
internal static class CombatLogPath
{
    public static bool TryPrepare(string directory, out string normalizedDirectory, out string error)
    {
        normalizedDirectory = string.Empty;
        error = string.Empty;
        try
        {
            normalizedDirectory = Normalize(directory);
            Directory.CreateDirectory(normalizedDirectory);
            var probePath = Path.Combine(
                normalizedDirectory,
                $".dact-write-probe-{Guid.NewGuid():N}.tmp");
            // Creating a delete-on-close probe verifies the exact permission needed by ACT
            // without risking an existing user file or leaving test data in the log folder.
            using var probe = new FileStream(
                probePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            probe.WriteByte(0);
            return true;
        }
        catch (Exception ex) when (IsPathProblem(ex))
        {
            error = ex.Message;
            return false;
        }
    }

    // The saved setting may come from another PC or an edited file. A path that makes no sense
    // falls back to the default; problem then says why, for the log.
    public static string UsableOrDefault(string? configured, string defaultPath, out string? problem)
    {
        problem = null;
        try
        {
            return Normalize(string.IsNullOrWhiteSpace(configured) ? defaultPath : configured);
        }
        catch (Exception ex) when (IsPathProblem(ex))
        {
            problem = ex.Message;
            return defaultPath;
        }
    }

    private static string Normalize(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory.Trim()));
    }

    private static bool IsPathProblem(Exception exception)
        => exception is ArgumentException or
            NotSupportedException or
            IOException or
            UnauthorizedAccessException or
            System.Security.SecurityException;
}
