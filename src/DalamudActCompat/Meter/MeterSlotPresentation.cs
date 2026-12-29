using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.UI;
using System.Numerics;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Meter;

internal static class MeterSlotPresentation
{
    // Follows the text, which Dalamud's global font scale can make taller than the 34 pixels
    // it takes at the default size.
    public static float TeamSummaryHeight => Math.Max(34, MathF.Ceiling(ImGui.GetTextLineHeight() + 17));

    public static string Label(MeterSlotMetric metric, UiText text)
        => metric switch
        {
            MeterSlotMetric.Rank => text.Get("排名", "Rank"),
            MeterSlotMetric.Job => text.Get("职能", "Job"),
            MeterSlotMetric.PlayerName => text.Get("玩家", "Player"),
            MeterSlotMetric.PlayerIdentity => text.Get("职业 / ID", "Job / ID"),
            MeterSlotMetric.Fflogs => "FFLogs",
            MeterSlotMetric.Dps => "DPS",
            MeterSlotMetric.TeamDps => text.Get("团队秒伤", "Team DPS"),
            MeterSlotMetric.Rdps => "rDPS",
            MeterSlotMetric.EncDps => "EncDPS",
            MeterSlotMetric.ExtDps => "ExtDPS",
            MeterSlotMetric.Hps => "HPS",
            MeterSlotMetric.DamagePercent => text.Get("伤害占比", "Damage %"),
            MeterSlotMetric.TotalDamage => text.Get("全队总伤害", "Team damage"),
            MeterSlotMetric.TotalHealing => text.Get("全队总治疗", "Team healing"),
            MeterSlotMetric.HighestDamageAction => text.Get("最高伤害", "Max hit"),
            MeterSlotMetric.HighestDamage => text.Get("最高伤害", "Max hit"),
            MeterSlotMetric.Deaths => text.Get("死亡", "Deaths"),
            MeterSlotMetric.CriticalHitPercent => text.Get("暴击率", "Critical %"),
            MeterSlotMetric.DirectHitPercent => text.Get("直击率", "Direct %"),
            MeterSlotMetric.CriticalDirectHitPercent => text.Get("直暴率", "Crit/direct %"),
            _ => metric.ToString(),
        };

    public static string Value(
        MeterSlotMetric metric,
        CombatantRow row,
        string displayName,
        bool useCompactHighestDamage = true,
        bool includeHighestDamageAmount = false)
        => metric switch
        {
            MeterSlotMetric.Rank => row.Rank?.ToString() ?? "--",
            MeterSlotMetric.Job => JobDisplayFormatter.NormalizeJobCode(row.Job),
            MeterSlotMetric.PlayerName => displayName,
            MeterSlotMetric.PlayerIdentity => displayName,
            MeterSlotMetric.Fflogs => "--",
            MeterSlotMetric.Dps => $"{row.PersonalDps:N0}",
            MeterSlotMetric.Rdps => $"{row.Rdps:N0}",
            MeterSlotMetric.EncDps => $"{row.EncDps:N0}",
            MeterSlotMetric.ExtDps => $"{row.ExtDps:N0}",
            MeterSlotMetric.Hps => $"{row.Hps:N0}",
            MeterSlotMetric.DamagePercent => $"{row.DamagePercent:N1}%",
            MeterSlotMetric.TotalDamage => MeterWindow.FormatCompactNumber(row.TotalDamage),
            MeterSlotMetric.TotalHealing => MeterWindow.FormatCompactNumber(row.TotalHealing),
            MeterSlotMetric.HighestDamageAction when includeHighestDamageAmount => MeterWindow.FormatHighestDamage(row, useCompactHighestDamage),
            MeterSlotMetric.HighestDamageAction => string.IsNullOrWhiteSpace(row.HighestDamageAction)
                ? "--"
                : row.HighestDamageAction,
            MeterSlotMetric.HighestDamage => MeterWindow.FormatHighestDamageAmount(row.HighestDamage, useCompactHighestDamage),
            MeterSlotMetric.Deaths => row.Deaths.ToString(),
            MeterSlotMetric.CriticalHitPercent => FormatPercent(row.CriticalHitPercent),
            MeterSlotMetric.DirectHitPercent => FormatPercent(row.DirectHitPercent),
            MeterSlotMetric.CriticalDirectHitPercent => FormatPercent(row.CriticalDirectHitPercent),
            _ => string.Empty,
        };

