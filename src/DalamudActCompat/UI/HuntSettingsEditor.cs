using System.Numerics;
using DactAccount.Protocol;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

// The groups of settings, in the order they are shown.
internal enum HuntSettingsGroup
{
    Targets,
    Alerts,
    Travel,
    Sharing,
}

// The choices about hunt intel, shared by its settings page and the first-use guide so that both
// offer the same ones, worded alike. Every group is a short form: the name of a choice on the left,
// the choice itself on the right. Only what few players need is folded away.
// Every method that draws returns whether something was changed.
// In the guide the trees start folded, so that its first step stays as short as the others.
internal sealed class HuntSettingsEditor(HuntIntelFeature hunts, UiText text, bool treesOpen = true)
{
    private const int FateResults = 12;
    // The heights of the kit's checkboxes and segments, so that the name beside them lines up.
    private const float CheckHeight = 24;
    private const float SegmentHeight = 32;
    private const float ButtonHeight = 30;
    private const float PillHeight = 22;
    private readonly HuntTargetTrees trees = new(hunts, text, treesOpen);
    private IReadOnlyList<(string DataCenter, IReadOnlyList<int> Worlds)> worlds = [];
    private bool eachMapOpen;
    private bool eachWorldOpen;
    // Which installation steps the player unfolded or folded, by plugin.
    private readonly Dictionary<string, bool> helperSteps = [];
    private string? copiedRepository;
    private readonly FateSearch favouriteSearch = new();
    private readonly FateSearch hiddenSearch = new();

    public static readonly HuntSettingsGroup[] Groups = Enum.GetValues<HuntSettingsGroup>();

    // The search opens this to have led somewhere.
    public bool MoreOpen;

    private HuntIntelSettings Settings => hunts.Settings;

    public string Title(HuntSettingsGroup group) => group switch
    {
        HuntSettingsGroup.Targets => text.Get("看哪些", "What to show"),
        HuntSettingsGroup.Alerts => text.Get("怎么提醒", "How to alert you"),
        HuntSettingsGroup.Travel => text.Get("点一条情报后", "When you click a report"),
        _ => text.Get("共享", "Sharing"),
    };

    public bool Draw(HuntSettingsGroup group) => group switch
    {
        HuntSettingsGroup.Targets => Targets(),
        HuntSettingsGroup.Alerts => Alerts(),
        HuntSettingsGroup.Travel => Travel(),
        _ => Sharing(),
    };

    private bool Targets()
    {
        var settings = Settings;
        var column = Column();
        // What there is to tick, and which maps there are, arrives with the list, so ask for it as if it were open.
        hunts.KeepListOpen();
        var changed = trees.Draw();
        DactUi.Divider();
        using (DactUi.Gap(4))
        {
            foreach (var island in HuntText.Islands) changed |= Island(island, column);
        }
        DactUi.Divider();
        changed |= Row(ReadyMarks, column, CheckHeight, Ready);
        changed |= Row(WorldsName, column, SegmentHeight, Places);
        DactUi.Disclosure(text.Get("更多筛选", "More filters") + MoreSummary(), ref MoreOpen);
        return MoreOpen ? changed | More() : changed;
    }

    private bool Ready()
    {
        var settings = Settings;
        var changed = Check(text.Get("S 级", "Rank S") + "##hunts-ready", settings.ReadyMarks, value => settings.ReadyMarks = value, first: true)
            | Check(text.Get("A 级", "Rank A") + "##hunts-ready", settings.ReadyRankA, value => settings.ReadyRankA = value)
            | Check(text.Get("特殊 FATE", "Special FATE") + "##hunts-ready", settings.ReadyFates, value => settings.ReadyFates = value);
        DactUi.Hint(text.Get("按上次击杀时间算出来的，还没有人看到。A 级太多，只列出，不提醒。",
            "Worked out from the last kills. Nobody has seen them yet. There are too many rank A marks to alert you, so they are only listed."));
        return changed;
    }

