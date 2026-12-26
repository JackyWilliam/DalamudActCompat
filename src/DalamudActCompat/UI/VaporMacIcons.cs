using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

/// <summary>
/// Hand-crafted Mac OS 9 Platinum × Vaporwave multi-color pixel-art icon library covering
/// every icon in DACT's UI kit (all 40 <c>DactIcons</c> names + <c>FriendsGlyph</c> + DACT mini emblem).
/// Compiled once into horizontal RLE spans for zero-allocation, integer-snapped, razor-sharp
/// rendering at any DPI, while emitting standard ImDrawList quads so vertex animations like
/// <c>NavIconMotion</c> tilt/squeeze automatically work on every pixel icon.
/// </summary>
internal static class VaporMacIcons
{
    public const int GridSize = 12;

    private readonly record struct Span(byte X, byte Y, byte Len, byte PaletteKey);

    private const byte KeyOutline = 1;    // O - crisp dark plum silhouette (#2B1D42)
    private const byte KeyWhite = 2;      // W - pure specular gleam (#FFFFFF)
    private const byte KeyLavender = 3;   // L - platinum silver / bright lavender (#ECE4FA)
    private const byte KeyShadow = 4;     // S - shaded lavender bevel (#9A82C2)
    private const byte KeyPink = 5;       // P - vaporwave neon magenta (#FF5EC4)
    private const byte KeySoftPink = 6;   // p - pastel sakura pink (#FFAAE3)
    private const byte KeyCyan = 7;       // C - vaporwave mint cyan (#36D6E7)
    private const byte KeyBrightCyan = 8; // c - bright sky cyan (#96F6FF)
    private const byte KeyGold = 9;       // Y - cream gold (#FFE066)
    private const byte KeyAmber = 10;     // y - warm amber facet (#E89B2D)
    private const byte KeyMint = 11;      // G - terminal mint green (#22B878)
    private const byte KeyViolet = 12;    // V - electric violet (#A46EFF)
    private const byte KeyScreen = 13;    // D - CRT deep indigo screen (#241642)
    private const byte KeyRose = 14;      // R - hot rose crimson (#EE3B6B)
    private const byte KeyTint = 15;      // T - caller-tinted structural pixel (for chevrons/check/close)

    private static readonly Dictionary<string, (Span[] Spans, Vector4 Glow, bool Tinted)> Sprites = BuildAllSprites();

    public static bool Has(string name) => Sprites.ContainsKey(name);

