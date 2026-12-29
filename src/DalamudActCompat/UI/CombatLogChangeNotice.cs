using DalamudActCompat.CombatLogs;

namespace DalamudActCompat.UI;

// What the player reads after each step of a log folder change, and whether it is good news.
internal static class CombatLogChangeNotice
{
    internal static (bool Success, string Message) Describe(UiText text, CombatLogChangeReport report) => report.Step switch
    {
        CombatLogChangeStep.Busy => (false,
            text.Get("日志目录正在切换，请稍后重试。", "The log directory is changing; please try again shortly.")),
        CombatLogChangeStep.Unusable => (false,
            $"{text.Get("目录不可用：", "Directory unavailable: ")}{report.Detail}"),
        CombatLogChangeStep.AlreadyInUse => (true,
            text.Get("当前已经使用这个目录。", "This directory is already in use.")),
        CombatLogChangeStep.NotSaved => (false,
            text.Get("保存目录失败，仍使用原目录。", "Could not save the directory; the previous directory is still in use.")),
        CombatLogChangeStep.SavedForNextStart => (true,
            text.Get("目录已保存，将在下次启动解析器时生效。", "Directory saved; it will take effect the next time the parser starts.")),
        CombatLogChangeStep.Restarting => (true,
            text.Get("目录已保存，正在重启解析器。", "Directory saved; restarting the parser.")),
        CombatLogChangeStep.Changed => (true,
            text.Get("目录已更改，解析器已重启。", "Directory changed and the parser restarted.")),
        CombatLogChangeStep.ParserNotBack => (false,
            text.Get("目录已保存，但解析器没有恢复；请查看上方状态。", "Directory saved, but the parser did not recover; check the status above.")),
        CombatLogChangeStep.AccessEnded => (false,
            text.Get("目录已保存，但当前无权启动解析器；尚未切换写入目录。",
                "Directory saved, but parser access is unavailable; the active writer has not switched.")),
        CombatLogChangeStep.Cancelled => (false,
            text.Get("目录已保存，但解析器重启被取消。", "Directory saved, but parser restart was cancelled.")),
        CombatLogChangeStep.Unloading => (false,
            text.Get("目录已保存，但插件正在退出，未重启解析器。",
                "Directory saved, but the plugin is shutting down; parser restart was not started.")),
        CombatLogChangeStep.RestartFailed => (false,
            text.Get("目录已保存，但解析器重启失败；可重新选择同一目录重试。打开日志仍以实际写入目录为准。",
                "Directory saved, but restart failed; select the same directory to retry. Open logs uses the active writer directory.")),
        _ => throw new ArgumentOutOfRangeException(nameof(report), report.Step, null),
    };
}
