using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// Zero-allocation ImDrawList visual effects engine for the Mac OS 9 Platinum × Vaporwave skin (<c>千禧粉梦</c>).
/// Drives breathing sakura-cyan window auras, exterior floating pixel charms, dreamcore sky wash,
/// retro sliced pastel sunset sun, animated perspective horizon grid, twinkling 4-point starfield,
/// rising pearl micro-bubbles, titlebar prism sweeps, button hover halos &amp; diagonal shimmers,
/// expanding click ripples, foreground pixel star bursts, and subtle cursor fairy-dust glints.
/// Respects <see cref="VaporMacSkin.Still"/> (combat pause &amp; <see cref="DactMotion.Disabled"/>).
/// </summary>
internal static partial class VaporMacSkin
{
    private struct ClickRipple
    {
        public uint WidgetId;
        public Vector2 Origin;
        public float Age;
        public float Duration;
        public float MaxRadius;
        public Vector4 Color;
        public bool Active;
    }

    private struct PixelSpark
    {
        public Vector2 Pos;
        public Vector2 Vel;
        public float Age;
        public float Duration;
        public float Size;
        public Vector4 Color;
        public bool Diamond;
        public bool Active;
    }

    private const int MaxRipples = 18;
    private const int MaxSparks = 96;

    private static readonly ClickRipple[] Ripples = new ClickRipple[MaxRipples];
    private static readonly PixelSpark[] Sparks = new PixelSpark[MaxSparks];

    private static int rippleCursor;
    private static int sparkCursor;
    private static uint rngState = 0x5EED924Du;
    private static Vector2 lastCursorPos;
    private static float cursorDustAccum;
    private static bool hasCursorPos;

    private static int overlayDrawnFrame = -1;

    private static float NextUnitFloat()
    {
        uint x = rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        rngState = x;
        return (x & 0x00FFFFFFu) / 16777216f;
    }

    private static float Phase(double radians) => (float)(radians % Math.Tau);

    /// <summary>Smooth oscillating vaporwave magenta ↔ mint cyan color.</summary>
    internal static Vector4 BreathingNeon(float phaseOffset = 0f, float speed = 1.6f)
    {
        float t = 0.5f + 0.5f * MathF.Sin(Phase(Clock * speed + phaseOffset));
        return Vector4.Lerp(AccentPrimary, AccentSecondary, t);
    }

    private static void StepEffects(float dt)
    {
        if (Still)
            return;

        for (int i = 0; i < MaxRipples; i++)
        {
            if (!Ripples[i].Active) continue;
            Ripples[i].Age += dt;
            if (Ripples[i].Age >= Ripples[i].Duration)
                Ripples[i].Active = false;
        }

        float drag = MathF.Exp(-4.6f * dt);
        for (int i = 0; i < MaxSparks; i++)
        {
            if (!Sparks[i].Active) continue;
            Sparks[i].Age += dt;
            if (Sparks[i].Age >= Sparks[i].Duration)
            {
                Sparks[i].Active = false;
                continue;
            }
            Sparks[i].Pos += Sparks[i].Vel * dt;
            Sparks[i].Vel *= drag;
        }
    }

    /// <summary>
    /// Emits subtle pastel prism micro-glints when moving the mouse rapidly across the Control Center window.
    /// Zero visual noise when stationary or paused in combat.
    /// </summary>
    internal static void SampleCursorTrail(Vector2 winMin, Vector2 winMax, float s)
    {
        if (Still) return;
        var mouse = ImGui.GetIO().MousePos;
        if (!hasCursorPos)
        {
            lastCursorPos = mouse;
            hasCursorPos = true;
            return;
        }

        bool inside = mouse.X >= winMin.X && mouse.X <= winMax.X && mouse.Y >= winMin.Y && mouse.Y <= winMax.Y;
        float dist = Vector2.Distance(mouse, lastCursorPos);
        lastCursorPos = mouse;
        if (!inside || dist < 1.5f || dist > 180f)
            return;

        cursorDustAccum += dist;
        float threshold = 26f * s;
        if (cursorDustAccum < threshold)
            return;
        cursorDustAccum = 0f;

        var color = (sparkCursor % 3) switch
        {
            0 => PinkGlow,
            1 => CyanGlow,
            _ => Cream,
        };
        float angle = NextUnitFloat() * MathF.Tau;
        float speed = (10f + NextUnitFloat() * 14f) * s;
        Sparks[sparkCursor] = new PixelSpark
        {
            Pos = mouse + new Vector2((NextUnitFloat() - 0.5f) * 6f * s, (NextUnitFloat() - 0.5f) * 6f * s),
            Vel = new Vector2(MathF.Cos(angle) * speed, MathF.Sin(angle) * speed - 12f * s),
            Age = 0f,
            Duration = 0.34f + NextUnitFloat() * 0.14f,
            Size = (1.8f + NextUnitFloat() * 1.1f) * s,
            Color = color,
            Diamond = (sparkCursor & 1) == 0,
            Active = true,
        };
        sparkCursor = (sparkCursor + 1) % MaxSparks;
    }

