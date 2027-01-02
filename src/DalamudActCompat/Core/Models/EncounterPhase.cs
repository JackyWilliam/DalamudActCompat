namespace DalamudActCompat.Core.Models;

/// <summary>
/// What happened during one phase of a pull. Number is FFLogs' phase number. CombatSeconds is the
/// part of the pull's <see cref="Encounter.CombatDuration"/> that fell into this phase, so the
/// phases add up to the pull.
/// </summary>
public sealed record EncounterPhase(
    int Number,
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime,
    double CombatSeconds,
    IReadOnlyList<PhaseCombatant> Combatants);

/// <summary>
/// One combatant's share of a phase. It is stored with every pull in the history file, so it only
/// has what differs by phase; name, job and party come from the pull's own <see cref="Combatant"/>.
/// </summary>
/// <param name="RaidDamage">Damage credited by rDPS, before it is divided by the time.</param>
/// <param name="PersonalSeconds">The time the pull's DPS divides by, as far as it fell into this phase.</param>
/// <param name="ExternalSeconds">The same for ExtDPS.</param>
public sealed record PhaseCombatant(
    string Id,
    long Damage,
    double RaidDamage,
    double PersonalSeconds,
    double ExternalSeconds,
    long Healing,
    int Deaths,
    int DamageHits,
    int CriticalHits,
    int DirectHits,
    int CriticalDirectHits,
    string HighestDamageAction,
    long HighestDamage,
    long DamageTaken,
    long HealingTaken,
    long Overheal,
    int HealHits,
    int CriticalHeals);