    public static string DisplayName(
        CombatantRow row,
        Encounter encounter,
        MeterSettings settings,
        UiText text)
    {
        var combatant = encounter.Combatants.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        return combatant is null
            ? row.Name
            : PlayerIdentityFormatter.Format(combatant, encounter.Combatants, settings, text);
    }

    public static IReadOnlyList<CombatantRow> SortAndRank(
        IEnumerable<CombatantRow> rows,
        MeterSortMode sortMode,
        DpsMetric dpsMetric = DpsMetric.Dps)
    {
        var ordered = MeterSortModeOptions.Normalize(sortMode) == MeterSortMode.Hps
            ? rows.OrderBy(static row => MeterService.IsLimitBreak(row.Id, row.Name))
                .ThenByDescending(static row => row.Hps)
            : rows.OrderBy(static row => MeterService.IsLimitBreak(row.Id, row.Name))
                .ThenByDescending(row => DpsScore(row, dpsMetric));
        var rank = 0;
        return ordered.Select(row => row with
        {
            Rank = MeterService.NextPlayerRank(
                MeterService.IsLimitBreak(row.Id, row.Name),
                ref rank),
        }).ToArray();
    }

    public static double DpsScore(CombatantRow row, DpsMetric metric)
        => NormalizeDpsMetric(metric) switch
        {
            DpsMetric.Rdps => row.Rdps,
            DpsMetric.EncDps => row.EncDps,
            DpsMetric.ExtDps => row.ExtDps,
            _ => row.PersonalDps,
        };

    public static DpsMetric NormalizeDpsMetric(DpsMetric metric)
        => Enum.IsDefined(metric) ? metric : DpsMetric.Dps;

    public static bool TryGetDpsMetric(MeterSlotMetric metric, out DpsMetric dpsMetric)
    {
        dpsMetric = metric switch
        {
            MeterSlotMetric.Rdps => DpsMetric.Rdps,
            MeterSlotMetric.EncDps => DpsMetric.EncDps,
            MeterSlotMetric.ExtDps => DpsMetric.ExtDps,
            _ => DpsMetric.Dps,
        };
        return metric is MeterSlotMetric.Dps or MeterSlotMetric.Rdps or
            MeterSlotMetric.EncDps or MeterSlotMetric.ExtDps;
    }

    public static bool ReplacePrimaryMetric(MeterWindowProfile profile, MeterSortMode mode)
    {
        var targetMetric = mode == MeterSortMode.Hps
            ? MeterSlotMetric.Hps
            : MeterSlotMetric.Dps;
        var source = profile.Slots.FirstOrDefault(slot =>
            slot.Visible &&
            (mode == MeterSortMode.Hps
                ? slot.Metric is MeterSlotMetric.Dps or MeterSlotMetric.Rdps or
                    MeterSlotMetric.EncDps or MeterSlotMetric.ExtDps
                : slot.Metric == MeterSlotMetric.Hps));
        var existingTarget = profile.Slots.FirstOrDefault(slot =>
            slot.Metric == targetMetric && !ReferenceEquals(slot, source));
        if (source is not null)
        {
            // Swap with an existing target instead of creating duplicates. This keeps
            // every user-defined position while the leading rate follows the ranking mode.
            var sourceMetric = source.Metric;
            source.Metric = targetMetric;
            source.Visible = true;
            if (existingTarget is not null)
            {
                existingTarget.Metric = sourceMetric;
                // The source now owns the active rate. Keeping the displaced target
                // visible would render a duplicate DPS/HPS value after a mode switch.
                existingTarget.Visible = false;
            }
            return true;
        }

        if (existingTarget is not null)
        {
            if (existingTarget.Visible)
            {
                return false;
            }
            existingTarget.Visible = true;
            return true;
        }

        profile.Slots.Add(new MeterSlotDefinition(
            targetMetric,
            0,
            0,
            4,
            2,
            MeterSlotAlignment.Left));
        return true;
    }

