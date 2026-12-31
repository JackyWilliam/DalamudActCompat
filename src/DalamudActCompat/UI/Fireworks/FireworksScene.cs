using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Fireworks;

// 控制中心的背景：窗外的烟花，窗里的夜空、远处的灯火和水面。
// 每一帧都只由时钟算出来，不保存粒子，所以窗口怎么改大小、停多久再开都不会乱。
internal sealed class FireworksScene(SpriteSheet sheet, LoopClock clock) : IWindowScene
{
    // 设计稿像素。
    private const float HeaderHeight = 48;
    private const float SidebarWidth = 176;
    private const float WaterHeight = 40;
    private const int StarCount = 90;

    private static readonly Vector4 White = Vector4.One;
    private static readonly Vector4 StarColor = FireworksColors.Rgb(0xDCE6FF, .62f);
    private static readonly Vector4 HorizonColor = FireworksColors.Rgb(0xFFC872, .25f);

    private static readonly (float, Vector4)[] Sky =
    [
        (0, FireworksColors.Rgb(0x0D1326)),
        (.62f, FireworksColors.Rgb(0x121A38)),
        (.9f, FireworksColors.Rgb(0x272450)),
        (1, FireworksColors.Rgb(0x4B3560)),
    ];

    private static readonly (float, Vector4)[] Water =
    [
        (0, FireworksColors.Rgb(0x2A2448)),
        (.35f, FireworksColors.Rgb(0x141832)),
        (1, FireworksColors.Rgb(0x0A0F20)),
    ];

    private static readonly (float, Vector4)[] Header =
    [
        (0, FireworksColors.Rgb(0x1C2042)),
        (.24f, FireworksColors.Rgb(0x2B2747)),
        (.5f, FireworksColors.Rgb(0x141C38)),
        (.72f, FireworksColors.Rgb(0x2B2145)),
        (1, FireworksColors.Rgb(0x141C38)),
    ];

    public void DrawBehind(ImDrawListPtr draw, WindowFrame frame)
    {
        clock.Tick(ImGui.GetFrameCount(), ImGui.GetIO().DeltaTime);
        if (!sheet.Ready) return;

        // 烟花最远伸出窗口约 170 像素，放开裁切范围才画得出去。
        var reach = new Vector2(220 * frame.Scale);
        draw.PushClipRect(frame.Min - reach, frame.Max + reach, false);
        DrawRocket(draw, FireworksShow.RightRocket, new Vector2(frame.Max.X + 10 * frame.Scale, Down(frame, .86f)), Down(frame, .25f), frame.Scale);
        DrawRocket(draw, FireworksShow.LeftRocket, new Vector2(frame.Min.X - 28 * frame.Scale, frame.Max.Y + 90 * frame.Scale), Down(frame, .672f), frame.Scale);
        DrawBurst(draw, FireworksShow.TopSmall, TopSmallAt(frame), frame.Scale, 1);
        DrawBurst(draw, FireworksShow.TopGold, TopGoldAt(frame), frame.Scale, 1);
        DrawBurst(draw, FireworksShow.TopRose, TopRoseAt(frame), frame.Scale, 1);
        DrawBurst(draw, FireworksShow.RightIce, new Vector2(frame.Max.X + 6 * frame.Scale, Down(frame, .25f)), frame.Scale, 1);
        DrawBurst(draw, FireworksShow.LeftRose, new Vector2(frame.Min.X - 28 * frame.Scale, Down(frame, .672f)), frame.Scale, 1);
        draw.PopClipRect();
    }

    public void DrawInside(ImDrawListPtr draw, WindowFrame frame)
    {
        var scale = frame.Scale;
        var headerBottom = frame.Min.Y + HeaderHeight * scale;
        var horizon = frame.Max.Y - WaterHeight * scale;

        draw.PushClipRect(frame.Min, frame.Max, false);

        // 夜空要把整个窗口盖满：窗外的烟花画在同一层，伸进窗口的部分靠它挡住。
        GradientFill.Vertical(draw, frame.Min, new Vector2(frame.Max.X, horizon), Sky, frame.Rounding, ImDrawFlags.RoundCornersTop);
        GradientFill.Vertical(draw, new Vector2(frame.Min.X, horizon), frame.Max, Water, frame.Rounding, ImDrawFlags.RoundCornersBottom);
        if (sheet.Ready)
        {
            DrawStars(draw, frame, headerBottom, horizon);
            DrawWaterBursts(draw, frame, headerBottom, horizon);
            DrawHarbour(draw, frame, horizon);
        }
        DrawHeader(draw, frame, headerBottom);

        // 夜空盖住了 ImGui 画的边框，补一条。
        draw.AddRect(frame.Min, frame.Max, DactUi.U32(DactTheme.Palette.Border), frame.Rounding);
        draw.PopClipRect();
    }

