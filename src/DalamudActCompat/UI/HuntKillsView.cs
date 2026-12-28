using System.Globalization;
using DactAccount.Protocol;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 上次击杀: when each mark and special FATE of one world was last killed. The site owner decides on
// the server whose times these are; the source is always named and linked here.
internal sealed class HuntKillsView(HuntIntelFeature hunts, UiText text, Action saveConfiguration, Action<string> openUrl)
{
    private const string BearTracker = "https://tracker.beartoolkit.com/timer";
    // Much longer than any mark needs to come back, so a kill in between was probably not reported.
    private const long LikelyMissed = 30 * 24 * 3600;

    // 0 follows the player to whichever world they visit.
    private int chosen;

    public void Draw(string status, PillTone tone)
    {
        // Worlds of other data centers the player follows have kill times worth looking up as well.
        var worlds = hunts.Settings.Area != HuntIntelArea.Chosen ? hunts.DataCenterWorlds
            : [.. hunts.DataCenterWorlds, .. hunts.Settings.Worlds.Except(hunts.DataCenterWorlds)];
        if (!worlds.Contains(chosen)) chosen = 0;
        var world = chosen != 0 ? chosen : hunts.World;
        if (world > 0) hunts.KeepKillsOpen(world);

        DactUi.BeginCard("hunts-kills", null);
        if (worlds.Count == 0 || world == 0)
        {
            DactUi.CardTitleRow(text.Get("上次击杀", "Last kills"), () => DactUi.Pill(status, tone));
            DactUi.Hint(text.Get("进入游戏后，这里会列出当前大区各服务器的击杀时间。", "Once you are in the game, this lists the kill times of the worlds on your data center."));
        }
        else
        {
            DactUi.CardTitleRow(text.Get("上次击杀", "Last kills"), () => DactUi.Pill(status, tone), 150 * DactUi.S, () => DrawWorlds(worlds, world));
            // The answer for the world chosen before this one must not be shown under the new name.
            DrawKills(hunts.View?.Kills is { } kills && kills.World == world ? kills : null);
        }
        DactUi.EndCard();
    }

    private void DrawWorlds(IReadOnlyList<int> worlds, int world)
    {
        var names = worlds.Select(hunts.Names.World).ToArray();
        var selected = Math.Max(0, worlds.ToList().IndexOf(world));
        if (DactUi.Select("hunts-kills-world", names, ref selected, 150 * DactUi.S)) chosen = worlds[selected] == hunts.World ? 0 : worlds[selected];
    }

    private void DrawKills(HuntKills? kills)
    {
        if (!hunts.Settings.Receive)
        {
            DactUi.Hint(text.Get("击杀时间要从服务器取，需要先打开接收。", "Kill times come from the server, so receiving has to be on."));
            if (!DactUi.Button(text.Get("接收别人共享的", "Receive what others share") + "##hunts-kills-receive")) return;
            hunts.Settings.Receive = true;
            saveConfiguration();
            return;
        }
        if (hunts.View?.Connection == HuntConnection.SignedOut)
        {
            DactUi.Hint(text.Get("登录 DACT 账号后才能看到击杀时间。", "Sign in to your DACT account to see kill times."));
            return;
        }
        if (kills?.Source is not { } source)
        {
            DactUi.Hint(hunts.View?.Connection == HuntConnection.Retrying
                ? text.Get("连不上服务器，恢复后会自动显示。", "The server cannot be reached. This fills in on its own once it can.")
                : text.Get("正在读取…", "Loading…"));
            return;
        }
        if (source.Length == 0)
        {
            DactUi.Hint(text.Get("服务器还没有提供击杀时间，开放后会自动显示。", "The server does not provide kill times yet. They will show up on their own once it does."));
            return;
        }

        if (source == HuntKillSource.Bear)
        {
            if (DactUi.Button(text.Get("来源：熊站（Bear Tracker）", "Source: Bear Tracker") + "##hunts-kills-source", ButtonKind.Ghost, "external")) openUrl(BearTracker);
            if (ImGui.IsItemHovered()) DactUi.Tooltip(BearTracker);
        }
        else DactUi.Hint(text.Get("来源：DACT 玩家看到后自动记下的。", "Source: recorded when DACT players see a kill."));

        // Targets this game version does not know have no name to show.
        var known = kills.Items.Where(kill => hunts.Names.Target(kill.Kind, kill.Target) is not null).ToArray();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        HuntRow.List(known, kill => DrawRow(kill, now));
        if (known.Length == 0) DactUi.Hint(text.Get("这个服务器还没有记录。", "Nothing has been recorded for this world yet."));
    }

    private void DrawRow(HuntKill kill, long now)
    {
        HuntRow.Begin($"##hunt-kill-{kill.Kind}-{kill.Target}-{kill.Territory}-{kill.Instance}");
        var item = new HuntItem { Kind = kill.Kind, Target = kill.Target, Territory = kill.Territory, Instance = kill.Instance, Special = true };
        var missed = now - kill.At > LikelyMissed;
        var when = DateTimeOffset.FromUnixTimeSeconds(kill.At).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        HuntRow.Paint(hunts.Text.Kind(item), kill.Kind is HuntKind.S or HuntKind.Ss, hunts.Names.Target(kill.Kind, kill.Target)!,
            kill.Territory == 0 ? string.Empty : hunts.Text.Place(item),
            missed ? text.Get("超过 30 天，可能漏记", "Over 30 days, maybe missed") : Ago(now - kill.At), missed,
            kill.Reports == 0 ? when : when + " · " + text.Format($"{kill.Reports} 人报", $"{kill.Reports} reports"), null);
    }

    // Marks come back after hours or days, so the hours still matter after several days.
    private string Ago(long seconds) => Math.Max(0, seconds) switch
    {
        < 60 => text.Get("刚刚", "Just now"),
        < 3600 and var passed => text.Format($"{passed / 60} 分钟前", $"{passed / 60} min ago"),
        < 48 * 3600 and var passed => text.Format($"{passed / 3600} 小时前", $"{passed / 3600} h ago"),
        var passed => text.Format($"{passed / 86400} 天 {passed % 86400 / 3600} 小时前", $"{passed / 86400} d {passed % 86400 / 3600} h ago"),
    };
}
