using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;
using System.Numerics;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Meter;

public enum RoleSplitGroup
{
    DamageTank,
    Healer,
}

public sealed class RoleSplitMeterWindow : Window
{
    private const float WindowResizeAnimationDurationSeconds = 0.18f;
    private static readonly Vector4 Navy = new(0.035f, 0.055f, 0.09f, 1);
    private static readonly Vector4 NavyRaised = new(0.075f, 0.10f, 0.15f, 0.94f);
    private static readonly Vector4 NavyHover = new(0.11f, 0.16f, 0.23f, 0.96f);
    private static readonly Vector4 Gold = new(0.90f, 0.81f, 0.55f, 1);
    private static readonly Vector4 IceBlue = new(0.42f, 0.78f, 0.96f, 1);
    private static readonly Vector4 HealingGreen = new(0.48f, 0.88f, 0.62f, 1);
    private readonly MeterService meterService;
    private readonly PluginConfiguration configuration;
    private readonly UiText text;
    private readonly WindowDragController headerDrag = new();
    private readonly MeterHeightAnchor heightAnchor = new();
    private readonly MeterWindow classicRenderer;
    private readonly Action saveConfiguration;
    private readonly RoleSplitGroup group;
    private readonly Func<uint?, string, string>? localizeZoneName;
    private readonly Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat;
    private readonly Action? onOpenHistoryPage;
    private string? quickFeedbackText;
    private long quickFeedbackExpiresAt;
    private bool locateOnNextDraw;
    private long locatePreviewExpiresAt;
    private float expandedHeight = 360;
    private bool isHeightAnimationActive;
    private float heightAnimationElapsedSeconds;
    private float heightAnimationStart;
    private float heightAnimationTarget;
    private float? submittedWindowHeight;
    private bool observedFollowScope;
    private bool listScrollsHorizontally;

    public RoleSplitMeterWindow(
        MeterService meterService,
        PluginConfiguration configuration,
        UiText text,
        MeterWindow classicRenderer,
        Action saveConfiguration,
        RoleSplitGroup group,
        Func<uint?, string, string>? localizeZoneName = null,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat = null,
        Action? onOpenHistoryPage = null)
        : base(group == RoleSplitGroup.Healer
            ? "治疗 HPS 榜###DalamudActCompatRoleSplitHealerMeter"
            : "D / T 伤害榜###DalamudActCompatRoleSplitDamageMeter")
    {
        this.meterService = meterService;
        this.configuration = configuration;
        this.text = text;
        this.classicRenderer = classicRenderer;
        this.saveConfiguration = saveConfiguration;
        this.group = group;
        this.localizeZoneName = localizeZoneName;
        this.onSendToChat = onSendToChat;
        this.onOpenHistoryPage = onOpenHistoryPage;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        Size = new Vector2(500, 360);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 190),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private MeterWindowProfile Profile => group == RoleSplitGroup.Healer
        ? configuration.Meter.RoleSplitHealerWindow
        : configuration.Meter.RoleSplitDamageWindow;

    private List<MeterSlotDefinition> Slots => Profile.Slots;

    private MeterPane Pane => group == RoleSplitGroup.Healer ? MeterPane.RoleSplitHealer : MeterPane.RoleSplitDamage;

    private bool Compact
    {
        get => configuration.Meter.IsCollapsed(Pane);
        set => configuration.Meter.SetCollapsed(Pane, value);
    }

    private string? windowTitleLanguage;

    public override bool DrawConditions()
    {
        if (!configuration.Meter.IsVisible || !configuration.Meter.RoleSplitWindow.IsEnabled)
        {
            return false;
        }

        var lang = text.Language;
        if (windowTitleLanguage != lang)
        {
            windowTitleLanguage = lang;
            WindowName = text.Get(
                group == RoleSplitGroup.Healer
                    ? "治疗 HPS 榜###DalamudActCompatRoleSplitHealerMeter"
                    : "D / T 伤害榜###DalamudActCompatRoleSplitDamageMeter",
                group == RoleSplitGroup.Healer
                    ? "Healer HPS###DalamudActCompatRoleSplitHealerMeter"
                    : "D / T Damage###DalamudActCompatRoleSplitDamageMeter");
        }

        var now = Environment.TickCount64;
        var active = meterService.DisplayEncounter?.IsActive == true;
        if (active) lastActiveTicks = now;
        return now < locatePreviewExpiresAt ||
               meterService.IsViewingHistory ||
               meterService.IsViewingReplay ||
               !CombatAutoHidePolicy.IsHidden(Profile.AutoHideOutOfCombat, Profile.AutoHideDelaySeconds, active, lastActiveTicks, now);
    }

