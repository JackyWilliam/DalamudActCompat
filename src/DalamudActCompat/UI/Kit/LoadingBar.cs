using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI.Kit;

/// <summary>
/// A bar with a light that keeps running through it, for work that does not say how far it is.
/// Drawn as a filling bar it would have to invent a percentage.
/// </summary>
internal static class LoadingBar
{
    private const float SecondsPerRun = 1.3f, LightShare = .35f;

    public static void Draw(float width)
    {
        var height = 4 * DactUi.S;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(DactTheme.Palette.Hover), height / 2);
        var (from, to) = Light(ImGui.GetTime());
        if (to > from)
        {
            draw.AddRectFilled(
                start + new Vector2(from * width, 0),
                start + new Vector2(to * width, height),
                ImGui.GetColorU32(DactTheme.Palette.Accent),
                height / 2);
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>Where the light is, in shares of the bar: in at the left edge, out at the right.</summary>
    internal static (float From, float To) Light(double seconds)
    {
        var head = (float)(seconds / SecondsPerRun % 1) * (1 + LightShare);
        return (Math.Max(0, head - LightShare), Math.Min(1, head));
    }
}
