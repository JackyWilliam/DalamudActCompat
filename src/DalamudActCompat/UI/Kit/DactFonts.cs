using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace DalamudActCompat.UI.Kit;

// Type scale of the 1.0 design. Sizes are the Figma values; 13 is the body text, which is
// Dalamud's default font, and every other size is built from the same default font so CJK
// coverage matches the rest of the UI. Scaling the bitmap of the 17 px font instead would
// blur titles. Registering handles at startup lets Dalamud build them asynchronously before
// the user opens the control center, avoiding an atlas rebuild hitch during the splash animation.
internal static class DactFonts
{
    public const int Title = 18, H2 = 15, Body = 13, Small = 12, Tiny = 11;
    public const int RaidbossInfo = 22, RaidbossAlert = 30, RaidbossAlarm = 38;

    private static readonly int[] CrispLookupOrder = [Tiny, Small, Body, H2, Title, RaidbossInfo, RaidbossAlert, RaidbossAlarm];
    private static readonly Dictionary<int, IFontHandle> Handles = new();
    private static Func<float, IFontHandle>? buildFont;
    private static float bodyPixels;

    // The player's interface size (see InterfaceSize). The handles above stay at Dalamud's own
    // size whatever it is: the overlays pick among them by pixel size and have sizes of their own.
    private static InterfaceFontSwitch? interfaceFonts;
    private static InterfaceFonts? drawing;
    private static ImFontPtr outside;

    /// <param name="report">Takes a line for the log when the interface size's fonts are ready or failed.</param>
    public static void Initialize(IUiBuilder ui, Action<string> report)
        => Initialize(ui.FontDefaultSizePx, pixels => ui.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(pixels))), report);

    /// <param name="defaultBodyPixels">Dalamud's body text size.</param>
    /// <param name="build">Asks for the default face at a pixel size. Outside the game, the
    /// screenshot tool hands out fonts of its own here.</param>
    internal static void Initialize(float defaultBodyPixels, Func<float, IFontHandle> build, Action<string> report)
    {
        bodyPixels = defaultBodyPixels;
        buildFont = build;
        interfaceFonts = new InterfaceFontSwitch(defaultBodyPixels, build, TimeProvider.System, report);
        foreach (var size in new[] { Title, H2, Small, Tiny })
        {
            AddHandle(size);
        }
    }

    public static void Dispose()
    {
        foreach (var handle in Handles.Values) handle.Dispose();
        Handles.Clear();
        interfaceFonts?.Dispose();
        interfaceFonts = null;
        drawing = null;
        buildFont = null;
    }

    private static void AddHandle(int size) => Handles[size] = buildFont!(bodyPixels * size / Body);

    /// <summary>The size the player has chosen; its fonts are built in the background.</summary>
    public static void SetInterfaceSize(int percent) => interfaceFonts?.Want(percent);

    /// <summary>Builds the chosen size's fonts again after that failed.</summary>
    public static void RetryInterfaceSize() => interfaceFonts?.Retry();

    /// <summary>What to tell the player about the size they have chosen.</summary>
    public static InterfaceSizeStatus InterfaceStatus
        => interfaceFonts?.Status ?? new(InterfaceSizeState.Settled, InterfaceSize.Default, InterfaceSize.Default, null);

    /// <summary>The size DACT's windows are drawn at this frame.</summary>
    public static int ShownInterfacePercent => interfaceFonts?.ShownPercent ?? InterfaceSize.Default;

    /// <summary>
    /// Until the result is disposed, text is drawn at the player's interface size. Everything in
    /// DACT's windows is laid out from the text size (DactUi.S), so their layout follows.
    /// </summary>
    public static InterfaceScope PushInterface()
    {
        if (interfaceFonts?.Current() is not { } fonts) return default;
        outside = ImGui.GetFont();
        drawing = fonts;
        return new InterfaceScope(fonts.Body.Push(), null);
    }

    /// <summary>
    /// Back to Dalamud's own text size inside a DACT window, for content that is not part of the
    /// interface: the style editor previews the combat meter, which is never enlarged.
    /// </summary>
    public static InterfaceScope PushOutsideInterface()
    {
        if (drawing is not { } fonts) return default;
        ImGui.PushFont(outside);
        drawing = null;
        return new InterfaceScope(null, fonts);
    }

    public readonly struct InterfaceScope(IDisposable? pushed, InterfaceFonts? resumed) : IDisposable
    {
        public void Dispose()
        {
            if (pushed is not null)
            {
                pushed.Dispose();
                drawing = null;
            }
            else if (resumed is not null)
            {
                ImGui.PopFont();
                drawing = resumed;
            }
        }
    }

    // The three Raidboss sizes are only drawn by the in-game Cactbot renderer, an opt-in mode.
    // With the CJK default font each of them adds a sizeable atlas, so they are built the first
    // time that renderer asks for them instead of for every user at startup; until the atlas
    // has them, PushBestForPixels falls back to the largest size already available.
    private static void EnsureRaidbossSizes()
    {
        if (buildFont is null || Handles.ContainsKey(RaidbossInfo))
        {
            return;
        }

        foreach (var size in new[] { RaidbossInfo, RaidbossAlert, RaidbossAlarm })
        {
            AddHandle(size);
        }
    }

    // Until the atlas has built the size (or outside Dalamud, in screenshot tests) the body
    // font is scaled instead, so layout is right from the first frame.
    public static Scope Push(int size)
    {
        if (size == Body) return default;
        var handle = drawing is { } fonts ? fonts.Find(size) : Handles.GetValueOrDefault(size);
        if (handle is { Available: true }) return new Scope(handle.Push(), false);
        ImGui.SetWindowFontScale(size / (float)Body);
        return new Scope(null, true);
    }

    /// <summary>
    /// Pushes the closest natively baked atlas font (including Dalamud's default body font)
    /// to <paramref name="desiredPixels"/> so overlay text renders 1:1 without bilinear blur.
    /// </summary>
    public static IDisposable? PushBestForPixels(float desiredPixels, float? baseBodyPixels = null)
    {
        if (Handles.Count == 0)
        {
            return null;
        }

        EnsureRaidbossSizes();
        var bodyPixels = MathF.Max(1f, baseBodyPixels ?? ImGui.GetFontSize());
        IFontHandle? bestHandle = null;
        var bestDistance = float.MaxValue;
        var bestIsBody = false;

        for (var i = 0; i < CrispLookupOrder.Length; i++)
        {
            var tier = CrispLookupOrder[i];
            IFontHandle? candidate = null;
            if (tier != Body && (!Handles.TryGetValue(tier, out candidate) || !candidate.Available))
            {
                continue;
            }

            var bakedPixels = bodyPixels * tier / Body;
            var distance = MathF.Abs(bakedPixels - desiredPixels);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestHandle = candidate;
                bestIsBody = tier == Body;
            }
        }

        return bestIsBody ? null : bestHandle?.Push();
    }

    public readonly struct Scope(IDisposable? pushed, bool scaled) : IDisposable
    {
        public void Dispose()
        {
            pushed?.Dispose();
            if (scaled) ImGui.SetWindowFontScale(1);
        }
    }
}
