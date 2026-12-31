using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// 换服务器和副本区全部交给 Lifestream。只用它公开的接口，没有它的代码。
internal sealed class LifestreamTravel(IDalamudPluginInterface pluginInterface, IDataManager dataManager, SafeCalls calls)
    : IHuntWorldChanger, IHuntInstanceChanger
{
    public const string PluginName = "Lifestream";
    // 作者自己的库，国服和国际服是同一个。
    public const string Repository = "https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json";

    private readonly ICallGateSubscriber<string, bool> canVisit = pluginInterface.GetIpcSubscriber<string, bool>("Lifestream.CanVisitSameDC");
    private readonly ICallGateSubscriber<uint, bool> changeWorld = pluginInterface.GetIpcSubscriber<uint, bool>("Lifestream.ChangeWorldById");
    private readonly ICallGateSubscriber<bool> canChangeInstance = pluginInterface.GetIpcSubscriber<bool>("Lifestream.CanChangeInstance");
    private readonly ICallGateSubscriber<int, object> changeInstance = pluginInterface.GetIpcSubscriber<int, object>("Lifestream.ChangeInstance");
    private readonly ICallGateSubscriber<bool> changing = pluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy");
    private readonly ICallGateSubscriber<object> stopChanging = pluginInterface.GetIpcSubscriber<object>("Lifestream.Abort");
    private HelperLink? link;

    public string Name => PluginName;
    public HelperPlugin State => (link ??= new(pluginInterface, calls, PluginName, changeWorld)).State;

    // 只去不用退出登录就能到的。国服 2026-12-01 合区后全部服务器都算；国际服的其他大区要退到选角色画面，
    // 点一条情报不该把人登出去。
    public bool CanVisit(int world)
        => dataManager.GetExcelSheet<World>().GetRowOrDefault((uint)world) is { } row && calls.Ask(() => canVisit.InvokeFunc(row.Name.ExtractText()));

    // 不接的时候多半是在忙别的，它不说为什么。
    public HuntStart ChangeWorld(int world) => new(calls.Ask(() => changeWorld.InvokeFunc((uint)world)));
    public bool CanChangeInstance => calls.Ask(canChangeInstance.InvokeFunc);
    public void ChangeInstance(int instance) => calls.Do(() => changeInstance.InvokeAction(instance));
    public bool IsChanging => calls.Ask(changing.InvokeFunc);
    public void Stop() => calls.Do(stopChanging.InvokeAction);
}