    // ---- Window Exterior Aura & Floating Pixel Charms

    /// <summary>
    /// Paints the 2-layer luminous pastel sakura-pink ↔ sky-cyan iridescent pearl halo and
    /// crisp 2px Mac OS 9 hard drop shadow strictly outside the window edges.
    /// </summary>
    internal static void DrawWindowExterior(ImDrawListPtr draw, Vector2 winMin, Vector2 winMax, float s, bool withCharms)
    {
        var viewport = ImGui.GetWindowViewport();
        draw.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
        float px = MathF.Max(1f, MathF.Floor(s));
        float rounding = MathF.Round(2f * s);
        float pulse = Still ? 0.92f : 0.84f + 0.16f * MathF.Sin(Phase(Clock * 1.8));

        // 1. 3-layer breathing pastel iridescent pearl halo
        var outer1 = BreathingNeon(0f, 1.15f);
        var outer2 = BreathingNeon(MathF.PI, 1.15f);
        var outer3 = Rgb(0xE8B8FF);
        float pad1 = 1.8f * s;
        float pad2 = 3.8f * s;
        float pad3 = 6.0f * s;
        draw.AddRect(winMin - new Vector2(pad1), winMax + new Vector2(pad1), U32(outer1 with { W = 0.34f * pulse }), rounding + pad1 * 0.5f, ImDrawFlags.None, px * 1.6f);
        draw.AddRect(winMin - new Vector2(pad2), winMax + new Vector2(pad2), U32(outer2 with { W = 0.20f * pulse }), rounding + pad2 * 0.5f, ImDrawFlags.None, px * 1.4f);
        draw.AddRect(winMin - new Vector2(pad3), winMax + new Vector2(pad3), U32(outer3 with { W = 0.10f * pulse }), rounding + pad3 * 0.5f, ImDrawFlags.None, px * 1.2f);

        // 2. Crisp 2px hard Mac OS 9 bottom-right drop shadow strictly outside the window body
        float off = MathF.Max(2f, MathF.Round(2.5f * s));
        uint shadowCol = U32(DropShadow);
        draw.AddRectFilled(new Vector2(winMin.X + off, winMax.Y), new Vector2(winMax.X + off, winMax.Y + off), shadowCol);
        draw.AddRectFilled(new Vector2(winMax.X, winMin.Y + off), new Vector2(winMax.X + off, winMax.Y), shadowCol);

        // 3. Exterior floating pixel charms around the main Control Center corners (like KnitSkin.DrawHangings)
        if (withCharms)
            DrawExteriorCharms(draw, winMin, winMax, s);

        draw.PopClipRect();
    }

    private static void DrawExteriorCharms(ImDrawListPtr draw, Vector2 winMin, Vector2 winMax, float s)
    {
        float time = (float)Clock;
        float px = MathF.Max(1f, MathF.Floor(s));

        // Top-right floating cream-gold 4-point pixel star + orbiting sakura micro-sparkle
        float bob1 = Still ? 0f : MathF.Sin(Phase(time * 1.7)) * 3.5f * s;
        var starCenter = new Vector2(winMax.X + 10f * s, winMin.Y + 12f * s + bob1);
        DrawFramedPixelStar(draw, starCenter, 6.5f * s, Cream, PinkGlow, px);

        float bob2 = Still ? 0f : MathF.Cos(Phase(time * 2.1 + 1.1)) * 2.8f * s;
        var mini1 = new Vector2(winMax.X + 18f * s, winMin.Y + 30f * s + bob2);
        DrawCrispPlusStar(draw, mini1, 3.2f * s, AccentSecondary, 0.90f, px);

        // Top-left delicate floating sakura pixel heart charm peeking above the corner
        float bob3 = Still ? 0f : MathF.Sin(Phase(time * 1.45 + 2.3)) * 2.6f * s;
        var heartMin = new Vector2(winMin.X - 15f * s, winMin.Y + 10f * s + bob3);
        VaporMacIcons.Draw(draw, "heart", heartMin, 12f * s, Vector4.One);

        // Bottom-left floating pastel crystal diamond & cyan twinkle
        float bob4 = Still ? 0f : MathF.Sin(Phase(time * 1.6 + 0.7)) * 3.2f * s;
        var gemCenter = new Vector2(winMin.X - 11f * s, winMax.Y - 22f * s + bob4);
        DrawFramedPixelStar(draw, gemCenter, 5.2f * s, CyanGlow, AccentPrimary, px);

        // Bottom-right drifting sakura star beside the shadow corner
        float bob5 = Still ? 0f : MathF.Cos(Phase(time * 1.85 + 3.0)) * 2.6f * s;
        var brStar = new Vector2(winMax.X + 12f * s, winMax.Y - 18f * s + bob5);
        DrawCrispPlusStar(draw, brStar, 3.6f * s, AccentPrimary, 0.88f, px);
    }

