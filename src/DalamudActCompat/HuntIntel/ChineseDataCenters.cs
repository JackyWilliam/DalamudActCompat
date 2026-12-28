namespace DalamudActCompat.HuntIntel;

// 国服四个大区各有哪些服务器。2026-12-01 维护后游戏自己的表把国服全写成了“陆行鸟”，还多出没开的服务器，
// 合区后去哪个服务器都一样换，但玩家说的仍然是这四个大区，选服务器也按它们分。名单照官方的服务器状态页；官方开了新服要在这里加上。
internal static class ChineseDataCenters
{
    private static readonly (string Name, int[] Worlds)[] All =
    [
        ("陆行鸟", [1042, 1044, 1060, 1081, 1167, 1173, 1174, 1175]),
        ("莫古力", [1076, 1113, 1121, 1166, 1170, 1171, 1172, 1176]),
        ("猫小胖", [1043, 1045, 1106, 1169, 1177, 1178, 1179]),
        ("豆豆柴", [1180, 1183, 1186, 1192, 1201]),
    ];

    // 不是国服，或者是比这份名单更晚开的服务器时，返回 -1，这时仍以游戏给的为准。
    public static int IndexOf(int world) => Array.FindIndex(All, item => item.Worlds.Contains(world));

    public static string Name(int index) => All[index].Name;

    public static IReadOnlyList<int> Worlds(int index) => All[index].Worlds;
}
