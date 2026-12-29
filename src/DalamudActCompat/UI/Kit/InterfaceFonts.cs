using Dalamud.Interface.ManagedFontAtlas;

namespace DalamudActCompat.UI.Kit;

/// <summary>
/// The fonts of one interface size other than Dalamud's own: the body text and the four other
/// sizes of the type scale, each built at its real pixel size so that enlarged text stays sharp.
/// </summary>
internal sealed class InterfaceFonts : IDisposable
{
    internal static readonly int[] Sizes = [DactFonts.Body, DactFonts.Title, DactFonts.H2, DactFonts.Small, DactFonts.Tiny];

    private readonly Dictionary<int, IFontHandle> handles = new();

    /// <param name="percent">The interface size these fonts are for.</param>
    /// <param name="bodyPixels">Dalamud's body text size, before DACT's interface size.</param>
    /// <param name="build">Asks for the default face at a pixel size.</param>
    public InterfaceFonts(int percent, float bodyPixels, Func<float, IFontHandle> build)
    {
        Percent = percent;
        foreach (var size in Sizes) handles[size] = build(bodyPixels * size / DactFonts.Body * percent / 100f);
    }

    public int Percent { get; }

    /// <summary>Dalamud builds fonts in the background; a set is used only when all of it is there.</summary>
    public bool Ready => handles.Values.All(static handle => handle.Available);

    /// <summary>Why the set will never be complete, if Dalamud could not build one of the fonts.</summary>
    public Exception? Problem => handles.Values.Select(static handle => handle.LoadException).FirstOrDefault(static problem => problem is not null);

    public IFontHandle Body => handles[DactFonts.Body];

    public IFontHandle? Find(int size) => handles.GetValueOrDefault(size);

    public void Dispose()
    {
        foreach (var handle in handles.Values) handle.Dispose();
        handles.Clear();
    }
}