    private static void DrawFramedPixelStar(ImDrawListPtr draw, Vector2 center, float radius, Vector4 coreColor, Vector4 haloColor, float px)
    {
        float pulse = Still ? 0.95f : 0.78f + 0.22f * MathF.Sin(Phase(Clock * 2.8 + center.X * 0.03f));
        var c = Snap(center);
        // Soft pastel glow disc behind the pixel star
        draw.AddCircleFilled(c, radius * 1.35f, U32(haloColor with { W = 0.22f * pulse }), 16);
        // Dark plum pixel outline arms
        uint rim = U32(BorderDark);
        uint fill = U32(coreColor);
        uint white = U32(Vector4.One);
        float r = MathF.Round(radius);
        float w = MathF.Max(px * 2f, MathF.Round(radius * 0.42f));

        draw.AddRectFilled(new Vector2(c.X - r - px, c.Y - px), new Vector2(c.X + r + px, c.Y + px * 2f), rim);
        draw.AddRectFilled(new Vector2(c.X - px, c.Y - r - px), new Vector2(c.X + px * 2f, c.Y + r + px), rim);
        draw.AddRectFilled(new Vector2(c.X - w - px, c.Y - w - px), new Vector2(c.X + w + px, c.Y + w + px), rim);

        draw.AddRectFilled(new Vector2(c.X - r, c.Y), new Vector2(c.X + r, c.Y + px), fill);
        draw.AddRectFilled(new Vector2(c.X, c.Y - r), new Vector2(c.X + px, c.Y + r), fill);
        draw.AddRectFilled(new Vector2(c.X - w, c.Y - w), new Vector2(c.X + w, c.Y + w), fill);
        draw.AddRectFilled(new Vector2(c.X - px, c.Y - px), new Vector2(c.X + px * 2f, c.Y + px * 2f), white);
    }

    private static void DrawCrispPlusStar(ImDrawListPtr draw, Vector2 center, float arm, Vector4 color, float alpha, float px)
    {
        var c = Snap(center);
        uint col = U32(color with { W = alpha });
        uint white = U32(new Vector4(1f, 1f, 1f, Math.Clamp(alpha + 0.15f, 0f, 1f)));
        draw.AddLine(new Vector2(c.X - arm, c.Y), new Vector2(c.X + arm, c.Y), col, px * 1.3f);
        draw.AddLine(new Vector2(c.X, c.Y - arm), new Vector2(c.X, c.Y + arm), col, px * 1.3f);
        draw.AddRectFilled(c - new Vector2(px * 0.5f), c + new Vector2(px), white);
    }

    // ---- Window Interior Dreamcore Atmosphere (Pearl Sheen, Starfield, Pastel Sun, Perspective Grid)

    internal static void DrawWindowAtmosphere(ImDrawListPtr draw, Vector2 winMin, Vector2 winMax, float s, float headerOffset)
    {
        float w = winMax.X - winMin.X;
        float h = winMax.Y - winMin.Y;
        if (w < 48f || h < 48f)
            return;

        float time = (float)Clock;
        float px = MathF.Max(1f, MathF.Floor(s));
        draw.PushClipRect(winMin + new Vector2(px * 2f), winMax - new Vector2(px * 2f), true);

        // 1. Breathing iridescent pearl dreamcore wash
        float phase = 0.5f + 0.5f * MathF.Sin(Phase(time * 0.65));
        var tlCol = Vector4.Lerp(new Vector4(1f, 1f, 1f, 0.28f), PinkGlow with { W = 0.18f }, phase);
        var trCol = Vector4.Lerp(PinkGlow with { W = 0.18f }, CyanGlow with { W = 0.20f }, phase);
        var brCol = Vector4.Lerp(CyanGlow with { W = 0.22f }, Rgb(0xE8B8FF, 0.20f), phase);
        var blCol = Vector4.Lerp(new Vector4(1f, 1f, 1f, 0.10f), CyanGlow with { W = 0.14f }, phase);
        draw.AddRectFilledMultiColor(winMin, winMax, U32(tlCol), U32(trCol), U32(brCol), U32(blCol));

        // 2. Delicate rising translucent pearl micro-bubbles & pastel pixel diamonds
        DrawPastelRisingMotes(draw, winMin, w, h * 0.66f, time, headerOffset, s);

        // 3. Twinkling 4-point pastel pixel starfield
        DrawStarfield(draw, winMin, w, h * 0.58f, time, headerOffset, s);

        // 4. Retro sliced pastel Vaporwave Sun + animated perspective dream horizon grid along lower 36%
        DrawPastelHorizonGrid(draw, winMin, winMax, time, s);

        draw.PopClipRect();
    }

