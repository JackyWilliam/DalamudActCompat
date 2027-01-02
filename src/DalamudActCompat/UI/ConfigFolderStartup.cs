using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;
using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.UI;

/// <summary>
/// What DACT does about its settings folder before it opens anything in it: carry out a move the
/// player asked for, and stop with an explanation when the folder is on a drive that is missing.
/// </summary>
internal sealed class ConfigFolderStartup(
    ConfigFolder folder,
    UiText text,
    INotificationManager notifications,
    Action<string> printToChat,
    PluginLogger logger)
{
    // How long helper programs of the DACT that was just closed may still take to let go.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // A second game window waits while the first one copies, which can be a few hundred megabytes.
    private static readonly TimeSpan QueueTime = TimeSpan.FromMinutes(5);

    public void Run()
    {
        if (folder.IsUnavailable) throw Unavailable();

        // Copying takes a while and DACT shows nothing until it is done.
        if (folder.Requested is { } target)
        {
            Notify(text.Format($"正在把配置和数据搬到 {target}，搬完会自动打开。", $"Moving settings and data to {target}. DACT opens when it is done."),
                NotificationType.Info);
        }

        if (Move() is not { } report) return;

        // Taking an interrupted move back can bring back a link to a drive that is not there.
        if (folder.IsUnavailable) throw Unavailable();
        var (success, message) = ConfigFolderMoveNotice.Describe(text, report);
        logger.Information($"Settings folder move: {report}");
        Notify(message, success ? NotificationType.Success : NotificationType.Error);
    }

    private ConfigFolderMoveReport? Move()
    {
        try
        {
            return new ConfigFolderMove(folder, Patience, QueueTime).Run();
        }
        catch (ConfigFolderBusyException)
        {
            throw StillBusy();
        }
        catch (ConfigFolderStrandedException ex)
        {
            throw Stop(text.Format(
                $"DACT 的配置和数据现在在 {ex.Settings}，一个都没丢，但没能放回原来的位置，所以先不打开。关掉其他游戏窗口，再重新打开 DACT，它会自己放回去。",
                $"DACT's settings and data are in {ex.Settings}. Nothing was lost, but they could not be put back in their place, so DACT does not open for now. Close other game windows and open DACT again; it puts them back by itself."));
        }
    }

    private InvalidOperationException StillBusy()
        => Stop(text.Get(
            "另一个游戏窗口正在搬 DACT 的配置和数据。等它搬完，再在这个窗口里重新打开 DACT。",
            "Another game window is moving DACT's settings and data. Open DACT in this window again once it is done."));

    // Starting with an empty folder instead would look as if every setting had been lost.
    private InvalidOperationException Unavailable()
        => Stop(text.Format(
            $"DACT 的配置和数据放在 {folder.Actual}，现在找不到这个文件夹。接上那块硬盘后重新打开 DACT。如果不要那些数据了，把 {folder.Home} 删掉再打开，DACT 会从头开始。",
            $"DACT's settings and data are in {folder.Actual}, which cannot be found. Connect that drive and open DACT again. If you no longer need the data, delete {folder.Home} and open DACT to start over."));

    private InvalidOperationException Stop(string message)
    {
        Notify(message, NotificationType.Error);
        // Dalamud takes the notifications of a plugin that did not load away again; the chat keeps it.
        printToChat(message);
        return new InvalidOperationException(message);
    }

    private void Notify(string message, NotificationType type)
        => notifications.AddNotification(new Notification
        {
            Title = "DACT",
            Content = message,
            Type = type,
            InitialDuration = TimeSpan.FromSeconds(type == NotificationType.Info ? 10 : 30),
        });
}
