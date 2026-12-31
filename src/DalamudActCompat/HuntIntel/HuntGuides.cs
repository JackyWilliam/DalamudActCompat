namespace DalamudActCompat.HuntIntel;

// 玩家选用哪个插件带路。存进配置的是数字，新的只能加在后面。
public enum HuntGuideChoice
{
    Vnavmesh,
    Pathfinder,
}

// 每次出发时选一套。选了别的，但它没打开，或者这里它去不了，就用平时那一套。
internal sealed class HuntGuides(Func<HuntIntelSettings> settings, IReadOnlyDictionary<HuntGuideChoice, HuntGuide> all)
{
    public const HuntGuideChoice Usual = HuntGuideChoice.Vnavmesh;

    public HuntGuide this[HuntGuideChoice choice] => all[choice];

    public HuntGuide Choose()
        => all[settings().Guide] is { Navigator: { State: HelperPlugin.On, WorksHere: true } } chosen ? chosen : all[Usual];
}
