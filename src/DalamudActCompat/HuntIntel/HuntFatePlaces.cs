using Dalamud.Plugin.Services;
using Lumina.Data.Files;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// FATE 在哪张地图，表里没有写：Fate.Location 只是一个区域的编号，那个区域要到各张地图自己的文件里去找。
internal sealed class HuntFatePlaces(IDataManager dataManager, Action<string> warn)
{
    // 一张地图里放着这种区域的两个文件。
    private static readonly string[] Files = ["planmap.lgb", "planevent.lgb"];
    // 优雷卡、博兹雅、新月岛。
    private static readonly uint[] FieldOperations = [41, 48, 61];

    // 按 Fate 的行号给出 TerritoryType 的行号。找不到的不写。
    public IReadOnlyDictionary<uint, int> Read(IReadOnlyCollection<Fate> fates, IEnumerable<TerritoryType> maps)
    {
        var areas = fates.Where(fate => fate.Location != 0).ToLookup(fate => fate.Location, fate => fate.RowId);
        var found = new Dictionary<uint, int>();
        string? problem = null;
        // 只有野外才有 FATE。全部地图有一千多张，都读一遍要好几秒。
        foreach (var map in maps.Where(map => map.NotoriousMonsterTerritory.RowId != 0 || FieldOperations.Contains(map.TerritoryIntendedUse.RowId)))
        {
            try
            {
                foreach (var area in Areas(map.Bg.ToString()))
                    foreach (var fate in areas[area]) found.TryAdd(fate, (int)map.RowId);
            }
            catch (Exception exception)
            {
                // 游戏更新后文件的格式可能变了。少了地图只是勾选时没法按版本分，其余照常。
                problem ??= exception.GetType().Name;
            }
        }
        if (problem is not null) warn("The maps of some FATEs are not known: " + problem);
        return found;
    }

    private IEnumerable<uint> Areas(string background)
    {
        const string level = "/level/";
        var end = background.IndexOf(level, StringComparison.Ordinal);
        if (end < 0) return [];
        var folder = "bg/" + background[..(end + level.Length)];
        return Files.Select(file => dataManager.GetFile<LgbFile>(folder + file)).OfType<LgbFile>()
            .SelectMany(file => file.Layers).SelectMany(layer => layer.InstanceObjects).Select(item => item.InstanceId);
    }
}
