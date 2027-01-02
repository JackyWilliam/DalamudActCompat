using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Tour;

/// <summary>
/// Draws a tour over the window it is called from: everything but the target is dimmed, and a card
/// beside the target says what it is. The page below stays usable, so a player can press the very
/// button the card is talking about.
/// </summary>
internal sealed class TourCard(UiText text)
{
    private const float Width = 340;
    // Used until the card has been drawn once.
    private const float UsualHeight = 190;
    private float height;

    public void Draw(GuidedTour tour)
    {
        if (tour.Current() is not { } step) return;
        var s = DactUi.S;
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var spot = step.Target?.Invoke();
        DrawScrim(min, max, spot, s);

        var size = new Vector2(Width * s, height > 0 ? height : UsualHeight * s);
        ImGui.SetNextWindowPos(Place(spot, size, min, max, s), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(size.X, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16 * s));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, Math.Max(1, s));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, DactTheme.Palette.Raised);
        ImGui.PushStyleColor(ImGuiCol.Border, DactTheme.Palette.Accent);
        var open = ImGui.Begin("##dact-tour", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
                                              ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing);
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
        if (open)
        {
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            using (DactUi.Gap(10)) DrawContent(tour, step, s);
            height = ImGui.GetWindowSize().Y;
        }

        ImGui.End();
    }

    /// <summary>Beside the target where there is room, never outside the window, and over the target only when nothing else is left.</summary>
    internal static Vector2 Place((Vector2 Min, Vector2 Max)? target, Vector2 size, Vector2 min, Vector2 max, float s)
    {
        var (top, left) = (min.Y + 56 * s, min.X + 12 * s);
        var (bottom, right) = (max.Y - size.Y - 12 * s, max.X - size.X - 12 * s);
        float KeepX(float x) => Math.Clamp(x, left, Math.Max(left, right));
        float KeepY(float y) => Math.Clamp(y, top, Math.Max(top, bottom));
        if (target is not { } spot) return new Vector2(KeepX((min.X + max.X - size.X) * .5f), KeepY((min.Y + max.Y - size.Y) * .5f));

        var gap = 16 * s;
        if (spot.Max.Y <= min.Y + 60 * s) return new Vector2(KeepX(spot.Min.X - 40 * s), KeepY(spot.Max.Y + gap));
        if (spot.Max.X + gap <= right) return new Vector2(spot.Max.X + gap, KeepY((spot.Min.Y + spot.Max.Y) * .5f - 60 * s));
        if (spot.Max.Y + gap <= bottom) return new Vector2(KeepX(spot.Max.X - size.X), spot.Max.Y + gap);
        if (spot.Min.Y - gap - size.Y >= top) return new Vector2(KeepX(spot.Max.X - size.X), spot.Min.Y - gap - size.Y);
        if (spot.Min.X - gap - size.X >= left) return new Vector2(spot.Min.X - gap - size.X, KeepY((spot.Min.Y + spot.Max.Y) * .5f - 60 * s));
        return new Vector2(KeepX(right), KeepY(bottom));
    }

    private void DrawContent(GuidedTour tour, TourStep step, float s)
    {
        var palette = DactTheme.Palette;
        var draw = ImGui.GetWindowDrawList();
        var row = ImGui.GetCursorScreenPos();
        var inner = ImGui.GetContentRegionAvail().X;
        var count = tour.Steps.Count;
        var counter = $"{tour.Index + 1} / {count}";
        DactUi.DrawText(draw, row, 16 * s, tour.Name, palette.Accent, DactFonts.Small);
        DactUi.DrawText(draw, new Vector2(row.X + inner - DactUi.TextWidth(counter, DactFonts.Small), row.Y), 16 * s, counter, palette.Muted, DactFonts.Small);
        ImGui.Dummy(new Vector2(inner, 16 * s));
        DactUi.Text(step.Title, size: DactFonts.H2);
        DactUi.Wrapped(step.Body, palette.Text, DactFonts.Body, inner);
        DrawDots(draw, tour.Index, count, inner, s);
        DrawButtons(tour, count, inner, s);
    }

    private static void DrawDots(ImDrawListPtr draw, int current, int count, float inner, float s)
    {
        var at = ImGui.GetCursorScreenPos();
        for (var index = 0; index < count; index++)
        {
            var active = index == current;
            var width = (active ? 16 : 6) * s;
            draw.AddRectFilled(at, at + new Vector2(width, 6 * s), DactUi.U32(active ? DactTheme.Palette.Accent : DactTheme.Palette.Hover), 3 * s);
            at.X += width + 5 * s;
        }

        ImGui.Dummy(new Vector2(inner, 6 * s));
    }

    // All three are there on every step, in the same place, so nobody has to look for a way out or
    // back. On the first step there is nothing to go back to, and the button says so by being off.
    private void DrawButtons(GuidedTour tour, int count, float inner, float s)
    {
        var skip = text.Get("跳过", "Skip");
        var back = text.Get("上一步", "Previous");
        var next = tour.Index == count - 1 ? text.Get("完成", "Done") : text.Get("下一步", "Next");
        var start = ImGui.GetCursorPosX();
        var skipped = DactUi.Button(skip + "##tour-skip", ButtonKind.Ghost);
        ImGui.SameLine(start + inner - DactUi.ButtonWidth(back) - 8 * s - DactUi.ButtonWidth(next, ButtonKind.Primary));
        var wentBack = DactUi.Button(back + "##tour-back", disabled: tour.IsFirst);
        ImGui.SameLine(0, 8 * s);
        var wentOn = DactUi.Button(next + "##tour-next", ButtonKind.Primary);

        // After all three are drawn: a click must not change what this frame still draws.
        if (skipped) tour.Skip();
        else if (wentBack) tour.Back();
        else if (wentOn) tour.Next();
    }

    // Drawn in a child of this window that is submitted last: above the page, but below the card,
    // which is a window of its own (the foreground list would cover the card as well).
    private static void DrawScrim(Vector2 min, Vector2 max, (Vector2 Min, Vector2 Max)? target, float s)
    {
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.BeginChild("##dact-tour-scrim", ImGui.GetWindowSize(), false,
            ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(min, max, false);
        var scrim = DactUi.U32(new Vector4(.016f, .024f, .035f, .62f));
        var rounding = ImGui.GetStyle().WindowRounding;
        if (target is not { } spot) draw.AddRectFilled(min, max, scrim, rounding);
        else
        {
            var hole = (Min: spot.Min - new Vector2(4 * s), Max: spot.Max + new Vector2(4 * s));
            draw.AddRectFilled(min, new Vector2(max.X, hole.Min.Y), scrim, rounding, ImDrawFlags.RoundCornersTop);
            draw.AddRectFilled(new Vector2(min.X, hole.Max.Y), max, scrim, rounding, ImDrawFlags.RoundCornersBottom);
            draw.AddRectFilled(new Vector2(min.X, hole.Min.Y), new Vector2(hole.Min.X, hole.Max.Y), scrim);
            draw.AddRectFilled(new Vector2(hole.Max.X, hole.Min.Y), new Vector2(max.X, hole.Max.Y), scrim);
            draw.AddRect(hole.Min, hole.Max, DactUi.U32(DactTheme.Palette.Accent), 9 * s, ImDrawFlags.None, 2 * s);
        }

        draw.PopClipRect();
        ImGui.EndChild();
    }
}
