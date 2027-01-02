using DactAccount.Protocol;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;

namespace DalamudActCompat.HuntIntel;

// 狩猎情报在插件里的入口。判断由账号程序负责，这里只有读取、显示和提醒。
internal sealed class HuntIntelFeature : IDisposable
{
    private readonly PluginConfiguration configuration;
    private readonly HuntAlertOverlay overlay;
    private readonly HuntIntelService service;
    private readonly HuntIslandGroups islands;
    private readonly Action<HuntItem> openMap;
    private readonly Action<HuntChatLine> print;
    // 说什么，以及相对平时的语速。
    private readonly Action<string, int> speak;
    private readonly HuntTravel travel;
    private readonly HuntGuides guides;
    private readonly HuntOutside outside;
    private readonly UiText words;
    private readonly HuntLateLink lateLink;
    private (int World, HuntIntelSettings? Settings) checkedWorlds;
    private IReadOnlyList<HuntChoice>? lastChoices;

    public HuntIntelFeature(PluginConfiguration configuration, UiText text, IHuntGame game, IHuntNames names,
        Func<AccountRequest, CancellationToken, Task<AccountResponse>> send, Func<int> programRuns,
        Action<HuntItem> openMap, Action<HuntChatLine> print, Action<string, int> speak, Action<string> warn,
        HuntTravelParts travelParts, HuntOutside outside)
    {
        this.configuration = configuration;
        this.openMap = openMap;
        this.print = print;
        this.speak = speak;
        this.outside = outside;
        words = text;
        Names = names;
        Text = new HuntText(text, names);
        guides = new HuntGuides(() => Settings, travelParts.Guides);
        travel = new HuntTravel(() => Settings, travelParts.Player, guides.Choose, Text, text, Say);
        overlay = new HuntAlertOverlay(text, Open, () => OpenList?.Invoke(), StopTravel);
        islands = new HuntIslandGroups(() => game.ReadIslandFates(), warn);
        service = new HuntIntelService(() => Settings, game, send, programRuns, Show, warn, islands);
        lateLink = new HuntLateLink(() => View, KeepListOpen, world => Settings.Covers(world, World, DataCenterWorlds), () => ServerTime);
    }

    public HuntIntelSettings Settings => configuration.HuntIntel;
    public IHuntNames Names { get; }
    public HuntText Text { get; }
    public HuntView? View => service.View;
    // 可以逐个勾选的目标。列表关着时账号程序不再给，但它们不会变，所以记着上一次的：重新打开设置时不会先空一下。
    // 旧的账号程序从来不给，一直是空的。
    public IReadOnlyList<HuntChoice>? Choices => View?.Choices ?? lastChoices;
    // 这个 FATE 是不是在名单里，在那里勾选。
    public bool IsChoice(int fate) => Choices?.Any(choice => choice.Kind == HuntKind.Fate && choice.Target == fate) == true;
    // 岛里的 FATE 可以分开勾的几组。还没读到，或者读不了时是空的。
    public IReadOnlyList<HuntIslandGroup> IslandGroups => islands.Known ?? [];
    public bool IsUnsupported => service.IsUnsupported;
    public int World => service.World;
    public IReadOnlyList<int> DataCenterWorlds => service.DataCenterWorlds;
    public Action? OpenList { get; set; }
    // 正要去哪里；没有在路上时是空的。
    public HuntItem? TravelTarget => travel.Target;
    public HelperPlugin Navigation => guides[HuntGuides.Usual].Navigator.State;
    public HelperPlugin WorldTravel => guides[HuntGuides.Usual].Worlds.State;
    public HelperPlugin Pathfinder => guides[HuntGuideChoice.Pathfinder].Navigator.State;
    // 点一条情报是不是真的会过去。
    public bool Travels => Settings.Travel && guides.Choose().Navigator.State == HelperPlugin.On;
    public long ServerTime => outside.ServerTime();
    public HuntVoice Voice => outside.Voice();
    // 国服和国际服的卫月把插件仓库放在不同的地方。
    public bool RepositoriesUnderPlugins => outside.RepositoriesUnderPlugins;
    public void OpenRepositories() => outside.OpenRepositories();
    public void OpenInstaller(string plugin, bool installed) => outside.OpenInstaller(plugin, installed);
    public void OpenPlugin(string plugin) => outside.OpenPlugin(plugin);

    public void KeepListOpen() => service.KeepListOpen();
    public void KeepKillsOpen(int world) => service.KeepKillsOpen(world);
    public void Receive(HuntView view) => service.Receive(view);
    public void Hear(int message) => service.Hear(message);
    public void Update()
    {
        service.Update();
        lastChoices = Choices;
        DropUnknownWorlds();
        if (!Settings.Enabled) StopTravel();
        lateLink.Update();
        travel.Update();
    }

    // 从国际服的备份恢复到国服这样的情况，选过的服务器在这里并不存在。留着就什么都看不到，
    // 名单里又没有它们可以取消。
    private void DropUnknownWorlds()
    {
        if (World == 0 || checkedWorlds == (World, Settings)) return;
        checkedWorlds = (World, Settings);
        if (Settings.Worlds.RemoveWhere(id => !Names.IsWorld(id, World)) > 0 && Settings.Worlds.Count == 0 && Settings.Area == HuntIntelArea.Chosen)
            Settings.Area = HuntIntelArea.DataCenter;
    }

    public void Draw(bool inCombat, bool onRight) => overlay.Draw(inCombat, onRight, TravelTarget is { } item ? NameOf(item) : null, travel.Step);

    private string NameOf(HuntItem item) => Text.Name(item) ?? Text.Map(item);

