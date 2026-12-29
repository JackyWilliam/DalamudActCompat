using System.Numerics;

namespace DalamudActCompat.UI;

/// <summary>
/// Which part of the quick button's square is the button. The logo is drawn without a tile, and
/// more than half of its square is see-through: the game shows behind it there, so a click there
/// is meant for the game. Taking it anyway made a right-click on the party list show or hide the
/// combat meter.
/// </summary>
internal static class LauncherHitArea
{
    internal const int Cells = 16;

    // How much of the square the logo's picture fills when the mouse is not over it.
    internal const float LogoShare = .92f;

    // The logo's own shape, '#' where it is drawn. A test compares this with the picture.
    internal static readonly string[] Logo =
    [
        "................",
        "....##..........",
        "...######...##..",
        "...############.",
        "...############.",
        "..##############",
        ".############.#.",
        ".##############.",
        ".#############..",
        ".############...",
        "#############...",
        "##..#########...",
        ".###########....",
        ".....###........",
        "................",
        "................",
    ];

    public static bool IsOverLogo(Vector2 point, Vector2 squareOrigin, float squareSize)
    {
        if (squareSize <= 0) return false;
        // From the square to the picture inside it, which is centred and a little smaller.
        var inPicture = ((point - squareOrigin) / squareSize - new Vector2(.5f)) / LogoShare + new Vector2(.5f);
        if (inPicture.X < 0 || inPicture.Y < 0 || inPicture.X >= 1 || inPicture.Y >= 1) return false;
        return Logo[(int)(inPicture.Y * Cells)][(int)(inPicture.X * Cells)] == '#';
    }
}
