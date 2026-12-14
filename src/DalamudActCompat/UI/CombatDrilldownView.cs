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

    public void Draw(
        Encounter encounter,
        MeterSettings meterSettings,
        UiText text,
        string idPrefix,
        bool wrapInCard = true)
    {
        if (lastEncounterId != encounter.Id)
        {
            lastEncounterId = encounter.Id;
            if (SelectedCombatantId is not null &&
                !encounter.Combatants.Any(c => string.Equals(c.Id, SelectedCombatantId, StringComparison.OrdinalIgnoreCase)))
            {
                SelectedCombatantId = null;
            }
            expandedDeathIndex = 0;
        }

        var selectedCombatant = SelectedCombatantId is not null
            ? encounter.Combatants.FirstOrDefault(c =>
                string.Equals(c.Id, SelectedCombatantId, StringComparison.OrdinalIgnoreCase))
            : null;
        if (SelectedCombatantId is not null && selectedCombatant is null)
        {
            SelectedCombatantId = null;
        }

        var hasAnyDetails = encounter.ActionSummaries.Count > 0 || encounter.DeathEvents.Count > 0;
        var s = DactUi.S;

        if (wrapInCard)
        {
            DactUi.BeginCard($"{idPrefix}-drilldown-card", null);
        }

        var clearLabel = text.Get("查看全队", "All party");
        var headerActionWidth = selectedCombatant is null
            ? 0
            : DactUi.ButtonWidth(clearLabel, ButtonKind.Ghost);
        var subtitle = selectedCombatant is null
            ? text.Get("点击上方任意队员可按个人筛选明细。", "Click any party member above to filter details.")
            : text.Format(
                $"当前筛选：{FormatCombatantLabel(selectedCombatant, encounter, meterSettings, text)}",
                $"Filtered: {FormatCombatantLabel(selectedCombatant, encounter, meterSettings, text)}");
        DactUi.CardTitleRow(
            text.Get("战斗明细", "Combat details"),
            null,
            headerActionWidth,
            selectedCombatant is null
                ? null
                : () =>
                {
                    if (DactUi.Button(clearLabel + $"##{idPrefix}-clear-filter", ButtonKind.Ghost))
                    {
                        SelectedCombatantId = null;
                        expandedDeathIndex = 0;
                    }
                });
        DactUi.Hint(subtitle);

        var filteredDeaths = FilterDeaths(encounter, selectedCombatant);
        var deathTabLabel = filteredDeaths.Count > 0
            ? text.Format($"死亡回放 ({filteredDeaths.Count})", $"Deaths ({filteredDeaths.Count})")
            : text.Get("死亡回放", "Death recap");
        var tabIndex = (int)ActiveTab;
        var tabLabels = new[]
        {
            text.Get("伤害构成", "Damage"),
            text.Get("治疗构成", "Healing"),
            text.Get("承受伤害", "Damage taken"),
            text.Get("承受治疗", "Healing taken"),
            deathTabLabel,
        };
        if (DactUi.Segmented($"{idPrefix}-drilldown-tabs", tabLabels, ref tabIndex, ImGui.GetContentRegionAvail().X))
        {
            ActiveTab = (CombatDrilldownTab)tabIndex;
            expandedDeathIndex = 0;
        }

        if (!hasAnyDetails)
        {
            DactUi.Hint(text.Get(
                "本场记录暂无技能或死亡回放明细（较早版本保存的记录仅包含汇总数据）。",
                "No skill breakdown or death recap details were recorded for this fight (older saved records only contain summary totals)."));
            if (wrapInCard)
            {
                DactUi.EndCard();
            }
            return;
        }

        DrawMemberSummaryStrip(encounter, selectedCombatant, text);

        switch (ActiveTab)
        {
            case CombatDrilldownTab.OutgoingDamage:
                DrawDamageTable(encounter, selectedCombatant, meterSettings, text, idPrefix, incoming: false);
                break;
            case CombatDrilldownTab.OutgoingHealing:
                DrawHealingTable(encounter, selectedCombatant, meterSettings, text, idPrefix, incoming: false);
                break;
            case CombatDrilldownTab.IncomingDamage:
                DrawDamageTable(encounter, selectedCombatant, meterSettings, text, idPrefix, incoming: true);
                break;
            case CombatDrilldownTab.IncomingHealing:
                DrawHealingTable(encounter, selectedCombatant, meterSettings, text, idPrefix, incoming: true);
                break;
            case CombatDrilldownTab.DeathRecap:
                DrawDeathRecap(encounter, selectedCombatant, filteredDeaths, meterSettings, text, idPrefix);
                break;
        }

        if (wrapInCard)
        {
            DactUi.EndCard();
        }
    }

    private void DrawMemberSummaryStrip(
        Encounter encounter,
        Combatant? selected,
        UiText text)
    {
        if (selected is null)
        {
            return;
        }

        var summaryText = ActiveTab switch
        {
            CombatDrilldownTab.OutgoingDamage => text.Format(
                $"总伤害 {selected.TotalDamage:N0} · 命中 {selected.DamageHits} · 暴击 {FormatPercent(selected.CriticalHits, selected.DamageHits)} · 直击 {FormatPercent(selected.DirectHits, selected.DamageHits)} · 直暴 {FormatPercent(selected.CriticalDirectHits, selected.DamageHits)}",
                $"Damage {selected.TotalDamage:N0} · Hits {selected.DamageHits} · Crit {FormatPercent(selected.CriticalHits, selected.DamageHits)} · DH {FormatPercent(selected.DirectHits, selected.DamageHits)} · CDH {FormatPercent(selected.CriticalDirectHits, selected.DamageHits)}"),
            CombatDrilldownTab.OutgoingHealing => text.Format(
                $"总治疗 {selected.TotalHealing:N0} · 有效治疗 {selected.EffectiveHealing:N0} · 过量 {selected.TotalOverheal:N0} ({selected.OverhealPercent:0.0}%) · 治疗暴击 {FormatPercent(selected.CriticalHeals, selected.HealHits)}",
                $"Healing {selected.TotalHealing:N0} · Effective {selected.EffectiveHealing:N0} · Overheal {selected.TotalOverheal:N0} ({selected.OverhealPercent:0.0}%) · Crit {FormatPercent(selected.CriticalHeals, selected.HealHits)}"),
            CombatDrilldownTab.IncomingDamage or CombatDrilldownTab.IncomingHealing => text.Format(
                $"总承伤 {selected.TotalDamageTaken:N0} · 承受治疗 {selected.TotalHealingTaken:N0} · 死亡 {selected.Deaths}",
                $"Damage taken {selected.TotalDamageTaken:N0} · Healing taken {selected.TotalHealingTaken:N0} · Deaths {selected.Deaths}"),
            _ => string.Empty,
        };

        if (!string.IsNullOrEmpty(summaryText))
        {
            DactUi.Wrapped(summaryText, DactUi.HintColor, DactFonts.Small);
        }
    }

    private static void DrawDamageTable(
        Encounter encounter,
        Combatant? selected,
        MeterSettings meterSettings,
        UiText text,
        string idPrefix,
        bool incoming)
    {
        var kind = incoming ? ActionSummaryKind.IncomingDamage : ActionSummaryKind.OutgoingDamage;
        var rows = FilterActions(encounter, selected, kind)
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

        var grandTotal = Math.Max(1, rows.Sum(static item => item.TotalDamage));
        var showOwnerColumn = selected is null;
        var columnCount = (showOwnerColumn ? 1 : 0) + (incoming ? 1 : 0) + 6;
        var s = DactUi.S;
        var palette = DactTheme.Palette;

        PushTableTheme(s, palette);
        if (ImGui.BeginTable(
                $"{idPrefix}-{(incoming ? "inc" : "out")}-dmg",
                columnCount,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            if (showOwnerColumn)
            {
                ImGui.TableSetupColumn(
                    incoming ? text.Get("目标", "Target") : text.Get("来源", "Source"),
                    ImGuiTableColumnFlags.WidthFixed,
                    92 * s);
            }
            if (incoming)
            {
                ImGui.TableSetupColumn(text.Get("攻击者", "Attacker"), ImGuiTableColumnFlags.WidthFixed, 108 * s);
            }
            ImGui.TableSetupColumn(text.Get("技能", "Action"), ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableSetupColumn(text.Get("次数", "Uses"), ImGuiTableColumnFlags.WidthFixed, 48 * s);
            ImGui.TableSetupColumn(text.Get("伤害", "Damage"), ImGuiTableColumnFlags.WidthFixed, 92 * s);
            ImGui.TableSetupColumn(text.Get("占比", "Share"), ImGuiTableColumnFlags.WidthFixed, 54 * s);
            ImGui.TableSetupColumn(text.Get("均伤", "Avg"), ImGuiTableColumnFlags.WidthFixed, 76 * s);
            ImGui.TableSetupColumn(
                incoming ? text.Get("最高", "Max") : text.Get("暴/直", "Crit/DH"),
                ImGuiTableColumnFlags.WidthFixed,
                incoming ? 78 * s : 88 * s);
            using (DactFonts.Push(DactFonts.Small)) ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                var share = row.TotalDamage * 100.0 / grandTotal;
                var avg = row.Uses > 0 ? row.TotalDamage / (double)row.Uses : 0;
                ImGui.TableNextRow();

                if (showOwnerColumn)
                {
                    ImGui.TableNextColumn();
                    var ownerText = FormatCombatantOwner(row.CombatantId, encounter, meterSettings, text);
                    ImGui.TextUnformatted(DactUi.Fit(ownerText, Math.Max(20 * s, ImGui.GetContentRegionAvail().X)));
                }

                if (incoming)
                {
                    ImGui.TableNextColumn();
                    var attacker = PlayerIdentityFormatter.FormatPartyOrRawName(
                        row.CounterpartyName,
                        row.CounterpartyName,
                        encounter.Combatants,
                        meterSettings,
                        text);
                    ImGui.TextUnformatted(DactUi.Fit(attacker, Math.Max(20 * s, ImGui.GetContentRegionAvail().X)));
                }

                ImGui.TableNextColumn();
                DrawSkillCellWithBar(
                    row.ActionName,
                    (float)(share / 100.0),
                    incoming ? DactUi.Danger with { W = 0.20f } : palette.Accent with { W = 0.18f });
                if (ImGui.IsItemHovered())
                {
                    var tip = $"{row.ActionName}\n" +
                              text.Format(
                                  $"总计 {row.TotalDamage:N0} ({share:0.1}%) · 次数 {row.Uses} · 均伤 {avg:N0}",
                                  $"Total {row.TotalDamage:N0} ({share:0.1}%) · Uses {row.Uses} · Avg {avg:N0}");
                    if (row.MaxAmount > 0)
                    {
                        tip += "\n" + text.Format(
                            $"最低 {row.MinAmount:N0} · 最高 {row.MaxAmount:N0}",
                            $"Min {row.MinAmount:N0} · Max {row.MaxAmount:N0}");
                    }
                    tip += "\n" + text.Format(
                        $"暴击 {row.Crits} ({FormatPercent(row.Crits, row.Uses)}) · 直击 {row.DirectHits} ({FormatPercent(row.DirectHits, row.Uses)}) · 直暴 {row.CriticalDirectHits} ({FormatPercent(row.CriticalDirectHits, row.Uses)})",
                        $"Crit {row.Crits} ({FormatPercent(row.Crits, row.Uses)}) · DH {row.DirectHits} ({FormatPercent(row.DirectHits, row.Uses)}) · CDH {row.CriticalDirectHits} ({FormatPercent(row.CriticalDirectHits, row.Uses)})");
                    DactUi.Tooltip(tip);
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Uses.ToString("N0"));

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(FormatCompact(row.TotalDamage));

                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{share:0.1}%");

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(FormatCompact(avg));

                ImGui.TableNextColumn();
                if (incoming)
                {
                    ImGui.TextUnformatted(row.MaxAmount > 0 ? FormatCompact(row.MaxAmount) : "--");
                }
                else
                {
                    ImGui.TextUnformatted($"{FormatShortPercent(row.Crits, row.Uses)}/{FormatShortPercent(row.DirectHits, row.Uses)}");
                }
            }

            ImGui.EndTable();
        }
        PopTableTheme();
    }

    private static void DrawHealingTable(
        Encounter encounter,
        Combatant? selected,
        MeterSettings meterSettings,
        UiText text,
        string idPrefix,
        bool incoming)
    {
        var kind = incoming ? ActionSummaryKind.IncomingHealing : ActionSummaryKind.OutgoingHealing;
        var rows = FilterActions(encounter, selected, kind)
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

        var grandTotal = Math.Max(1, rows.Sum(static item => item.TotalHealing));
        var showOwnerColumn = selected is null;
        var columnCount = (showOwnerColumn ? 1 : 0) + (incoming ? 1 : 0) + 6;
        var s = DactUi.S;
        var palette = DactTheme.Palette;

        PushTableTheme(s, palette);
        if (ImGui.BeginTable(
                $"{idPrefix}-{(incoming ? "inc" : "out")}-heal",
                columnCount,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            if (showOwnerColumn)
            {
                ImGui.TableSetupColumn(
                    incoming ? text.Get("目标", "Target") : text.Get("治疗者", "Healer"),
                    ImGuiTableColumnFlags.WidthFixed,
                    92 * s);
            }
            if (incoming)
            {
                ImGui.TableSetupColumn(text.Get("治疗者", "Healer"), ImGuiTableColumnFlags.WidthFixed, 96 * s);
            }
            ImGui.TableSetupColumn(text.Get("技能", "Action"), ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn(text.Get("次数", "Uses"), ImGuiTableColumnFlags.WidthFixed, 48 * s);
            ImGui.TableSetupColumn(text.Get("总治疗", "Healing"), ImGuiTableColumnFlags.WidthFixed, 86 * s);
            ImGui.TableSetupColumn(text.Get("有效", "Effective"), ImGuiTableColumnFlags.WidthFixed, 84 * s);
            ImGui.TableSetupColumn(text.Get("过量%", "Overheal"), ImGuiTableColumnFlags.WidthFixed, 64 * s);
            ImGui.TableSetupColumn(text.Get("暴击%", "Crit%"), ImGuiTableColumnFlags.WidthFixed, 58 * s);
            using (DactFonts.Push(DactFonts.Small)) ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                var share = row.TotalHealing * 100.0 / grandTotal;
                var overhealPct = row.OverhealPercent;
                var avg = row.Uses > 0 ? row.TotalHealing / (double)row.Uses : 0;
                ImGui.TableNextRow();

                if (showOwnerColumn)
                {
                    ImGui.TableNextColumn();
                    var ownerText = FormatCombatantOwner(row.CombatantId, encounter, meterSettings, text);
                    ImGui.TextUnformatted(DactUi.Fit(ownerText, Math.Max(20 * s, ImGui.GetContentRegionAvail().X)));
                }

                if (incoming)
                {
                    ImGui.TableNextColumn();
                    var healer = PlayerIdentityFormatter.FormatPartyOrRawName(
                        row.CounterpartyName,
                        row.CounterpartyName,
                        encounter.Combatants,
                        meterSettings,
                        text);
                    ImGui.TextUnformatted(DactUi.Fit(healer, Math.Max(20 * s, ImGui.GetContentRegionAvail().X)));
                }

                ImGui.TableNextColumn();
                DrawSkillCellWithBar(
                    row.ActionName,
                    (float)(share / 100.0),
                    HealingGreen with { W = 0.20f });
                if (ImGui.IsItemHovered())
                {
                    var tip = $"{row.ActionName}\n" +
                              text.Format(
                                  $"总治疗 {row.TotalHealing:N0} ({share:0.1}%) · 有效 {row.EffectiveHealing:N0} · 过量 {row.TotalOverheal:N0} ({overhealPct:0.1}%)",
                                  $"Healing {row.TotalHealing:N0} ({share:0.1}%) · Effective {row.EffectiveHealing:N0} · Overheal {row.TotalOverheal:N0} ({overhealPct:0.1}%)");
                    tip += "\n" + text.Format(
                        $"次数 {row.Uses} · 均疗 {avg:N0} · 最高 {row.MaxAmount:N0} · 暴击 {row.Crits} ({FormatPercent(row.Crits, row.Uses)})",
                        $"Uses {row.Uses} · Avg {avg:N0} · Max {row.MaxAmount:N0} · Crit {row.Crits} ({FormatPercent(row.Crits, row.Uses)})");
                    DactUi.Tooltip(tip);
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Uses.ToString("N0"));

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(FormatCompact(row.TotalHealing));

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(FormatCompact(row.EffectiveHealing));

                ImGui.TableNextColumn();
                var overhealColor = overhealPct >= 50
                    ? DactUi.Danger
                    : overhealPct >= 30
                        ? palette.Gold
                        : palette.Muted;
                ImGui.PushStyleColor(ImGuiCol.Text, DactTheme.Foreground(overhealColor));
                ImGui.TextUnformatted($"{overhealPct:0.0}%");
                ImGui.PopStyleColor();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(FormatPercent(row.Crits, row.Uses));
            }

            ImGui.EndTable();
        }
        PopTableTheme();
    }

    private void DrawDeathRecap(
        Encounter encounter,
        Combatant? selected,
        IReadOnlyList<DeathEvent> deaths,
        MeterSettings meterSettings,
        UiText text,
        string idPrefix)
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

        if (expandedDeathIndex >= deaths.Count)
        {
            expandedDeathIndex = 0;
        }

        var s = DactUi.S;
        var palette = DactTheme.Palette;
        using var gap = DactUi.Gap(8);

        for (var index = 0; index < deaths.Count; index++)
        {
            var death = deaths[index];
            var expanded = expandedDeathIndex == index;
            var elapsed = death.Timestamp - encounter.StartTime;
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }
            var victimName = PlayerIdentityFormatter.FormatCombatantId(
                death.CombatantId,
                death.CombatantName,
                encounter.Combatants,
                meterSettings,
                text);
            var killerText = FormatKillerSummary(death, encounter, meterSettings, text);

            ImGui.PushID($"{idPrefix}-death-{index}");
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var headerHeight = 32 * s;
            if (ImGui.InvisibleButton("death-header", new Vector2(width, headerHeight)))
            {
                expandedDeathIndex = expanded ? -1 : index;
            }
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var bg = expanded
                ? DactUi.DangerSoft
                : hovered
                    ? palette.Hover
                    : DactUi.Field;
            draw.AddRectFilled(start, start + new Vector2(width, headerHeight), DactUi.U32(bg), 6 * s);
            if (expanded)
            {
                draw.AddRect(start, start + new Vector2(width, headerHeight), DactUi.U32(DactUi.Danger with { W = 0.55f }), 6 * s, ImDrawFlags.None, Math.Max(1, s));
            }

            var x = start.X + 10 * s;
            DactIcons.Draw(draw, expanded ? "chevronDown" : "chevronRight", new Vector2(x, start.Y + 9 * s), 14 * s, DactUi.Danger);
            x += 18 * s;

            var badge = $"#{index + 1} · {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            DactUi.DrawPill(draw, new Vector2(x, start.Y + 6 * s), badge, PillTone.Error, false);
            x += DactUi.PillWidth(badge, false) + 8 * s;

            var right = start.X + width - 10 * s;
            var killerWidth = Math.Min(Math.Max(120 * s, (right - x) * 0.52f), DactUi.TextWidth(killerText, DactFonts.Small));
            var fittedKiller = DactUi.Fit(killerText, killerWidth);
            DactUi.DrawText(draw, new Vector2(right - DactUi.TextWidth(fittedKiller, DactFonts.Small), start.Y), headerHeight, fittedKiller, palette.Muted, DactFonts.Small);
            var fittedVictim = DactUi.Fit(victimName, Math.Max(20 * s, right - killerWidth - 10 * s - x));
            DactUi.DrawText(draw, new Vector2(x, start.Y), headerHeight, fittedVictim, palette.Text);
            if (hovered && (fittedKiller != killerText || fittedVictim != victimName))
            {
                DactUi.Tooltip($"{victimName}\n{killerText}");
            }

            if (expanded)
            {
                DrawDeathRecapTimeline(death, encounter, meterSettings, text, $"{idPrefix}-tl-{index}");
            }
            ImGui.PopID();
        }
    }

    private static void DrawDeathRecapTimeline(
        DeathEvent death,
        Encounter encounter,
        MeterSettings meterSettings,
        UiText text,
        string tableId)
    {
        var events = death.RecapEvents;
        if (events is null || events.Count == 0)
        {
            DactUi.Hint(text.Get(
                "未捕获到死亡前 15 秒内的承伤或受治疗事件。",
                "No incoming damage or healing events were captured within 15 seconds before this death."));
            return;
        }

        var s = DactUi.S;
        var palette = DactTheme.Palette;
        PushTableTheme(s, palette);
        if (ImGui.BeginTable(
                tableId,
                4,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn(text.Get("时间", "Time"), ImGuiTableColumnFlags.WidthFixed, 54 * s);
            ImGui.TableSetupColumn(text.Get("数值", "Amount"), ImGuiTableColumnFlags.WidthFixed, 92 * s);
            ImGui.TableSetupColumn(text.Get("来源与技能", "Source & action"), ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn(text.Get("剩余血量", "HP after"), ImGuiTableColumnFlags.WidthFixed, 134 * s);
            using (DactFonts.Push(DactFonts.Small)) ImGui.TableHeadersRow();

            foreach (var item in events)
            {
                var deltaSeconds = (item.Timestamp - death.Timestamp).TotalSeconds;
                var timeLabel = deltaSeconds <= -0.05 ? $"{deltaSeconds:0.0}s" : "0.0s";
                var isDamage = item.Kind == DeathRecapEventKind.Damage;
                var amountLabel = isDamage ? $"-{item.Amount:N0}" : $"+{item.Amount:N0}";
                var sourceLabel = PlayerIdentityFormatter.FormatPartyOrRawName(
                    item.SourceId,
                    item.SourceName,
                    encounter.Combatants,
                    meterSettings,
                    text);
                var tags = FormatRecapTags(item, text);
                var actionLine = string.IsNullOrEmpty(tags)
                    ? $"{sourceLabel} · {item.ActionName}"
                    : $"{sourceLabel} · {item.ActionName} ({tags})";

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, DactTheme.Foreground(palette.Muted));
                ImGui.TextUnformatted(timeLabel);
                ImGui.PopStyleColor();

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, DactTheme.Foreground(isDamage ? DactUi.Danger : HealingGreen));
                ImGui.TextUnformatted(amountLabel);
                ImGui.PopStyleColor();

                ImGui.TableNextColumn();
                var fittedAction = DactUi.Fit(actionLine, Math.Max(20 * s, ImGui.GetContentRegionAvail().X));
                ImGui.TextUnformatted(fittedAction);
                if (ImGui.IsItemHovered() && fittedAction != actionLine)
                {
                    DactUi.Tooltip(actionLine);
                }

                ImGui.TableNextColumn();
                DrawHpAfterCell(item.TargetHpAfter, item.TargetMaxHp, palette, s);
            }

            ImGui.EndTable();
        }
        PopTableTheme();
    }

    private static void DrawHpAfterCell(long? hpAfter, long? maxHp, SkinPalette palette, float s)
    {
        if (!hpAfter.HasValue)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, DactTheme.Foreground(palette.Muted));
            ImGui.TextUnformatted("--");
            ImGui.PopStyleColor();
            return;
        }

        var safeHp = Math.Max(0, hpAfter.Value);
        var hasMax = maxHp is > 0;
        var ratio = hasMax ? (float)Math.Clamp(safeHp / (double)maxHp!.Value, 0, 1) : 0f;
        var label = hasMax
            ? $"{FormatCompact(safeHp)} ({ratio * 100:0}%)"
            : FormatCompact(safeHp);

        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(40 * s, ImGui.GetContentRegionAvail().X);
        var height = ImGui.GetTextLineHeight();
        var draw = ImGui.GetWindowDrawList();
        if (hasMax)
        {
            var barColor = ratio <= 0.01f
                ? DactUi.Danger with { W = 0.28f }
                : ratio <= 0.30f
                    ? palette.Gold with { W = 0.24f }
                    : HealingGreen with { W = 0.20f };
            draw.AddRectFilled(start, start + new Vector2(width, height), DactUi.U32(palette.Hover with { W = 0.35f }), 3 * s);
            if (ratio > 0)
            {
                draw.AddRectFilled(start, start + new Vector2(width * ratio, height), DactUi.U32(barColor), 3 * s);
            }
        }
        ImGui.TextUnformatted(label);
        if (hasMax && ImGui.IsItemHovered())
        {
            DactUi.Tooltip($"{safeHp:N0} / {maxHp!.Value:N0} ({ratio * 100:0.0}%)");
        }
    }

    private static void DrawSkillCellWithBar(string label, float ratio, Vector4 barColor)
    {
        var s = DactUi.S;
        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(20 * s, ImGui.GetContentRegionAvail().X);
        var height = ImGui.GetTextLineHeight();
        var fillWidth = Math.Clamp(ratio, 0f, 1f) * width;
        if (fillWidth > 1f)
        {
            ImGui.GetWindowDrawList().AddRectFilled(
                start,
                start + new Vector2(fillWidth, height),
                DactUi.U32(barColor),
                3 * s);
        }
        ImGui.TextUnformatted(DactUi.Fit(label, width));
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

    private static void PushTableTheme(float s, SkinPalette palette)
    {
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg, palette.Hover);
        ImGui.PushStyleColor(ImGuiCol.TableRowBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.TableRowBgAlt, palette.Hover with { W = .35f });
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight, DactUi.DividerColor);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(8, 5) * s);
    }

    private static void PopTableTheme()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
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