    private static void DrawPastelRisingMotes(ImDrawListPtr draw, Vector2 winMin, float w, float skyH, float time, float headerOffset, float s)
    {
        float topOffset = headerOffset + 8f * s;
        float usableH = MathF.Max(20f, skyH - topOffset);
        float px = MathF.Max(1f, MathF.Floor(s));

        const int count = 11;
        for (int i = 0; i < count; i++)
        {
            float baseX = (i * 0.75487766f + 0.14f) % 1f;
            float driftX = MathF.Sin(Phase(time * (0.65 + (i % 3) * 0.24) + i * 1.7)) * (6f * s);
            float speed = 0.028f + (i % 4) * 0.011f;
            float fy = 1f - ((i * 0.431f + time * speed) % 1f);
            float edgeFade = MathF.Sin(fy * MathF.PI);
            float alpha = (0.22f + 0.28f * edgeFade);
            float side = MathF.Max(2f, MathF.Round(((i % 3) == 0 ? 3.5f : 2.2f) * s));

            var pos = Snap(new Vector2(
                winMin.X + 14f * s + baseX * MathF.Max(12f, w - 28f * s) + driftX,
                winMin.Y + topOffset + fy * usableH));

            var fillTint = (i % 3) switch
            {
                0 => Rgb(0xFF9AD9),
                1 => Rgb(0x7EE9FF),
                _ => Rgb(0xFFFFFF),
            };
            draw.AddRectFilled(pos, pos + new Vector2(side), U32(fillTint with { W = alpha }));
            draw.AddRectFilled(pos, pos + new Vector2(px), U32(new Vector4(1f, 1f, 1f, Math.Clamp(alpha * 1.35f, 0f, 1f))));
        }
    }

    private static void DrawStarfield(ImDrawListPtr draw, Vector2 winMin, float w, float skyH, float time, float headerOffset, float s)
    {
        const int count = 14;
        float topOffset = headerOffset + 10f * s;
        float usableH = MathF.Max(20f, skyH - topOffset);
        float px = MathF.Max(1f, MathF.Floor(s));

        for (int i = 0; i < count; i++)
        {
            float fx = (i * 0.61803399f + 0.11f) % 1f;
            float fy = (i * 0.38196601f + 0.21f) % 1f;
            float twinkle = 0.5f + 0.5f * MathF.Sin(Phase(time * (1.35 + (i % 5) * 0.42) + i * 2.1));
            float alpha = 0.30f + 0.48f * twinkle * twinkle;

            var baseCol = (i % 3) switch
            {
                0 => AccentPrimary,
                1 => AccentSecondary,
                _ => Rgb(0xE8A825),
            };

            var center = Snap(new Vector2(
                winMin.X + 12f * s + fx * MathF.Max(10f, w - 24f * s),
                winMin.Y + topOffset + fy * usableH));
            float arm = (i % 4 == 0 ? 3.5f : 2.2f) * s;
            DrawCrispPlusStar(draw, center, arm, baseCol, alpha, px);
        }
    }

