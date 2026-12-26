using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Meter;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

public enum CombatDrilldownTab
{
    OutgoingDamage = 0,
    OutgoingHealing = 1,
    IncomingDamage = 2,
    IncomingHealing = 3,
    DeathRecap = 4,
}

/// <summary>
/// Renders per-combatant skill breakdowns (outgoing/incoming damage and healing, overheal,
/// crit/direct-hit stats) and pre-death timelines using DACT's 1.0 UI kit.
/// </summary>
internal sealed class CombatDrilldownView
{
    private static readonly Vector4 HealingGreen = new(0.42f, 0.85f, 0.58f, 1f);
    private Guid? lastEncounterId;
    private int expandedDeathIndex;

    public string? SelectedCombatantId { get; private set; }

    public CombatDrilldownTab ActiveTab { get; set; } = CombatDrilldownTab.OutgoingDamage;

    public void SelectCombatant(string? combatantId, CombatDrilldownTab? tab = null)
    {
        SelectedCombatantId = string.IsNullOrWhiteSpace(combatantId) ? null : combatantId;
        if (tab is { } requestedTab)
        {
            ActiveTab = requestedTab;
        }
        expandedDeathIndex = 0;
    }

    public void ToggleCombatant(string combatantId)
    {
        if (string.Equals(SelectedCombatantId, combatantId, StringComparison.OrdinalIgnoreCase))
        {
            SelectedCombatantId = null;
        }
        else
        {
            SelectedCombatantId = combatantId;
        }
        expandedDeathIndex = 0;
    }

    public void ResetForEncounter(Guid encounterId)
    {
        if (lastEncounterId == encounterId)
        {
            return;
        }

        lastEncounterId = encounterId;
        SelectedCombatantId = null;
        expandedDeathIndex = 0;
    }

    // The breakdown as a card on a page that scrolls by itself (战斗记录、日志回放).
    public void Draw(Encounter encounter, MeterSettings meterSettings, UiText text, string idPrefix)
    {
        var selected = ResolveSelected(encounter);
        DactUi.BeginCard($"{idPrefix}-drilldown-card", null);
        var clearLabel = text.Get("查看全队", "All party");
        DactUi.CardTitleRow(
            text.Get("战斗明细", "Combat details"),
            null,
            selected is null ? 0 : DactUi.ButtonWidth(clearLabel, ButtonKind.Ghost),
            selected is null
                ? null
                : () =>
                {
                    if (DactUi.Button(clearLabel + $"##{idPrefix}-clear-filter", ButtonKind.Ghost)) SelectCombatant(null);
                });
        DactUi.Hint(selected is null
            ? text.Get("点击上方任意队员可按个人筛选明细。", "Click any party member above to filter details.")
            : text.Format(
                $"当前筛选：{FormatCombatantLabel(selected, encounter, meterSettings, text)}",
                $"Filtered: {FormatCombatantLabel(selected, encounter, meterSettings, text)}"));
        DrawBreakdown(encounter, selected, meterSettings, text, idPrefix, scrollRows: false);
        DactUi.EndCard();
    }

    // The same breakdown filling the 战斗明细 window: tabs, totals and column names stay in place
    // and only the rows scroll. The window's member list already says whose numbers these are.
    public void DrawPane(Encounter encounter, MeterSettings meterSettings, UiText text, string idPrefix)
        => DrawBreakdown(encounter, ResolveSelected(encounter), meterSettings, text, idPrefix, scrollRows: true);

    private Combatant? ResolveSelected(Encounter encounter)
    {
        if (lastEncounterId != encounter.Id)
        {
            lastEncounterId = encounter.Id;
            expandedDeathIndex = 0;
        }
        var selected = SelectedCombatantId is null
            ? null
            : encounter.Combatants.FirstOrDefault(c => string.Equals(c.Id, SelectedCombatantId, StringComparison.OrdinalIgnoreCase));
        if (selected is null) SelectedCombatantId = null;
        return selected;
    }

