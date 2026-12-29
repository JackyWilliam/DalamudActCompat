using Dalamud.Interface.Windowing;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// One frame of DACT's own windows at the player's interface size: the fonts they are drawn with,
/// the spacing and the sizes they declare change together, in the frame the new fonts are ready.
/// </summary>
/// <param name="wantedPercent">The size the player has chosen.</param>
/// <param name="windows">The windows whose declared sizes follow it.</param>
internal sealed class InterfaceFrame(Func<int> wantedPercent, IReadOnlyList<Window> windows)
{
    private readonly DeclaredWindowSizes sizes = new();

    /// <summary>
    /// Everything drawn until the result is disposed is at the interface size. Call after the
    /// skin's own frame has begun (DactTheme.PushFrame), whose spacing is enlarged with the rest.
    /// </summary>
    public Scope Begin()
    {
        DactFonts.SetInterfaceSize(wantedPercent());
        var fonts = DactFonts.PushInterface();
        var scale = DactFonts.ShownInterfacePercent / 100f;
        sizes.Scale(windows, scale);
        return new Scope(fonts, InterfaceSpacing.Push(scale));
    }

    /// <summary>
    /// Dalamud's own size again inside a DACT window, for content that is never enlarged: the
    /// style editor shows the combat meter as it will look.
    /// </summary>
    public static Scope PushOutside() => new(DactFonts.PushOutsideInterface(), InterfaceSpacing.PushOutside());

    public readonly struct Scope(DactFonts.InterfaceScope fonts, InterfaceSpacing.Scope spacing) : IDisposable
    {
        public void Dispose()
        {
            spacing.Dispose();
            fonts.Dispose();
        }
    }
}
