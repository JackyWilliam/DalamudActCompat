using System.IO;
using System.Text.Json;

namespace DalamudActCompat.Host;

// The order (MT, ST, H1, …) a player arranged in a trigger pack's settings window. Triggernometry
// keeps it only in memory, so every restart of the Host, a DACT update included, went back to its
// fixed job order, where a paladin always comes after every other tank. The packs then called the
// other tank's part (反馈 61ab28ab, 2026-12-30: 绝妖星 P2 called 数据错误 for three rounds).
internal sealed class TriggernometryPartyOrder(string path)
{
    // Enough for the groups somebody plays with; the oldest one goes first.
    internal const int MaximumParties = 20;
    private const long MaximumFileBytes = 256 * 1024;

    // The arrangement last used by exactly these players, or null. Another group says nothing
    // about this one: who takes which part is agreed between the players, not given by the jobs.
    internal IReadOnlyList<string>? Recall(IReadOnlyCollection<string> players)
        => IsUsable(players)
            ? Read().FirstOrDefault(order => order.Length == players.Count && players.All(order.Contains))
            : null;

    internal void Remember(IReadOnlyList<string> order)
    {
        if (!IsUsable(order)) return;
        var known = Read();
        if (known.FirstOrDefault() is { } latest && latest.SequenceEqual(order, StringComparer.Ordinal)) return;
        string[][] parties =
        [
            [.. order],
            .. known.Where(other => other.Length != order.Count || !order.All(other.Contains)).Take(MaximumParties - 1),
        ];
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Replaced as a whole, so a Host that ends halfway leaves the previous file.
        var temporary = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(parties));
        File.Move(temporary, path, overwrite: true);
    }

    // Two players with the same name, or an empty seat, cannot be told apart by name.
    private static bool IsUsable(IReadOnlyCollection<string> players)
        => players.Count > 1 && !players.Any(string.IsNullOrWhiteSpace) &&
           players.Distinct(StringComparer.Ordinal).Count() == players.Count;

    private string[][] Read()
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaximumFileBytes) return [];
            return JsonSerializer.Deserialize<string[][]>(File.ReadAllText(path))?
                .Where(order => order is not null && IsUsable(order)).ToArray() ?? [];
        }
        catch (JsonException)
        {
            // A damaged file only costs the remembered orders.
            return [];
        }
    }
}
