using System.Numerics;
using DactAccount.Protocol;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 狩猎情报: the switches and the current list, with a sub-page for the other settings.
public sealed partial class ControlCenterWindow
{
    private bool huntSettingsPage;
    private int huntTab;
    private HuntListView? huntList;
    private HuntKillsView? huntKills;
    private HuntSettingsEditor? huntEditor;

    internal HuntIntelFeature? Hunts { get; set; }
    internal Action? OpenHuntWindow { get; set; }
    internal Action? StartHuntGuide { get; set; }

    private NavEntry?[] HuntsNavigation()
        => Hunts is null ? [] : [new NavEntry(Page.Hunts, "target", text.Get("狩猎情报", "Hunt intel"))];

    private delegate void AddSearchPage(string icon, string zh, string en, Page page, Action? extra = null);
    private delegate void AddSearchSetting(string icon, string zh, string en, string whereZh, string whereEn, Page page, string? card, Action? extra = null,
        Func<bool>? get = null, Action<bool>? set = null);

    private void AddHuntSearch(AddSearchPage page, AddSearchSetting setting, Action<string, string, string> help)
    {
        page("target", "狩猎情报", "Hunt intel", Page.Hunts, () => ShowList(0));
        page("target", "狩猎怪上次击杀时间", "When hunt marks were last killed", Page.Hunts, () => ShowList(1));
        page("gear", "狩猎情报设置", "Hunt intel settings", Page.Hunts, () => huntSettingsPage = true);
        if (OpenHuntWindow is { } open) setting("external", "弹出狩猎情报小窗", "Pop out the hunt intel window", "狩猎情报", "Hunt intel", Page.Hunts, null, open);
        Switch("启用狩猎情报", "Enable hunt intel", false, settings => settings.Enabled, (settings, value) => settings.Enabled = value);
        Switch("共享我看到的狩猎情报", "Share the hunt intel I see", false, settings => settings.Share, (settings, value) => settings.Share = value);
        Switch("接收别人共享的狩猎情报", "Receive hunt intel others share", true, settings => settings.Receive, (settings, value) => settings.Receive = value);
        Option("显示哪些狩猎怪、FATE（临危受命）和紧急遭遇战", "Which hunt marks, FATEs and critical engagements to show", HuntSettingsGroup.Targets);
        Option("冷却好了、可以去刷的 S 级、A 级和特殊 FATE", "Rank S and A marks and special FATEs that are ready to spawn", HuntSettingsGroup.Targets);
        // Nothing to set while nothing is spoken, so it leads to where that is switched on.
        Option("狩猎情报的语音语速", "How fast hunt intel is spoken", HuntSettingsGroup.Alerts);
        Option("狩猎情报的气泡、聊天栏和语音提醒", "Hunt intel bubble, chat and spoken alerts", HuntSettingsGroup.Alerts);
        Option("游戏不在前台时的 Windows 通知和语音", "Windows notification and voice while the game is in the background", HuntSettingsGroup.Alerts);
        Option("关掉不想看的 FATE", "Hide FATEs you do not want", HuntSettingsGroup.Targets, true);
        Option("点狩猎情报后自动寻路过去、换服务器（vnavmesh、Lifestream）", "Travel to a hunt report by clicking it, also on another world (vnavmesh, Lifestream)", HuntSettingsGroup.Travel);
        Option("用探路者带路（Beta）", "Let Pathfinder lead the way (Beta)", HuntSettingsGroup.Travel);
        Option("收藏的 FATE", "Favourite FATEs", HuntSettingsGroup.Targets, true);
        Option("接收哪些大区和服务器的狩猎情报", "Data centers and worlds to receive hunt intel from", HuntSettingsGroup.Targets);
        help("狩猎情报", "Hunt intel", "HuntIntel");

        void ShowList(int tab) => (huntSettingsPage, huntTab) = (false, tab);

        void Switch(string zh, string en, bool onSettings, Func<HuntIntelSettings, bool> get, Action<HuntIntelSettings, bool> set)
            => setting("target", zh, en, onSettings ? "狩猎情报 · 设置" : "狩猎情报", onSettings ? "Hunt intel · Settings" : "Hunt intel", Page.Hunts,
                onSettings ? HuntCard(HuntSettingsGroup.Sharing) : "hunts-switches", () => huntSettingsPage = onSettings,
                () => get(configuration.HuntIntel), value => { set(configuration.HuntIntel, value); saveConfiguration(); });
        // What is folded away has to be open for the search to have led anywhere.
        void Option(string zh, string en, HuntSettingsGroup group, bool folded = false)
            => setting("target", zh, en, "狩猎情报 · 设置", "Hunt intel · Settings", Page.Hunts, HuntCard(group), () =>
            {
                huntSettingsPage = true;
                if (folded) (huntEditor ??= new(Hunts!, text)).MoreOpen = true;
            });
    }

    // From the small window: the list, or straight to the settings.
    public void OpenHunts(bool settings)
    {
        selectedPage = Page.Hunts;
        huntSettingsPage = settings;
        ShowAnimated();
    }

