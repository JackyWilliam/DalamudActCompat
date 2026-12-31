using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Fireworks;

// 图集里的一块。X、Y 是图集像素，其余是设计稿像素；Pivot 是缩放时绕着转的点。
internal readonly record struct Sprite(float X, float Y, float Width, float Height, float PivotX, float PivotY)
{
    public Vector2 Size => new(Width, Height);

    public Vector2 Pivot => new(PivotX, PivotY);
}

// 把图集里的部件画到界面上。只管取图和贴图坐标，不知道画的是什么。
internal sealed class SpriteSheet(Func<IDalamudTextureWrap?> source, Vector2 atlasSize)
{
    // 图集是设计稿的两倍像素。
    private const float AtlasScale = 2;

    private int frame = -1;
    private bool ready;
    private ImTextureID texture;

    // 每帧都要取一次贴图：约 2 秒不用，卫月就会把它从显存里放掉。
    public bool Ready
    {
        get
        {
            var current = ImGui.GetFrameCount();
            if (current == frame) return ready;
            frame = current;

            var wrap = source();
            ready = wrap is not null;
            if (wrap is not null) texture = wrap.Handle;
            return ready;
        }
    }

    // 以 Pivot 对准 at，按 scale 缩放。
    public void Place(ImDrawListPtr draw, Sprite sprite, Vector2 at, float scale, Vector4 tint)
    {
        var min = at - sprite.Pivot * scale;
        Stretch(draw, sprite, min, min + sprite.Size * scale, tint);
    }

    // 整块拉伸到指定的矩形。
    public void Stretch(ImDrawListPtr draw, Sprite sprite, Vector2 min, Vector2 max, Vector4 tint)
        => Slice(draw, sprite, Vector2.Zero, sprite.Size, min, max, tint);

    // 横向一段段铺满 left..right，最后一段裁掉而不是压扁。
    public void Tile(ImDrawListPtr draw, Sprite sprite, float left, float right, float top, float scale, Vector4 tint)
    {
        var step = sprite.Width * scale;
        for (var x = left; x < right; x += step)
        {
            var end = Math.Min(x + step, right);
            var part = new Vector2((end - x) / scale, sprite.Height);
            Slice(draw, sprite, Vector2.Zero, part, new Vector2(x, top), new Vector2(end, top + sprite.Height * scale), tint);
        }
    }

    // 九宫格：四边的 edge 不变形，中间拉伸。用来画任意大小控件外面的光晕。
    public void NineSlice(ImDrawListPtr draw, Sprite sprite, float edge, Vector2 min, Vector2 max, float scale, Vector4 tint)
    {
        var border = Math.Min(edge * scale, Math.Min(max.X - min.X, max.Y - min.Y) * .5f);
        Span<float> sourceX = [0, edge, sprite.Width - edge, sprite.Width];
        Span<float> sourceY = [0, edge, sprite.Height - edge, sprite.Height];
        Span<float> targetX = [min.X, min.X + border, max.X - border, max.X];
        Span<float> targetY = [min.Y, min.Y + border, max.Y - border, max.Y];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                Slice(draw, sprite,
                    new Vector2(sourceX[column], sourceY[row]), new Vector2(sourceX[column + 1], sourceY[row + 1]),
                    new Vector2(targetX[column], targetY[row]), new Vector2(targetX[column + 1], targetY[row + 1]), tint);
            }
        }
    }

    private void Slice(ImDrawListPtr draw, Sprite sprite, Vector2 from, Vector2 to, Vector2 min, Vector2 max, Vector4 tint)
    {
        // 看不见的不提交，省掉一次混合。
        if (!Ready || tint.W <= .003f || max.X <= min.X || max.Y <= min.Y) return;
        var origin = new Vector2(sprite.X, sprite.Y);
        draw.AddImage(texture, min, max, (origin + from * AtlasScale) / atlasSize, (origin + to * AtlasScale) / atlasSize, DactUi.U32(tint));
    }
}
