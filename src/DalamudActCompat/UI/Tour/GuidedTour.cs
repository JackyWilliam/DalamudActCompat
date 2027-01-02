using System.Numerics;

namespace DalamudActCompat.UI.Tour;

/// <summary>One stop of a tour.</summary>
/// <param name="Target">What is lit up, in screen coordinates; null while it is not on screen. Without a target the card stands in the middle.</param>
/// <param name="Enter">Runs once when the tour gets here, for example to scroll to the target.</param>
/// <param name="Hold">Runs every frame here, to keep the page the step is about.</param>
/// <param name="SkipIfMissing">Leaves the step out when its target is not on screen.</param>
internal sealed record TourStep(
    string Title,
    string Body,
    Func<(Vector2 Min, Vector2 Max)?>? Target = null,
    Action? Enter = null,
    Action? Hold = null,
    bool SkipIfMissing = false);

/// <summary>
/// Where a tour stands. It knows nothing about drawing, pages or settings, so the order of steps,
/// going back and leaving can be checked on their own.
/// </summary>
/// <param name="name">Shown above every step.</param>
/// <param name="steps">Asked every frame: the texts follow the language, and the targets move.</param>
/// <param name="ended">Runs once, whether the player went through to the end or skipped.</param>
internal sealed class GuidedTour(string name, Func<IReadOnlyList<TourStep>> steps, Action ended)
{
    private int entered = -1;

    public string Name => name;

    public int Index { get; private set; }

    public bool IsOver { get; private set; }

    public bool IsFirst => Index == 0;

    public IReadOnlyList<TourStep> Steps => steps();

    /// <summary>The step to show now, or null once the tour is over.</summary>
    public TourStep? Current()
    {
        if (IsOver) return null;
        var all = Steps;
        while (Index < all.Count && IsMissing(all[Index])) Index++;
        if (Index >= all.Count)
        {
            End();
            return null;
        }

        var step = all[Index];
        if (entered != Index)
        {
            entered = Index;
            step.Enter?.Invoke();
        }

        step.Hold?.Invoke();
        return step;
    }

    public void Next()
    {
        if (IsOver) return;
        if (Index == Steps.Count - 1) End();
        else Index++;
    }

    public void Back()
    {
        if (IsOver || IsFirst) return;
        var all = Steps;
        Index--;
        // Going back leaves out what is not on screen, the same way going on does.
        while (Index > 0 && IsMissing(all[Index])) Index--;
    }

    public void Skip() => End();

    public void GoTo(int index) => Index = Math.Clamp(index, 0, Math.Max(0, Steps.Count - 1));

    private static bool IsMissing(TourStep step) => step.SkipIfMissing && step.Target?.Invoke() is null;

    private void End()
    {
        if (IsOver) return;
        IsOver = true;
        ended();
    }
}
