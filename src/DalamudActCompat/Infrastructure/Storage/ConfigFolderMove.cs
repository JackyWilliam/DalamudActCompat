namespace DalamudActCompat.Infrastructure.Storage;

internal enum ConfigFolderMoveStep
{
    Moved,
    NoRoom,
    InUse,
    Failed,

    /// <summary>The last move was cut off by a power cut or a crash and has been taken back.</summary>
    Undone,
}

/// <param name="Now">Where the settings are after this.</param>
/// <param name="LeftBehind">The copy at the old place, which is kept; null when nothing was moved.</param>
internal sealed record ConfigFolderMoveReport(ConfigFolderMoveStep Step, string Now, string? LeftBehind = null, string? Detail = null);

/// <summary>
/// The settings are complete but not where DACT looks for them, and they could not be put back.
/// DACT must not start now: it would create empty settings in their place.
/// </summary>
internal sealed class ConfigFolderStrandedException(string settings, Exception cause)
    : Exception($"The settings are in {settings}.", cause)
{
    public string Settings { get; } = settings;
}

/// <summary>
/// Another game window is still moving the folder. What this window wrote there now would be
/// missing in the new place, so DACT must not start before it is done.
/// </summary>
internal sealed class ConfigFolderBusyException(Exception cause) : Exception("Another window is moving the settings.", cause);

