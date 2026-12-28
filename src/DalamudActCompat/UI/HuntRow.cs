using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// One line of a hunt list: what and where on the left, how it stands and how far to trust it on
// the right. The current intel and the last kills look the same.
internal static class HuntRow
{
    private const float Height = 50;

    // Hundreds may be listed, and only the ones in view are worth putting into words. All rows are
    // equally high, so the space of the others is known without looking at them.
    public static void List<T>(IReadOnlyList<T> entries, Action<T> draw)
    {
        using var gap = DactUi.Gap(6);
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(entries.Count, Height * DactUi.S + ImGui.GetStyle().ItemSpacing.Y);
        while (clipper.Step())
        {
            for (var index = clipper.DisplayStart; index < clipper.DisplayEnd; index++) draw(entries[index]);
        }
        clipper.Destroy();
    }

    // Claims the space and returns whether it was clicked. Paint draws into the space claimed last.
    public static bool Begin(string id) => ImGui.InvisibleButton(id, new Vector2(ImGui.GetContentRegionAvail().X, Height * DactUi.S));

    // action: what a click does, or null when it does nothing. sourceMatters: the source says how far
    // to trust the entry, so it is as easy to read as the rest.
    public static void Paint(string kind, bool highlighted, string name, string place, string state, bool faded, string source, string? action, bool sourceMatters = false)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var hovered = ImGui.IsItemHovered();
        var min = ImGui.GetItemRectMin();
        var size = ImGui.GetItemRectSize();
        var draw = ImGui.GetWindowDrawList();
        var fill = DactMotion.Color(ImGuiP.GetItemID(), hovered && action is not null ? palette.Hover : DactUi.Field, DactMotion.Fast);
        draw.AddRectFilled(min, min + size, DactUi.U32(fill), 8 * s);
        draw.AddRect(min, min + size, DactUi.U32(DactUi.FieldBorder), 8 * s, ImDrawFlags.None, Math.Max(1, s));

        var left = min.X + 12 * s;
        var right = min.X + size.X - 12 * s;
        var cut = false;
        string shownKind;
        using (DactFonts.Push(DactFonts.Small)) shownKind = DactUi.Fit(kind, Math.Min(130 * s, size.X * .24f) - 18 * s);
        DactUi.DrawPill(draw, new Vector2(left, min.Y + 5 * s), shownKind, highlighted ? PillTone.Ok : PillTone.Off, dot: false);
        TwoSides(7, left + DactUi.PillWidth(shownKind, dot: false) + 8 * s, name, palette.Text, DactFonts.Body, state, faded ? palette.Muted : palette.Text);
        TwoSides(27, left, place, DactUi.HintColor, DactFonts.Small, source, sourceMatters ? palette.Text : DactUi.HintColor);

        if (!hovered) return;
        if (cut || shownKind != kind)
            DactUi.Tooltip(string.Join("\n", new[] { kind + " " + name, state, place, source, action }.Where(line => !string.IsNullOrEmpty(line))));
        else if (action is not null) DactUi.Tooltip(action);

        // The right side is short and says how urgent and how reliable the entry is, so it keeps
        // its width (up to half the row) and the left side is the one that is shortened.
        void TwoSides(float top, float from, string leading, Vector4 leadingInk, int leadingFont, string trailing, Vector4 trailingInk)
        {
            var trailingWidth = Math.Min(DactUi.TextWidth(trailing, DactFonts.Small), size.X * .5f);
            var at = Line(from, top, trailing, trailingWidth, trailingInk, DactFonts.Small, alignRight: true);
            Line(from, top, leading, at - 12 * s - from, leadingInk, leadingFont, alignRight: false);
        }

        float Line(float from, float top, string value, float width, Vector4 ink, int font, bool alignRight)
        {
            string shown;
            using (DactFonts.Push(font)) shown = DactUi.Fit(value, width + 1);
            cut |= shown != value;
            var x = alignRight ? right - DactUi.TextWidth(shown, font) : from;
            DactUi.DrawText(draw, new Vector2(x, min.Y + top * s), 18 * s, shown, ink, font);
            return x;
        }
    }
}
