using System.Numerics;
using DalamudActCompat.ActRuntime;

namespace DalamudActCompat.Overlay;

// Whether the mouse belongs to an in-game web overlay or to the game behind it. The desktop
// windows of the other render mode let clicks through wherever the page is transparent; drawn in
// the game, the whole rectangle took the mouse, so the camera and the target under an empty corner
// could not be used without turning click-through on (反馈 037c7f73, 2026-12-30).
internal static class OverlayMouseTarget
{
    // A window that is not locked is resized from its edges, which are usually transparent.
    private const float ResizeEdge = 6;

    // point and size are in screen pixels, point relative to the page's top-left corner. held is
    // whether a button pressed on the page is still down: a drag may cross empty space.
    internal static bool IsPage(in OffscreenFrameSnapshot frame, Vector2 point, Vector2 size, bool held, bool resizable)
    {
        if (held) return true;
        if (size.X <= 0 || size.Y <= 0 || point.X < 0 || point.Y < 0 || point.X >= size.X || point.Y >= size.Y) return false;
        if (resizable && (point.X < ResizeEdge || point.Y < ResizeEdge || point.X >= size.X - ResizeEdge || point.Y >= size.Y - ResizeEdge)) return true;
        // Just after a resize the frame still has the old size; map the point instead of assuming 1:1.
        var x = (int)(point.X * frame.Width / size.X);
        var y = (int)(point.Y * frame.Height / size.Y);
        var alpha = ((long)y * frame.Width + x) * 4 + 3;
        return alpha < frame.RgbaPixels.Length && frame.RgbaPixels[alpha] != 0;
    }
}
