using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// 从游戏里读玩家在哪，传送和上坐骑也用游戏自己的功能。
internal sealed class HuntTraveller(
    IClientState clientState,
    IPlayerState playerState,
    IObjectTable objectTable,
    ICondition condition,
    IPartyList partyList,
    IAetheryteList aetherytes,
    IDataManager dataManager,
    SafeCalls calls) : IHuntTraveller
{
    private const uint MountRoulette = 9;
    private const byte AetheryteMarker = 3;

    public bool IsLoading => condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] || objectTable.LocalPlayer is null;
    public bool IsInDuty => condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
    // 跨服小队不在小队列表里，要另外看。
    public bool IsInParty => partyList.Length > 1 || condition[ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance] || condition[ConditionFlag.UsingPartyFinder];
    public int World => (int)playerState.CurrentWorld.RowId;
    public int Territory => (int)clientState.TerritoryType;
    public int Instance => (int)clientState.Instance;
    public bool IsMounted => condition[ConditionFlag.Mounted];
    public bool CanMountHere => dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(clientState.TerritoryType)?.Mount ?? false;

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

    private unsafe bool Teleport(uint aetheryte, byte subIndex) => calls.Ask(() =>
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

    public unsafe void Mount() => calls.Ask(() =>
    {
        var actions = ActionManager.Instance();
        return actions != null && actions->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0
            && actions->UseAction(ActionType.GeneralAction, MountRoulette);
    });
}
