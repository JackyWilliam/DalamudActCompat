using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// 传送和上坐骑用游戏自己的功能，找路和走路全部交给 vnavmesh，换服务器和副本区全部交给 Lifestream。
// 只用它们公开的接口，没有它们的代码。
internal sealed class HuntTravelGame(
    IDalamudPluginInterface pluginInterface,
    IClientState clientState,
    IPlayerState playerState,
    IObjectTable objectTable,
    ICondition condition,
    IPartyList partyList,
    IAetheryteList aetherytes,
    IDataManager dataManager,
    Action<string> warn) : IHuntTravelGame
{
    public const string NavigationName = "vnavmesh";
    // 作者自己的库。国服以前常用的那个库已经不再提供它了。
    public const string NavigationRepository = "https://puni.sh/api/repository/veyn";
    public const string WorldTravelName = "Lifestream";
    // 作者自己的库，国服和国际服是同一个。
    public const string WorldTravelRepository = "https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json";

    private const uint MountRoulette = 9;
    private const byte AetheryteMarker = 3;
    private const long CheckInterval = 1_000;
    // 比任何地面都高，从那里往下找落脚点。
    private const float AboveEverything = 1024;

    private readonly ICallGateSubscriber<bool> mapReady = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<bool> finding = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly ICallGateSubscriber<bool> following = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly ICallGateSubscriber<object> stop = pluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> floor = pluginInterface.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
    private readonly ICallGateSubscriber<Vector3, bool, float, bool> move = pluginInterface.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo");
    private readonly ICallGateSubscriber<float> mapProgress = pluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> nearest = pluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>> findWay =
        pluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable");
    private readonly ICallGateSubscriber<string, bool> canVisit = pluginInterface.GetIpcSubscriber<string, bool>("Lifestream.CanVisitSameDC");
    private readonly ICallGateSubscriber<uint, bool> changeWorld = pluginInterface.GetIpcSubscriber<uint, bool>("Lifestream.ChangeWorldById");
    private readonly ICallGateSubscriber<bool> canChangeInstance = pluginInterface.GetIpcSubscriber<bool>("Lifestream.CanChangeInstance");
    private readonly ICallGateSubscriber<int, object> changeInstance = pluginInterface.GetIpcSubscriber<int, object>("Lifestream.ChangeInstance");
    private readonly ICallGateSubscriber<bool> changing = pluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy");
    private readonly ICallGateSubscriber<object> stopChanging = pluginInterface.GetIpcSubscriber<object>("Lifestream.Abort");
    private (HelperPlugin State, long CheckedAt) navigation = (HelperPlugin.Missing, long.MinValue / 2);
    private (HelperPlugin State, long CheckedAt) worldTravel = (HelperPlugin.Missing, long.MinValue / 2);
    private (Task Search, CancellationTokenSource Cancel)? way;
    private bool failed;

    public HelperPlugin Navigation => StateOf(ref navigation, move, NavigationName);
    public HelperPlugin WorldTravel => StateOf(ref worldTravel, changeWorld, WorldTravelName);

    // 设置页每帧都会问，而插件列表每次都是新建的。
    private HelperPlugin StateOf(ref (HelperPlugin State, long CheckedAt) known, ICallGateSubscriber entry, string name)
    {
        var time = Environment.TickCount64;
        if (time - known.CheckedAt < CheckInterval) return known.State;
        // 能调用就算打开了，不看名字：有几个改版用同样的接口。
        known = (entry.HasFunction ? HelperPlugin.On
            : Ask(() => pluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == name)) ? HelperPlugin.Off : HelperPlugin.Missing, time);
        return known.State;
    }

    public bool IsLoading => condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] || objectTable.LocalPlayer is null;
    public bool IsInDuty => condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
    // 跨服小队不在小队列表里，要另外看。
    public bool IsInParty => partyList.Length > 1 || condition[ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance] || condition[ConditionFlag.UsingPartyFinder];
    public int World => (int)playerState.CurrentWorld.RowId;
    public int Territory => (int)clientState.TerritoryType;
    public int Instance => (int)clientState.Instance;
    public bool IsMounted => condition[ConditionFlag.Mounted];
    public bool CanMountHere => dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(clientState.TerritoryType)?.Mount ?? false;
    public bool IsMapReady => Ask(mapReady.InvokeFunc);
    public bool IsFindingWay => way is { Search.IsCompleted: false };

    public float MapProgress
    {
        get
        {
            var done = -1f;
            Ask(() => { done = mapProgress.InvokeFunc(); return true; });
            return done;
        }
    }
    public bool IsMoving => Ask(finding.InvokeFunc) || Ask(following.InvokeFunc);

    public float DistanceTo(int x, int z)
        => objectTable.LocalPlayer is { } player ? Vector2.Distance(new(player.Position.X, player.Position.Z), new(x, z)) : float.PositiveInfinity;

    public HuntTeleport TeleportTo(int territory, int x, int z)
    {
        // 房屋也在这个列表里，和以太之光用同样的编号。
        var known = aetherytes.Where(entry => entry is { Ward: 0, IsApartment: false, IsSharedHouse: false }).ToArray();
        var target = new Vector2(x, z);
        var there = known.Where(entry => entry.TerritoryId == territory)
            .OrderBy(entry => PlaceOf(entry.AetheryteId) is { } place ? Vector2.Distance(place, target) : float.MaxValue).FirstOrDefault();
        if (there is not null) return Teleport(there.AetheryteId, there.SubIndex) ? HuntTeleport.Sent : HuntTeleport.None;
        // 有的地图没有自己的以太之光，游戏表里写着离它最近的那一个。
        var nearest = dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)territory)?.Aetheryte.RowId ?? 0;
        var near = known.FirstOrDefault(entry => nearest != 0 && entry.AetheryteId == nearest);
        if (near is null) return HuntTeleport.None;
        if (near.TerritoryId == clientState.TerritoryType) return HuntTeleport.AlreadyNearby;
        return Teleport(near.AetheryteId, near.SubIndex) ? HuntTeleport.SentNearby : HuntTeleport.None;
    }

    private unsafe bool Teleport(uint aetheryte, byte subIndex) => Ask(() =>
    {
        var telepo = Telepo.Instance();
        return telepo != null && telepo->Teleport(aetheryte, subIndex);
    });

    // 以太之光的位置只写在地图标记里，要从地图上的像素换算成世界坐标。
    private Vector2? PlaceOf(uint id)
    {
        if (dataManager.GetExcelSheet<Aetheryte>().GetRowOrDefault(id)?.Territory.ValueNullable?.Map.ValueNullable is not { } map) return null;
        if (dataManager.GetSubrowExcelSheet<MapMarker>().GetRowOrDefault(map.MapMarkerRange) is not { } markers) return null;
        var scale = map.SizeFactor / 100f;
        foreach (var marker in markers)
        {
            if (marker.DataType == AetheryteMarker && marker.DataKey.RowId == id)
                return new Vector2((marker.X - 1024) / scale - map.OffsetX, (marker.Y - 1024) / scale - map.OffsetY);
        }
        return null;
    }

    public unsafe void Mount() => Ask(() =>
    {
        var actions = ActionManager.Instance();
        return actions != null && actions->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0
            && actions->UseAction(ActionType.GeneralAction, MountRoulette);
    });

    // 下面的 MoveTo 要问 vnavmesh 目标脚下哪块地飞得到，它只能在主线程回答；第一次问时它要把沿途哪里相通全算一遍，
    // 大地图上实测 1.7 秒。它在后台找路时会算好同一份并记住，所以先让它找一遍，找到的路不用。
    public void FindWay(int x, int z)
    {
        StopFindingWay();
        Ask(() =>
        {
            // 有的改版没有这个接口，那就和以前一样直接出发。
            if (!findWay.HasFunction || !nearest.HasFunction || objectTable.LocalPlayer is not { } player) return false;
            if (nearest.InvokeFunc(new(x, AboveEverything, z), 5, 2 * AboveEverything) is not { } place) return false;
            var cancel = new CancellationTokenSource();
            var search = findWay.InvokeFunc(player.Position, place, true, cancel.Token);
            // 找不到路也算完了。不看一眼它的错误，会被当成没人处理的异常。
            _ = search.ContinueWith(static done => _ = done.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            way = (search, cancel);
            return true;
        });
    }

    public void StopFindingWay()
    {
        way?.Cancel.Cancel();
        way = null;
    }

    public unsafe bool MoveTo(int x, int z, float range) => Ask(() =>
    {
        // 情报里没有高度，从上往下找那里的地面，和 vnavmesh 自己走向地图旗标时一样。
        if (floor.InvokeFunc(new(x, AboveEverything, z), false, 5) is not { } place) return false;
        var fly = condition[ConditionFlag.InFlight] || condition[ConditionFlag.Diving]
            || IsMounted && Control.GetFlightAllowedStatus() == Control.FlightAllowedStatus.CanFly;
        return move.InvokeFunc(place, fly, range);
    });

    public void Stop() => Ask(() => { stop.InvokeAction(); return true; });

    // 只去不用退出登录就能到的。国服 2026-12-01 合区后全部服务器都算；国际服的其他大区要退到选角色画面，
    // 点一条情报不该把人登出去。
    public bool CanVisit(int world)
        => dataManager.GetExcelSheet<World>().GetRowOrDefault((uint)world) is { } row && Ask(() => canVisit.InvokeFunc(row.Name.ExtractText()));

    public bool ChangeWorld(int world) => Ask(() => changeWorld.InvokeFunc((uint)world));
    public bool CanChangeInstance => Ask(canChangeInstance.InvokeFunc);
    public void ChangeInstance(int instance) => Ask(() => { changeInstance.InvokeAction(instance); return true; });
    public bool IsChanging => Ask(changing.InvokeFunc);
    public void StopChanging() => Ask(() => { stopChanging.InvokeAction(); return true; });

    // 这两个插件随时可能被关掉或更新，游戏刚更新时地址也可能对不上。那时当作办不到，不能影响别的功能。
    private bool Ask(Func<bool> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            if (!failed) warn("Hunt travel failed: " + exception);
            failed = true;
            return false;
        }
    }
}