    private bool DrawHuntsPage()
    {
        if (Hunts is not { } hunts) return false;
        huntList ??= new HuntListView(hunts, text, saveConfiguration, () => huntSettingsPage = true, () => huntTab = 1);
        huntKills ??= new HuntKillsView(hunts, text, saveConfiguration);
        huntEditor ??= new HuntSettingsEditor(hunts, text);
        // Also on the settings page: the maps to choose from arrive with the list.
        huntList.Update();
        using var entering = DactMotion.Enter("hunts-page", huntSettingsPage ? 1 : 0);
        return huntSettingsPage ? DrawHuntSettings(hunts, huntEditor) : DrawHuntList(hunts, huntList, huntKills, huntEditor);
    }

    private bool DrawHuntList(HuntIntelFeature hunts, HuntListView list, HuntKillsView kills, HuntSettingsEditor editor)
    {
        var settings = hunts.Settings;
        var options = text.Get("设置", "Settings");
        var canPopOut = settings.Enabled && OpenHuntWindow is not null;
        DactUi.PageHeader(text.Get("狩猎情报", "Hunt intel"),
            text.Get("狩猎怪、FATE 和紧急遭遇战的位置与状态。点一条就在地图上标出，也能自动寻路过去。", "Where hunt marks, FATEs and critical engagements are, and their state. Click one to flag it on the map and, if you like, travel there."),
            DactUi.ButtonWidth(options, ButtonKind.Secondary, "gear") + (canPopOut ? 36 * DactUi.S : 0),
            () =>
            {
                if (canPopOut)
                {
                    if (DactUi.IconButton("##hunts-popout", "external", text.Get("弹出为独立窗口", "Pop out into its own window"), DactTheme.Palette.Hover, 30)) OpenHuntWindow!();
                    ImGui.SameLine(0, 6 * DactUi.S);
                }
                if (DactUi.Button(options + "##hunts-options", icon: "gear")) huntSettingsPage = true;
            });
        var changed = DrawHuntSwitches(settings, editor);
        if (!settings.Enabled) return changed;

        DactUi.Tabs("hunts-tabs", [text.Get("当前情报", "Current intel"), text.Get("上次击杀", "Last kills")], ref huntTab);
        var (status, tone) = list.Status();
        using var entering = DactMotion.Enter("hunts-tab-content", huntTab);
        if (huntTab == 1)
        {
            kills.Draw(status, tone);
            return changed;
        }
        DactUi.BeginCard("hunts-list", null);
        DactUi.CardTitleRow(text.Get("当前情报", "Current intel"), () => DactUi.Pill(status, tone));
        list.DrawFilter();
        list.DrawRows();
        DactUi.EndCard();
        return changed;
    }

    // Both are on without the player having asked for it, so switching them off and what is uploaded
    // are the first thing on the page. They stay in place when off, to be found again.
    private bool DrawHuntSwitches(HuntIntelSettings settings, HuntSettingsEditor editor)
    {
        var changed = false;
        DactUi.BeginCard("hunts-switches", null);
        if (DactUi.BeginGrid("hunts-switches-grid", 28))
        {
            var enabled = settings.Enabled;
            if (DactUi.ToggleRow(text.Get("启用狩猎情报", "Enable hunt intel"), ref enabled,
                    text.Get("关掉后不留意、不提醒，也不上传和接收。", "When off, nothing is watched, alerted, uploaded or received.")))
            {
                settings.Enabled = enabled;
                changed = true;
            }
            DactUi.NextColumn();
            changed |= editor.Share();
            DactUi.EndGrid();
        }
        DactUi.EndCard();
        return changed;
    }

    private static string HuntCard(HuntSettingsGroup group) => group switch
    {
        HuntSettingsGroup.Targets => "hunts-targets",
        HuntSettingsGroup.Alerts => "hunts-alerts",
        HuntSettingsGroup.Travel => "hunts-travel",
        _ => "hunts-sharing",
    };

    // Everything most players change is on the page itself, one card per group.
    private bool DrawHuntSettings(HuntIntelFeature hunts, HuntSettingsEditor editor)
    {
        var back = text.Get("返回列表", "Back to the list");
        var guide = text.Get("带我设置一遍", "Walk me through it");
        var canGuide = hunts.Settings.Enabled && StartHuntGuide is not null;
        DactUi.PageHeader(text.Get("狩猎情报设置", "Hunt intel settings"),
            text.Get("狩猎情报 / 设置 · 改了马上生效。", "Hunt intel / Settings · Changes apply at once."),
            DactUi.ButtonWidth(back) + (canGuide ? DactUi.ButtonWidth(guide) + 8 * DactUi.S : 0),
            () =>
            {
                if (canGuide)
                {
                    if (DactUi.Button(guide + "##hunts-guide")) StartHuntGuide!();
                    ImGui.SameLine(0, 8 * DactUi.S);
                }
                if (DactUi.Button(back + "##hunts-back")) huntSettingsPage = false;
            });

        var changed = false;
        foreach (var group in HuntSettingsEditor.Groups)
        {
            DactUi.BeginCard(HuntCard(group), editor.Title(group));
            changed |= editor.Draw(group);
            DactUi.EndCard();
        }
        return changed;
    }
}
