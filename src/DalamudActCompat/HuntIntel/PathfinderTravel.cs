using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace DalamudActCompat.HuntIntel;

// 探路者（Beta）：找路、走路、走进没有以太之光的地图、换服务器都由它做。只用它公开的接口，没有它的代码。
// 它不会换副本区，副本里也不走。
internal sealed class PathfinderTravel(
    IDalamudPluginInterface pluginInterface,
    IObjectTable objectTable,
    IHuntTraveller player,
    SafeCalls calls,
    Func<string> name) : IHuntNavigator, IHuntCrossing, IHuntWorldChanger
{
    // 显示名。它的内部名和别人撞过，改了又改；接口的名字没有跟着变。
    public const string PluginName = "探路者";
    // 和 DACT 在同一个库里。
    public const string Repository = "https://raw.githubusercontent.com/JackyWilliam/DalamudActCompatRepo/main/pluginmaster.json";

    private readonly ICallGateSubscriber<uint, Vector2, string> goToPoint = pluginInterface.GetIpcSubscriber<uint, Vector2, string>("Pathfinder.GoToPoint");
    private readonly ICallGateSubscriber<uint, string> goToWorld = pluginInterface.GetIpcSubscriber<uint, string>("Pathfinder.GoToWorld");
    private readonly ICallGateSubscriber<string> stop = pluginInterface.GetIpcSubscriber<string>("Pathfinder.Stop");
    private readonly ICallGateSubscriber<bool> travelling = pluginInterface.GetIpcSubscriber<bool>("Pathfinder.Travelling");
    private readonly ICallGateSubscriber<string> asker = pluginInterface.GetIpcSubscriber<string>("Pathfinder.Asker");
    private readonly ICallGateSubscriber<string> status = pluginInterface.GetIpcSubscriber<string>("Pathfinder.Status");
    private HelperLink? link;
    // 它把我们叫作什么。玩家自己点了别的地方，或者别的插件叫了它，就不再是我们的那一趟。
    private string? us;

    public string Name => name();
    public HelperPlugin State => (link ??= new(pluginInterface, calls, PluginName, goToPoint)).State;
    // 新月岛、博兹雅、优雷卡对游戏来说也是副本。
    public bool WorksHere => !player.IsInDuty;
    public bool IsMoving => IsBusy && us is not null && Ask(asker) == us;
    public bool IsChanging => IsMoving;
    private bool IsBusy => calls.Ask(travelling.InvokeFunc);
    public string? WhyStopped => IsBusy || Ask(status) is not { Length: > 0 } said ? null : said;

    public HuntStart MoveTo(int x, int z, float range) => Start(() => goToPoint.InvokeFunc((uint)player.Territory, ShortOf(new(x, z), range)));
    public HuntStart CrossTo(int territory, int x, int z) => Start(() => goToPoint.InvokeFunc((uint)territory, new(x, z)));

    // 去不了的它自己会说，不用先问。
    public bool CanVisit(int world) => true;
    public HuntStart ChangeWorld(int world) => Start(() => goToWorld.InvokeFunc((uint)world));

    // 不是我们叫的那一趟它也不会停，但没必要去问。
    public void Stop()
    {
        if (IsMoving) calls.Do(() => stop.InvokeFunc());
    }

    private HuntStart Start(Func<string> go)
    {
        string? why = null;
        var answered = calls.Ask(() => { why = go(); return true; });
        us = answered && string.IsNullOrEmpty(why) ? Ask(asker) : null;
        return new(us is not null, why);
    }

    private string? Ask(ICallGateSubscriber<string> gate)
    {
        string? said = null;
        calls.Do(() => said = gate.InvokeFunc());
        return said;
    }

    // 它会一直走到那一点上，不能停在远处，所以把那一点往玩家这边挪。
    private Vector2 ShortOf(Vector2 target, float range)
    {
        if (objectTable.LocalPlayer is not { } me) return target;
        var way = new Vector2(me.Position.X, me.Position.Z) - target;
        return way.Length() > range ? target + Vector2.Normalize(way) * range : target;
    }
}
