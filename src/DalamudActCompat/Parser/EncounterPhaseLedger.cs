using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Parser;

/// <summary>
/// Divides the running totals of a pull into phases. ACT only reports totals, so a phase is what
/// was added since the totals at its start. That way the phases always add up to the whole pull,
/// and the whole pull is counted exactly as it was before phases existed.
/// </summary>
internal sealed class EncounterPhaseLedger
{
    private readonly List<EncounterPhase> finished = [];
    private readonly Dictionary<string, (string Action, long Amount)> highestHits = new(StringComparer.OrdinalIgnoreCase);
    private Totals atPhaseStart = Totals.None;
    private Totals latest = Totals.None;
    private DateTimeOffset phaseStart;
    private int phase;

    public void Reset()
    {
        finished.Clear();
        highestHits.Clear();
        atPhaseStart = Totals.None;
        latest = Totals.None;
        phaseStart = default;
        phase = 0;
    }

    /// <param name="pull">The pull so far, as the meter shows it.</param>
    /// <param name="update">The ACT update it was built from.</param>
    public Encounter Attach(Encounter pull, ActEncounterSnapshot update, DateTimeOffset now)
    {
        Enter(update.Phase, pull.StartTime, now);
        if (phase == 0) return pull;

        // Only after the phase was settled: the hits an update carries belong to the phase it names.
        // An update can still name the phase before when the game has just moved on.
        if (update.Phase == phase) RememberHighestHits(update);
        return Attach(pull);
    }

    /// <summary>The pull as it is saved: the phase that was running ends with it.</summary>
    public Encounter Complete(Encounter pull)
    {
        var completed = phase == 0 ? pull : Attach(pull);
        Reset();
        return completed;
    }

    private Encounter Attach(Encounter pull)
    {
        latest = Totals.Of(pull);
        return pull with { Phases = [.. finished, Current(pull.EndTime)] };
    }

    private void Enter(int observed, DateTimeOffset pullStart, DateTimeOffset now)
    {
        // Zero is "not known", for example between a wipe and the next pull. A phase never runs
        // backwards within a pull either, so a smaller number is not a new phase.
        if (observed <= phase) return;

        if (phase > 0)
        {
            // The totals from before the change close the old phase. The game shows the next boss
            // after a pause without targets, so there is no damage in between to argue about.
            finished.Add(Current(now));
            atPhaseStart = latest;
        }

        phaseStart = phase == 0 ? pullStart : now;
        phase = observed;
        highestHits.Clear();
    }

    private void RememberHighestHits(ActEncounterSnapshot update)
    {
        foreach (var combatant in (update.ParsedPlayers ?? []).Concat(update.Combatants))
        {
            // One phase can span several ACT encounters, and each starts its own maximum.
            if (combatant.PhaseHighestDamage > highestHits.GetValueOrDefault(combatant.Id).Amount)
            {
                highestHits[combatant.Id] = (combatant.PhaseHighestDamageAction, combatant.PhaseHighestDamage);
            }
        }
    }

    private EncounterPhase Current(DateTimeOffset? endTime)
        => new(
            phase,
            phaseStart,
            endTime,
            Math.Max(0, latest.CombatSeconds - atPhaseStart.CombatSeconds),
            latest.Combatants.Select(pair => Since(pair.Key, pair.Value)).ToArray());

    private PhaseCombatant Since(string id, CombatantTotals now)
    {
        var before = atPhaseStart.Combatants.GetValueOrDefault(id, CombatantTotals.None);
        var highest = highestHits.GetValueOrDefault(id, (string.Empty, 0));

        // ACT may correct a total downwards (a hit the server never confirmed). That must not
        // show up as negative damage in the phase that happens to be running.
        return new PhaseCombatant(
            id,
            Math.Max(0, now.Row.TotalDamage - before.Row.TotalDamage),
            Math.Max(0, now.RaidDamage - before.RaidDamage),
            Math.Max(0, now.PersonalSeconds - before.PersonalSeconds),
            Math.Max(0, now.ExternalSeconds - before.ExternalSeconds),
            Math.Max(0, now.Row.TotalHealing - before.Row.TotalHealing),
            Math.Max(0, now.Row.Deaths - before.Row.Deaths),
            Math.Max(0, now.Row.DamageHits - before.Row.DamageHits),
            Math.Max(0, now.Row.CriticalHits - before.Row.CriticalHits),
            Math.Max(0, now.Row.DirectHits - before.Row.DirectHits),
            Math.Max(0, now.Row.CriticalDirectHits - before.Row.CriticalDirectHits),
            highest.Item1,
            highest.Item2,
            Math.Max(0, now.Row.TotalDamageTaken - before.Row.TotalDamageTaken),
            Math.Max(0, now.Row.TotalHealingTaken - before.Row.TotalHealingTaken),
            Math.Max(0, now.Row.TotalOverheal - before.Row.TotalOverheal),
            Math.Max(0, now.Row.HealHits - before.Row.HealHits),
            Math.Max(0, now.Row.CriticalHeals - before.Row.CriticalHeals));
    }

    private sealed record Totals(double CombatSeconds, IReadOnlyDictionary<string, CombatantTotals> Combatants)
    {
        public static Totals None { get; } = new(0, new Dictionary<string, CombatantTotals>());

        public static Totals Of(Encounter pull)
        {
            var seconds = pull.EffectiveDuration.TotalSeconds;
            var combatants = new Dictionary<string, CombatantTotals>(StringComparer.OrdinalIgnoreCase);

            // ParsedPlayers also has players who already left the party, whose totals must not
            // jump back to zero and count again if they return.
            foreach (var row in pull.Combatants.Concat(pull.ParsedPlayers ?? []))
            {
                combatants.TryAdd(PhaseKey.Of(row), CombatantTotals.Of(row, seconds));
            }

            return new Totals(seconds, combatants);
        }
    }

    // Rates cannot be subtracted, so they are turned back into the damage and the time behind them.
    private sealed record CombatantTotals(Combatant Row, double RaidDamage, double PersonalSeconds, double ExternalSeconds)
    {
        public static CombatantTotals None { get; } =
            new(new Combatant(string.Empty, string.Empty, string.Empty, false, 0, 0, 0), 0, 0, 0);

        public static CombatantTotals Of(Combatant row, double seconds)
            => new(
                row,
                (row.Rdps > 0 ? row.Rdps : row.TotalDamage / Math.Max(1, seconds)) * seconds,
                TimeBehind(row.TotalDamage, row.Dps, seconds),
                TimeBehind(row.TotalDamage, row.ExtDps, seconds));

        private static double TimeBehind(long damage, double rate, double seconds)
            => damage <= 0 ? 0 : rate > 0 ? damage / rate : seconds;
    }
}