/// <summary>
/// Moves DACT's settings folder before anything has opened it. The settings are copied first and
/// the old folder is only renamed, never deleted: whatever goes wrong, the settings are still
/// complete at the old place and DACT starts from there.
/// </summary>
/// <param name="patience">How long files may still be held by the DACT that was just closed.</param>
/// <param name="queueTime">How long another game window may take to finish moving the same folder.</param>
internal sealed class ConfigFolderMove(ConfigFolder folder, TimeSpan patience, TimeSpan queueTime)
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    // What will stand at home after the swap: a link, or the settings on their way back. It only
    // gets this name when it is complete.
    private string Replacement => folder.Home + ".incoming";

    private string Unfinished => folder.Home + ".copying";

    private string TurnFile => folder.Home + ".move-lock";

    // Written before the swap: where the old folder steps aside to. It is only there while a swap is
    // not finished, which a power cut or a crash can make the last thing that happened.
    private string SwapNote => folder.Home + ".swapping";

    private string AsidePrefix => folder.Home + ".old-";

    /// <summary>Carries out what was asked for, or returns null when there was nothing to do.</summary>
    public ConfigFolderMoveReport? Run()
    {
        // Most starts end here, without touching anything.
        if (folder.Requested is null && !File.Exists(SwapNote) && !File.Exists(TurnFile)) return null;

        // Two game windows can start at the same time. The second one waits and then finds the
        // work done, instead of taking the first one's half-finished swap for a power cut.
        using var turn = WaitForTurn();
        try
        {
            if (UndoInterruptedSwap() is { } undone) return undone;
            if (folder.Requested is not { } target) return null;

            // Before trying: a move that cannot work must not hold up every start from now on.
            folder.CancelRequest();
            return ConfigFolder.IsSame(target, folder.Actual) ? null : MoveTo(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var step = IsSharingProblem(ex) ? ConfigFolderMoveStep.InUse : ConfigFolderMoveStep.Failed;
            return new ConfigFolderMoveReport(step, folder.Actual, Detail: ex.Message);
        }
    }

    private FileStream WaitForTurn()
    {
        try
        {
            return Within(queueTime, () => new FileStream(
                TurnFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigFolderBusyException(ex);
        }
    }

    // Between the two renames of a swap nothing is at home. If DACT stopped right there, the old
    // folder is put back rather than the new one put in place: the copy was written moments before,
    // and after a power cut its files can be empty although their names are there.
    private ConfigFolderMoveReport? UndoInterruptedSwap()
    {
        if (!File.Exists(SwapNote)) return null;
        var aside = ReadSwapNote();

        // Only between the two renames are both there: before, the old folder is still at home, and
        // after, the replacement is. What is at home right now says nothing. Dalamud creates a
        // missing folder again, and another window may have written into it.
        if (!aside.StartsWith(AsidePrefix, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(aside) || !Directory.Exists(Replacement))
        {
            DropSwapNote();
            return null;
        }

        // The copy at the new place is not needed any more, but it is the player's to delete.
        var copy = DirectoryJunction.TargetOf(Replacement);
        PutBack(aside);

        // On the way home the old folder can be a link to a drive that is not there now. Then the
        // copy beside it is the only one within reach.
        if (!folder.IsUnavailable) Discard(Replacement);
        return new ConfigFolderMoveReport(ConfigFolderMoveStep.Undone, folder.Actual, LeftBehind: copy);
    }

    private ConfigFolderMoveReport MoveTo(string target)
    {
        var source = folder.Actual;
        var goesHome = ConfigFolder.IsSame(target, folder.Home);
        if (!HasRoomFor(source, target)) return new ConfigFolderMoveReport(ConfigFolderMoveStep.NoRoom, source);
        if (!goesHome && !ConfigFolder.IsFree(target)) throw new IOException($"Not empty: {target}");

        Discard(Replacement);
        Discard(Unfinished);
        var copy = goesHome ? Unfinished : target;
        try
        {
            Within(patience, () => Copy(source, copy));
            if (goesHome) Within(patience, () => Directory.Move(copy, Replacement));
            else DirectoryJunction.Create(Replacement, target);
            return new ConfigFolderMoveReport(ConfigFolderMoveStep.Moved, target, LeftBehind: Swap(source));
        }
        catch (Exception ex) when (ex is not ConfigFolderStrandedException)
        {
            // Only what this attempt made, and only because the old folder is back in its place.
            Discard(Replacement);
            if (!ConfigFolder.IsSame(folder.Actual, copy)) Discard(copy);
            throw;
        }
    }

    // Returns where the old settings are kept.
    private string Swap(string source)
    {
        var wasMoved = folder.IsMoved;
        var aside = UnusedAsideName();
        WriteSwapNote(aside);
        try
        {
            Within(patience, () => Directory.Move(folder.Home, aside));
        }
        catch
        {
            DropSwapNote();
            throw;
        }

        try
        {
            Within(patience, () => Directory.Move(Replacement, folder.Home));
        }
        catch
        {
            PutBack(aside);
            throw;
        }

        // From here on the new folder is in use. Nothing below may fail, or it would be taken for a
        // move that did not work and be cleaned up.
        DropSwapNote();
        if (!wasMoved) return aside;

        // That was only the old link. The settings it stood for are still where they were.
        Discard(aside);
        return source;
    }

    private void PutBack(string aside)
    {
        try
        {
            Within(patience, () =>
            {
                // An empty folder Dalamud made in the meantime is nothing to lose. What another window
                // wrote there steps aside as well, under a name of its own.
                if (Directory.Exists(folder.Home))
                {
                    if (ConfigFolder.IsFree(folder.Home)) Directory.Delete(folder.Home, recursive: false);
                    else Directory.Move(folder.Home, UnusedAsideName());
                }

                Directory.Move(aside, folder.Home);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigFolderStrandedException(aside, ex);
        }

        DropSwapNote();
    }

    // A note that stays does no harm: the next start sees that the settings are there and drops it.
    private void DropSwapNote()
    {
        try
        {
            File.Delete(SwapNote);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Without the note nobody knows which folder holds the settings, and starting would bury them.
    private string ReadSwapNote()
    {
        try
        {
            return Within(patience, () => File.ReadAllText(SwapNote).Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigFolderStrandedException(Path.GetDirectoryName(folder.Home)!, ex);
        }
    }

    // Straight to the disk: the note is worth nothing if the power cut takes it along.
    private void WriteSwapNote(string aside)
    {
        using var stream = new FileStream(SwapNote, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(System.Text.Encoding.UTF8.GetBytes(aside));
        stream.Flush(flushToDisk: true);
    }

    private string UnusedAsideName()
    {
        var name = $"{AsidePrefix}{DateTime.Now:yyyyMMdd-HHmmss}";
        var unused = name;
        for (var number = 2; Directory.Exists(unused) || File.Exists(unused); number++) unused = $"{name}-{number}";
        return unused;
    }

    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copied = Path.Combine(target, Path.GetRelativePath(source, file));
            // A second try meets its own copies, and a copy of a read-only file (Git keeps many in a
            // cactbot user folder) is read-only too.
            if (File.Exists(copied)) File.SetAttributes(copied, FileAttributes.Normal);
            File.Copy(file, copied, overwrite: true);

            // A removable drive can report success and still be full or gone.
            if (new FileInfo(copied).Length != new FileInfo(file).Length) throw new IOException($"Incomplete copy: {copied}");
            WriteThrough(copied);
        }
    }

    // Windows writes copied files a little later. With the power gone in between, DACT would open
    // settings whose files have their names and sizes but nothing in them.
    private static void WriteThrough(string file)
    {
        var attributes = File.GetAttributes(file);
        var readOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        if (readOnly) File.SetAttributes(file, FileAttributes.Normal);
        using (var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Write)) RandomAccess.FlushToDisk(handle);
        if (readOnly) File.SetAttributes(file, attributes);
    }

    // Helper programs of the DACT that was just closed can hold files for a moment longer. Another
    // game window with DACT holds them for good, and then this gives up.
    private static T Within<T>(TimeSpan limit, Func<T> action)
    {
        var until = DateTime.UtcNow + limit;
        while (true)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (IsSharingProblem(ex) && DateTime.UtcNow < until)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    private static void Within(TimeSpan limit, Action action)
        => Within(limit, () =>
        {
            action();
            return true;
        });

    // Renaming a folder with an open file in it is reported as "access denied", not as sharing.
    private static bool IsSharingProblem(Exception ex)
        => ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is 5 or 32 or 33);

    private static bool HasRoomFor(string source, string target)
    {
        var needed = new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories).Sum(static file => file.Length);
        return new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace > needed;
    }

    // Removes a folder this class made. A link is removed without what it stands for.
    private static void Discard(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            if (DirectoryJunction.TargetOf(directory) is not null)
            {
                DirectoryJunction.Remove(directory);
                return;
            }

            // Copies of read-only files are read-only, and Windows does not delete those.
            var everything = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(directory, "*", everything)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unfinished copy left behind costs space but is never read.
        }
    }
}