    public static bool HasTeamSummary(IEnumerable<MeterSlotDefinition> slots)
        => slots.Any(static slot =>
            slot.Visible &&
            IsTeamSummaryMetric(slot.Metric));

    public static bool IsTeamSummaryMetric(MeterSlotMetric metric)
        => metric is MeterSlotMetric.TotalDamage or MeterSlotMetric.TotalHealing or MeterSlotMetric.TeamDps;

    public static double TeamDps(Encounter encounter)
        // A team rate shares one combat clock, unlike personal DPS values which
        // may use different active times. Always include the full encounter even
        // when the view filters to self, healers, or damage/tank players.
        => encounter.TotalDamage / Math.Max(1, encounter.EffectiveDuration.TotalSeconds);

    public static string TeamSummaryValue(MeterSlotMetric metric, Encounter encounter)
        => metric switch
        {
            MeterSlotMetric.TeamDps => $"{TeamDps(encounter):N0}",
            MeterSlotMetric.TotalHealing => MeterWindow.FormatCompactNumber(encounter.TotalHealing),
            MeterSlotMetric.TotalDamage => MeterWindow.FormatCompactNumber(encounter.TotalDamage),
            _ => string.Empty,
        };

    public static bool IsAlliance(Encounter encounter, IEnumerable<CombatantRow> rows)
        => encounter.PartyCapacity > 8 ||
           rows.Where(static row => row.PartyGroup > 0)
               .Select(static row => row.PartyGroup)
               .Distinct()
               .Skip(1)
               .Any();

    public static int ResolveLocalPartyGroup(IEnumerable<CombatantRow> rows)
    {
        var localGroup = rows.FirstOrDefault(static row => row.IsLocalPlayer)?.PartyGroup ?? 0;
        return localGroup is > 0 and <= 3
            ? localGroup
            : rows.Select(static row => row.PartyGroup)
                .FirstOrDefault(static group => group is > 0 and <= 3);
    }

    // One rule for all three meters: the team's Limit Break row closes whatever players a meter
    // shows. Each meter used to pick its players and lose the row on the way, so a Limit Break
    // showed nowhere. Without damage it is left out: that is a tank's or healer's Limit Break, or
    // one cast by somebody this party does not include, and would only add an empty line.
    public static IReadOnlyList<CombatantRow> WithLimitBreak(
        IReadOnlyList<CombatantRow> players,
        IEnumerable<CombatantRow> all)
    {
        var limitBreak = all.FirstOrDefault(static row =>
            MeterService.IsLimitBreak(row.Id, row.Name) && row.TotalDamage > 0);
        var withoutIt = players.Any(static row => MeterService.IsLimitBreak(row.Id, row.Name))
            ? players.Where(static row => !MeterService.IsLimitBreak(row.Id, row.Name)).ToArray()
            : players;
        return limitBreak is null ? withoutIt : [.. withoutIt, limitBreak with { Rank = null }];
    }

    public static IReadOnlyList<CombatantRow> SelectParty(
        IEnumerable<CombatantRow> rows,
        int partyGroup,
        int maximumPlayers = 8)
    {
        var materialized = rows.Where(static row => !MeterService.IsLimitBreak(row.Id, row.Name))
            .ToArray();
        var selected = partyGroup is > 0 and <= 3
            ? materialized.Where(row => row.PartyGroup == partyGroup).ToArray()
            : materialized.Where(static row => row.PartyGroup == 0).ToArray();
        if (selected.Length == 0)
        {
            selected = materialized;
        }
        return selected.Take(Math.Max(1, maximumPlayers)).ToArray();
    }