    private bool Island(string island, float column) => Row(hunts.Text.Island(island), column, CheckHeight, () =>
    {
        var changed = Check("FATE##hunts-fates-" + island, Settings.IslandFates.Contains(island), on => Settings.ShowFates(island, on), first: true);
        // Eureka has none.
        if (island != HuntIsland.Eureka)
            changed |= Check(text.Get("紧急遭遇战", "Critical engagements") + "##hunts-engagements-" + island, Settings.IslandEngagements.Contains(island), on => Settings.ShowEngagements(island, on));
        // Said once, below the last of the three.
        else
            DactUi.Hint(text.Get("这三个地方，你人在里面时才显示和提醒，在外面都不显示。", "These three only show and alert while you are inside them, never while you are elsewhere."));
        return changed;
    });

    private bool Places()
    {
        var before = Settings.Area;
        var area = (int)before;
        var changed = DactUi.Segmented("##hunts-area",
            [text.Get("当前大区", "Current data center"), text.Get("当前服务器", "Current world"), text.Get("自己选", "Choose")], ref area);
        if (changed)
        {
            Settings.Area = (HuntIntelArea)area;
            // Starts from what was shown until now; starting from nothing would show nothing.
            if (Settings.Area == HuntIntelArea.Chosen && Settings.Worlds.Count == 0 && hunts.World > 0)
            {
                Settings.Worlds.Add(hunts.World);
                if (before == HuntIntelArea.DataCenter) Settings.Worlds.UnionWith(hunts.DataCenterWorlds);
            }
        }
        if (Settings.Area == HuntIntelArea.Chosen) return changed | Worlds();
        // Says which worlds that is right now.
        IEnumerable<int> current = Settings.Area == HuntIntelArea.World ? [hunts.World] : hunts.DataCenterWorlds;
        DactUi.Hint(Listed(current.Where(world => world > 0).Select(hunts.Names.World), text.Get("进入游戏后显示。", "Shown once you are in the game.")));
        return changed;
    }

    private bool Worlds()
    {
        // The game fills its world list some time after login, so an empty one is asked for again.
        if (worlds.Count == 0 && hunts.World > 0) worlds = hunts.Names.Worlds(hunts.World);
        if (worlds.Count == 0)
        {
            DactUi.Hint(text.Get("进入游戏后才能选择服务器。", "Log in to the game to choose worlds."));
            return false;
        }
        // Whole data centers first, which is what most players want; single worlds are one click further.
        var changed = false;
        for (var i = 0; i < worlds.Count; i++) changed |= WholeDataCenter(worlds[i].DataCenter, worlds[i].Worlds, first: i == 0);
        DactUi.Disclosure(text.Get("逐个服务器选择", "Choose world by world"), ref eachWorldOpen);
        foreach (var (dataCenter, ids) in eachWorldOpen ? worlds : [])
        {
            DactUi.Text(dataCenter, DactTheme.Palette.Muted, DactFonts.Small);
            changed |= Choices("world", ids, hunts.Names.World, Settings.Worlds, checkedMeansListed: true);
        }
        if (Settings.Worlds.Count == 0) DactUi.Pill(text.Get("还没勾选服务器，现在什么都看不到", "No world is checked, so nothing is shown"), PillTone.Warn);
        return changed;
    }

    // Checked only when all of its worlds are. How many there are is written beside it when it is some
    // of them, because those are otherwise only seen after opening the list of worlds.
    private bool WholeDataCenter(string name, IReadOnlyList<int> ids, bool first)
    {
        var chosen = ids.Count(Settings.Worlds.Contains);
        var label = chosen > 0 && chosen < ids.Count ? $"{name} {chosen}/{ids.Count}" : name;
        return Check(label + "###hunts-data-center-" + name, chosen == ids.Count, all =>
        {
            if (all) Settings.Worlds.UnionWith(ids);
            else Settings.Worlds.ExceptWith(ids);
        }, first);
    }

    private bool HasMaps => hunts.View?.Territories is { Count: > 0 };

