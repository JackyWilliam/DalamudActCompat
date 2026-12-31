using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace DalamudActCompat.HuntIntel;

// 找路和走路全部交给 vnavmesh。只用它公开的接口，没有它的代码。
internal sealed class VnavmeshNavigator(
    IDalamudPluginInterface pluginInterface,
    IObjectTable objectTable,
    ICondition condition,
    SafeCalls calls) : IHuntNavigator, IHuntPreparation
{
    public const string PluginName = "vnavmesh";
    // 作者自己的库。国服以前常用的那个库已经不再提供它了。
    public const string Repository = "https://puni.sh/api/repository/veyn";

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
    private HelperLink? link;
    private (Task Search, CancellationTokenSource Cancel)? way;

    public string Name => PluginName;
    public bool WorksHere => true;
    // 它不说。
    public string? WhyStopped => null;
    public HelperPlugin State => (link ??= new(pluginInterface, calls, PluginName, move)).State;
    public bool IsMapReady => calls.Ask(mapReady.InvokeFunc);
    public bool IsFindingWay => way is { Search.IsCompleted: false };

    public float MapProgress
    {
        get
        {
            var done = -1f;
            calls.Do(() => done = mapProgress.InvokeFunc());
            return done;
        }
    }

    public bool IsMoving => calls.Ask(finding.InvokeFunc) || calls.Ask(following.InvokeFunc);

    // 下面的 MoveTo 要问 vnavmesh 目标脚下哪块地飞得到，它只能在主线程回答；第一次问时它要把沿途哪里相通全算一遍，
    // 大地图上实测 1.7 秒。它在后台找路时会算好同一份并记住，所以先让它找一遍，找到的路不用。
    public void FindWay(int x, int z)
    {
        StopFindingWay();
        calls.Ask(() =>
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

    public unsafe HuntStart MoveTo(int x, int z, float range) => new(calls.Ask(() =>
    {
        // 情报里没有高度，从上往下找那里的地面，和 vnavmesh 自己走向地图旗标时一样。
        if (floor.InvokeFunc(new(x, AboveEverything, z), false, 5) is not { } place) return false;
        var fly = condition[ConditionFlag.InFlight] || condition[ConditionFlag.Diving]
            || condition[ConditionFlag.Mounted] && Control.GetFlightAllowedStatus() == Control.FlightAllowedStatus.CanFly;
        return move.InvokeFunc(place, fly, range);
    }));

    public void Stop() => calls.Do(stop.InvokeAction);
}
