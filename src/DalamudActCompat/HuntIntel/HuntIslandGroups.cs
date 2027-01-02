using DactAccount.Protocol;

namespace DalamudActCompat.HuntIntel;

// 岛里的一个 FATE，都是游戏表里的原值。Quest 是做完才会遇到它的任务，0 表示没有要求；Treasure 表示跟着它能找到宝箱。
internal sealed record HuntIslandFate(int Id, string Island, int Territory, int Quest, bool Treasure);

internal enum HuntIslandGroupKind
{
    Layer,
    Treasure,
    Other,
}

// 岛里可以一起勾的一组 FATE。Id 会存进设置，不能改；Layer 从 1 数起，只有分层的才有。
internal sealed record HuntIslandGroup(string Id, string Island, HuntIslandGroupKind Kind, int Territory, int Layer, IReadOnlyList<int> Fates)
{
    private const char Separator = '/';

    public static string IdOf(string island, string name) => island + Separator + name;

    public static bool IsIn(string id, string island) => id.StartsWith(island + Separator, StringComparison.Ordinal);
}

// 岛里的 FATE 分成哪几组。第一次问到时才在后台读游戏文件。
internal sealed class HuntIslandGroups(Func<IReadOnlyList<HuntIslandFate>> read, Action<string> warn)
{
    private Task<IReadOnlyList<HuntIslandGroup>>? reading;

    // 为空表示还在读。读不了时是空的名单，那时整个岛一起开关。
    public IReadOnlyList<HuntIslandGroup>? Known
    {
        get
        {
            reading ??= Task.Run(Read);
            return reading.IsCompleted ? reading.Result : null;
        }
    }

    private IReadOnlyList<HuntIslandGroup> Read()
    {
        try
        {
            return Group(read());
        }
        catch (Exception exception)
        {
            warn("The FATEs of the field operations cannot be told apart: " + exception.GetType().Name);
            return [];
        }
    }

    // 按任务一步步开放的地方，同一张地图里先开放的是第一层。别的地方只把找宝箱的和其余的分开。
    internal static IReadOnlyList<HuntIslandGroup> Group(IReadOnlyList<HuntIslandFate> fates)
        => [.. fates.GroupBy(fate => fate.Island).SelectMany(island => island.All(fate => fate.Quest > 0) ? Layers(island) : Treasures(island))];

    private static IEnumerable<HuntIslandGroup> Layers(IGrouping<string, HuntIslandFate> island)
        => island.GroupBy(fate => fate.Territory).OrderBy(map => map.Key)
            .SelectMany(map => map.GroupBy(fate => fate.Quest).OrderBy(layer => layer.Key)
                .Select((layer, index) => New(island.Key, $"{map.Key}/{index + 1}", HuntIslandGroupKind.Layer, layer, map.Key, index + 1)));

    private static IEnumerable<HuntIslandGroup> Treasures(IGrouping<string, HuntIslandFate> island)
        => island.GroupBy(fate => fate.Treasure).OrderByDescending(group => group.Key)
            .Select(group => New(island.Key, group.Key ? "treasure" : "other", group.Key ? HuntIslandGroupKind.Treasure : HuntIslandGroupKind.Other, group));

    private static HuntIslandGroup New(string island, string name, HuntIslandGroupKind kind, IEnumerable<HuntIslandFate> fates, int territory = 0, int layer = 0)
        => new(HuntIslandGroup.IdOf(island, name), island, kind, territory, layer, [.. fates.Select(fate => fate.Id).Order()]);
}