    /// <summary>
    /// Draws the named Mac OS 9 × Vaporwave pixel-art icon centered in <paramref name="min"/>..<paramref name="min"/>+<paramref name="size"/>.
    /// Returns false if unknown so the caller can fall back to vector strokes.
    /// </summary>
    public static bool Draw(ImDrawListPtr draw, string name, Vector2 min, float size, Vector4 callerColor)
    {
        if (!Sprites.TryGetValue(name, out var entry) || callerColor.W <= 0.01f)
            return false;

        float alpha = Math.Clamp(callerColor.W, 0f, 1f);
        float cell = MathF.Max(1f, size / GridSize);
        // Integer-snap at normal UI sizes (12-24px) for razor-sharp retro edges while preserving smooth scaling
        float snappedCell = size >= 12f ? MathF.Max(1f, MathF.Floor(size / GridSize + 0.35f)) : cell;
        float spriteSide = snappedCell * GridSize;
        if (spriteSide > size + 2f)
        {
            snappedCell = cell;
            spriteSide = size;
        }

        float ox = MathF.Floor(min.X + (size - spriteSide) * 0.5f);
        float oy = MathF.Floor(min.Y + (size - spriteSide) * 0.5f);

        // Detect accent/active intent from callerColor (e.g. pink/magenta highlight) for a soft pastel backlit halo
        bool accented = !entry.Tinted && callerColor.X > 0.72f && callerColor.Z > 0.45f && callerColor.Y < 0.52f;
        if (accented && !VaporMacSkin.Still && size >= 14f)
        {
            var center = new Vector2(ox + spriteSide * 0.5f, oy + spriteSide * 0.5f);
            float pulse = 0.85f + 0.15f * MathF.Sin((float)(VaporMacSkin.Clock * 2.4));
            draw.AddCircleFilled(center, spriteSide * 0.62f, VaporMacSkin.U32(entry.Glow with { W = 0.13f * alpha * pulse }), 16);
            draw.AddCircleFilled(center, spriteSide * 0.44f, VaporMacSkin.U32(entry.Glow with { W = 0.22f * alpha * pulse }), 14);
        }

        // Subtle muted desaturation when caller passes the muted lavender ink (inactive sidebar items),
        // keeping every icon vividly colored while clearly separating active vs inactive states.
        bool muted = !entry.Tinted && callerColor.X < 0.55f && callerColor.Y < 0.48f && callerColor.Z > 0.40f && callerColor.Z < 0.68f;
        float shOff = MathF.Max(1f, MathF.Floor(snappedCell * 0.6f));
        var spans = entry.Spans;

        // Crisp bottom-right retro pixel shadow
        if (!entry.Tinted)
        {
            uint shadowCol = VaporMacSkin.U32(VaporMacSkin.BorderDark with { W = (muted ? 0.14f : 0.24f) * alpha });
            for (int i = 0; i < spans.Length; i++)
            {
                var sp = spans[i];
                if (sp.PaletteKey != KeyOutline) continue;
                float x0 = ox + sp.X * snappedCell + shOff;
                float y0 = oy + sp.Y * snappedCell + shOff;
                draw.AddRectFilled(new Vector2(x0, y0), new Vector2(x0 + sp.Len * snappedCell, y0 + snappedCell), shadowCol);
            }
        }
        else
        {
            // Subtle crisp highlight/shadow behind structural pixel glyphs (check, close, chevrons, plus)
            bool brightInk = 0.2126f * callerColor.X + 0.7152f * callerColor.Y + 0.0722f * callerColor.Z > 0.62f;
            uint glyphShadow = VaporMacSkin.U32((brightInk ? VaporMacSkin.BorderDark : VaporMacSkin.BevelHighlight) with { W = 0.45f * alpha });
            for (int i = 0; i < spans.Length; i++)
            {
                var sp = spans[i];
                float x0 = ox + sp.X * snappedCell;
                float y0 = oy + sp.Y * snappedCell + shOff;
                draw.AddRectFilled(new Vector2(x0, y0), new Vector2(x0 + sp.Len * snappedCell, y0 + snappedCell), glyphShadow);
            }
        }

        // Main multi-color sprite spans
        for (int i = 0; i < spans.Length; i++)
        {
            var sp = spans[i];
            var baseCol = sp.PaletteKey == KeyTint
                ? callerColor
                : ResolvePaletteColor(sp.PaletteKey);
            if (muted && sp.PaletteKey != KeyOutline && sp.PaletteKey != KeyWhite)
                baseCol = Vector4.Lerp(baseCol, VaporMacSkin.BevelLight, 0.20f);
            uint col = VaporMacSkin.U32(baseCol with { W = alpha });
            float x0 = ox + sp.X * snappedCell;
            float y0 = oy + sp.Y * snappedCell;
            draw.AddRectFilled(new Vector2(x0, y0), new Vector2(x0 + sp.Len * snappedCell, y0 + snappedCell), col);
        }

        return true;
    }

    private static Vector4 ResolvePaletteColor(byte key) => key switch
    {
        KeyOutline => VaporMacSkin.Rgb(0x2B1D42),
        KeyWhite => VaporMacSkin.Rgb(0xFFFFFF),
        KeyLavender => VaporMacSkin.Rgb(0xECE4FA),
        KeyShadow => VaporMacSkin.Rgb(0x9A82C2),
        KeyPink => VaporMacSkin.Rgb(0xFF5EC4),
        KeySoftPink => VaporMacSkin.Rgb(0xFFAAE3),
        KeyCyan => VaporMacSkin.Rgb(0x36D6E7),
        KeyBrightCyan => VaporMacSkin.Rgb(0x96F6FF),
        KeyGold => VaporMacSkin.Rgb(0xFFE066),
        KeyAmber => VaporMacSkin.Rgb(0xE89B2D),
        KeyMint => VaporMacSkin.Rgb(0x22B878),
        KeyViolet => VaporMacSkin.Rgb(0xA46EFF),
        KeyScreen => VaporMacSkin.Rgb(0x241642),
        KeyRose => VaporMacSkin.Rgb(0xEE3B6B),
        _ => VaporMacSkin.Rgb(0xFFFFFF),
    };