    private static void DrawPastelHorizonGrid(ImDrawListPtr draw, Vector2 winMin, Vector2 winMax, float time, float s)
    {
        float w = winMax.X - winMin.X;
        float h = winMax.Y - winMin.Y;
        float gridH = MathF.Min(172f * s, h * 0.35f);
        if (gridH < 28f * s)
            return;

        float horizonY = MathF.Floor(winMax.Y - gridH);
        float px = MathF.Max(1f, MathF.Floor(s));
        float midX = (winMin.X + winMax.X) * 0.5f;

        // 1. Subtle retro sliced Pastel Vaporwave Sun rising above the horizon on the right side
        if (w >= 260f * s)
        {
            float sunR = MathF.Min(64f * s, gridH * 0.58f);
            var sunCenter = new Vector2(winMin.X + w * 0.74f, horizonY - sunR * 0.14f);
            DrawSlicedPastelSun(draw, sunCenter, sunR, horizonY, s);
        }

        // 2. Soft sakura-pink -> sky-cyan dream mist band right above the horizon
        uint mistTop = U32(PinkGlow with { W = 0f });
        uint mistMidL = U32(PinkGlow with { W = 0.24f });
        uint mistMidR = U32(CyanGlow with { W = 0.24f });
        draw.AddRectFilledMultiColor(
            new Vector2(winMin.X, horizonY - 28f * s),
            new Vector2(winMax.X, horizonY),
            mistTop, mistTop, mistMidR, mistMidL);

        // 3. Crisp translucent sakura -> aqua horizon line
        uint colPink = U32(AccentPrimary with { W = 0.52f });
        uint colCyan = U32(AccentSecondary with { W = 0.52f });
        draw.AddLine(new Vector2(winMin.X, horizonY), new Vector2(midX, horizonY), colPink, px);
        draw.AddLine(new Vector2(midX, horizonY), new Vector2(winMax.X, horizonY), colCyan, px);

        // 4. Converging pastel lavender-violet perspective rays
        const int rayPairs = 7;
        float vanishY = horizonY - gridH * 0.42f;
        uint rayCol = U32(Rgb(0xB562E8, 0.28f));
        for (int i = -rayPairs; i <= rayPairs; i++)
        {
            float bottomX = midX + i * (w * 0.148f);
            float t = (horizonY - vanishY) / (winMax.Y - vanishY);
            float topX = midX + (bottomX - midX) * t;
            draw.AddLine(new Vector2(topX, horizonY), new Vector2(bottomX, winMax.Y), rayCol, px);
        }

        // 5. Smooth scrolling pastel perspective horizontal lines (sakura pink -> sky cyan)
        const int hLines = 7;
        float scroll = (time * 0.36f) % 1f;
        for (int i = 0; i < hLines; i++)
        {
            float linear = (i + scroll) / hLines;
            float depth = linear * linear;
            float y = MathF.Floor(horizonY + depth * gridH);
            float alpha = 0.16f + 0.24f * depth;
            var col = Vector4.Lerp(AccentPrimary, AccentSecondary, depth);
            draw.AddLine(new Vector2(winMin.X, y), new Vector2(winMax.X, y), U32(col with { W = alpha }), px);
        }

        // 6. Ethereal bottom pearl veil so foreground deep-plum text stays 100% legible
        uint veilTop = U32(new Vector4(0.95f, 0.92f, 0.99f, 0f));
        uint veilBot = U32(new Vector4(0.95f, 0.92f, 0.99f, 0.24f));
        draw.AddRectFilledMultiColor(new Vector2(winMin.X, horizonY), winMax, veilTop, veilTop, veilBot, veilBot);
    }

    private static void DrawSlicedPastelSun(ImDrawListPtr draw, Vector2 center, float radius, float horizonY, float s)
    {
        float pulse = Still ? 1f : 0.90f + 0.10f * MathF.Sin(Phase(Clock * 1.1));
        // Soft sunlit sakura halo behind the disc
        draw.AddCircleFilled(center, radius * 1.48f, U32(PinkGlow with { W = 0.08f * pulse }), 32);
        draw.AddCircleFilled(center, radius * 1.18f, U32(Cream with { W = 0.09f * pulse }), 28);

        // Horizontal retro-sliced pastel bands clipped strictly above horizonY
        draw.PushClipRect(new Vector2(center.X - radius - 2f, center.Y - radius - 2f), new Vector2(center.X + radius + 2f, horizonY), true);
        float step = MathF.Max(2f, MathF.Round(2.5f * s));
        for (float dy = -radius; dy < radius; dy += step)
        {
            float y = MathF.Floor(center.Y + dy);
            if (y >= horizonY) break;
            float norm = (dy + radius) / (2f * radius); // 0 top -> 1 bottom
            // Classic vaporwave horizontal gaps in the lower half of the sun
            if (norm > 0.54f)
            {
                float slicePeriod = MathF.Max(4f, 6.5f * s);
                float gapWidth = (norm - 0.50f) * 3.8f * s;
                if (((y - center.Y) % slicePeriod + slicePeriod) % slicePeriod < gapWidth)
                    continue;
            }
            float halfW = MathF.Sqrt(MathF.Max(0f, radius * radius - dy * dy));
            if (halfW < 1f) continue;
            var bandCol = Vector4.Lerp(Cream, AccentPrimary, norm);
            draw.AddRectFilled(
                new Vector2(center.X - halfW, y),
                new Vector2(center.X + halfW, y + step),
                U32(bandCol with { W = 0.38f * pulse }));
        }
        draw.PopClipRect();
    }