    // Only what differs from showing everything.
    private string MoreSummary()
    {
        var parts = new List<string>();
        var territories = hunts.View?.Territories ?? [];
        var shown = territories.Count(id => !Settings.HiddenTerritories.Contains(id) && !Settings.HiddenExpansions.Contains(hunts.Names.TerritoryExpansion(id)));
        if (shown < territories.Count) parts.Add(text.Format($"{shown} / {territories.Count} 张地图", $"{shown} of {territories.Count} maps"));
        if (ShowsFates && NamedFates(HiddenElsewhere()) is { Length: > 0 } hidden) parts.Add(text.Format($"不看 {hidden.Length} 种其他 FATE", $"{hidden.Length} other FATEs hidden"));
        if (Settings.FavouriteFates.Count > 0) parts.Add(text.Format($"收藏 {NamedFates(Settings.FavouriteFates).Length} 种 FATE", $"{NamedFates(Settings.FavouriteFates).Length} favourite FATEs"));
        return parts.Count == 0 ? string.Empty : " · " + string.Join("、", parts);
    }

    private bool More()
    {
        var settings = Settings;
        var column = Column();
        var changed = Row(MapsName, column, CheckHeight, Maps);
        if (ShowsFates)
            changed |= Row(HiddenFates, column, SegmentHeight, () => PickFates("hunts-hidden", hiddenSearch, HiddenElsewhere(), fate => !hunts.IsChoice(fate), settings.Hide,
                text.Get("输入名称，勾上就不再显示", "Type a name and check it to hide it")));
        return changed | Row(FavouriteFates, column, SegmentHeight, () => PickFates("hunts-favourite", favouriteSearch, settings.FavouriteFates, _ => true, settings.Favour,
            text.Get("输入名称，勾上就一定提醒", "Type a name and check it to always be told")));
    }

    // Nothing can be hidden from what is not shown.
    private bool ShowsFates => Settings is { AllFates: true } or { SpecialFates: true } or { BonusFates: true } || Settings.IslandFates.Count > 0;

    // Those in the tree are brought back there. All others, whatever let them be listed, only here.
    private SortedSet<int> HiddenElsewhere()
        => [.. Settings.HiddenFates.Where(fate => !hunts.IsChoice(fate))];

    private bool Maps()
    {
        if (!HasMaps)
        {
            DactUi.Hint(text.Get("正在读取…", "Loading…"));
            return false;
        }
        var expansions = (hunts.View?.Territories ?? []).GroupBy(hunts.Names.TerritoryExpansion).OrderBy(group => group.Key).ToArray();
        var changed = Choices("expansion", expansions.Select(group => group.Key).ToArray(), hunts.Names.Expansion, Settings.HiddenExpansions, checkedMeansListed: false);
        DactUi.Disclosure(text.Get("逐张地图选择", "Choose map by map"), ref eachMapOpen);
        if (!eachMapOpen) return changed;
        foreach (var expansion in expansions.Where(group => !Settings.HiddenExpansions.Contains(group.Key)))
        {
            DactUi.Text(hunts.Names.Expansion(expansion.Key), DactTheme.Palette.Muted, DactFonts.Small);
            changed |= Choices("map", expansion.ToArray(), hunts.Names.Territory, Settings.HiddenTerritories, checkedMeansListed: false);
        }
        return changed;
    }

    private bool Alerts()
    {
        var settings = Settings;
        var column = Column();
        var changed = Row(Ways, column, CheckHeight, () =>
        {
            var chosen = Check(text.Get("气泡", "Bubble"), settings.NotifyPopup, value => settings.NotifyPopup = value, first: true)
                         | Check(text.Get("聊天栏", "Chat line"), settings.NotifyChat, value => settings.NotifyChat = value)
                         | Check(text.Get("Windows 通知", "Windows notification"), settings.NotifyWindows, value => settings.NotifyWindows = value)
                         | Check(text.Get("语音", "Voice"), settings.NotifyVoice, value => settings.NotifyVoice = value);
            DactUi.Hint(text.Get("气泡弹在屏幕边上。Windows 通知只在你切到别的窗口时弹。",
                "The bubble appears at the screen edge. The Windows notification only appears while you use another window."));
            return chosen;
        });
        if (settings.NotifyVoice) changed |= Row(SpeedName, column, SegmentHeight, Speed);
        return changed | Row(Occasions, column, CheckHeight, () =>
            Check(text.Get("S 级开打和被讨伐时", "A rank S is pulled or slain"), settings.NotifyChanges, value => settings.NotifyChanges = value, first: true)
            // Only while either of them is worked out at all.
            | ((settings.ReadyMarks || settings.ReadyFates) && Check(text.Get("S 级、特殊 FATE 可以去刷时", "A rank S or special FATE is ready to spawn"), settings.NotifyReadyMarks,
                value => settings.NotifyReadyMarks = value))
            | Check(text.Get("在副本里", "You are in a duty"), settings.NotifyInDuty, value => settings.NotifyInDuty = value)
            // Without voice there is nothing to keep speaking.
            | (settings.NotifyVoice && Check(text.Get("切到别的窗口时也念语音", "Voice while you use another window"), settings.VoiceInBackground,
                value => settings.VoiceInBackground = value)));
    }

