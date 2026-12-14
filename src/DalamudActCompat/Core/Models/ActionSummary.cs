namespace DalamudActCompat.Core.Models;

public enum ActionSummaryKind
{
    OutgoingDamage = 0,
    OutgoingHealing = 1,
    IncomingDamage = 2,
    IncomingHealing = 3,
}

public sealed record ActionSummary(
    string CombatantId,
    string ActionName,
    long TotalDamage,
    long TotalHealing,
    int Uses,
    int Crits,
    int DirectHits,
    int CriticalDirectHits = 0,
    long MinAmount = 0,
    long MaxAmount = 0,
    long TotalOverheal = 0,
    ActionSummaryKind Kind = ActionSummaryKind.OutgoingDamage,
    string CounterpartyName = "")
{
    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public long EffectiveHealing => Math.Max(0, TotalHealing - Math.Clamp(TotalOverheal, 0, TotalHealing));

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public double OverhealPercent => TotalHealing > 0
        ? Math.Clamp(TotalOverheal, 0, TotalHealing) * 100.0 / TotalHealing
        : 0;

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public ActionSummaryKind EffectiveKind
        => Kind == ActionSummaryKind.OutgoingDamage && TotalDamage == 0 && TotalHealing > 0
            ? ActionSummaryKind.OutgoingHealing
            : Kind;
}
