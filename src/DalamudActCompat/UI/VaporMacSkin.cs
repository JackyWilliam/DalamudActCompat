using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// 千禧粉梦 (Vapor Platinum): authentic Mac OS 9 Platinum pearlescent lavender × Vaporwave
/// sakura-pink &amp; sky-cyan skin ported from NewFolder4's daylight pink aesthetic and supercharged
/// with full DACT widget chrome, 40 hand-crafted multi-color pixel icons, retro pixel DACT logo,
/// dreamcore atmosphere, sliced pastel sun, perspective horizon grid, and interactive micro-FX.
/// </summary>
internal static partial class VaporMacSkin
{
    internal static Vector4 Rgb(uint rgb, float alpha = 1f) => new(
        ((rgb >> 16) & 255) / 255f,
        ((rgb >> 8) & 255) / 255f,
        (rgb & 255) / 255f,
        alpha);

    // ---- Exact NF4 Mac9VaporTheme (PlatinumLight) Design Tokens

    internal static readonly Vector4 WindowBg = Rgb(0xE6DEF0, 0.97f);
    internal static readonly Vector4 WindowBgSolid = Rgb(0xE6DEF0);
    internal static readonly Vector4 SurfaceSunken = Rgb(0xF7F3FC);
    internal static readonly Vector4 CardFill = Rgb(0xF7F3FC, 0.90f);
    internal static readonly Vector4 HeroCardBg = Rgb(0xF2ECF9, 0.98f);
    internal static readonly Vector4 SidebarBg = Rgb(0xDDD3EC, 0.92f);
    internal static readonly Vector4 BorderDark = Rgb(0x2B1D42);
    internal static readonly Vector4 DropShadow = Rgb(0x2B1D42, 0.35f);

    internal static readonly Vector4 BevelHighlight = Rgb(0xFFFFFF);
    internal static readonly Vector4 BevelLight = Rgb(0xF2ECF9);
    internal static readonly Vector4 BevelShadow = Rgb(0xB39FD0);
    internal static readonly Vector4 BevelDarkShadow = Rgb(0x7B639E);

    internal static readonly Vector4 TitleGradLeft = Rgb(0xFF85D0);
    internal static readonly Vector4 TitleGradRight = Rgb(0x6EE7FF);
    internal static readonly Vector4 PinstripeLight = Rgb(0xFFFFFF, 0.55f);
    internal static readonly Vector4 PinstripeDark = Rgb(0x6E4B9E, 0.35f);
    internal static readonly Vector4 TitlePlate = Rgb(0xEFE8F7);

    internal static readonly Vector4 AccentPrimary = Rgb(0xFF5EC4);
    internal static readonly Vector4 AccentText = Rgb(0xC9268E);
    internal static readonly Vector4 AccentSecondary = Rgb(0x36D6E7);
    internal static readonly Vector4 CyanText = Rgb(0x0A8DA0);
    internal static readonly Vector4 PinkGlow = Rgb(0xFF85D0);
    internal static readonly Vector4 CyanGlow = Rgb(0x6EE7FF);
    internal static readonly Vector4 Cream = Rgb(0xFFE066);
    internal static readonly Vector4 CreamInk = Rgb(0x221636);
    internal static readonly Vector4 DangerRed = Rgb(0xD6284F);

    internal static readonly Vector4 ButtonTop = Rgb(0xF6F1FC);
    internal static readonly Vector4 ButtonBottom = Rgb(0xDFD5EC);
    internal static readonly Vector4 ButtonHoverTop = Rgb(0xFCF9FF);
    internal static readonly Vector4 ButtonHoverBottom = Rgb(0xE8F6FB);
    internal static readonly Vector4 ButtonPressed = Rgb(0xD3C5E6);

    internal static readonly Vector4 PrimaryTop = Rgb(0xFFF4FB);
    internal static readonly Vector4 PrimaryBottom = Rgb(0xF1D9EE);
    internal static readonly Vector4 PrimaryHoverTop = Rgb(0xFFF6FC);
    internal static readonly Vector4 PrimaryHoverBottom = Rgb(0xDFF6FC);
    internal static readonly Vector4 PrimaryPressed = Rgb(0xE5C6E4);

    internal static readonly Vector4 DangerTop = Rgb(0xFF6B8B);
    internal static readonly Vector4 DangerBottom = Rgb(0xDB2E58);
    internal static readonly Vector4 DangerHoverTop = Rgb(0xFF829E);
    internal static readonly Vector4 DangerHoverBottom = Rgb(0xEC3F69);
    internal static readonly Vector4 DangerPressed = Rgb(0xBA2046);

    internal static readonly Vector4 TextPrimary = Rgb(0x221636);
    internal static readonly Vector4 TextSecondary = Rgb(0x6E5B8A);
    internal static readonly Vector4 TextDisabled = Rgb(0xA395B8);

    internal static readonly Vector4 BadgeMagentaBg = Rgb(0xFFE5F6);
    internal static readonly Vector4 BadgeCyanBg = Rgb(0xE0FAFD);
    internal static readonly Vector4 BadgeCreamBg = Rgb(0xFFE066);
    internal static readonly Vector4 BadgeLavenderBg = Rgb(0xEDE6F6);
    internal static readonly Vector4 BadgeDangerBg = Rgb(0xFFE3EA);

    // DACT SkinPalette registration: Surface (#E6DEF0), Raised (#F7F3FC), Hover (#EFE5FA),
    // Gold/card-title (#C9268E crisp berry-pink), Accent (#FF5EC4), Text (#221636), Muted (#6E5B8A), Border (#2B1D42).
    internal static SkinPalette Palette { get; } = new(
        WindowBgSolid, CardFill, Rgb(0xEFE5FA),
        AccentText, AccentPrimary, TextPrimary, TextSecondary, BorderDark,
        Vapor: true);

    // ---- Texture, Clock & Helpers

    internal static Func<IDalamudTextureWrap?>? LogoSource { get; set; }
    internal static bool Paused { get; set; }
    internal static bool Still => Paused || DactMotion.Disabled;

    private static int frame = -1;
    private static double clock;
    private static bool logoReady;
    private static ImTextureID logoTex;

    internal static double Clock { get { BeginFrame(); return clock; } }
    internal static void SetClock(double seconds) => clock = seconds;
    internal static void KeepAlive() => BeginFrame();