    public static void DrawTeamSummary(
        string id,
        Encounter encounter,
        IEnumerable<MeterSlotDefinition> slots,
        UiText text,
        Vector4 labelColor,
        Vector4 valueColor,
        MeterPreviewInteraction? previewInteraction = null,
        float? maximumCellWidth = null,
        float cellSpacing = 0)
    {
        var summaries = slots.Where(static slot =>
                slot.Visible &&
                IsTeamSummaryMetric(slot.Metric))
            .GroupBy(static slot => slot.Metric)
            .Select(static group => group.First())
            .ToArray();
        if (summaries.Length == 0)
        {
            return;
        }

        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X);
        ImGui.InvisibleButton($"team-summary-{id}", new Vector2(width, TeamSummaryHeight));
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddLine(
            start,
            start + new Vector2(width, 0),
            ImGui.GetColorU32(new Vector4(labelColor.X, labelColor.Y, labelColor.Z, 0.45f)));
        var (cellWidth, cellStride) = ResolveTeamSummaryCells(width, summaries.Length, maximumCellWidth, cellSpacing);
        for (var index = 0; index < summaries.Length; index++)
        {
            var metric = summaries[index].Metric;
            var label = Label(metric, text);
            var value = TeamSummaryValue(metric, encounter);
            var cellStart = start + new Vector2(index * cellStride, 8);
            var valueSize = ImGui.CalcTextSize(value);
            var labelWidth = cellWidth - valueSize.X - 14;
            var visibleLabel = labelWidth > ImGui.GetFontSize() ? TrimToWidth(label, labelWidth) : "";
            drawList.PushClipRect(new(cellStart.X, start.Y), new(cellStart.X + cellWidth, start.Y + TeamSummaryHeight), true);
            MeterBackground.AddText(drawList, cellStart, ImGui.GetColorU32(MeterBackground.Foreground(labelColor)), visibleLabel);
            MeterBackground.AddText(drawList,
                new Vector2(cellStart.X + cellWidth - valueSize.X - 6, cellStart.Y),
                ImGui.GetColorU32(MeterBackground.Foreground(valueColor)),
                value);
            drawList.PopClipRect();
            if (ImGui.IsMouseHoveringRect(new(cellStart.X, start.Y), new(cellStart.X + cellWidth, start.Y + TeamSummaryHeight)))
                DactUi.Tooltip($"{label}: {value}");
            previewInteraction?.Observe(
                summaries[index],
                new Vector2(cellStart.X, start.Y),
                new Vector2(cellStart.X + cellWidth, start.Y + TeamSummaryHeight),
                drawList);
        }
    }

    /// <summary>
    /// The width of one team total and the distance between two. Without a maximum the totals
    /// split the whole row, as the vertical meters do. With one (the horizontal meter) each stays
    /// at most that wide and they sit side by side from the left, spaced like the player modules
    /// above; a window too narrow for that falls back to sharing what there is.
    /// </summary>
    internal static (float Width, float Stride) ResolveTeamSummaryCells(
        float rowWidth,
        int count,
        float? maximumCellWidth,
        float cellSpacing)
    {
        if (maximumCellWidth is not { } maximum || count <= 0)
        {
            var share = rowWidth / Math.Max(1, count);
            return (share, share);
        }

        var width = Math.Max(1, Math.Min(maximum, (rowWidth - (cellSpacing * (count - 1))) / count));
        return (width, width + cellSpacing);
    }

    public static string TrimToWidth(string value, float maximumWidth)
    {
        if (string.IsNullOrEmpty(value) || ImGui.CalcTextSize(value).X <= maximumWidth)
        {
            return value;
        }

        const string ellipsis = "…";
        var length = value.Length;
        while (length > 1 && ImGui.CalcTextSize(value[..length] + ellipsis).X > maximumWidth)
        {
            length--;
        }

        return value[..length] + ellipsis;
    }

    private static string FormatPercent(double? value)
        => value is null ? "--" : $"{value:N1}%";
}

internal readonly struct MeterFontScaleScope : IDisposable
{
    public MeterFontScaleScope(float scale)
    {
        ImGui.SetWindowFontScale(Math.Clamp(scale, 0.75f, 1.8f));
    }

    public void Dispose() => ImGui.SetWindowFontScale(1);
}