    private void DrawBreakdown(Encounter encounter, Combatant? selected, MeterSettings meterSettings, UiText text, string idPrefix, bool scrollRows)
    {
        var deaths = FilterDeaths(encounter, selected);
        var tabIndex = (int)ActiveTab;
        var tabLabels = new[]
        {
            text.Get("伤害构成", "Damage"),
            text.Get("治疗构成", "Healing"),
            text.Get("承受伤害", "Damage taken"),
            text.Get("承受治疗", "Healing taken"),
            deaths.Count > 0
                ? text.Format($"死亡回放 ({deaths.Count})", $"Deaths ({deaths.Count})")
                : text.Get("死亡回放", "Death recap"),
        };
        if (DactUi.Segmented($"{idPrefix}-drilldown-tabs", tabLabels, ref tabIndex, ImGui.GetContentRegionAvail().X))
        {
            ActiveTab = (CombatDrilldownTab)tabIndex;
            expandedDeathIndex = 0;
        }

        if (encounter.ActionSummaries.Count == 0 && encounter.DeathEvents.Count == 0)
        {
            DactUi.Hint(text.Get(
                "本场记录暂无技能或死亡回放明细（较早版本保存的记录仅包含汇总数据）。",
                "No skill breakdown or death recap details were recorded for this fight (older saved records only contain summary totals)."));
            return;
        }

        DactUi.Hint(FormatSummary(selected is null ? encounter.Combatants : [selected], text));
        switch (ActiveTab)
        {
            case CombatDrilldownTab.OutgoingDamage:
            case CombatDrilldownTab.IncomingDamage:
                DrawDamageRows(encounter, selected, meterSettings, text, idPrefix, scrollRows);
                break;
            case CombatDrilldownTab.OutgoingHealing:
            case CombatDrilldownTab.IncomingHealing:
                DrawHealingRows(encounter, selected, meterSettings, text, idPrefix, scrollRows);
                break;
            case CombatDrilldownTab.DeathRecap:
                BeginRows($"{idPrefix}-deaths", scrollRows);
                DrawDeathRecap(encounter, selected, deaths, meterSettings, text, idPrefix, RowsWidth(scrollRows));
                EndRows(scrollRows);
                break;
        }
    }

    // One line of totals for whoever is selected, the whole party included, so the table does not
    // jump when the selection changes.
    private string FormatSummary(IReadOnlyList<Combatant> members, UiText text)
    {
        var hits = members.Sum(static item => item.DamageHits);
        var healing = members.Sum(static item => item.TotalHealing);
        var overheal = members.Sum(static item => item.TotalHealing - item.EffectiveHealing);
        var overhealPercent = healing > 0 ? overheal * 100.0 / healing : 0;
        var heals = members.Sum(static item => item.HealHits);
        var crit = FormatPercent(members.Sum(static item => item.CriticalHits), hits);
        var direct = FormatPercent(members.Sum(static item => item.DirectHits), hits);
        var critDirect = FormatPercent(members.Sum(static item => item.CriticalDirectHits), hits);
        var critHeal = FormatPercent(members.Sum(static item => item.CriticalHeals), heals);
        return ActiveTab switch
        {
            CombatDrilldownTab.OutgoingDamage => text.Format(
                $"总伤害 {members.Sum(static item => item.TotalDamage):N0} · 命中 {hits} · 暴击 {crit} · 直击 {direct} · 直暴 {critDirect}",
                $"Damage {members.Sum(static item => item.TotalDamage):N0} · Hits {hits} · Crit {crit} · DH {direct} · CDH {critDirect}"),
            CombatDrilldownTab.OutgoingHealing => text.Format(
                $"总治疗 {healing:N0} · 有效治疗 {healing - overheal:N0} · 过量 {overheal:N0} ({overhealPercent:0.0}%) · 治疗暴击 {critHeal}",
                $"Healing {healing:N0} · Effective {healing - overheal:N0} · Overheal {overheal:N0} ({overhealPercent:0.0}%) · Crit {critHeal}"),
            _ => text.Format(
                $"总承伤 {members.Sum(static item => item.TotalDamageTaken):N0} · 承受治疗 {members.Sum(static item => item.TotalHealingTaken):N0} · 死亡 {members.Sum(static item => item.Deaths)}",
                $"Damage taken {members.Sum(static item => item.TotalDamageTaken):N0} · Healing taken {members.Sum(static item => item.TotalHealingTaken):N0} · Deaths {members.Sum(static item => item.Deaths)}"),
        };
    }

