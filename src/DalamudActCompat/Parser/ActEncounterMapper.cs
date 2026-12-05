using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Parser;

public static class ActEncounterMapper
{
    public static Encounter Map(ActEncounterSnapshot source)
    {
        var combatants = source.Combatants.Select(MapCombatant).ToArray();
        var jobs = combatants
            .Where(static combatant => !string.IsNullOrWhiteSpace(combatant.Job))
            .GroupBy(static combatant => combatant.Job, StringComparer.OrdinalIgnoreCase)
            .Select(static group => new JobSummary(
                group.Key,
                group.Sum(static combatant => combatant.TotalDamage),
                group.Sum(static combatant => combatant.TotalHealing),
                group.Count()))
            .ToArray();

        var actions = source.ActionSummaries
            .Select(MapActionSummary)
            .ToArray();
        var deaths = source.DeathEvents
            .Select(MapDeathEvent)
            .ToArray();

        return new Encounter(
            source.Id, source.StartTime, source.EndTime, source.ZoneName, source.EnemyName,
            combatants, Array.Empty<DamageEvent>(), Array.Empty<HealEvent>(),
            deaths, actions, jobs)
        {
            TimeAnchor = source.TimeAnchor,
            CombatDuration = source.CombatDuration,
            IsTransitioning = source.IsTransitioning,
            PartyCapacity = Math.Max(0, source.PartyCapacity),
            ParsedPlayers = source.ParsedPlayers?.Select(MapCombatant).ToArray(),
            ParserContext = source.ParserContext,
        };
    }

    private static Combatant MapCombatant(ActCombatantSnapshot combatant) => new(
        combatant.Id,
        combatant.Name,
        combatant.Job,
        combatant.IsLocalPlayer,
        combatant.TotalDamage,
        combatant.TotalHealing,
        combatant.Deaths,
        NormalizeRate(combatant.Dps),
        NormalizeRate(combatant.EncDps),
        NormalizeRate(combatant.ExtDps),
        Math.Max(0, combatant.DamageHits),
        Math.Max(0, combatant.CriticalHits),
        Math.Max(0, combatant.CriticalDirectHits),
        Rdps: NormalizeRate(combatant.Rdps),
        DirectHits: Math.Max(0, combatant.DirectHits),
        HighestDamageAction: combatant.HighestDamageAction ?? string.Empty,
        HighestDamage: Math.Max(0, combatant.HighestDamage),
        PartyGroup: Math.Clamp(combatant.PartyGroup, 0, 3),
        TotalDamageTaken: Math.Max(0, combatant.TotalDamageTaken),
        TotalHealingTaken: Math.Max(0, combatant.TotalHealingTaken),
        TotalOverheal: Math.Max(0, combatant.TotalOverheal),
        HealHits: Math.Max(0, combatant.HealHits),
        CriticalHeals: Math.Max(0, combatant.CriticalHeals));

    private static ActionSummary MapActionSummary(ActActionSummarySnapshot summary) => new(
        summary.CombatantId,
        summary.ActionName,
        Math.Max(0, summary.TotalDamage),
        Math.Max(0, summary.TotalHealing),
        Math.Max(0, summary.Uses),
        Math.Max(0, summary.Crits),
        Math.Max(0, summary.DirectHits),
        Math.Max(0, summary.CriticalDirectHits),
        Math.Max(0, summary.MinAmount),
        Math.Max(0, summary.MaxAmount),
        Math.Max(0, summary.TotalOverheal),
        (ActionSummaryKind)summary.Kind,
        summary.CounterpartyName ?? string.Empty);

    private static DeathEvent MapDeathEvent(ActDeathEventSnapshot death) => new(
        death.Timestamp,
        death.CombatantId,
        death.CombatantName,
        death.LastDamageSource,
        death.LastDamageAction,
        Math.Max(0, death.LastDamageAmount),
        death.RecapEvents?.Select(static item => new DeathRecapEvent(
            item.Timestamp,
            (DeathRecapEventKind)item.Kind,
            item.SourceName,
            item.ActionName,
            Math.Max(0, item.Amount),
            Math.Max(0, item.Overheal),
            item.IsCritical,
            item.IsDirect,
            item.TargetHpAfter,
            item.TargetMaxHp,
            item.SourceId)).ToArray());

    private static double NormalizeRate(double value)
        => double.IsFinite(value) ? value : 0;
}
