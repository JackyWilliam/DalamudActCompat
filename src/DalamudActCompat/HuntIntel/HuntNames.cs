using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using DactAccount.Protocol;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.HuntIntel;

// 界面要显示的名称，都在主线程取。测试和离线预览用别的来源。
internal interface IHuntNames
{
    string? Target(string kind, int id);
    string Territory(int id);
    int TerritoryExpansion(int id);
    string Expansion(int id);
    string World(int id);
    Vector2 Coordinates(int territory, int x, int z);
    // current 是玩家所在的服务器。
    bool IsWorld(int id, int current);
    IReadOnlyList<(string DataCenter, IReadOnlyList<int> Worlds)> Worlds(int current);
    IReadOnlyList<int> FindFates(string query);
}

internal sealed partial class HuntNames(IDataManager dataManager) : IHuntNames
{
    // 列表每帧都要画几百行，不能每次都去翻表。
    private readonly Dictionary<(string Kind, int Id), string?> targetNames = [];
    private readonly Dictionary<int, string> territoryNames = [];
    private readonly Dictionary<int, string> worldNames = [];

    // 表里没有这一行时返回 null，界面就不显示它。
    public string? Target(string kind, int id)
        => targetNames.TryGetValue((kind, id), out var name) ? name : targetNames[(kind, id)] = ReadTarget(kind, id);

    private string? ReadTarget(string kind, int id)
    {
        var name = kind switch
        {
            HuntKind.Fate => dataManager.GetExcelSheet<Fate>().GetRowOrDefault((uint)id)?.Name.ToString(),
            HuntKind.Engagement => dataManager.GetExcelSheet<DynamicEvent>().GetRowOrDefault((uint)id)?.Name.ToString(),
            _ => dataManager.GetExcelSheet<NotoriousMonster>().GetRowOrDefault((uint)id)?.BNpcName.ValueNullable?.Singular.ToString(),
        };
        // 德语单数名带有 [a] 这样的变格标记；英语单数名首字母可能是小写。
        name = GrammarMark().Replace(name ?? "", "").Trim();
        return name.Length == 0 ? null : char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
    }

    public string Territory(int id)
        => territoryNames.TryGetValue(id, out var name) ? name
            : territoryNames[id] = OrNumber(dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)id)?.PlaceName.ValueNullable?.Name.ToString(), id);

    public int TerritoryExpansion(int id) => (int)(dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)id)?.ExVersion.RowId ?? 0);

    public string Expansion(int id) => dataManager.GetExcelSheet<ExVersion>().GetRowOrDefault((uint)id)?.Name.ToString() ?? "";

    public string World(int id)
        => worldNames.TryGetValue(id, out var name) ? name
            : worldNames[id] = OrNumber(dataManager.GetExcelSheet<World>().GetRowOrDefault((uint)id)?.Name.ToString(), id);

    private static string OrNumber(string? name, int id) => string.IsNullOrEmpty(name) ? id.ToString(CultureInfo.InvariantCulture) : name;

    public Vector2 Coordinates(int territory, int x, int z)
        => dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)territory)?.Map.ValueNullable is { } map ? MapUtil.WorldToMap(new Vector2(x, z), map) : default;

    // 游戏的服务器表里混着内部条目，有些连大区都填着，选了就什么都看不到。真的服务器和玩家所在的
    // 在同一段编号里（国服都是 1 千多，韩服都是 2 千多）；国际服那一段还要看有没有公开。
    internal static bool IsWorld(int id, int current, Func<int, bool> isPublic)
        => id == current || (ChineseDataCenters.IndexOf(current) >= 0 ? ChineseDataCenters.IndexOf(id) >= 0
            : id / 1000 == current / 1000 && (id >= 1000 || isPublic(id)));

    internal static bool IsWorld(IDataManager dataManager, int id, int current)
        => IsWorld(id, current, world => dataManager.GetExcelSheet<World>().GetRowOrDefault((uint)world)?.IsPublic == true);

    public bool IsWorld(int id, int current) => IsWorld(dataManager, id, current);

    // 大区只能从运行中的游戏取，取不到时没有可选的服务器。自己的大区排在最前。
    public unsafe IReadOnlyList<(string DataCenter, IReadOnlyList<int> Worlds)> Worlds(int current)
    {
        var helper = WorldHelper.Instance();
        if (helper == null || !helper->IsLoaded) return [];
        var found = new List<(int DataCenter, int World)>();
        foreach (var pair in helper->AllWorlds)
        {
            if (pair.Item2.DataCenter == 0 || !IsWorld(pair.Item1, current)) continue;
            worldNames[pair.Item1] = pair.Item2.NameString;
            found.Add((pair.Item2.DataCenter, pair.Item1));
        }
        return Group(found, current, id => dataManager.GetExcelSheet<WorldDCGroupType>().GetRowOrDefault((uint)id)?.Name.ToString() ?? "");
    }

    internal static IReadOnlyList<(string DataCenter, IReadOnlyList<int> Worlds)> Group(IEnumerable<(int DataCenter, int World)> found, int current, Func<int, string> name)
        => found.GroupBy(item => (Chinese: ChineseDataCenters.IndexOf(item.World), Id: ChineseDataCenters.IndexOf(item.World) >= 0 ? 0 : item.DataCenter))
            .OrderBy(group => group.All(item => item.World != current)).ThenBy(group => group.Key)
            .Select(group => (group.Key.Chinese >= 0 ? ChineseDataCenters.Name(group.Key.Chinese) : name(group.Key.Id),
                (IReadOnlyList<int>)group.Select(item => item.World).Order().ToArray())).ToArray();

    public IReadOnlyList<int> FindFates(string query)
        => dataManager.GetExcelSheet<Fate>().Where(row => row.Name.ToString().Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .Select(row => (int)row.RowId).ToArray();

    [GeneratedRegex(@"\[[a-z]\]")]
    private static partial Regex GrammarMark();
}