    private static Dictionary<string, (Span[] Spans, Vector4 Glow, bool Tinted)> BuildAllSprites()
    {
        var pink = VaporMacSkin.Rgb(0xFF5EC4);
        var cyan = VaporMacSkin.Rgb(0x36D6E7);
        var violet = VaporMacSkin.Rgb(0xA46EFF);
        var gold = VaporMacSkin.Rgb(0xFFE066);
        var mint = VaporMacSkin.Rgb(0x22B878);
        var rose = VaporMacSkin.Rgb(0xEE3B6B);

        return new Dictionary<string, (Span[], Vector4, bool)>(StringComparer.Ordinal)
        {
            // 1. home: Pastel Mac OS 9 Vaporwave Cottage
            ["home"] = (Compile(
                ".....OO.....",
                "....OPpO....",
                "...OPppPO...",
                "..OPpWWpPO..",
                ".OPPPPPPPPO.",
                "OOWLLLLLLWOO",
                ".OWLLCCLLSO.",
                ".OLLLLLLLSO.",
                ".OLLOYYOLSO.",
                ".OLLOyyOLSO.",
                ".OSSOyyOSSO.",
                ".OOOOOOOOOO."
            ), pink, false),

            // 2. meter: Vaporwave 4-Bar DPS Chart
            ["meter"] = (Compile(
                "............",
                "....OOO.....",
                "....OWPO....",
                "....OPpO.OOO",
                "....OPPOOWCO",
                ".OOOOPPOOCcO",
                ".OWVOppoOCCO",
                ".OVVOPPPOCcO",
                ".OVVOPPPOCcO",
                ".OSSOPPPOCSO",
                "OOOOOOOOOOOO",
                ".c........p."
            ), cyan, false),

            // 3. layers: Stacked Floating Vaporwave Windows
            ["layers"] = (Compile(
                "....OOOO....",
                "..OOWccWOO..",
                ".OWCCCCCCWO.",
                "OOWCCCCCCWOO",
                "..OOCCCCOO..",
                ".OOWWWWWWO..",
                "OOWLLppLLWOO",
                "..OOLLLLOO..",
                ".OOWPPPPWOO.",
                "..OOPPPPOO..",
                "....OOOO....",
                "............"
            ), violet, false),

            // 4. plug: Electric Violet & Neon Pink Plug
            ["plug"] = (Compile(
                "...OO..OO...",
                "...OW..OW...",
                "...OL..OL...",
                "..OOOOOOOO..",
                ".OWVVVVVVSO.",
                ".OWVVPPVVSO.",
                "..OVVVVVSO..",
                "...OOOOOO...",
                ".....OO.....",
                ".....OO..O..",
                "......OOO...",
                "............"
            ), violet, false),

            // 5. users: Twin Pastel Friends Avatars
            ["users"] = (Compile(
                "..OOO..OOO..",
                ".OWpPOOWcCO.",
                ".OppPOOcCCO.",
                "..OOO..OOO..",
                "............",
                ".OOOO..OOOO.",
                "OWPPPOOWCCCO",
                "OPppPOOCccCO",
                "OPPPPOOCCSSO",
                "OSSSSOOSSSSO",
                ".OOOO..OOOO.",
                "............"
            ), pink, false),

            // 6. cloud: Dreamcore Fluffy Pearl Cloud
            ["cloud"] = (Compile(
                "............",
                "....OOOO....",
                "...OWWWWO...",
                "..OWWWWWWO..",
                ".OOWWWWWcOO.",
                "OWWWWWWWWccO",
                "OWWWWWWWcccO",
                "OWpWWWWpcccO",
                "OpppLLppCCCO",
                ".OOOOOOOOOO.",
                "............",
                "............"
            ), cyan, false),

            // 7. gear: Platinum Metal Pixel Gear with Pink Core
            ["gear"] = (Compile(
                "....OOOO....",
                ".OO.OWLO.OO.",
                "OWLOLLLLOLSO",
                ".OLLLLLLLLO.",
                "OLLLOOOOLLSO",
                "OLLOPWWPOSSO",
                "OLLOPPPPOSSO",
                "OLLLOOOOLLSO",
                ".OSSSSSSSSO.",
                "OSLOSSSSOLSO",
                ".OO.OSSO.OO.",
                "....OOOO...."
            ), pink, false),

            // 8. help: Crisp High-Contrast Pastel Question Orb
            ["help"] = (Compile(
                "...OOOOOO...",
                ".OOWpPPpWOO.",
                ".OWPWWWWPSO.",
                "OWPWOOOOOPSO",
                "OWPWOLLWOPSO",
                "OWPWWOOOWPSO",
                "OWPPPOOWPPSO",
                "OWPPPOWPPPSO",
                ".OWPPPPPPSO.",
                ".OOSPOOPSOO.",
                "...OOOOOO...",
                "............"
            ), pink, false),

            // 9. close: Crisp Tinted Pixel X
            ["close"] = (Compile(
                "............",
                "............",
                "..TT....TT..",
                "..TTT..TTT..",
                "...TTTTTT...",
                "....TTTT....",
                "....TTTT....",
                "...TTTTTT...",
                "..TTT..TTT..",
                "..TT....TT..",
                "............",
                "............"
            ), rose, true),

            // 10. check: Crisp Tinted Pixel Checkmark
            ["check"] = (Compile(
                "............",
                "............",
                ".........TT.",
                "........TTT.",
                ".......TTT..",
                "..TT..TTT...",
                "..TTTTTT....",
                "...TTTT.....",
                "....TT......",
                "............",
                "............",
                "............"
            ), pink, true),

            // 11. chevronDown
            ["chevronDown"] = (Compile(
                "............",
                "............",
                "............",
                "..TT....TT..",
                "..TTT..TTT..",
                "...TTTTTT...",
                "....TTTT....",
                ".....TT.....",
                "............",
                "............",
                "............",
                "............"
            ), pink, true),

            // 12. chevronUp
            ["chevronUp"] = (Compile(
                "............",
                "............",
                "............",
                ".....TT.....",
                "....TTTT....",
                "...TTTTTT...",
                "..TTT..TTT..",
                "..TT....TT..",
                "............",
                "............",
                "............",
                "............"
            ), pink, true),

            // 13. chevronRight
            ["chevronRight"] = (Compile(
                "............",
                "............",
                "....TT......",
                "....TTT.....",
                ".....TTT....",
                "......TTT...",
                "......TTT...",
                ".....TTT....",
                "....TTT.....",
                "....TT......",
                "............",
                "............"
            ), pink, true),

            // 14. plus
            ["plus"] = (Compile(
                "............",
                ".....TT.....",
                ".....TT.....",
                ".....TT.....",
                ".....TT.....",
                ".TTTTTTTTTT.",
                ".TTTTTTTTTT.",
                ".....TT.....",
                ".....TT.....",
                ".....TT.....",
                ".....TT.....",
                "............"
            ), cyan, true),

            // 15. folder: Iconic NF4 Mac OS 9 Lavender/Pink/Cyan Folder
            ["folder"] = (Compile(
                "............",
                ".OOOOO......",
                "OWLLLWO.....",
                "OLppCCOOOOO.",
                "OWLLLLLLLLLO",
                "OWLLpLLcLLSO",
                "OLLLLppccLSO",
                "OLLLLLLLLLSO",
                "OSLLLLLLLLSO",
                "OSSSSSSSSSSO",
                ".OOOOOOOOOO.",
                "............"
            ), pink, false),

            // 16. refresh: Dual-Tone Pink/Cyan Pixel Refresh Loop
            ["refresh"] = (Compile(
                "............",
                "...OOOOOO...",
                "..OCCCCcOO..",
                ".OCcOOOOCCO.",
                ".OCO...OWWO.",
                ".OCO....OO..",
                "............",
                "..OO....OPO.",
                ".OWWO...OPO.",
                ".OPpOOOOppO.",
                "..OOPPPPOO..",
                "...OOOOOO..."
            ), cyan, false),

            // 17. reset: Crisp Counter-Clockwise Gold/Cyan Reset Arrow
            ["reset"] = (Compile(
                "............",
                "..OO.OOOO...",
                ".OWOOYYYYOO.",
                ".OWYWO..OYYO",
                ".OWWWOO..OYO",
                ".OOOOO...OYO",
                ".........OCO",
                ".OCO.....OCO",
                ".OCcO...OcCO",
                "..OCCCCCCcO.",
                "...OOOOOOO..",
                "............"
            ), gold, false),

            // 18. shield: Platinum & Sakura-Cyan Pixel Shield
            ["shield"] = (Compile(
                "....OOOO....",
                "..OOWWWWOO..",
                ".OWLLPPCCSO.",
                ".OWLLPPCCSO.",
                ".OWLPWWCCSO.",
                ".OWLLPPCCSO.",
                "..OLLLLSSO..",
                "..OSLLSSSO..",
                "...OSSSSO...",
                "....OSSO....",
                ".....OO.....",
                "............"
            ), cyan, false),

            // 19. external: Mini Mac OS 9 Window with Cyan Pop-Out Arrow
            ["external"] = (Compile(
                "......OOOOOO",
                "......OWCCCO",
                ".OOOOO.OOCCO",
                "OWPPPO.OCcCO",
                "OWLLLOOCCcOO",
                "OWLLLOCCOO.O",
                "OWLLLOOOLLSO",
                "OWLLLLLLLLSO",
                "OSSSSSSSSSSO",
                ".OOOOOOOOOO.",
                "............",
                "............"
            ), cyan, false),

            // 20. history: Retro Pastel Pixel Pocket Clock
            ["history"] = (Compile(
                "....OOOO....",
                "..OOWWWWOO..",
                ".OWLLWWLLSO.",
                ".OLWWOOWWSO.",
                "OWWWWPWWWWLO",
                "OWWWWPWWWWLO",
                "OWWWWPPCCWLO",
                "OWWWWWWWCWLO",
                ".OLWWWWWWLO.",
                ".OSLLLLLLSO.",
                "..OOSSSSOO..",
                "....OOOO...."
            ), violet, false),

            // 21. pulse: Retro CRT Heartbeat Monitor
            ["pulse"] = (Compile(
                ".OOOOOOOOOO.",
                "OWLLLLLLLLSO",
                "OLDDDDDDDDLO",
                "OLDDDPDDDDLO",
                "OLDDPPCDDDLO",
                "OLPPDDCCPDLO",
                "OLDDDDDCDDLO",
                "OSSSSSSSSSSO",
                ".OOOOOOOOOO.",
                "...OOSSOO...",
                "..OOOOOOOO..",
                "............"
            ), pink, false),

            // 22. upload: Cyan-Pink Up Arrow into Platinum Tray
            ["upload"] = (Compile(
                ".....OO.....",
                "....OWcO....",
                "...OWCCcO...",
                "..OWCCCCcO..",
                "..OOOCCOOO..",
                "....OPpO....",
                "....OPPO....",
                ".OO.OPPO.OO.",
                ".OL.OOOO.LO.",
                ".OWLLLLLLSO.",
                ".OSSSSSSSSO.",
                "..OOOOOOOO.."
            ), cyan, false),

            // 23. fflogs: Golden Faceted FFLogs Trophy Cup
            ["fflogs"] = (Compile(
                ".OOOOOOOOOO.",
                "O.OWYYYYyO.O",
                "O.OWYYpYyO.O",
                "O.OYYYYyyO.O",
                ".OOYYYYyyOO.",
                "...OYYyyO...",
                "....OyyO....",
                "....OyyO....",
                "...OWYYyO...",
                "..OYYYYyyO..",
                "..OOOOOOOO..",
                ".c........p."
            ), gold, false),

            // 24. send: Vaporwave Paper Plane
            ["send"] = (Compile(
                "..........OO",
                "........OOWO",
                "......OOWpPO",
                "....OOWppPPO",
                "..OOWpppPPPO",
                ".OOWWWPPPPCO",
                "..OOOWPPCCCO",
                "....OWPCCcO.",
                "....OWCCcO..",
                ".....OCCO...",
                "......OO....",
                "............"
            ), pink, false),

            // 25. more: Three Pastel Pixel Dots
            ["more"] = (Compile(
                "............",
                "............",
                "............",
                "............",
                ".OO..OO..OO.",
                "OPpOOVVOOCcO",
                "OPPOOVVOCCCO",
                ".OO..OO..OO.",
                "............",
                "............",
                "............",
                "............"
            ), pink, false),

            // 26. eye: Crystal Neon Vaporwave Eye
            ["eye"] = (Compile(
                "............",
                "............",
                "...OOOOOO...",
                "..OcWWWWcO..",
                ".OcWCOOCWcO.",
                "OcWCOPPWCCcO",
                "OcWCOPPWCCcO",
                ".OcWCOOCWcO.",
                "..OCCCCCCOO.",
                "...OOOOOO...",
                "............",
                "............"
            ), cyan, false),

            // 27. heart: Classic 16-bit Sakura Pixel Heart
            ["heart"] = (Compile(
                "............",
                "..OOO..OOO..",
                ".OWpPOOPpPO.",
                "OWpPPPOPPPPO",
                "OWpPPPPPPPPO",
                "OPPPPPPPPPPO",
                ".OPPPPPPPPO.",
                "..OPPPPPPO..",
                "...OPPPPO...",
                "....OPPO....",
                ".....OO.....",
                "............"
            ), pink, false),

            // 28. palette: Retro Painter's Palette with Pastel Paint Dots
            ["palette"] = (Compile(
                "...OOOOOO...",
                "..OWLLLLLO..",
                ".OWPPWWCCLO.",
                "OWPPpLLcCCLO",
                "OWLLLLLLLLSO",
                "OWYYLLLLVVSO",
                "OWyYLLLOOSSO",
                ".OWLLLLOO...",
                ".OSSSSLO....",
                "..OOOOOO....",
                "............",
                "............"
            ), pink, false),

            // 29. target: Crisp Neon Pink/Cyan Crosshair Reticle
            ["target"] = (Compile(
                ".....OO.....",
                "...OOWWOO...",
                "..OWCCCCWO..",
                ".OWCOOOOCWO.",
                ".OWCOppOCWO.",
                "OOCOOPPOOOCO",
                "OOCOOPPOOOCO",
                ".OWCOppOCWO.",
                ".OWCOOOOCWO.",
                "..OWSSSSWO..",
                "...OOWWOO...",
                ".....OO....."
            ), pink, false),

            // 30. edit: Retro Gold & Pink-Eraser Pixel Pencil
            ["edit"] = (Compile(
                "........OO..",
                ".......OPpO.",
                "......OPpPO.",
                ".....OOWPO..",
                "....OWYWO...",
                "...OWYYyO...",
                "..OWYYyO....",
                ".OWYYyO.....",
                ".OLLyO......",
                ".OLLO.......",
                ".OOO........",
                "............"
            ), gold, false),

            // 31. search: Sky-Cyan Crystal Magnifying Glass
            ["search"] = (Compile(
                "..OOOOO.....",
                ".OWcCCcO....",
                "OWcWWCCcO...",
                "OWCWCCCcO...",
                "OWCCCCCCSO..",
                ".OCCCCCSO...",
                "..OOOOOSOO..",
                "......OOSpO.",
                ".......OOpPO",
                "........OPPO",
                ".........OO.",
                "............"
            ), cyan, false),

            // 32. play: Beveled Pink/Cyan Play Disc
            ["play"] = (Compile(
                "...OOOOOO...",
                ".OOWWWWWcOO.",
                ".OWPPpCCCSO.",
                "OWPPWWCCCCSO",
                "OWPPWWWCCCSO",
                "OWPPWWWWCCSO",
                "OWPPWWWCCCSO",
                "OWPPWWCCCCSO",
                ".OWPPpCCCSO.",
                ".OOSSSSSSOO.",
                "...OOOOOO...",
                "............"
            ), pink, false),

            // 33. wrench: Platinum Silver Pixel Wrench
            ["wrench"] = (Compile(
                "......OOOO..",
                ".....OWLLOO.",
                ".....OLW.O..",
                ".....OLLOO..",
                "....OWLLLLO.",
                "...OWLLSOO..",
                "..OWPPpO....",
                ".OWPPpO.....",
                ".OPPpO......",
                ".OPPO.......",
                "..OO........",
                "............"
            ), violet, false),

            // 34. terminal: Classic Retro CRT Terminal (>_)
            ["terminal"] = (Compile(
                ".OOOOOOOOOO.",
                "OWLLLLLLLLSO",
                "OLDDDDDDDDLO",
                "OLDGDDDDDDLO",
                "OLDDGDDDDDLO",
                "OLDGDCCCDDLO",
                "OLDDDDDDDDLO",
                "OSSSSSSSSSSO",
                ".OOOOOOOOOO.",
                "...OOSSOO...",
                "..OOOOOOOO..",
                "............"
            ), mint, false),

            // 35. copyright: Platinum Medallion ©
            ["copyright"] = (Compile(
                "...OOOOOO...",
                ".OOWLLLLWOO.",
                ".OWLLOOLLSO.",
                "OWLLOLLOOSSO",
                "OWLLOLLLLSSO",
                "OWLLOLLLLSSO",
                "OWLLOLLLLSSO",
                "OWLLOLLOOSSO",
                ".OWLLOOLLSO.",
                ".OOSSSSSSOO.",
                "...OOOOOO...",
                "............"
            ), violet, false),

            // 36. sparkle: Iconic Graceful Twin 4-Point Vaporwave Magic Stars
            ["sparkle"] = (Compile(
                "....OO......",
                "....OPO.....",
                "...OPWPO....",
                "...OPWPO....",
                "OOOPWWWPOOO.",
                "OPWWWWWWWPO.",
                "OOOPWWWPOOO.",
                "...OPWPO..O.",
                "...OPWPO.OCO",
                "....OPO.OCWO",
                "....OO...OCO",
                "..........O."
            ), pink, false),

            // 37. feedback: Pastel Speech Bubble with Pink/Cyan Lines
            ["feedback"] = (Compile(
                ".OOOOOOOOOO.",
                "OWWWWWWWWWLO",
                "OWWPPPPPPWLO",
                "OWWWWWWWWWLO",
                "OWWCCCCWWWLO",
                "OWWWWWWWWWLO",
                "OSSSSSSSSSLO",
                ".OOOO.OOOOO.",
                "...O.O......",
                "...OO.......",
                "............",
                "............"
            ), cyan, false),

            // 38. copy: Twin Overlapping Lavender/Pink Pixel Sheets
            ["copy"] = (Compile(
                ".OOOOOO.....",
                "OWWWWWLO....",
                "OWppWWLO....",
                "OWWWOOOOOO..",
                "OWWWOWWWWLO.",
                "OWWWOWCCWLO.",
                "OSSOOWWWWLO.",
                ".OOOOWppWLO.",
                "....OWWWWLO.",
                "....OSSSSSO.",
                ".....OOOOO..",
                "............"
            ), violet, false),

            // 39. trash: Iconic Classic Mac OS 9 Platinum Trash Can!
            ["trash"] = (Compile(
                "....OOOO....",
                "..OOWWWWOO..",
                ".OLLLLLLLLSO",
                ".OOOOOOOOOO.",
                "..OWLLLLSO..",
                "..OWLOLOSO..",
                "..OWLOLOSO..",
                "..OWLOLOSO..",
                "..OWLOLOSO..",
                "..OSSSSSSO..",
                "...OOOOOO...",
                "............"
            ), rose, false),

            // 40. download: Pink-Cyan Down Arrow into Platinum Tray
            ["download"] = (Compile(
                "....OOOO....",
                "....OPpO....",
                "....OPPO....",
                "..OOOPPOOO..",
                "..OWCCCCcO..",
                "...OWCCcO...",
                "....OWcO....",
                ".OO..OO..OO.",
                ".OL......LO.",
                ".OWLLLLLLSO.",
                ".OSSSSSSSSO.",
                "..OOOOOOOO.."
            ), pink, false),
        };
    }

    private static Span[] Compile(params string[] rows)
    {
        var list = new List<Span>(48);
        for (int y = 0; y < rows.Length && y < GridSize; y++)
        {
            string row = rows[y];
            int x = 0;
            while (x < row.Length && x < GridSize)
            {
                byte key = CharToKey(row[x]);
                if (key == 0)
                {
                    x++;
                    continue;
                }
                int start = x;
                while (x < row.Length && x < GridSize && CharToKey(row[x]) == key)
                    x++;
                list.Add(new Span((byte)start, (byte)y, (byte)(x - start), key));
            }
        }
        return list.ToArray();
    }

    private static byte CharToKey(char ch) => ch switch
    {
        'O' => KeyOutline,
        'W' => KeyWhite,
        'L' => KeyLavender,
        'S' => KeyShadow,
        'P' => KeyPink,
        'p' => KeySoftPink,
        'C' => KeyCyan,
        'c' => KeyBrightCyan,
        'Y' => KeyGold,
        'y' => KeyAmber,
        'G' => KeyMint,
        'V' => KeyViolet,
        'D' => KeyScreen,
        'R' => KeyRose,
        'T' => KeyTint,
        _ => 0,
    };
}