    // ---- Rows: one name on the left that takes the free width, numbers right-aligned under their
    // column names. DropOrder says which column goes first when the window is too narrow; every
    // number is also in the row's tooltip.

    private const float RowHeight = 32, HeaderHeight = 24, NameWidth = 130;

    private readonly record struct NumberColumn(string Label, float Width, int DropOrder = 0);

    private static float RowsWidth(bool scrollRows)
        => ImGui.GetContentRegionAvail().X - (scrollRows && ImGui.GetScrollMaxY() <= 0 ? ImGui.GetStyle().ScrollbarSize : 0);

    private static NumberColumn[] FitColumns(NumberColumn[] columns, float width)
    {
        var shown = columns.ToList();
        while (shown.Sum(static column => column.Width) * DactUi.S + NameWidth * DactUi.S > width &&
               shown.Where(static column => column.DropOrder > 0).OrderBy(static column => column.DropOrder).FirstOrDefault() is { Width: > 0 } drop)
            shown.Remove(drop);
        return [.. shown];
    }

    // Column names, then the rows; in the window the rows scroll below the names.
    private static void DrawTable<T>(string id, string nameLabel, NumberColumn[] all, IReadOnlyList<T> rows, bool scrollRows,
        Func<T, (string Name, string? Detail, float Share, Vector4 Bar)> name, Func<T, string, (string Value, Vector4? Color)> number, Func<T, string> tooltip)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        // The scrollbar's room is always kept free: otherwise every column would shift when it appears.
        var width = ImGui.GetContentRegionAvail().X - (scrollRows ? 10 * s : 0);
        var columns = FitColumns(all, width);
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        DactUi.DrawText(draw, start + new Vector2(8 * s, 0), HeaderHeight * s, nameLabel, palette.Muted, DactFonts.Small);
        var right = start.X + width - 8 * s;
        for (var i = columns.Length - 1; i >= 0; i--)
        {
            string label;
            using (DactFonts.Push(DactFonts.Small)) label = DactUi.Fit(columns[i].Label, columns[i].Width * s - 6 * s);
            DactUi.DrawText(draw, new Vector2(right - DactUi.TextWidth(label, DactFonts.Small), start.Y), HeaderHeight * s, label, palette.Muted, DactFonts.Small);
            right -= columns[i].Width * s;
        }
        draw.AddRectFilled(start + new Vector2(0, HeaderHeight * s), start + new Vector2(width, HeaderHeight * s + Math.Max(1, s)), DactUi.U32(DactUi.DividerColor));
        using var gap = DactUi.Gap(0);
        ImGui.Dummy(new Vector2(width, HeaderHeight * s + Math.Max(1, s)));

