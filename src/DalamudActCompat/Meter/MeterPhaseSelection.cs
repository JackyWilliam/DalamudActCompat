using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Meter;

/// <summary>What the meter shows of a fight with phases. Saved as a number, so new ones go last.</summary>
public enum MeterPhaseMode
{
    // Zero keeps the meter as it was for everyone who never chose anything.
    Off,
    WholeFight,
    CurrentPhase,
}

/// <summary>The whole fight, whichever phase is running, or one phase by its number.</summary>
internal readonly record struct PhaseChoice(int Number)
{
    public static PhaseChoice WholeFight => new(0);

    public static PhaseChoice Current => new(-1);
}

/// <summary>
/// Decides which phase the meters show. All meter windows ask the same one, so the two panes of
/// the role split never show different phases.
/// </summary>
internal sealed class MeterPhaseSelection(Func<MeterPhaseMode> mode)
{
    private Guid pickedIn;
    private PhaseChoice picked;
    private Encounter? shownWhole;
    private EncounterPhase? shownPhase;
    private Encounter? shown;

    /// <summary>The phases there are to choose from. Empty hides the button.</summary>
    public IReadOnlyList<EncounterPhase> Phases(Encounter? whole)
        => whole is null || mode() == MeterPhaseMode.Off ? [] : whole.Phases;

    /// <summary>A choice only holds for the fight it was made in; the next pull follows the setting again.</summary>
    public void Pick(Encounter whole, PhaseChoice choice)
    {
        pickedIn = whole.Id;
        picked = choice;
    }

    public PhaseChoice ChoiceFor(Encounter whole, bool past)
        => pickedIn == whole.Id
            ? picked
            // "Current" means something while a fight runs. An old fight opens as a whole.
            : mode() == MeterPhaseMode.CurrentPhase && !past
                ? PhaseChoice.Current
                : PhaseChoice.WholeFight;

    /// <param name="past">Whether this is a fight from the history or a replay.</param>
    public Encounter Apply(Encounter whole, bool past)
    {
        var phase = Resolve(whole, past);
        if (phase is null) return whole;

        // Every frame asks, and the answer only changes with the fight or the choice.
        if (!ReferenceEquals(shownWhole, whole) || !ReferenceEquals(shownPhase, phase) || shown is null)
        {
            shownWhole = whole;
            shownPhase = phase;
            shown = PhaseProjection.Of(whole, phase);
        }

        return shown;
    }

    private EncounterPhase? Resolve(Encounter whole, bool past)
    {
        var phases = Phases(whole);
        if (phases.Count == 0) return null;

        var choice = ChoiceFor(whole, past);
        return choice == PhaseChoice.Current
            ? phases[^1]
            : phases.FirstOrDefault(phase => phase.Number == choice.Number);
    }
}
