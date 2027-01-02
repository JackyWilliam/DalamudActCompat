using System.Globalization;
using DalamudActCompat.ActRuntime;

namespace DalamudActCompat.Infrastructure.Processes;

public sealed record HostLogLine(string Raw, string Act);

/// <summary>
/// Remembers the log lines that tell where the player is, who they are and who is in the party.
/// </summary>
/// <remarks>
/// The parser writes them once, when a zone is entered. Trigger packs set themselves up on the
/// zone line, so a Host that connects after it would leave them asleep until the next zone.
/// </remarks>
public sealed class HostLogContext
{
    private const string ZoneType = "01";
    private const string MapType = "40";
    private const string PlayerType = "02";
    private const string PlayerStatsType = "12";
    private const string PartyType = "11";

    // In the order the parser writes them after entering a zone.
    private static readonly string[] Types = [ZoneType, MapType, PlayerType, PlayerStatsType, PartyType];

    private readonly object sync = new();
    private readonly Dictionary<string, HostLogLine> latest = new(StringComparer.Ordinal);

    public void Observe(string rawLine, string actLine)
    {
        if (TypeOf(rawLine) is not { } type)
        {
            return;
        }

        lock (sync)
        {
            // The old map belongs to the zone that was just left.
            if (type == ZoneType)
            {
                latest.Remove(MapType);
            }

            latest[type] = new HostLogLine(rawLine, actLine);
        }
    }

    /// <summary>
    /// The remembered lines, dated now: triggers measure their delays from a line's own time.
    /// </summary>
    public IReadOnlyList<HostLogLine> At(DateTimeOffset now)
    {
        lock (sync)
        {
            return Types
                .Where(latest.ContainsKey)
                .Select(type => Redate(latest[type], now))
                .ToArray();
        }
    }

    private static string? TypeOf(string rawLine)
        => rawLine.Length > 2 && rawLine[2] == '|'
            ? Array.Find(Types, type => rawLine.StartsWith(type, StringComparison.Ordinal))
            : null;

    private static HostLogLine Redate(HostLogLine line, DateTimeOffset now)
        => new(NetworkLogImporter.RebaseLogLineTimestamp(line.Raw, now), RedateActLine(line.Act, now));

    private static string RedateActLine(string actLine, DateTimeOffset now)
    {
        var prefix = now.ToString("'['HH:mm:ss.fff']'", CultureInfo.InvariantCulture);
        var hasPrefix = actLine.Length >= prefix.Length && actLine[0] == '[' && actLine[prefix.Length - 1] == ']';
        return hasPrefix ? prefix + actLine[prefix.Length..] : actLine;
    }
}
