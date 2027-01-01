using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Fireworks;

// 控件外面的一圈柔光和从左扫到右的一道光，几种控件共用。
internal sealed class ControlGlow(SpriteSheet sheet, LoopClock clock)
{
    // 光晕图四周 20 像素是渐隐的边，图里实心部分的边正好压在控件的边上。
    private const float Edge = 20;

    // spread 是光晕伸出控件多远。
    public void Around(ImDrawListPtr draw, Vector2 min, Vector2 max, float spread, float scale, Vector4 color)
    {
        var grow = new Vector2(spread * scale);
        LooseClip.Push(draw, grow.X);
        sheet.NineSlice(draw, FireworksSprites.GlowBox, Edge, min - grow, max + grow, spread / Edge * scale, color);
        draw.PopClipRect();
    }

    public void Dot(ImDrawListPtr draw, Vector2 center, float radius, Vector4 color)
        => sheet.Stretch(draw, FireworksSprites.Glow, center - new Vector2(radius), center + new Vector2(radius), color);

    // 只画在 min..max 里面。at 是 0..1，由时钟给出。
    public void Sweep(ImDrawListPtr draw, Vector2 min, Vector2 max, float width, float at, Vector4 color)
    {
        var x = min.X - width + (max.X - min.X + width) * at;
        draw.PushClipRect(min, max, true);
        sheet.Stretch(draw, FireworksSprites.Sheen, new Vector2(x, min.Y), new Vector2(x + width, max.Y), color with { W = color.W * (1 - clock.Rest) });
        draw.PopClipRect();
    }
}

internal sealed class FireworksButtons(LoopClock clock, ControlGlow glow) : IButtonArt
{
    private const float Rounding = 6;

    public Vector4 Draw(ImDrawListPtr draw, in ButtonFace face)
    {
        var palette = DactTheme.Palette;
        var alpha = face.Disabled ? .5f : 1;
        var (fill, rim, ink) = face.Kind switch
        {
            ButtonKind.Primary => (FireworksColors.Primary, Vector4.Zero, FireworksColors.PrimaryInk),
            ButtonKind.Danger => (FireworksColors.Danger, FireworksColors.DangerRim, FireworksColors.DangerInk),
            ButtonKind.Ghost => (palette.Text with { W = 0 }, Vector4.Zero, palette.Accent),
            _ => (FireworksColors.Button, face.Hovered ? palette.Gold : FireworksColors.Rim, palette.Text),
        };

        // 悬停提亮，按下压暗。文字按钮没有底色，悬停时才出现一层淡底。
        var lit = face.Hovered && !face.Held;
        if (face.Kind == ButtonKind.Ghost) fill = palette.Text with { W = face.Held ? .06f : lit ? .12f : 0 };
        else fill = Vector4.Lerp(fill, face.Held ? Vector4.UnitW : Vector4.One, face.Held ? .2f : lit ? .12f : 0);
        fill = DactMotion.Color(face.Id, fill, DactMotion.Fast);
        rim = DactMotion.Color(face.Id + 1, rim, DactMotion.Fast);

        // 点不了的主要按钮不发光，免得看着像能点。
        var glows = face.Kind == ButtonKind.Primary && !face.Disabled;
        if (glows && !face.Held)
        {
            var strength = face.Hovered ? clock.Breathe(.65f, 1, 6) : clock.Breathe(.35f, .8f, 6);
            glow.Around(draw, face.Min, face.Max, 15, face.Scale, FireworksColors.Primary with { W = strength });
        }
        if (fill.W > .003f) draw.AddRectFilled(face.Min, face.Max, DactUi.U32(fill with { W = fill.W * alpha }), Rounding * face.Scale);
        if (glows && clock.Sweep(6, 1.2f, 1.4f) is { } at)
        {
            // 四角是圆的，光往里收一点才不会露到外面。文字在它之后画，不会被盖住。
            var inset = new Vector2(2 * face.Scale, 0);
            glow.Sweep(draw, face.Min + inset, face.Max - inset, 44 * face.Scale, at, Vector4.One with { W = .5f });
        }
        if (rim.W > .003f) draw.AddRect(face.Min, face.Max, DactUi.U32(rim with { W = rim.W * alpha }), Rounding * face.Scale, ImDrawFlags.None, Math.Max(1, face.Scale));
        return ink;
    }
}

