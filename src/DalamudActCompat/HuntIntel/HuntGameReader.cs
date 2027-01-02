using System.Runtime.CompilerServices;
using DactAccount.Protocol;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

internal interface IHuntGame
{
    // 每帧都会问，必须很便宜。
    bool IsLoading { get; }

    // 以下在主线程调用。asked 是账号程序上一次的回答，里面写着要读哪些；还没有回答过时为空。
    HuntScene? ReadScene(HuntView? asked, int visit);

    // 以下在后台线程调用。
    HuntSheets ReadSheets();
    IReadOnlyList<HuntIslandFate> ReadIslandFates();
}

// 只读取游戏里已有的内容，原样交出去。
internal sealed class HuntGameReader(
    IClientState clientState,
    IPlayerState playerState,
    IObjectTable objectTable,
    IFateTable fateTable,
    ICondition condition,
    IDataManager dataManager,
    Func<string?> clientRegion,
    Action<string> warn) : IHuntGame
{
    // 游戏最多同时载入 100 个玩家和怪。快满时远处的怪不会出现，没看到也就不能说明那里没有。
    private const int Crowded = 80;

    private bool eventsUnavailable;
    private int dataCenterWorld;
    private int dataCenter;
    private int[] dataCenterWorlds = [];

    public bool IsLoading => condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];

    public HuntScene? ReadScene(HuntView? asked, int visit)
    {
        if (!clientState.IsLoggedIn || IsLoading) return null;
        // PvP 里除了“在 PvP”什么都不读。
        if (clientState.IsPvP) return new() { Visit = visit, Pvp = true };
        if (!playerState.IsLoaded || objectTable.LocalPlayer is null) return null;
        var world = (int)playerState.CurrentWorld.RowId;
        ReadDataCenter(world);
        return new()
        {
            Region = clientRegion(),
            World = world,
            DataCenter = dataCenter,
            DataCenterWorlds = dataCenterWorlds,
            Territory = (int)clientState.TerritoryType,
            Instance = (int)clientState.Instance,
            Visit = visit,
            Duty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95],
            Npcs = asked is { Watch.Count: > 0 } ? ReadNpcs(asked.Watch.ToHashSet()) : [],
            Fates = ReadFates(),
            Events = asked is { WatchEvents: true } ? ReadEvents() : [],
            Near = asked is { WatchPoints.Count: > 0 } ? ReadNear(asked.WatchPoints, asked.WatchWithin) : [],
        };
    }

    private HuntNpc[] ReadNpcs(IReadOnlySet<int> wanted)
    {
        var found = new List<HuntNpc>();
        foreach (var item in objectTable.CharacterManagerObjects)
        {
            if (item.ObjectKind != ObjectKind.BattleNpc || !wanted.Contains((int)item.BaseId) || item is not ICharacter npc) continue;
            // 向上取整：还剩一点血时不能变成 0。刚出现的对象可能还没有血量，不能当成 0。
            int? health = npc.MaxHp == 0 ? null : (int)Math.Ceiling(npc.CurrentHp * 100.0 / npc.MaxHp);
            found.Add(new((int)npc.BaseId, health, npc.IsDead, npc.StatusFlags.HasFlag(StatusFlags.InCombat), Whole(npc.Position.X), Whole(npc.Position.Z)));
        }
        return [.. found];
    }

    // 只说靠近哪几个点，玩家自己的位置不交出去。不算高度：飞得再高，地上的怪照样载入。
    private HuntPoint[] ReadNear(IReadOnlyList<HuntPoint> points, int within)
    {
        var self = objectTable.LocalPlayer!.Position;
        var near = points.Where(point => MathF.Pow(point.X - self.X, 2) + MathF.Pow(point.Z - self.Z, 2) <= (float)within * within).ToArray();
        if (near.Length == 0) return near;
        return objectTable.CharacterManagerObjects.Count(item => item.ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc) < Crowded ? near : [];
    }

    private HuntFate[] ReadFates()
        => fateTable.Select(fate => new HuntFate(fate.FateId, (int)fate.State, fate.HasBonus, fate.StartTimeEpoch, fate.Duration,
            Whole(fate.Position.X), Whole(fate.Position.Z), fate.Progress)).ToArray();

    private unsafe HuntEvent[] ReadEvents()
    {
        if (eventsUnavailable) return [];
        try
        {
            var container = DynamicEventContainer.GetInstance();
            if (container == null) return [];
            var found = new List<HuntEvent>();
            foreach (ref var item in container->Events)
            {
                if (item.DynamicEventId == 0) continue;
                found.Add(new(item.DynamicEventId, (int)item.State, item.StartTimestamp, Whole(item.MapMarker.Position.X), Whole(item.MapMarker.Position.Z),
                    item.Participants));
            }
            return [.. found];
        }
        catch (Exception exception)
        {
            // 游戏刚更新时可能找不到这个地址。每秒重试也不会好，其他内容照常。
            eventsUnavailable = true;
            warn("Critical engagements cannot be read: " + exception.GetType().Name);
            return [];
        }
    }

    // 游戏表里的大区不可靠，只能从运行中的游戏取。换服务器后才需要重新读。
    private unsafe void ReadDataCenter(int world)
    {
        if (world == dataCenterWorld) return;
        (dataCenter, dataCenterWorlds) = (0, []);
        var helper = WorldHelper.Instance();
        if (helper == null || !helper->IsLoaded) return;
        var worlds = new List<int>();
        foreach (var pair in helper->DataCenterWorlds)
        {
            if (HuntNames.IsWorld(dataManager, pair.Item1, world)) worlds.Add(pair.Item1);
            if (pair.Item1 == world) dataCenter = pair.Item2.DataCenter;
        }
        // 没找到自己，说明列表还是上一个大区的，下次再读。
        if (dataCenter == 0) return;
        worlds.Sort();
        // 国服这里可能是全部服务器，见 ChineseDataCenters。
        dataCenterWorlds = ChineseDataCenters.IndexOf(world) is >= 0 and var chinese ? [.. ChineseDataCenters.Worlds(chinese)] : [.. worlds];
        dataCenterWorld = world;
    }

    public HuntSheets ReadSheets()
    {
        var spawns = dataManager.GetExcelSheet<NotoriousMonsterTerritory>();
        var fates = dataManager.GetExcelSheet<Fate>().Where(row => !row.Name.IsEmpty).ToArray();
        var places = new HuntFatePlaces(dataManager, warn).Read(fates, dataManager.GetExcelSheet<TerritoryType>());
        return new()
        {
            Monsters = dataManager.GetExcelSheet<NotoriousMonster>().Where(row => row.BNpcBase.RowId != 0)
                .Select(row => new HuntMonsterRow((int)row.RowId, (int)row.BNpcBase.RowId, row.Rank)).ToArray(),
            Territories = dataManager.GetExcelSheet<TerritoryType>().Where(row => row.PlaceName.RowId != 0 && row.Map.RowId != 0)
                .Select(row => new HuntTerritoryRow((int)row.RowId, (int)row.ExVersion.RowId, (int)row.TerritoryIntendedUse.RowId, row.IsPvpZone,
                    (int)row.ContentFinderCondition.RowId, row.NotoriousMonsterTerritory.RowId == 0 ? []
                        : spawns.GetRow(row.NotoriousMonsterTerritory.RowId).NotoriousMonsters.Where(item => item.RowId != 0).Select(item => (int)item.RowId).ToArray()))
                .ToArray(),
            Fates = fates.Select(row => new HuntFateRow((int)row.RowId, Flags(row), places.GetValueOrDefault(row.RowId), row.ClassJobLevel)).ToArray(),
            Events = dataManager.GetExcelSheet<Lumina.Excel.Sheets.DynamicEvent>().Where(row => !row.Name.IsEmpty)
                .Select(row => new HuntEventRow((int)row.RowId, row.MaxParticipants)).ToArray(),
        };
    }

    // Fate.Rule 里的一种：找到目标、带着走的那一种。优雷卡和新月岛里的都会带去找宝箱，别处的多半是护送。
    private const byte TreasureRule = 4;

    public IReadOnlyList<HuntIslandFate> ReadIslandFates()
    {
        var maps = dataManager.GetExcelSheet<TerritoryType>().Where(map => HuntFatePlaces.Island(map) is not null).ToDictionary(map => (int)map.RowId);
        var fates = dataManager.GetExcelSheet<Fate>().Where(row => !row.Name.IsEmpty).ToArray();
        var places = new HuntFatePlaces(dataManager, warn).Read(fates, maps.Values);
        return [.. fates.Where(row => places.ContainsKey(row.RowId))
            .Select(row => new HuntIslandFate((int)row.RowId, HuntFatePlaces.Island(maps[places[row.RowId]])!, places[row.RowId], (int)row.RequiredQuest.RowId, row.Rule == TreasureRule))];
    }

    private static int Flags(Fate row)
    {
        var flags = row.SpecialFate ? 1 : 0;
        // 这些列还没有正式名字。Lumina 改名后旧插件会找不到它们，不能因此整张表都读不了。
        try { return flags | UnnamedFlags(row); }
        catch (MissingMemberException) { return flags; }
    }

    // 找不到成员的错误在进入方法时抛出，所以必须是单独的方法。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int UnnamedFlags(Fate row)
        => (row.Unknown8 ? 2 : 0) | (row.Unknown15 ? 4 : 0) | (row.AdventEvent ? 8 : 0) | (row.MoonFaireEvent ? 16 : 0) | (row.Unknown9 ? 32 : 0);

    private static int Whole(float value) => float.IsFinite(value) ? (int)MathF.Round(value) : 0;
}
