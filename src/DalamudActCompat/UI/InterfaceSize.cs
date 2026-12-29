namespace DalamudActCompat.UI;

/// <summary>
/// How large DACT draws its own windows, in percent of what Dalamud's interface scale already
/// gives. Feedback d0f1b013: on a 4K screen the text is tiny. Dalamud's own scale changes every
/// plugin at once; this one changes DACT only. The combat meter and the overlays have sizes of
/// their own and are not touched.
/// </summary>
internal static class InterfaceSize
{
    public const int Default = 100, Smallest = 80, Largest = 200;

    // Every size is one more set of fonts that Dalamud has to build, so the sizes are 5% apart
    // instead of continuous.
    public const int Step = 5;

    /// <summary>A stored or dragged value brought to a size DACT offers.</summary>
    public static int Normalize(int percent)
        => Math.Clamp((int)MathF.Round(percent / (float)Step) * Step, Smallest, Largest);
}
