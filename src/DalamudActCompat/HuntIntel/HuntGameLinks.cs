using System.Numerics;
using DactAccount.Protocol;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// 往游戏里放东西的只有这两处：点击时在地图上插旗，以及只有自己看得到的聊天行。
internal sealed class HuntGameLinks(IGameGui gameGui, IChatGui chatGui, IDataManager dataManager)
{
    public unsafe void OpenMap(HuntItem item)
    {
        if (Map(item) is not { } map) return;
        // 不知道在哪时只打开地图，不插旗：插在哪里都是错的。
        if (item.PositionUnknown)
        {
            var agent = AgentMap.Instance();
            if (agent != null) agent->OpenMapByMapId(map, (uint)item.Territory);
        }
        else gameGui.OpenMapWithMapLink((uint)item.Territory, map, new Vector3(item.X, 0, item.Z));
    }

    public void Print(string message, HuntItem? item)
    {
        var line = new SeStringBuilder().AddText(message);
        // 副本区编号要写在链接里，点开后看到的才是对的那一个。
        if (item is { PositionUnknown: false } && Map(item) is { } map)
            line.AddText(" ").Append(SeString.CreateMapLinkWithInstance((uint)item.Territory, map, item.Instance > 0 ? item.Instance : null, item.X * 1000, item.Z * 1000));
        chatGui.Print(line.Build(), "DACT");
    }

    private uint? Map(HuntItem item)
        => dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)item.Territory)?.Map.RowId is { } map and not 0 ? map : null;
}
