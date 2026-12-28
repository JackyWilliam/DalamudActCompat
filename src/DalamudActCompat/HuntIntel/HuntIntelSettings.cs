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
    public HuntIntelArea Area { get; set; }

    // Json.NET 默认往现有集合里追加，恢复备份时会和当前的混在一起，所以整个替换。
    // 有序是为了内容不变时发给账号程序的字节也不变。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> FavouriteFates { get; set; } = [];
    // 玩家单个关掉的 FATE，不列出也不提醒。同一个 FATE 不会既在这里又在收藏里。
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public SortedSet<int> HiddenFates { get; set; } = [];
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

    // 点一条情报后自动过去，要装了 vnavmesh 才起作用。
    public bool Travel { get; set; } = true;

    public const int SlowestVoice = 50, FastestVoice = 200;

    // 手工改坏的配置文件不能让插件起不来。
    public void Normalize()
    {
        FavouriteFates ??= [];
        HiddenFates ??= [];
        Worlds ??= [];
        HiddenExpansions ??= [];
        HiddenTerritories ??= [];
        if (!Enum.IsDefined(Area)) Area = HuntIntelArea.DataCenter;
        VoiceSpeed = Math.Clamp(VoiceSpeed, SlowestVoice, FastestVoice);
    }

    public HuntIntelSettings Clone()
    {
        var copy = (HuntIntelSettings)MemberwiseClone();
        copy.Normalize();
        copy.FavouriteFates = [.. copy.FavouriteFates];
        copy.HiddenFates = [.. copy.HiddenFates];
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
    internal HuntSettings ToMessage() => new()
    {
        Share = Share, Receive = Receive,
        RankB = RankB, RankA = RankA, RankS = RankS, RankSs = RankSs,
        Engagements = Engagements, SpecialFates = SpecialFates, AllFates = AllFates,
        Fates = [.. FavouriteFates], HiddenFates = [.. HiddenFates],
        Area = Area switch { HuntIntelArea.World => HuntArea.World, HuntIntelArea.Chosen => HuntArea.Chosen, _ => HuntArea.DataCenter },
        Worlds = [.. Worlds], HiddenExpansions = [.. HiddenExpansions], HiddenTerritories = [.. HiddenTerritories],
        // 气泡和 Windows 通知是同一个提醒的两种样子，由插件按游戏在不在前台来选，账号程序不用分。
        Popup = NotifyPopup || NotifyWindows, Chat = NotifyChat, Voice = NotifyVoice, Changes = NotifyChanges, InDuty = NotifyInDuty,
        Cooldowns = [.. ReadyKinds()], CooldownAlerts = NotifyReadyMarks,
    };
}