        BeginRows(id, scrollRows);
        draw = ImGui.GetWindowDrawList();
        foreach (var row in rows)
        {
            start = ImGui.GetCursorScreenPos();
            var size = new Vector2(width, RowHeight * s);
            ImGui.Dummy(size);
            // Alliance raids list hundreds of skills; only the visible ones are measured and drawn.
            if (!ImGui.IsItemVisible()) continue;
            var hovered = ImGui.IsItemHovered();
            if (hovered) draw.AddRectFilled(start, start + size, DactUi.U32(palette.Hover with { W = .55f }), 5 * s);
            right = start.X + width - 8 * s;
            for (var i = columns.Length - 1; i >= 0; i--)
            {
                var (value, color) = number(row, columns[i].Label);
                DactUi.DrawText(draw, new Vector2(right - DactUi.TextWidth(value), start.Y), size.Y, value, color ?? palette.Text);
                right -= columns[i].Width * s;
            }
            var (title, detail, share, bar) = name(row);
            var left = start.X + 8 * s;
            var room = right - left - 4 * s;
            var shownTitle = DactUi.Fit(title, room);
            DactUi.DrawText(draw, new Vector2(left, start.Y - 2 * s), size.Y, shownTitle, palette.Text);
            var used = DactUi.TextWidth(shownTitle) + 8 * s;
            if (!string.IsNullOrEmpty(detail) && room - used > 24 * s)
            {
                string shownDetail;
                using (DactFonts.Push(DactFonts.Small)) shownDetail = DactUi.Fit(detail, room - used);
                DactUi.DrawText(draw, new Vector2(left + used, start.Y - 2 * s), size.Y, shownDetail, palette.Muted, DactFonts.Small);
            }
            // The bar runs under the name, not behind it, and the longest one is the top skill.
            var barTop = start + new Vector2(8 * s, size.Y - 6 * s);
            draw.AddRectFilled(barTop, barTop + new Vector2(Math.Max(2 * s, room * Math.Clamp(share, 0, 1)), 2 * s), DactUi.U32(bar), s);
            if (hovered) DactUi.Tooltip(tooltip(row));
        }
        EndRows(scrollRows);
    }

    private static void BeginRows(string id, bool scrollRows)
    {
        if (!scrollRows) return;
        var muted = DactTheme.Palette.Muted;
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * DactUi.S);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, muted with { W = .28f });
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, muted with { W = .45f });
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, muted with { W = .6f });
        ImGui.BeginChild(id, new Vector2(-1, -1), false, ImGuiWindowFlags.NoBackground);
        if (DactTheme.Palette.Knit) KnitSkin.DrawScrollbar();
        else if (DactTheme.Palette.Vapor) VaporMacSkin.DrawScrollbar();
    }

    private static void EndRows(bool scrollRows)
    {
        if (!scrollRows) return;
        ImGui.EndChild();
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();
    }

    private void DrawDamageRows(Encounter encounter, Combatant? selected, MeterSettings meterSettings, UiText text, string idPrefix, bool scrollRows)
    {
        var incoming = ActiveTab == CombatDrilldownTab.IncomingDamage;
        var rows = FilterActions(encounter, selected, incoming ? ActionSummaryKind.IncomingDamage : ActionSummaryKind.OutgoingDamage)
            .OrderByDescending(static item => item.TotalDamage)
            .ThenByDescending(static item => item.Uses)
            .ToArray();
        if (rows.Length == 0)
        {
            DactUi.Hint(incoming
                ? text.Get("暂无承受伤害明细。", "No incoming damage details recorded.")
                : text.Get("暂无伤害技能明细。", "No outgoing damage skill details recorded."));
            return;
        }

        var total = Math.Max(1, rows.Sum(static item => item.TotalDamage));
        var top = Math.Max(1, rows[0].TotalDamage);
        var bar = incoming ? DactUi.Danger with { W = .75f } : DactTheme.Palette.Accent with { W = .75f };
        string uses = text.Get("次数", "Uses"), damage = text.Get("伤害", "Damage"), share = text.Get("占比", "Share"), average = text.Get("均伤", "Avg"),
            last = incoming ? text.Get("最高", "Max") : text.Get("暴/直", "Crit/DH");
        double Share(ActionSummary row) => row.TotalDamage * 100.0 / total;
        double Average(ActionSummary row) => row.Uses > 0 ? row.TotalDamage / (double)row.Uses : 0;
        DrawTable($"{idPrefix}-{(incoming ? "inc" : "out")}-dmg", text.Get("技能", "Action"),
            [new(uses, 48), new(damage, 72), new(share, 62), new(average, 72, 1), new(last, incoming ? 72 : 88, 2)],
            rows, scrollRows,
            row => (row.ActionName, FormatPeople(row, encounter, selected, meterSettings, text, incoming), row.TotalDamage / (float)top, bar),
            (row, column) => column == uses ? (row.Uses.ToString("N0"), DactTheme.Palette.Muted)
                : column == damage ? (FormatCompact(row.TotalDamage), null)
                : column == share ? ($"{Share(row):0.0}%", null)
                : column == average ? (FormatCompact(Average(row)), DactTheme.Palette.Muted)
                : (incoming ? row.MaxAmount > 0 ? FormatCompact(row.MaxAmount) : "--" : $"{FormatShortPercent(row.Crits, row.Uses)}/{FormatShortPercent(row.DirectHits, row.Uses)}", DactTheme.Palette.Muted),
            row =>
            {
                var tip = FormatTipTitle(row, FormatPeople(row, encounter, selected, meterSettings, text, incoming)) + "\n" + text.Format(
                    $"总计 {row.TotalDamage:N0} ({Share(row):0.0}%) · 次数 {row.Uses} · 均伤 {Average(row):N0}",
                    $"Total {row.TotalDamage:N0} ({Share(row):0.0}%) · Uses {row.Uses} · Avg {Average(row):N0}");
                if (row.MaxAmount > 0) tip += "\n" + text.Format(
                    $"最低 {row.MinAmount:N0} · 最高 {row.MaxAmount:N0}",
                    $"Min {row.MinAmount:N0} · Max {row.MaxAmount:N0}");
                return tip + "\n" + text.Format(
                    $"暴击 {row.Crits} ({FormatPercent(row.Crits, row.Uses)}) · 直击 {row.DirectHits} ({FormatPercent(row.DirectHits, row.Uses)}) · 直暴 {row.CriticalDirectHits} ({FormatPercent(row.CriticalDirectHits, row.Uses)})",
                    $"Crit {row.Crits} ({FormatPercent(row.Crits, row.Uses)}) · DH {row.DirectHits} ({FormatPercent(row.DirectHits, row.Uses)}) · CDH {row.CriticalDirectHits} ({FormatPercent(row.CriticalDirectHits, row.Uses)})");
            });
    }

    private void DrawHealingRows(Encounter encounter, Combatant? selected, MeterSettings meterSettings, UiText text, string idPrefix, bool scrollRows)
    {
        var incoming = ActiveTab == CombatDrilldownTab.IncomingHealing;
        var rows = FilterActions(encounter, selected, incoming ? ActionSummaryKind.IncomingHealing : ActionSummaryKind.OutgoingHealing)
            .OrderByDescending(static item => item.TotalHealing)
            .ThenByDescending(static item => item.Uses)
            .ToArray();
        if (rows.Length == 0)
        {
            DactUi.Hint(incoming
                ? text.Get("暂无承受治疗明细。", "No incoming healing details recorded.")
                : text.Get("暂无治疗技能明细。", "No outgoing healing skill details recorded."));
            return;
        }

        var total = Math.Max(1, rows.Sum(static item => item.TotalHealing));
        var top = Math.Max(1, rows[0].TotalHealing);
        string uses = text.Get("次数", "Uses"), healing = text.Get("总治疗", "Healing"), effective = text.Get("有效", "Effective"),
            overheal = text.Get("过量%", "Overheal"), crit = text.Get("暴击%", "Crit%");
        DrawTable($"{idPrefix}-{(incoming ? "inc" : "out")}-heal", text.Get("技能", "Action"),
            [new(uses, 48), new(healing, 72), new(effective, 76), new(overheal, 74), new(crit, 66, 1)],
            rows, scrollRows,
            row => (row.ActionName, FormatPeople(row, encounter, selected, meterSettings, text, incoming), row.TotalHealing / (float)top, HealingGreen with { W = .75f }),
            (row, column) => column == uses ? (row.Uses.ToString("N0"), DactTheme.Palette.Muted)
                : column == healing ? (FormatCompact(row.TotalHealing), null)
                : column == effective ? (FormatCompact(row.EffectiveHealing), null)
                : column == overheal ? ($"{row.OverhealPercent:0.0}%", row.OverhealPercent >= 50 ? DactUi.Danger : row.OverhealPercent >= 30 ? DactTheme.Palette.Gold : DactTheme.Palette.Muted)
                : (FormatPercent(row.Crits, row.Uses), DactTheme.Palette.Muted),
            row =>
            {
                var share = row.TotalHealing * 100.0 / total;
                var average = row.Uses > 0 ? row.TotalHealing / (double)row.Uses : 0;
                return FormatTipTitle(row, FormatPeople(row, encounter, selected, meterSettings, text, incoming)) + "\n" + text.Format(
                    $"总治疗 {row.TotalHealing:N0} ({share:0.0}%) · 有效 {row.EffectiveHealing:N0} · 过量 {row.TotalOverheal:N0} ({row.OverhealPercent:0.0}%)",
                    $"Healing {row.TotalHealing:N0} ({share:0.0}%) · Effective {row.EffectiveHealing:N0} · Overheal {row.TotalOverheal:N0} ({row.OverhealPercent:0.0}%)") + "\n" + text.Format(
                    $"次数 {row.Uses} · 均疗 {average:N0} · 最高 {row.MaxAmount:N0} · 暴击 {row.Crits} ({FormatPercent(row.Crits, row.Uses)})",
                    $"Uses {row.Uses} · Avg {average:N0} · Max {row.MaxAmount:N0} · Crit {row.Crits} ({FormatPercent(row.Crits, row.Uses)})");
            });
    }

    // Who a row belongs to, next to the skill: nothing for the selected member's own skills,
    // otherwise the caster and, for the whole party's incoming rows, who was hit or healed.
    private static string? FormatPeople(ActionSummary row, Encounter encounter, Combatant? selected, MeterSettings meterSettings, UiText text, bool incoming)
    {
        var owner = selected is null ? FormatCombatantOwner(row.CombatantId, encounter, meterSettings, text) : null;
        if (!incoming) return owner;
        var source = PlayerIdentityFormatter.FormatPartyOrRawName(row.CounterpartyName, row.CounterpartyName, encounter.Combatants, meterSettings, text);
        return owner is null ? source : string.IsNullOrWhiteSpace(source) ? owner : $"{source} → {owner}";
    }

    private static string FormatTipTitle(ActionSummary row, string? people)
        => string.IsNullOrWhiteSpace(people) ? row.ActionName : $"{row.ActionName}\n{people}";

    private void DrawDeathRecap(
        Encounter encounter,
        Combatant? selected,
        IReadOnlyList<DeathEvent> deaths,
        MeterSettings meterSettings,
        UiText text,
        string idPrefix,
        float width)
    {
        if (deaths.Count == 0)
        {
            DactUi.Hint(encounter.TotalDeaths > 0 && selected is null
                ? text.Get(
                    "本场存在死亡记录，但未采集到死亡回放时间线。",
                    "Deaths were counted for this fight, but no death recap timeline was captured.")
                : text.Get("本场暂无死亡记录。", "No deaths recorded."));
            return;
        }

        if (expandedDeathIndex >= deaths.Count) expandedDeathIndex = 0;
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        using var gap = DactUi.Gap(6);
        for (var index = 0; index < deaths.Count; index++)
        {
            var death = deaths[index];
            var expanded = expandedDeathIndex == index;
            var elapsed = death.Timestamp - encounter.StartTime;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            var victimName = PlayerIdentityFormatter.FormatCombatantId(death.CombatantId, death.CombatantName, encounter.Combatants, meterSettings, text);
            var killerText = FormatKillerSummary(death, encounter, meterSettings, text);

            ImGui.PushID($"{idPrefix}-death-{index}");
            var start = ImGui.GetCursorScreenPos();
            var size = new Vector2(width, 34 * s);
            if (ImGui.InvisibleButton("death-header", size)) expandedDeathIndex = expanded ? -1 : index;
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(start, start + size, DactUi.U32(expanded ? DactUi.DangerSoft : hovered ? palette.Hover : DactUi.Field), 6 * s);
            var x = start.X + 10 * s;
            DactIcons.Draw(draw, expanded ? "chevronDown" : "chevronRight", new Vector2(x, start.Y + 10 * s), 14 * s, palette.Muted);
            x += 22 * s;
            var time = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            DactUi.DrawText(draw, new Vector2(x, start.Y), size.Y, time, DactUi.Danger);
            x += DactUi.TextWidth(time) + 10 * s;

            // The name keeps at least half of the free width; the full text is in the tooltip.
            var right = start.X + width - 10 * s;
            var nameWidth = Math.Min(DactUi.TextWidth(victimName), (right - x) * .5f);
            string fittedKiller;
            using (DactFonts.Push(DactFonts.Small)) fittedKiller = DactUi.Fit(killerText, right - x - nameWidth - 12 * s);
            var fittedVictim = DactUi.Fit(victimName, nameWidth + 1);
            DactUi.DrawText(draw, new Vector2(x, start.Y), size.Y, fittedVictim, palette.Text);
            DactUi.DrawText(draw, new Vector2(right - DactUi.TextWidth(fittedKiller, DactFonts.Small), start.Y), size.Y, fittedKiller, palette.Muted, DactFonts.Small);
            if (hovered && (fittedKiller != killerText || fittedVictim != victimName)) DactUi.Tooltip($"{victimName}\n{killerText}");
            if (expanded) DrawDeathRecapTimeline(death, encounter, meterSettings, text, width);
            ImGui.PopID();
        }
    }

    private static void DrawDeathRecapTimeline(DeathEvent death, Encounter encounter, MeterSettings meterSettings, UiText text, float width)
    {
        if (death.RecapEvents is not { Count: > 0 } events)
        {
            DactUi.Hint(text.Get(
                "未捕获到死亡前 15 秒内的承伤或受治疗事件。",
                "No incoming damage or healing events were captured within 15 seconds before this death."));
            return;
        }

        var s = DactUi.S;
        var palette = DactTheme.Palette;
        using var gap = DactUi.Gap(0);
        foreach (var item in events)
        {
            var start = ImGui.GetCursorScreenPos();
            var size = new Vector2(width, 28 * s);
            ImGui.Dummy(size);
            if (!ImGui.IsItemVisible()) continue;
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            if (hovered) draw.AddRectFilled(start, start + size, DactUi.U32(palette.Hover with { W = .55f }), 5 * s);

            var seconds = (item.Timestamp - death.Timestamp).TotalSeconds;
            var time = seconds <= -0.05 ? $"{seconds:0.0}s" : "0.0s";
            var x = start.X + 74 * s;
            DactUi.DrawText(draw, new Vector2(x - DactUi.TextWidth(time, DactFonts.Small), start.Y), size.Y, time, palette.Muted, DactFonts.Small);
            var amount = item.Kind == DeathRecapEventKind.Damage ? $"-{item.Amount:N0}" : $"+{item.Amount:N0}";
            x += 88 * s;
            DactUi.DrawText(draw, new Vector2(x - DactUi.TextWidth(amount), start.Y), size.Y, amount, item.Kind == DeathRecapEventKind.Damage ? DactUi.Danger : HealingGreen);
            x += 14 * s;

            var right = start.X + width - 10 * s;
            var hp = FormatHpAfter(item, out var ratio);
            DactUi.DrawText(draw, new Vector2(right - DactUi.TextWidth(hp, DactFonts.Small), start.Y), size.Y, hp, palette.Muted, DactFonts.Small);
            right -= 96 * s;
            // In a narrow window the skill's name needs the room more than the bar does.
            if (ratio is { } filled && right - x >= 220 * s)
            {
                var barMin = new Vector2(right - 60 * s, start.Y + size.Y * .5f - 2 * s);
                draw.AddRectFilled(barMin, barMin + new Vector2(60, 4) * s, DactUi.U32(palette.Muted with { W = .22f }), 2 * s);
                if (filled > 0)
                    draw.AddRectFilled(barMin, barMin + new Vector2(60 * s * filled, 4 * s), DactUi.U32(filled <= .3f ? palette.Gold : HealingGreen), 2 * s);
                right -= 60 * s;
            }

            var source = PlayerIdentityFormatter.FormatPartyOrRawName(item.SourceId, item.SourceName, encounter.Combatants, meterSettings, text);
            var tags = FormatRecapTags(item, text);
            var action = string.IsNullOrEmpty(tags) ? $"{item.ActionName} · {source}" : $"{item.ActionName} · {source} ({tags})";
            var fitted = DactUi.Fit(action, right - 10 * s - x);
            DactUi.DrawText(draw, new Vector2(x, start.Y), size.Y, fitted, palette.Text);
            if (!hovered) continue;
            var tip = fitted == action ? string.Empty : action;
            if (ratio is not null)
                tip += (tip.Length > 0 ? "\n" : string.Empty) + text.Format(
                    $"剩余血量 {item.TargetHpAfter:N0} / {item.TargetMaxHp:N0} ({ratio * 100:0.0}%)",
                    $"HP after {item.TargetHpAfter:N0} / {item.TargetMaxHp:N0} ({ratio * 100:0.0}%)");
            if (tip.Length > 0) DactUi.Tooltip(tip);
        }
        ImGui.Dummy(new Vector2(width, 4 * s));
    }

    private static string FormatHpAfter(DeathRecapEvent item, out float? ratio)
    {
        ratio = null;
        if (item.TargetHpAfter is not { } after) return "--";
        var hp = Math.Max(0, after);
        if (item.TargetMaxHp is not > 0) return FormatCompact(hp);
        ratio = (float)Math.Clamp(hp / (double)item.TargetMaxHp.Value, 0, 1);
        return $"{FormatCompact(hp)} ({ratio * 100:0}%)";
    }

    private static IReadOnlyList<ActionSummary> FilterActions(
        Encounter encounter,
        Combatant? selected,
        ActionSummaryKind kind)
        => encounter.ActionSummaries
            .Where(item =>
                item.EffectiveKind == kind &&
                (selected is null || string.Equals(item.CombatantId, selected.Id, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

    private static IReadOnlyList<DeathEvent> FilterDeaths(
        Encounter encounter,
        Combatant? selected)
        => encounter.DeathEvents
            .Where(item =>
                selected is null || string.Equals(item.CombatantId, selected.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static item => item.Timestamp)
            .ToArray();

    private static string FormatCombatantLabel(
        Combatant combatant,
        Encounter encounter,
        MeterSettings meterSettings,
        UiText text)
    {
        var name = MeterService.IsLimitBreak(combatant)
            ? MeterWindow.LimitBreakDisplayName
            : PlayerIdentityFormatter.Format(combatant, encounter.Combatants, meterSettings, text);
        return string.IsNullOrWhiteSpace(combatant.Job) || MeterService.IsLimitBreak(combatant)
            ? name
            : $"{JobDisplayFormatter.FormatText(combatant.Job, meterSettings.JobDisplayStyle)} · {name}";
    }

    private static string FormatCombatantOwner(
        string combatantId,
        Encounter encounter,
        MeterSettings meterSettings,
        UiText text)
        => MeterService.IsLimitBreak(combatantId, combatantId)
            ? MeterWindow.LimitBreakDisplayName
            : PlayerIdentityFormatter.FormatCombatantId(combatantId, combatantId, encounter.Combatants, meterSettings, text);

    private static string FormatKillerSummary(
        DeathEvent death,
        Encounter encounter,
        MeterSettings meterSettings,
        UiText text)
    {
        var source = string.IsNullOrWhiteSpace(death.LastDamageSource)
            ? text.Get("未知来源", "Unknown source")
            : PlayerIdentityFormatter.FormatPartyOrRawName(
                death.LastDamageSource,
                death.LastDamageSource,
                encounter.Combatants,
                meterSettings,
                text);
        if (!string.IsNullOrWhiteSpace(death.LastDamageAction) && death.LastDamageAmount > 0)
        {
            return text.Format(
                $"致命：{source} · {death.LastDamageAction} (-{death.LastDamageAmount:N0})",
                $"Fatal: {source} · {death.LastDamageAction} (-{death.LastDamageAmount:N0})");
        }
        if (!string.IsNullOrWhiteSpace(death.LastDamageAction))
        {
            return text.Format(
                $"致命：{source} · {death.LastDamageAction}",
                $"Fatal: {source} · {death.LastDamageAction}");
        }
        return text.Format($"致命来源：{source}", $"Fatal source: {source}");
    }

    private static string FormatRecapTags(DeathRecapEvent item, UiText text)
    {
        var parts = new List<string>(3);
        if (item.IsCritical && item.IsDirect)
        {
            parts.Add(text.Get("直暴", "CDH"));
        }
        else if (item.IsCritical)
        {
            parts.Add(text.Get("暴击", "Crit"));
        }
        else if (item.IsDirect)
        {
            parts.Add(text.Get("直击", "DH"));
        }
        if (item.Kind == DeathRecapEventKind.Healing && item.Overheal > 0)
        {
            parts.Add(text.Format($"过量 {FormatCompact(item.Overheal)}", $"OH {FormatCompact(item.Overheal)}"));
        }
        return string.Join(" · ", parts);
    }

    private static string FormatPercent(int count, int total)
        => total > 0 ? $"{count * 100.0 / total:0.0}%" : "--";

    private static string FormatShortPercent(int count, int total)
        => total > 0 ? $"{count * 100.0 / total:0}%" : "--";

    private static string FormatCompact(double value)
        => value >= 1_000_000 ? $"{value / 1_000_000:0.00}m"
            : value >= 10_000 ? $"{value / 1_000:0.0}k"
            : value.ToString("N0");
}
