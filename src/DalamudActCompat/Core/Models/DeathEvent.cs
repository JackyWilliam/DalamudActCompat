namespace DalamudActCompat.Core.Models;

public enum DeathRecapEventKind
{
    Damage = 0,
    Healing = 1,
}

public sealed record DeathRecapEvent(
    DateTimeOffset Timestamp,
    DeathRecapEventKind Kind,
    string SourceName,
    string ActionName,
    long Amount,
    long Overheal = 0,
    bool IsCritical = false,
    bool IsDirect = false,
    long? TargetHpAfter = null,
    long? TargetMaxHp = null,
    string? SourceId = null);

public sealed record DeathEvent(
    DateTimeOffset Timestamp,
    string CombatantId,
    string CombatantName,
    string? LastDamageSource,
    string? LastDamageAction = null,
    long LastDamageAmount = 0,
    IReadOnlyList<DeathRecapEvent>? RecapEvents = null);
