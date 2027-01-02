using DalamudActCompat.CombatLogs;
using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.UI;

/// <summary>What became of a click: shown under the folder it was about.</summary>
internal delegate void FolderReport(bool success, string message);

/// <summary>
/// One folder the player can move, as 设置 · 数据与日志 lists it. Each folder is changed in its own
/// way (at once, after the parser restarts, or when DACT starts again); the page does not need to know.
/// </summary>
internal interface IFolderChoice
{
    /// <summary>Stays the same for a folder in every language.</summary>
    string Id { get; }

    string Name { get; }

    string Path { get; }

    bool IsDefault { get; }

    /// <summary>What will change later, or null. Such a change can still be taken back.</summary>
    string? Waiting { get; }

    /// <summary>What happens to the files that are there now.</summary>
    string Explanation { get; }

    void Open();

    void Choose(FolderReport report);

    void RestoreDefault(FolderReport report);

    void CancelWaiting();
}

/// <summary>The raw logs for FFLogs. Changing them restarts a running parser.</summary>
internal sealed class CombatLogFolderChoice(CombatLogDirectory directory, CombatLogDirectoryButtons buttons, UiText text) : IFolderChoice
{
    public string Id => "combat-log";

    public string Name => text.Get("战斗日志（上传 FFLogs 用）", "Combat logs (for FFLogs uploads)");

    public string Path => directory.Saved;

    public bool IsDefault => directory.Saved.Equals(directory.Default, StringComparison.OrdinalIgnoreCase);

    public string? Waiting => null;

    public string Explanation => text.Get(
        "只影响以后写的日志，旧日志留在原处。解析器会自动重启，战斗中切换可能截断当前战斗。",
        "Only affects logs written from now on; existing logs stay where they are. The parser restarts by itself, which may split a fight in progress.");

    public void Open() => buttons.Open();

    public void Choose(FolderReport report) => buttons.Choose(new Action<bool, string>(report));

    public void RestoreDefault(FolderReport report) => buttons.ResetToDefault(new Action<bool, string>(report));

    public void CancelWaiting()
    {
    }
}

/// <summary>Diagnostic logs and the JSON of each fight. Used from the next file on.</summary>
internal sealed class DebugLogFolderChoice(
    DebugLogFolder folder,
    PrepareLogFolder prepareFolder,
    Action<string, Action<bool, string>> pickFolder,
    Action<string> showInExplorer,
    UiText text) : IFolderChoice
{
    public string Id => "debug-log";

    public string Name => text.Get("调试日志和战斗 JSON", "Debug logs and fight JSON");

    public string Path => folder.Current;

    public bool IsDefault => folder.IsDefault;

    public string? Waiting => null;

    public string Explanation => text.Get(
        "只影响以后写的文件，旧文件留在原处，也不再自动清理。",
        "Only affects files written from now on; existing files stay where they are and are no longer cleaned up.");

    public void Open() => showInExplorer(folder.Current);

    public void Choose(FolderReport report)
        => pickFolder(text.Get("选择调试日志文件夹", "Choose the debug log folder"), (chosen, picked) =>
        {
            if (!chosen || string.IsNullOrWhiteSpace(picked)) return;
            if (!prepareFolder(picked, out var usable, out var problem))
            {
                report(false, text.Format($"这个文件夹不能用：{problem}", $"This folder cannot be used: {problem}"));
                return;
            }

            Report(folder.TryUse(usable), report);
        });

    public void RestoreDefault(FolderReport report) => Report(folder.TryUseDefault(), report);

    public void CancelWaiting()
    {
    }

    private void Report(bool saved, FolderReport report)
        => report(saved, saved
            ? text.Get("已更改，之后的文件会写到这里。", "Changed. New files are written here.")
            : text.Get("设置没有保存成功，还在用原来的文件夹。", "The setting could not be saved; the previous folder is still in use."));
}

/// <summary>DACT's settings. They are in use while DACT runs, so the move waits for the next start.</summary>
internal sealed class ConfigFolderChoice(
    ConfigFolder folder,
    Action<string, Action<bool, string>> pickFolder,
    Action<string> showInExplorer,
    UiText text) : IFolderChoice
{
    // The page asks every frame, and only the buttons here change the answer while DACT runs.
    private (string Path, bool IsMoved, string? Requested) known = Read(folder);

    public string Id => "config";

    public string Name => text.Get("配置和数据", "Settings and data");

    public string Path => known.Path;

    public bool IsDefault => !known.IsMoved;

    public string? Waiting => known.Requested is { } target
        ? text.Format($"下次打开 DACT 时搬到：{target}", $"Moves the next time DACT opens: {target}")
        : null;

    public string Explanation => text.Get(
        "下次打开 DACT 时连同里面的文件一起搬过去，原来的文件夹改名留着，不会删。",
        "Moves with everything in it the next time DACT opens. The old folder is renamed and kept, not deleted.");

    public void Open() => showInExplorer(known.Path);

    public void Choose(FolderReport report)
        => pickFolder(text.Get("选择放配置和数据的文件夹", "Choose where settings and data go"), (chosen, picked) =>
        {
            if (chosen && !string.IsNullOrWhiteSpace(picked)) Ask(() => folder.Request(picked), report);
        });

    public void RestoreDefault(FolderReport report) => Ask(folder.RequestHome, report);

    public void CancelWaiting()
    {
        folder.CancelRequest();
        known = Read(folder);
    }

    private void Ask(Func<ConfigFolderProblem> request, FolderReport report)
    {
        try
        {
            // When it worked, the line that says what is waiting says it all.
            var problem = Describe(request());
            known = Read(folder);
            report(problem is null, problem ?? string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            report(false, text.Format($"这个文件夹不能用：{ex.Message}", $"This folder cannot be used: {ex.Message}"));
        }
    }

    private static (string, bool, string?) Read(ConfigFolder folder) => (folder.Actual, folder.IsMoved, folder.Requested);

    private string? Describe(ConfigFolderProblem problem) => problem switch
    {
        ConfigFolderProblem.None => null,
        ConfigFolderProblem.AlreadyThere => text.Get("现在就在这里，不用搬。", "It is already there."),
        ConfigFolderProblem.NotOnThisComputer => text.Get(
            "只能放在这台电脑的硬盘上，不能放在网络位置。", "It has to be on a drive of this computer, not on a network location."),
        ConfigFolderProblem.InsideItself => text.Get(
            "不能搬进它自己里面，换一个文件夹。", "It cannot move into itself. Choose another folder."),
        ConfigFolderProblem.Occupied => text.Get(
            "那里已经有一个装着东西的 DalamudActCompat 文件夹，换一个位置。",
            "There already is a DalamudActCompat folder with files in it. Choose another place."),
        _ => text.Get("这个文件夹写不进去，换一个位置。", "This folder cannot be written to. Choose another place."),
    };
}
