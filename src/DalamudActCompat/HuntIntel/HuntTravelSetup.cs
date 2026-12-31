using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudActCompat.UI;

namespace DalamudActCompat.HuntIntel;

// 过去一趟要用到的东西，在这里装到一起。用哪个插件带路只在这里决定，别处只认接口。
internal sealed record HuntTravelParts(IHuntTraveller Player, IReadOnlyDictionary<HuntGuideChoice, HuntGuide> Guides)
{
    public static HuntTravelParts Create(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        IPlayerState playerState,
        IObjectTable objectTable,
        ICondition condition,
        IPartyList partyList,
        IAetheryteList aetherytes,
        IDataManager dataManager,
        UiText text,
        Action<string> warn)
    {
        var calls = new SafeCalls(warn);
        var player = new HuntTraveller(clientState, playerState, objectTable, condition, partyList, aetherytes, dataManager, calls);
        var vnavmesh = new VnavmeshNavigator(pluginInterface, objectTable, condition, calls);
        var lifestream = new LifestreamTravel(pluginInterface, dataManager, calls);
        var pathfinder = new PathfinderTravel(pluginInterface, objectTable, player, calls, () => text.Get("探路者", "Pathfinder"));
        return new(player, new Dictionary<HuntGuideChoice, HuntGuide>
        {
            [HuntGuideChoice.Vnavmesh] = new(vnavmesh, vnavmesh, null, lifestream, lifestream),
            [HuntGuideChoice.Pathfinder] = new(pathfinder, null, pathfinder, pathfinder, lifestream),
        });
    }
}