    private static float Down(WindowFrame frame, float share) => frame.Min.Y + frame.Size.Y * share;

    private static float Across(WindowFrame frame, float share) => frame.Min.X + frame.Size.X * share;

    private static Vector2 TopSmallAt(WindowFrame frame) => new(Across(frame, .104f), frame.Min.Y - 30 * frame.Scale);

    private static Vector2 TopGoldAt(WindowFrame frame) => new(Across(frame, .2565f), frame.Min.Y - 6 * frame.Scale);

    private static Vector2 TopRoseAt(WindowFrame frame) => new(Across(frame, .709f), frame.Min.Y - 24 * frame.Scale);

    private void DrawBurst(ImDrawListPtr draw, FireworksShow.Burst burst, Vector2 center, float scale, float strength)
    {
        var t = clock.Seconds;
        var haloAlpha = clock.Blend(burst.Halo.Alpha.At(t), 1) * .34f * strength;
        var haloRadius = burst.HaloRadius * clock.Blend(burst.Halo.Scale.At(t), 1) * scale;
        var haloCenter = center + new Vector2(0, burst.HaloDrop * scale);
        sheet.Stretch(draw, FireworksSprites.Halo, haloCenter - new Vector2(haloRadius), haloCenter + new Vector2(haloRadius), burst.Color with { W = haloAlpha });

        DrawLayer(draw, burst.Rays, burst.RaysPose, center, scale, strength);
        DrawLayer(draw, burst.Sparks, burst.SparksPose, center, scale, strength);
    }

    private void DrawLayer(ImDrawListPtr draw, Sprite sprite, FireworksShow.Pose pose, Vector2 center, float scale, float strength)
    {
        var t = clock.Seconds;
        var alpha = clock.Blend(pose.Alpha.At(t), 1) * strength;
        var size = clock.Blend(pose.Scale.At(t), 1);
        var drop = clock.Blend(pose.Drop?.At(t) ?? 0, 0);
        sheet.Place(draw, sprite, center + new Vector2(0, drop * scale), size * scale, White with { W = alpha });
    }

    private void DrawRocket(ImDrawListPtr draw, FireworksShow.Rocket rocket, Vector2 start, float top, float scale)
    {
        // 静止画面里没有升空的光。
        var alpha = clock.Blend(rocket.Alpha.At(clock.Seconds), 0);
        var y = start.Y + (top - start.Y) * rocket.Rise.At(clock.Seconds);
        sheet.Place(draw, FireworksSprites.Rocket, new Vector2(start.X, y), scale, White with { W = alpha });
    }

    private void DrawStars(ImDrawListPtr draw, WindowFrame frame, float top, float horizon)
    {
        // 三组星星各闪各的。
        Span<float> twinkle = [clock.Breathe(.35f, 1, 4), clock.Breathe(.3f, 1, 6, .3f), clock.Breathe(.4f, 1, 3, .6f)];
        for (var i = 0; i < StarCount; i++)
        {
            var at = new Vector2(Across(frame, Noise(i, 1)), top + (horizon - top) * .9f * Noise(i, 2));
            var radius = (.5f + Noise(i, 3) * .7f) * frame.Scale;
            sheet.Stretch(draw, FireworksSprites.Dot, at - new Vector2(radius), at + new Vector2(radius), StarColor with { W = StarColor.W * twinkle[i % 3] });
        }
    }

    private void DrawWaterBursts(ImDrawListPtr draw, WindowFrame frame, float top, float horizon)
    {
        draw.PushClipRect(new Vector2(frame.Min.X, top), new Vector2(frame.Max.X, horizon), true);
        DrawBurst(draw, FireworksShow.WaterIce, new Vector2(Across(frame, .436f), horizon - 53 * frame.Scale), frame.Scale, 1);
        DrawBurst(draw, FireworksShow.WaterGold, new Vector2(Across(frame, .871f), horizon - 78 * frame.Scale), frame.Scale, 1);
        draw.PopClipRect();
    }

