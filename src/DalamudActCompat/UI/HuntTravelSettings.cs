using System.Numerics;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

// What a click on a report does, which plugin leads the way, and the state of the plugins that
// takes. One group of HuntSettingsEditor.
internal sealed class HuntTravelSettings(HuntIntelFeature hunts, UiText text)
{
    // The heights of the kit's buttons and pills, so that the name beside them lines up.
    private const float ButtonHeight = 30;
    private const float PillHeight = 22;
    // In the order they are offered.
    private static readonly HuntGuideChoice[] Guides = [HuntGuideChoice.Vnavmesh, HuntGuideChoice.Pathfinder];
    // Which installation steps the player unfolded or folded, by plugin.
    private readonly Dictionary<string, bool> helperSteps = [];
    private string? copiedRepository;

    public bool Draw()
    {
        var settings = hunts.Settings;
        var way = settings.Travel ? 0 : 1;
        var changed = DactUi.Segmented("##hunts-travel", [text.Get("自动过去", "Travel there"), text.Get("只在地图上标出", "Only flag it on the map")], ref way);
        if (changed) settings.Travel = way == 0;
        if (!settings.Travel) return changed;
        DactUi.Hint(text.Get("在别的地图会先传送，照常花金币。想停下，点屏幕边上的「正在前往」。",
            "For another map it teleports first, at the usual cost. To stop, click On the way at the screen edge."));
        changed |= Guide(settings);
        Helpers();
        return changed;
    }

    // Which plugin leads the way. Pathfinder is new, so it is only used by those who choose it.
    private bool Guide(HuntIntelSettings settings)
    {
        DactUi.Text(text.Get("用什么带路", "Which plugin leads the way"));
        var chosen = Array.IndexOf(Guides, settings.Guide);
        if (!DactUi.Segmented("##hunts-guide", [VnavmeshNavigator.PluginName, text.Get("探路者（Beta）", "Pathfinder (Beta)")], ref chosen)) return false;
        settings.Guide = Guides[chosen];
        return true;
    }

    // The plugins travelling relies on, always listed by name: with all of them running, nothing
    // used to say that they are there or where their own settings are.
    internal void Helpers()
    {
        var pathfinder = hunts.Settings.Guide == HuntGuideChoice.Pathfinder;
        if (pathfinder) Pathfinder();
        // Without the first one nothing travels, so how to install it is not hidden behind a click.
        Helper(VnavmeshNavigator.PluginName, VnavmeshNavigator.Repository, hunts.Navigation, !pathfinder,
            text.Format($"自动寻路（{VnavmeshNavigator.PluginName}）", $"Travelling there ({VnavmeshNavigator.PluginName})"),
            hunts.Navigation == HelperPlugin.On
                ? text.Get("点一条情报，角色就会自己骑上坐骑过去。", "Click a report and your character mounts up and goes there by itself.")
                : text.Get("有了它，点一条情报，角色就会自己过去。现在点了只会标在地图上。", "With it, your character goes to a report you click by itself. For now a click only flags it on the map."));
        Helper(LifestreamTravel.PluginName, LifestreamTravel.Repository, hunts.WorldTravel, false,
            text.Format($"自动换服务器（{LifestreamTravel.PluginName}）", $"Changing worlds ({LifestreamTravel.PluginName})"),
            hunts.WorldTravel == HelperPlugin.On
                ? text.Get("目标在别的服务器，会先换过去。在小队里或正在招募时不会换。",
                    "For a target on another world it changes worlds first, but never while you are in a party or recruiting.")
                : text.Get("有了它，目标在别的服务器时会自动换过去。现在要你自己先换。", "With it, worlds are changed for you when the target is on another one. For now, change there yourself first."));
    }

    // What Beta means and where it does not work is written out, not left to the word alone.
    private void Pathfinder()
    {
        Helper(PathfinderTravel.PluginName, null, hunts.Pathfinder, false,
            text.Get("自动寻路和换服务器（探路者）", "Travelling and changing worlds (Pathfinder)"),
            hunts.Pathfinder switch
            {
                HelperPlugin.On => text.Get("点一条情报，它会换服务器、骑上坐骑过去。那张地图没有以太之光，也会自己走进去。",
                    "Click a report and it changes worlds, mounts up and goes there. It also walks into maps without an aetheryte."),
                HelperPlugin.Off => text.Get("打开以后才会用它，现在还是用 vnavmesh。", "Used once it is switched on. For now vnavmesh leads the way."),
                _ => text.Get("探路者还没有公开发布。没装它的时候，还是用 vnavmesh。", "Pathfinder has not been released yet. Without it, vnavmesh leads the way."),
            }, "Beta");
        DactUi.Hint(text.Get("Beta 就是还在测试：可能走错、卡住或停在半路，随时可以在上面换回 vnavmesh。副本、新月岛、博兹雅和优雷卡里它不走，会自动用 vnavmesh。换副本区还是靠 Lifestream。",
            "Beta means it is still being tested: it may take a wrong turn, get stuck or stop on the way. You can switch back to vnavmesh above at any time. It does not work in duties, the Occult Crescent, Bozja or Eureka, where vnavmesh is used instead. Changing instances still takes Lifestream."));
    }

