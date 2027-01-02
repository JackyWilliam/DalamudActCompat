using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.UI;

namespace DalamudActCompat.Meter;

/// <summary>The button and the list for choosing a phase, the same in all three meters.</summary>
internal static class MeterPhaseMenu
{
    public static bool IsOffered(MeterService meter) => meter.PhaseSelection.Phases(meter.DisplayEncounter).Count > 0;

    /// <summary>What the meter shows right now, short enough for a header button.</summary>
    public static string ButtonLabel(MeterService meter, UiText text)
        => meter.ShownEncounter is { ShownPhase: > 0 } shown
            ? $"P{shown.ShownPhase}"
            : text.Get("整场", "Full");

    public static string Tooltip(UiText text)
        => text.Get("选择看整场还是某一个 P", "Show the whole fight or one phase");

    public static void DrawPopup(string popupId, MeterService meter, UiText text)
    {
        if (!ImGui.BeginPopup(popupId)) return;
        DrawItems(meter, text);
        ImGui.EndPopup();
    }

    public static void DrawItems(MeterService meter, UiText text)
    {
        if (meter.DisplayEncounter is not { } whole) return;

        var past = meter.IsViewingHistory || meter.IsViewingReplay;
        var choice = meter.PhaseSelection.ChoiceFor(whole, past);
        Item(text.Get("整场", "Whole fight"), whole.EffectiveDuration, PhaseChoice.WholeFight);

        // A finished fight has no current phase left to follow.
        if (whole.IsActive && ImGui.MenuItem(text.Get("跟着当前 P", "Follow the current phase"), string.Empty, choice == PhaseChoice.Current))
        {
            meter.PhaseSelection.Pick(whole, PhaseChoice.Current);
        }

        ImGui.Separator();
        foreach (var phase in meter.PhaseSelection.Phases(whole))
        {
            Item($"P{phase.Number}", TimeSpan.FromSeconds(phase.CombatSeconds), new PhaseChoice(phase.Number));
        }

        void Item(string label, TimeSpan duration, PhaseChoice target)
        {
            if (ImGui.MenuItem(label, $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}", choice == target))
            {
                meter.PhaseSelection.Pick(whole, target);
            }
        }
    }
}