    internal static void BeginFrame()
    {
        var current = ImGui.GetFrameCount();
        if (current == frame) return;
        frame = current;
        var wrap = LogoSource?.Invoke();
        logoReady = wrap is not null;
        if (wrap is not null) logoTex = wrap.Handle;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0.0001f, 0.05f);
        if (!Still) clock += dt;
        StepEffects(dt);
    }

    internal static uint U32(Vector4 color) => DactUi.U32(color);
    internal static Vector2 Snap(Vector2 p) => new(MathF.Floor(p.X), MathF.Floor(p.Y));

    /// <summary>Draws the redrawn pixel-art Vaporwave DACT logo (Assets/vapor-logo.png) with crisp procedural fallback.</summary>
    internal static bool DrawLogo(ImDrawListPtr draw, Vector2 min, float size)
    {
        BeginFrame();
        var pos = Snap(min);
        var side = MathF.Round(size);
        if (logoReady)
        {
            draw.AddImage(logoTex, pos, pos + new Vector2(side), Vector2.Zero, Vector2.One, U32(Vector4.One));
            return true;
        }
        // Crisp procedural fallback when texture is loading or unavailable in headless tests
        float px = MathF.Max(1f, MathF.Floor(size / 26f));
        DrawBevelRect(draw, pos, pos + new Vector2(side), raised: true, fillColor: TitlePlate, rounding: px * 2f, outerOutline: true, scale: px);
        float barH = MathF.Max(3f, MathF.Round(side * 0.22f));
        draw.AddRectFilledMultiColor(
            pos + new Vector2(px * 2f, px * 2f),
            new Vector2(pos.X + side - px * 2f, pos.Y + px * 2f + barH),
            U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        VaporMacIcons.Draw(draw, "meter", pos + new Vector2(side * 0.16f, barH + side * 0.10f), side * 0.68f, Vector4.One);
        return true;
    }

    // ---- General 3D Mac OS 9 Bevel Rect

    internal static void DrawBevelRect(
        ImDrawListPtr draw,
        Vector2 min,
        Vector2 max,
        bool raised,
        Vector4? fillColor = null,
        float rounding = -1f,
        bool outerOutline = true,
        float scale = 0f)
    {
        min = Snap(min);
        max = Snap(max);
        if (max.X <= min.X + 2f || max.Y <= min.Y + 2f)
            return;

        float s = scale > 0f ? scale : DactUi.S;
        float px = MathF.Max(1f, MathF.Floor(s));
        float r = rounding >= 0f ? rounding : MathF.Round(2f * s);
        var fill = fillColor ?? (raised ? BevelLight : SurfaceSunken);

        if (fill.W > 0f)
            draw.AddRectFilled(min, max, U32(fill), r);

        if (raised)
        {
            if (outerOutline)
            {
                draw.AddRect(min, max, U32(BorderDark), r, ImDrawFlags.None, px);
                var inMin = min + new Vector2(px);
                var inMax = max - new Vector2(px);
                draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMax.X - px, inMin.Y), U32(BevelHighlight), px);
                draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMin.X, inMax.Y - px), U32(BevelHighlight), px);
                draw.AddLine(new Vector2(inMin.X, inMax.Y - px), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);
                draw.AddLine(new Vector2(inMax.X - px, inMin.Y), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);
            }
            else
            {
                draw.AddLine(new Vector2(min.X, min.Y), new Vector2(max.X - px, min.Y), U32(BevelHighlight), px);
                draw.AddLine(new Vector2(min.X, min.Y), new Vector2(min.X, max.Y - px), U32(BevelHighlight), px);
                draw.AddLine(new Vector2(min.X, max.Y - px), new Vector2(max.X - px, max.Y - px), U32(BevelShadow), px);
                draw.AddLine(new Vector2(max.X - px, min.Y), new Vector2(max.X - px, max.Y - px), U32(BevelShadow), px);
            }
        }
        else
        {
            draw.AddLine(new Vector2(min.X, min.Y), new Vector2(max.X - px, min.Y), U32(BevelDarkShadow), px);
            draw.AddLine(new Vector2(min.X, min.Y), new Vector2(min.X, max.Y - px), U32(BevelDarkShadow), px);
            draw.AddLine(new Vector2(min.X, max.Y - px), new Vector2(max.X, max.Y - px), U32(BevelHighlight), px);
            draw.AddLine(new Vector2(max.X - px, min.Y), new Vector2(max.X - px, max.Y), U32(BevelHighlight), px);
            if (max.X - min.X > 6f * px && max.Y - min.Y > 6f * px)
            {
                draw.AddLine(new Vector2(min.X + px, min.Y + px), new Vector2(max.X - 2f * px, min.Y + px), U32(BevelShadow), px);
                draw.AddLine(new Vector2(min.X + px, min.Y + px), new Vector2(min.X + px, max.Y - 2f * px), U32(BevelShadow), px);
            }
        }
    }

    // ---- Window & Floating Pane Backgrounds

    internal static void DrawWindow(bool withExteriorCharms = false)
    {
        BeginFrame();
        var min = Snap(ImGui.GetWindowPos());
        var size = ImGui.GetWindowSize();
        var max = Snap(min + size);
        var draw = ImGui.GetWindowDrawList();
        var s = Math.Max(0.75f, ImGui.GetFontSize() / 17f);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);

        if (withExteriorCharms)
            SampleCursorTrail(min, max, s);

        // 1. Exterior breathing sakura-cyan halo + 2px hard Mac OS 9 drop shadow (+ corner charms on Control Center)
        DrawWindowExterior(draw, min, max, s, withExteriorCharms);

        // 2. Pearlescent lavender base fill + Dreamcore sky/starfield/sun/perspective grid
        draw.PushClipRect(min, max, false);
        draw.AddRectFilled(min, max, U32(WindowBg), rounding);
        DrawWindowAtmosphere(draw, min, max, s, 48f * s);

        // 3. Classic Mac OS 9 outer crisp #2B1D42 border + inner Platinum 3D bevel
        draw.AddRect(min, max, U32(BorderDark), rounding, ImDrawFlags.None, px);
        var innerMin = min + new Vector2(px);
        var innerMax = max - new Vector2(px);
        draw.AddLine(new Vector2(innerMin.X, innerMin.Y), new Vector2(innerMax.X - px, innerMin.Y), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(innerMin.X, innerMin.Y), new Vector2(innerMin.X, innerMax.Y - px), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(innerMin.X, innerMax.Y), new Vector2(innerMax.X, innerMax.Y), U32(BevelShadow), px);
        draw.AddLine(new Vector2(innerMax.X, innerMin.Y), new Vector2(innerMax.X, innerMax.Y), U32(BevelShadow), px);
        draw.PopClipRect();
    }

    internal static void DrawPopupFrame()
    {
        BeginFrame();
        var min = Snap(ImGui.GetWindowPos());
        var max = Snap(min + ImGui.GetWindowSize());
        var draw = ImGui.GetWindowDrawList();
        var s = Math.Max(0.75f, ImGui.GetFontSize() / 17f);
        float px = MathF.Max(1f, MathF.Floor(s));
        float off = MathF.Max(2f, MathF.Round(2f * s));
        var viewport = ImGui.GetWindowViewport();

        draw.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
        // Subtle prism outline + crisp 2px hard drop shadow outside popup
        draw.AddRect(min - new Vector2(px * 1.4f), max + new Vector2(px * 1.4f), U32(BreathingNeon(0f, 1.4f) with { W = 0.28f }), px * 3f, ImDrawFlags.None, px * 1.3f);
        uint shadowCol = U32(DropShadow);
        draw.AddRectFilled(new Vector2(min.X + off, max.Y), new Vector2(max.X + off, max.Y + off), shadowCol);
        draw.AddRectFilled(new Vector2(max.X, min.Y + off), new Vector2(max.X + off, max.Y), shadowCol);
        draw.PopClipRect();

        draw.PushClipRect(min, max, false);
        DrawBevelRect(draw, min, max, raised: true, fillColor: SurfaceSunken, rounding: MathF.Round(2f * s), outerOutline: true, scale: s);
        // Top 2px vaporwave pink->cyan accent strip inside the popup
        draw.AddRectFilledMultiColor(
            min + new Vector2(px * 2f, px * 2f),
            new Vector2(max.X - px * 2f, min.Y + px * 3.5f),
            U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        draw.PopClipRect();
    }

    // ---- Classic Mac OS 9 Pinstripe × Vaporwave Title Bar

    internal static void DrawTitleBar(ImDrawListPtr draw, Vector2 windowMin, float width, float height, float s)
    {
        BeginFrame();
        float px = MathF.Max(1f, MathF.Floor(s));
        float inset = px * 2f;
        var barMin = Snap(new Vector2(windowMin.X + inset, windowMin.Y + inset));
        var barMax = Snap(new Vector2(windowMin.X + width - inset, windowMin.Y + height));

        draw.PushClipRect(windowMin, new Vector2(windowMin.X + width, barMax.Y + px * 4f), false);

        // 1. Horizontal #FF85D0 -> #6EE7FF vaporwave gradient fill
        draw.AddRectFilledMultiColor(barMin, barMax, U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));

        // 2. Top specular catch-light + bottom crisp #2B1D42 border
        draw.AddLine(new Vector2(barMin.X, barMin.Y), new Vector2(barMax.X, barMin.Y), U32(BevelHighlight with { W = 0.65f }), px);
        draw.AddLine(new Vector2(windowMin.X + px, barMax.Y), new Vector2(windowMin.X + width - px, barMax.Y), U32(BorderDark), px);

        // 3. Classic Mac OS 9 6-line horizontal pinstripes (2px pitch, alternating white & soft purple)
        float stripeStep = MathF.Max(2f, MathF.Round(2.5f * s));
        float stripeSpan = 5f * stripeStep + px;
        float stripeStartY = MathF.Floor(barMin.Y + (barMax.Y - barMin.Y - stripeSpan) * 0.5f);
        uint colLight = U32(PinstripeLight);
        uint colDark = U32(PinstripeDark);
        for (int i = 0; i < 6; i++)
        {
            float y = stripeStartY + i * stripeStep;
            draw.AddLine(new Vector2(barMin.X + 4f * s, y), new Vector2(barMax.X - 4f * s, y), (i & 1) == 0 ? colLight : colDark, px);
        }

        // 4. Periodic glossy diagonal sweep + animated breathing pink<->cyan neon filament below bar
        DrawTitleBarEffects(draw, barMin, barMax, s);

        draw.PopClipRect();
    }

    /// <summary>Draws a crisp solid Mac OS 9 backing plate breaking the title bar pinstripes around the brand/title text.</summary>
    internal static void DrawTitlePlate(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
    {
        float px = MathF.Max(1f, MathF.Floor(s));
        min = Snap(min);
        max = Snap(max);
        draw.AddRectFilled(min, max, U32(TitlePlate), px * 2f);
        draw.AddLine(new Vector2(min.X, min.Y), new Vector2(max.X, min.Y), U32(BevelHighlight with { W = 0.85f }), px);
        draw.AddLine(new Vector2(min.X, min.Y), new Vector2(min.X, max.Y), U32(BevelShadow with { W = 0.65f }), px);
        draw.AddLine(new Vector2(max.X - px, min.Y), new Vector2(max.X - px, max.Y), U32(BevelShadow with { W = 0.65f }), px);
        draw.AddLine(new Vector2(min.X, max.Y - px), new Vector2(max.X, max.Y - px), U32(BevelShadow with { W = 0.55f }), px);
    }

    // ---- Sidebar Backdrop, Nav Items, Retro Mini-Desktop Motif & Parser VU Equalizer

    internal static void DrawSidebarBackdrop(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
    {
        float px = MathF.Max(1f, MathF.Floor(s));
        min = Snap(min);
        max = Snap(max);
        draw.AddRectFilled(min, max, U32(SidebarBg));
        // Double Mac OS 9 vertical divider (crisp #2B1D42 line + white catch-light)
        draw.AddLine(new Vector2(max.X, min.Y), new Vector2(max.X, max.Y), U32(BorderDark), px);
        draw.AddLine(new Vector2(max.X + px, min.Y), new Vector2(max.X + px, max.Y), U32(BevelHighlight), px);
    }

    internal static void DrawNavItem(ImDrawListPtr draw, uint id, Vector2 min, Vector2 size, bool selected, bool hovered, bool clicked, float s)
    {
        min = Snap(min);
        var max = Snap(min + size);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);
        float hoverT = DactMotion.Float(id ^ 0x51A1u, hovered && !selected ? 1f : 0f, DactMotion.Fast);

        if (clicked)
            TriggerClickFx(id, ImGui.GetMousePos(), min, max, isPrimary: true, s);

        if (selected)
        {
            DrawBevelRect(draw, min, max, raised: true, fillColor: HeroCardBg, rounding: rounding, outerOutline: true, scale: s);
            // Signature left 3px breathing pink <-> cyan animated neon bar
            float barW = MathF.Max(3f, MathF.Round(3.5f * s));
            var barTop = BreathingNeon(0f, 1.6f);
            var barBot = BreathingNeon(MathF.PI, 1.6f);
            draw.AddRectFilledMultiColor(
                new Vector2(min.X + px, min.Y + px),
                new Vector2(min.X + px + barW, max.Y - px),
                U32(barTop), U32(barTop), U32(barBot), U32(barBot));
            DrawHoverShimmer(draw, min + new Vector2(px + barW, px), max - new Vector2(px), 0.32f, isPrimary: true, s);
        }
        else if (hoverT > 0.02f)
        {
            draw.AddRectFilled(min, max, U32(ButtonHoverTop with { W = hoverT * 0.78f }), rounding);
            DrawHoverShimmer(draw, min + new Vector2(px), max - new Vector2(px), hoverT * 0.85f, isPrimary: false, s);
            draw.AddRect(min, max, U32(AccentSecondary with { W = hoverT * 0.72f }), rounding, ImDrawFlags.None, px);
        }

        DrawRipples(draw, id, min + new Vector2(px), max - new Vector2(px), s);
    }

    /// <summary>
    /// Draws a retro animated 5-bar pixel VU equalizer for the parser status in the sidebar footer
    /// (pink → violet → cyan wave while parser is running, dim lavender blocks when idle).
    /// Returns the horizontal width consumed.
    /// </summary>
    internal static float DrawParserEqualizer(ImDrawListPtr draw, Vector2 min, bool running, float s)
    {
        float px = MathF.Max(1f, MathF.Floor(s));
        float barW = MathF.Max(2f, MathF.Round(2.6f * s));
        float gap = MathF.Max(1.5f, MathF.Round(1.8f * s));
        float maxH = MathF.Round(11f * s);
        float baseY = MathF.Floor(min.Y + 13f * s);
        float time = (float)Clock;

        for (int i = 0; i < 5; i++)
        {
            float bx = MathF.Floor(min.X + i * (barW + gap));
            float wave = running
                ? (Still ? 0.45f + (i % 3) * 0.22f : 0.28f + 0.72f * (0.5f + 0.5f * MathF.Sin(Phase(time * 5.2 - i * 0.85))))
                : 0.22f;
            float h = MathF.Max(px * 2f, MathF.Round(maxH * wave));
            var col = running
                ? Vector4.Lerp(AccentPrimary, AccentSecondary, i / 4f)
                : BevelShadow;
            if (running)
                draw.AddRectFilled(new Vector2(bx - px * 0.5f, baseY - h - px * 0.5f), new Vector2(bx + barW + px * 0.5f, baseY + px * 0.5f), U32(col with { W = 0.26f }));
            draw.AddRectFilled(new Vector2(bx, baseY - h), new Vector2(bx + barW, baseY), U32(col));
            draw.AddRect(new Vector2(bx, baseY - h), new Vector2(bx + barW, baseY), U32(BorderDark with { W = running ? 0.75f : 0.45f }), 0f, ImDrawFlags.None, px * 0.8f);
        }
        return 5f * barW + 4f * gap + 4f * s;
    }

    /// <summary>
    /// Draws a charming miniature retro Mac OS 9 Vaporwave desktop windowlet in the open sidebar space
    /// above the footer (mirroring KnitSkin.DrawMotif's deer scene): mini pinstripe bar, pastel sunset sun,
    /// animated scrolling horizon grid, twinkling stars, and live pulse badge!
    /// </summary>
    internal static void DrawSidebarMotif(ImDrawListPtr draw, float left, float width, float top, float bottom, bool running, float s)
    {
        float availH = bottom - top;
        if (availH < 64f * s || width < 100f * s)
            return;

        float px = MathF.Max(1f, MathF.Floor(s));
        float cardW = MathF.Min(width - 8f * s, 146f * s);
        float cardH = MathF.Min(availH - 12f * s, 82f * s);
        var min = Snap(new Vector2(left + (width - cardW) * 0.5f, bottom - cardH - 6f * s));
        var max = Snap(min + new Vector2(cardW, cardH));

        // Crisp hard pixel drop shadow
        float off = MathF.Max(1.5f, MathF.Round(2f * s));
        draw.AddRectFilled(min + new Vector2(off), max + new Vector2(off), U32(DropShadow), px * 2f);
        DrawBevelRect(draw, min, max, raised: true, fillColor: SurfaceSunken, rounding: px * 2f, outerOutline: true, scale: s);

        // Mini pinstripe title bar
        float barH = MathF.Round(13f * s);
        var barMin = min + new Vector2(px * 2f);
        var barMax = new Vector2(max.X - px * 2f, barMin.Y + barH);
        draw.AddRectFilledMultiColor(barMin, barMax, U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        // Tiny close square + 2 pinstripes
        float sq = MathF.Round(7f * s);
        draw.AddRectFilled(barMin + new Vector2(3f * s, (barH - sq) * 0.5f), barMin + new Vector2(3f * s + sq, (barH + sq) * 0.5f), U32(TitlePlate));
        draw.AddRect(barMin + new Vector2(3f * s, (barH - sq) * 0.5f), barMin + new Vector2(3f * s + sq, (barH + sq) * 0.5f), U32(BorderDark), 0f, ImDrawFlags.None, px);
        draw.AddLine(new Vector2(barMin.X + 14f * s, barMin.Y + barH * 0.38f), new Vector2(barMax.X - 4f * s, barMin.Y + barH * 0.38f), U32(PinstripeLight), px);
        draw.AddLine(new Vector2(barMin.X + 14f * s, barMin.Y + barH * 0.66f), new Vector2(barMax.X - 4f * s, barMin.Y + barH * 0.66f), U32(PinstripeDark), px);
        draw.AddLine(new Vector2(min.X + px, barMax.Y), new Vector2(max.X - px, barMax.Y), U32(BorderDark), px);

        // Dreamcore twilight-pastel scene inside the mini screen
        var scrMin = new Vector2(barMin.X, barMax.Y + px);
        var scrMax = max - new Vector2(px * 2f);
        if (scrMax.Y <= scrMin.Y + 12f) return;

        draw.PushClipRect(scrMin, scrMax, true);
        float scrW = scrMax.X - scrMin.X;
        float scrH = scrMax.Y - scrMin.Y;
        float horY = MathF.Floor(scrMin.Y + scrH * 0.56f);

        // Pastel sky gradient
        draw.AddRectFilledMultiColor(scrMin, new Vector2(scrMax.X, horY),
            U32(Rgb(0xFFE1F5)), U32(Rgb(0xDCF7FF)), U32(Rgb(0xFFD0EE)), U32(Rgb(0xF6D9FF)));
        // Lower pastel grid floor
        draw.AddRectFilledMultiColor(new Vector2(scrMin.X, horY), scrMax,
            U32(Rgb(0xE8D8FA)), U32(Rgb(0xD8EEF8)), U32(Rgb(0xF5ECFC)), U32(Rgb(0xEFE2FA)));

        // Mini sliced pastel sun
        float sunR = MathF.Min(15f * s, scrH * 0.36f);
        var sunC = new Vector2(scrMin.X + scrW * 0.5f, horY - sunR * 0.10f);
        DrawSlicedPastelSun(draw, sunC, sunR, horY, s * 0.8f);
        // Slightly stronger warm core for the tiny windowlet sun
        draw.AddCircleFilled(sunC, sunR * 0.85f, U32(Cream with { W = 0.25f }), 20);

        // Horizon glow line
        draw.AddLine(new Vector2(scrMin.X, horY), new Vector2(scrMax.X, horY), U32(AccentPrimary with { W = 0.72f }), px);

        // Mini converging perspective grid
        float midX = (scrMin.X + scrMax.X) * 0.5f;
        for (int i = -4; i <= 4; i++)
        {
            float bx = midX + i * (scrW * 0.19f);
            float tx = midX + i * (scrW * 0.08f);
            draw.AddLine(new Vector2(tx, horY), new Vector2(bx, scrMax.Y), U32(Rgb(0xB46EE8, 0.36f)), px);
        }
        float scroll = ((float)Clock * (running ? 0.55f : 0.18f)) % 1f;
        for (int i = 0; i < 4; i++)
        {
            float lin = (i + scroll) / 4f;
            float y = MathF.Floor(horY + lin * lin * (scrMax.Y - horY));
            draw.AddLine(new Vector2(scrMin.X, y), new Vector2(scrMax.X, y), U32(Vector4.Lerp(AccentPrimary, AccentSecondary, lin) with { W = 0.42f }), px);
        }

        // Mini twinkling stars
        float time = (float)Clock;
        DrawCrispPlusStar(draw, scrMin + new Vector2(scrW * 0.18f, scrH * 0.22f), 2.2f * s, AccentPrimary, 0.6f + 0.4f * MathF.Sin(Phase(time * 2.3)), px);
        DrawCrispPlusStar(draw, scrMin + new Vector2(scrW * 0.82f, scrH * 0.19f), 2.4f * s, AccentSecondary, 0.6f + 0.4f * MathF.Cos(Phase(time * 1.9)), px);
        DrawCrispPlusStar(draw, scrMin + new Vector2(scrW * 0.29f, scrH * 0.38f), 1.6f * s, Vector4.One, 0.9f, px);

        draw.PopClipRect();
    }

    // ---- Buttons (Mac OS 9 3D Raised Bevel + Focus Ring + Halo + Shimmer + Ripples + Sparks)

    internal enum ButtonLook { Primary, Secondary, Danger, Ghost }

    internal static Vector4 DrawButton(
        ImDrawListPtr draw,
        uint uid,
        Vector2 min,
        Vector2 max,
        ButtonLook look,
        bool hovered,
        bool held,
        bool disabled,
        bool clicked,
        float s)
    {
        BeginFrame();
        min = Snap(min);
        max = Snap(max);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);
        bool isPrimary = look == ButtonLook.Primary;
        bool isDanger = look == ButtonLook.Danger;
        bool isGhost = look == ButtonLook.Ghost;

        float hoverT = disabled ? 0f : DactMotion.Float(uid ^ 0x1111u, hovered ? 1f : 0f, DactMotion.Fast);

        if (clicked && !disabled)
            TriggerClickFx(uid, ImGui.GetMousePos(), min, max, isPrimary || isDanger, s);

        if (isGhost)
        {
            if (hoverT > 0.02f)
            {
                draw.AddRectFilled(min, max, U32(AccentPrimary with { W = hoverT * 0.14f }), rounding);
                draw.AddRect(min, max, U32(AccentSecondary with { W = hoverT * 0.68f }), rounding, ImDrawFlags.None, px);
            }
            DrawRipples(draw, uid, min, max, s);
            return (disabled ? TextDisabled : Vector4.Lerp(AccentText, AccentPrimary, hoverT)) with { W = disabled ? 0.55f : 1f };
        }

        // 1. Animated outer neon/pastel bloom halo
        if (!disabled)
            DrawButtonHalo(draw, min, max, rounding, isPrimary, isDanger, hoverT, held, s);

        var bodyMin = min;
        var bodyMax = max;

        // 2. Signature Mac OS 9 outer 1px focus ring + animated breathing pink<->cyan inner rim on Primary buttons
        if (isPrimary)
        {
            uint ringOuter = U32(disabled ? BevelShadow : BorderDark);
            var accentRim = disabled
                ? BevelLight
                : Vector4.Lerp(BreathingNeon(0f, 2.0f), AccentSecondary, hoverT * 0.65f);
            draw.AddRectFilled(min, max, U32(WindowBgSolid), rounding + px);
            draw.AddRect(min, max, ringOuter, rounding + px, ImDrawFlags.None, px);
            draw.AddRect(min + new Vector2(px), max - new Vector2(px), U32(accentRim), rounding, ImDrawFlags.None, px);
            bodyMin = min + new Vector2(px * 2f);
            bodyMax = max - new Vector2(px * 2f);
        }

        // 3. Button surface fill + 3D Platinum bevel
        if (disabled)
        {
            DrawBevelRect(draw, bodyMin, bodyMax, raised: true, fillColor: WindowBgSolid, rounding: rounding, outerOutline: true, scale: s);
        }
        else if (held)
        {
            var pressFill = isDanger ? DangerPressed : isPrimary ? PrimaryPressed : ButtonPressed;
            draw.AddRectFilled(bodyMin, bodyMax, U32(pressFill), rounding);
            draw.AddRect(bodyMin, bodyMax, U32(BorderDark), rounding, ImDrawFlags.None, px);
            DrawBevelRect(draw, bodyMin + new Vector2(px), bodyMax - new Vector2(px), raised: false, fillColor: pressFill, rounding: 0f, outerOutline: false, scale: s);
        }
        else
        {
            Vector4 topCol, botCol;
            if (isDanger)
            {
                topCol = Vector4.Lerp(DangerTop, DangerHoverTop, hoverT);
                botCol = Vector4.Lerp(DangerBottom, DangerHoverBottom, hoverT);
            }
            else if (isPrimary)
            {
                topCol = Vector4.Lerp(PrimaryTop, PrimaryHoverTop, hoverT);
                botCol = Vector4.Lerp(PrimaryBottom, PrimaryHoverBottom, hoverT);
            }
            else
            {
                topCol = Vector4.Lerp(ButtonTop, ButtonHoverTop, hoverT);
                botCol = Vector4.Lerp(ButtonBottom, ButtonHoverBottom, hoverT);
            }

            draw.AddRectFilledMultiColor(bodyMin + new Vector2(px), bodyMax - new Vector2(px), U32(topCol), U32(topCol), U32(botCol), U32(botCol));
            DrawHoverShimmer(draw, bodyMin + new Vector2(px), bodyMax - new Vector2(px), hoverT, isPrimary || isDanger, s);

            draw.AddRect(bodyMin, bodyMax, U32(BorderDark), rounding, ImDrawFlags.None, px);
            var inMin = bodyMin + new Vector2(px);
            var inMax = bodyMax - new Vector2(px);
            uint hiCol = U32(isDanger ? new Vector4(1f, 1f, 1f, 0.55f) : BevelHighlight);
            var idleSh = isDanger ? BorderDark with { W = 0.55f } : isPrimary ? AccentPrimary with { W = 0.45f } : BevelShadow;
            var hoverSh = isDanger ? DangerHoverTop with { W = 0.85f } : AccentSecondary with { W = 0.72f };
            uint shCol = U32(Vector4.Lerp(idleSh, hoverSh, hoverT));

            draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMax.X - px, inMin.Y), hiCol, px);
            draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMin.X, inMax.Y - px), hiCol, px);
            draw.AddLine(new Vector2(inMin.X, inMax.Y - px), new Vector2(inMax.X - px, inMax.Y - px), shCol, px);
            draw.AddLine(new Vector2(inMax.X - px, inMin.Y), new Vector2(inMax.X - px, inMax.Y - px), shCol, px);
        }

        // 4. Clipped expanding click ripples behind caption & icon
        if (!disabled)
            DrawRipples(draw, uid, bodyMin + new Vector2(px), bodyMax - new Vector2(px), s);

        return disabled ? TextDisabled : isDanger ? Vector4.One : TextPrimary;
    }

    internal static Vector4 DrawIconButton(ImDrawListPtr draw, uint uid, Vector2 min, Vector2 max, bool hovered, bool held, bool clicked, bool isClose, float s)
    {
        BeginFrame();
        min = Snap(min);
        max = Snap(max);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);
        float hoverT = DactMotion.Float(uid ^ 0x2222u, hovered ? 1f : 0f, DactMotion.Fast);

        if (clicked)
            TriggerClickFx(uid, ImGui.GetMousePos(), min, max, isClose, s);

        if (held)
        {
            DrawBevelRect(draw, min, max, raised: false, fillColor: ButtonPressed, rounding: rounding, outerOutline: true, scale: s);
        }
        else
        {
            var top = Vector4.Lerp(ButtonTop, isClose ? DangerHoverTop : ButtonHoverTop, hoverT);
            var bot = Vector4.Lerp(ButtonBottom, isClose ? DangerHoverBottom : ButtonHoverBottom, hoverT);
            draw.AddRectFilledMultiColor(min + new Vector2(px), max - new Vector2(px), U32(top), U32(top), U32(bot), U32(bot));
            DrawHoverShimmer(draw, min + new Vector2(px), max - new Vector2(px), hoverT, isClose, s);
            var rim = hoverT > 0.05f
                ? Vector4.Lerp(BorderDark, isClose ? DangerRed : AccentSecondary, hoverT * 0.85f)
                : BorderDark;
            draw.AddRect(min, max, U32(rim), rounding, ImDrawFlags.None, px);
            var inMin = min + new Vector2(px);
            var inMax = max - new Vector2(px);
            draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMax.X - px, inMin.Y), U32(BevelHighlight), px);
            draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMin.X, inMax.Y - px), U32(BevelHighlight), px);
            draw.AddLine(new Vector2(inMin.X, inMax.Y - px), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);
            draw.AddLine(new Vector2(inMax.X - px, inMin.Y), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);
        }
        DrawRipples(draw, uid, min + new Vector2(px), max - new Vector2(px), s);
        return isClose && hoverT > 0.35f ? Vector4.One : Vector4.Lerp(TextSecondary, isClose ? DangerRed : TextPrimary, hoverT);
    }

    // ---- Toggle (Mac OS 9 3D Sliding Switch with Grip Ridges + Sparkle Burst)

    internal static void DrawToggle(ImDrawListPtr draw, Vector2 min, float on, float hover, bool disabled, float s)
    {
        min = Snap(min);
        var size = new Vector2(34f, 20f) * s;
        var max = Snap(min + size);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);
        float alpha = disabled ? 0.45f : 1f;

        if (!disabled && (on > 0.08f || hover > 0.05f))
        {
            var glowCol = hover > 0.25f ? AccentSecondary : AccentPrimary;
            draw.AddRect(min - new Vector2(px), max + new Vector2(px),
                U32(glowCol with { W = 0.28f * MathF.Max(on, hover * 0.85f) }), rounding + px, ImDrawFlags.None, px * 1.4f);
        }

        // 1. Sunken Mac OS 9 recessed trough
        DrawBevelRect(draw, min, max, raised: false, fillColor: SurfaceSunken with { W = alpha }, rounding: rounding, outerOutline: false, scale: s);
        draw.AddRect(min, max, U32((hover > 0.2f ? AccentSecondary : BorderDark) with { W = alpha }), rounding, ImDrawFlags.None, px);

        // 2. Active vaporwave pink -> cyan gradient track fill
        if (on > 0.02f)
        {
            var tMin = min + new Vector2(px * 2f);
            var tMax = max - new Vector2(px * 2f);
            draw.AddRectFilledMultiColor(tMin, tMax,
                U32(AccentPrimary with { W = on * 0.92f * alpha }),
                U32(AccentSecondary with { W = on * 0.92f * alpha }),
                U32(AccentSecondary with { W = on * 0.92f * alpha }),
                U32(AccentPrimary with { W = on * 0.92f * alpha }));
        }

        // 3. Raised 3D Platinum square sliding knob with dual Mac OS 9 grip ridges
        float knobW = MathF.Round(14f * s);
        float knobH = (max.Y - min.Y) - px * 4f;
        float travel = MathF.Max(0f, (max.X - min.X) - px * 4f - knobW);
        var kMin = Snap(new Vector2(min.X + px * 2f + travel * Math.Clamp(on, 0f, 1f), min.Y + px * 2f));
        var kMax = kMin + new Vector2(knobW, knobH);
        DrawBevelRect(draw, kMin, kMax, raised: true, fillColor: (disabled ? WindowBgSolid : ButtonTop) with { W = alpha }, rounding: px, outerOutline: true, scale: s);

        float gripX1 = MathF.Floor(kMin.X + knobW * 0.38f);
        float gripX2 = MathF.Floor(kMin.X + knobW * 0.62f);
        float gripY1 = kMin.Y + MathF.Round(3.5f * s);
        float gripY2 = kMax.Y - MathF.Round(3.5f * s);
        if (gripY2 > gripY1 + 1.5f)
        {
            uint gripCol = U32(BevelShadow with { W = alpha });
            draw.AddLine(new Vector2(gripX1, gripY1), new Vector2(gripX1, gripY2), gripCol, px);
            draw.AddLine(new Vector2(gripX2, gripY1), new Vector2(gripX2, gripY2), gripCol, px);
        }
    }

    // ---- Checkbox (Mac OS 9 Sunken Square + 2-Stroke Animated Magenta Checkmark)

    internal static void DrawCheckbox(ImDrawListPtr draw, Vector2 boxMin, float boxSide, float on, bool hovered, bool disabled, float s)
    {
        boxMin = Snap(boxMin);
        var boxMax = Snap(boxMin + new Vector2(boxSide));
        float px = MathF.Max(1f, MathF.Floor(s));
        float alpha = disabled ? 0.45f : 1f;

        if (!disabled && (on > 0.05f || hovered))
        {
            var halo = hovered ? AccentSecondary : AccentPrimary;
            draw.AddRect(boxMin - new Vector2(px), boxMax + new Vector2(px), U32(halo with { W = hovered ? 0.34f : 0.26f * on }), px * 2f, ImDrawFlags.None, px * 1.4f);
        }

        DrawBevelRect(draw, boxMin, boxMax, raised: false, fillColor: (disabled ? WindowBgSolid : SurfaceSunken) with { W = alpha }, rounding: px, outerOutline: false, scale: s);
        draw.AddRect(boxMin, boxMax, U32((disabled ? BevelShadow : hovered ? AccentSecondary : BorderDark) with { W = alpha }), px, ImDrawFlags.None, px);

        if (on > 0.02f)
        {
            var p1 = boxMin + new Vector2(boxSide * 0.21f, boxSide * 0.52f);
            var p2 = boxMin + new Vector2(boxSide * 0.43f, boxSide * 0.74f);
            var p3 = boxMin + new Vector2(boxSide * 0.80f, boxSide * 0.26f);
            float thick = MathF.Max(2f, 2.2f * s);
            float seg1 = Math.Clamp(on / 0.42f, 0f, 1f);
            float seg2 = Math.Clamp((on - 0.42f) / 0.58f, 0f, 1f);
            var mid1 = Vector2.Lerp(p1, p2, seg1);
            var mid2 = Vector2.Lerp(p2, p3, seg2);

            uint shadow = U32(BorderDark with { W = alpha });
            draw.AddLine(p1 + new Vector2(0f, px), mid1 + new Vector2(0f, px), shadow, thick);
            if (seg2 > 0.01f) draw.AddLine(p2 + new Vector2(0f, px), mid2 + new Vector2(0f, px), shadow, thick);

            uint check = U32(AccentPrimary with { W = alpha });
            draw.AddLine(p1, mid1, check, thick);
            if (seg2 > 0.01f) draw.AddLine(p2, mid2, check, thick);
        }
    }

    // ---- Slider (45° Animated Diagonal Vaporwave Candy Stripes + Leading Glow + 3D Thumb)

    internal static void DrawSlider(ImDrawListPtr draw, Vector2 origin, float trackWidth, float trackHeight, float knobX, bool hovered, bool active, float s)
    {
        float px = MathF.Max(1f, MathF.Floor(s));
        float railH = MathF.Round(10f * s);
        float railTop = MathF.Floor(origin.Y + (trackHeight - railH) * 0.5f);
        var min = new Vector2(MathF.Floor(origin.X), railTop);
        var max = new Vector2(MathF.Floor(origin.X + trackWidth), railTop + railH);

        // 1. Sunken Mac OS 9 recessed track
        DrawBevelRect(draw, min, max, raised: false, fillColor: SurfaceSunken, rounding: px * 2f, outerOutline: false, scale: s);
        draw.AddRect(min, max, U32(hovered || active ? AccentSecondary : BorderDark), px * 2f, ImDrawFlags.None, px);

        // 2. Animated 45° diagonal pink & sky-cyan vaporwave candy stripes up to knobX
        var fillMin = min + new Vector2(px * 2f);
        var fillMax = new Vector2(Math.Clamp(knobX, fillMin.X, max.X - px * 2f), max.Y - px * 2f);
        DrawCandyBar(draw, fillMin, fillMax, s, animated: true);

        // 3. 3D Raised Platinum sliding thumb with grip notch
        float thumbW = MathF.Round((active ? 14f : 12f) * s);
        float thumbH = MathF.Round(18f * s);
        var tMin = Snap(new Vector2(knobX - thumbW * 0.5f, origin.Y + (trackHeight - thumbH) * 0.5f));
        var tMax = tMin + new Vector2(thumbW, thumbH);
        if (hovered || active)
            draw.AddRect(tMin - new Vector2(px), tMax + new Vector2(px), U32((active ? AccentPrimary : AccentSecondary) with { W = 0.45f }), px * 2f, ImDrawFlags.None, px * 1.4f);
        DrawBevelRect(draw, tMin, tMax, raised: !active, fillColor: active ? PrimaryHoverTop : ButtonTop, rounding: px * 2f, outerOutline: true, scale: s);
        float midX = MathF.Floor((tMin.X + tMax.X) * 0.5f);
        draw.AddLine(new Vector2(midX, tMin.Y + 4f * s), new Vector2(midX, tMax.Y - 4f * s), U32(AccentPrimary), px);
    }

    internal static void DrawCandyBar(ImDrawListPtr draw, Vector2 min, Vector2 max, float s, bool animated = true)
    {
        float w = max.X - min.X;
        float h = max.Y - min.Y;
        if (w < 1.5f || h < 1.5f) return;

        float px = MathF.Max(1f, MathF.Floor(s));
        draw.PushClipRect(min, max, true);
        draw.AddRectFilled(min, max, U32(PinkGlow));

        float stripeW = MathF.Max(5f, MathF.Round(8f * s));
        float period = stripeW * 2f;
        float animOffset = animated && !Still ? (float)(Clock * 24.0 * s) % period : 0f;
        uint cyanCol = U32(CyanGlow);
        for (float x = min.X - h - period + animOffset; x < max.X + h; x += period)
        {
            draw.AddQuadFilled(
                new Vector2(x, max.Y),
                new Vector2(x + stripeW, max.Y),
                new Vector2(x + stripeW + h, min.Y),
                new Vector2(x + h, min.Y),
                cyanCol);
        }

        // Bright prismatic leading-edge tip glow
        float glowW = MathF.Min(w, 16f * s);
        draw.AddRectFilledMultiColor(
            new Vector2(max.X - glowW, min.Y), max,
            U32(CyanGlow with { W = 0f }), U32(new Vector4(1f, 1f, 1f, 0.62f)),
            U32(new Vector4(1f, 1f, 1f, 0.62f)), U32(CyanGlow with { W = 0f }));

        // Top gloss + bottom subtle depth
        draw.AddLine(new Vector2(min.X, min.Y), new Vector2(max.X, min.Y), U32(new Vector4(1f, 1f, 1f, 0.60f)), px);
        draw.AddLine(new Vector2(min.X, max.Y - px), new Vector2(max.X, max.Y - px), U32(BorderDark with { W = 0.25f }), px);
        draw.PopClipRect();
    }

    // ---- Cards, Panels, Dividers, Pills, Selects, Segmented, Tabs, Scrollbars

    internal static void DrawCardShadow(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
    {
        float off = MathF.Max(2f, MathF.Round(2f * s));
        draw.AddRectFilled(min + new Vector2(off), max + new Vector2(off), U32(DropShadow), MathF.Round(2f * s));
    }

    internal static void DrawCardOverlay(ImDrawListPtr draw, Vector2 min, Vector2 max, bool titled, float s)
    {
        min = Snap(min);
        max = Snap(max);
        float px = MathF.Max(1f, MathF.Floor(s));
        float r = MathF.Round(2f * s);

        // Crisp 3D Platinum inner highlight/shadow bevel around the card perimeter
        var inMin = min + new Vector2(px);
        var inMax = max - new Vector2(px);
        draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMax.X - px, inMin.Y), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMin.X, inMax.Y - px), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(inMin.X, inMax.Y - px), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);
        draw.AddLine(new Vector2(inMax.X - px, inMin.Y), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);

        // Signature top 2px sakura -> cyan vaporwave header strip on titled cards
        if (titled)
        {
            float stripH = MathF.Max(2f, MathF.Round(2.5f * s));
            draw.AddRectFilledMultiColor(
                new Vector2(min.X + px, min.Y + px),
                new Vector2(max.X - px, min.Y + px + stripH),
                U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        }

        draw.AddRect(min, max, U32(BorderDark), r, ImDrawFlags.None, px);
    }

    internal static void DrawDivider(ImDrawListPtr draw, Vector2 min, float width, float s)
    {
        float px = MathF.Max(1f, MathF.Floor(s));
        min = Snap(min);
        draw.AddLine(min, new Vector2(min.X + width, min.Y), U32(BevelShadow), px);
        draw.AddLine(new Vector2(min.X, min.Y + px), new Vector2(min.X + width, min.Y + px), U32(BevelHighlight), px);
    }

    internal static void DrawPill(ImDrawListPtr draw, Vector2 min, Vector2 size, string label, PillTone tone, bool dot, float s)
    {
        min = Snap(min);
        var max = Snap(min + size);
        float px = MathF.Max(1f, MathF.Floor(s));
        float r = MathF.Round(2f * s);

        var (bg, led, ink) = tone switch
        {
            PillTone.Ok => (BadgeCyanBg, AccentSecondary, CyanText),
            PillTone.Warn => (BadgeCreamBg, CreamInk, CreamInk),
            PillTone.Error => (BadgeDangerBg, DangerRed, DangerRed),
            _ => (BadgeLavenderBg, BevelDarkShadow, TextSecondary),
        };

        // Crisp Mac OS 9 pixel status nameplate
        draw.AddRectFilled(min, max, U32(bg), r);
        draw.AddLine(new Vector2(min.X + px, min.Y + px), new Vector2(max.X - px, min.Y + px), U32(BevelHighlight with { W = 0.80f }), px);
        draw.AddLine(new Vector2(min.X + px, max.Y - px * 2f), new Vector2(max.X - px, max.Y - px * 2f), U32(BevelDarkShadow with { W = 0.25f }), px);
        draw.AddRect(min, max, U32(BorderDark), r, ImDrawFlags.None, px);

        float x = min.X + 8f * s;
        if (dot)
        {
            float ledSide = MathF.Max(4f, MathF.Round(4.5f * s));
            var ledMin = Snap(new Vector2(x, min.Y + (size.Y - ledSide) * 0.5f));
            draw.AddRectFilled(ledMin, ledMin + new Vector2(ledSide), U32(led));
            draw.AddRect(ledMin, ledMin + new Vector2(ledSide), U32(BorderDark), 0f, ImDrawFlags.None, px);
            x += ledSide + 6f * s;
        }
        DactUi.DrawText(draw, new Vector2(x, min.Y), size.Y, label, ink, DactFonts.Small);
    }

    internal static void DrawSelectBox(ImDrawListPtr draw, Vector2 min, Vector2 max, string preview, float hover, bool open, bool disabled, float s)
    {
        min = Snap(min);
        max = Snap(max);
        float px = MathF.Max(1f, MathF.Floor(s));
        float r = MathF.Round(2f * s);
        float capW = MathF.Round(24f * s);
        float h = max.Y - min.Y;
        float warm = disabled ? 0f : Math.Max(hover, open ? 1f : 0f);

        var top = disabled ? WindowBgSolid : Vector4.Lerp(ButtonTop, ButtonHoverTop, warm);
        var bot = disabled ? WindowBgSolid : Vector4.Lerp(ButtonBottom, ButtonHoverBottom, warm);
        draw.AddRectFilledMultiColor(min + new Vector2(px), max - new Vector2(px), U32(top), U32(top), U32(bot), U32(bot));
        if (!disabled)
            DrawHoverShimmer(draw, min + new Vector2(px), new Vector2(max.X - capW, max.Y - px), warm, isPrimary: false, s);

        // Right-side classic Mac OS 9 bevelled pink/cyan dropdown cap
        var capMin = new Vector2(max.X - capW, min.Y + px);
        var capMax = max - new Vector2(px);
        var capTop = Vector4.Lerp(BadgeMagentaBg, PinkGlow with { W = 0.55f }, warm);
        var capBot = Vector4.Lerp(BadgeCyanBg, CyanGlow with { W = 0.55f }, warm);
        draw.AddRectFilledMultiColor(capMin, capMax, U32(capTop), U32(capTop), U32(capBot), U32(capBot));
        draw.AddLine(new Vector2(capMin.X, min.Y + px), new Vector2(capMin.X, max.Y - px), U32(BevelShadow), px);
        draw.AddLine(new Vector2(capMin.X + px, min.Y + px), new Vector2(capMin.X + px, max.Y - px), U32(BevelHighlight), px);

        // Outer rim + inner Platinum bevel
        draw.AddRect(min, max, U32(open ? AccentPrimary : warm > 0.1f ? Vector4.Lerp(BorderDark, AccentSecondary, warm * 0.7f) : BorderDark), r, ImDrawFlags.None, px);
        var inMin = min + new Vector2(px);
        var inMax = max - new Vector2(px);
        draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMax.X - px, inMin.Y), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(inMin.X, inMin.Y), new Vector2(inMin.X, inMax.Y - px), U32(BevelHighlight), px);
        draw.AddLine(new Vector2(inMin.X, inMax.Y - px), new Vector2(inMax.X - px, inMax.Y - px), U32(BevelShadow), px);

        DactUi.DrawText(draw, min + new Vector2(10f * s, 0), h, preview, disabled ? TextDisabled : TextPrimary);
        DactIcons.Draw(draw, open ? "chevronUp" : "chevronDown",
            new Vector2(max.X - capW + (capW - 12f * s) * 0.5f, min.Y + (h - 12f * s) * 0.5f),
            12f * s, disabled ? TextDisabled : open ? AccentText : TextPrimary);
    }

    internal static void DrawSegmented(ImDrawListPtr draw, uint id, Vector2 min, Vector2 size, float[] lefts, float[] widths, int active, float s)
    {
        min = Snap(min);
        var max = Snap(min + size);
        float px = MathF.Max(1f, MathF.Floor(s));
        float r = MathF.Round(2f * s);
        DrawBevelRect(draw, min, max, raised: false, fillColor: SidebarBg, rounding: r, outerOutline: false, scale: s);
        draw.AddRect(min, max, U32(BorderDark), r, ImDrawFlags.None, px);

        var idx = Math.Clamp(active, 0, lefts.Length - 1);
        var slide = DactMotion.Point(id, new Vector2(lefts[idx], widths[idx]), DactMotion.Normal);
        var segMin = Snap(new Vector2(min.X + slide.X, min.Y + 2.5f * s));
        var segMax = Snap(new Vector2(min.X + slide.X + slide.Y, max.Y - 2.5f * s));
        DrawBevelRect(draw, segMin, segMax, raised: true, fillColor: SurfaceSunken, rounding: px * 2f, outerOutline: true, scale: s);

        // Top 2px breathing pink <-> cyan vaporwave bar on active segment
        var barL = BreathingNeon(0f, 1.4f);
        var barR = BreathingNeon(MathF.PI, 1.4f);
        draw.AddRectFilledMultiColor(
            segMin + new Vector2(px),
            new Vector2(segMax.X - px, segMin.Y + px * 2.5f),
            U32(barL), U32(barR), U32(barR), U32(barL));
    }

    internal static void DrawScrollbar()
    {
        var window = ImGuiP.GetCurrentWindow();
        if (!window.ScrollbarY) return;
        var bar = ImGuiP.GetWindowScrollbarRect(window, ImGuiAxis.Y);
        var margin = Math.Clamp(MathF.Floor((bar.Max.X - bar.Min.X - 2f) * 0.5f), 0f, 2f);
        var length = bar.Max.Y - bar.Min.Y - margin * 2f;
        var visible = window.InnerRect.Max.Y - window.InnerRect.Min.Y;
        var content = window.ContentSize.Y + window.WindowPadding.Y * 2f;
        if (length <= 0f || content <= visible) return;

        var grab = Math.Clamp(length * visible / content, Math.Min(length, ImGui.GetStyle().GrabMinSize), length);
        var top = bar.Min.Y + margin + Math.Clamp(window.Scroll.Y / Math.Max(1f, content - visible), 0f, 1f) * (length - grab);
        var s = Math.Max(0.75f, ImGui.GetFontSize() / 17f);
        float px = MathF.Max(1f, MathF.Floor(s));
        var draw = ImGui.GetWindowDrawList();

        draw.PushClipRect(bar.Min, bar.Max, false);
        // Sunken Platinum scrollbar track
        var trackMin = Snap(new Vector2(bar.Min.X, bar.Min.Y + margin));
        var trackMax = Snap(new Vector2(bar.Max.X, bar.Max.Y - margin));
        draw.AddRectFilled(trackMin, trackMax, U32(SidebarBg), px);
        draw.AddRect(trackMin, trackMax, U32(BevelShadow), px, ImDrawFlags.None, px);

        // Raised 3D Platinum thumb with pink/cyan center grip lines
        var thumbMin = Snap(new Vector2(bar.Min.X + px, top));
        var thumbMax = Snap(new Vector2(bar.Max.X - px, top + grab));
        bool hovered = ImGui.IsMouseHoveringRect(thumbMin, thumbMax);
        DrawBevelRect(draw, thumbMin, thumbMax, raised: true, fillColor: hovered ? ButtonHoverTop : ButtonTop, rounding: px, outerOutline: true, scale: s);
        if (grab > 16f * s)
        {
            float midY = MathF.Floor((thumbMin.Y + thumbMax.Y) * 0.5f);
            uint gripCol = U32(hovered ? AccentPrimary : BevelDarkShadow);
            for (int k = -1; k <= 1; k++)
            {
                float gy = midY + k * MathF.Round(3f * s);
                draw.AddLine(new Vector2(thumbMin.X + 2f * px, gy), new Vector2(thumbMax.X - 2f * px, gy), gripCol, px);
            }
        }
        draw.PopClipRect();
    }

    // ---- Meter Template Preview Bars (Candy-Striped Vaporwave Bars)

    internal static void DrawMeterPreviewBar(ImDrawListPtr draw, Vector2 min, Vector2 max, int tier, float s)
    {
        if (tier == 0)
        {
            DrawCandyBar(draw, min, max, s, animated: true);
            draw.AddRect(min, max, U32(BorderDark with { W = 0.65f }), 1f, ImDrawFlags.None, 1f);
            return;
        }
        var col = tier switch
        {
            1 => PinkGlow,
            2 => CyanGlow,
            3 => Rgb(0x4AF0AA),
            4 => Rgb(0x8CF5C8),
            _ => BevelShadow,
        };
        draw.AddRectFilled(min, max, U32(col), 1f);
        draw.AddRect(min, max, U32(BorderDark with { W = 0.45f }), 1f, ImDrawFlags.None, 1f);
    }

    // ---- Bespoke Live Animated Skin Thumbnail (for SkinSettingsPanel Tiles & Detail Preview)

    internal static void DrawThumbnail(ImDrawListPtr draw, Vector2 min, Vector2 size)
    {
        BeginFrame();
        var max = min + size;
        float w = size.X;
        float h = size.Y;
        float s = MathF.Max(0.45f, h / 110f);
        float px = MathF.Max(1f, MathF.Floor(s));
        float titleH = MathF.Max(10f, h * 0.19f);
        float sidebarW = w * 0.25f;
        float pad = w * 0.042f;
        float time = (float)Clock;

        // 1. Pearlescent lavender canvas + pastel dream wash
        draw.AddRectFilled(min, max, U32(WindowBgSolid), px * 2f);
        draw.AddRectFilledMultiColor(min, max,
            U32(new Vector4(1f, 1f, 1f, 0.25f)),
            U32(PinkGlow with { W = 0.18f }),
            U32(CyanGlow with { W = 0.22f }),
            U32(new Vector4(1f, 1f, 1f, 0.08f)));

        // Mini perspective horizon grid along bottom 32%
        float horY = max.Y - h * 0.30f;
        float midX = min.X + sidebarW + (w - sidebarW) * 0.5f;
        draw.AddLine(new Vector2(min.X + sidebarW, horY), new Vector2(max.X, horY), U32(AccentPrimary with { W = 0.42f }), px);
        for (int i = -3; i <= 3; i++)
        {
            float bx = midX + i * (w * 0.15f);
            float tx = midX + i * (w * 0.06f);
            draw.AddLine(new Vector2(tx, horY), new Vector2(bx, max.Y), U32(Rgb(0xBD6CE8, 0.25f)), px);
        }
        float scroll = Still ? 0.3f : (time * 0.35f) % 1f;
        for (int i = 0; i < 3; i++)
        {
            float lin = (i + scroll) / 3f;
            float y = horY + lin * lin * (max.Y - horY);
            draw.AddLine(new Vector2(min.X + sidebarW, y), new Vector2(max.X, y), U32(Vector4.Lerp(AccentPrimary, AccentSecondary, lin) with { W = 0.32f }), px);
        }

        // 2. Signature Mac OS 9 pink -> cyan pinstripe title bar
        var barMax = new Vector2(max.X, min.Y + titleH);
        draw.AddRectFilledMultiColor(min, barMax, U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        int stripes = h > 80f ? 4 : 2;
        for (int i = 0; i < stripes; i++)
        {
            float sy = min.Y + titleH * (0.24f + i * (0.56f / Math.Max(1, stripes - 1)));
            draw.AddLine(new Vector2(min.X + pad, sy), new Vector2(max.X - pad, sy), U32((i & 1) == 0 ? PinstripeLight : PinstripeDark), 1f);
        }
        draw.AddLine(new Vector2(min.X, barMax.Y), new Vector2(max.X, barMax.Y), U32(BorderDark), px);
        // Mini pixel logo & title plate
        var plateMin = new Vector2(min.X + pad * 0.8f, min.Y + titleH * 0.16f);
        var plateMax = new Vector2(min.X + w * 0.34f, min.Y + titleH * 0.84f);
        draw.AddRectFilled(plateMin, plateMax, U32(TitlePlate), 1f);
        float iconSz = MathF.Max(6f, titleH * 0.56f);
        if (logoReady && h > 70f)
            draw.AddImage(logoTex, new Vector2(plateMin.X + 2f, min.Y + (titleH - iconSz) * 0.5f),
                new Vector2(plateMin.X + 2f + iconSz, min.Y + (titleH + iconSz) * 0.5f), Vector2.Zero, Vector2.One, U32(Vector4.One));
        else
            draw.AddRectFilled(new Vector2(plateMin.X + 2f, min.Y + titleH * 0.30f),
                new Vector2(plateMin.X + 2f + titleH * 0.40f, min.Y + titleH * 0.70f), U32(AccentPrimary));
        draw.AddRectFilled(new Vector2(plateMin.X + iconSz + 4f, min.Y + titleH * 0.38f),
            new Vector2(plateMax.X - 3f, min.Y + titleH * 0.62f), U32(TextPrimary with { W = 0.78f }), 1f);

        // 3. Lavender Platinum sidebar with breathing neon active bar
        var sbMin = new Vector2(min.X, barMax.Y + px);
        var sbMax = new Vector2(min.X + sidebarW, max.Y);
        draw.AddRectFilled(sbMin, sbMax, U32(SidebarBg));
        draw.AddLine(new Vector2(sbMax.X, sbMin.Y), new Vector2(sbMax.X, sbMax.Y), U32(BorderDark), px);

        float itemH = h * 0.115f;
        for (int i = 0; i < 3; i++)
        {
            float top = barMax.Y + h * (0.07f + i * 0.145f);
            var iMin = new Vector2(min.X + pad * 0.55f, top);
            var iMax = new Vector2(min.X + sidebarW - pad * 0.55f, top + itemH);
            if (i == 0)
            {
                draw.AddRectFilled(iMin, iMax, U32(HeroCardBg), 1f);
                draw.AddRect(iMin, iMax, U32(BorderDark), 1f);
                draw.AddRectFilledMultiColor(iMin + new Vector2(1f), new Vector2(iMin.X + MathF.Max(2f, w * 0.015f), iMax.Y - 1f),
                    U32(AccentPrimary), U32(AccentPrimary), U32(AccentSecondary), U32(AccentSecondary));
            }
            draw.AddRectFilled(
                new Vector2(iMin.X + sidebarW * 0.18f, top + itemH * 0.36f),
                new Vector2(iMin.X + sidebarW * (i == 0 ? 0.72f : 0.62f), top + itemH * 0.64f),
                U32(i == 0 ? AccentText : TextSecondary with { W = 0.65f }), 1f);
        }

        // 4. 3D Platinum card with vaporwave top strip + mini diagonal candy bar
        var cardMin = new Vector2(min.X + sidebarW + pad, barMax.Y + pad);
        var cardMax = cardMin + new Vector2(w - sidebarW - pad * 2f, h * 0.39f);
        draw.AddRectFilled(cardMin + new Vector2(px * 1.5f), cardMax + new Vector2(px * 1.5f), U32(DropShadow), 1f);
        draw.AddRectFilled(cardMin, cardMax, U32(SurfaceSunken), 1f);
        draw.AddRectFilledMultiColor(cardMin + new Vector2(1f), new Vector2(cardMax.X - 1f, cardMin.Y + MathF.Max(2f, h * 0.025f)),
            U32(TitleGradLeft), U32(TitleGradRight), U32(TitleGradRight), U32(TitleGradLeft));
        draw.AddRect(cardMin, cardMax, U32(BorderDark), 1f);

        float cardW = cardMax.X - cardMin.X;
        float cardH = cardMax.Y - cardMin.Y;
        // Row 1: candy-striped progress bar
        var bar1Min = new Vector2(cardMin.X + cardW * 0.08f, cardMin.Y + cardH * 0.24f);
        var bar1Max = new Vector2(cardMin.X + cardW * 0.84f, cardMin.Y + cardH * 0.42f);
        DrawCandyBar(draw, bar1Min, bar1Max, s, animated: true);
        draw.AddRect(bar1Min, bar1Max, U32(BorderDark with { W = 0.7f }), 1f);
        // Rows 2-3: crisp lavender-ink text lines with square pixel LEDs
        for (int r = 0; r < 2; r++)
        {
            float ry = cardMin.Y + cardH * (0.57f + r * 0.22f);
            float dotSz = MathF.Max(2f, cardH * 0.11f);
            draw.AddRectFilled(new Vector2(cardMin.X + cardW * 0.08f, ry), new Vector2(cardMin.X + cardW * 0.08f + dotSz, ry + dotSz),
                U32(r == 0 ? AccentPrimary : AccentSecondary));
            draw.AddRectFilled(new Vector2(cardMin.X + cardW * 0.17f, ry), new Vector2(cardMin.X + cardW * (r == 0 ? 0.68f : 0.50f), ry + dotSz),
                U32(TextSecondary with { W = 0.65f }), 1f);
        }

        // 5. Classic Mac OS 9 Primary Button (with signature focus ring) + Cyan Badge beside it
        var btnMin = new Vector2(cardMin.X, cardMax.Y + pad * 0.9f);
        var btnMax = btnMin + new Vector2(cardW * 0.44f, h * 0.15f);
        draw.AddRect(btnMin - new Vector2(px), btnMax + new Vector2(px), U32(BorderDark), 1f);
        draw.AddRectFilledMultiColor(btnMin, btnMax, U32(PrimaryTop), U32(PrimaryTop), U32(PrimaryBottom), U32(PrimaryBottom));
        draw.AddRect(btnMin, btnMax, U32(AccentPrimary), 1f);
        draw.AddRectFilled(
            new Vector2(btnMin.X + (btnMax.X - btnMin.X) * 0.24f, btnMin.Y + (btnMax.Y - btnMin.Y) * 0.38f),
            new Vector2(btnMax.X - (btnMax.X - btnMin.X) * 0.24f, btnMin.Y + (btnMax.Y - btnMin.Y) * 0.62f),
            U32(TextPrimary with { W = 0.85f }), 1f);

        // Mini pixel sparkle in the upper-right sky
        DrawCrispPlusStar(draw, new Vector2(max.X - pad * 1.4f, barMax.Y + pad * 0.55f), MathF.Max(2f, h * 0.03f), AccentPrimary, 0.9f, 1f);

        // Outer Mac OS 9 crisp border + highlight bevel
        draw.AddRect(min, max, U32(BorderDark), px * 2f, ImDrawFlags.None, px);
    }
}
