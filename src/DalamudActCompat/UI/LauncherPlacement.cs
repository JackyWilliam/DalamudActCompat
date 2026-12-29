using System.Numerics;

namespace DalamudActCompat.UI;

/// <summary>
/// Where the quick button is put when the player has not chosen a place: on a new installation,
/// when its place is reset, and once for a button nobody ever moved. It used to start on the
/// game's party list, where players right-click all the time. A button the player placed stays.
/// </summary>
internal static class LauncherPlacement
{
    public const int DefaultSize = 80;

    // The top left corner, which the game's own layout leaves empty.
    public static readonly Vector2 Default = new(32, 48);

    // Where every release up to 1.0.3.2 started it: on the party list.
    private static readonly Vector2 FormerDefault = new(80, 160);

    /// <summary>
    /// The place for a button stored by an older DACT. A dragged button is stored where it was
    /// let go, in fractions of a pixel, so one that is exactly at the former start was never moved.
    /// </summary>
    public static Vector2 AfterUpdate(Vector2 stored) => stored == FormerDefault ? Default : stored;
}
