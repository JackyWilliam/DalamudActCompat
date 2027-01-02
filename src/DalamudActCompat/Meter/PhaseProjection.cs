using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Meter;

/// <summary>
/// Shows one phase as if it were a fight of its own. The meters, their totals, damage shares and
/// the export already know how to read an encounter, so none of them needs a second set of rules
/// for phases.
/// </summary>
internal static class PhaseProjection
{
    public static Encounter Of(Encounter whole, EncounterPhase phase)
    {
        // The same floor the whole pull uses, so the first instant of a phase is not a huge number.
        var seconds = Math.Max(1, phase.CombatSeconds);
        var shares = phase.Combatants.ToDictionary(share => share.Id, StringComparer.OrdinalIgnoreCase);
        var combatants = whole.Combatants.Select(Share).ToArray();

        return whole with
        {
            Id = IdOf(whole.Id, phase.Number),
            ShownPhase = phase.Number,
            StartTime = phase.StartTime,
            EndTime = phase.EndTime,
            CombatDuration = TimeSpan.FromSeconds(seconds),
            IsTransitioning = whole.IsTransitioning && phase.EndTime is null,
            Combatants = combatants,
            ParsedPlayers = whole.ParsedPlayers?.Select(Share).ToArray(),
            JobSummaries = combatants
                .Where(static combatant => !string.IsNullOrWhiteSpace(combatant.Job))
                .GroupBy(static combatant => combatant.Job, StringComparer.OrdinalIgnoreCase)
                .Select(static group => new JobSummary(
                    group.Key,
                    group.Sum(static combatant => combatant.TotalDamage),
                    group.Sum(static combatant => combatant.TotalHealing),
                    group.Count()))
                .ToArray(),

            // These are only recorded for the whole pull. Left in, they would pass for this phase's.
            ActionSummaries = [],
            DeathEvents = [],
            SegmentRecords = [],
            Phases = [],
        };

        Combatant Share(Combatant combatant)
            => shares.TryGetValue(PhaseKey.Of(combatant), out var share)
                ? WithShare(combatant, share, seconds)
                : WithShare(combatant, Nothing, seconds);
    }

    private static readonly PhaseCombatant Nothing =
        new(string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty, 0, 0, 0, 0, 0, 0);

    private static Combatant WithShare(Combatant combatant, PhaseCombatant share, double seconds)
        => combatant with
        {
            TotalDamage = share.Damage,
            TotalHealing = share.Healing,
            Deaths = share.Deaths,
            Dps = share.Damage / Math.Max(1, share.PersonalSeconds),
            EncDps = share.Damage / seconds,
            ExtDps = share.Damage / Math.Max(1, share.ExternalSeconds),
            Rdps = share.RaidDamage / seconds,
            DamageHits = share.DamageHits,
            CriticalHits = share.CriticalHits,
            DirectHits = share.DirectHits,
            CriticalDirectHits = share.CriticalDirectHits,
            HighestDamageAction = share.HighestDamageAction,
            HighestDamage = share.HighestDamage,
            TotalDamageTaken = share.DamageTaken,
            TotalHealingTaken = share.HealingTaken,
            TotalOverheal = Math.Min(share.Healing, share.Overheal),
            HealHits = share.HealHits,
            CriticalHeals = share.CriticalHeals,

            // FFLogs only ranks whole fights, so there is nothing to compare one phase with.
            FflogsPercentile = null,
            FflogsEncounterName = null,
            FflogsDataUpdatedAt = null,
            FflogsMetric = null,
            FflogsDataStale = false,
        };

    // The meter keeps its rows by encounter id. Without an id of its own, a phase would show the
    // whole fight's rows until the next refresh.
    private static Guid IdOf(Guid pull, int number)
    {
        Span<byte> bytes = stackalloc byte[16];
        pull.TryWriteBytes(bytes);
        bytes[15] ^= (byte)number;
        return new Guid(bytes);
    }
}
