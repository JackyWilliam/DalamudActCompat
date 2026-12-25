using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 星芒暖织, the Starlight sweater: a window that still hangs on its knitting needle. The stitches are
// one texture atlas (tools/knit-skin draws it and writes the part table in KnitSkin.g.cs); this
// class places the parts, so patterns repeat by whole stitches and are never stretched.
// Everything that moves is computed from Clock alone; no particles are kept between frames.
internal static partial class KnitSkin
{
    // Position in atlas pixels, size in design pixels (the atlas is drawn at twice that size).
    private readonly record struct Part(float X, float Y, float W, float H);

    private const float AtlasScale = 2;

    private static Vector4 Rgb(uint rgb, float alpha = 1) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);

    internal static readonly Vector4 Well = Rgb(0x2C0F17), Rim = Rgb(0x8A5358), Badge = Rgb(0xC9432F), Ice = Rgb(0xA5D6DF);
    internal static readonly Vector4 PatchEdge = Rgb(0x250B12, .7f);
    private static readonly Vector4 Cream = Rgb(0xF1E4CE), Ink = Rgb(0x3B1620), Shadow = Rgb(0x250B12), Wood = Rgb(0xE2AE62);
    private static readonly Vector4 Thread = Cream with { W = .26f };

    internal static SkinPalette Palette { get; } = new(Rgb(0x3B1620), Rgb(0x532532), Rgb(0x642F3D),
        Rgb(0xE9BC62), Ice, Rgb(0xFBF2E4), Rgb(0xD8B9B0), Rgb(0xA87373), Knit: true);

    // ---- Texture and clock

    internal static Func<IDalamudTextureWrap?>? Source { get; set; }

    // Holds snow, lights and yarn still, e.g. in combat, without making them jump afterwards.
    internal static bool Paused { get; set; }

    internal static bool Still => Paused || DactMotion.Disabled;

    private static int frame = -1;
    private static bool textureReady;
    private static ImTextureID texture;
    private static double clock;

    private static void BeginFrame()
    {
        var current = ImGui.GetFrameCount();
        if (current == frame) return;
        frame = current;
        var wrap = Source?.Invoke();
        textureReady = wrap is not null;
        if (wrap is not null) texture = wrap.Handle;
        if (!Still) clock += ImGui.GetIO().DeltaTime;
    }

    private static bool Ready { get { BeginFrame(); return textureReady; } }

    // Asking for the texture every frame keeps Dalamud from unloading it between uses.
    internal static void KeepAlive() => BeginFrame();

    private static double Clock { get { BeginFrame(); return clock; } }

    // Lets screenshots show a chosen moment.
    internal static void SetClock(double seconds) => clock = seconds;

    private static float Fraction(double value) => (float)(value - Math.Floor(value));

    private static float Noise(int index, int salt)
    {
        var value = unchecked((uint)(index * 374761393 + salt * 668265263));
        value = (value ^ (value >> 13)) * 1274126177u;
        return ((value ^ (value >> 16)) & 0xffff) / 65535f;
    }

    // ---- Parts

    private static Vector2 Uv(Part part, float x, float y)
        => new((part.X + x * AtlasScale) / AtlasWidth, (part.Y + y * AtlasScale) / AtlasHeight);

    private static void Image(ImDrawListPtr draw, Part part, Vector2 min, float scale, float alpha = 1, bool flip = false)
        => Slice(draw, part, 0, 0, part.W, part.H, min, new Vector2(part.W, part.H) * scale, new Vector4(1, 1, 1, alpha), flip);

    // A design-pixel rectangle of a part, drawn into any screen rectangle.
    private static void Slice(ImDrawListPtr draw, Part part, float x, float y, float w, float h, Vector2 min, Vector2 size, Vector4 tint, bool flip = false)
    {
        if (!Ready || w <= 0 || h <= 0 || tint.W <= 0) return;
        draw.AddImage(texture, min, min + size, Uv(part, flip ? x + w : x, y), Uv(part, flip ? x : x + w, y + h), DactUi.U32(tint));
    }

    // Repeats a part over min..max with its pattern anchored at origin; cells at the edges are cut,
    // not squeezed. Returns false while the texture is loading, so callers can fall back to colour.
    private static bool Tile(ImDrawListPtr draw, Part part, Vector2 origin, Vector2 min, Vector2 max, float scale)
        => Tile(draw, part, origin, min, max, new Vector2(scale));

    private static bool Tile(ImDrawListPtr draw, Part part, Vector2 origin, Vector2 min, Vector2 max, Vector2 scale)
    {
        if (!Ready) return false;
        var cell = new Vector2(part.W, part.H) * scale;
        var white = DactUi.U32(Vector4.One);
        for (var y = origin.Y + MathF.Floor((min.Y - origin.Y) / cell.Y) * cell.Y; y < max.Y; y += cell.Y)
        for (var x = origin.X + MathF.Floor((min.X - origin.X) / cell.X) * cell.X; x < max.X; x += cell.X)
        {
            var corner = new Vector2(x, y);
            var a = Vector2.Max(min, corner);
            var b = Vector2.Min(max, corner + cell);
            if (b.X - a.X < .01f || b.Y - a.Y < .01f) continue;
            var from = (a - corner) / scale;
            var to = (b - corner) / scale;
            draw.AddImage(texture, a, b, Uv(part, from.X, from.Y), Uv(part, to.X, to.Y), white);
        }
        return true;
    }

    // ---- Window

    // Stockinette over the current window and the hearth's glow, under everything else.
    internal static void DrawWindow()
    {
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var draw = ImGui.GetWindowDrawList();
        var s = Math.Max(.75f, ImGui.GetFontSize() / 17f);
        var rounding = ImGuiP.GetCurrentWindow().WindowRounding;
        draw.PushClipRect(min, max, false);
        // Covers the hem, yarn and ball behind the window, also in its rounded corners.
        draw.AddRectFilled(min, max, DactUi.U32(Palette.Surface), rounding);
        // Tiles are square: the rounded corners keep this plain fill.
        Tile(draw, Body, min, new(min.X, min.Y + rounding), new(max.X, max.Y - rounding), s);
        if (rounding > 0)
        {
            Tile(draw, Body, min, new(min.X + rounding, min.Y), new(max.X - rounding, min.Y + rounding), s);
            Tile(draw, Body, min, new(min.X + rounding, max.Y - rounding), new(max.X - rounding, max.Y), s);
        }
        draw.PushClipRect(min + Vector2.One, max - Vector2.One, true);
        var breath = .78f + .22f * MathF.Sin((float)(Clock * Math.Tau / 3 % Math.Tau));
        Warmth(draw, min, max, new(.86f, 1.02f), 380 * s, Rgb(0xE99654, .34f * breath));
        Warmth(draw, min, max, new(.10f, .10f), 300 * s, Rgb(0xD9605C, .16f));
        Warmth(draw, min, max, new(.50f, .55f), 340 * s, Rgb(0xE9BC62, .08f));
        draw.PopClipRect();
        draw.AddRect(min, max, DactUi.U32(Rim), rounding);
        draw.PopClipRect();
    }

    private static void Warmth(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector2 at, float radius, Vector4 color)
    {
        radius = Math.Min(radius, Math.Max(max.X - min.X, max.Y - min.Y));
        Slice(draw, Glow, 0, 0, Glow.W, Glow.H, min + (max - min) * at - new Vector2(radius), new Vector2(radius * 2), color);
    }

    // Snow falls behind cards and text. The first dim px, the sidebar, keep it faint.
    internal static void DrawSnow(ImDrawListPtr draw, Vector2 min, Vector2 max, float dim, float s)
    {
        if (!Ready) return;
        var size = (max - min) / s;
        if (size.X <= 0 || size.Y <= 0) return;
        var time = Clock;
        var count = Math.Clamp((int)(size.X * size.Y / 3160), 12, 420);
        draw.PushClipRect(min + Vector2.One, max - Vector2.One, true);
        for (var i = 0; i < count; i++)
        {
            var flake = i % 12 == 0;
            var depth = Noise(i, 1);
            var speed = flake ? 26 + depth * 10 : 13 + depth * 22;
            var fall = Fraction(time * speed / (size.Y + 30) + Noise(i, 2));
            var drift = MathF.Sin(Phase(time * (.35 + Noise(i, 4) * .5) + i)) * (7 + depth * 9) + MathF.Sin(Phase(time * .13)) * 16;
            var at = new Vector2(Noise(i, 3) * (size.X + 60) - 30 + drift, fall * (size.Y + 30) - 15);
            var alpha = Math.Min(1, Math.Min(fall * 9, (1 - fall) * 9)) * (at.X * s < dim ? .42f : 1);
            var center = min + at * s;
            if (flake)
            {
                var radius = (4.6f + Noise(i, 5) * 2.6f) * 8 / 7 * s;
                var angle = Phase(time * (.15 + depth * .25)) * (i % 2 == 1 ? 1 : -1);
                var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                var v = new Vector2(-u.Y, u.X);
                draw.AddImageQuad(texture, center - u - v, center + u - v, center + u + v, center - u + v,
                    Uv(SnowFlake, 0, 0), Uv(SnowFlake, SnowFlake.W, 0), Uv(SnowFlake, SnowFlake.W, SnowFlake.H), Uv(SnowFlake, 0, SnowFlake.H),
                    DactUi.U32(Cream with { W = .62f * alpha }));
            }
            else
            {
                var radius = (.8f + depth * 1.6f) * 1.15f * s;
                Slice(draw, SnowDot, 0, 0, SnowDot.W, SnowDot.H, center - new Vector2(radius), new Vector2(radius * 2),
                    new Vector4(.98f, .965f, .94f, (.28f + depth * .5f) * alpha));
            }
        }
        draw.PopClipRect();
    }

    // Keeps the sine exact after hours: a float loses its fraction long before a double does.
    private static float Phase(double radians) => (float)(radians % Math.Tau);

    // ---- Outside the control center: hem, yarn and ball, painted before the window's own fill so
    // the window covers what is behind it. They share its draw list, hence its place among windows.

    // Yarn from the needle's right end to the ball, from the window's top right corner (design px).
    private static readonly Vector2[] Strand =
        [new(-4, -6), new(36, 38), new(44, 130), new(28, 240), new(18, 340), new(30, 440), new(46, 530), new(64.05f, 629.46f)];

    internal static void DrawHangings(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
    {
        if (!Ready) return;
        var viewport = ImGui.GetWindowViewport();
        draw.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
        var time = Clock;
        // Less than a degree, about the needle's end; the ball's shadow and the window stay put.
        var angle = DactMotion.Disabled ? 0
            : (.55f * MathF.Sin(Phase(time * .62)) + .12f * MathF.Sin(Phase(time * 1.7))) * MathF.PI / 180;
        var pivot = new Vector2(max.X, min.Y) + Strand[0] * s;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        Vector2 Swing(Vector2 p)
        {
            var d = p - pivot;
            return pivot + new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
        }

        DrawStrand(draw, new Vector2(max.X, min.Y), (max.Y - min.Y) / s, s, Swing);
        var ball = max + new Vector2(-52, -52) * s;
        var side = Ball.W * s;
        draw.AddImageQuad(texture, Swing(ball), Swing(ball + new Vector2(side, 0)), Swing(ball + new Vector2(side)), Swing(ball + new Vector2(0, side)),
            Uv(Ball, 0, 0), Uv(Ball, Ball.W, 0), Uv(Ball, Ball.W, Ball.H), Uv(Ball, 0, Ball.H), DactUi.U32(Vector4.One));
        Image(draw, BallShade, max + new Vector2(-52, -46) * s, s);
        Tile(draw, Hem, new(min.X, max.Y - 6 * s), new(min.X, max.Y - 6 * s), new(max.X, max.Y + 14 * s), s);
        draw.PopClipRect();
    }

    private static void DrawStrand(ImDrawListPtr draw, Vector2 corner, float height, float s, Func<Vector2, Vector2> swing)
    {
        // The window's height changes; the ball keeps its place at the bottom, so the curve stretches.
        var last = Strand.Length - 1;
        var stretch = (height - 640 + Strand[last].Y - Strand[0].Y) / (Strand[last].Y - Strand[0].Y);
        Vector2 Point(int i) => new(Strand[i].X, Strand[0].Y + (Strand[i].Y - Strand[0].Y) * stretch);
        Vector2 Tangent(int i) => i == 0 ? new(70, -6) : i == last ? new(33.8f, 72.5f)
            : (Point(i + 1) - Point(i - 1)) * .5f;

        // The twist repeats every Yarn.W px of length, so the curve is walked in eighths of that.
        const int steps = 8, samples = 24;
        var step = Yarn.W / steps;
        Span<Vector2> points = stackalloc Vector2[512];
        var count = 0;
        points[count++] = Point(0);
        var previous = Point(0);
        var travelled = 0f;
        for (var i = 0; i < last; i++)
        {
            var (a, b) = (Point(i), Point(i + 1));
            var (c, d) = (a + Tangent(i) / 3, b - Tangent(i + 1) / 3);
            for (var k = 1; k <= samples; k++)
            {
                var t = k / (float)samples;
                var m = 1 - t;
                var p = a * (m * m * m) + c * (3 * m * m * t) + d * (3 * m * t * t) + b * (t * t * t);
                var length = Vector2.Distance(previous, p);
                while (travelled + length >= step && count < points.Length)
                {
                    previous = Vector2.Lerp(previous, p, (step - travelled) / length);
                    points[count++] = previous;
                    length = Vector2.Distance(previous, p);
                    travelled = 0;
                }
                travelled += length;
                previous = p;
            }
        }

        var white = DactUi.U32(Vector4.One);
        var half = Yarn.H * .5f;
        Vector2 left = default, right = default;
        for (var i = 0; i < count; i++)
        {
            var along = Vector2.Normalize(points[Math.Min(i + 1, count - 1)] - points[Math.Max(i - 1, 0)]);
            // The lit side of the twist faces left, like every other light in the design.
            var normal = new Vector2(-along.Y, along.X) * half;
            var nextLeft = swing(corner + (points[i] + normal) * s);
            var nextRight = swing(corner + (points[i] - normal) * s);
            if (i > 0)
            {
                var u = (i - 1) % steps * step;
                draw.AddImageQuad(texture, left, nextLeft, nextRight, right,
                    Uv(Yarn, u, 0), Uv(Yarn, u + step, 0), Uv(Yarn, u + step, Yarn.H), Uv(Yarn, u, Yarn.H), white);
            }
            (left, right) = (nextLeft, nextRight);
        }
    }

    // ---- Title bar

    internal static void DrawTitle(ImDrawListPtr draw, Vector2 min, Vector2 max)
    {
        if (!Tile(draw, Title, min, min, max, (max.Y - min.Y) / Title.H))
            draw.AddRectFilled(min, max, DactUi.U32(Rgb(0x58202F)));
    }

    // The braid between title and page: 6 px below y.
    internal static void DrawCable(ImDrawListPtr draw, float left, float right, float y, float s)
        => Tile(draw, Cable, new(left, y), new(left, y), new(right, y + Cable.H * s), s);

    // The needle the window hangs on, 20 px above its top edge and reaching out on both sides.
    internal static void DrawNeedle(ImDrawListPtr draw, Vector2 min, float right, float s)
    {
        if (!Ready) return;
        var viewport = ImGui.GetWindowViewport();
        draw.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
        var y = min.Y - 20 * s;
        var from = min.X + (NeedleLeft.W - 60) * s;
        var to = right + (60 - NeedleRight.W) * s;
        // Loops come six to a cell; the cells close up or spread by a hair so none is cut in half.
        var cells = Math.Max(1, MathF.Round((to - from) / (NeedleLoops.W * s)));
        Tile(draw, NeedleLoops, new(from, y), new(from, y), new(to, y + NeedleLoops.H * s), new Vector2((to - from) / cells / NeedleLoops.W, s));
        Image(draw, NeedleLeft, new(min.X - 60 * s, y), s);
        Image(draw, NeedleRight, new(to, y), s);
        var width = right - min.X;
        Image(draw, NeedleSnowA, new(min.X + width * .174f, y), s);
        Image(draw, NeedleSnowB, new(min.X + width * .663f, y + s), s);
        draw.PopClipRect();
    }

    private static readonly (Part Part, Part Glint, bool Flip)[] Charms =
        [(Tree, TreeGlint, false), (Deer, DeerGlint, false), (Flake, FlakeGlint, false), (Deer, DeerGlint, true)];

    private static readonly Vector4[] TreeLights = [Rgb(0xFFD678), Rgb(0xFF7860), Rgb(0xFFF4DC)];
    private static readonly (int Column, int Row)[] TreeLightCells = [(5, 3), (4, 5), (7, 6), (3, 8), (6, 9), (8, 10)];

    // Trees, deer and snowflakes knitted into the free stretch left..right of a title bar. Wider
    // stretches get more figures and narrow ones fewer, always whole and symmetrical.
    internal static void DrawCharms(ImDrawListPtr draw, float left, float right, float top, float windowLeft, float windowWidth, float s)
    {
        if (!Ready) return;
        const float stitch = 3;
        var room = (right - left) / s;
        // Four stitches between figures, three where that lets the full row of five fit.
        var gap = room < Tree.W * 2 + Deer.W * 2 + Flake.W + 12 * 4 ? 9 : 12;
        // First figure and number of figures: tree..tree in steps of four, then smaller groups.
        int first = 0, count = 1 + (int)((room - Tree.W) / (Tree.W + Deer.W * 2 + Flake.W + gap * 4)) * 4;
        if (count < 5)
        {
            if (room >= Tree.W * 2 + Flake.W + gap * 2) (first, count) = (-1, 3);
            else if (room >= Flake.W) (first, count) = (2, 1);
            else return;
        }
        // Without the deer the three figures are tree, snowflake, tree.
        (Part Part, Part Glint, bool Flip) Figure(int i) => first < 0 ? Charms[i * 2 % 4] : Charms[(first + i) % 4];
        var width = Enumerable.Range(0, count).Sum(i => Figure(i).Part.W) + gap * (count - 1);
        // Snapped to the title's stitches, so the figures sit in its rows.
        var x = MathF.Round(((left - windowLeft) / s + (room - width) * .5f) / stitch) * stitch;
        // A sheen crosses the whole bar in 5 of every 12 seconds.
        var sweep = Fraction(Clock / 12) * 12 / 5;
        var head = Still || sweep >= 1 ? float.NegativeInfinity : -60 + sweep * (windowWidth / s + 120);
        for (var i = 0; i < count; i++)
        {
            var (part, glint, flip) = Figure(i);
            var row = part == Tree ? 4 : part == Deer ? 2 : 3;
            var y = row * Title.H / 18;
            var at = new Vector2(windowLeft + x * s, top + y * s);
            Image(draw, part, at, s, 1, flip);
            if (head > x - 40 && head < x + part.W + 40)
                for (var c = 0f; c < part.W; c += stitch)
                {
                    var shine = 1 - Math.Abs(x + c - head) / 39;
                    if (shine <= 0) continue;
                    Slice(draw, glint, flip ? part.W - c - stitch : c, 0, stitch, part.H, at + new Vector2(c * s, 0),
                        new Vector2(stitch, part.H) * s, new Vector4(1, 1, 1, shine * .55f), flip);
                }
            if (part == Tree)
                for (var k = 0; k < TreeLightCells.Length; k++)
                {
                    var on = Still ? k % 3 == 0 ? 1 : .25f
                        : .25f + .75f * (.5f + .5f * MathF.Cos(Phase((Clock - k % 3) * Math.Tau / 3)));
                    var (column, light) = TreeLightCells[k];
                    var center = at + new Vector2((column + .5f) * stitch, (light + .6f) * Title.H / 18) * s;
                    var color = TreeLights[k % 3];
                    Slice(draw, Glow, 0, 0, Glow.W, Glow.H, center - new Vector2(7 * s), new Vector2(14 * s), color with { W = .7f * on });
                    draw.AddCircleFilled(center, 1.5f * s, DactUi.U32(color with { W = on }), 8);
                }
            x += part.W + gap;
        }
    }

    // ---- Cards: a felt patch with a running stitch inside its edge and snow on top

    internal static void DrawPatchShadow(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
        => draw.AddRectFilled(min + new Vector2(0, 2 * s), max + new Vector2(0, 2 * s), DactUi.U32(Shadow), 10 * s);

    // Snow and buttons reach past a card, whose child window clips them: this is how far the page
    // around the card started last can be seen.
    private static ImRect pageClip;

    // Decorates the card's child window just begun, below its content.
    internal static void DrawPatch(ImRect page, bool visible, float s)
    {
        pageClip = page;
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        draw.PushClipRect(page.Min, page.Max, false);
        if (visible) DrawStitches(draw, min, min + size, s);
        // Always asked for, so cards scrolled out of view do not change their neighbours' drifts.
        DrawDrift(draw, min, size.X, s, visible && size.Y > 24 * s);
        draw.PopClipRect();
    }

    // The button that holds a titled card, on its left edge beside the title.
    internal static void DrawPatchButton(float y, float s)
    {
        var draw = ImGui.GetWindowDrawList();
        var min = new Vector2(ImGui.GetWindowPos().X, y) - new Vector2(8 * s);
        // Some scrolling columns start right at their cards; half a button there looks torn off.
        if (min.X < pageClip.Min.X) return;
        draw.PushClipRect(pageClip.Min, pageClip.Max, false);
        Image(draw, WoodButton, min, s);
        draw.PopClipRect();
    }

    internal static void DrawStitches(ImDrawListPtr draw, Vector2 min, Vector2 max, float s, bool selected = false)
    {
        var inset = new Vector2((selected ? 3 : 5) * s);
        min += inset;
        max -= inset;
        var radius = 6.5f * s;
        if (max.X - min.X < radius * 2 || max.Y - min.Y < radius * 2) return;
        var color = DactUi.U32(selected ? Ice : Thread);
        var thickness = Math.Max(1, (selected ? 1.5f : 1.2f) * s);
        Dashes(draw, new(min.X + radius, min.Y), new(max.X - radius, min.Y), s, color, thickness);
        Dashes(draw, new(min.X + radius, max.Y), new(max.X - radius, max.Y), s, color, thickness);
        Dashes(draw, new(min.X, min.Y + radius), new(min.X, max.Y - radius), s, color, thickness);
        Dashes(draw, new(max.X, min.Y + radius), new(max.X, max.Y - radius), s, color, thickness);
        for (var corner = 0; corner < 4; corner++)
        {
            var center = new Vector2(corner is 0 or 3 ? min.X + radius : max.X - radius, corner < 2 ? min.Y + radius : max.Y - radius);
            var middle = MathF.PI * (1.25f + corner * .5f);
            draw.PathArcTo(center, radius, middle - .42f, middle + .42f, 4);
            draw.PathStroke(color, ImDrawFlags.None, thickness);
        }
    }

    // 5 px stitches with 4 px between them, evened out so a side starts and ends with half a gap.
    private static void Dashes(ImDrawListPtr draw, Vector2 from, Vector2 to, float s, uint color, float thickness)
    {
        var length = Vector2.Distance(from, to);
        var count = Math.Max(1, (int)MathF.Round(length / (9 * s)));
        var step = (to - from) / count;
        // Half-pixel centres keep the thin thread crisp on straight sides.
        var crisp = new Vector2(MathF.Floor(from.X) + .5f - from.X, MathF.Floor(from.Y) + .5f - from.Y);
        for (var i = 0; i < count; i++)
        {
            var start = from + crisp + step * (i + 2f / 9);
            draw.AddLine(start, start + step * (5f / 9), color, thickness);
        }
    }

    internal static void DrawSeam(ImDrawListPtr draw, Vector2 from, Vector2 to, float s)
        => Dashes(draw, from, to, s, DactUi.U32(Thread), Math.Max(1, s));

    private static readonly Part[] Drifts =
        [Snow150A, Snow150B, Snow220A, Snow220B, Snow330A, Snow330B, Snow480A, Snow480B, Snow685A, Snow685B];

    private static int driftFrame;
    private static int driftIndex;

    // Neighbouring cards take turns between the two drifts of their width. The order they are drawn
    // in is stable, so a card keeps its drift while the page scrolls.
    internal static void DrawDrift(ImDrawListPtr draw, Vector2 cardMin, float cardWidth, float s, bool visible = true)
    {
        if (driftFrame != ImGui.GetFrameCount()) (driftFrame, driftIndex) = (ImGui.GetFrameCount(), 0);
        var variant = driftIndex++ % 2;
        var width = cardWidth / s - 12;
        if (!visible || width < 90) return;
        var at = cardMin + new Vector2(6, -7) * s;
        // Very wide cards carry two drifts; one stretched that far would look like a sheet.
        var pieces = width > 820 ? 2 : 1;
        for (var i = 0; i < pieces; i++)
        {
            var target = width / pieces;
            var best = 0;
            for (var k = 0; k < Drifts.Length; k += 2)
                if (Math.Abs(Drifts[k].W - target) < Math.Abs(Drifts[best].W - target)) best = k;
            var part = Drifts[best + (variant + i) % 2];
            Slice(draw, part, 0, 0, part.W, part.H, at + new Vector2(i * target * s, 0), new Vector2(target, part.H) * s, Vector4.One);
        }
    }

    // ---- Controls

    internal enum ButtonLook { Main, Normal, Danger }

    // Paints the button and returns the colour for its caption. contentWidth decides whether the
    // horn toggles at both ends have room beside the caption.
    internal static Vector4 DrawButton(ImDrawListPtr draw, Vector2 min, Vector2 max, ButtonLook look, bool hovered, bool held, bool disabled,
        float contentWidth, float s)
    {
        var (face, over, edge, ink) = look switch
        {
            ButtonLook.Main => (Cream, Rgb(0xFFF8EA), Rgb(0xC9B493), Ink),
            ButtonLook.Danger => (Rgb(0xC23A32), Rgb(0xD5483E), Rgb(0x8A241F), Rgb(0xFFF6EC)),
            _ => (Rgb(0x6B3441), Rgb(0x7D4251), Rgb(0x4A1E2A), Rgb(0xFBF2E4)),
        };
        var alpha = disabled ? .45f : 1;
        var rounding = Math.Min(7 * s, (max.Y - min.Y) * .3f);
        var fill = held ? Vector4.Lerp(face, edge, .45f) : hovered ? over : face;
        if (disabled) draw.AddRectFilled(min, max, DactUi.U32(fill with { W = alpha }), rounding);
        else
        {
            if (hovered) draw.AddRect(min - new Vector2(1.5f * s), max + new Vector2(1.5f * s), DactUi.U32(Ice with { W = .55f }), rounding + 1.5f * s,
                ImDrawFlags.None, 1.5f * s);
            draw.AddRectFilled(min, max, DactUi.U32(edge), rounding);
            draw.AddRectFilled(min, max - new Vector2(0, held ? s : 2 * s), DactUi.U32(fill), rounding);
            draw.AddLine(new(min.X + rounding, min.Y + .5f), new(max.X - rounding, min.Y + .5f),
                DactUi.U32(new Vector4(1, 1, 1, look == ButtonLook.Main ? .6f : .12f)), 1);
        }
        if ((max.X - min.X - contentWidth) * .5f >= 13 * s)
        {
            var toggle = look == ButtonLook.Main ? ToggleMain : Toggle;
            var fit = Math.Min(s, (max.Y - min.Y) / toggle.H);
            var top = min.Y + (max.Y - min.Y - toggle.H * fit) * .5f + (held ? s : 0);
            Image(draw, toggle, new(min.X, top), fit, alpha);
            Image(draw, toggle, new(max.X - toggle.W * fit, top), fit, alpha, flip: true);
        }
        return ink with { W = alpha };
    }

    // How far a slider's cord or a switch's cloth has been knitted, 0..1. Slower than the pompom on
    // purpose: the knob answers at once, and the stitches are seen being made behind it.
    internal static float Knitted(uint id, float target) => Still ? target : DactMotion.Float(id, target, 7);

    // The 34×20 switch: a pompom on a track that is knitted over when on and unravelled when off.
    internal static void DrawToggle(ImDrawListPtr draw, Vector2 min, float on, float knitted, float hover, bool disabled, float s)
    {
        const int columns = 6, rows = 3;
        const float width = 34f / columns, height = 20f / rows;
        var alpha = disabled ? .45f : 1;
        var max = min + new Vector2(34, 20) * s;
        draw.AddRectFilled(min, max, DactUi.U32((Ready ? Well : Vector4.Lerp(Well, Ice, on)) with { W = alpha }), 10 * s);
        void Stitches(float x, float y, float w, float h, float strength = 1)
            => Slice(draw, SwitchCloth, x, y, w, h, min + new Vector2(x, y) * s, new Vector2(w, h) * s, new Vector4(1, 1, 1, alpha * strength));
        // Column by column, turning at each end like the rail's cloth; the last one is still forming.
        var stitches = knitted * columns * rows;
        var whole = (int)stitches;
        var column = whole / rows;
        Stitches(0, 0, column * width, 20);
        for (var i = 0; column < columns && i <= whole % rows; i++)
            Stitches(column * width, (column % 2 == 0 ? i : rows - 1 - i) * height, width, height, i < whole % rows ? 1 : stitches - whole);
        draw.AddRect(min, max, DactUi.U32(Vector4.Lerp(Rim, Rgb(0x7FB6C0), knitted) with { W = alpha }), 10 * s, ImDrawFlags.None, Math.Max(1, s));
        if (hover > .01f) draw.AddRectFilled(min, max, DactUi.U32(new Vector4(1, 1, 1, .1f * hover)), 10 * s);
        DrawPom(draw, min + new Vector2(9 + 16 * on, 10) * s, 1 + .1f * hover, on, alpha, s);
    }

    private static void DrawPom(ImDrawListPtr draw, Vector2 center, float size, float on, float alpha, float s)
    {
        if (!Ready)
        {
            draw.AddCircleFilled(center, 7 * s * size, DactUi.U32(Cream with { W = alpha }), 20);
            return;
        }
        var min = center - new Vector2(9 * s * size);
        Image(draw, PomOff, min, s * size, alpha * (on < 1 ? 1 : 0));
        Image(draw, PomOn, min, s * size, alpha * on);
    }

    // Slider: the part already passed is knitted into cord, the rest is still loose yarn. front is
    // where the knitting has got to: behind the knob it is catching up, past it it is unravelling.
    internal static void DrawSlider(ImDrawListPtr draw, float left, float right, float knob, float front, float y, bool active, float s)
    {
        if (!Ready)
        {
            draw.AddLine(new(knob, y), new(right, y), DactUi.U32(Rgb(0xB23A46)), 4 * s);
            draw.AddLine(new(left, y), new(knob, y), DactUi.U32(Ice), 6 * s);
            DrawPom(draw, new(knob, y), active ? 1.15f : 1, 1, 1, s);
            return;
        }

        const float stitch = 6;
        var stitches = Math.Max(1, (front - left) / (stitch * s));
        var whole = (int)stitches;
        var forming = stitches - whole;
        var end = left + whole * stitch * s;
        // Pixels still to knit (positive) or to unravel (negative); motion fades out with them.
        var gap = (knob - front) / s;

        // Yarn that has just been unravelled keeps the crimp of its stitches for a moment.
        var straight = end;
        var crimp = Math.Clamp((-gap - 1) / 10, 0, 1);
        if (crimp > 0)
        {
            const float wave = 5;
            var from = new Vector2(end, y);
            for (var i = 0; i < 6 && from.X + wave * s <= right; i++)
            {
                var to = from + new Vector2(wave * s, 0);
                var bend = (from + to) * .5f + new Vector2(0, (i % 2 == 0 ? -1 : 1) * 9 * crimp * (1 - i / 8f) * s);
                draw.AddBezierQuadratic(from, bend, to, DactUi.U32(Rgb(0x36101A)), 4.6f * s);
                draw.AddBezierQuadratic(from, bend, to, DactUi.U32(Rgb(0xC24A57)), 3 * s);
                from = to;
            }
            straight = from.X;
        }
        // The loose yarn runs towards the stitches that use it up, and back out when they are undone.
        Tile(draw, Yarn, new(left - 2 * (front - left), y - 2.5f * s), new(straight, y - 2.5f * s), new(right, y + 2.5f * s), new Vector2(s, 5 * s / Yarn.H));
        Tile(draw, Cord, new(left, y - 5 * s), new(left, y - 5 * s), new(end, y + 5 * s), s);

        var working = Math.Clamp((gap - 1) / 4, 0, 1);
        if (working > 0)
        {
            // The stitch being made: its open loop, and the one needle dipping through it.
            var dip = MathF.Sin(forming * MathF.PI) * 2.2f;
            var loop = DactUi.U32(Rgb(0xC6E8EE, working));
            var thick = (1.4f + 1.4f * forming) * s;
            draw.AddLine(new(end, y), new(end + (stitch - .6f) * s, y - 3.4f * s), loop, thick);
            draw.AddLine(new(end, y), new(end + (stitch - .6f) * s, y + 3.4f * s), loop, thick);
            var tip = new Vector2(end + 4.5f * s, y + (2.4f - dip) * s);
            var head = new Vector2(Math.Max(left, tip.X - 16 * s), y - (11 - dip * .6f) * s);
            draw.AddLine(tip, head, DactUi.U32(Rgb(0x5C3616, working)), 3.1f * s);
            draw.AddLine(tip, head, DactUi.U32(Wood with { W = working }), 1.9f * s);
        }
        DrawPom(draw, new(knob, y), active ? 1.15f : 1, 1, 1, s);
    }

    // The cloth of a segmented control on its way to the chosen option, in pixels from the control's left.
    private sealed class Walk
    {
        public float Left, Right, FromLeft, FromRight, Progress = 1, Seconds = 1;
        public int Active, Frame = -10;
    }

    private static readonly Dictionary<uint, Walk> Walks = new();

    // A segmented control's choice walks to the new option: stitches are made at its front and undone
    // at its back, column by column, so the cloth travels while each stitch stays where it was made.
    // No needle or loose end here: on a control this small they only clutter the labels (user request).
    internal static void DrawSegments(ImDrawListPtr draw, uint id, Vector2 min, Vector2 size, float inset,
        float[] lefts, float[] widths, int active, float s)
    {
        if (!Walks.TryGetValue(id, out var walk)) Walks[id] = walk = new();
        var frame = ImGui.GetFrameCount();
        if (Still || frame - walk.Frame > 2) walk.Progress = 1;
        else if (frame != walk.Frame)
        {
            if (active != walk.Active)
            {
                // Clicked again on the way: it turns round, or goes on, from where it has got to.
                (walk.FromLeft, walk.FromRight, walk.Progress) = (walk.Left, walk.Right, 0);
                walk.Seconds = .225f + .075f * Math.Abs(active - walk.Active);
            }
            walk.Progress = Math.Min(1, walk.Progress + ImGui.GetIO().DeltaTime / walk.Seconds);
        }
        walk.Active = active;
        walk.Frame = frame;
        walk.Left = float.Lerp(walk.FromLeft, lefts[active], walk.Progress);
        walk.Right = float.Lerp(walk.FromRight, lefts[active] + widths[active], walk.Progress);

        var top = min.Y + inset;
        var height = size.Y - inset * 2;
        const float stitchWidth = 6.5f;
        // Whole stitches from each option to the next: a cut one would show as a seam in the cloth
        // while it crosses over.
        (float Right, float Stitch) Grid(int option)
        {
            var right = option + 1 < lefts.Length ? lefts[option + 1] : lefts[option] + widths[option];
            var span = right - lefts[option];
            return (right, span / Math.Max(1, MathF.Round(span / (stitchWidth * s))));
        }
        // Tabs of other heights keep their five rows.
        Vector2 Scale(float stitch) => new(stitch / stitchWidth, height / Segment.H);
        if (!Ready)
        {
            draw.AddRectFilled(new(min.X + walk.Left, top), new(min.X + walk.Right, top + height), DactUi.U32(Rgb(0x8A2F40)), 6 * s);
            return;
        }
        if (walk.Progress >= 1)
        {
            var corner = new Vector2(min.X + walk.Left, top);
            Tile(draw, Segment, corner, corner, new(min.X + walk.Right, top + height), Scale(Grid(active).Stitch));
            return;
        }

        const int rows = 5;
        var rowHeight = height / rows;
        var forward = lefts[active] >= walk.FromLeft;
        var (front, back) = forward ? (walk.Right, walk.Left) : (walk.Left, walk.Right);
        // How far an edge has come through the column that starts at x, 0..1, counted along the way.
        float Through(float edge, float x, float stitch) => forward ? (edge - x) / stitch : (x + stitch - edge) / stitch;

        for (var option = 0; option < lefts.Length; option++)
        {
            // Every option has its own grid of stitches, so the cloth ends exactly as it rests there.
            var left = lefts[option];
            var (right, stitch) = Grid(option);
            for (var row = 0; row < rows; row++)
            {
                // Made from the bottom up, undone from the top down.
                float from = float.MaxValue, to = float.MinValue;
                for (var x = left; x < right - .01f; x += stitch)
                {
                    if (Through(front, x, stitch) < (row + 1f) / rows || Through(back, x, stitch) > (rows - 1f - row) / rows) continue;
                    from = Math.Min(from, x);
                    to = Math.Min(right, x + stitch);
                }
                var bottom = top + height - row * rowHeight;
                if (to > from) Tile(draw, Segment, new(min.X + left, top), new(min.X + from, bottom - rowHeight), new(min.X + to, bottom), Scale(stitch));
            }
        }
    }

    // Knitted cloth of any size with the cream-and-ice bottom row that marks a selection.
    internal static void DrawCloth(ImDrawListPtr draw, Vector2 min, Vector2 max, float s)
    {
        var foot = max.Y - ClothFoot.H * s;
        if (!Tile(draw, Cloth, new(min.X, foot), min, new(max.X, foot), s))
        {
            draw.AddRectFilled(min, max, DactUi.U32(Rgb(0x8A2F40)), 6 * s);
            return;
        }
        Tile(draw, ClothFoot, new(min.X, foot), new(min.X, foot), max, s);
    }

    internal enum Yarns { Strong, Medium, Soft, Dim, Healer, HealerSoft }

    // A meter bar woven into the template previews.
    internal static bool DrawBar(ImDrawListPtr draw, Yarns yarn, Vector2 min, Vector2 max, float s) => Tile(draw, yarn switch
    {
        Yarns.Strong => BarStrong,
        Yarns.Medium => BarMedium,
        Yarns.Soft => BarSoft,
        Yarns.Healer => BarHeal,
        Yarns.HealerSoft => BarHealSoft,
        _ => BarDim,
    }, min, min, max, s);

    // Covers the current window's scrollbar grab with a braid; call right after its Begin. ImGui
    // keeps drawing and handling the bar itself, so this only repeats its placement.
    internal static void DrawScrollbar()
    {
        var window = ImGuiP.GetCurrentWindow();
        if (!window.ScrollbarY || !Ready) return;
        var bar = ImGuiP.GetWindowScrollbarRect(window, ImGuiAxis.Y);
        var margin = Math.Clamp(MathF.Floor((bar.Max.X - bar.Min.X - 2) * .5f), 0, 3);
        var length = bar.Max.Y - bar.Min.Y - margin * 2;
        var visible = window.InnerRect.Max.Y - window.InnerRect.Min.Y;
        var content = window.ContentSize.Y + window.WindowPadding.Y * 2;
        if (length <= 0 || content <= visible) return;
        var grab = Math.Clamp(length * visible / content, Math.Min(length, ImGui.GetStyle().GrabMinSize), length);
        var top = bar.Min.Y + margin + Math.Clamp(window.Scroll.Y / Math.Max(1, content - visible), 0, 1) * (length - grab);
        var s = Math.Max(.75f, ImGui.GetFontSize() / 17f);
        var width = Math.Min(8 * s, bar.Max.X - bar.Min.X);
        var left = (bar.Min.X + bar.Max.X - width) * .5f;
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(bar.Min, bar.Max, false);
        draw.AddRectFilled(new(left + width * .25f, bar.Min.Y + margin), new(left + width * .75f, bar.Max.Y - margin), DactUi.U32(Shadow), width * .25f);
        // The braid travels with the grab instead of sliding under it.
        Tile(draw, Scroll, new(left, top), new(left, top), new(left + width, top + grab), width / Scroll.W);
        draw.PopClipRect();
    }

    // ---- Sidebar extras

    private static readonly Vector2[] Bulbs = [new(5.5f, 8.33f), new(14.5f, 7.48f), new(23.5f, 5.7f), new(32.5f, 6.43f), new(41.5f, 8.26f)];

    // A string of five bulbs: lit while the parser runs, a wave of light every 2.4 s. Fewer bulbs
    // leave room for longer translations. Returns the width used.
    internal static float DrawLights(ImDrawListPtr draw, Vector2 min, bool running, int count, float s)
    {
        count = Math.Clamp(count, 1, Bulbs.Length);
        var width = (count * 9 + 2) * s;
        var wire = DactUi.U32(Rgb(0xB8934E, running ? 1 : .6f));
        draw.PushClipRect(min - new Vector2(4 * s), min + new Vector2(width + (count == Bulbs.Length ? 4 * s : 0), 20 * s), true);
        ReadOnlySpan<Vector2> knots = [new(.5f, 3.55f), new(12.5f, 3.89f), new(24.5f, 1.63f), new(38.5f, 3.8f), new(46.5f, 4.29f)];
        ReadOnlySpan<Vector2> pulls = [new(6.5f, 5.1f), new(18.5f, 2.68f), new(30.5f, .58f), new(46.5f, 7.02f)];
        for (var i = 0; i < pulls.Length; i++)
            draw.AddBezierQuadratic(min + knots[i] * s, min + (knots[i] + pulls[i] * 2 + knots[i + 1]) * s / 4, min + knots[i + 1] * s, wire, Math.Max(1, .9f * s));
        for (var i = 0; i < count; i++)
        {
            var center = min + Bulbs[i] * s;
            var wave = Still ? 1 : .5f + .5f * MathF.Cos(Phase((Clock / 2.4 - i / 5.0) * Math.Tau));
            if (running) Slice(draw, Glow, 0, 0, Glow.W, Glow.H, center - new Vector2(6 * s), new Vector2(12 * s), Rgb(0xFFD27A, .8f * (.2f + .8f * wave)));
            draw.AddRectFilled(center - new Vector2(1, 4) * s, center + new Vector2(1, -2) * s, wire);
            for (var k = 0; k < 10; k++)
            {
                var angle = k * MathF.Tau / 10;
                draw.PathLineTo(center + new Vector2(MathF.Cos(angle) * 1.9f, MathF.Sin(angle) * 2.4f) * s);
            }
            draw.PathFillConvex(DactUi.U32(running ? (i % 2 == 1 ? Rgb(0x8FDC9C) : Rgb(0xFFE3A1)) with { W = .55f + .45f * wave } : Rgb(0x7A5560)));
        }
        draw.PopClipRect();
        return width;
    }

    // The deer scene fills what the rail leaves above the footer, or stays away when that is little.
    internal static void DrawMotif(ImDrawListPtr draw, float left, float width, float top, float bottom, float s)
    {
        // The picture's own top 16 px are empty and may reach under the last tab.
        var scale = Math.Min(1, (bottom - top) / s / Motif.H);
        if (scale < .62f) return;
        var size = new Vector2(Motif.W, Motif.H) * scale * s;
        Image(draw, Motif, new(left + (width - size.X) * .5f, bottom - 2 * s - size.Y), scale * s);
    }

    // ---- Skin pictures

    internal static bool DrawThumbnail(ImDrawListPtr draw, Vector2 min, Vector2 size)
    {
        if (!Ready) return false;
        var part = size.Y > 90 ? ThumbLarge : ThumbSmall;
        // Cut the longer side, so the picture keeps its proportions in any frame.
        var scale = Math.Max(size.X / part.W, size.Y / part.H);
        var shown = size / scale;
        draw.AddImageRounded(texture, min, min + size,
            Uv(part, (part.W - shown.X) * .5f, (part.H - shown.Y) * .5f), Uv(part, (part.W + shown.X) * .5f, (part.H + shown.Y) * .5f),
            DactUi.U32(Vector4.One), Math.Max(3, size.Y * .04f));
        return true;
    }
}

// The rail's tabs: hovering knits a cloth over the label's row stitch by stitch, a click knits it
// again in bright red, and leaving unravels it. One instance belongs to one window's rail.
internal sealed class KnitNavigation
{
    private sealed class Cloth
    {
        // Stitches knitted so far, 0..100, of the hover cloth and of the current page's cloth.
        public float Hover, Selected;
        public int Frame = -10;
    }

    private const int Total = KnitSkin.NavStitches;
    private const float KnitSeconds = .75f, DyeSeconds = .5f, RavelSeconds = .35f;

    private readonly Dictionary<int, Cloth> cloths = new();

    // Returns how much of the row is covered, 0..1.
    public float Draw(ImDrawListPtr draw, int index, Vector2 min, float s, bool selected, bool hovered, bool clicked)
    {
        if (!cloths.TryGetValue(index, out var cloth)) cloths[index] = cloth = new();
        var frame = ImGui.GetFrameCount();
        if (KnitSkin.Still || frame - cloth.Frame > 2)
        {
            // Shown for the first time, or motion is off: finished cloth, no knitting.
            cloth.Hover = selected || hovered ? Total : 0;
            cloth.Selected = selected ? Total : 0;
        }
        else if (frame != cloth.Frame)
        {
            if (clicked) cloth.Selected = 0;
            var delta = ImGui.GetIO().DeltaTime * Total;
            cloth.Selected = Math.Clamp(cloth.Selected + (selected ? delta / DyeSeconds : -delta / RavelSeconds), 0, Total);
            // Clicked half way: the hover cloth stops where it is and the red yarn finishes the row.
            if (!selected) cloth.Hover = Math.Clamp(cloth.Hover + (hovered ? delta / KnitSeconds : -delta / RavelSeconds), 0, Total);
            else if (cloth.Selected >= Total) cloth.Hover = Total;
        }
        cloth.Frame = frame;

        // Only one needle or loose end per tab: two of them moving at once read as a tangle.
        if (cloth.Hover > 0 && cloth.Selected < Total)
            KnitSkin.DrawNavigationCloth(draw, min, cloth.Hover, false,
                selected ? KnitSkin.Working.None : hovered ? KnitSkin.Working.Needle
                    : cloth.Hover > cloth.Selected ? KnitSkin.Working.LooseEnd : KnitSkin.Working.None, s);
        if (cloth.Selected > 0)
            KnitSkin.DrawNavigationCloth(draw, min, cloth.Selected, true,
                selected ? KnitSkin.Working.Needle : (hovered ? cloth.Hover >= Total : cloth.Selected >= cloth.Hover)
                    ? KnitSkin.Working.LooseEnd : KnitSkin.Working.None, s);
        return Math.Clamp(Math.Max(cloth.Hover, cloth.Selected) / 20, 0, 1);
    }
}

internal static partial class KnitSkin
{
    private const int NavColumns = 20, NavRows = 5;
    internal const int NavStitches = NavColumns * NavRows;

    internal enum Working { None, Needle, LooseEnd }

    internal static void DrawTabOff(ImDrawListPtr draw, Vector2 min, float s, float alpha) => Image(draw, TabOff, min, s, alpha);

    // The first stitches of a rail tab's cloth: up from the bottom row, turning at each end.
    internal static void DrawNavigationCloth(ImDrawListPtr draw, Vector2 min, float stitches, bool current, Working working, float s)
    {
        const float width = 156, height = 34, cellWidth = width / NavColumns, cellHeight = height / NavRows;
        // The atlas picture has 3 px of cast-off loops above the tab.
        const float loops = 3;
        var part = current ? NavOn : NavHover;
        if (!Ready)
        {
            draw.AddRectFilled(min, min + new Vector2(width, height) * s, DactUi.U32((current ? Rgb(0x8A2F40) : Rgb(0x6B2F3E)) with { W = stitches / NavStitches }), 7 * s);
            return;
        }
        if (stitches >= NavStitches)
        {
            Image(draw, part, min - new Vector2(0, loops * s), s);
            return;
        }

        void Knitted(float x, float y, float w, float h)
            => Slice(draw, part, x, y + loops, w, h, min + new Vector2(x, y) * s, new Vector2(w, h) * s, Vector4.One);
        var whole = (int)stitches;
        var rows = whole / NavColumns;
        var along = whole % NavColumns;
        var backwards = rows % 2 == 1;
        if (rows > 0) Knitted(0, height - rows * cellHeight, width, rows * cellHeight);
        if (along > 0) Knitted(backwards ? width - along * cellWidth : 0, height - (rows + 1) * cellHeight, along * cellWidth, cellHeight);
        if (working == Working.None) return;

        var bright = current ? Rgb(0xE88B93) : Rgb(0xC9707C);
        var direction = backwards ? -1 : 1;
        var cell = min + new Vector2((backwards ? NavColumns - 1 - along : along) * cellWidth, height - (rows + 1) * cellHeight) * s;
        Vector2 At(float x, float y) => cell + new Vector2(x, y) * s;
        if (working == Working.LooseEnd)
        {
            var from = At(cellWidth * .5f, cellHeight * .6f);
            for (var i = 0; i < 5; i++)
            {
                var to = from + new Vector2(direction * 4.8f * s, 0);
                draw.AddBezierQuadratic(from, (from + to) * .5f + new Vector2(0, (i % 2 == 1 ? 4.4f : -4.4f) * s), to, DactUi.U32(bright), 1.5f * s);
                from = to;
            }
            return;
        }

        // The stitch being made: its loop, the yarn trailing behind it and the needle's tip dipping.
        var part01 = stitches - whole;
        var dip = MathF.Sin(part01 * MathF.PI) * 2.2f;
        var loop = DactUi.U32(bright with { W = .95f });
        draw.AddLine(At(1.4f, 1), At(cellWidth * .5f - .6f, cellHeight - .6f), loop, (1.4f + 1.4f * part01) * s);
        draw.AddLine(At(cellWidth - 1.4f, 1), At(cellWidth * .5f + .6f, cellHeight - .6f), loop, (1.4f + 1.4f * part01) * s);
        float cx = cellWidth * .5f, cy = cellHeight * .5f;
        draw.AddBezierQuadratic(At(cx, cy), At(cx + direction * 7, cy + 5 + dip), At(cx + direction * 15, cy + 1 + dip * .6f), DactUi.U32(bright with { W = .9f }), 1.5f * s);
        var tip = At(cx - direction * 1.5f, cy + 1.8f - dip);
        var end = tip + new Vector2(direction * 17, -10.5f - dip * .4f) * s;
        draw.AddLine(tip + new Vector2(0, .3f * s), end + new Vector2(0, .3f * s), DactUi.U32(Rgb(0x5C3616)), 3.1f * s);
        draw.AddLine(tip, end, DactUi.U32(Wood), 1.9f * s);
    }
}
