namespace DalamudActCompat.Meter;

/// <summary>The parts of the combat meter with an arrow that collapses them.</summary>
public enum MeterPane
{
    Classic,
    RoleSplitDamage,
    RoleSplitHealer,
}

/// <summary>
/// What is collapsed while the meter follows the parse scope. Kept apart from the choice made
/// under the meter's own settings (CompactMode and its two role-split counterparts), so changing
/// the display scope never changes what either of them looks like.
/// </summary>
public sealed class MeterCollapse
{
    public bool Classic { get; set; }

    public bool RoleSplitDamage { get; set; }

    public bool RoleSplitHealer { get; set; }
}
