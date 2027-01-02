using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.UI;

/// <summary>Says how moving the settings folder ended, once DACT is up again.</summary>
internal static class ConfigFolderMoveNotice
{
    public static (bool Success, string Message) Describe(UiText text, ConfigFolderMoveReport report) => report.Step switch
    {
        ConfigFolderMoveStep.Moved => (true, text.Format(
            $"DACT 的配置和数据已经搬到 {report.Now}。原来的还留在 {report.LeftBehind}，确认没问题后可以自己删。",
            $"DACT's settings and data are now in {report.Now}. The old ones are still in {report.LeftBehind}; delete them yourself once everything works.")),
        ConfigFolderMoveStep.NoRoom => (false, text.Format(
            $"那块硬盘的空间不够，没有搬。DACT 还在用 {report.Now}。",
            $"That drive does not have enough room, so nothing was moved. DACT still uses {report.Now}.")),
        ConfigFolderMoveStep.InUse => (false, text.Format(
            $"文件夹正在被使用，没有搬成，DACT 还在用 {report.Now}。如果开着另一个游戏窗口，先关掉它，再到设置里选一次。",
            $"The folder is in use, so nothing was moved and DACT still uses {report.Now}. If another game window is open, close it and choose the folder again in the settings.")),
        ConfigFolderMoveStep.Undone when report.LeftBehind is { } copy => (false, text.Format(
            $"上次搬配置和数据时中断了，已经退回 {report.Now}，没有丢东西。想再搬一次，先把 {copy} 删掉，再到设置里选。",
            $"The last move of settings and data was cut off. They are back in {report.Now} and nothing was lost. To try again, delete {copy} first, then choose the folder in the settings.")),
        ConfigFolderMoveStep.Undone => (false, text.Format(
            $"上次搬配置和数据时中断了，已经退回 {report.Now}，没有丢东西。",
            $"The last move of settings and data was cut off. They are back in {report.Now} and nothing was lost.")),
        _ => (false, text.Format(
            $"没有搬成，DACT 还在用 {report.Now}。原因：{report.Detail}",
            $"Nothing was moved and DACT still uses {report.Now}. Reason: {report.Detail}")),
    };
}
