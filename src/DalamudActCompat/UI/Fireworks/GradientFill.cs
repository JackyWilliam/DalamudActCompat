using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Fireworks;

// 多段渐变。ImGui 自带的渐变矩形没有圆角，所以圆角那一段先用普通圆角矩形画，再按位置给顶点上色。
internal static class GradientFill
{
    // 从上到下。stops 的 At 是 0..1，要从 0 到 1 排好；corners 指定哪些角是圆的。
    public static void Vertical(ImDrawListPtr draw, Vector2 min, Vector2 max, ReadOnlySpan<(float At, Vector4 Color)> stops, float rounding, ImDrawFlags corners)
        => Fill(draw, min, max, stops, rounding, corners, vertical: true);

    // 从左到右。
    public static void Horizontal(ImDrawListPtr draw, Vector2 min, Vector2 max, ReadOnlySpan<(float At, Vector4 Color)> stops, float rounding, ImDrawFlags corners)
        => Fill(draw, min, max, stops, rounding, corners, vertical: false);

    private static void Fill(ImDrawListPtr draw, Vector2 min, Vector2 max, ReadOnlySpan<(float At, Vector4 Color)> stops, float rounding, ImDrawFlags corners, bool vertical)
    {
        if (max.X <= min.X || max.Y <= min.Y) return;
        var size = max - min;
        var last = stops.Length - 2;

        // 先画两头带圆角的，再画中间。圆角矩形的边有半透明的抗锯齿，中间段往外多盖 1 像素才没有缝。
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i <= last; i++)
            {
                var ends = EndCorners(i == 0, i == last, corners, vertical);
                var rounded = rounding > 0 && ends != ImDrawFlags.RoundCornersNone;
                if (rounded != (pass == 0)) continue;

                var from = stops[i];
                var to = stops[i + 1];
                var start = vertical ? new Vector2(min.X, min.Y + size.Y * from.At) : new Vector2(min.X + size.X * from.At, min.Y);
                var end = vertical ? new Vector2(max.X, min.Y + size.Y * to.At) : new Vector2(min.X + size.X * to.At, max.Y);
                if (rounded)
                {
                    Rounded(draw, start, end, from.Color, to.Color, rounding, ends, vertical);
                    continue;
                }

                var overlap = vertical ? new Vector2(0, 1) : new Vector2(1, 0);
                if (i > 0) start -= overlap;
                if (i < last) end += overlap;
                var a = DactUi.U32(from.Color);
                var b = DactUi.U32(to.Color);
                draw.AddRectFilledMultiColor(start, end, a, vertical ? a : b, b, vertical ? b : a);
            }
        }
    }

    // 只有整块渐变的第一段和最后一段可能碰到窗口的圆角。
    private static ImDrawFlags EndCorners(bool first, bool last, ImDrawFlags corners, bool vertical)
    {
        var near = vertical ? ImDrawFlags.RoundCornersTop : ImDrawFlags.RoundCornersLeft;
        var far = vertical ? ImDrawFlags.RoundCornersBottom : ImDrawFlags.RoundCornersRight;
        var kept = ImDrawFlags.None;
        if (first) kept |= corners & near;
        if (last) kept |= corners & far;
        return kept == ImDrawFlags.None ? ImDrawFlags.RoundCornersNone : kept;
    }

    private static void Rounded(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 from, Vector4 to, float rounding, ImDrawFlags corners, bool vertical)
    {
        var first = draw.VtxBuffer.Size;
        draw.AddRectFilled(min, max, DactUi.U32(Vector4.One), rounding, corners);
        for (var i = first; i < draw.VtxBuffer.Size; i++)
        {
            var vertex = draw.VtxBuffer[i];
            var t = vertical ? (vertex.Pos.Y - min.Y) / (max.Y - min.Y) : (vertex.Pos.X - min.X) / (max.X - min.X);
            var color = Vector4.Lerp(from, to, Math.Clamp(t, 0, 1));
            // 保留抗锯齿边缘和窗口淡入淡出的透明度。
            color.W *= (vertex.Col >> 24) / 255f;
            vertex.Col = ImGui.ColorConvertFloat4ToU32(color);
            draw.VtxBuffer[i] = vertex;
        }
    }
}