    private void Say(string message, HuntItem item, HuntSay how)
    {
        print(new(message, item));
        // 再点一次要和这一次点的一样：是从聊天栏点的，就还是没有 vnavmesh 也去。
        var (ready, evenWithoutNavigation) = asked;
        if (how != HuntSay.Quietly) overlay.AddNotice(NameOf(item), message, how == HuntSay.CanRetry ? () => Go(item, ready, evenWithoutNavigation) : null);
    }

    // 要在 Draw 之前调用，这样气泡一次都不会露出来。
    public void DismissAlerts(Func<HuntItem?, bool> listed) => overlay.Dismiss(listed);

    // 点了一条情报：先在地图上标出来，再过去。
    public void Open(HuntItem item) => Go(item, ready: false, evenWithoutNavigation: false);

    // 点了一个可以去刷的：先到那张地图去。
    public void Open(HuntCooldown ready) => Go(HuntText.AsItem(ready), ready: true, evenWithoutNavigation: false);

    // 上一次是怎么点的。
    private (bool Ready, bool EvenWithoutNavigation) asked;

    private void Go(HuntItem item, bool ready, bool evenWithoutNavigation)
    {
        // 后点的算数，前面那个问到了也不去了。
        lateLink.Cancel();
        openMap(item);
        // 聊天栏里的旧句子在关掉狩猎情报以后还点得到。
        if (!Settings.Enabled) return;
        asked = (ready, evenWithoutNavigation);
        travel.Go(item, ready, evenWithoutNavigation);
    }

    // 聊天栏那句后面的「点我过去」。说的不止一个、已经没了、去不了的，或者玩家选了只在地图上标出，就没有。
    private HuntChatGo? GoLink(HuntAlert alert)
    {
        if (!Settings.Travel) return null;
        var label = words.Get("[点我过去]", "[Go there]");
        if (alert.Cooldown is { } ready) return alert.Count > 1 ? null : new(null, label, () => Go(HuntText.AsItem(ready), ready: true, evenWithoutNavigation: true));
        if (alert.Item is not { Elsewhere: false } item || item.State == HuntState.Ended) return null;
        // 位置未知时，是哪个服务器已经写在前面的文字里；岛里的没有服务器。
        return new(item.PositionUnknown || item.World == 0 ? null : Names.World(item.World), label, () => GoLate(item));
    }

    private void GoLate(HuntItem said)
    {
        // 关掉以后账号程序不再回答，也不会过去，只在地图上标出来。
        if (Settings.Enabled) lateLink.Ask(said, item => GoIfThere(said, item));
        else Go(said, ready: false, evenWithoutNavigation: true);
    }

    private void GoIfThere(HuntItem said, HuntItem? now)
    {
        if (now is null) print(new(words.Format($"情报里已经没有 {NameOf(said)} 了，多半已经结束。", $"{NameOf(said)} is no longer listed, so it is probably over.")));
        else if (now.State == HuntState.Ended || (now.End > 0 && now.End <= ServerTime)) print(new(words.Format($"{NameOf(now)} 已经结束了。", $"{NameOf(now)} is already over.")));
        else Go(now, ready: false, evenWithoutNavigation: true);
    }

    public void StopTravel()
    {
        lateLink.Cancel();
        travel.Stop();
    }

    public bool IsHidden(HuntItem item) => item.Kind == HuntKind.Fate && Settings.HiddenFates.Contains(item.Target);

    // 有些 FATE 分成好几个编号、名字一样，玩家看到的是名字，所以同名的一起关。
    public void HideFate(HuntItem item)
    {
        var name = Names.Target(HuntKind.Fate, item.Target);
        Settings.Hide([item.Target, .. name is null ? [] : Names.FindFates(name).Where(id => Names.Target(HuntKind.Fate, id) == name)], true);
    }

    internal void Show(HuntAlert alert)
    {
        if (Text.Title(alert) is not { } title) return;
        var background = !outside.IsForeground();
        // Popup 表示“气泡或 Windows 通知”，见 HuntIntelSettings.ToMessage。
        if (alert.Popup && Settings.NotifyPopup) overlay.Add(title, Text.Detail(alert), alert.Item, isListed: alert.Cooldown is null);
        if (alert.Popup && Settings.NotifyWindows && background) outside.Notify(title, Text.Detail(alert));
        if (alert.Chat) print(new(Text.Line(alert)!, alert.Item, GoLink(alert)));
        if (alert.Voice && (!background || Settings.VoiceInBackground) && Text.Speech(alert, ServerTime) is { } speech) speak(speech, Settings.VoiceSpeed);
    }

    // 让玩家先听听播报是什么样：雷克兰德的 S 级，刚开打。
    public void SpeakSample()
    {
        var sample = new HuntItem { Kind = HuntKind.S, State = HuntState.Engaged, Target = 116, World = World, Territory = 813, X = 214, Z = -87, Health = 80, Reports = 3 };
        if (Text.Speech(new() { Item = sample, Count = 1 }, ServerTime) is { } speech) speak(speech, Settings.VoiceSpeed);
    }

    public void Dispose()
    {
        // 插件被关掉后没有人能再叫停。
        travel.Stop();
        service.Dispose();
    }
}

// 现在用哪种语音念。只分出调语速时有话要说的那两种。
internal enum HuntVoice
{
    Other,
    FoxTts,
    // 用的是插件自己的语速，而它不告诉别人是多少。
    EdgePlugin,
}

// 狩猎情报以外的事：游戏在不在前台、Windows 通知、服务器的时间、语音，还有卫月自己的窗口。
internal sealed record HuntOutside(Func<bool> IsForeground, Action<string, string?> Notify, Func<long> ServerTime,
    bool RepositoriesUnderPlugins, Action OpenRepositories, Action<string, bool> OpenInstaller, Action<string> OpenPlugin, Func<HuntVoice> Voice);
