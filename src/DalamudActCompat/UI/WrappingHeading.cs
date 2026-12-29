using System.Numerics;

namespace DalamudActCompat.UI;

/// <summary>
/// Places a card heading made of a title, a status pill and a button at the right edge. The three
/// share one line while they fit; what does not fit moves down a line instead of being drawn over
/// its neighbour. Translations are up to twice as long as the Chinese the line was designed for.
/// Positions are relative to the heading's top left corner.
/// </summary>
internal readonly record struct WrappingHeading(Vector2 Pill, Vector2 Button, float Height)
{
    public static WrappingHeading Arrange(float available, float title, float pill, float button, float gap, float line)
    {
        var pillAt = title + gap + pill <= available ? new Vector2(title + gap, 0) : new Vector2(0, line);
        var buttonLeft = Math.Max(0, available - button);
        // No gap is asked for here: the button is a text link whose own margin already keeps it apart.
        var sharesLine = pillAt.X + pill <= buttonLeft;
        var buttonAt = new Vector2(buttonLeft, sharesLine ? pillAt.Y : pillAt.Y + line);
        return new(pillAt, buttonAt, buttonAt.Y + line);
    }
}
