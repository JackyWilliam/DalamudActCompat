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
    private static IUiBuilder? uiBuilder;

    public static void Initialize(IUiBuilder ui)
    {
        uiBuilder = ui;
        foreach (var size in new[] { Title, H2, Small, Tiny })
        {
            AddHandle(size);
        }
    }

    public static void Dispose()
    {
        foreach (var handle in Handles.Values) handle.Dispose();
        Handles.Clear();
        uiBuilder = null;
    }

    private static void AddHandle(int size)
    {
        var ui = uiBuilder!;
        var pixels = ui.FontDefaultSizePx * size / Body;
        Handles[size] = ui.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(pixels)));
    }

    // The three Raidboss sizes are only drawn by the in-game Cactbot renderer, an opt-in mode.
    // With the CJK default font each of them adds a sizeable atlas, so they are built the first
    // time that renderer asks for them instead of for every user at startup; until the atlas
    // has them, PushBestForPixels falls back to the largest size already available.
    private static void EnsureRaidbossSizes()
    {
        if (uiBuilder is null || Handles.ContainsKey(RaidbossInfo))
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
        if (Handles.TryGetValue(size, out var handle) && handle.Available) return new Scope(handle.Push(), false);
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
