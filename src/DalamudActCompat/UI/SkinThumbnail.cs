using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// The control center in miniature (tools/ui-redesign/skins.js thumb): title bar, sidebar, one
// card and one button in a skin's own colours and art. One drawing serves the tiles, the large
// preview and the settings card, so every measure is a share of the given size.
internal static class SkinThumbnail
{
    // Width over height of the design's 98×58 tile; the large preview keeps the same shape.
    public const float Aspect = 98f / 58;

    // skinId null: the skin is undiscovered, and the picture must not hint at its palette.
    public static void Draw(ImDrawListPtr draw, string? skinId, Vector2 min, Vector2 size)
    {
        var max = min + size;
        draw.PushClipRect(min, max, true);
        if (skinId is null) DrawMystery(draw, min, size);
        else if (DactTheme.For(skinId).Decor?.Thumbnail?.Draw(draw, min, size) == true)
        {
            // 皮肤自己画好了。
        }
        else if (DactTheme.For(skinId).Vapor) VaporMacSkin.DrawThumbnail(draw, min, size);
        else if (!DactTheme.For(skinId).Knit || !KnitSkin.DrawThumbnail(draw, min, size)) DrawSkin(draw, DactTheme.For(skinId), min, max);
        draw.PopClipRect();
    }

    private static void DrawMystery(ImDrawListPtr draw, Vector2 min, Vector2 size)
    {
        var palette = DactTheme.Palette;
        var center = min + size * .5f;
        draw.AddRectFilled(min, min + size, DactUi.U32(palette.Hover with { W = palette.Hover.W * .6f }), Rounding(size.Y));
        draw.AddCircle(center, size.Y * .38f, DactUi.U32(palette.Border with { W = palette.Border.W * .6f }), 40);
        // The help icon is a question mark inside a ring; its ring stands for the design's inner one.
        var icon = size.Y * .72f;
        DactIcons.Draw(draw, "help", center - new Vector2(icon * .5f), icon, palette.Accent);
    }

