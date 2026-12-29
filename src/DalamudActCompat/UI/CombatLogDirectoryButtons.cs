using DalamudActCompat.CombatLogs;
using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.UI;

// What the log folder buttons on the settings and home pages do when they are clicked.
internal sealed class CombatLogDirectoryButtons(
    CombatLogDirectory directory,
    CombatLogDirectoryChange change,
    Action<string, Action<bool, string>> pickFolder,
    Action<string> showInExplorer,
    UiText text,
    PluginLogger logger)
{
    public string Open()
    {
        // The folder that is written to now, which is where the player finds tonight's logs.
        var active = directory.Active;
        showInExplorer(active);
        logger.Information($"Opened FFLogs log directory '{active}' (saved directory: '{directory.Saved}').");
        return active;
    }

    public void Choose(Action<bool, string> reportResult)
        => pickFolder(
            text.Get("选择 FFLogs 上传日志目录", "Choose FFLogs upload log directory"),
            (chosen, folder) =>
            {
                if (chosen && !string.IsNullOrWhiteSpace(folder)) Use(folder, reportResult);
            });

    public void ResetToDefault(Action<bool, string> reportResult) => Use(directory.Default, reportResult);

    internal void Use(string folder, Action<bool, string> reportResult)
        => change.Apply(folder, report =>
        {
            var (success, message) = CombatLogChangeNotice.Describe(text, report);
            reportResult(success, message);
        });
}
