using System.Globalization;
using Dalamud.Interface.ManagedFontAtlas;

namespace DalamudActCompat.UI.Kit;

/// <summary>
/// Decides which fonts DACT's windows are drawn with this frame. A newly chosen size needs fonts
/// that take Dalamud a moment to build; until they are there the size already on screen stays, so
/// the windows never fall back to blurred or wrongly sized text in between. Status says which of
/// the two it is, because the wait can last seconds in which nothing else changes.
/// </summary>
/// <param name="bodyPixels">Dalamud's body text size, before DACT's interface size.</param>
/// <param name="build">Asks for the default face at a pixel size.</param>
/// <param name="report">Takes one line for the log when fonts are ready or could not be built.</param>
internal sealed class InterfaceFontSwitch(float bodyPixels, Func<float, IFontHandle> build, TimeProvider time, Action<string> report) : IDisposable
{
    private InterfaceFonts? shown;
    private InterfaceFonts? coming;
    private int wanted = InterfaceSize.Default;
    private InterfaceSizeState state = InterfaceSizeState.Settled;
    private long? since;

    /// <summary>The size on screen now, which lags behind the wanted one while fonts are built.</summary>
    public int ShownPercent => shown?.Percent ?? InterfaceSize.Default;

    public InterfaceSizeStatus Status => new(state, wanted, ShownPercent, since is { } start ? time.GetElapsedTime(start) : null);

    public void Want(int percent)
    {
        if (percent == wanted) return;
        wanted = percent;
        Prepare();
    }

    /// <summary>Builds the chosen size again after it failed.</summary>
    public void Retry()
    {
        if (state == InterfaceSizeState.Failed) Prepare();
    }

    /// <summary>
    /// The fonts for this frame, or null for Dalamud's own. Call once, before anything is drawn:
    /// fonts that are no longer needed are let go here, where none of them is in use.
    /// </summary>
    public InterfaceFonts? Current()
    {
        if (wanted == InterfaceSize.Default)
        {
            // Dalamud's own fonts are always there, so going back needs no wait.
            shown?.Dispose();
            shown = null;
        }
        else if (coming?.Problem is { } problem)
        {
            coming.Dispose();
            coming = null;
            report($"The fonts for the interface size {wanted}% could not be built: {problem.GetType().Name}: {problem.Message}");
            Enter(InterfaceSizeState.Failed);
        }
        else if (coming is { Ready: true })
        {
            shown?.Dispose();
            shown = coming;
            coming = null;
            var seconds = Status.Elapsed.GetValueOrDefault().TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            report($"Interface size {wanted}%: fonts ready after {seconds} s.");
            Enter(InterfaceSizeState.Settled);
        }

        return shown;
    }

    public void Dispose()
    {
        coming?.Dispose();
        shown?.Dispose();
        coming = shown = null;
    }

    private void Prepare()
    {
        // Fonts for a size the player has already moved on from are never shown.
        coming?.Dispose();
        coming = wanted == InterfaceSize.Default || wanted == shown?.Percent
            ? null
            : new InterfaceFonts(wanted, bodyPixels, build);
        Enter(coming is null ? InterfaceSizeState.Settled : InterfaceSizeState.Preparing);
    }

    private void Enter(InterfaceSizeState next)
    {
        state = next;
        since = time.GetTimestamp();
    }
}
