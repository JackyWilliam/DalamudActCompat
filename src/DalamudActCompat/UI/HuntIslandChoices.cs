using System.Numerics;
using DactAccount.Protocol;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

// What to show inside one of the field operations. Its FATEs come in the groups players go for:
// zone by zone where a map opens up in zones, otherwise those that lead to treasure and the rest.
internal sealed class HuntIslandChoices(HuntIntelFeature hunts, UiText text, bool zonesOpen)
{
    private bool zonesOpen = zonesOpen;

    private HuntIntelSettings Settings => hunts.Settings;

    public bool Draw(string island)
    {
        var groups = hunts.IslandGroups.Where(group => group.Island == island).ToArray();
        var zones = groups.Where(group => group.Kind == HuntIslandGroupKind.Layer).ToArray();
        var ticks = new HuntIslandTicks(Settings, hunts.IslandGroups);
        var changed = groups.Length == 0 ? AllFates(island) : zones.Length > 0 ? AllZones(island, zones, ticks) : Boxes(groups, ticks);
        // Eureka has none.
        if (island != HuntIsland.Eureka)
            changed |= Check(text.Get("紧急遭遇战", "Critical engagements") + "##hunts-engagements-" + island, Settings.IslandEngagements.Contains(island),
                on => Settings.ShowEngagements(island, on));
        if (zones.Length == 0) return changed;
        var label = text.Get("按层选", "Choose zones");
        DactUi.SameLineIfFits(DactUi.TextWidth(label) + 20 * DactUi.S, 16);
        DactUi.Disclosure(label, ref zonesOpen);
        return zonesOpen ? changed | Zones(zones, ticks) : changed;
    }

    // Until the groups are read, or if they cannot be, the FATEs are switched as a whole.
    private bool AllFates(string island)
        => Check("FATE##hunts-fates-" + island, Settings.IslandFates.Contains(island), on => Settings.ShowFates(island, on), first: true);

    private static bool AllZones(string island, IReadOnlyList<HuntIslandGroup> zones, HuntIslandTicks ticks)
    {
        var on = zones.Count(ticks.IsOn);
        var state = on == 0 ? CheckState.None : on == zones.Count ? CheckState.All : CheckState.Some;
        if (!DactUi.Checkbox("FATE##hunts-fates-" + island, state)) return false;
        ticks.Set(zones, state != CheckState.All);
        return true;
    }

    // One line for every map: its name, then its zones, all starting in the same column.
    private bool Zones(IReadOnlyList<HuntIslandGroup> zones, HuntIslandTicks ticks)
    {
        var maps = zones.GroupBy(zone => zone.Territory).Select(map => (Name: hunts.Names.Territory(map.Key) + " FATE", Zones: map.ToArray())).ToArray();
        if (maps.Length == 0) return false;
        var column = maps.Max(map => DactUi.TextWidth(map.Name, DactFonts.Small)) + 14 * DactUi.S;
        var changed = false;
        foreach (var (name, boxes) in maps)
        {
            var at = ImGui.GetCursorScreenPos();
            DactUi.DrawText(ImGui.GetWindowDrawList(), at, 24 * DactUi.S, name, DactTheme.Palette.Muted, DactFonts.Small);
            ImGui.SetCursorScreenPos(at + new Vector2(column, 0));
            ImGui.BeginGroup();
            changed |= Boxes(boxes, ticks);
            ImGui.EndGroup();
        }
        return changed;
    }

    private bool Boxes(IEnumerable<HuntIslandGroup> groups, HuntIslandTicks ticks)
    {
        var changed = false;
        var first = true;
        foreach (var group in groups)
        {
            changed |= Check(hunts.Text.Group(group) + "##hunts-" + group.Id, ticks.IsOn(group), on => ticks.Set([group], on), first);
            if (ImGui.IsItemHovered() && hunts.Text.Explain(group) is { } explanation) DactUi.Tooltip(explanation);
            first = false;
        }
        return changed;
    }

    // Goes on in the same line while there is room.
    private static bool Check(string label, bool value, Action<bool> set, bool first = false)
    {
        if (!first) DactUi.SameLineIfFits(DactUi.TextWidth(label.Split("##", 2)[0], DactFonts.Small) + 26 * DactUi.S, 16);
        if (!DactUi.Checkbox(label, ref value)) return false;
        set(value);
        return true;
    }
}
