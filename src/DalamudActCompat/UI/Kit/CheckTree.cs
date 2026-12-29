using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI.Kit;

// One line of a tree of checkboxes. Values holds everything at or below it, so every line can be
// judged and switched on its own; one without children is a single entry, however many values it has.
internal sealed record CheckNode<T>(string Id, string Name, string Note, IReadOnlyList<T> Values, IReadOnlyList<CheckNode<T>> Children)
{
    public int Entries => Children.Count == 0 ? 1 : Children.Sum(child => child.Entries);

    public int Checked(Func<T, bool> isOn) => Children.Count == 0 ? Values.All(isOn) ? 1 : 0 : Children.Sum(child => child.Checked(isOn));

    public CheckState State(Func<T, bool> isOn)
        => !Values.Any(isOn) ? CheckState.None : Values.All(isOn) ? CheckState.All : CheckState.Some;
}

// Draws such a tree and remembers which lines are unfolded. What the entries are is not known here.
internal sealed class CheckTree<T>
{
    private const float RowHeight = 24;
    // The chevron's room, which is also how far each level is moved in.
    private const float Step = 20;
    private const float BoxAndGap = 26;
    // The lines whose unfolding differs from how they start.
    private readonly HashSet<string> flipped = [];

    public void Flip(string id)
    {
        if (!flipped.Remove(id)) flipped.Add(id);
    }

    // Returns whether something was changed. The first line starts unfolded when rootOpen is set, all others folded.
    public bool Draw(CheckNode<T> root, Func<T, bool> isOn, Action<IReadOnlyList<T>, bool> set, bool rootOpen)
    {
        using var rows = DactUi.Gap(3);
        return Line(root, 0, isOn, set, rootOpen);
    }

    private bool Line(CheckNode<T> node, int depth, Func<T, bool> isOn, Action<IReadOnlyList<T>, bool> set, bool startsOpen)
    {
        var start = ImGui.GetCursorScreenPos();
        var left = start.X + depth * Step * DactUi.S;
        var right = start.X + ImGui.GetContentRegionAvail().X;
        var open = node.Children.Count > 0 && flipped.Contains(node.Id) != startsOpen;
        if (node.Children.Count > 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(left, start.Y));
            if (ImGui.InvisibleButton("##unfold-" + node.Id, new Vector2(Step - 2, RowHeight) * DactUi.S)) Flip(node.Id);
            var ink = ImGui.IsItemHovered() ? DactTheme.Palette.Text : DactTheme.Palette.Muted;
            DactUi.DisclosureChevron(ImGui.GetWindowDrawList(), ImGui.GetItemRectMin() + new Vector2(7, RowHeight * .5f) * DactUi.S, open, ink);
        }
        var state = node.State(isOn);
        // How many of them is only worth saying when it is some of them.
        var note = state == CheckState.Some && node.Children.Count > 0 ? $"{node.Checked(isOn)}/{node.Entries}" : node.Note;
        var box = left + Step * DactUi.S;
        var room = right - box - BoxAndGap * DactUi.S;
        string name;
        using (DactFonts.Push(DactFonts.Small)) name = DactUi.Fit(node.Name, room);
        ImGui.SetCursorScreenPos(new Vector2(box, start.Y));
        var changed = DactUi.Checkbox(name + "##tree-" + node.Id, state);
        if (changed) set(node.Values, state != CheckState.All);
        var width = DactUi.TextWidth(name, DactFonts.Small);
        var noteFits = width + 8 * DactUi.S + DactUi.TextWidth(note, DactFonts.Small) <= room;
        // Whatever had to be left out is one hover away.
        if (ImGui.IsItemHovered() && (name != node.Name || !noteFits)) DactUi.Tooltip(note.Length > 0 ? $"{node.Name}\n{note}" : node.Name);
        if (noteFits)
            DactUi.DrawText(ImGui.GetWindowDrawList(), new Vector2(box + BoxAndGap * DactUi.S + width + 8 * DactUi.S, start.Y), RowHeight * DactUi.S, note, DactUi.HintColor, DactFonts.Small);
        if (open)
            foreach (var child in node.Children) changed |= Line(child, depth + 1, isOn, set, false);
        return changed;
    }
}
