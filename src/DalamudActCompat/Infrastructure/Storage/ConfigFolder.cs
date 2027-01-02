namespace DalamudActCompat.Infrastructure.Storage;

/// <summary>Why a folder cannot take DACT's settings.</summary>
internal enum ConfigFolderProblem
{
    None,
    AlreadyThere,
    NotOnThisComputer,
    InsideItself,
    Occupied,
    NotWritable,
}

/// <summary>
/// Where DACT's settings folder really is, and where the player wants it. Everything that reads
/// settings (the parser, the Host programs, third-party extensions, the account program) knows the
/// folder by the path Dalamud gives DACT, and some save that path in their own files. So the path
/// never changes: a moved folder leaves a link behind at the old place.
///
/// The folder is in use as long as DACT runs, so a choice is only written down here.
/// <see cref="ConfigFolderMove"/> carries it out the next time DACT starts.
/// </summary>
internal sealed class ConfigFolder(string home)
{
    public const string FolderName = "DalamudActCompat";
    private const string RequestSuffix = ".pending-move";

    /// <summary>The path everything uses, whether or not the folder was moved.</summary>
    public string Home { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));

    // Beside the folder, not in it: the request is read before the folder is touched. And not in
    // DACT's settings file, which cloud backup carries to other computers.
    private string RequestFile => Home + RequestSuffix;

    public string Actual => DirectoryJunction.TargetOf(Home) ?? Home;

    public bool IsMoved => DirectoryJunction.TargetOf(Home) is not null;

    /// <summary>Moved to a place that is not there now, for example a drive that is not plugged in.</summary>
    public bool IsUnavailable => DirectoryJunction.TargetOf(Home) is { } target && !Directory.Exists(target);

    /// <summary>Where the folder goes the next time DACT starts, or null.</summary>
    public string? Requested
    {
        get
        {
            try
            {
                var path = File.Exists(RequestFile) ? File.ReadAllText(RequestFile).Trim() : string.Empty;
                return Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Writes down where the folder should go. A picked folder gets a DalamudActCompat folder in
    /// it, so the settings never mix with files that are already there.
    /// </summary>
    public ConfigFolderProblem Request(string picked)
    {
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked));
        if (!Path.GetFileName(target).Equals(FolderName, StringComparison.OrdinalIgnoreCase))
        {
            target = Path.Combine(target, FolderName);
        }

        if (IsSame(target, Home)) return RequestHome();

        // Cloud backup refuses every link but the one this move leaves at home. A new place that
        // is reached through another link would work and then quietly stop the backups.
        target = DirectoryJunction.WithoutLinks(target);
        if (IsSame(target, Actual)) return ConfigFolderProblem.AlreadyThere;
        if (!IsOnLocalDrive(target)) return ConfigFolderProblem.NotOnThisComputer;

        // Copying a folder into itself never ends, and its old place is about to become a link.
        if (IsInside(target, DirectoryJunction.WithoutLinks(Home))) return ConfigFolderProblem.InsideItself;
        if (!IsFree(target)) return ConfigFolderProblem.Occupied;
        if (!CanWriteBeside(target)) return ConfigFolderProblem.NotWritable;

        File.WriteAllText(RequestFile, target);
        return ConfigFolderProblem.None;
    }

    /// <summary>Writes down that the folder goes back to where Dalamud keeps plugin settings.</summary>
    public ConfigFolderProblem RequestHome()
    {
        if (!IsMoved)
        {
            // Already home, but a move that has not happened yet may still be written down.
            CancelRequest();
            return ConfigFolderProblem.AlreadyThere;
        }

        File.WriteAllText(RequestFile, Home);
        return ConfigFolderProblem.None;
    }

    public void CancelRequest() => File.Delete(RequestFile);

    internal static bool IsSame(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    internal static bool IsFree(string directory)
        => !File.Exists(directory) && (!Directory.Exists(directory) || !Directory.EnumerateFileSystemEntries(directory).Any());

    private static bool IsInside(string path, string folder)
        => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // Windows links folders only to places on the same computer, not to shared folders.
    private static bool IsOnLocalDrive(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        return new DriveInfo(root) is { IsReady: true, DriveType: DriveType.Fixed or DriveType.Removable };
    }

    private static bool CanWriteBeside(string target)
    {
        try
        {
            var parent = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(parent);
            var probe = Path.Combine(parent, $".dact-write-probe-{Guid.NewGuid():N}");
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
