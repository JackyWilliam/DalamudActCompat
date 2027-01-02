using System.Runtime.Serialization;
using DactAccount.Protocol;
using Newtonsoft.Json;

namespace DalamudActCompat.HuntIntel;

public enum HuntIntelArea
{
    DataCenter,
    World,
    Chosen,
}

// 狩猎情报的设置。总开关、共享和接收默认都开：情报靠大家一起报，没人共享就什么都看不到。
// 所以关闭的开关和会上传什么，要直接写在狩猎情报页上。
public sealed class HuntIntelSettings
{
    public bool Enabled { get; set; } = true;
    public bool Share { get; set; } = true;
    public bool Receive { get; set; } = true;

    public bool RankB { get; set; }
    public bool RankA { get; set; }
    public bool RankS { get; set; } = true;
    public bool RankSs { get; set; } = true;
    // 按上次击杀时间算出来、可以去刷的：列出哪几类，和上面看不看这一类无关。
    public bool ReadyMarks { get; set; } = true;
    public bool ReadyRankA { get; set; } = true;
    public bool ReadyFates { get; set; } = true;
    // 刚到时间时要不要说。A 级太多，从来不说。
    public bool NotifyReadyMarks { get; set; } = true;
    public bool Engagements { get; set; } = true;
    public bool SpecialFates { get; set; } = true;
    public bool AllFates { get; set; }
    // 正好有额外奖励的普通 FATE。
    public bool BonusFates { get => bonusFates ?? SpecialFates; set => bonusFates = value; }
    private bool? bonusFates = true;
    // HuntIsland 里的值，只管人在里面的时候。博兹雅的 FATE 以前默认就看不到。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<string> IslandFates { get; set; } = [HuntIsland.Eureka, HuntIsland.OccultCrescent];
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<string> IslandEngagements { get; set; } = [HuntIsland.Bozja, HuntIsland.OccultCrescent];
    // 岛里没勾的几组 FATE，HuntIslandGroup.Id。存组而不存 FATE：以后同一组里新出的也不会自己冒出来。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<string> HiddenIslandGroups { get; set; } = [];
    public HuntIntelArea Area { get; set; }
    // 收不收这个服务器的情报。current 是人所在的，dataCenter 是它那个大区的全部服务器。
    public bool Covers(int world, int current, IReadOnlyList<int> dataCenter)
        => Area switch { HuntIntelArea.World => world == current, HuntIntelArea.Chosen => Worlds.Contains(world), _ => dataCenter.Contains(world) };

    // Json.NET 默认往现有集合里追加，恢复备份时会和当前的混在一起，所以整个替换。
    // 有序是为了内容不变时发给账号程序的字节也不变。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> FavouriteFates { get; set; } = [];
    // 玩家单个关掉的 FATE，不列出也不提醒。同一个 FATE 不会既在这里又在收藏里。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> HiddenFates { get; set; } = [];
    // 单独关掉的 S 级和 SS 级。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> HiddenMarks { get; set; } = [];
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> Worlds { get; set; } = [];
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> HiddenExpansions { get; set; } = [];
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> HiddenTerritories { get; set; } = [];

    public bool NotifyPopup { get; set; } = true;
    public bool NotifyChat { get; set; }
    public bool NotifyVoice { get; set; }
    // 相对玩家自己给语音设的语速，百分比。只管狩猎情报：战斗里的播报不能跟着变慢。
    public int VoiceSpeed { get; set; } = 100;
    // 只在游戏不在前台时才有用：那时看不到气泡。
    public bool NotifyWindows { get; set; } = true;
    public bool VoiceInBackground { get; set; } = true;
    public bool NotifyChanges { get; set; } = true;
    public bool NotifyInDuty { get; set; }

    // 点一条情报后自动过去，要装了带路的插件才起作用。
    public bool Travel { get; set; } = true;
    // 用哪个插件带路。探路者还是 Beta，要玩家自己选。
    public HuntGuideChoice Guide { get; set; } = HuntGuides.Usual;

    public const int SlowestVoice = 50, FastestVoice = 200;

    // 旧版本留下的文件里没有上面三项。先清空，读完还空着就按旧开关补上，更新前后看到的才一样。
    // 要在读文件时就补：没改过设置的旧文件要和新的默认设置完全相同，不然会被当成玩家改过的，挤掉云端的备份。
    [OnDeserializing]
    private void ForgetDefaults(StreamingContext _) => (bonusFates, IslandFates, IslandEngagements) = (null, null!, null!);

