using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace DalamudActCompat.Meter;

internal sealed class MeterHeightAnchor
{
    internal const float CompactHeight = 60;

    private Vector2? pendingPosition;

    // Dalamud multiplies SizeConstraints by its global scale, but collapsed heights are measured
    // in real pixels. Unscaled, the minimum could exceed the height being animated to: the window
    // never got there, so the animation restarted forever and a downward collapse kept bouncing.
    internal static float CompactMinimumHeight => CompactHeight / ImGuiHelpers.GlobalScale;

    public void PrepareNextWindow(MeterCollapseDirection direction, bool locating)
    {
        // Begin builds the background and clipping rectangles. Move before Begin,
        // together with the submitted height, so the header and body cannot tear.
        if (!locating && direction == MeterCollapseDirection.Downward && pendingPosition is { } position)
            ImGui.SetNextWindowPos(position, ImGuiCond.Always);
        pendingPosition = null;
    }

    public void SetHeight(float height, MeterCollapseDirection direction)
    {
        var size = ImGui.GetWindowSize();
        if (direction == MeterCollapseDirection.Downward)
        {
            var viewport = ImGui.GetWindowViewport();
            var position = ImGui.GetWindowPos();
            // ImGui truncates window sizes to pixels. Using the same height avoids
            // cumulative bottom-edge drift across animation frames and repeated toggles.
            var nextHeight = MathF.Floor(height);
            position.Y = Math.Clamp(position.Y + size.Y - nextHeight,
                viewport.WorkPos.Y, Math.Max(viewport.WorkPos.Y, viewport.WorkPos.Y + viewport.WorkSize.Y - nextHeight));
            pendingPosition = position;
        }
        ImGui.SetWindowSize(new Vector2(size.X, height), ImGuiCond.Always);
    }
}
