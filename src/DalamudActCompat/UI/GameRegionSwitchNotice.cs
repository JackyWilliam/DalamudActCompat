using DalamudActCompat.Plugin;

namespace DalamudActCompat.UI;

// What the player reads after a game region switch, and how to bring back whatever stayed down.
internal static class GameRegionSwitchNotice
{
    internal static string Title(UiText text) => text.Get("游戏区域已切换", "Game region changed");

    internal static string Text(UiText text, GameRegionRefreshResult result)
    {
        var region = GameRegionSelector.FormatRegion(text, result.Region);
        return (result.ParserIsBack, result.HostsAreBack) switch
        {
            (true, true) => text.Format(
                $"已切换为 {region}；解析器和正在运行的扩展 Host 已刷新。",
                $"Switched to {region}; the parser and active extension Hosts were refreshed."),
            (false, true) => text.Format(
                $"已切换为 {region}；正在运行的扩展 Host 已刷新，但解析器没有恢复。请到「设置 · 解析器与诊断」点「重启解析器」。",
                $"Switched to {region}; the active extension Hosts were refreshed, but the parser did not come back. Click Restart parser under Settings · Parser and diagnostics."),
            (true, false) => text.Format(
                $"已切换为 {region}，但有扩展 Host 没有恢复。请到「运行状态」先重启共享 Host，再重启其他没有运行的 Host。",
                $"Switched to {region}, but an extension Host did not come back. In Runtime status, restart the shared Host first, then any other stopped Host."),
            (false, false) => text.Format(
                $"已切换为 {region}，但解析器和扩展 Host 都没有完全恢复。请到「设置 · 解析器与诊断」点「重启解析器」，再到「运行状态」先重启共享 Host，然后重启其他没有运行的 Host。",
                $"Switched to {region}, but neither the parser nor every extension Host came back. Click Restart parser under Settings · Parser and diagnostics. Then, in Runtime status, restart the shared Host first and any other stopped Host after it."),
        };
    }
}