    private static void DrawSkin(ImDrawListPtr draw, SkinPalette palette, Vector2 min, Vector2 max)
    {
        var w = max.X - min.X;
        var h = max.Y - min.Y;
        var rounding = Rounding(h);
        var titleHeight = h * .17f;
        var sidebar = w * .24f;
        var pad = w * .04f;
        var plate = palette.Ultimate;
        var game = palette.Light ? DactTheme.GameAssets : null;
        var unit = h / 190f;
        uint Tint(Vector4 color, float alpha = 1) => DactUi.U32(color with { W = color.W * alpha });

        // ---- Window
        if (palette.Rain) RainWindowRenderer.Draw(draw, min, max, unit, ImGui.GetTime());
        else if (palette.Glass)
        {
            // Glass only reads as glass with something behind it; a tile sits on a flat card.
            Gradient(draw, min, max, new(.353f, .655f, .878f, 1), new(.906f, .843f, .698f, 1), rounding);
            DactTheme.DrawGlassSurface(draw, min, max, rounding, palette.Surface with { W = .5f });
        }
        else if (game?.Window(min, max, unit) != true)
        {
            draw.AddRectFilled(min, max, Tint(palette.Surface), rounding);
            draw.AddRect(min, max, Tint(palette.Border), rounding);
        }

        // ---- Title bar
        var titleLeft = min.X + pad + titleHeight * .8f;
        if (plate is not null)
        {
            var barBottom = min.Y + titleHeight;
            UltimateSkins.DrawTitle(draw, min, new Vector2(max.X, barBottom), rounding, plate);
            var band = Math.Max(1.5f, h * .025f);
            // The nameplate's lace turns to noise below half size; small tiles show its frame line.
            if (band >= 3) UltimateSkins.DrawBand(draw, new Vector2(min.X, barBottom), new Vector2(max.X, barBottom + band), plate, band / 6);
            else
            {
                draw.AddRectFilled(new Vector2(min.X, barBottom), new Vector2(max.X, barBottom + band), Tint(plate.Groove));
                draw.AddLine(new Vector2(min.X, barBottom + band * .5f), new Vector2(max.X, barBottom + band * .5f), Tint(plate.Frame));
            }
            // Some emblems reach past their circle, so they stay clear of the corner and the title.
            var emblem = titleHeight * .9f;
            UltimateSkins.DrawEmblem(draw, new Vector2(min.X + pad * .6f + emblem * .5f, min.Y + titleHeight * .5f), emblem, plate);
            titleLeft = min.X + pad * 1.4f + emblem;
        }
        else draw.AddCircleFilled(new Vector2(min.X + pad + titleHeight * .3f, min.Y + titleHeight * .5f), titleHeight * .18f, Tint(palette.Accent), 16);
        Bar(draw, new Vector2(titleLeft, min.Y + titleHeight * .39f), w * .2f, titleHeight * .22f, Tint(palette.Text, .55f));

        // ---- Sidebar, first item current
        // The game's window sprite ends in a rim and a transparent shadow above the picture's edge.
        var floor = max.Y - (game is null ? 0 : 16 * unit);
        draw.AddLine(new Vector2(min.X + sidebar, min.Y + titleHeight), new Vector2(min.X + sidebar, floor), Tint(palette.Border, .55f));
        var itemHeight = h * .1f;
        for (var i = 0; i < 3; i++)
        {
            var top = min.Y + titleHeight + h * (.07f + i * .13f);
            if (i == 0)
            {
                var itemMin = new Vector2(min.X + pad * .6f, top);
                var itemMax = new Vector2(min.X + sidebar - pad * .6f, top + itemHeight);
                if (palette.Light)
                {
                    // 艾欧泽亚's sidebar marks the current page with the game's golden glow.
                    var glow = new Vector4(.99f, .73f, .35f, .95f);
                    draw.AddRectFilledMultiColor(itemMin, itemMax, Tint(glow), Tint(glow, 0), Tint(glow, 0), Tint(glow));
                }
                else draw.AddRectFilled(itemMin, itemMax, palette.Glass ? Tint(Vector4.One, .6f) : Tint(palette.Hover), itemHeight * (palette.Glass ? .5f : .3f));
            }
            Bar(draw, new Vector2(min.X + pad * 1.4f, top + itemHeight * .38f), sidebar * (i == 0 ? .5f : .42f), itemHeight * .24f,
                i == 0 ? Tint(palette.Accent) : Tint(palette.Muted, .6f));
        }

        // ---- Card with three rows
        var card = new Vector2(min.X + sidebar + pad, min.Y + titleHeight + pad + (plate is null ? 0 : h * .02f));
        var cardSize = new Vector2(w - sidebar - pad * 2, h * .36f);
        if (!palette.Rain) draw.AddRectFilled(card, card + cardSize, Tint(palette.Raised), rounding * .8f);
        draw.AddRect(card, card + cardSize, palette.Glass ? Tint(Vector4.One, .8f) : Tint(palette.Border, .75f), rounding * .8f);
        for (var i = 0; i < 3; i++)
        {
            var y = card.Y + cardSize.Y * (.22f + i * .26f);
            var ink = i == 0 ? palette.Accent : palette.Muted;
            draw.AddCircleFilled(new Vector2(card.X + cardSize.X * .07f, y), cardSize.Y * .055f, Tint(ink), 12);
            Bar(draw, new Vector2(card.X + cardSize.X * .13f, y - cardSize.Y * .04f), cardSize.X * (i == 0 ? .7f : .48f), cardSize.Y * .08f, Tint(ink, i == 0 ? 1 : .55f));
        }
        if (plate is not null) UltimateSkins.DrawCardMark(draw, new Vector2(card.X, card.Y + cardSize.Y * .22f), unit * 2, plate);

        // ---- Button
        var button = new Vector2(card.X, card.Y + cardSize.Y + pad * 1.2f);
        var buttonMax = button + new Vector2(cardSize.X * .42f, h * .13f);
        var buttonHeight = buttonMax.Y - button.Y;
        if (plate is not null)
            UltimateSkins.DrawButton(draw, button, buttonMax, UltimateSkins.ButtonLook.Open, false, false, true, plate, buttonHeight / 30);
        else if (palette.Glass)
        {
            draw.AddRectFilled(button, buttonMax, Tint(Vector4.One, .6f), buttonHeight * .5f);
            draw.AddRect(button, buttonMax, Tint(Vector4.One, .95f), buttonHeight * .5f);
        }
        else if (game?.Button(button, buttonMax, false, false) != true)
        {
            draw.AddRectFilled(button, buttonMax, DactUi.U32(Vector4.Lerp(palette.Hover, palette.Accent, .33f) with { W = 1 }), buttonHeight * .18f);
            if (palette != DactTheme.For(SkinCatalog.Default))
                draw.AddRect(button, buttonMax, DactUi.U32(Vector4.Lerp(palette.Border, palette.Accent, .45f) with { W = 1 }), buttonHeight * .18f);
        }
        // The game's button sprite ends in a transparent shadow, so its face sits a little higher.
        Bar(draw, button + new Vector2((buttonMax.X - button.X) * .25f, buttonHeight * (game is null ? .4f : .34f)), (buttonMax.X - button.X) * .5f, buttonHeight * .2f,
            palette.Glass ? Tint(palette.Text, .85f) : Tint(Vector4.One, .85f));
    }

    private static float Rounding(float height) => Math.Max(3, height * .07f);

    // A line of "text". Never thinner than a pixel, or small tiles would lose it to anti-aliasing.
    private static void Bar(ImDrawListPtr draw, Vector2 min, float width, float height, uint color)
    {
        height = Math.Max(1, height);
        draw.AddRectFilled(min, min + new Vector2(width, height), color, height * .5f);
    }

    // AddRectFilledMultiColor has square corners, so a rounded fill gets its vertices tinted by height.
    private static void Gradient(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 top, Vector4 bottom, float rounding)
    {
        var first = draw.VtxBuffer.Size;
        draw.AddRectFilled(min, max, DactUi.U32(Vector4.One), rounding);
        for (var i = first; i < draw.VtxBuffer.Size; i++)
        {
            var vertex = draw.VtxBuffer[i];
            var color = Vector4.Lerp(top, bottom, Math.Clamp((vertex.Pos.Y - min.Y) / (max.Y - min.Y), 0, 1));
            // Keeps the anti-aliased fringe and the page's fade-in.
            color.W *= (vertex.Col >> 24) / 255f;
            vertex.Col = ImGui.ColorConvertFloat4ToU32(color);
            draw.VtxBuffer[i] = vertex;
        }
    }
}