    // When the displayed encounter was last active; drives the 脱战隐藏 delay.
    private long? lastActiveTicks;

    public void LocateOnNextDraw()
    {
        locateOnNextDraw = true;
        locatePreviewExpiresAt = Environment.TickCount64 + 3_000;
    }

    public override void PreDraw()
    {
        heightAnchor.PrepareNextWindow(Profile.CollapseDirection, locateOnNextDraw);
        headerDrag.PrepareNextWindow(!Profile.IsLocked && Profile.ShowHeader && !locateOnNextDraw);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(
                380,
                // A changed follow scope expands the pane in Draw; until then it is still collapsed,
                // and the taller minimum would push its bottom edge down.
                Compact || isHeightAnimationActive || observedFollowScope != configuration.Meter.FollowsParserScope
                    ? MeterHeightAnchor.CompactMinimumHeight
                    : 190),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        if (locateOnNextDraw)
        {
            var viewport = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(
                viewport.Pos + (viewport.Size *
                    (group == RoleSplitGroup.Healer ? 0.68f : 0.42f)),
                ImGuiCond.Always,
                new Vector2(0.5f));
            locateOnNextDraw = false;
        }

        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse;
        if (Profile.IsLocked)
        {
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        }
        if (Profile.IsLocked && Profile.ClickThroughWhenLocked)
        {
            Flags |= ImGuiWindowFlags.NoInputs;
        }

        var backgroundOpacity = MeterWindow.NormalizeBackgroundOpacity(Profile.BackgroundOpacity);
        MeterBackground.PushText(Profile);
        ImGui.SetNextWindowBgAlpha(backgroundOpacity);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, MeterBackground.Color(Profile, Navy));
        ImGui.PushStyleColor(
            ImGuiCol.Border,
            MeterWindow.ApplyBackgroundOpacity(
                new Vector4(Gold.X, Gold.Y, Gold.Z, 0.70f),
                backgroundOpacity));
        ImGui.PushStyleColor(
            ImGuiCol.ScrollbarBg,
            MeterWindow.ApplyBackgroundOpacity(Navy, backgroundOpacity));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 4));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(3);
        MeterBackground.PopText();
    }

    public override void Draw()
    {
        submittedWindowHeight = null;
        using var fontScale = new MeterFontScaleScope(Profile.FontScale);
        if (observedFollowScope != configuration.Meter.FollowsParserScope)
        {
            observedFollowScope = configuration.Meter.FollowsParserScope;
            // The other scope has its own collapsed state; collapsing is applied after the list is drawn.
            if (!Compact) BeginWindowHeightAnimation(expandedHeight);
        }
        AdvanceWindowHeightAnimation();
        var encounter = meterService.ShownEncounter;
        DrawHeader(encounter);
        if (encounter is null)
        {
            MeterBackground.DrawText(IceBlue, text.Get("等待战斗数据…", "Waiting for encounter data…"));
            // Empty windows still honor the saved compact state; otherwise the header
            // button changes its arrow while the early return leaves the window expanded.
            ApplyCompactWindowHeight(hasEncounter: false, useHealing: false);
            CaptureExpandedHeight();
            return;
        }

        var rows = meterService.GetRows(encounter);
        var useHealing = group == RoleSplitGroup.Healer;
        var groupRows = SelectGroupRows(rows, group, Profile.DpsSortMetric, Compact);
        listScrollsHorizontally = DrawSection(groupRows, encounter, useHealing);
        // The summary follows the list directly: the list leaves exactly the summary's height
        // below itself, and anything drawn in between made the whole window scroll.
        MeterSlotPresentation.DrawTeamSummary(
            useHealing ? "role-split-healer" : "role-split-damage",
            encounter,
            Slots.Where(slot => slot.Metric == MeterSlotMetric.TeamDps || slot.Metric ==
                (useHealing ? MeterSlotMetric.TotalHealing : MeterSlotMetric.TotalDamage)),
            text,
            IceBlue,
            Gold);
        ApplyCompactWindowHeight(hasEncounter: true, useHealing: useHealing);
        CaptureExpandedHeight();
    }

    // The rows of one of the two lists, for the window and for the style editor's preview.
    internal static IReadOnlyList<CombatantRow> SelectGroupRows(
        IReadOnlyList<CombatantRow> rows,
        RoleSplitGroup group,
        DpsMetric dpsSortMetric,
        bool compact)
    {
        var useHealing = group == RoleSplitGroup.Healer;
        var groupRows = MeterSlotPresentation.SortAndRank(
            rows.Where(row => !MeterService.IsLimitBreak(row.Id, row.Name) &&
                              JobRoleClassifier.IsHealer(row.Job) == useHealing),
            useHealing ? MeterSortMode.Hps : MeterSortMode.Dps,
            dpsSortMetric);
        if (compact)
        {
            // A card for one player, with the height of one row.
            return groupRows.Count > 1
                ? [groupRows.FirstOrDefault(static row => row.IsLocalPlayer) ?? groupRows[0]]
                : groupRows;
        }

        // A Limit Break is damage: it used to land in this list only because it has no job.
        return useHealing ? groupRows : MeterSlotPresentation.WithLimitBreak(groupRows, rows);
    }

    internal void DrawEditorPreview(
        Encounter encounter,
        IReadOnlyList<CombatantRow> rows,
        MeterPreviewInteraction? previewInteraction)
    {
        using var fontScale = new MeterFontScaleScope(Profile.FontScale);
        DrawHeader(encounter, embeddedPreview: true);
        var useHealing = group == RoleSplitGroup.Healer;
        var groupRows = SelectGroupRows(rows, group, Profile.DpsSortMetric, Compact);
        DrawSection(groupRows, encounter, useHealing, previewInteraction);
        MeterSlotPresentation.DrawTeamSummary(
            useHealing ? "role-editor-healer" : "role-editor-damage",
            encounter,
            Slots.Where(slot => slot.Metric == MeterSlotMetric.TeamDps || slot.Metric ==
                (useHealing ? MeterSlotMetric.TotalHealing : MeterSlotMetric.TotalDamage)),
            text,
            IceBlue,
            Gold,
            previewInteraction);
    }

    // One line of text with the buttons around it: 34 pixels at the default font, more when
    // Dalamud's global font scale enlarges the text.
    private static float HeaderHeight => Math.Max(34, MathF.Ceiling(ImGui.GetTextLineHeight() + 17));

    private void DrawHeader(Encounter? encounter, bool embeddedPreview = false)
    {
        if (!Profile.ShowHeader)
        {
            return;
        }

        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, HeaderHeight);
        var toggleSize = HeaderHeight - 10;
        var toggleStart = start + new Vector2(size.X - toggleSize - 5, 5);
        var toggleEnd = toggleStart + new Vector2(toggleSize);
        var exportLabel = text.Get("导出", "Export");
        var historyLabel = meterService.IsViewingReplay
            ? text.Get("回放", "Replay")
            : meterService.IsViewingHistory
                ? text.Get("历史", "Hist")
                : text.Get("场次", "Log");
        var exportWidth = encounter is not null ? Math.Max(36, ImGui.CalcTextSize(exportLabel).X + 10) : 0;
        var historyWidth = Math.Max(36, ImGui.CalcTextSize(historyLabel).X + 10);
        // Only in fights with phases, and the editor's preview has no fight to choose from.
        var offersPhases = !embeddedPreview && encounter is not null && MeterPhaseMenu.IsOffered(meterService);
        var phaseLabel = offersPhases ? MeterPhaseMenu.ButtonLabel(meterService, text) : string.Empty;
        var phaseWidth = offersPhases ? Math.Max(36, ImGui.CalcTextSize(phaseLabel).X + 10) : 0;
        var phaseGap = offersPhases ? 5 : 0;
        var titleRoom = toggleStart.X - exportWidth - historyWidth - phaseWidth - phaseGap - 18 - start.X - 12;
        var showQuickButtons = !embeddedPreview && MeterWindow.ShowsQuickButtons(size.X, 320, ImGui.GetTextLineHeight(), titleRoom);
        if (!showQuickButtons)
        {
            exportWidth = historyWidth = phaseWidth = phaseGap = 0;
            offersPhases = false;
        }
        var exportEnd = new Vector2(toggleStart.X - 5, toggleEnd.Y);
        var exportStart = new Vector2(exportEnd.X - exportWidth, toggleStart.Y);
        var historyEnd = new Vector2((exportWidth > 0 ? exportStart.X : toggleStart.X) - 5, toggleEnd.Y);
        var historyStart = new Vector2(historyEnd.X - historyWidth, toggleStart.Y);
        var phaseEnd = new Vector2(historyStart.X - phaseGap, toggleEnd.Y);
        var phaseStart = new Vector2(phaseEnd.X - phaseWidth, toggleStart.Y);

        // IsMouseHoveringRect ignores the window's no-input flag: with click-through on, a click
        // meant for the game under the header must not open these menus or fold the meter.
        var acceptsMouse = !(Profile.IsLocked && Profile.ClickThroughWhenLocked);
        var toggleHovered = acceptsMouse && ImGui.IsMouseHoveringRect(toggleStart, toggleEnd);
        var exportHovered = acceptsMouse && exportWidth > 0 && ImGui.IsMouseHoveringRect(exportStart, exportEnd);
        var historyHovered = acceptsMouse && historyWidth > 0 && ImGui.IsMouseHoveringRect(historyStart, historyEnd);
        var phaseHovered = acceptsMouse && offersPhases && ImGui.IsMouseHoveringRect(phaseStart, phaseEnd);
        var title = group == RoleSplitGroup.Healer
            ? text.Get("治疗", "Healer")
            : text.Get("D / T", "D / T");
        ImGui.InvisibleButton("role-split-drag", size);
        if (!embeddedPreview)
        {
            headerDrag.HandleItem(enabled: !Profile.IsLocked, allowStart: !toggleHovered && !exportHovered && !historyHovered && !phaseHovered);
            if (exportHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                ImGui.OpenPopup($"role-split-export-{group}");
            }
            if (historyHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                ImGui.OpenPopup($"role-split-history-{group}");
            }
            if (phaseHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                ImGui.OpenPopup($"role-split-phase-{group}");
            }
        }
        if (!embeddedPreview && toggleHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (!Compact && !isHeightAnimationActive && !submittedWindowHeight.HasValue)
            {
                expandedHeight = Math.Max(190, ImGui.GetWindowSize().Y);
            }
            Compact = !Compact;
            if (!Compact)
            {
                BeginWindowHeightAnimation(expandedHeight);
            }
            headerDrag.Cancel();
            saveConfiguration();
        }

        var state = !string.IsNullOrEmpty(quickFeedbackText) && Environment.TickCount64 < quickFeedbackExpiresAt
            ? quickFeedbackText
            : encounter is null
                ? text.Get("等待数据", "Waiting")
                : meterService.IsViewingReplay
                    ? text.Get("日志回放", "Log replay")
                    : meterService.IsViewingHistory
                        ? text.Get("历史场次", "History")
                        : encounter.IsActive
                            ? text.Get("战斗中", "Running")
                            // An earlier phase has ended while the fight goes on.
                            : encounter.ShownPhase > 0
                                ? text.Get("已结束", "Ended")
                                : text.Get("已结束 · 保留上一场", "Ended · retained");
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(
            start,
            start + size,
            ImGui.GetColorU32(MeterBackground.Fill(Profile, NavyRaised)),
            6);
        MeterBackground.AddText(drawList,
            start + new Vector2(12, 7),
            ImGui.GetColorU32(group == RoleSplitGroup.Healer ? HealingGreen : Gold),
            title);
        var stateRightEdge = showQuickButtons ? phaseStart.X - 8 : toggleStart.X - 8;
        var stateSize = ImGui.CalcTextSize(state);
        if (stateRightEdge - (start.X + Math.Max(76, ImGui.CalcTextSize(title).X + 24)) >= stateSize.X)
        {
            MeterBackground.AddText(drawList,
                new Vector2(stateRightEdge - stateSize.X, start.Y + 7),
                ImGui.GetColorU32(MeterBackground.Foreground(IceBlue)),
                state);
        }
        if (showQuickButtons)
        {
            var historyAccent = meterService.IsViewingHistory || meterService.IsViewingReplay ? Gold : IceBlue;
            DrawRoleHeaderButton(drawList, Profile, historyStart, historyEnd, historyHovered, historyAccent, historyLabel);
            if (historyHovered)
            {
                DactUi.Tooltip(text.Get("快捷切换实时战斗或历史场次", "Quickly switch between live combat and historical fights"));
            }
            if (offersPhases)
            {
                DrawRoleHeaderButton(drawList, Profile, phaseStart, phaseEnd, phaseHovered,
                    encounter!.ShownPhase > 0 ? Gold : IceBlue, phaseLabel);
                if (phaseHovered && !ImGui.IsPopupOpen($"role-split-phase-{group}")) DactUi.Tooltip(MeterPhaseMenu.Tooltip(text));
                MeterPhaseMenu.DrawPopup($"role-split-phase-{group}", meterService, text);
            }
            if (exportWidth > 0)
            {
                DrawRoleHeaderButton(drawList, Profile, exportStart, exportEnd, exportHovered, Gold, exportLabel);
                if (exportHovered)
                {
                    DactUi.Tooltip(text.Get("导出战绩到剪贴板或游戏聊天", "Export summary to clipboard or game chat"));
                }
            }
            MeterQuickActions.DrawHistoryPopup(
                $"role-split-history-{group}",
                meterService,
                configuration.Meter,
                text,
                localizeZoneName,
                saveConfiguration,
                onOpenHistoryPage);
            MeterQuickActions.DrawExportPopup(
                $"role-split-export-{group}",
                encounter,
                configuration.Meter,
                text,
                localizeZoneName,
                onSendToChat,
                message =>
                {
                    quickFeedbackText = message;
                    quickFeedbackExpiresAt = Environment.TickCount64 + 2_400;
                });
        }
        drawList.AddRectFilled(
            toggleStart,
            toggleEnd,
            ImGui.GetColorU32(MeterBackground.Fill(Profile, toggleHovered && !embeddedPreview ? NavyHover : Navy)),
            4);
        drawList.AddRect(
            toggleStart,
            toggleEnd,
            ImGui.GetColorU32(group == RoleSplitGroup.Healer ? HealingGreen : Gold),
            4);
        DrawChevron(drawList, toggleStart, toggleEnd, Compact != (Profile.CollapseDirection == MeterCollapseDirection.Downward));
        if (!embeddedPreview && toggleHovered)
        {
            DactUi.Tooltip(text.Get(
                Compact ? "展开榜单" : "收起榜单",
                Compact ? "Expand ranking" : "Collapse ranking"));
        }
        ImGui.Dummy(new Vector2(1, 3));
    }

    private static void DrawRoleHeaderButton(
        ImDrawListPtr drawList,
        MeterWindowProfile profile,
        Vector2 start,
        Vector2 end,
        bool hovered,
        Vector4 accent,
        string label)
    {
        drawList.AddRectFilled(
            start,
            end,
            ImGui.GetColorU32(MeterBackground.Fill(profile, hovered ? NavyHover : Navy)),
            4);
        drawList.AddRect(start, end, ImGui.GetColorU32(accent), 4);
        var labelSize = ImGui.CalcTextSize(label);
        MeterBackground.AddText(
            drawList,
            start + ((end - start - labelSize) * 0.5f),
            ImGui.GetColorU32(hovered ? MeterBackground.CurrentText : accent),
            label);
    }

    private void ApplyCompactWindowHeight(bool hasEncounter, bool useHealing)
    {
        if (!Compact)
        {
            return;
        }

        float targetHeight;
        if (!hasEncounter)
        {
            targetHeight = MathF.Ceiling(
                (ImGui.GetStyle().WindowPadding.Y * 2) +
                (Profile.ShowHeader ? HeaderHeight + 3 : 0) +
                ImGui.GetTextLineHeightWithSpacing() +
                ImGui.GetStyle().ItemSpacing.Y +
                2);
        }
        else
        {
            var style = ImGui.GetStyle();
            var summaryMetric = useHealing
                ? MeterSlotMetric.TotalHealing
                : MeterSlotMetric.TotalDamage;
            var summaryHeight = Slots.Any(slot =>
                slot.Visible && (slot.Metric == summaryMetric || slot.Metric == MeterSlotMetric.TeamDps))
                    ? style.ItemSpacing.Y + MeterSlotPresentation.TeamSummaryHeight
                    : 0;
            // Exactly what is drawn: the header bar and its gap (each followed by one spacing),
            // one list row with its column header, and the summary. Fixed allowances fell short
            // of this, so a collapsed pane scrolled both as a window and inside its list.
            targetHeight = MathF.Ceiling(
                (style.WindowPadding.Y * 2) +
                (Profile.ShowHeader ? HeaderHeight + 3 + (style.ItemSpacing.Y * 2) : 0) +
                MeterWindow.CalculateSingleRowListHeight(ImGui.GetTextLineHeightWithSpacing(), style.ItemSpacing.Y) +
                (listScrollsHorizontally ? style.ScrollbarSize : 0) +
                summaryHeight +
                2);
        }
        BeginWindowHeightAnimation(Math.Max(MeterHeightAnchor.CompactHeight, targetHeight));
    }

    private void CaptureExpandedHeight()
    {
        // The final submitted height is visible to GetWindowSize on the next frame.
        if (!Compact && !isHeightAnimationActive && !submittedWindowHeight.HasValue)
        {
            expandedHeight = Math.Max(190, ImGui.GetWindowSize().Y);
        }
    }

    private void BeginWindowHeightAnimation(float targetHeight)
    {
        if (!float.IsFinite(targetHeight) || targetHeight <= 0 ||
            (isHeightAnimationActive && Math.Abs(heightAnimationTarget - targetHeight) <= 0.5f))
        {
            return;
        }

        var currentHeight = submittedWindowHeight ?? ImGui.GetWindowSize().Y;
        if (!float.IsFinite(currentHeight) || Math.Abs(currentHeight - targetHeight) <= 0.5f)
        {
            isHeightAnimationActive = false;
            return;
        }

        heightAnimationStart = currentHeight;
        heightAnimationTarget = targetHeight;
        heightAnimationElapsedSeconds = 0;
        isHeightAnimationActive = true;
    }

    private void AdvanceWindowHeightAnimation()
    {
        if (!isHeightAnimationActive)
        {
            return;
        }

        var deltaTime = ImGui.GetIO().DeltaTime;
        if (!float.IsFinite(deltaTime) || deltaTime <= 0)
        {
            deltaTime = 1f / 60f;
        }

        heightAnimationElapsedSeconds += Math.Min(deltaTime, 0.05f);
        var progress = Math.Clamp(
            heightAnimationElapsedSeconds / WindowResizeAnimationDurationSeconds,
            0,
            1);
        var height = float.Lerp(
            heightAnimationStart,
            heightAnimationTarget,
            MeterWindow.EaseOutCubic(progress));
        if (progress >= 1)
        {
            height = heightAnimationTarget;
            isHeightAnimationActive = false;
        }

        heightAnchor.SetHeight(height, Profile.CollapseDirection);
        submittedWindowHeight = height;
    }

    // Returns whether the list needed its horizontal scrollbar.
    private bool DrawSection(
        IReadOnlyList<CombatantRow> rows,
        Encounter encounter,
        bool useHealing,
        MeterPreviewInteraction? previewInteraction = null)
    {
        if (rows.Count == 0)
        {
            MeterBackground.DrawText(MeterBackground.DisabledText, text.Get("暂无玩家", "No players"));
            return false;
        }

        return classicRenderer.DrawClassicTable(
            encounter,
            rows,
            CreateTableSettings(useHealing),
            useHealing ? "role-healer-table" : "role-damage-table",
            previewInteraction);
    }

    private MeterSettings CreateTableSettings(bool useHealing)
    {
        var source = configuration.Meter;
        var visibleSlots = Slots.Where(static slot => slot.Visible).ToArray();
        var slots = new List<MeterSlotDefinition>();
        foreach (var slot in visibleSlots)
        {
            var clone = slot.Clone();
            // Each pane owns its columns. Cloning only isolates the classic renderer's
            // temporary settings while preserving the user's DPS/HPS choices verbatim.
            clone.Id = slot.Id;
            slots.Add(clone);
        }

        bool Has(MeterSlotMetric metric) => slots.Any(slot => slot.Metric == metric);
        return new MeterSettings
        {
            ClassicWindow = new MeterWindowProfile
            {
                IsLocked = Profile.IsLocked,
                ClickThroughWhenLocked = Profile.ClickThroughWhenLocked,
                BackgroundOpacity = Profile.BackgroundOpacity,
                DataBarOpacity = Profile.DataBarOpacity,
                BackgroundColor = Profile.BackgroundColor,
                TextColor = Profile.TextColor,
                TextOutline = Profile.TextOutline,
                TextOutlineColor = Profile.TextOutlineColor,
                TextOutlineWidth = Profile.TextOutlineWidth,
                FontScale = Profile.FontScale,
                SortMode = useHealing ? MeterSortMode.Hps : MeterSortMode.Dps,
                DpsSortMetric = Profile.DpsSortMetric,
                Slots = slots,
            },
            IsLocked = Profile.IsLocked,
            ClickThroughWhenLocked = Profile.ClickThroughWhenLocked,
            BackgroundOpacity = Profile.BackgroundOpacity,
            FontScale = Profile.FontScale,
            SortMode = useHealing ? MeterSortMode.Hps : MeterSortMode.Dps,
            PlayerIdentityMode = source.PlayerIdentityMode,
            LocalPlayerAlias = source.LocalPlayerAlias,
            JobDisplayStyle = source.JobDisplayStyle,
            LocalPlayerColor = source.LocalPlayerColor,
            ShowRank = Has(MeterSlotMetric.Rank),
            ShowPlayerName = Has(MeterSlotMetric.PlayerIdentity),
            ShowJob = Has(MeterSlotMetric.PlayerIdentity),
            ShowDps = Has(MeterSlotMetric.Dps),
            ShowRdps = Has(MeterSlotMetric.Rdps),
            ShowEncDps = Has(MeterSlotMetric.EncDps),
            ShowExtDps = Has(MeterSlotMetric.ExtDps),
            ShowHps = Has(MeterSlotMetric.Hps),
            ShowDamagePercent = Has(MeterSlotMetric.DamagePercent),
            ShowHighestDamage = Has(MeterSlotMetric.HighestDamageAction) ||
                                Has(MeterSlotMetric.HighestDamage),
            ShowDeaths = Has(MeterSlotMetric.Deaths),
            ShowCriticalHitRate = Has(MeterSlotMetric.CriticalHitPercent),
            ShowDirectHitRate = Has(MeterSlotMetric.DirectHitPercent),
            ShowCriticalDirectHitRate = Has(MeterSlotMetric.CriticalDirectHitPercent),
            ShowFflogs = false,
            ShowTotalDamage = false,
            ShowTotalHealing = false,
        };
    }

    private static void DrawChevron(
        ImDrawListPtr drawList,
        Vector2 start,
        Vector2 end,
        bool compact)
    {
        var center = (start + end) * 0.5f;
        var scale = (end.X - start.X) / 24;
        var edgeY = center.Y + ((compact ? -2.5f : 2.5f) * scale);
        var pointY = center.Y + ((compact ? 2.5f : -2.5f) * scale);
        var color = ImGui.GetColorU32(MeterBackground.CurrentText);
        drawList.AddLine(new Vector2(center.X - (4.5f * scale), edgeY), new Vector2(center.X, pointY), color, 2 * scale);
        drawList.AddLine(new Vector2(center.X, pointY), new Vector2(center.X + (4.5f * scale), edgeY), color, 2 * scale);
    }
}
