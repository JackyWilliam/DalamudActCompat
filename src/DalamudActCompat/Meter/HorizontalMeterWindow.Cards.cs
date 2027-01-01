using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.UI;
using System.Numerics;

namespace DalamudActCompat.Meter;

/// <summary>
/// What the horizontal meter draws. The arrangement is the one ACT players know from its horizontal
/// overlays: a centred row of player cards (name, role-coloured bar with the number, small print
/// below) above one centred bar with time, zone, team totals and buttons. The look is DACT's own:
/// navy panels in thin brass frames, and the colours the classic table uses for the same values.
/// Everything is measured in font heights, so the text scale moves the whole layout together.
/// </summary>
public sealed partial class HorizontalMeterWindow
{
    private const int PlaceholderPlayers = 8;
    private const float SmallText = 0.8f;
    private static readonly Vector4 DefaultLabel = new(0.84f, 0.87f, 0.91f, 1);

    private static Vector4 LabelColor => MeterBackground.Muted(DefaultLabel);

    // The empty part of a bar. Also what keeps the number readable once a player makes the cards transparent.
    private static Vector4 Track => MeterBackground.UsesDarkText ? new(1, 1, 1, 0.42f) : new(0, 0, 0, 0.42f);

    internal readonly record struct CardGrid(float Width, int PerRow, int Rows);

    /// <summary>
    /// Everyone is always on screen. Players share one row up to the configured card width; once a
    /// card would be too narrow to read they wrap, spread evenly (4 + 4 rather than 7 + 1).
    /// </summary>
    internal static CardGrid ResolveCards(float width, int players, float configuredWidth, float minimumWidth, float gap)
    {
        // The readable minimum wins over a narrower setting, which larger text would not fit into.
        var maximum = Math.Max(configuredWidth, minimumWidth);
        if (players <= 0) return new(Math.Min(maximum, width), 1, 0);
        var capacity = Math.Max(1, (int)((width + gap) / (minimumWidth + gap)));
        var rows = (players + capacity - 1) / capacity;
        var perRow = (players + rows - 1) / rows;
        var share = MathF.Floor((width - ((perRow - 1) * gap)) / perRow);
        return new(Math.Max(1, Math.Min(maximum, share)), perRow, rows);
    }

    /// <summary>The visible slots of the profile, sorted into the places a card has for them.</summary>
    private sealed record CardSlots(
        MeterSlotDefinition? Icon,
        MeterSlotDefinition? Name,
        MeterSlotDefinition? Rank,
        MeterSlotDefinition? Primary,
        MeterSlotDefinition[][] Details,
        MeterSlotDefinition? HitAction,
        MeterSlotDefinition? HitAmount);

    private CardSlots ResolveSlots()
    {
        var visible = Profile.Slots.Where(static slot =>
            slot.Visible &&
            slot.Metric != MeterSlotMetric.Fflogs &&
            !MeterSlotPresentation.IsTeamSummaryMetric(slot.Metric)).ToList();
        MeterSlotDefinition? Take(params MeterSlotMetric[] metrics)
        {
            foreach (var metric in metrics)
            {
                if (visible.Find(slot => slot.Metric == metric) is not { } slot) continue;
                visible.Remove(slot);
                return slot;
            }
            return null;
        }

        var identity = Take(MeterSlotMetric.PlayerIdentity);
        var icon = identity ?? Take(MeterSlotMetric.Job);
        var name = identity ?? Take(MeterSlotMetric.PlayerName);
        var rank = Take(MeterSlotMetric.Rank);
        // The big number is the one the cards are sorted by; without it, the first rate in the list.
        var ranking = MeterSortModeOptions.Normalize(Profile.SortMode) == MeterSortMode.Hps
            ? MeterSlotMetric.Hps
            : MeterSlotPresentation.NormalizeDpsMetric(Profile.DpsSortMetric) switch
            {
                DpsMetric.Rdps => MeterSlotMetric.Rdps,
                DpsMetric.EncDps => MeterSlotMetric.EncDps,
                DpsMetric.ExtDps => MeterSlotMetric.ExtDps,
                _ => MeterSlotMetric.Dps,
            };
        var primary = Take(ranking) ?? Take(visible.Where(static slot => IsRate(slot.Metric)).Select(static slot => slot.Metric).ToArray());
        var hitAction = Take(MeterSlotMetric.HighestDamageAction);
        // The amount alone is a short number like any other; with the skill it shares that line.
        var hitAmount = hitAction is null ? null : Take(MeterSlotMetric.HighestDamage);
        return new(icon, name, rank, primary, visible.Chunk(2).ToArray(), hitAction, hitAmount);
    }