    // ---- Title Bar Glossy Sweep, Filament & Symmetrical Sparkles

    internal static void DrawTitleBarEffects(ImDrawListPtr draw, Vector2 barMin, Vector2 barMax, float s)
    {
        float time = (float)Clock;
        float w = barMax.X - barMin.X;
        float h = barMax.Y - barMin.Y;
        float px = MathF.Max(1f, MathF.Floor(s));

        // 1. Periodic glossy diagonal prism sheen sweeping across the title bar every ~5.2s
        float cycle = Still ? 0.22f : (time * 0.19f) % 1.0f;
        if (cycle < 0.56f)
        {
            float progress = cycle / 0.56f;
            float sweepW = MathF.Max(40f * s, w * 0.18f);
            float startX = barMin.X - sweepW - h + progress * (w + sweepW * 2f + h);

            draw.PushClipRect(barMin, barMax, true);
            uint core = U32(new Vector4(1f, 1f, 1f, 0.30f));
            uint trail = U32(new Vector4(1f, 1f, 1f, 0.13f));
            var p1 = new Vector2(startX, barMax.Y);
            var p2 = new Vector2(startX + sweepW * 0.5f, barMax.Y);
            var p3 = new Vector2(startX + sweepW * 0.5f + h, barMin.Y);
            var p4 = new Vector2(startX + h, barMin.Y);
            draw.AddQuadFilled(p1, p2, p3, p4, core);
            draw.AddQuadFilled(p2, new Vector2(startX + sweepW, barMax.Y), new Vector2(startX + sweepW + h, barMin.Y), p3, trail);
            draw.PopClipRect();
        }

        // 2. Animated breathing pink <-> cyan iridescent neon filament right under the title bar border
        float y = barMax.Y + px;
        var cL = BreathingNeon(0f, 1.5f);
        var cR = BreathingNeon(MathF.PI, 1.5f);
        draw.AddRectFilledMultiColor(
            new Vector2(barMin.X, y),
            new Vector2(barMax.X, y + px * 1.5f),
            U32(cL with { W = 0.90f }),
            U32(cR with { W = 0.90f }),
            U32(cR with { W = 0.90f }),
            U32(cL with { W = 0.90f }));

        // Traveling luminous pearl glint gliding along the filament
        float glintFrac = Still ? 0.35f : (time * 0.28f) % 1.0f;
        float gx = barMin.X + w * glintFrac;
        float gw = MathF.Min(w * 0.16f, 70f * s);
        draw.AddRectFilledMultiColor(
            new Vector2(MathF.Max(barMin.X, gx - gw), y),
            new Vector2(gx, y + px * 1.8f),
            U32(new Vector4(1f, 1f, 1f, 0f)), U32(new Vector4(1f, 1f, 1f, 0.95f)),
            U32(new Vector4(1f, 1f, 1f, 0.95f)), U32(new Vector4(1f, 1f, 1f, 0f)));
        draw.AddRectFilledMultiColor(
            new Vector2(gx, y),
            new Vector2(MathF.Min(barMax.X, gx + gw), y + px * 1.8f),
            U32(new Vector4(1f, 1f, 1f, 0.95f)), U32(new Vector4(1f, 1f, 1f, 0f)),
            U32(new Vector4(1f, 1f, 1f, 0f)), U32(new Vector4(1f, 1f, 1f, 0.95f)));
    }

    /// <summary>Draws symmetrical twinkling pixel sparkles along free header stretches (like KnitSkin.DrawCharms).</summary>
    internal static void DrawTitleSparkles(ImDrawListPtr draw, float left, float right, float top, float height, float s)
    {
        float room = right - left;
        if (room < 28f * s) return;
        float px = MathF.Max(1f, MathF.Floor(s));
        int count = Math.Clamp((int)(room / (44f * s)), 1, 4);
        float step = room / (count + 1);
        float midY = top + height * 0.5f;
        float time = (float)Clock;

        for (int i = 0; i < count; i++)
        {
            float cx = left + step * (i + 1);
            float cy = midY + ((i & 1) == 0 ? -4f : 4f) * s;
            float twinkle = Still ? 0.85f : 0.40f + 0.60f * (0.5f + 0.5f * MathF.Sin(Phase(time * 2.4 + i * 1.7)));
            var col = (i % 3) switch { 0 => Vector4.One, 1 => Cream, _ => PinkGlow };
            DrawCrispPlusStar(draw, new Vector2(cx, cy), (2.4f + (i % 2) * 0.9f) * s, col, 0.88f * twinkle, px);
        }
    }