    private bool Speed()
    {
        var speed = Settings.VoiceSpeed;
        var changed = DactUi.SliderInt("hunts-voice-speed", ref speed, HuntIntelSettings.SlowestVoice, HuntIntelSettings.FastestVoice, $"{speed}%");
        // In steps, so that the usual speed is easy to find again.
        if (changed) Settings.VoiceSpeed = (int)Math.Round(speed / 10.0) * 10;
        var sample = text.Get("试听", "Listen to a sample");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(sample), 12);
        if (DactUi.Button(sample + "##hunts-voice-sample")) hunts.SpeakSample();
        DactUi.Hint(text.Get("100% 就是你平时的语速。只改狩猎情报，战斗播报不变。", "100% is your usual speed. Only hunt intel changes, never the callouts in a fight.") + hunts.Voice switch
        {
            HuntVoice.FoxTts => "\n" + text.Get("FoxTTS 里只有谷歌语音不能调语速。", "In FoxTTS, only the Google voice has no speed to change."),
            HuntVoice.EdgePlugin => "\n" + text.Get("你用的 EdgeTTS 插件不说它自己的语速，调过以后从正常语速算起。", "Your EdgeTTS plugin does not tell its own speed, so a change counts from a normal one."),
            _ => string.Empty,
        });
        return changed;
    }

    private bool Travel()
    {
        var settings = Settings;
        var way = settings.Travel ? 0 : 1;
        var changed = DactUi.Segmented("##hunts-travel", [text.Get("自动过去", "Travel there"), text.Get("只在地图上标出", "Only flag it on the map")], ref way);
        if (changed) settings.Travel = way == 0;
        if (!settings.Travel) return changed;
        DactUi.Hint(text.Get("在别的地图会先传送，照常花金币。想停下，点屏幕边上的「正在前往」。",
            "For another map it teleports first, at the usual cost. To stop, click On the way at the screen edge."));
        Helpers();
        return changed;
    }

    // The two plugins travelling relies on, always listed by name: with both of them running, nothing
    // used to say that they are there or where their own settings are.
    internal void Helpers()
    {
        // Without the first one nothing travels, so how to install it is not hidden behind a click.
        Helper(HuntTravelGame.NavigationName, HuntTravelGame.NavigationRepository, hunts.Navigation, true,
            text.Format($"自动寻路（{HuntTravelGame.NavigationName}）", $"Travelling there ({HuntTravelGame.NavigationName})"),
            hunts.Navigation == HelperPlugin.On
                ? text.Get("点一条情报，角色就会自己骑上坐骑过去。", "Click a report and your character mounts up and goes there by itself.")
                : text.Get("有了它，点一条情报，角色就会自己过去。现在点了只会标在地图上。", "With it, your character goes to a report you click by itself. For now a click only flags it on the map."));
        Helper(HuntTravelGame.WorldTravelName, HuntTravelGame.WorldTravelRepository, hunts.WorldTravel, false,
            text.Format($"自动换服务器（{HuntTravelGame.WorldTravelName}）", $"Changing worlds ({HuntTravelGame.WorldTravelName})"),
            hunts.WorldTravel == HelperPlugin.On
                ? text.Get("目标在别的服务器，会先换过去。在小队里或正在招募时不会换。",
                    "For a target on another world it changes worlds first, but never while you are in a party or recruiting.")
                : text.Get("有了它，目标在别的服务器时会自动换过去。现在要你自己先换。", "With it, worlds are changed for you when the target is on another one. For now, change there yourself first."));
    }

    // One plugin: what it does comes first, as its name alone tells most players nothing. Then its
    // state, and on the right the one thing to do about it.
    private void Helper(string plugin, string repository, HelperPlugin state, bool showMissing, string name, string purpose)
    {
        var open = helperSteps.GetValueOrDefault(plugin, showMissing);
        var (pill, tone, action) = state switch
        {
            HelperPlugin.On => (text.Get("已打开", "On"), PillTone.Ok, text.Get("打开它的设置", "Open its settings")),
            HelperPlugin.Off => (text.Get("没打开", "Switched off"), PillTone.Warn, text.Get("去打开", "Switch it on")),
            _ => (text.Get("没装", "Not installed"), PillTone.Warn, open ? text.Get("收起", "Hide") : text.Get("怎么装", "How to install")),
        };
        ImGui.BeginGroup();
        using (DactUi.Gap(4))
        {
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var height = ButtonHeight * DactUi.S;
            var nameWidth = DactUi.TextWidth(name);
            var button = DactUi.ButtonWidth(action);
            // In a narrow card with a long translation the button goes below instead of over the state.
            var beside = nameWidth + DactUi.PillWidth(pill) + button + 20 * DactUi.S <= width;
            if (beside)
            {
                ImGui.SetCursorScreenPos(start + new Vector2(width - button, 0));
                Act();
            }
            ImGui.SetCursorScreenPos(start + new Vector2(0, MathF.Round((height - ImGui.GetTextLineHeight()) * .5f)));
            DactUi.Text(name);
            ImGui.SetCursorScreenPos(start + new Vector2(nameWidth + 8 * DactUi.S, (height - PillHeight * DactUi.S) * .5f));
            DactUi.Pill(pill, tone);
            // Claimed last, like in the kit's own rows: moving back past it would add a gap.
            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(width, height));
            DactUi.Hint(purpose);
            if (!beside) Act();
        }
        ImGui.EndGroup();
        if (state == HelperPlugin.Missing && open)
            InstallSteps(plugin, repository, text.Format($"在插件安装器里搜索 {plugin}，安装并打开。", $"Search for {plugin} in the plugin installer, install it and switch it on."));

        void Act()
        {
            if (!DactUi.Button(action + "##hunts-helper-" + plugin)) return;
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

    private bool Sharing()
    {
        var receive = Settings.Receive;
        var changed = Share();
        if (!DactUi.ToggleRow(text.Get("接收别人共享的", "Receive what others share"), ref receive, text.Get("看到别人找到的目标。", "See the targets others find."))) return changed;
        Settings.Receive = receive;
        return true;
    }

    // Also shown at the top of the list. Switched off with the whole feature, sharing reads as off
    // but keeps the player's choice.
    public bool Share()
    {
        var off = !Settings.Enabled;
        var share = Settings.Share && !off;
        if (!DactUi.ToggleRow(text.Get("共享我看到的", "Share what I see"), ref share,
                text.Get("自动上传目标的位置、状态和时间。不含你的角色名和位置，别人看不到是谁报的。",
                    "Uploads where targets are, their state and the time. Never your character name or your own position, and others cannot see who reported it."), off)) return false;
        Settings.Share = share;
        return true;
    }

    // Picks FATEs by name. What has been picked before stays on top, so it can be undone there.
    private bool PickFates(string id, FateSearch search, SortedSet<int> chosen, Func<int, bool> isOffered, Action<IReadOnlyCollection<int>, bool> choose, string placeholder)
    {
        var changed = false;
        DactUi.Input("##" + id + "-search", ref search.Query, placeholder, 64, width: Math.Min(320 * DactUi.S, ImGui.GetContentRegionAvail().X));
        foreach (var (name, ids) in NamedFates(chosen)) Offer(name, ids, true);
        var query = search.Query.Trim();
        if (query != search.Searched)
        {
            search.Searched = query;
            search.Results = query.Length == 0 ? [] : NamedFates(hunts.Names.FindFates(query));
        }
        // Filtered here and not when searching: the list may arrive after the player has typed.
        var results = search.Results.Select(fate => (fate.Name, Ids: fate.Ids.Where(isOffered).ToArray())).Where(fate => fate.Ids.Length > 0);
        foreach (var (name, ids) in results.Where(fate => !chosen.Overlaps(fate.Ids)).Take(FateResults)) Offer(name, ids, false);
        if (query.Length > 0 && !results.Any()) DactUi.Hint(text.Get("没有找到", "No results"));
        return changed;

        void Offer(string name, int[] ids, bool isChosen)
        {
            var on = isChosen;
            if (!DactUi.Checkbox(name + "##" + id + ids[0], ref on)) return;
            choose(ids, on);
            changed = true;
        }
    }

    private sealed class FateSearch
    {
        public string Query = string.Empty;
        public string Searched = string.Empty;
        public (string Name, int[] Ids)[] Results = [];
    }

    private static string Listed(IEnumerable<string> names, string none) => string.Join("、", names) is { Length: > 0 } all ? all : none;

    // FATEs that share a name are one entry: the player means all of them.
    private (string Name, int[] Ids)[] NamedFates(IEnumerable<int> ids)
        => ids.Select(id => (Id: id, Name: hunts.Names.Target(HuntKind.Fate, id))).Where(fate => fate.Name is not null)
            .GroupBy(fate => fate.Name!).Select(group => (group.Key, group.Select(fate => fate.Id).ToArray())).ToArray();

    // Checkboxes that wrap to the room there is. The set holds either the checked or the unchecked ones.
    private static bool Choices(string id, IReadOnlyList<int> values, Func<int, string> name, SortedSet<int> set, bool checkedMeansListed)
    {
        var changed = false;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < values.Count; i++)
        {
            var label = name(values[i]);
            var width = DactUi.TextWidth(label, DactFonts.Small) + 26 * DactUi.S;
            if (i > 0 && ImGui.GetItemRectMax().X + 16 * DactUi.S + width <= right) ImGui.SameLine(0, 16 * DactUi.S);
            var on = set.Contains(values[i]) == checkedMeansListed;
            if (!DactUi.Checkbox($"{label}##hunts-{id}-{values[i]}", ref on)) continue;
            if (on == checkedMeansListed) set.Add(values[i]);
            else set.Remove(values[i]);
            changed = true;
        }
        return changed;
    }

    private string ReadyMarks => text.Get("可以去刷的", "Targets to spawn");
    private string WorldsName => text.Get("服务器", "Worlds");
    private string MapsName => text.Get("地图", "Maps");
    private string HiddenFates => text.Get("不看的其他 FATE", "Other FATEs to hide");
    private string FavouriteFates => text.Get("收藏的 FATE", "Favourite FATEs");
    private string Ways => text.Get("提醒方式", "Alerts");
    private string SpeedName => text.Get("语速", "Speed");
    private string Occasions => text.Get("另外提醒", "Also when");

    // Wide enough for every name in any group, so that all choices start in one line down the page.
    private float Column()
    {
        var widest = 0f;
        foreach (var name in (string[])[.. HuntText.Islands.Select(hunts.Text.Island), ReadyMarks, WorldsName, MapsName, HiddenFates, FavouriteFates, Ways, SpeedName, Occasions])
            widest = Math.Max(widest, DactUi.TextWidth(name));
        return widest + 20 * DactUi.S;
    }

    private static bool Row(string name, float column, float height, Func<bool> choices)
    {
        var at = ImGui.GetCursorScreenPos();
        DactUi.DrawText(ImGui.GetWindowDrawList(), at, height * DactUi.S, name, DactTheme.Palette.Text);
        ImGui.SetCursorScreenPos(at + new Vector2(column, 0));
        // Whatever wraps to another line stays beside the name.
        ImGui.BeginGroup();
        var changed = choices();
        ImGui.EndGroup();
        return changed;
    }

    // Goes on in the same line while there is room.
    private static bool Check(string label, bool value, Action<bool> set, bool first = false)
    {
        // A label may bring its own ID, for when what it says changes.
        var id = label.Contains("##", StringComparison.Ordinal) ? label : label + "##hunts-kind";
        if (!first) DactUi.SameLineIfFits(DactUi.TextWidth(id.Split("##", 2)[0], DactFonts.Small) + 26 * DactUi.S, 16);
        if (!DactUi.Checkbox(id, ref value)) return false;
        set(value);
        return true;
    }
}
