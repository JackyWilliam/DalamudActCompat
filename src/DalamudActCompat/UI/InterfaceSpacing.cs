using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

/// <summary>
/// Enlarges ImGui's own spacing (margins, gaps, scroll bars, corners) with the text. Dalamud does
/// this for its interface scale; at DACT's own size nobody else does, and enlarged text would sit
/// in margins made for small text. Line widths stay as they are, as with Dalamud's scale.
/// </summary>
internal static class InterfaceSpacing
{
    private static readonly (ImGuiStyleVar Slot, Func<ImGuiStylePtr, Vector2> Read)[] Pairs =
    [
        (ImGuiStyleVar.WindowPadding, static style => style.WindowPadding),
        (ImGuiStyleVar.FramePadding, static style => style.FramePadding),
        (ImGuiStyleVar.ItemSpacing, static style => style.ItemSpacing),
        (ImGuiStyleVar.ItemInnerSpacing, static style => style.ItemInnerSpacing),
        (ImGuiStyleVar.CellPadding, static style => style.CellPadding),
    ];

    private static readonly (ImGuiStyleVar Slot, Func<ImGuiStylePtr, float> Read)[] Lengths =
    [
        (ImGuiStyleVar.WindowRounding, static style => style.WindowRounding),
        (ImGuiStyleVar.ChildRounding, static style => style.ChildRounding),
        (ImGuiStyleVar.PopupRounding, static style => style.PopupRounding),
        (ImGuiStyleVar.FrameRounding, static style => style.FrameRounding),
        (ImGuiStyleVar.IndentSpacing, static style => style.IndentSpacing),
        (ImGuiStyleVar.ScrollbarSize, static style => style.ScrollbarSize),
        (ImGuiStyleVar.ScrollbarRounding, static style => style.ScrollbarRounding),
        (ImGuiStyleVar.GrabMinSize, static style => style.GrabMinSize),
        (ImGuiStyleVar.GrabRounding, static style => style.GrabRounding),
        (ImGuiStyleVar.TabRounding, static style => style.TabRounding),
    ];

    // What the enlarged spacing was before, for content that is not enlarged (see PushOutside).
    private static readonly Vector2[] PairsBefore = new Vector2[Pairs.Length];
    private static readonly float[] LengthsBefore = new float[Lengths.Length];
    private static bool enlarged;

    /// <summary>Call after the skin has set its own spacing, which is enlarged too.</summary>
    public static Scope Push(float scale)
    {
        enlarged = scale != 1;
        if (!enlarged) return default;
        var style = ImGui.GetStyle();
        for (var i = 0; i < Pairs.Length; i++) PairsBefore[i] = Pairs[i].Read(style);
        for (var i = 0; i < Lengths.Length; i++) LengthsBefore[i] = Lengths[i].Read(style);
        // Whole pixels, as Dalamud rounds them: half a pixel of margin blurs every edge after it.
        foreach (var (slot, read) in Pairs) ImGui.PushStyleVar(slot, Vector2.Truncate(read(style) * scale));
        foreach (var (slot, read) in Lengths) ImGui.PushStyleVar(slot, MathF.Truncate(read(style) * scale));
        return new Scope(Pairs.Length + Lengths.Length);
    }

    /// <summary>The spacing from before Push, for a combat meter shown inside a DACT window.</summary>
    public static Scope PushOutside()
    {
        if (!enlarged) return default;
        for (var i = 0; i < Pairs.Length; i++) ImGui.PushStyleVar(Pairs[i].Slot, PairsBefore[i]);
        for (var i = 0; i < Lengths.Length; i++) ImGui.PushStyleVar(Lengths[i].Slot, LengthsBefore[i]);
        return new Scope(Pairs.Length + Lengths.Length);
    }

    public readonly struct Scope(int count) : IDisposable
    {
        public void Dispose()
        {
            if (count > 0) ImGui.PopStyleVar(count);
        }
    }
}