    private static bool IsRate(MeterSlotMetric metric)
        => metric == MeterSlotMetric.Hps || MeterSlotPresentation.TryGetDpsMetric(metric, out _);

    /// <summary>Draws everything from the current cursor position and returns how tall it is.</summary>
    private float DrawMeter(
        Encounter? encounter,
        IReadOnlyList<CombatantRow> ranked,
        IReadOnlyList<CombatantRow> rows,
        float width)
    {
        using var fontScale = new MeterFontScaleScope(Profile.FontScale);
        cardUnderPointer = null;
        var origin = ImGui.GetCursorScreenPos();
        var bottom = origin.Y;
        // Most players place the meter before the first fight. Empty cards show the room it will take.
        var placeholders = rows.Count == 0 && (!Profile.IsLocked || Profile.IsEditing);
        if (rows.Count > 0 || placeholders)
        {
            bottom += DrawCards(encounter, placeholders ? CreatePlaceholders() : rows, origin, width, placeholders, null);
        }

        return bottom - origin.Y + DrawInfoBar(encounter, ranked, rows.Count > 0, origin with { Y = bottom }, width, null);
    }

    private CombatantRow[] CreatePlaceholders()
        => Enumerable.Range(1, PlaceholderPlayers)
            .Select(index => new CombatantRow(
                string.Empty, text.Format($"玩家 {index}", $"Player {index}"), string.Empty,
                false, 0, 0, 0, 0, 0, null, null, null, 0, index))
            .ToArray();

