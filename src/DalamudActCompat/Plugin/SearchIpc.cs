using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using DalamudActCompat.UI;

namespace DalamudActCompat.Plugin;

// 全局搜索 for other plugins, such as one with its own quick search. They get the same
// entries, jumps and switches as DACT's own box, plus one open/close switch per overlay, so a
// setting added to the search index shows up there without touching this file. Call it from the
// UI draw or framework thread, like any other DACT window code.
//   List()        every entry: Id (same in every language), Group (0 setting, 1 page, 2 help),
//                 Title, Where, Keywords, On (null when the entry is not a switch)
//   Open(id)      opens DACT at that place; false when the entry does not exist
//   Set(id, on)   flips a switch without opening DACT; false when there is no such switch, or it
//                 did not take (an overlay cannot open while the parser is stopped)
// Before sign-in and Discord binding, or while banned, the list is empty and the others return
// false: DACT's own search is unavailable then too.
// Only framework types cross the boundary, which spares both sides a JSON round trip. To change a
// signature, add a new name; plugins built against the old one would fail on it.
internal sealed class SearchIpc : IDisposable
{
    internal const string ListName = "DalamudActCompat.Search.List";
    internal const string OpenName = "DalamudActCompat.Search.Open";
    internal const string SetName = "DalamudActCompat.Search.Set";

    private readonly ICallGateProvider<List<(string Id, int Group, string Title, string Where, string Keywords, bool? On)>> list;
    private readonly ICallGateProvider<string, bool> open;
    private readonly ICallGateProvider<string, bool, bool> set;

    public SearchIpc(IDalamudPluginInterface pluginInterface, ControlCenterWindow controlCenter, Func<bool> isAccessAllowed)
    {
        list = pluginInterface.GetIpcProvider<List<(string, int, string, string, string, bool?)>>(ListName);
        open = pluginInterface.GetIpcProvider<string, bool>(OpenName);
        set = pluginInterface.GetIpcProvider<string, bool, bool>(SetName);
        list.RegisterFunc(() => isAccessAllowed() ? controlCenter.ListSharedSearch() : []);
        open.RegisterFunc(id => isAccessAllowed() && controlCenter.OpenSharedSearch(id));
        set.RegisterFunc((id, on) => isAccessAllowed() && controlCenter.SetSharedSearch(id, on));
    }

    public void Dispose()
    {
        list.UnregisterFunc();
        open.UnregisterFunc();
        set.UnregisterFunc();
    }
}