    private void DrawHarbour(ImDrawListPtr draw, WindowFrame frame, float horizon)
    {
        var scale = frame.Scale;

        // 倒影只画在内容区：侧栏左下角有版本号和按钮，亮线会压到字。右边让开窗口圆角。
        draw.PushClipRect(new Vector2(frame.Min.X + (SidebarWidth + 6) * scale, horizon), new Vector2(frame.Max.X - 4 * scale, frame.Max.Y - scale), true);
        DrawMirror(draw, FireworksSprites.WaterGoldMirror, Across(frame, .871f) + Sway(3, 4) * scale, horizon, scale, FireworksShow.GoldMirror);
        DrawMirror(draw, FireworksSprites.WaterIceMirror, Across(frame, .436f) + Sway(2.5f, 3, .4f) * scale, horizon, scale, FireworksShow.IceMirror);
        DrawStrip(draw, FireworksSprites.Gleams1, frame, horizon, Sway(1.3f, 4), clock.Breathe(.55f, 1, 3));
        DrawStrip(draw, FireworksSprites.Gleams2, frame, horizon, Sway(1.3f, 3, .5f), clock.Breathe(.5f, 1, 4, .5f));
        draw.PopClipRect();

        var roofs = horizon - FireworksSprites.City.Height * scale;
        DrawStrip(draw, FireworksSprites.City, frame, roofs, 0, 1);
        DrawStrip(draw, FireworksSprites.Lights1, frame, roofs, 0, clock.Breathe(.72f, 1, 6));
        DrawStrip(draw, FireworksSprites.Lights2, frame, roofs, 0, clock.Breathe(.62f, 1, 4, .35f));
        draw.AddRectFilled(new Vector2(frame.Min.X, horizon), new Vector2(frame.Max.X, horizon + Math.Max(1, .7f * scale)), DactUi.U32(HorizonColor));
    }

    private void DrawMirror(ImDrawListPtr draw, Sprite sprite, float centerX, float horizon, float scale, LoopTrack brightness)
    {
        var alpha = clock.Blend(brightness.At(clock.Seconds), 1);
        sheet.Place(draw, sprite, new Vector2(centerX - sprite.Width * .5f * scale, horizon), scale, White with { W = alpha });
    }

    // 横贯窗口的一条，窗口更宽时接着铺。多铺一点，左右晃动时两头不会露空。
    private void DrawStrip(ImDrawListPtr draw, Sprite sprite, WindowFrame frame, float top, float shift, float alpha)
    {
        var left = frame.Min.X + (shift == 0 ? 0 : shift - 4) * frame.Scale;
        sheet.Tile(draw, sprite, left, frame.Max.X + (shift == 0 ? 0 : 4 * frame.Scale), top, frame.Scale, White with { W = alpha });
    }

    private float Sway(float reach, float period, float phase = 0) => clock.Breathe(-reach, reach, period, phase);

    private void DrawHeader(ImDrawListPtr draw, WindowFrame frame, float bottom)
    {
        var scale = frame.Scale;
        GradientFill.Horizontal(draw, frame.Min, new Vector2(frame.Max.X, bottom), Header, frame.Rounding, ImDrawFlags.RoundCornersTop);
        if (!sheet.Ready) return;

        // 窗外那两朵接着炸进标题栏，压暗一些，不和标题、按钮抢。
        draw.PushClipRect(frame.Min, new Vector2(frame.Max.X, bottom), true);
        DrawBurst(draw, FireworksShow.TopGold, TopGoldAt(frame), scale, .6f);
        DrawBurst(draw, FireworksShow.TopRose, TopRoseAt(frame), scale, .6f);
        draw.PopClipRect();

        // 标题下的光点，和从左走到右的一道光。
        var bandTop = bottom - FireworksSprites.Band.Height * .5f * scale;
        sheet.Tile(draw, FireworksSprites.Band, frame.Min.X, frame.Max.X, bandTop, scale, White);
        var width = 160 * scale;
        var x = frame.Min.X - width + (frame.Size.X + width) * (clock.Seconds / FireworksShow.LoopSeconds);
        var half = 1.6f * scale;
        draw.PushClipRect(new Vector2(frame.Min.X, bandTop), new Vector2(frame.Max.X, bottom + 4 * scale), true);
        sheet.Stretch(draw, FireworksSprites.Sheen, new Vector2(x, bottom - half), new Vector2(x + width, bottom + half), FireworksColors.Spark with { W = 1 - clock.Rest });
        draw.PopClipRect();
    }

    // 固定的伪随机：同一颗星每帧都在同一个地方。
    private static float Noise(int index, int salt)
    {
        var value = unchecked((uint)(index * 374761393 + salt * 668265263));
        value = (value ^ (value >> 13)) * 1274126177u;
        return ((value ^ (value >> 16)) & 0xffff) / 65535f;
    }
}
