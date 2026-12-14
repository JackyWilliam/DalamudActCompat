namespace DalamudActCompat.Core.Models;

public sealed record Combatant(
    string Id,
    string Name,
    string Job,
    bool IsLocalPlayer,
    long TotalDamage,
    long TotalHealing,
    int Deaths,
    double Dps = 0,
    double EncDps = 0,
    double ExtDps = 0,
    int DamageHits = 0,
    int CriticalHits = 0,
    int CriticalDirectHits = 0,
    double? FflogsPercentile = null,
    string? FflogsEncounterName = null,
    double Rdps = 0,
    DateTimeOffset? FflogsDataUpdatedAt = null,
    string? FflogsMetric = null,
    bool FflogsDataStale = false,
    int DirectHits = 0,
    string HighestDamageAction = "",
    long HighestDamage = 0,
    int PartyGroup = 0,
    long TotalDamageTaken = 0,
    long TotalHealingTaken = 0,
    long TotalOverheal = 0,
    int HealHits = 0,
    int CriticalHeals = 0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public long EffectiveHealing => Math.Max(0, TotalHealing - Math.Clamp(TotalOverheal, 0, TotalHealing));

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public double OverhealPercent => TotalHealing > 0
        ? Math.Clamp(TotalOverheal, 0, TotalHealing) * 100.0 / TotalHealing
        : 0;
}