    private float DrawCards(
        Encounter? encounter,
        IReadOnlyList<CombatantRow> rows,
        Vector2 origin,
        float width,
        bool placeholders,
        MeterPreviewInteraction? preview)
    {
        var slots = ResolveSlots();
        var font = ImGui.GetFontSize();
        var gap = MathF.Round(font * 0.35f);
        var pad = MathF.Round(font * 0.35f);
        var grid = ResolveCards(width, rows.Count, Profile.ItemWidth, MathF.Ceiling(font * MinimumCardWidthInFonts) + (2 * pad), gap);
        var metrics = new CardMetrics(
            grid.Width - (2 * pad),
            pad,
            slots.Name is null && slots.Rank is null ? 0 : MathF.Round(font * 1.3f),
            slots.Icon is null && slots.Primary is null ? 0 : MathF.Round(font * 1.55f),
            MathF.Round(font * SmallText * 1.3f));
        var details = slots.Details.Length + (slots.HitAction is null ? 0 : 1);
        var cardHeight = pad + metrics.Name + metrics.Bar + (details == 0 ? 0 : 2 + (details * metrics.Detail)) + MathF.Round(pad * 0.6f);
        // Shares are read against the leader, as in the classic table: with eight players everyone's
        // part of the total is too small to tell apart.
        var leader = Math.Max(1, rows.Max(row => Score(row)));
        var draw = ImGui.GetWindowDrawList();
        var alpha = placeholders ? 0.6f : 1;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * alpha);
        for (var index = 0; index < rows.Count; index++)
        {
            var line = index / grid.PerRow;
            // The last line may hold fewer cards; it is centred like the others.
            var inLine = Math.Min(grid.PerRow, rows.Count - (line * grid.PerRow));
            var lineWidth = (inLine * grid.Width) + ((inLine - 1) * gap);
            var start = new Vector2(
                MathF.Round(origin.X + ((width - lineWidth) / 2) + (index % grid.PerRow * (grid.Width + gap))),
                origin.Y + (line * (cardHeight + gap)));
            var row = rows[index];
            if (!placeholders && ImGui.IsMouseHoveringRect(start, start + new Vector2(grid.Width, cardHeight)))
            {
                cardUnderPointer = row;
            }
            DrawCard(draw, encounter, row, slots, metrics, start, cardHeight, (float)Math.Clamp(Score(row) / leader, 0, 1), placeholders, preview);
        }
        ImGui.PopStyleVar();
        return (grid.Rows * (cardHeight + gap)) - gap + MathF.Round(font * 0.35f);
    }

    // Job icon, a six-digit number and its unit side by side at the default text scale.
    internal const float MinimumCardWidthInFonts = 7;

    private readonly record struct CardMetrics(float Width, float Pad, float Name, float Bar, float Detail);

    // One frame for every part of the meter, so cards and info bar read as pieces of the same window.
    // A player who fades the panels fades their frames with them; the local player's stays.
    private void DrawPanel(ImDrawListPtr draw, Vector2 start, Vector2 end, bool local = false)
    {
        draw.AddRectFilled(start, end, ImGui.GetColorU32(MeterBackground.Card(Profile)), 5);
        var border = local
            ? configuration.Meter.LocalPlayerColor with { W = 0.95f }
            : MeterWindow.ApplyBackgroundOpacity(Frame with { W = 0.6f }, MeterBackground.CardOpacity(Profile));
        draw.AddRect(start, end, ImGui.GetColorU32(border), 5, ImDrawFlags.None, local ? 1.5f : 1);
    }

    private double Score(CombatantRow row)
        => MeterSortModeOptions.Normalize(Profile.SortMode) == MeterSortMode.Hps
            ? row.Hps
            : MeterSlotPresentation.DpsScore(row, Profile.DpsSortMetric);

    private void DrawCard(
        ImDrawListPtr draw,
        Encounter? encounter,
        CombatantRow row,
        CardSlots slots,
        CardMetrics metrics,
        Vector2 start,
        float height,
        float share,
        bool placeholder,
        MeterPreviewInteraction? preview)
    {
        var displayName = encounter is null || placeholder
            ? row.Name
            : MeterSlotPresentation.DisplayName(row, encounter, configuration.Meter, text);
        string Value(MeterSlotDefinition slot)
            => placeholder ? "—" : MeterSlotPresentation.Value(slot.Metric, row, displayName, slot.UseCompactHighestDamage);
        void Observe(MeterSlotDefinition? slot, Vector2 from, Vector2 to)
            => preview?.Observe(slot, from, to, draw, highlightSelection: row.IsLocalPlayer);

        DrawPanel(draw, start, start + new Vector2(metrics.Width + (2 * metrics.Pad), height), row.IsLocalPlayer);
        start += new Vector2(metrics.Pad);
        var y = start.Y;
        if (metrics.Name > 0)
        {
            var rank = slots.Rank is null || row.Rank is null ? string.Empty : $"{row.Rank}. ";
            var rankWidth = ImGui.CalcTextSize(rank).X;
            var name = slots.Name is null ? string.Empty : MeterSlotPresentation.TrimToWidth(displayName, Math.Max(16, metrics.Width - rankWidth));
            var x = start.X + ((metrics.Width - rankWidth - ImGui.CalcTextSize(name).X) / 2);
            var color = row.IsLocalPlayer ? Gold : MeterBackground.CurrentText;
            MeterBackground.AddShadowedText(draw, new(x, y), color, rank + name);
            Observe(slots.Rank, new(start.X, y), new(x + rankWidth, y + metrics.Name));
            Observe(slots.Name, new(slots.Rank is null ? start.X : x + rankWidth, y), new(start.X + metrics.Width, y + metrics.Name));
            y += metrics.Name;
        }

        var accent = placeholder
            ? DefaultMuted
            : MeterService.IsLimitBreak(row.Id, row.Name) ? Gold : MeterWindow.JobColor(row.Job);
        if (metrics.Bar > 0)
        {
            DrawBar(draw, row, slots, new(start.X, y), new(start.X + metrics.Width, y + metrics.Bar), accent, share,
                slots.Primary is null ? null : Value(slots.Primary), placeholder, Observe);
            y += metrics.Bar;
        }
        y += 2;

        using var small = new TextSizeScope(Profile.FontScale, SmallText);
        foreach (var pair in slots.Details)
        {
            DrawDetails(draw, pair, Value, new(start.X, y), metrics, Observe);
            y += metrics.Detail;
        }
        if (slots.HitAction is { } action)
        {
            var compact = (slots.HitAmount ?? action).UseCompactHighestDamage;
            var amount = placeholder || row.HighestDamage <= 0 ? "—" : MeterWindow.FormatHighestDamageAmount(row.HighestDamage, compact);
            var amountWidth = ImGui.CalcTextSize(amount).X;
            var space = ImGui.CalcTextSize(" ").X;
            var skill = placeholder ? MeterSlotPresentation.Label(action.Metric, text) : row.HighestDamageAction;
            // The number stays whole; a long skill name gives way.
            skill = MeterSlotPresentation.TrimToWidth(skill, Math.Max(1, metrics.Width - amountWidth - space));
            var skillWidth = ImGui.CalcTextSize(skill).X;
            var x = start.X + ((metrics.Width - skillWidth - space - amountWidth) / 2);
            MeterBackground.AddShadowedText(draw, new(x, y), MeterWindow.HighestDamageColor, skill);
            MeterBackground.AddShadowedText(draw, new(x + skillWidth + space, y), MeterWindow.HighestDamageColor, amount);
            var split = slots.HitAmount is null ? start.X + metrics.Width : x + skillWidth + (space / 2);
            Observe(action, new(start.X, y), new(split, y + metrics.Detail));
            Observe(slots.HitAmount, new(split, y), new(start.X + metrics.Width, y + metrics.Detail));
        }
    }

    private void DrawBar(
        ImDrawListPtr draw,
        CombatantRow row,
        CardSlots slots,
        Vector2 start,
        Vector2 end,
        Vector4 accent,
        float share,
        string? value,
        bool placeholder,
        Action<MeterSlotDefinition?, Vector2, Vector2> observe)
    {
        var height = end.Y - start.Y;
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Track), 4);
        // As long as the player's share of the leader's number, like the rows of the classic table.
        if (share > 0) draw.AddRectFilled(start, end with { X = start.X + ((end.X - start.X) * share) }, ImGui.GetColorU32(MeterBackground.CardBar(Profile, accent)), 4);
        var padding = MathF.Round(height * 0.18f);
        var left = start.X + padding;
        if (slots.Icon is not null && !placeholder)
        {
            var size = height - (2 * MathF.Round(height * 0.1f));
            left += DrawJob(draw, row, new(left, start.Y + ((height - size) / 2)), size) + padding;
        }
        observe(slots.Icon, start, new(left, end.Y));
        if (slots.Primary is null || value is null) return;

        var valueSize = ImGui.CalcTextSize(value);
        var unit = MeterSlotPresentation.Label(slots.Primary.Metric, text);
        float unitWidth;
        using (new TextSizeScope(Profile.FontScale, 0.62f))
        {
            unitWidth = ImGui.CalcTextSize(unit).X + 3;
            // The unit is the first thing to go when a long number needs the room.
            if (end.X - padding - unitWidth - valueSize.X < left) unitWidth = 0;
            else MeterBackground.AddShadowedText(draw,
                new(end.X - padding - unitWidth + 3, start.Y + ((height + valueSize.Y) / 2) - (ImGui.GetFontSize() * 1.22f)),
                LabelColor, unit);
        }
        MeterBackground.AddShadowedText(draw,
            new(end.X - padding - unitWidth - valueSize.X, start.Y + ((height - valueSize.Y) / 2)),
            // White, not the table's ice blue, which sinks into the blue and green job colours.
            row.IsLocalPlayer ? MeterWindow.PrimaryRateColor(true) : MeterBackground.CurrentText, value);
        observe(slots.Primary, new(left, start.Y), end);
    }

    // One value is centred; two take the left and the right edge, where they stay put while they change.
    private void DrawDetails(
        ImDrawListPtr draw,
        MeterSlotDefinition[] pair,
        Func<MeterSlotDefinition, string> valueOf,
        Vector2 start,
        CardMetrics metrics,
        Action<MeterSlotDefinition?, Vector2, Vector2> observe)
    {
        var space = ImGui.CalcTextSize(" ").X;
        var values = pair.Select(valueOf).ToArray();
        // A percentage of damage explains itself next to the share line; the others need their name.
        var labels = pair.Select(slot => slot.Metric == MeterSlotMetric.DamagePercent
            ? string.Empty
            : MeterSlotPresentation.Label(slot.Metric, text)).ToArray();
        var free = metrics.Width - values.Sum(value => ImGui.CalcTextSize(value).X) - (space * 2 * (pair.Length - 1));
        var named = Math.Max(1, labels.Count(static label => label.Length > 0));
        for (var index = 0; index < pair.Length; index++)
        {
            // Numbers are never cut. Names share what is left and disappear before they become a stump.
            var room = (free / named) - space;
            var label = labels[index].Length == 0 || room < ImGui.GetFontSize() * 1.5f
                ? string.Empty
                : MeterSlotPresentation.TrimToWidth(labels[index], room);
            var labelWidth = label.Length == 0 ? 0 : ImGui.CalcTextSize(label).X + space;
            var width = labelWidth + ImGui.CalcTextSize(values[index]).X;
            var x = pair.Length == 1
                ? start.X + ((metrics.Width - width) / 2)
                : index == 0 ? start.X : start.X + metrics.Width - width;
            if (label.Length > 0) MeterBackground.AddShadowedText(draw, new(x, start.Y), LabelColor, label);
            MeterBackground.AddShadowedText(draw, new(x + labelWidth, start.Y), MeterBackground.CurrentText, values[index]);
            var middle = start.X + (metrics.Width / 2);
            observe(pair[index],
                new(index == 0 ? start.X : middle, start.Y),
                new(pair.Length == 1 || index == 1 ? start.X + metrics.Width : middle, start.Y + metrics.Detail));
        }
    }

    private float DrawJob(ImDrawListPtr draw, CombatantRow row, Vector2 start, float size)
    {
        var texture = MeterService.IsLimitBreak(row.Id, row.Name)
            ? jobIcons.GetLimitBreak()
            : jobIcons.Get(configuration.Meter.JobDisplayStyle, row.Job);
        if (texture is not null)
        {
            draw.AddImage(texture.GetWrapOrEmpty().Handle, start, start + new Vector2(size));
            return size;
        }

        var job = JobDisplayFormatter.FormatText(row.Job, configuration.Meter.JobDisplayStyle);
        var textSize = ImGui.CalcTextSize(job);
        MeterBackground.AddShadowedText(draw, start + new Vector2(0, (size - textSize.Y) / 2), MeterBackground.CurrentText, job);
        return textSize.X;
    }

    private float DrawInfoBar(
        Encounter? encounter,
        IReadOnlyList<CombatantRow> ranked,
        bool hasRows,
        Vector2 origin,
        float width,
        MeterPreviewInteraction? preview)
    {
        using var size = new TextSizeScope(Profile.FontScale, 0.92f);
        var draw = ImGui.GetWindowDrawList();
        var font = ImGui.GetFontSize();
        var height = MathF.Round(font * 1.5f);
        var pad = MathF.Round(font * 0.55f);
        var textY = (height - ImGui.GetTextLineHeight()) / 2;

        // Buttons nobody can press only take room, so a meter the mouse passes through has none.
        var controls = PassesMouseThrough && preview is null ? [] : ResolveControls(encounter, ranked, preview is not null);
        var buttons = controls.Select(control => new BarPiece(
            ImGui.CalcTextSize(control.Label).X + pad + ControlGap,
            at => DrawControl(draw, control, at, height, textY, pad))).ToList();

        var info = new List<BarPiece>();
        if (encounter is not null)
        {
            var time = FormatDuration(MeterWindow.ResolveHeaderDuration(encounter));
            // Green while the fight runs, as in ACT's overlays, so a finished one is never taken for live.
            var clock = encounter.IsActive ? MeterWindow.HealingGreen : LabelColor;
            info.Add(new(ImGui.CalcTextSize(time).X + pad, at => MeterBackground.AddShadowedText(draw, at + new Vector2(0, textY), clock, time)));
            foreach (var slot in Profile.Slots.Where(static slot => slot.Visible && MeterSlotPresentation.IsTeamSummaryMetric(slot.Metric))
                         .DistinctBy(static slot => slot.Metric))
            {
                var label = MeterSlotPresentation.Label(slot.Metric, text) + " ";
                var value = MeterSlotPresentation.TeamSummaryValue(slot.Metric, encounter);
                var labelWidth = ImGui.CalcTextSize(label).X;
                var pieceWidth = labelWidth + ImGui.CalcTextSize(value).X + pad;
                info.Add(new(pieceWidth, at =>
                {
                    MeterBackground.AddShadowedText(draw, at + new Vector2(0, textY), LabelColor, label);
                    MeterBackground.AddShadowedText(draw, at + new Vector2(labelWidth, textY), Gold, value);
                    preview?.Observe(slot, at - new Vector2(pad / 2, 0), at + new Vector2(pieceWidth - (pad / 2), height), draw);
                }));
            }
        }

        var title = DescribeEncounter(encounter, hasRows, controls.Count == 0);
        var wanted = Math.Min(ImGui.CalcTextSize(title).X, encounter is null ? width : font * 15);
        var infoWidth = pad + info.Sum(static piece => piece.Width);
        var buttonsWidth = buttons.Count == 0 ? 0 : (2 * ControlGap) + buttons.Sum(static piece => piece.Width);
        // One bar when it fits, the title giving way first; otherwise the buttons take a line of their own.
        var oneLine = infoWidth + Math.Min(wanted, font * 5) + pad + buttonsWidth <= width;
        var titleRoom = width - infoWidth - pad - (oneLine ? buttonsWidth : 0);
        // Waiting for data with no buttons, the title is all there is to show: it always stays.
        if (titleRoom >= font * 2 || encounter is null)
        {
            title = MeterSlotPresentation.TrimToWidth(title, Math.Min(wanted + 1, titleRoom));
            var color = encounter is null ? LabelColor : MeterBackground.CurrentText;
            info.Insert(encounter is null ? 0 : 1, new(ImGui.CalcTextSize(title).X + pad,
                at => MeterBackground.AddShadowedText(draw, at + new Vector2(0, textY), color, title)));
        }

        var bars = oneLine
            ? [new Bar(pad, info, ControlGap, buttons)]
            : WrapPieces(info, width - pad).Select(line => new Bar(pad, line, 0, []))
                .Concat(WrapPieces(buttons, width - (2 * ControlGap)).Select(static line => new Bar(0, [], ControlGap, line)))
                .ToArray();
        var y = origin.Y;
        foreach (var bar in bars)
        {
            var start = new Vector2(MathF.Round(origin.X + ((width - bar.Width) / 2)), y);
            DrawPanel(draw, start, start + new Vector2(bar.Width, height));
            var x = start.X + bar.InfoStart;
            foreach (var piece in bar.Info)
            {
                piece.Draw(new(x, y));
                x += piece.Width;
            }
            x += bar.ButtonStart;
            foreach (var piece in bar.Buttons)
            {
                piece.Draw(new(x, y));
                x += piece.Width;
            }
            y += height + 3;
        }

        var bottom = y - 3;
        if (preview is null)
        {
            bottom = DrawExtent(draw, origin, width, bottom - height + textY, (width - bars[^1].Width) / 2, bottom);
        }
        return bottom - origin.Y;
    }

    private readonly record struct BarPiece(float Width, Action<Vector2> Draw);

    private sealed record Bar(float InfoStart, IReadOnlyList<BarPiece> Info, float ButtonStart, IReadOnlyList<BarPiece> Buttons)
    {
        public float Width => InfoStart + Info.Sum(static piece => piece.Width) +
            (Buttons.Count == 0 ? 0 : (2 * ButtonStart) + Buttons.Sum(static piece => piece.Width));
    }

    // Large text in a narrow window: whole pieces move to the next line, nothing runs over the edge.
    private static List<List<BarPiece>> WrapPieces(IReadOnlyList<BarPiece> pieces, float width)
    {
        var lines = new List<List<BarPiece>>();
        var used = 0f;
        foreach (var piece in pieces)
        {
            if (lines.Count == 0 || used + piece.Width > width)
            {
                lines.Add([]);
                used = 0;
            }
            lines[^1].Add(piece);
            used += piece.Width;
        }
        return lines;
    }

    private string DescribeEncounter(Encounter? encounter, bool hasRows, bool nameHistory)
    {
        if (encounter is null) return text.Get("等待战斗数据…", "Waiting for encounter data…");
        if (!hasRows) return text.Get("等待玩家数据…", "Waiting for player data…");
        var zone = localizeZoneName?.Invoke(encounter.TerritoryId, encounter.ZoneName);
        if (string.IsNullOrWhiteSpace(zone)) zone = encounter.ZoneName;
        // The history button says so itself; without buttons nothing else would.
        return !nameHistory
            ? zone
            : meterService.IsViewingReplay
                ? text.Get("[回放] ", "[Replay] ") + zone
                : meterService.IsViewingHistory ? text.Get("[历史] ", "[History] ") + zone : zone;
    }

    private static string FormatDuration(TimeSpan duration)
        => $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";

    // Smaller text inside a meter whose own scale stays in force afterwards.
    private readonly struct TextSizeScope : IDisposable
    {
        private readonly float outer;

        public TextSizeScope(float profileScale, float factor)
        {
            outer = Math.Clamp(profileScale, 0.75f, 1.8f);
            ImGui.SetWindowFontScale(outer * factor);
        }

        public void Dispose() => ImGui.SetWindowFontScale(outer);
    }
}