internal sealed class FireworksToggles(LoopClock clock, ControlGlow glow) : IToggleArt
{
    public void Draw(ImDrawListPtr draw, Vector2 min, float on, float hover, bool disabled, float scale)
    {
        var palette = DactTheme.Palette;
        var size = new Vector2(34, 20) * scale;
        var alpha = disabled ? .45f : 1;

        if (!disabled) glow.Around(draw, min, min + size, 11, scale, palette.Accent with { W = on * clock.Breathe(.3f, .75f, 4) });
        draw.AddRectFilled(min, min + size, DactUi.U32(Vector4.Lerp(palette.Hover, palette.Accent, on) with { W = alpha }), 10 * scale);
        if (on < .99f) draw.AddRect(min, min + size, DactUi.U32(FireworksColors.Rim with { W = (1 - on) * alpha }), 10 * scale, ImDrawFlags.None, Math.Max(1, scale));
        if (on > .99f && !disabled && clock.Sweep(4, .6f, 1.1f) is { } at)
        {
            var inset = new Vector2(3 * scale, 0);
            glow.Sweep(draw, min + inset, min + size - inset, 20 * scale, at, Vector4.One with { W = .6f });
        }
        if (hover > .01f) draw.AddRectFilled(min, min + size, DactUi.U32(palette.Text with { W = .1f * hover * alpha }), 10 * scale);

        var knob = min + new Vector2((10 + 14 * on) * scale, size.Y * .5f);
        draw.AddCircleFilled(knob, (7 + hover) * scale, DactUi.U32(Vector4.Lerp(palette.Muted, palette.Surface, on) with { W = alpha }), 20);
    }
}

internal sealed class FireworksSliders(LoopClock clock, ControlGlow glow) : ISliderArt
{
    public void Draw(ImDrawListPtr draw, in SliderFace face)
    {
        var palette = DactTheme.Palette;
        var half = 2 * face.Scale;
        var knob = new Vector2(face.KnobX, face.CenterY);
        var railMin = new Vector2(face.Left, face.CenterY - half);
        var litMax = new Vector2(Math.Max(face.Left + 6 * face.Scale, face.KnobX), face.CenterY + half);

        draw.AddRectFilled(railMin, new Vector2(face.Right, face.CenterY + half), DactUi.U32(palette.Border), half);
        draw.AddRectFilled(railMin, litMax, DactUi.U32(palette.Accent), half);
        if (clock.Sweep(4, .4f, 1.4f) is { } at) glow.Sweep(draw, railMin, litMax, 22 * face.Scale, at, Vector4.One with { W = .8f });
        glow.Dot(draw, knob, 19 * face.Scale, palette.Accent with { W = clock.Breathe(.35f, .85f, 4) });
        draw.AddCircleFilled(knob, (face.Active ? 8 : 7) * face.Scale, DactUi.U32(palette.Text), 20);
    }
}

// 标签下的一道流光：从左往右划出来，火星从头上迸出来往后飘，亮点沿着它往前走，头上的光呼吸。
internal sealed class FireworksTabLight(SpriteSheet sheet, LoopClock clock, ControlGlow glow) : ITabLight
{
    // 静止图的亮度，和设计稿的静态画面一致。
    private const float RestingSparks = .725f;

    private readonly Dictionary<uint, (TabLine Line, int Frame)> lines = [];

