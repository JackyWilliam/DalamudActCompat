using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Meter;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// A member's job in a list row: the meter's icon set when it uses icons, otherwise the dsl tag in the role colour.
internal static class JobTag
{
    // 20 px tall; returns the width used.
    public static float Draw(ImDrawListPtr draw, Vector2 at, Combatant combatant, MeterSettings settings, JobIconTextureSet? icons)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var limitBreak = MeterService.IsLimitBreak(combatant);
        var icon = limitBreak ? icons?.GetLimitBreak() : icons?.Get(settings.JobDisplayStyle, combatant.Job);
        if (icon is not null)
        {
            draw.AddImage(icon.GetWrapOrEmpty().Handle, at, at + new Vector2(20 * s));
            return 20 * s;
        }
        var label = limitBreak ? "LB" : JobDisplayFormatter.FormatText(combatant.Job, settings.JobDisplayStyle);
        var width = Math.Max(40 * s, DactUi.TextWidth(label, DactFonts.Tiny) + 10 * s);
        var tag = limitBreak ? palette.Gold with { W = .55f } : MeterWindow.JobColor(combatant.Job) with { W = .85f };
        draw.AddRectFilled(at, at + new Vector2(width, 20 * s), DactUi.U32(tag), 4 * s);
        DactUi.DrawText(draw, at + new Vector2((width - DactUi.TextWidth(label, DactFonts.Tiny)) * .5f, 0), 20 * s, label, palette.Text, DactFonts.Tiny);
        return width;
    }
}
