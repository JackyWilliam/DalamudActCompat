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

// 当前标签下的一道流光：尾巴一直在，亮点沿着它往前走，头上的光呼吸。
internal sealed class FireworksTabLight(SpriteSheet sheet, LoopClock clock, ControlGlow glow) : ITabLight
{
    public void Draw(ImDrawListPtr draw, Vector2 min, float height, float scale)
    {
        var start = new Vector2(min.X + 25 * scale, min.Y + height - 7 * scale);
        var top = start - new Vector2(0, FireworksSprites.Tail.Height * .5f * scale);
        var head = start + new Vector2(FireworksSprites.Tail.Width * scale, 0);

        sheet.Place(draw, FireworksSprites.Tail, top, scale, Vector4.One);
        sheet.Place(draw, FireworksSprites.TailSparks, top, scale, Vector4.One with { W = clock.Breathe(.45f, 1, 3) });
        if (clock.Sweep(4, .2f, 2) is { } at)
        {
            var half = new Vector2(0, scale);
            glow.Sweep(draw, start - half, head + half, 34 * scale, at, FireworksColors.Spark);
        }
        glow.Dot(draw, head, 13 * scale, FireworksColors.Ember with { W = clock.Breathe(.4f, 1, 4, .55f) });
        draw.AddCircleFilled(head, 1.7f * scale, DactUi.U32(Vector4.One), 10);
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
