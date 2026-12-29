using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Fflogs;

/// <summary>
/// The DPS FFLogs would give a player for a fight. The meter's own number cannot be compared with
/// a ranking: it always leaves out the time in which no enemy can be hit, and of a pull in several
/// ACT records it leaves out those in which the player did nothing, dead or not.
/// </summary>
internal static class RankedDps
{
    /// <param name="countsDowntime">Whether FFLogs counts the time in which no enemy can be hit
    /// for this fight (see CurrentFflogsEncounterTable.CountsDowntime).</param>
    public static double Of(Encounter fight, Combatant player, bool countsDowntime)
    {
        var time = countsDowntime ? FromPullToLatestAction(fight) : fight.EffectiveDuration;
        return player.TotalDamage / Math.Max(1, time.TotalSeconds);
    }

    // Between two ACT records, and after the last one, the clock stands still: a transition counts
    // once the next record begins, but standing around after a wipe or a kill never does.
    private static TimeSpan FromPullToLatestAction(Encounter fight)
        => fight.SegmentRecords.LastOrDefault()?.EndTime is { } ended && ended > fight.StartTime
            ? ended - fight.StartTime
            : fight.Duration;
}
