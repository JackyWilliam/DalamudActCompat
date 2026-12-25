using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Infrastructure.Storage;

// Host builds and resource packs both keep one directory per version, and updates only ever add
// to them. The callers decide which versions are still needed; this removes the rest without
// breaking a second game window that is still using one of them.
internal static class OldVersionDirectories
{
    private const string TrashDirectoryName = ".trash";

    public static void RemoveUnused(
        string root,
        string lockFileName,
        Func<IEnumerable<DirectoryInfo>> selectUnused,
        PluginLogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!Directory.Exists(root) || !Directory.EnumerateDirectories(root).Any())
            {
                return;
            }

            // Two game windows often load DACT at the same moment. Whoever comes second leaves
            // the work to the first instead of waiting: the next start cleans up anyway.
            using var gate = TryOpenExclusively(Path.Combine(root, lockFileName));
            if (gate is null)
            {
                return;
            }

            var trash = Path.Combine(root, TrashDirectoryName);
            EmptyTrash(trash);
            var removed = 0;
            var kept = 0;
            foreach (var directory in selectUnused().ToArray())
            {
                // Unload waits for this task, so it stops between two versions.
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (TryRemove(directory, trash))
                {
                    removed++;
                    EmptyTrash(trash);
                }
                else
                {
                    kept++;
                }
            }

            if (removed + kept > 0)
            {
                logger.Information(
                    $"Removed {removed} unused old version(s) under {root}; {kept} could not be removed yet and stay complete.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Disk space is the only thing at stake here; never let it affect the plugin.
            logger.Warning($"Old versions under {root} could not be cleaned up: {ex.Message}");
        }
    }

    private static bool TryRemove(DirectoryInfo directory, string trash)
    {
        // A linked directory holds files DACT did not put there.
        if (directory.LinkTarget is not null)
        {
            return false;
        }

        try
        {
            if (IsInUse(directory.FullName))
            {
                return false;
            }

            // One rename takes the whole version away. Deleting in place could be interrupted and
            // leave half a version under a name that is still looked up.
            Directory.CreateDirectory(trash);
            var moved = Path.Combine(trash, Guid.NewGuid().ToString("N"));
            Directory.Move(directory.FullName, moved);

            // Windows renames a directory even while a program inside it is running, so a Host
            // started since the check above only shows up here. It gets its directory back.
            if (IsInUse(moved))
            {
                Directory.Move(moved, directory.FullName);
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void EmptyTrash(string trash)
    {
        if (!Directory.Exists(trash))
        {
            return;
        }

        try
        {
            foreach (var directory in Directory.GetDirectories(trash))
            {
                if (!IsInUse(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }

            Directory.Delete(trash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Whatever is left is no longer any version's directory; the next start retries.
        }
    }

    // The files are opened for writing because that is what Windows refuses for a running program
    // or a loaded DLL. Opening them for reading succeeds even without sharing, since a running
    // program keeps its image mapped but holds no file handle.
    private static bool IsInUse(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            using var stream = TryOpenExclusively(file, FileMode.Open);
            if (stream is null)
            {
                return true;
            }
        }

        return false;
    }

    private static FileStream? TryOpenExclusively(string path, FileMode mode = FileMode.OpenOrCreate)
    {
        try
        {
            return new FileStream(path, mode, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