    public void Draw(ImDrawListPtr draw, in TabFace face)
    {
        var line = Advance(face);
        if (line.Reach <= 0) return;

        var scale = face.Scale;
        var start = new Vector2(face.Min.X + 25 * scale, face.Min.Y + face.Height - 7 * scale);
        var half = new Vector2(0, FireworksSprites.Tail.Height * .5f * scale);
        var length = FireworksSprites.Tail.Width * line.Reach;
        var head = start + new Vector2(length * scale, 0);

        // 刚冒头时淡入，悬停的一小段比划满的暗一些。
        var full = line.Fullness;
        var light = Math.Min(1, line.Reach / .1f) * (.7f + .3f * full);

        // 整条尾巴跟着亮头一起拉长。只露出左边一截的话，那一截本来就是透明的，看不见。
        sheet.Stretch(draw, FireworksSprites.Tail, start - half, head + half, Vector4.One with { W = light });

        // 战斗中停下来时，飞着的火星淡出，换成画好的静止图，不会定在半空。
        sheet.Place(draw, FireworksSprites.TailSparks, start - half, scale, Vector4.One with { W = RestingSparks * clock.Rest * full });
        DrawSparks(draw, head, length, full, scale);

        if (clock.Sweep(4, .2f, 2) is { } at)
        {
            var thin = new Vector2(0, scale);
            glow.Sweep(draw, start - thin, head + thin, 34 * scale, at, FireworksColors.Spark with { W = full });
        }
        glow.Dot(draw, head, (8 + 5 * full) * scale, FireworksColors.Ember with { W = light * clock.Breathe(.4f, 1, 4, .55f) });
        draw.AddCircleFilled(head, (1.3f + .4f * full) * scale, DactUi.U32(Vector4.One with { W = light }), 10);
    }

    private TabLine Advance(in TabFace face)
    {
        var frame = ImGui.GetFrameCount();

        // 窗口关过再打开、或换过皮肤，都从头开始，不接着很久以前的动画。
        var line = lines.TryGetValue(face.Id, out var known) && frame - known.Frame <= 1 ? known.Line : new TabLine(face.Active);
        if (DactMotion.Disabled) line.Settle(face.Active, face.Hovered);
        else line.Advance(face.Active, face.Hovered, ImGui.GetIO().DeltaTime);

        lines[face.Id] = (line, frame);
        return line;
    }

    // length 是线现在有多长，飘出线外的火星不画。
    private void DrawSparks(ImDrawListPtr draw, Vector2 head, float length, float strength, float scale)
    {
        var playing = (1 - clock.Rest) * strength;
        if (playing <= 0) return;

        for (var i = 0; i < TabSparks.Count; i++)
        {
            var spark = TabSparks.At(i, clock.Seconds);
            if (spark.Alpha <= 0 || spark.Back > length) continue;

            // 刚迸出来接近白色，飘远了变成金色。
            var center = head + new Vector2(-spark.Back, spark.Drop) * scale;
            var color = Vector4.Lerp(FireworksColors.Spark, FireworksColors.Cinder, spark.Age);
            var alpha = spark.Alpha * playing;

            // 光晕和亮点都取自皮肤的图集，整簇火星只占一次绘制。
            glow.Dot(draw, center, spark.Radius * 4.5f * scale, FireworksColors.Ember with { W = .45f * alpha });
            var radius = new Vector2(spark.Radius * 1.5f * scale);
            sheet.Stretch(draw, FireworksSprites.Dot, center - radius, center + radius, color with { W = alpha });
        }
    }
}

internal sealed class FireworksLamp(LoopClock clock, ControlGlow glow) : ILampLight
{
    public void Draw(ImDrawListPtr draw, Vector2 center, bool running, float scale)
    {
        // 停止时不亮，只剩一个灰点。
        if (running) glow.Dot(draw, center, 16 * scale, DactTheme.Palette.Accent with { W = clock.Breathe(.25f, 1, 3) });
    }
}

internal sealed class FireworksCardMark(SpriteSheet sheet) : ICardMark
{
    public void Draw(ImDrawListPtr draw, Vector2 center, float scale)
    {
        // 标记骑在卡片左边框上，有一半在卡片外面。
        LooseClip.Push(draw, FireworksSprites.Mark.Width * .5f * scale);
        sheet.Place(draw, FireworksSprites.Mark, center - FireworksSprites.Mark.Size * .5f * scale, scale, Vector4.One);
        draw.PopClipRect();
    }
}

internal sealed class FireworksThumbnail(SpriteSheet sheet) : ISkinThumbnail
{
    public bool Draw(ImDrawListPtr draw, Vector2 min, Vector2 size)
    {
        if (!sheet.Ready) return false;

        // 小卡片用线条更少更粗的那张，大图缩下来会糊。
        var sprite = size.X < 150 * DactUi.S ? FireworksSprites.ThumbSmall : FireworksSprites.ThumbLarge;
        sheet.Stretch(draw, sprite, min, min + size, Vector4.One);
        return true;
    }
}