    [OnDeserialized]
    private void FillFromOldSwitches(StreamingContext _)
    {
        bonusFates ??= SpecialFates;
        IslandEngagements ??= Engagements ? [HuntIsland.Bozja, HuntIsland.OccultCrescent] : [];
        // 博兹雅的 FATE 在表里没有特殊标记，以前要选“全部”才看得到。
        IslandFates ??= AllFates ? [HuntIsland.Eureka, HuntIsland.Bozja, HuntIsland.OccultCrescent] : SpecialFates ? [HuntIsland.Eureka, HuntIsland.OccultCrescent] : [];
    }

    // 手工改坏的配置文件不能让插件起不来。
    public void Normalize()
    {
        FavouriteFates ??= [];
        HiddenFates ??= [];
        HiddenMarks ??= [];
        IslandFates ??= [];
        IslandEngagements ??= [];
        HiddenIslandGroups ??= [];
        Worlds ??= [];
        HiddenExpansions ??= [];
        HiddenTerritories ??= [];
        if (!Enum.IsDefined(Area)) Area = HuntIntelArea.DataCenter;
        if (!Enum.IsDefined(Guide)) Guide = HuntGuides.Usual;
        VoiceSpeed = Math.Clamp(VoiceSpeed, SlowestVoice, FastestVoice);
    }

    internal void ShowFates(string island, bool on) => Switch(IslandFates, island, on);

    internal void ShowEngagements(string island, bool on)
    {
        Switch(IslandEngagements, island, on);
        // 旧的账号程序只认得这一个开关。
        Engagements = IslandEngagements.Count > 0;
    }

    private static void Switch(SortedSet<string> islands, string island, bool on)
    {
        if (on) islands.Add(island);
        else islands.Remove(island);
    }

    public HuntIntelSettings Clone()
    {
        var copy = (HuntIntelSettings)MemberwiseClone();
        copy.Normalize();
        copy.FavouriteFates = [.. copy.FavouriteFates];
        copy.HiddenFates = [.. copy.HiddenFates];
        copy.HiddenMarks = [.. copy.HiddenMarks];
        copy.IslandFates = [.. copy.IslandFates];
        copy.IslandEngagements = [.. copy.IslandEngagements];
        copy.HiddenIslandGroups = [.. copy.HiddenIslandGroups];
        copy.Worlds = [.. copy.Worlds];
        copy.HiddenExpansions = [.. copy.HiddenExpansions];
        copy.HiddenTerritories = [.. copy.HiddenTerritories];
        return copy;
    }

    // 收藏和关掉是相反的意思，选了一个就取消另一个。
    public void Favour(IReadOnlyCollection<int> fates, bool on) => Choose(FavouriteFates, HiddenFates, fates, on);
    public void Hide(IReadOnlyCollection<int> fates, bool on) => Choose(HiddenFates, FavouriteFates, fates, on);

    private static void Choose(SortedSet<int> chosen, SortedSet<int> opposite, IReadOnlyCollection<int> fates, bool on)
    {
        if (!on)
        {
            chosen.ExceptWith(fates);
            return;
        }
        chosen.UnionWith(fates);
        opposite.ExceptWith(fates);
    }

    private IEnumerable<string> ReadyKinds()
    {
        if (ReadyMarks) yield return HuntKind.S;
        if (ReadyRankA) yield return HuntKind.A;
        if (ReadyFates) yield return HuntKind.Fate;
    }

    // 复制成不会再变的内容：发送在后台进行，那时界面可能正在改设置。
    // 账号程序只认得单个的 FATE，所以没勾的组要换成里面的每一个。groups 是岛里分成的组。
    internal HuntSettings ToMessage(IReadOnlyList<HuntIslandGroup>? groups = null) => new()
    {
        Share = Share, Receive = Receive,
        RankB = RankB, RankA = RankA, RankS = RankS, RankSs = RankSs,
        Engagements = Engagements, SpecialFates = SpecialFates, AllFates = AllFates,
        Fates = [.. FavouriteFates], HiddenFates = [.. HiddenFates.Union((groups ?? []).Where(group => HiddenIslandGroups.Contains(group.Id)).SelectMany(group => group.Fates)).Order()], HiddenMarks = [.. HiddenMarks],
        BonusFates = BonusFates, IslandFates = [.. IslandFates], IslandEngagements = [.. IslandEngagements],
        Area = Area switch { HuntIntelArea.World => HuntArea.World, HuntIntelArea.Chosen => HuntArea.Chosen, _ => HuntArea.DataCenter },
        Worlds = [.. Worlds], HiddenExpansions = [.. HiddenExpansions], HiddenTerritories = [.. HiddenTerritories],
        // 气泡和 Windows 通知是同一个提醒的两种样子，由插件按游戏在不在前台来选，账号程序不用分。
        Popup = NotifyPopup || NotifyWindows, Chat = NotifyChat, Voice = NotifyVoice, Changes = NotifyChanges, InDuty = NotifyInDuty,
        Cooldowns = [.. ReadyKinds()], CooldownAlerts = NotifyReadyMarks,
    };
}