    // One plugin: what it does comes first, as its name alone tells most players nothing. Then its
    // state, and on the right the one thing to do about it. Without a repository there is nothing
    // to do about a missing one.
    private void Helper(string plugin, string? repository, HelperPlugin state, bool showMissing, string name, string purpose, string? badge = null)
    {
        var open = helperSteps.GetValueOrDefault(plugin, showMissing);
        var (pill, tone, action) = state switch
        {
            HelperPlugin.On => (text.Get("已打开", "On"), PillTone.Ok, text.Get("打开它的设置", "Open its settings")),
            HelperPlugin.Off => (text.Get("没打开", "Switched off"), PillTone.Warn, text.Get("去打开", "Switch it on")),
            _ => (text.Get("没装", "Not installed"), PillTone.Warn, open ? text.Get("收起", "Hide") : text.Get("怎么装", "How to install")),
        };
        var helpless = state == HelperPlugin.Missing && repository is null;
        ImGui.BeginGroup();
        using (DactUi.Gap(4))
        {
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var height = ButtonHeight * DactUi.S;
            var nameWidth = DactUi.TextWidth(name);
            var button = helpless ? 0 : DactUi.ButtonWidth(action);
            var badgeWidth = badge is null ? 0 : DactUi.PillWidth(badge, dot: false) + 6 * DactUi.S;
            // In a narrow card with a long translation the button goes below instead of over the state.
            var beside = nameWidth + badgeWidth + DactUi.PillWidth(pill) + button + 20 * DactUi.S <= width;
            if (beside)
            {
                ImGui.SetCursorScreenPos(start + new Vector2(width - button, 0));
                Act();
            }
            ImGui.SetCursorScreenPos(start + new Vector2(0, MathF.Round((height - ImGui.GetTextLineHeight()) * .5f)));
            DactUi.Text(name);
            var pills = start + new Vector2(nameWidth + 8 * DactUi.S, (height - PillHeight * DactUi.S) * .5f);
            if (badge is not null)
            {
                ImGui.SetCursorScreenPos(pills);
                DactUi.Pill(badge, PillTone.Warn, dot: false);
            }
            ImGui.SetCursorScreenPos(pills + new Vector2(badgeWidth, 0));
            DactUi.Pill(pill, tone);
            // Claimed last, like in the kit's own rows: moving back past it would add a gap.
            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(width, height));
            DactUi.Hint(purpose);
            if (!beside) Act();
        }
        ImGui.EndGroup();
        if (state == HelperPlugin.Missing && open && repository is not null)
            InstallSteps(plugin, repository, text.Format($"在插件安装器里搜索 {plugin}，安装并打开。", $"Search for {plugin} in the plugin installer, install it and switch it on."));

        void Act()
        {
            if (helpless || !DactUi.Button(action + "##hunts-helper-" + plugin)) return;
            if (state == HelperPlugin.On) hunts.OpenPlugin(plugin);
            else if (state == HelperPlugin.Off) hunts.OpenInstaller(plugin, true);
            else helperSteps[plugin] = !open;
        }
    }

    private void InstallSteps(string plugin, string repository, string last)
    {
        DactUi.StepsPanel([
            text.Format($"复制库链：{repository}", $"Copy the repository link: {repository}"),
            hunts.RepositoriesUnderPlugins
                ? text.Get("打开卫月设置的「插件 → 插件仓库」，粘贴进去，点加号，再保存。", "In the Dalamud settings under Plugins, Repositories, paste it, click the plus and save.")
                : text.Get("打开卫月设置的「Experimental」，粘贴到自定义插件仓库里，点加号，再保存。", "In the Dalamud settings under Experimental, paste it into Custom Plugin Repositories, click the plus and save."),
            last,
        ]);
        var copy = copiedRepository == repository ? text.Get("已复制", "Copied") : text.Get("复制库链", "Copy the link");
        if (DactUi.Button($"{copy}##hunts-copy-{plugin}", ButtonKind.Primary))
        {
            ImGui.SetClipboardText(repository);
            copiedRepository = repository;
        }
        var repositories = text.Get("打开卫月设置", "Open Dalamud settings");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(repositories));
        if (DactUi.Button(repositories + "##hunts-settings-" + plugin)) hunts.OpenRepositories();
        var installer = text.Get("打开插件安装器", "Open the installer");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(installer));
        if (DactUi.Button(installer + "##hunts-install-" + plugin)) hunts.OpenInstaller(plugin, false);
    }
}