    // ---- Button FX: Outer Bloom Halo, 45° Hover Shimmer, Clipped Click Ripple, Pixel Sparkle Bursts

    internal static void DrawButtonHalo(ImDrawListPtr draw, Vector2 min, Vector2 max, float rounding, bool isPrimary, bool isDanger, float hoverT, bool active, float s)
    {
        if (active) return;
        float baseStrength = isPrimary ? 0.36f : 0f;
        float strength = MathF.Max(baseStrength, hoverT * 0.82f);
        if (strength <= 0.02f) return;

        float px = MathF.Max(1f, MathF.Floor(s));
        var neon = isDanger ? DangerRed : isPrimary ? BreathingNeon(0f, 2.2f) : AccentSecondary;
        for (int layer = 1; layer <= 2; layer++)
        {
            float expand = layer * 1.6f * s;
            float a = strength * (layer == 1 ? 0.36f : 0.17f);
            draw.AddRect(
                min - new Vector2(expand),
                max + new Vector2(expand),
                U32(neon with { W = a }),
                rounding + expand * 0.5f,
                ImDrawFlags.None,
                px * 1.4f);
        }
    }

    internal static void DrawHoverShimmer(ImDrawListPtr draw, Vector2 bodyMin, Vector2 bodyMax, float hoverT, bool isPrimary, float s)
    {
        if (hoverT <= 0.03f) return;
        float w = bodyMax.X - bodyMin.X;
        float h = bodyMax.Y - bodyMin.Y;
        if (w < 8f || h < 8f) return;

        float progress = Still ? 0.42f : ((float)Clock * (isPrimary ? 0.95f : 0.78f)) % 1.30f;
        if (progress > 1.0f) return;

        float bandW = MathF.Max(16f * s, w * 0.28f);
        float startX = bodyMin.X - bandW - h + progress * (w + bandW * 2f + h);

        draw.PushClipRect(bodyMin, bodyMax, true);
        float alpha = hoverT * 0.36f;
        uint coreCol = U32(new Vector4(1f, 1f, 1f, alpha));
        var prism = isPrimary ? CyanGlow : PinkGlow;
        uint fringeCol = U32(prism with { W = alpha * 0.68f });

        var p1 = new Vector2(startX, bodyMax.Y);
        var p2 = new Vector2(startX + bandW * 0.55f, bodyMax.Y);
        var p3 = new Vector2(startX + bandW * 0.55f + h, bodyMin.Y);
        var p4 = new Vector2(startX + h, bodyMin.Y);
        draw.AddQuadFilled(p1, p2, p3, p4, coreCol);
        draw.AddQuadFilled(p2, new Vector2(startX + bandW, bodyMax.Y), new Vector2(startX + bandW + h, bodyMin.Y), p3, fringeCol);
        draw.PopClipRect();
    }

    internal static void TriggerClickFx(uint widgetId, Vector2 clickPos, Vector2 min, Vector2 max, bool isPrimary, float s)
    {
        if (Still) return;
        float w = max.X - min.X;
        float h = max.Y - min.Y;
        var origin = new Vector2(Math.Clamp(clickPos.X, min.X, max.X), Math.Clamp(clickPos.Y, min.Y, max.Y));

        Ripples[rippleCursor] = new ClickRipple
        {
            WidgetId = widgetId,
            Origin = origin,
            Age = 0f,
            Duration = 0.42f,
            MaxRadius = MathF.Sqrt(w * w + h * h) * 0.95f,
            Color = isPrimary ? AccentPrimary : AccentSecondary,
            Active = true,
        };
        rippleCursor = (rippleCursor + 1) % MaxRipples;

        int sparkCount = isPrimary ? 9 : 6;
        for (int i = 0; i < sparkCount; i++)
        {
            float angle = (MathF.Tau / sparkCount) * i + (NextUnitFloat() - 0.5f) * 0.45f;
            float speed = (48f + NextUnitFloat() * 64f) * s;
            var color = (i % 3) switch
            {
                0 => AccentPrimary,
                1 => AccentSecondary,
                _ => Cream,
            };
            Sparks[sparkCursor] = new PixelSpark
            {
                Pos = origin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (3f * s),
                Vel = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed,
                Age = 0f,
                Duration = 0.36f + NextUnitFloat() * 0.18f,
                Size = (2.6f + NextUnitFloat() * 1.9f) * s,
                Color = color,
                Diamond = (i % 3) == 2,
                Active = true,
            };
            sparkCursor = (sparkCursor + 1) % MaxSparks;
        }
    }

