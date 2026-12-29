namespace DalamudActCompat.UI.Kit;

internal enum InterfaceSizeState
{
    /// <summary>The chosen size is on screen.</summary>
    Settled,

    /// <summary>Its fonts are being built; the size before it is still on screen.</summary>
    Preparing,

    /// <summary>Its fonts could not be built; the size before it stays.</summary>
    Failed,
}

/// <summary>How far a change of the interface size has got.</summary>
/// <param name="Percent">The size the player has chosen.</param>
/// <param name="ShownPercent">The size on screen.</param>
/// <param name="Elapsed">How long this state has lasted; null while nothing has ever changed.</param>
internal readonly record struct InterfaceSizeStatus(InterfaceSizeState State, int Percent, int ShownPercent, TimeSpan? Elapsed);
