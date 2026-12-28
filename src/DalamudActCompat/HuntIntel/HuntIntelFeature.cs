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
    private readonly Action<HuntItem> openMap;
    private readonly Action<string, HuntItem?> print;
    // 说什么，以及相对平时的语速。
    private readonly Action<string, int> speak;
    private readonly HuntTravel travel;
    private readonly HuntOutside outside;
    private (int World, HuntIntelSettings? Settings) checkedWorlds;

    public HuntIntelFeature(PluginConfiguration configuration, UiText text, IHuntGame game, IHuntNames names,
        Func<AccountRequest, CancellationToken, Task<AccountResponse>> send, Func<int> programRuns,
        Action<HuntItem> openMap, Action<string, HuntItem?> print, Action<string, int> speak, Action<string> warn,
        IHuntTravelGame travelGame, HuntOutside outside)
    {
        this.configuration = configuration;
        this.openMap = openMap;
        this.print = print;
        this.speak = speak;
        this.outside = outside;
        Names = names;
        Text = new HuntText(text, names);
        travel = new HuntTravel(() => Settings, travelGame, Text, text, Say);
        overlay = new HuntAlertOverlay(text, Open, () => OpenList?.Invoke(), StopTravel);
        service = new HuntIntelService(() => Settings, game, send, programRuns, Show, warn);
    }

    public HuntIntelSettings Settings => configuration.HuntIntel;
    public IHuntNames Names { get; }
    public HuntText Text { get; }
    public HuntView? View => service.View;
    public bool IsUnsupported => service.IsUnsupported;
    public int World => service.World;
    public IReadOnlyList<int> DataCenterWorlds => service.DataCenterWorlds;
    public Action? OpenList { get; set; }
    // 正要去哪里；没有在路上时是空的。
    public HuntItem? TravelTarget => travel.Target;
    public HelperPlugin Navigation => travel.Navigation;
    public HelperPlugin WorldTravel => travel.WorldTravel;
    // 点一条情报是不是真的会过去。
    public bool Travels => Settings.Travel && Navigation == HelperPlugin.On;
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
        DropUnknownWorlds();
        if (!Settings.Enabled) travel.Stop();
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
        print(message, item);
        if (how != HuntSay.Quietly) overlay.AddNotice(NameOf(item), message, how == HuntSay.CanRetry ? item : null);
    }

    // 要在 Draw 之前调用，这样气泡一次都不会露出来。
    public void DismissAlerts(Func<HuntItem?, bool> listed) => overlay.Dismiss(listed);

    // 点了一条情报：先在地图上标出来，再过去。
    public void Open(HuntItem item)
    {
        openMap(item);
        travel.Go(item);
    }

    // 点了一个可以去刷的：先到那张地图去。
    public void Open(HuntCooldown ready)
    {
        var item = HuntText.AsItem(ready);
        openMap(item);
        travel.Go(item, ready: true);
    }

    public void StopTravel() => travel.Stop();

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
        if (alert.Chat) print(Text.Line(alert)!, alert.Item);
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