    internal static void TriggerCheckSparkle(Vector2 center, float s)
    {
        if (Still) return;
        const int count = 6;
        for (int i = 0; i < count; i++)
        {
            float angle = (MathF.Tau / count) * i - MathF.PI * 0.5f + (NextUnitFloat() - 0.5f) * 0.35f;
            float speed = (34f + NextUnitFloat() * 32f) * s;
            var color = (i % 3) switch { 0 => AccentPrimary, 1 => AccentSecondary, _ => Cream };
            Sparks[sparkCursor] = new PixelSpark
            {
                Pos = center,
                Vel = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed,
                Age = 0f,
                Duration = 0.32f + NextUnitFloat() * 0.14f,
                Size = (2.4f + NextUnitFloat() * 1.4f) * s,
                Color = color,
                Diamond = false,
                Active = true,
            };
            sparkCursor = (sparkCursor + 1) % MaxSparks;
        }
    }

    internal static void DrawRipples(ImDrawListPtr draw, uint widgetId, Vector2 clipMin, Vector2 clipMax, float s)
    {
        bool pushed = false;
        float px = MathF.Max(1f, MathF.Floor(s));
        for (int i = 0; i < MaxRipples; i++)
        {
            ref var r = ref Ripples[i];
            if (!r.Active || r.WidgetId != widgetId) continue;
            if (!pushed)
            {
                draw.PushClipRect(clipMin, clipMax, true);
                pushed = true;
            }
            float t = Math.Clamp(r.Age / r.Duration, 0f, 1f);
            float easeOut = 1f - (1f - t) * (1f - t);
            float radius = MathF.Max(2f, easeOut * r.MaxRadius);
            float alpha = (1f - t) * (1f - t);
            draw.AddCircleFilled(r.Origin, radius, U32(r.Color with { W = alpha * 0.28f }), 24);
            draw.AddCircle(r.Origin, radius, U32(r.Color with { W = alpha * 0.74f }), 24, px * 1.3f);
            if (radius > 4f * s)
                draw.AddCircle(r.Origin, radius - px * 1.5f, U32(new Vector4(1f, 1f, 1f, alpha * 0.78f)), 24, px);
        }
        if (pushed) draw.PopClipRect();
    }

    /// <summary>
    /// Renders all active foreground pixel star bursts &amp; fairy-dust glints on ImGui's foreground draw list
    /// so sparks soar cleanly above all child cards, panels, and buttons (deduplicated once per frame).
    /// </summary>
    internal static void DrawOverlayEffects(ImDrawListPtr _, float s)
    {
        int currentFrame = ImGui.GetFrameCount();
        if (currentFrame == overlayDrawnFrame)
            return;
        overlayDrawnFrame = currentFrame;

        var draw = ImGui.GetForegroundDrawList();
        float px = MathF.Max(1f, MathF.Floor(s));
        for (int i = 0; i < MaxSparks; i++)
        {
            ref var sp = ref Sparks[i];
            if (!sp.Active) continue;
            float t = Math.Clamp(sp.Age / sp.Duration, 0f, 1f);
            float alpha = (1f - t) * (1f - t);
            float arm = sp.Size * (1f - 0.30f * t);
            var p = Snap(sp.Pos);

            // Crisp dark plum micro-halo makes bright pastel sparks pop against light pearl cards
            uint rim = U32(BorderDark with { W = alpha * 0.45f });
            if (sp.Diamond)
            {
                float d = MathF.Max(px * 1.5f, MathF.Round(arm * 0.85f));
                uint col = U32(sp.Color with { W = alpha });
                uint core = U32(new Vector4(1f, 1f, 1f, alpha * 0.95f));
                draw.AddQuadFilled(
                    new Vector2(p.X, p.Y - d - px),
                    new Vector2(p.X + d + px, p.Y),
                    new Vector2(p.X, p.Y + d + px),
                    new Vector2(p.X - d - px, p.Y),
                    rim);
                draw.AddQuadFilled(
                    new Vector2(p.X, p.Y - d),
                    new Vector2(p.X + d, p.Y),
                    new Vector2(p.X, p.Y + d),
                    new Vector2(p.X - d, p.Y),
                    col);
                draw.AddRectFilled(p - new Vector2(px * 0.5f), p + new Vector2(px), core);
            }
            else
            {
                draw.AddLine(new Vector2(p.X - arm - px, p.Y), new Vector2(p.X + arm + px, p.Y), rim, px * 2.2f);
                draw.AddLine(new Vector2(p.X, p.Y - arm - px), new Vector2(p.X, p.Y + arm + px), rim, px * 2.2f);
                DrawCrispPlusStar(draw, p, arm, sp.Color, alpha, px);
            }
        }
    }
}
