using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.Encounters;

/// <summary>
/// The saved encounter files, newest first, for the pages that list them. Both pages used to
/// read the folder and every file's time again for each frame they drew.
/// </summary>
internal sealed class EncounterLogFileList(string directory, TimeProvider time)
{
    // A fight saved while the page is open shows up within this time.
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly KeptReady<IReadOnlyList<EncounterLogFile>, int> files =
        new(() => Scan(directory), static () => 0, time, RefreshInterval);

    public string Directory => directory;

    internal Task Refreshing => files.Refreshing;

    public IReadOnlyList<EncounterLogFile> Read() => files.Read();

    private static IReadOnlyList<EncounterLogFile> Scan(string directory)
    {
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            return new DirectoryInfo(directory).EnumerateFiles("*.json")
                .OrderByDescending(static file => file.LastWriteTimeUtc)
                .Select(static file => new EncounterLogFile(file.FullName, file.LastWriteTime.ToString("yyyy-MM-dd HH:mm")))
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The page says there are no logs, and the next refresh asks again.
            return [];
        }
    }
}

/// <param name="Written">When it was last written, as the pages show it.</param>
internal readonly record struct EncounterLogFile(string Path, string Written)
{
    public static bool Contains(IReadOnlyList<EncounterLogFile> files, string? path)
    {
        foreach (var file in files)
        {
            if (string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
