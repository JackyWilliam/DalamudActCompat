namespace DalamudActCompat.HuntIntel;

// 带路要靠玩家自己装的插件，这是它们现在的样子。
internal enum HelperPlugin
{
    Missing,
    Off,
    On,
}

internal enum HuntTeleport
{
    // 没有能传送过去的以太之光。
    None,
    Sent,
    // 那张地图自己没有以太之光，传送到最近的相邻地图。
    SentNearby,
    // 已经在那张相邻地图里了。
    AlreadyNearby,
}

// 赶路的人，也就是玩家：现在在哪、能不能动，还有游戏自己会的传送和上坐骑。这里的几个接口都在主线程调用。
internal interface IHuntTraveller
{
    bool IsLoading { get; }
    bool IsInDuty { get; }
    // 在小队里，或者正在招募。
    bool IsInParty { get; }
    int World { get; }
    int Territory { get; }
    int Instance { get; }
    bool IsMounted { get; }
    bool CanMountHere { get; }
    // 只算水平距离。没有角色时是无穷大。
    float DistanceTo(int x, int z);
    HuntTeleport TeleportTo(int territory, int x, int z);
    void Mount();
}

// 叫一个插件动，它动没动。没动的原因是它自己的话，不说就是空的。
internal readonly record struct HuntStart(bool Went, string? Why = null);

// 找路和走路。
internal interface IHuntNavigator
{
    // 给玩家看的名字。
    string Name { get; }
    HelperPlugin State { get; }
    // 玩家现在待的地方它走不走得了。
    bool WorksHere { get; }
    bool IsMoving { get; }
    // 停在离那里 range 米的地方。能不能飞由这里判断。
    HuntStart MoveTo(int x, int z, float range);
    void Stop();
    // 上一趟为什么停下的；不知道就是空的。
    string? WhyStopped { get; }
}

// 会从一张地图走进另一张的才有。走起来途中可能要载入。
internal interface IHuntCrossing
{
    HuntStart CrossTo(int territory, int x, int z);
}

// 有的插件要先把地图算好才能走，不用准备的就没有这一样。
internal interface IHuntPreparation
{
    // 地图数据还没准备好时不能找路。
    bool IsMapReady { get; }
    // 准备到几成，0 到 1；不知道时小于 0。
    float MapProgress { get; }
    // 在后台先找一遍路。第一次算哪里飞得到要一两秒，不先算好就会卡住整个游戏。
    void FindWay(int x, int z);
    bool IsFindingWay { get; }
    void StopFindingWay();
}

// 换服务器和换副本区都要等一会儿，等的时候也能叫停。
internal interface IHuntChanger
{
    string Name { get; }
    HelperPlugin State { get; }
    // 还没做完，包括排队等着换服务器。
    bool IsChanging { get; }
    void Stop();
}

internal interface IHuntWorldChanger : IHuntChanger
{
    // 不用退出登录就能去的服务器。
    bool CanVisit(int world);
    HuntStart ChangeWorld(int world);
}

internal interface IHuntInstanceChanger : IHuntChanger
{
    // 旁边要有以太之光。
    bool CanChangeInstance { get; }
    void ChangeInstance(int instance);
}

// 带一趟路要用到的几样，各由哪个插件来做。
internal sealed record HuntGuide(IHuntNavigator Navigator, IHuntPreparation? Preparation, IHuntCrossing? Crossing, IHuntWorldChanger Worlds, IHuntInstanceChanger Instances);
