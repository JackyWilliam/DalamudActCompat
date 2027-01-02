using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Fflogs;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;
using System.Numerics;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Meter;

public sealed class MeterWindow : Window
{
    internal const float CombatantRowSpacing = 3;
    internal const string LimitBreakDisplayName = "LB (Limit Break)";
    internal const float MinimumTableWidthWithFflogs = 563;
    internal const float MinimumTableWidthWithoutFflogs = 516;
    internal const float MinimumExpandedWindowWidth = 380;
    internal const float MinimumExpandedWindowHeight = 170;
    internal const float DefaultExpandedWindowWidth = 500;
    internal const float DefaultExpandedWindowHeight = 420;
    // The line height the meter's fixed sizes were drawn for.
    private const float DesignLineHeight = 17;
    private const float WindowResizeAnimationDurationSeconds = 0.18f;
    private const float TableRightPadding = 9;
    private const float ColumnSpacing = 3;
    private const float ColumnHeaderHorizontalPadding = 6;
    private const float FflogsColumnWidth = 44;
    private const float RateColumnWidth = 50;
    private const float HitRateColumnWidth = 43;
    private const float DamagePercentColumnWidth = 46;
    private const float TotalDamageColumnWidth = 76;
    private const float HighestDamageColumnWidth = 104;
    private const float SyntheticBoldOffset = 0.6f;
    private const float DeathsColumnWidth = 28;
    private const float RankColumnWidth = 28;
    private const float IdentityColumnWidth = 150;
    private static readonly Vector4 NavyRaised = new(0.075f, 0.10f, 0.15f, 0.94f);
    internal static readonly Vector4 NavyHover = new(0.11f, 0.16f, 0.23f, 0.96f);
    internal static readonly Vector4 NavyButton = new(0.10f, 0.14f, 0.20f, 0.96f);
    internal static readonly Vector4 Frame = new(0.62f, 0.52f, 0.28f, 0.85f);
    internal static readonly Vector4 HighestDamageColor = new(0.94f, 0.68f, 0.48f, 1);
    internal static readonly Vector4 Gold = new(0.90f, 0.81f, 0.55f, 1);
    private static readonly Vector4 LocalRateBright = new(1.0f, 0.94f, 0.42f, 1);
    internal static readonly Vector4 IceBlue = new(0.38f, 0.72f, 0.90f, 1);
    internal static readonly Vector4 HealingGreen = new(0.48f, 0.88f, 0.62f, 1);

    private readonly MeterService meterService;
    private readonly FflogsEstimateService fflogsEstimateService;
    private readonly PluginConfiguration configuration;
    private readonly UiText text;
    private readonly JobIconTextureSet jobIcons;
    private readonly ISharedImmediateTexture runningStatusIcon;
    private readonly ISharedImmediateTexture transitionStatusIcon;
    private readonly ISharedImmediateTexture endedStatusIcon;
    private readonly Func<uint?, string, string> localizeZoneName;
    private readonly Action saveConfiguration;
    private readonly Action<string?, CombatDrilldownTab>? onInspectCombatant;
    private readonly Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat;
    private readonly Action? onOpenHistoryPage;
    private string? quickFeedbackText;
    private long quickFeedbackExpiresAt;
    private bool isHeightAnimationActive;
    private readonly WindowDragController headerDrag = new();
    private readonly MeterHeightAnchor heightAnchor = new();
    private bool observedCompactMode;
    private float heightAnimationElapsedSeconds;
    private float heightAnimationStart;
    private float heightAnimationTarget;
    private float? submittedWindowHeight;
    // From the previous frame's list; the collapsed height is decided before the list is drawn.
    private bool classicListScrollsHorizontally;
    private bool locateOnNextDraw;
    private long locatePreviewExpiresAt;
    private string? windowTitleLanguage;
    private IReadOnlyList<CombatantRow>? cachedClassicSourceRows;
    private bool cachedClassicCompact;
    private bool cachedClassicAlliance;
    private bool cachedClassicFollowsParserScope;
    private MeterSortMode cachedClassicSortMode;
    private DpsMetric cachedClassicDpsSortMetric;
    private IReadOnlyList<CombatantRow>? cachedClassicSelectedRows;
    private IReadOnlyList<CombatantRow>? cachedWidthsRows;
    private float cachedWidthsFontScale;
    private float cachedWidthsFontSize;
    private string? cachedWidthsLanguage;
    private int cachedWidthsMask;
    private MeterColumnWidths? cachedWidths;
    private Encounter? cachedCombatantLookupEncounter;
    private readonly Dictionary<string, Combatant> cachedCombatantsById = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CombatantRow, FormattedRowStrings>
        RowDisplayCache = new();

    private sealed class FormattedRowStrings(CombatantRow row)
    {
        public readonly string ButtonId = $"meter-row-{row.Id}-{row.Name}";
        public readonly string Rank = row.Rank is { } rank ? rank.ToString() : "--";
        public readonly string IdentityMeasure = $"{row.Job}  {row.Name}";
        public readonly string Deaths = row.Deaths.ToString();
        public readonly string DamagePercent = $"{row.DamagePercent:N1}%";
        public readonly string TotalDamage = FormatCompactNumber(row.TotalDamage);
        public readonly string TotalHealing = FormatCompactNumber(row.TotalHealing);
        public readonly string CriticalHit = FormatHitRateValue(row.CriticalHitPercent);
        public readonly string DirectHit = FormatHitRateValue(row.DirectHitPercent);
        public readonly string CriticalDirectHit = FormatHitRateValue(row.CriticalDirectHitPercent);
        public readonly string Hps = $"{row.Hps:N0}";
        public readonly string PersonalDps = $"{row.PersonalDps:N0}";
        public readonly string Rdps = $"{row.Rdps:N0}";
        public readonly string EncDps = $"{row.EncDps:N0}";
        public readonly string ExtDps = $"{row.ExtDps:N0}";
    }

    private static FormattedRowStrings GetFormattedRow(CombatantRow row)
        => RowDisplayCache.GetValue(row, static r => new FormattedRowStrings(r));

    private Combatant? ResolveEncounterCombatant(Encounter encounter, string combatantId)
    {
        if (!ReferenceEquals(cachedCombatantLookupEncounter, encounter))
        {
            cachedCombatantsById.Clear();
            foreach (var item in encounter.Combatants)
            {
                if (!string.IsNullOrEmpty(item.Id))
                {
                    cachedCombatantsById.TryAdd(item.Id, item);
                }
            }
            cachedCombatantLookupEncounter = encounter;
        }

        return string.IsNullOrEmpty(combatantId)
            ? null
            : cachedCombatantsById.GetValueOrDefault(combatantId);
    }

    public MeterWindow(
        MeterService meterService,
        FflogsEstimateService fflogsEstimateService,
        PluginConfiguration configuration,
        UiText text,
        JobIconTextureSet jobIcons,
        ISharedImmediateTexture runningStatusIcon,
        ISharedImmediateTexture transitionStatusIcon,
        ISharedImmediateTexture endedStatusIcon,
        Func<uint?, string, string> localizeZoneName,
        Action saveConfiguration,
        Action<string?, CombatDrilldownTab>? onInspectCombatant = null,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat = null,
        Action? onOpenHistoryPage = null)
        : base("战斗统计###DalamudActCompatMeter")
    {
        this.meterService = meterService;
        this.fflogsEstimateService = fflogsEstimateService;
        this.configuration = configuration;
        this.text = text;
        this.jobIcons = jobIcons;
        this.runningStatusIcon = runningStatusIcon;
        this.transitionStatusIcon = transitionStatusIcon;
        this.endedStatusIcon = endedStatusIcon;
        this.localizeZoneName = localizeZoneName;
        this.saveConfiguration = saveConfiguration;
        this.onInspectCombatant = onInspectCombatant;
        this.onSendToChat = onSendToChat;
        this.onOpenHistoryPage = onOpenHistoryPage;
        observedCompactMode = configuration.Meter.EffectiveClassicCompact;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        Size = new Vector2(1180, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(120, 90),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override bool DrawConditions()
    {
        var settings = configuration.Meter;
        if (!settings.IsVisible || !settings.ClassicWindow.IsEnabled)
        {
            return false;
        }

        var lang = text.Language;
        if (windowTitleLanguage != lang)
        {
            windowTitleLanguage = lang;
            WindowName = text.Get("战斗统计###DalamudActCompatMeter", "Combat Meter###DalamudActCompatMeter");
        }

        var now = Environment.TickCount64;
        var active = meterService.DisplayEncounter?.IsActive == true;
        if (active) lastActiveTicks = now;
        return now < locatePreviewExpiresAt ||
               meterService.IsViewingHistory ||
               meterService.IsViewingReplay ||
               !CombatAutoHidePolicy.IsHidden(settings.AutoHideOutOfCombat, settings.AutoHideDelaySeconds, active, lastActiveTicks, now);
    }

    // When the displayed encounter was last active; drives the 脱战隐藏 delay.
    private long? lastActiveTicks;

    public void LocateOnNextDraw()
    {
        locateOnNextDraw = true;
        // Locating must remain visible long enough to prove where the window was moved,
        // even when the user's normal out-of-combat auto-hide setting is enabled.
        locatePreviewExpiresAt = Environment.TickCount64 + 3_000;
    }

    public override void PreDraw()
    {
        heightAnchor.PrepareNextWindow(configuration.Meter.ClassicWindow.CollapseDirection, locateOnNextDraw);
        headerDrag.PrepareNextWindow(!configuration.Meter.IsLocked && !locateOnNextDraw);
        if (locateOnNextDraw)
        {
            var viewport = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(
                viewport.Pos + (viewport.Size * 0.5f),
                ImGuiCond.Always,
                new Vector2(0.5f, 0.5f));
            locateOnNextDraw = false;
        }

        var settings = configuration.Meter;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(
                120,
                // observedCompactMode: expanding from the layout editor only starts the animation
                // in Draw. The taller minimum one frame earlier would push the bottom edge down.
                settings.EffectiveClassicCompact || observedCompactMode || isHeightAnimationActive
                    ? MeterHeightAnchor.CompactMinimumHeight
                    : MinimumExpandedWindowHeight),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse;
        if (settings.IsLocked)
        {
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        }

        if (ShouldPassMouseInputThrough(settings))
        {
            Flags |= ImGuiWindowFlags.NoInputs;
        }

        var backgroundOpacity = NormalizeBackgroundOpacity(settings.ClassicWindow.BackgroundOpacity);
        MeterBackground.PushText(settings.ClassicWindow);
        ImGui.SetNextWindowBgAlpha(backgroundOpacity);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, MeterBackground.Color(settings.ClassicWindow));
        ImGui.PushStyleColor(
            ImGuiCol.Border,
            ApplyBackgroundOpacity(Frame, backgroundOpacity));
        ImGui.PushStyleColor(
            ImGuiCol.Separator,
            ApplyBackgroundOpacity(new Vector4(0.50f, 0.42f, 0.24f, 0.75f), backgroundOpacity));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, MeterBackground.Fill(settings.ClassicWindow, NavyRaised));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, MeterBackground.Fill(settings.ClassicWindow, NavyHover));
        ImGui.PushStyleColor(
            ImGuiCol.Button,
            ApplyBackgroundOpacity(new Vector4(0.11f, 0.17f, 0.25f, 1), backgroundOpacity));
        ImGui.PushStyleColor(
            ImGuiCol.ButtonHovered,
            ApplyBackgroundOpacity(new Vector4(0.17f, 0.25f, 0.35f, 1), backgroundOpacity));
        ImGui.PushStyleColor(
            ImGuiCol.Header,
            ApplyBackgroundOpacity(new Vector4(0.15f, 0.21f, 0.29f, 1), backgroundOpacity));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 7);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 9));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, CombatantRowSpacing));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(4);
        ImGui.PopStyleColor(8);
        MeterBackground.PopText();
    }

    public override void Draw()
    {
        var settings = configuration.Meter;
        var encounter = meterService.ShownEncounter;
        using var fontScale = new FontScaleScope(settings.FontScale);

        submittedWindowHeight = null;
        AdvanceWindowHeightAnimation();
        SynchronizeCompactMode(settings);
        if (!settings.EffectiveClassicCompact)
        {
            CaptureExpandedWindowSize(settings, ImGui.GetWindowSize());
        }

        if (encounter is null)
        {
            DrawEmptyState(settings);
            return;
        }

        var allRows = meterService.GetRows(encounter);
        DrawTopSection(encounter, settings, settings.ShowHeader);

        var rows = SelectClassicRowsCached(allRows, settings);
        ApplyCompactWindowHeight(settings);
        if (rows.Count == 0)
        {
            MeterBackground.DrawText(MeterBackground.DisabledText, text.Get("等待玩家数据…", "Waiting for player data…"));
            return;
        }

        if (settings.ClassicAllianceView)
        {
            DrawAllianceCompactTiles(encounter, rows, settings);
        }
        else
        {
            classicListScrollsHorizontally = DrawClassicTable(encounter, rows, settings, "classic-meter-rows");
        }
        if (ShouldDrawTeamSummary(settings))
        {
            MeterSlotPresentation.DrawTeamSummary(
                "classic",
                encounter,
                settings.ClassicWindow.Slots,
                text,
                MeterBackground.Muted(new Vector4(0.70f, 0.74f, 0.80f, 1)),
                Gold);
        }
    }

    // The window and the editor's preview both go through here. The preview used to draw the
    // full header always, so turning it off seemed to do nothing.
    private void DrawTopSection(
        Encounter encounter,
        MeterSettings settings,
        bool showHeader,
        bool embeddedPreview = false)
    {
        if (showHeader)
        {
            DrawEncounterHeader(encounter, settings, embeddedPreview);
        }
        else
        {
            DrawCompactDragHandle(settings, embeddedPreview);
        }
    }

    private void DrawEmptyState(MeterSettings settings)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var lineHeight = ImGui.GetTextLineHeight();
        var stateHeight = EmptyStateHeight(lineHeight);
        var toggleSize = HeaderButtonHeight(lineHeight);
        var toggleStart = new Vector2(
            start.X + width - toggleSize - 6,
            start.Y + ((stateHeight - toggleSize) * 0.5f));
        var toggleEnd = toggleStart + new Vector2(toggleSize, toggleSize);
        var historyLabel = text.Get("历史", "History");
        var historyWidth = Math.Max(42, ImGui.CalcTextSize(historyLabel).X + 12);
        var historyEnd = new Vector2(toggleStart.X - 5, toggleEnd.Y);
        var historyStart = new Vector2(historyEnd.X - historyWidth, toggleStart.Y);
        var toggleHovered = CanInteractWithCompactToggle(settings) &&
                            ImGui.IsMouseHoveringRect(toggleStart, toggleEnd);
        var historyHovered = CanInteractWithCompactToggle(settings) &&
                             ImGui.IsMouseHoveringRect(historyStart, historyEnd);
        ImGui.InvisibleButton("empty-meter-drag", new Vector2(width, stateHeight));
        HandleHeaderDrag(settings, allowStart: !toggleHovered && !historyHovered);
        HandleCompactModeToggle(settings, toggleHovered);
        if (historyHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            ImGui.OpenPopup("classic-history-popup");
        }
        ApplyEmptyStateCompactWindowHeight(settings);

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(
            start,
            start + new Vector2(width, stateHeight),
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow, NavyRaised)),
            6);
        var textWidth = Math.Max(20, historyStart.X - start.X - 16);
        MeterBackground.AddText(drawList,
            start + new Vector2(10, 6),
            ImGui.GetColorU32(MeterBackground.Foreground(IceBlue)),
            TrimToWidth(
                text.Get("● 等待战斗数据", "● Waiting for encounter data"),
                textWidth));
        MeterBackground.AddText(drawList,
            start + new Vector2(10, EmptyStateSecondLine(lineHeight)),
            ImGui.GetColorU32(MeterBackground.Muted(new Vector4(0.66f, 0.69f, 0.74f, 1))),
            TrimToWidth(
                text.Get("解析开始后会自动显示排行", "Rankings appear automatically when parsing begins"),
                textWidth));
        DrawHeaderActionButton(drawList, settings, historyStart, historyEnd, historyHovered, IceBlue, historyLabel);
        if (historyHovered)
        {
            DactUi.Tooltip(text.Get("切换到近期历史战斗", "Switch to a recent historical encounter"));
        }
        MeterQuickActions.DrawHistoryPopup(
            "classic-history-popup",
            meterService,
            settings,
            text,
            localizeZoneName,
            saveConfiguration,
            onOpenHistoryPage);
        DrawCompactModeToggle(drawList, settings, toggleStart, toggleEnd, toggleHovered);
    }

    // Enlarged text needs a wider header for the history and export buttons, but they stay for as
    // long as a word of the title still fits: at 150% the default window is wide enough.
    internal static bool ShowsQuickButtons(float width, float minimumWidth, float lineHeight, float titleRoom)
        => width >= minimumWidth && (lineHeight <= DesignLineHeight || titleRoom >= lineHeight * 2);

    private void DrawEncounterHeader(
        Encounter encounter,
        MeterSettings settings,
        bool embeddedPreview = false)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var lineHeight = ImGui.GetTextLineHeight();
        var headerHeight = EncounterHeaderHeight(lineHeight);
        var toggleSize = HeaderButtonHeight(lineHeight);
        var toggleStart = new Vector2(
            start.X + width - toggleSize - 6,
            start.Y + MathF.Floor((headerHeight - toggleSize) * 0.5f));
        var toggleEnd = toggleStart + new Vector2(toggleSize, toggleSize);
        var rankingButtonWidth = Math.Max(54, ImGui.CalcTextSize(text.Get("HPS 榜", "HPS")).X + 14);
        var audienceButtonWidth = Math.Max(58, ImGui.CalcTextSize(text.Get("24 人本", "24-player")).X + 18);
        var audienceEnd = new Vector2(toggleStart.X - 5, toggleEnd.Y);
        var audienceStart = new Vector2(audienceEnd.X - audienceButtonWidth, toggleStart.Y);
        var rankingEnd = new Vector2(audienceStart.X - 5, toggleEnd.Y);
        var rankingStart = new Vector2(rankingEnd.X - rankingButtonWidth, toggleStart.Y);

        var stateIconSize = Math.Max(24, MathF.Ceiling(lineHeight + 7));
        var titleOffset = stateIconSize + 12;
        var exportLabel = text.Get("导出", "Export");
        var historyLabel = meterService.IsViewingReplay
            ? text.Get("回放", "Replay")
            : meterService.IsViewingHistory
                ? text.Get("历史", "Hist")
                : text.Get("场次", "Log");
        var exportWidth = Math.Max(40, ImGui.CalcTextSize(exportLabel).X + 12);
        var historyWidth = Math.Max(40, ImGui.CalcTextSize(historyLabel).X + 12);
        // Only in fights with phases, and the editor's preview has no fight to choose from.
        var offersPhases = !embeddedPreview && MeterPhaseMenu.IsOffered(meterService);
        var phaseLabel = offersPhases ? MeterPhaseMenu.ButtonLabel(meterService, text) : string.Empty;
        var phaseWidth = offersPhases ? Math.Max(40, ImGui.CalcTextSize(phaseLabel).X + 12) : 0;
        var phaseGap = offersPhases ? 5 : 0;
        var titleRoom = rankingStart.X - exportWidth - historyWidth - phaseWidth - phaseGap - 16 - start.X - titleOffset;
        var showQuickButtons = !embeddedPreview && ShowsQuickButtons(width, 330, lineHeight, titleRoom);
        if (!showQuickButtons)
        {
            exportWidth = historyWidth = phaseWidth = phaseGap = 0;
            offersPhases = false;
        }
        var exportEnd = new Vector2(rankingStart.X - 5, toggleEnd.Y);
        var exportStart = new Vector2(exportEnd.X - exportWidth, toggleStart.Y);
        var historyEnd = new Vector2(exportStart.X - 5, toggleEnd.Y);
        var historyStart = new Vector2(historyEnd.X - historyWidth, toggleStart.Y);
        var phaseEnd = new Vector2(historyStart.X - phaseGap, toggleEnd.Y);
        var phaseStart = new Vector2(phaseEnd.X - phaseWidth, toggleStart.Y);

        var toggleHovered = !embeddedPreview && CanInteractWithCompactToggle(settings) &&
                            ImGui.IsMouseHoveringRect(toggleStart, toggleEnd);
        var rankingHovered = CanInteractWithCompactToggle(settings) &&
                             ImGui.IsMouseHoveringRect(rankingStart, rankingEnd);
        var audienceHovered = CanInteractWithCompactToggle(settings) &&
                              ImGui.IsMouseHoveringRect(audienceStart, audienceEnd);
        var exportHovered = showQuickButtons && CanInteractWithCompactToggle(settings) &&
                            ImGui.IsMouseHoveringRect(exportStart, exportEnd);
        var historyHovered = showQuickButtons && CanInteractWithCompactToggle(settings) &&
                             ImGui.IsMouseHoveringRect(historyStart, historyEnd);
        var phaseHovered = offersPhases && CanInteractWithCompactToggle(settings) &&
                           ImGui.IsMouseHoveringRect(phaseStart, phaseEnd);
        ImGui.InvisibleButton("meter-header-drag", new Vector2(width, headerHeight));
        if (!embeddedPreview)
        {
            HandleHeaderDrag(
                settings,
                allowStart: !toggleHovered && !rankingHovered && !audienceHovered && !exportHovered && !historyHovered && !phaseHovered);
            HandleCompactModeToggle(settings, toggleHovered);
            if (exportHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (ImGui.GetIO().KeyShift)
                {
                    ImGui.SetClipboardText(EncounterTextExporter.Format(
                        encounter,
                        settings,
                        text,
                        localizeZoneName,
                        EncounterExportPreset.PartySummary,
                        settings.ExportCustomTemplate,
                        settings.ExportCustomRowTemplate));
                    ShowQuickFeedback(text.Get("已复制到剪贴板", "Copied to clipboard"));
                }
                else
                {
                    ImGui.OpenPopup("classic-export-popup");
                }
            }
            if (historyHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                ImGui.OpenPopup("classic-history-popup");
            }
            if (phaseHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                ImGui.OpenPopup("classic-phase-popup");
            }
            if (!ShouldPassMouseInputThrough(settings) && ImGui.BeginPopupContextItem("classic-header-ctx"))
            {
                if (meterService.IsViewingHistory || meterService.IsViewingReplay)
                {
                    if (ImGui.MenuItem(text.Get("返回实时战斗", "Return to live combat")))
                    {
                        meterService.SelectLiveEncounter();
                    }
                    ImGui.Separator();
                }
                // A narrow header has no room for the button; the choice is still here.
                if (MeterPhaseMenu.IsOffered(meterService))
                {
                    if (ImGui.BeginMenu(text.Get("分 P 数据", "Phase data")))
                    {
                        MeterPhaseMenu.DrawItems(meterService, text);
                        ImGui.EndMenu();
                    }
                    ImGui.Separator();
                }
                MeterQuickActions.DrawExportMenuItems(
                    encounter,
                    settings,
                    text,
                    localizeZoneName,
                    onSendToChat,
                    ShowQuickFeedback);
                ImGui.EndPopup();
            }
        }
        HandleRankingModeToggle(settings, rankingHovered, persistChanges: !embeddedPreview);

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(
            start,
            start + new Vector2(width, headerHeight),
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow, NavyRaised)),
            6);
        DrawEncounterStateIcon(drawList, encounter, start + new Vector2(9, 5), stateIconSize);
        var buttonsLeftEdge = showQuickButtons ? phaseStart.X : rankingStart.X;
        var titleRight = Math.Max(
            start.X + titleOffset,
            buttonsLeftEdge - 6);
        MeterBackground.AddText(drawList,
            start + new Vector2(titleOffset, 6),
            ImGui.GetColorU32(MeterBackground.Foreground(Gold)),
            TrimToWidth(LocalizeEncounterTitle(encounter), titleRight - start.X - titleOffset));
        string subtitle;
        if (!string.IsNullOrEmpty(quickFeedbackText) && Environment.TickCount64 < quickFeedbackExpiresAt)
        {
            subtitle = quickFeedbackText;
        }
        else
        {
            var modePrefix = meterService.IsViewingReplay
                ? text.Get("[回放] ", "[Replay] ")
                : meterService.IsViewingHistory
                    ? text.Get("[历史] ", "[History] ")
                    : string.Empty;
            subtitle =
                $"{modePrefix}{localizeZoneName(encounter.TerritoryId, encounter.ZoneName)}  ·  " +
                FormatDuration(ResolveHeaderDuration(encounter));
            if (!UsesStatusAsEncounterTitle(encounter))
            {
                subtitle += "  ·  " +
                            ResolveEncounterStateText(encounter);
            }
        }
        MeterBackground.AddText(drawList,
            start + new Vector2(titleOffset, HeaderSecondLine(lineHeight)),
            ImGui.GetColorU32(MeterBackground.Muted(new Vector4(0.66f, 0.69f, 0.74f, 1))),
            TrimToWidth(subtitle, titleRight - start.X - titleOffset));
        if (showQuickButtons)
        {
            var historyAccent = meterService.IsViewingHistory || meterService.IsViewingReplay ? Gold : IceBlue;
            DrawHeaderActionButton(drawList, settings, historyStart, historyEnd, historyHovered, historyAccent, historyLabel);
            if (historyHovered)
            {
                DactUi.Tooltip(text.Get(
                    "快捷切换实时战斗或历史场次",
                    "Quickly switch between live combat and historical fights"));
            }
            if (offersPhases)
            {
                DrawHeaderActionButton(drawList, settings, phaseStart, phaseEnd, phaseHovered,
                    encounter.ShownPhase > 0 ? Gold : IceBlue, phaseLabel);
                if (phaseHovered && !ImGui.IsPopupOpen("classic-phase-popup")) DactUi.Tooltip(MeterPhaseMenu.Tooltip(text));
            }
            DrawHeaderActionButton(drawList, settings, exportStart, exportEnd, exportHovered, Gold, exportLabel);
            if (exportHovered)
            {
                DactUi.Tooltip(text.Get(
                    "导出战绩到剪贴板或游戏聊天（Shift+左键快速复制）",
                    "Export summary to clipboard or game chat (Shift+Click to quick copy)"));
            }
        }
        if (!embeddedPreview)
        {
            MeterQuickActions.DrawHistoryPopup(
                "classic-history-popup",
                meterService,
                settings,
                text,
                localizeZoneName,
                saveConfiguration,
                onOpenHistoryPage);
            MeterPhaseMenu.DrawPopup("classic-phase-popup", meterService, text);
            MeterQuickActions.DrawExportPopup(
                "classic-export-popup",
                encounter,
                settings,
                text,
                localizeZoneName,
                onSendToChat,
                ShowQuickFeedback);
        }
        DrawCompactModeToggle(drawList, settings, toggleStart, toggleEnd, toggleHovered, editorPreview: embeddedPreview);
        DrawRankingModeIcon(drawList, settings, rankingStart, rankingEnd, rankingHovered);
        DrawAudienceModeDropdown(
            drawList,
            settings,
            audienceStart,
            audienceEnd,
            audienceHovered,
            persistChanges: !embeddedPreview);
    }

    private void ShowQuickFeedback(string message)
    {
        quickFeedbackText = message;
        quickFeedbackExpiresAt = Environment.TickCount64 + 2_400;
    }

    private static void DrawHeaderActionButton(
        ImDrawListPtr drawList,
        MeterSettings settings,
        Vector2 start,
        Vector2 end,
        bool hovered,
        Vector4 accent,
        string label)
    {
        DrawHeaderIconFrame(drawList, settings, start, end, hovered, accent);
        var labelSize = ImGui.CalcTextSize(label);
        MeterBackground.AddText(
            drawList,
            start + ((end - start - labelSize) * 0.5f),
            ImGui.GetColorU32(hovered ? MeterBackground.CurrentText : accent),
            label);
    }

    internal void DrawEditorPreview(
        Encounter encounter,
        IReadOnlyList<CombatantRow> allRows,
        MeterPreviewInteraction previewInteraction)
    {
        var settings = configuration.Meter;
        using var fontScale = new FontScaleScope(settings.ClassicWindow.FontScale);
        DrawTopSection(encounter, settings, settings.ClassicWindow.ShowHeader, embeddedPreview: true);
        var rows = SelectClassicRows(allRows, settings, editorPreview: true);
        if (settings.ClassicAllianceView)
        {
            DrawAllianceCompactTiles(encounter, rows, settings);
        }
        else
        {
            DrawClassicTable(
                encounter,
                rows,
                settings,
                "classic-editor-preview-rows",
                previewInteraction);
        }
        if (ShouldDrawTeamSummary(settings, editorPreview: true))
        {
            MeterSlotPresentation.DrawTeamSummary(
                "classic-editor-preview",
                encounter,
                settings.ClassicWindow.Slots,
                text,
                MeterBackground.Muted(new Vector4(0.70f, 0.74f, 0.80f, 1)),
                Gold,
                previewInteraction);
        }
    }

    private void HandleRankingModeToggle(
        MeterSettings settings,
        bool hovered,
        bool persistChanges = true)
    {
        if (!hovered || !ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            return;
        }

        var mode = MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode) == MeterSortMode.Hps
            ? MeterSortMode.Dps
            : MeterSortMode.Hps;
        settings.SortMode = mode;
        settings.ClassicWindow.SortMode = mode;
        MeterSlotPresentation.ReplacePrimaryMetric(settings.ClassicWindow, mode);
        SynchronizeClassicRateVisibility(settings);
        if (persistChanges)
        {
            saveConfiguration();
        }
    }

    private void DrawRankingModeIcon(
        ImDrawListPtr drawList,
        MeterSettings settings,
        Vector2 start,
        Vector2 end,
        bool hovered)
    {
        var hps = MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode) == MeterSortMode.Hps;
        DrawHeaderIconFrame(drawList, settings, start, end, hovered, hps ? HealingGreen : IceBlue);
        var color = ImGui.GetColorU32(hovered ? MeterBackground.CurrentText : hps ? HealingGreen : IceBlue);
        var label = hps ? text.Get("HPS 榜", "HPS") : text.Get("DPS 榜", "DPS");
        var labelSize = ImGui.CalcTextSize(label);
        MeterBackground.AddText(drawList,
            start + ((end - start - labelSize) * 0.5f),
            color,
            label);
        if (hovered)
        {
            DactUi.Tooltip(text.Get(
                hps ? "切换到 DPS 榜" : "切换到 HPS 榜",
                hps ? "Switch to DPS ranking" : "Switch to HPS ranking"));
        }
    }

    private void DrawAudienceModeDropdown(
        ImDrawListPtr drawList,
        MeterSettings settings,
        Vector2 start,
        Vector2 end,
        bool hovered,
        bool persistChanges = true)
    {
        DrawHeaderIconFrame(drawList, settings, start, end, hovered, Gold);
        // Follow mode controls the audience; this existing button only chooses layout.
        var listLabel = settings.FollowsParserScope ? text.Get("列表", "List") : text.Get("8 人本", "8-player");
        var gridLabel = settings.FollowsParserScope ? text.Get("平铺", "Tiles") : text.Get("24 人本", "24-player");
        var label = settings.ClassicAllianceView ? gridLabel : listLabel;
        var size = ImGui.CalcTextSize(label);
        MeterBackground.AddText(drawList,
            start + ((end - start - size) * 0.5f),
            ImGui.GetColorU32(hovered ? MeterBackground.CurrentText : Gold),
            label);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            ImGui.OpenPopup("classic-party-size-popup");
        }
        if (hovered)
        {
            DactUi.Tooltip(settings.FollowsParserScope
                ? text.Get("切换列表 / 平铺布局；人数跟随解析范围", "Switch list / tile layout; players follow the parse scope")
                : text.Get("切换 8 人本 / 24 人本", "Switch 8-player / 24-player mode"));
        }

        if (ImGui.BeginPopup("classic-party-size-popup"))
        {
            if (ImGui.Selectable(listLabel, !settings.ClassicAllianceView))
            {
                settings.ClassicAllianceView = false;
                if (persistChanges)
                {
                    saveConfiguration();
                }
            }
            if (ImGui.Selectable(gridLabel, settings.ClassicAllianceView))
            {
                settings.ClassicAllianceView = true;
                if (persistChanges)
                {
                    saveConfiguration();
                }
            }
            ImGui.EndPopup();
        }
    }

    private static void DrawHeaderIconFrame(
        ImDrawListPtr drawList,
        MeterSettings settings,
        Vector2 start,
        Vector2 end,
        bool hovered,
        Vector4 accent)
    {
        var fill = hovered ? NavyHover : NavyButton;
        drawList.AddRectFilled(
            start,
            end,
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow, fill)),
            4);
        drawList.AddRect(start, end, ImGui.GetColorU32(accent), 4);
    }

    private static void SynchronizeClassicRateVisibility(MeterSettings settings)
    {
        bool Has(MeterSlotMetric metric) => settings.ClassicWindow.Slots.Any(slot =>
            slot.Visible && slot.Metric == metric);
        settings.ShowDps = Has(MeterSlotMetric.Dps);
        settings.ShowRdps = Has(MeterSlotMetric.Rdps);
        settings.ShowEncDps = Has(MeterSlotMetric.EncDps);
        settings.ShowExtDps = Has(MeterSlotMetric.ExtDps);
        settings.ShowHps = Has(MeterSlotMetric.Hps);
    }

    private string LocalizeEncounterTitle(Encounter encounter)
    {
        if (UsesStatusAsEncounterTitle(encounter))
        {
            return text.Get("状态：", "Status: ") + ResolveEncounterStateText(encounter);
        }

        return string.Equals(
            encounter.EnemyName,
            encounter.ZoneName,
            StringComparison.OrdinalIgnoreCase)
            ? localizeZoneName(encounter.TerritoryId, encounter.EnemyName)
            : encounter.EnemyName;
    }

    private static bool UsesStatusAsEncounterTitle(Encounter encounter)
        => string.IsNullOrWhiteSpace(encounter.EnemyName) ||
           string.Equals(encounter.EnemyName, "Encounter", StringComparison.OrdinalIgnoreCase);

    private string ResolveEncounterStateText(Encounter encounter)
        => encounter.IsActive
            ? encounter.IsTransitioning
                ? text.Get("转阶段", "Transition")
                : text.Get("战斗中", "Running")
            : text.Get("已结束", "Ended");

    private void DrawCompactDragHandle(MeterSettings settings, bool embeddedPreview = false)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var handleHeight = HeaderButtonHeight(ImGui.GetTextLineHeight());
        var toggleStart = new Vector2(start.X + width - handleHeight, start.Y);
        var toggleEnd = toggleStart + new Vector2(handleHeight, handleHeight);
        // As wide as its label, like the button in the full header; a square the size of the
        // arrow let "DPS 榜" run underneath the arrow beside it.
        var rankingWidth = Math.Max(
            handleHeight,
            Math.Max(
                ImGui.CalcTextSize(text.Get("HPS 榜", "HPS")).X,
                ImGui.CalcTextSize(text.Get("DPS 榜", "DPS")).X) + 14);
        var rankingStart = toggleStart - new Vector2(rankingWidth + 5, 0);
        var rankingEnd = rankingStart + new Vector2(rankingWidth, handleHeight);
        var toggleHovered = !embeddedPreview && CanInteractWithCompactToggle(settings) &&
                            ImGui.IsMouseHoveringRect(toggleStart, toggleEnd);
        var rankingHovered = CanInteractWithCompactToggle(settings) &&
                             ImGui.IsMouseHoveringRect(rankingStart, rankingEnd);
        ImGui.InvisibleButton("meter-compact-drag", new Vector2(width, handleHeight));
        // As in the full header: the preview has no window of its own to move or collapse,
        // and what is clicked there is saved with the editor, not at once.
        if (!embeddedPreview)
        {
            HandleHeaderDrag(settings, allowStart: !toggleHovered && !rankingHovered);
            HandleCompactModeToggle(settings, toggleHovered);
        }
        HandleRankingModeToggle(settings, rankingHovered, persistChanges: !embeddedPreview);
        var drawList = ImGui.GetWindowDrawList();
        if (!embeddedPreview && !settings.IsLocked && ImGui.IsItemHovered() && !toggleHovered)
        {
            var centerY = start.Y + (handleHeight * 0.5f);
            drawList.AddLine(
                new Vector2(start.X + 8, centerY),
                new Vector2(rankingStart.X - 8, centerY),
                ImGui.GetColorU32(new Vector4(Gold.X, Gold.Y, Gold.Z, 0.65f)),
                2);
        }
        DrawCompactModeToggle(drawList, settings, toggleStart, toggleEnd, toggleHovered, editorPreview: embeddedPreview);
        DrawRankingModeIcon(drawList, settings, rankingStart, rankingEnd, rankingHovered);
    }

    private void HandleHeaderDrag(MeterSettings settings, bool allowStart = true)
    {
        headerDrag.HandleItem(enabled: !settings.IsLocked, allowStart: allowStart);
    }

    private static bool CanInteractWithCompactToggle(MeterSettings settings)
        => !ShouldPassMouseInputThrough(settings);

    internal static bool ShouldPassMouseInputThrough(MeterSettings settings)
        => settings.IsLocked && settings.ClickThroughWhenLocked;

    internal static int NoInputsFlagMask => (int)ImGuiWindowFlags.NoInputs;

    internal static int HorizontalScrollbarFlagMask
        => (int)ImGuiWindowFlags.HorizontalScrollbar;

    internal static int BuildRowsChildFlags(
        MeterSettings settings,
        bool useHorizontalScroll)
    {
        var flags = useHorizontalScroll
            ? HorizontalScrollbarFlagMask
            : (int)ImGuiWindowFlags.None;
        if (ShouldPassMouseInputThrough(settings))
        {
            // ImGui child windows own their own hover/input state. Applying NoInputs only
            // to the parent can still make the expanded ranking capture clicks over the game.
            flags |= NoInputsFlagMask;
        }

        return flags;
    }

    private void HandleCompactModeToggle(
        MeterSettings settings,
        bool hovered)
    {
        if (!hovered || !ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            return;
        }

        if (settings.EffectiveClassicCompact)
        {
            settings.SetCollapsed(MeterPane.Classic, false);
            observedCompactMode = false;
            RestoreExpandedWindowSize(settings);
        }
        else
        {
            CaptureExpandedWindowSize(settings, ImGui.GetWindowSize());
            settings.SetCollapsed(MeterPane.Classic, true);
            observedCompactMode = true;
        }
        headerDrag.Cancel();
        saveConfiguration();
    }

    private void SynchronizeCompactMode(MeterSettings settings)
    {
        if (settings.EffectiveClassicCompact == observedCompactMode)
        {
            return;
        }

        if (settings.EffectiveClassicCompact)
        {
            CaptureExpandedWindowSize(settings, ImGui.GetWindowSize());
        }
        else
        {
            RestoreExpandedWindowSize(settings);
        }

        observedCompactMode = settings.EffectiveClassicCompact;
        saveConfiguration();
    }

    private void CaptureExpandedWindowSize(MeterSettings settings, Vector2 size)
    {
        // Intermediate animation sizes must not replace the user's expanded size.
        if (isHeightAnimationActive || submittedWindowHeight.HasValue || !IsValidExpandedWindowSize(size))
        {
            return;
        }

        settings.ExpandedWindowWidth = size.X;
        settings.ExpandedWindowHeight = size.Y;
    }

    private static bool IsValidExpandedWindowSize(Vector2 size)
        => float.IsFinite(size.X) &&
           float.IsFinite(size.Y) &&
           size.X >= MinimumExpandedWindowWidth &&
           size.Y >= MinimumExpandedWindowHeight;

    internal static Vector2 NormalizeExpandedWindowSize(MeterSettings settings)
        => new(
            float.IsFinite(settings.ExpandedWindowWidth) &&
            settings.ExpandedWindowWidth >= MinimumExpandedWindowWidth
                ? settings.ExpandedWindowWidth
                : DefaultExpandedWindowWidth,
            float.IsFinite(settings.ExpandedWindowHeight) &&
            settings.ExpandedWindowHeight >= MinimumExpandedWindowHeight
                ? settings.ExpandedWindowHeight
                : DefaultExpandedWindowHeight);

    private void RestoreExpandedWindowSize(MeterSettings settings)
    {
        var targetSize = NormalizeExpandedWindowSize(settings);
        var currentSize = ImGui.GetWindowSize();
        if (Math.Abs(currentSize.X - targetSize.X) > 0.5f)
        {
            ImGui.SetWindowSize(
                new Vector2(targetSize.X, currentSize.Y),
                ImGuiCond.Always);
        }

        BeginWindowHeightAnimation(targetSize.Y);
    }

    private void ApplyCompactWindowHeight(MeterSettings settings)
    {
        if (!settings.EffectiveClassicCompact)
        {
            return;
        }

        var style = ImGui.GetStyle();
        // The self card is one column header and one row. Its height follows the font and the
        // list's horizontal scrollbar; a fixed allowance left the row a few pixels short at
        // larger font sizes, which showed as a scrollbar inside the collapsed meter.
        var targetHeight = settings.ClassicAllianceView
            ? MathF.Ceiling(
                (style.WindowPadding.Y * 2) +
                TopSectionHeight(settings.ShowHeader, ImGui.GetTextLineHeight()) +
                style.ItemSpacing.Y +
                AllianceTileHeight(ImGui.GetTextLineHeight()) +
                2)
            : CalculateCompactWindowHeight(
                settings.ShowHeader,
                ImGui.GetTextLineHeightWithSpacing(),
                style.WindowPadding.Y,
                style.ItemSpacing.Y,
                style.ScrollbarSize,
                classicListScrollsHorizontally);
        BeginWindowHeightAnimation(targetHeight);
    }

    private void ApplyEmptyStateCompactWindowHeight(MeterSettings settings)
    {
        if (!settings.EffectiveClassicCompact)
        {
            return;
        }

        var targetHeight = CalculateEmptyStateWindowHeight(
            ImGui.GetStyle().WindowPadding.Y,
            ImGui.GetTextLineHeight());
        BeginWindowHeightAnimation(targetHeight);
    }

    private void BeginWindowHeightAnimation(float targetHeight)
    {
        if (!float.IsFinite(targetHeight) || targetHeight <= 0)
        {
            return;
        }

        if (isHeightAnimationActive &&
            Math.Abs(heightAnimationTarget - targetHeight) <= 0.5f)
        {
            return;
        }

        // SetWindowSize updates ImGui's next size; GetWindowSize still reports the
        // frame's old size. Reusing it here restarts a just-completed animation.
        var currentHeight = submittedWindowHeight ?? ImGui.GetWindowSize().Y;
        if (!float.IsFinite(currentHeight) ||
            Math.Abs(currentHeight - targetHeight) <= 0.5f)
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
            EaseOutCubic(progress));
        if (progress >= 1)
        {
            height = heightAnimationTarget;
            isHeightAnimationActive = false;
        }

        heightAnchor.SetHeight(height, configuration.Meter.ClassicWindow.CollapseDirection);
        submittedWindowHeight = height;
    }

    private void DrawCompactModeToggle(
        ImDrawListPtr drawList,
        MeterSettings settings,
        Vector2 start,
        Vector2 end,
        bool hovered,
        bool editorPreview = false)
    {
        var compact = settings.EffectiveClassicCompact && !editorPreview;
        var pressed = hovered && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        var fill = pressed
            ? new Vector4(0.07f, 0.11f, 0.17f, 0.98f)
            : hovered
                ? compact
                    ? new Vector4(0.21f, 0.40f, 0.49f, 0.98f)
                    : NavyHover
                : compact
                    ? new Vector4(0.17f, 0.34f, 0.42f, 0.96f)
                    : new Vector4(0.10f, 0.14f, 0.20f, 0.96f);
        var accent = compact ? IceBlue : Gold;
        if (!hovered && !compact)
        {
            accent.W = 0.72f;
        }
        drawList.AddRectFilled(
            start,
            end,
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow, fill)),
            4);
        drawList.AddRect(
            start,
            end,
            ImGui.GetColorU32(accent),
            4);
        DrawCompactChevron(
            drawList,
            start,
            end,
            pointsDown: compact != (settings.ClassicWindow.CollapseDirection == MeterCollapseDirection.Downward),
            hovered ? MeterBackground.CurrentText : accent);
        if (hovered)
        {
            DactUi.Tooltip(text.Get(
                compact ? "展开：显示完整队伍" : "收起：只显示自己",
                compact ? "Expand: show the full party" : "Collapse: show only yourself"));
        }
    }

    private static void DrawCompactChevron(
        ImDrawListPtr drawList,
        Vector2 start,
        Vector2 end,
        bool pointsDown,
        Vector4 color)
    {
        var center = (start + end) * 0.5f;
        var scale = Math.Max(1, (end.X - start.X) / 26);
        var halfWidth = 4.5f * scale;
        var halfHeight = 2.5f * scale;
        var middle = new Vector2(center.X, center.Y + (pointsDown ? halfHeight : -halfHeight));
        var edgeY = center.Y + (pointsDown ? -halfHeight : halfHeight);
        var packedColor = ImGui.GetColorU32(color);
        drawList.AddLine(new Vector2(center.X - halfWidth, edgeY), middle, packedColor, 2.2f * scale);
        drawList.AddLine(middle, new Vector2(center.X + halfWidth, edgeY), packedColor, 2.2f * scale);
    }

    private void DrawEncounterStateIcon(ImDrawListPtr drawList, Encounter encounter, Vector2 start, float iconSize)
    {
        var texture = encounter.IsActive
            ? encounter.IsTransitioning
                ? transitionStatusIcon
                : runningStatusIcon
            : endedStatusIcon;
        var wrap = texture.GetWrapOrEmpty();
        if (wrap.Handle.Handle != 0)
        {
            drawList.AddImage(
                wrap.Handle,
                start,
                start + new Vector2(iconSize, iconSize));
            return;
        }

        var stateColor = encounter.IsActive
            ? encounter.IsTransitioning
                ? new Vector4(0.95f, 0.68f, 0.24f, 1)
                : new Vector4(0.38f, 0.78f, 0.66f, 1)
            : new Vector4(0.66f, 0.69f, 0.74f, 1);
        var fallbackGlyph = encounter.IsActive
            ? encounter.IsTransitioning ? "◆" : "●"
            : "○";
        MeterBackground.AddText(drawList,
            start + new Vector2(4, 2),
            ImGui.GetColorU32(stateColor),
            fallbackGlyph);
    }

    private IReadOnlyList<CombatantRow> SelectClassicRowsCached(
        IReadOnlyList<CombatantRow> allRows,
        MeterSettings settings)
    {
        var compact = settings.EffectiveClassicCompact;
        var alliance = settings.ClassicAllianceView;
        var followsScope = settings.FollowsParserScope;
        var sortMode = settings.ClassicWindow.SortMode;
        var dpsSortMetric = settings.ClassicWindow.DpsSortMetric;

        if (cachedClassicSelectedRows is not null &&
            ReferenceEquals(cachedClassicSourceRows, allRows) &&
            cachedClassicCompact == compact &&
            cachedClassicAlliance == alliance &&
            cachedClassicFollowsParserScope == followsScope &&
            cachedClassicSortMode == sortMode &&
            cachedClassicDpsSortMetric == dpsSortMetric)
        {
            return cachedClassicSelectedRows;
        }

        var selected = SelectClassicRows(allRows, settings);
        cachedClassicSourceRows = allRows;
        cachedClassicCompact = compact;
        cachedClassicAlliance = alliance;
        cachedClassicFollowsParserScope = followsScope;
        cachedClassicSortMode = sortMode;
        cachedClassicDpsSortMetric = dpsSortMetric;
        cachedClassicSelectedRows = selected;
        return selected;
    }

    private static IReadOnlyList<CombatantRow> SelectClassicRows(
        IReadOnlyList<CombatantRow> rows,
        MeterSettings settings,
        bool editorPreview = false)
    {
        var players = rows.Where(static row => !MeterService.IsLimitBreak(row.Id, row.Name))
            .ToArray();
        // Editing always shows a full sample party without changing the live
        // self-only preference or its expand/collapse animation state.
        if (settings.EffectiveClassicCompact && !editorPreview)
        {
            // Compact mode is a self card, not an empty header when the local row arrives late.
            var localPlayer = players.FirstOrDefault(static row => row.IsLocalPlayer) ??
                              players.FirstOrDefault();
            return localPlayer is null ? [] : [localPlayer];
        }

        var ranked = MeterSlotPresentation.SortAndRank(
            players,
            settings.ClassicWindow.SortMode,
            settings.ClassicWindow.DpsSortMetric);
        if (settings.FollowsParserScope) return MeterSlotPresentation.WithLimitBreak(ranked, rows);
        if (settings.ClassicAllianceView)
        {
            return MeterSlotPresentation.WithLimitBreak(ranked.Take(24).ToArray(), rows);
        }

        return MeterSlotPresentation.WithLimitBreak(
            MeterSlotPresentation.SelectParty(
                ranked,
                MeterSlotPresentation.ResolveLocalPartyGroup(ranked)),
            rows);
    }

    // Returns whether the list needed its horizontal scrollbar, which a collapsed window must
    // leave room for.
    internal bool DrawClassicTable(
        Encounter encounter,
        IReadOnlyList<CombatantRow> rows,
        MeterSettings settings,
        string childId,
        MeterPreviewInteraction? previewInteraction = null)
    {
        var sortMode = MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode);
        var showFflogs = ShouldShowFflogsColumn(configuration.Fflogs.Enabled, settings);
        var columnWidths = MeasureColumnWidths(rows, settings, showFflogs);
        var availableTableWidth = ImGui.GetContentRegionAvail().X;
        var minimumIdentityWidth = MeasureMinimumIdentityColumnWidth(settings);
        var minimumColumnWidths = columnWidths with
        {
            Identity = columnWidths.Identity is null ? null : minimumIdentityWidth,
        };
        var minimumTableWidth = CalculateRequiredTableWidth(minimumColumnWidths, settings.FontScale);
        var useHorizontalScroll = ShouldEnableHorizontalScroll(availableTableWidth, minimumTableWidth);
        var summaryReserve = ShouldDrawTeamSummary(settings, editorPreview: previewInteraction is not null) &&
                             MeterSlotPresentation.HasTeamSummary(settings.ClassicWindow.Slots)
            ? MeterSlotPresentation.TeamSummaryHeight + ImGui.GetStyle().ItemSpacing.Y
            : 0;
        if (useHorizontalScroll)
        {
            // Long player IDs may be truncated, so scrolling begins only after the
            // identity column has reached its readable two-character minimum.
            ImGui.SetNextWindowContentSize(new Vector2(minimumTableWidth, 0));
        }

        var childHeight = Math.Max(
            CalculateSingleRowListHeight(ImGui.GetTextLineHeightWithSpacing(), ImGui.GetStyle().ItemSpacing.Y) +
            (useHorizontalScroll ? ImGui.GetStyle().ScrollbarSize : 0),
            ImGui.GetContentRegionAvail().Y - summaryReserve);
        // The parent and rows already draw the configured meter background.
        // A child fill would stack its opacity (or inherit the editor's skin).
        if (ImGui.BeginChild(
                childId,
                new Vector2(-1, childHeight),
                false,
                (ImGuiWindowFlags)BuildRowsChildFlags(settings, useHorizontalScroll) | ImGuiWindowFlags.NoBackground))
        {
            var layout = BuildColumnLayout(
                ImGui.GetContentRegionAvail().X,
                columnWidths,
                settings,
                minimumIdentityWidth);
            DrawTableHeader(layout, settings, previewInteraction);
            var maximumScore = Math.Max(
                1,
                rows.Max(row => Score(row, sortMode, settings.ClassicWindow.DpsSortMetric)));
            foreach (var row in rows)
            {
                DrawCombatantRow(
                    row,
                    maximumScore,
                    encounter,
                    settings,
                    layout,
                    showFflogs && !MeterService.IsLimitBreak(row.Id, row.Name)
                        ? fflogsEstimateService.GetEstimate(encounter, row.Id, row.Name)
                        : null,
                    previewInteraction);
            }
        }
        ImGui.EndChild();
        return useHorizontalScroll;
    }

    private void DrawAllianceCompactTiles(
        Encounter encounter,
        IReadOnlyList<CombatantRow> rows,
        MeterSettings settings)
    {
        // Alliance mode intentionally ignores editable slots: 24 players must remain
        // readable in one ungrouped view, so every row keeps the same two fixed fields.
        var availableWidth = Math.Max(1, ImGui.GetContentRegionAvail().X);
        const float spacing = 4;
        var lineHeight = ImGui.GetTextLineHeight();
        var desiredWidth = 180 * Math.Max(1, lineHeight / DesignLineHeight);
        var columns = Math.Max(1, (int)MathF.Floor((availableWidth + spacing) / (desiredWidth + spacing)));
        var tileWidth = Math.Max(42, (availableWidth - ((columns - 1) * spacing)) / columns);
        var tileHeight = AllianceTileHeight(lineHeight);
        var origin = ImGui.GetCursorScreenPos();
        var maximumScore = Math.Max(
            1,
            rows.Max(row => Score(
                row,
                settings.ClassicWindow.SortMode,
                settings.ClassicWindow.DpsSortMetric)));
        for (var index = 0; index < rows.Count; index++)
        {
            var column = index % columns;
            var rowIndex = index / columns;
            var start = origin + new Vector2(
                column * (tileWidth + spacing),
                rowIndex * (tileHeight + spacing));
            ImGui.SetCursorScreenPos(start);
            ImGui.InvisibleButton(
                $"classic-tile-{rows[index].Id}-{rows[index].Name}",
                new Vector2(tileWidth, tileHeight));
            DrawAllianceCompactTile(
                encounter,
                rows[index],
                start,
                new Vector2(tileWidth, tileHeight),
                maximumScore,
                settings);
        }

        var usedRows = (rows.Count + columns - 1) / columns;
        ImGui.SetCursorScreenPos(origin + new Vector2(0, usedRows * (tileHeight + spacing)));
    }

    private void DrawAllianceCompactTile(
        Encounter encounter,
        CombatantRow row,
        Vector2 start,
        Vector2 size,
        double maximumScore,
        MeterSettings settings)
    {
        var drawList = ImGui.GetWindowDrawList();
        var hovered = ImGui.IsItemHovered();
        drawList.AddRectFilled(
            start,
            start + size,
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow,
                hovered ? NavyHover : NavyRaised)),
            6);
        var ratio = (float)Math.Clamp(
            Score(
                row,
                settings.ClassicWindow.SortMode,
                settings.ClassicWindow.DpsSortMetric) / maximumScore,
            0,
            1);
        var jobColor = JobColor(row.Job);
        drawList.AddRectFilled(
            start,
            start + new Vector2(size.X * ratio, size.Y),
            ImGui.GetColorU32(MeterBackground.Bar(settings.ClassicWindow,
                new Vector4(jobColor.X, jobColor.Y, jobColor.Z, row.IsLocalPlayer ? 0.32f : 0.17f))),
            6);

        var displayName = MeterSlotPresentation.DisplayName(row, encounter, settings, text);
        var cursorX = start.X + 7;
        cursorX += DrawTileJob(row, new Vector2(cursorX, start.Y + 6), Math.Max(21, ImGui.GetTextLineHeight() + 4), settings) + 5;
        var value = MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode) == MeterSortMode.Hps
            ? $"{row.Hps:N0}"
            : $"{MeterSlotPresentation.DpsScore(row, settings.ClassicWindow.DpsSortMetric):N0}";
        var valueWidth = ImGui.CalcTextSize(value).X;
        MeterBackground.AddText(drawList,
            new Vector2(cursorX, start.Y + 8),
            ImGui.GetColorU32(MeterBackground.Foreground(row.IsLocalPlayer ? Gold : MeterBackground.CurrentText)),
            TrimToWidth(displayName, Math.Max(12, start.X + size.X - cursorX - valueWidth - 16)));
        MeterBackground.AddText(drawList,
            new Vector2(start.X + size.X - valueWidth - 7, start.Y + 8),
            ImGui.GetColorU32(
                MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode) == MeterSortMode.Hps
                    ? HealingGreen
                    : PrimaryRateColor(row.IsLocalPlayer)),
            value);
    }

    private float DrawTileJob(
        CombatantRow row,
        Vector2 start,
        float size,
        MeterSettings settings)
    {
        var texture = jobIcons.Get(settings.JobDisplayStyle, row.Job);
        if (texture is not null)
        {
            ImGui.GetWindowDrawList().AddImage(
                texture.GetWrapOrEmpty().Handle,
                start,
                start + new Vector2(size));
            return size;
        }

        var job = JobDisplayFormatter.FormatText(row.Job, settings.JobDisplayStyle);
        MeterBackground.AddText(ImGui.GetWindowDrawList(),
            start + new Vector2(0, 2),
            ImGui.GetColorU32(MeterBackground.Foreground(IceBlue)),
            job);
        return ImGui.CalcTextSize(job).X;
    }

    private MeterColumnLayout BuildColumnLayout(
        float availableWidth,
        MeterColumnWidths widths,
        MeterSettings settings,
        float minimumIdentityWidth)
    {
        var scale = Math.Clamp(settings.FontScale, 0.75f, 1.8f);
        var right = Math.Max(0, availableWidth - (TableRightPadding * scale));
        var preferredTableWidth = CalculateRequiredTableWidth(widths, settings.FontScale);
        var (resolvedIdentityWidth, resolvedHighestDamageWidth) =
            ResolveAdaptiveColumnWidths(
                availableWidth,
                preferredTableWidth,
                widths.Identity,
                minimumIdentityWidth,
                widths.HighestDamage);
        MeterColumn Take(float width, MeterSlotDefinition? slot = null)
        {
            right -= width;
            var column = new MeterColumn(right, width, slot);
            right -= ColumnSpacing * scale;
            return column;
        }

        MeterColumn? rank = null;
        MeterColumn? identity = null;
        MeterColumn? fflogs = null;
        MeterColumn? deaths = null;
        MeterColumn? damagePercent = null;
        MeterColumn? totalDamage = null;
        MeterColumn? totalHealing = null;
        MeterColumn? highestDamage = null;
        MeterColumn? criticalDirectHit = null;
        MeterColumn? directHit = null;
        MeterColumn? criticalHit = null;
        MeterColumn? hps = null;
        MeterColumn? dps = null;
        MeterColumn? rdps = null;
        MeterColumn? encDps = null;
        MeterColumn? extDps = null;

        // Slots are stored left-to-right. Building from the right preserves that order
        // while retaining the compact fixed-column renderer and its stable widths.
        foreach (var slot in settings.ClassicWindow.Slots
                     .Where(static slot => slot.Visible)
                     .Reverse())
        {
            switch (slot.Metric)
            {
                case MeterSlotMetric.Rank when rank is null && widths.Rank is { } value:
                    rank = Take(value, slot);
                    break;
                case MeterSlotMetric.PlayerIdentity when identity is null && widths.Identity is not null:
                    identity = Take(resolvedIdentityWidth, slot);
                    break;
                case MeterSlotMetric.Fflogs when fflogs is null && widths.Fflogs is { } value:
                    fflogs = Take(value, slot);
                    break;
                case MeterSlotMetric.Dps when dps is null && widths.Dps is { } value:
                    dps = Take(value, slot);
                    break;
                case MeterSlotMetric.Rdps when rdps is null && widths.Rdps is { } value:
                    rdps = Take(value, slot);
                    break;
                case MeterSlotMetric.EncDps when encDps is null && widths.EncDps is { } value:
                    encDps = Take(value, slot);
                    break;
                case MeterSlotMetric.ExtDps when extDps is null && widths.ExtDps is { } value:
                    extDps = Take(value, slot);
                    break;
                case MeterSlotMetric.Hps when hps is null && widths.Hps is { } value:
                    hps = Take(value, slot);
                    break;
                case MeterSlotMetric.CriticalHitPercent when criticalHit is null && widths.CriticalHit is { } value:
                    criticalHit = Take(value, slot);
                    break;
                case MeterSlotMetric.DirectHitPercent when directHit is null && widths.DirectHit is { } value:
                    directHit = Take(value, slot);
                    break;
                case MeterSlotMetric.CriticalDirectHitPercent when criticalDirectHit is null && widths.CriticalDirectHit is { } value:
                    criticalDirectHit = Take(value, slot);
                    break;
                case MeterSlotMetric.DamagePercent when damagePercent is null && widths.DamagePercent is { } value:
                    damagePercent = Take(value, slot);
                    break;
                case MeterSlotMetric.TotalDamage when totalDamage is null && widths.TotalDamage is { } value:
                    totalDamage = Take(value, slot);
                    break;
                case MeterSlotMetric.TotalHealing when totalHealing is null && widths.TotalHealing is { } value:
                    totalHealing = Take(value, slot);
                    break;
                case MeterSlotMetric.HighestDamageAction or MeterSlotMetric.HighestDamage
                    when highestDamage is null && widths.HighestDamage is not null:
                    highestDamage = Take(resolvedHighestDamageWidth, slot);
                    break;
                case MeterSlotMetric.Deaths when deaths is null && widths.Deaths is { } value:
                    deaths = Take(value, slot);
                    break;
            }
        }

        // A legacy quick setting may expose a column before its slot exists. Keep it
        // visible on the left until the editor next synchronizes the profile.
        rank ??= widths.Rank is { } rankWidth ? Take(rankWidth) : null;
        identity ??= widths.Identity is not null
            ? Take(resolvedIdentityWidth)
            : null;
        fflogs ??= widths.Fflogs is { } fflogsWidth ? Take(fflogsWidth) : null;
        dps ??= widths.Dps is { } dpsWidth ? Take(dpsWidth) : null;
        rdps ??= widths.Rdps is { } rdpsWidth ? Take(rdpsWidth) : null;
        encDps ??= widths.EncDps is { } encDpsWidth ? Take(encDpsWidth) : null;
        extDps ??= widths.ExtDps is { } extDpsWidth ? Take(extDpsWidth) : null;
        hps ??= widths.Hps is { } hpsWidth ? Take(hpsWidth) : null;
        criticalHit ??= widths.CriticalHit is { } criticalHitWidth ? Take(criticalHitWidth) : null;
        directHit ??= widths.DirectHit is { } directHitWidth ? Take(directHitWidth) : null;
        criticalDirectHit ??= widths.CriticalDirectHit is { } criticalDirectHitWidth ? Take(criticalDirectHitWidth) : null;
        damagePercent ??= widths.DamagePercent is { } damagePercentWidth ? Take(damagePercentWidth) : null;
        totalDamage ??= widths.TotalDamage is { } totalDamageWidth ? Take(totalDamageWidth) : null;
        totalHealing ??= widths.TotalHealing is { } totalHealingWidth ? Take(totalHealingWidth) : null;
        highestDamage ??= widths.HighestDamage is not null
            ? Take(resolvedHighestDamageWidth)
            : null;
        deaths ??= widths.Deaths is { } deathsWidth ? Take(deathsWidth) : null;
        return new MeterColumnLayout(
            rank,
            identity,
            fflogs,
            dps,
            rdps,
            encDps,
            extDps,
            hps,
            criticalHit,
            directHit,
            criticalDirectHit,
            damagePercent,
            totalDamage,
            totalHealing,
            highestDamage,
            deaths);
    }

    private MeterColumnWidths MeasureColumnWidths(
        IReadOnlyList<CombatantRow> rows,
        MeterSettings settings,
        bool showFflogs)
    {
        var scale = Math.Clamp(settings.FontScale, 0.75f, 1.8f);
        var fontSize = ImGui.GetFontSize();
        var lang = text.Language;
        var mask =
            (showFflogs ? 1 << 0 : 0) |
            (settings.ShowRank ? 1 << 1 : 0) |
            (settings.ShowPlayerName ? 1 << 2 : 0) |
            (settings.ShowJob ? 1 << 3 : 0) |
            (settings.ShowDps ? 1 << 4 : 0) |
            (settings.ShowRdps ? 1 << 5 : 0) |
            (settings.ShowEncDps ? 1 << 6 : 0) |
            (settings.ShowExtDps ? 1 << 7 : 0) |
            (settings.ShowHps ? 1 << 8 : 0) |
            (settings.ShowCriticalHitRate ? 1 << 9 : 0) |
            (settings.ShowDirectHitRate ? 1 << 10 : 0) |
            (settings.ShowCriticalDirectHitRate ? 1 << 11 : 0) |
            (settings.ShowDamagePercent ? 1 << 12 : 0) |
            (settings.ShowHighestDamage ? 1 << 13 : 0) |
            (settings.ShowDeaths ? 1 << 14 : 0);

        if (cachedWidths is not null &&
            ReferenceEquals(cachedWidthsRows, rows) &&
            cachedWidthsMask == mask &&
            cachedWidthsFontScale == scale &&
            cachedWidthsFontSize == fontSize &&
            cachedWidthsLanguage == lang)
        {
            return cachedWidths;
        }

        float StableWidth(float nominalWidth, string header, IEnumerable<string> values)
            => ResolveStableColumnWidth(
                nominalWidth,
                scale,
                ImGui.CalcTextSize(header).X,
                values.Select(value => ImGui.CalcTextSize(value).X)
                    .DefaultIfEmpty(0)
                    .Max(),
                fontSize * 0.3f);
        // The two columns whose text is shortened to fit, so their nominal width is what is read.
        // It has to follow Dalamud's global font scale as well as the meter's own.
        var textScale = Math.Max(1, fontSize / DesignLineHeight / scale);

        var measured = new MeterColumnWidths(
            settings.ShowRank
                ? StableWidth(RankColumnWidth, "#", rows.Select(static row => GetFormattedRow(row).Rank))
                : null,
            settings.ShowPlayerName || settings.ShowJob
                ? Math.Min(
                    240 * scale * textScale,
                    StableWidth(
                        IdentityColumnWidth * textScale,
                        text.Get("职业 / ID", "Job / ID"),
                        rows.Select(static row => GetFormattedRow(row).IdentityMeasure)))
                : null,
            showFflogs
                ? StableWidth(FflogsColumnWidth, "FFLogs", ["100", "--"])
                : null,
            settings.ShowDps
                ? StableWidth(
                    RateColumnWidth,
                    "DPS",
                    rows.Select(static row => GetFormattedRow(row).PersonalDps))
                : null,
            settings.ShowRdps
                ? StableWidth(
                    RateColumnWidth,
                    "rDPS",
                    rows.Select(static row => GetFormattedRow(row).Rdps))
                : null,
            settings.ShowEncDps
                ? StableWidth(
                    RateColumnWidth,
                    "EncDPS",
                    rows.Select(static row => GetFormattedRow(row).EncDps))
                : null,
            settings.ShowExtDps
                ? StableWidth(
                    RateColumnWidth,
                    "ExtDPS",
                    rows.Select(static row => GetFormattedRow(row).ExtDps))
                : null,
            settings.ShowHps
                ? StableWidth(RateColumnWidth, "HPS", rows.Select(static row => GetFormattedRow(row).Hps))
                : null,
            settings.ShowCriticalHitRate
                ? StableWidth(
                    HitRateColumnWidth,
                    text.Get("暴击", "CRIT"),
                    rows.Select(static row => GetFormattedRow(row).CriticalHit))
                : null,
            settings.ShowDirectHitRate
                ? StableWidth(
                    HitRateColumnWidth,
                    text.Get("直击", "DH"),
                    rows.Select(static row => GetFormattedRow(row).DirectHit))
                : null,
            settings.ShowCriticalDirectHitRate
                ? StableWidth(
                    HitRateColumnWidth,
                    text.Get("直暴", "CDH"),
                    rows.Select(static row => GetFormattedRow(row).CriticalDirectHit))
                : null,
            settings.ShowDamagePercent
                ? StableWidth(
                    DamagePercentColumnWidth,
                    text.Get("占比", "DMG%"),
                    rows.Select(static row => GetFormattedRow(row).DamagePercent))
                : null,
            null,
            null,
            settings.ShowHighestDamage
                // Full action names remain available through the row tooltip; reserving
                // them here would force a permanent horizontal scrollbar.
                ? StableWidth(
                    HighestDamageColumnWidth * textScale,
                    text.Get("最高伤害", "Max hit"),
                    [])
                : null,
            settings.ShowDeaths
                ? StableWidth(
                    DeathsColumnWidth,
                    text.Get("死亡", "KO"),
                    rows.Select(static row => GetFormattedRow(row).Deaths))
                : null);

        cachedWidthsRows = rows;
        cachedWidthsMask = mask;
        cachedWidthsFontScale = scale;
        cachedWidthsFontSize = fontSize;
        cachedWidthsLanguage = lang;
        cachedWidths = measured;
        return measured;
    }

    private float MeasureMinimumIdentityColumnWidth(MeterSettings settings)
    {
        var width = 6f;
        if (settings.ShowJob)
        {
            if (JobDisplayFormatter.UsesIcon(settings.JobDisplayStyle))
            {
                width += CalculateJobIconSize(
                    CalculateCombatantRowHeight(ImGui.GetTextLineHeightWithSpacing()),
                    ImGui.GetTextLineHeight()) + 7;
            }
            else
            {
                var jobSample = settings.JobDisplayStyle == JobDisplayStyle.ChineseAbbreviation
                    ? "白魔"
                    : "WHM";
                width += Math.Max(35, ImGui.CalcTextSize(jobSample).X + 10) + 8;
            }
        }

        if (settings.ShowPlayerName)
        {
            width += ImGui.CalcTextSize(text.Get("杰克...", "Ja...")).X;
        }
        return width;
    }

    private void DrawTableHeader(
        MeterColumnLayout layout,
        MeterSettings settings,
        MeterPreviewInteraction? previewInteraction)
    {
        var headerHeight = Math.Max(22, ImGui.GetTextLineHeightWithSpacing() + 4);
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("meter-column-header", new Vector2(width, headerHeight));

        var drawList = ImGui.GetWindowDrawList();
        var end = start + new Vector2(width, headerHeight);
        drawList.AddRectFilled(
            start,
            end,
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow,
                new Vector4(NavyRaised.X, NavyRaised.Y, NavyRaised.Z, 0.78f))),
            4);
        drawList.AddLine(
            new Vector2(start.X, end.Y),
            new Vector2(end.X, end.Y),
            ImGui.GetColorU32(new Vector4(Gold.X, Gold.Y, Gold.Z, 0.55f)));

        var color = ImGui.GetColorU32(MeterBackground.Muted(new Vector4(0.70f, 0.74f, 0.80f, 1)));
        var lineY = start.Y + (headerHeight - ImGui.GetTextLineHeight()) * 0.5f;
        void DrawColumnHeader(
            string label,
            MeterColumn column,
            MeterSlotAlignment alignment = MeterSlotAlignment.Right)
        {
            var fittedLabel = TrimToWidth(label, Math.Max(1, column.Width - 6));
            var size = ImGui.CalcTextSize(fittedLabel);
            var columnStart = new Vector2(start.X + column.Offset, start.Y);
            var columnEnd = new Vector2(columnStart.X + column.Width, end.Y);
            previewInteraction?.Observe(column.Slot, columnStart, columnEnd, drawList);
            var columnX = columnStart.X + ResolveColumnTextOffset(
                column.Width,
                size.X,
                alignment);
            MeterBackground.AddText(drawList, new Vector2(columnX, lineY), color, fittedLabel);
        }

        if (layout.Rank is { } rank)
        {
            DrawColumnHeader("#", rank, MeterSlotAlignment.Left);
        }
        if (layout.Identity is { } identity)
        {
            DrawColumnHeader(text.Get("职业 / ID", "Job / ID"), identity, MeterSlotAlignment.Left);
        }
        if (layout.Fflogs is { } fflogs)
        {
            DrawColumnHeader("FFLogs", fflogs);
        }
        if (layout.Dps is { } dps)
        {
            DrawColumnHeader("DPS", dps);
        }
        if (layout.Rdps is { } rdps)
        {
            DrawColumnHeader("rDPS", rdps);
        }
        if (layout.EncDps is { } encDps)
        {
            DrawColumnHeader("EncDPS", encDps);
        }
        if (layout.ExtDps is { } extDps)
        {
            DrawColumnHeader("ExtDPS", extDps);
        }
        if (layout.Hps is { } hps)
        {
            DrawColumnHeader("HPS", hps);
        }
        if (layout.CriticalHit is { } criticalHit)
        {
            DrawColumnHeader(text.Get("暴击", "CRIT"), criticalHit);
        }
        if (layout.DirectHit is { } directHit)
        {
            DrawColumnHeader(text.Get("直击", "DH"), directHit);
        }
        if (layout.CriticalDirectHit is { } criticalDirectHit)
        {
            DrawColumnHeader(text.Get("直暴", "CDH"), criticalDirectHit);
        }
        if (layout.DamagePercent is { } damagePercent)
        {
            DrawColumnHeader(text.Get("占比", "DMG%"), damagePercent);
        }
        if (layout.TotalDamage is { } totalDamage)
        {
            DrawColumnHeader(text.Get("总伤害", "Damage"), totalDamage);
        }
        if (layout.TotalHealing is { } totalHealing)
        {
            DrawColumnHeader(text.Get("总治疗", "Healing"), totalHealing);
        }
        if (layout.HighestDamage is { } highestDamage)
        {
            // The action-and-value field reads as one visual unit, so its header and
            // clipped row values share a centered axis while numeric metrics stay right-aligned.
            DrawColumnHeader(
                text.Get("最高伤害", "Max hit"),
                highestDamage,
                MeterSlotAlignment.Center);
        }
        if (layout.Deaths is { } deaths)
        {
            DrawColumnHeader(text.Get("死亡", "KO"), deaths);
        }

        var rdpsHovered = layout.Rdps is { } rdpsColumn && ImGui.IsMouseHoveringRect(
            new Vector2(start.X + rdpsColumn.Offset, start.Y),
            new Vector2(start.X + rdpsColumn.Offset + rdpsColumn.Width, end.Y));
        if (rdpsHovered)
        {
            DactUi.Tooltip(text.Get(
                "rDPS（预估）\n基于本地战斗事件与团队增益归因实时估算的团队贡献伤害。结果仅供参考，可能因游戏版本、战斗事件状态及统计口径产生少量差异。",
                "rDPS (estimated)\nReal-time raid-contribution damage estimated from local combat events and party buffs. Results are informational and may vary slightly with game versions, event state, and statistical conventions."));
        }
        else if (layout.Fflogs is { } fflogsColumn && ImGui.IsMouseHoveringRect(
                     new Vector2(start.X + fflogsColumn.Offset, start.Y),
                     new Vector2(start.X + fflogsColumn.Offset + fflogsColumn.Width, end.Y)))
        {
            var reference = fflogsEstimateService.ReferenceSnapshot;
            var updated = reference.LatestDataUpdatedAt is { } date
                ? date.ToLocalTime().ToString("yyyy/MM/dd")
                : "--";
            DactUi.Tooltip(text.Format(
                $"DPS Parse 预估\n根据本场实际 DPS 与当前 FFLogs 同职业、同副本、同分区的 DPS 分布估算。\nFFLogs 数据更新于：{updated}",
                $"Estimated DPS Parse\nEstimated from this encounter's actual DPS and the current FFLogs DPS distribution for the same job, encounter, and partition.\nFFLogs data updated: {updated}"));
        }
    }

    private void DrawCombatantRow(
        CombatantRow row,
        double maximumScore,
        Encounter encounter,
        MeterSettings settings,
        MeterColumnLayout layout,
        FflogsEstimate? estimate,
        MeterPreviewInteraction? previewInteraction)
    {
        var formatted = GetFormattedRow(row);
        var rowHeight = CalculateCombatantRowHeight(ImGui.GetTextLineHeightWithSpacing());
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var end = start + new Vector2(width, rowHeight);
        ImGui.InvisibleButton(formatted.ButtonId, new Vector2(width, rowHeight));
        if (onInspectCombatant is not null &&
            previewInteraction is null &&
            !ShouldPassMouseInputThrough(settings) &&
            ImGui.BeginPopupContextItem($"meter-row-ctx-{row.Id}"))
        {
            if (ImGui.MenuItem(text.Get("查看技能与承伤明细", "Inspect skills & damage taken")))
            {
                onInspectCombatant(row.Id, CombatDrilldownTab.OutgoingDamage);
            }
            if (ImGui.MenuItem(text.Get("查看治疗与过量明细", "Inspect healing & overheal")))
            {
                onInspectCombatant(row.Id, CombatDrilldownTab.OutgoingHealing);
            }
            if (ImGui.MenuItem(text.Get("查看死亡回放", "Inspect death recap")))
            {
                onInspectCombatant(row.Id, CombatDrilldownTab.DeathRecap);
            }
            ImGui.Separator();
            MeterQuickActions.DrawExportMenuItems(
                encounter,
                settings,
                text,
                localizeZoneName,
                onSendToChat,
                ShowQuickFeedback);
            ImGui.EndPopup();
        }

        var drawList = ImGui.GetWindowDrawList();
        var hovered = ImGui.IsItemHovered();
        drawList.AddRectFilled(
            start,
            end,
            ImGui.GetColorU32(MeterBackground.Fill(settings.ClassicWindow,
                hovered ? NavyHover : NavyRaised)),
            5);

        var sortMode = MeterSortModeOptions.Normalize(settings.ClassicWindow.SortMode);
        var jobColor = JobColor(row.Job);
        var ratio = (float)Math.Clamp(
            Score(row, sortMode, settings.ClassicWindow.DpsSortMetric) / maximumScore,
            0,
            1);
        var configuredLocalColor = settings.LocalPlayerColor;
        var barColor = row.IsLocalPlayer
            ? new Vector4(
                configuredLocalColor.X,
                configuredLocalColor.Y,
                configuredLocalColor.Z,
                Math.Clamp(configuredLocalColor.W, 0.12f, 0.65f))
            : new Vector4(jobColor.X, jobColor.Y, jobColor.Z, 0.20f);
        drawList.AddRectFilled(
            start,
            new Vector2(start.X + width * ratio, end.Y),
            ImGui.GetColorU32(MeterBackground.Bar(settings.ClassicWindow, barColor)),
            5);
        if (row.IsLocalPlayer)
        {
            var borderColor = new Vector4(
                configuredLocalColor.X,
                configuredLocalColor.Y,
                configuredLocalColor.Z,
                0.95f);
            drawList.AddRect(start, end, ImGui.GetColorU32(borderColor), 5, ImDrawFlags.None, 1.5f);
        }

        var isLimitBreak = MeterService.IsLimitBreak(row.Id, row.Name);
        var combatant = ResolveEncounterCombatant(encounter, row.Id);
        var displayName = isLimitBreak
            ? LimitBreakDisplayName
            : combatant is null
                ? row.Name
                : PlayerIdentityFormatter.Format(combatant, encounter.Combatants, settings, text);

        float DrawJob(float currentX, float textY)
        {
            if (!settings.ShowJob)
            {
                return currentX;
            }

            if (isLimitBreak)
            {
                var limitBreakTexture = jobIcons.GetLimitBreak();
                if (limitBreakTexture is not null)
                {
                    var iconSize = CalculateJobIconSize(rowHeight, ImGui.GetTextLineHeight());
                    var iconTop = start.Y + (rowHeight - iconSize) * 0.5f;
                    var wrap = limitBreakTexture.GetWrapOrEmpty();
                    drawList.AddImage(
                        wrap.Handle,
                        new Vector2(currentX, iconTop),
                        new Vector2(currentX + iconSize, iconTop + iconSize));
                    return currentX + iconSize + 7;
                }

                MeterBackground.AddText(drawList,
                    new Vector2(currentX, textY),
                    ImGui.GetColorU32(MeterBackground.Foreground(Gold)),
                    "LB");
                return currentX + ImGui.CalcTextSize("LB").X + 7;
            }

            var texture = jobIcons.Get(settings.JobDisplayStyle, row.Job);
            if (texture is not null)
            {
                var iconSize = CalculateJobIconSize(rowHeight, ImGui.GetTextLineHeight());
                var iconTop = start.Y + (rowHeight - iconSize) * 0.5f;
                var wrap = texture.GetWrapOrEmpty();
                drawList.AddImage(
                    wrap.Handle,
                    new Vector2(currentX, iconTop),
                    new Vector2(currentX + iconSize, iconTop + iconSize));
                return currentX + iconSize + 7;
            }

            var job = JobDisplayFormatter.FormatText(row.Job, settings.JobDisplayStyle);
            var jobSize = ImGui.CalcTextSize(job);
            var badgeSize = new Vector2(
                Math.Max(35, jobSize.X + 10),
                ImGui.GetTextLineHeight() + 4);
            drawList.AddRectFilled(
                new Vector2(currentX, textY - 1),
                new Vector2(currentX, textY - 1) + badgeSize,
                ImGui.GetColorU32(MeterBackground.Bar(settings.ClassicWindow,
                    new Vector4(jobColor.X, jobColor.Y, jobColor.Z, 0.55f))),
                4);
            MeterBackground.AddText(drawList,
                new Vector2(currentX + (badgeSize.X - jobSize.X) * 0.5f, textY + 1),
                ImGui.GetColorU32(MeterBackground.CurrentText),
                job);
            return currentX + badgeSize.X + 8;
        }

        var lineY = start.Y + (rowHeight - ImGui.GetTextLineHeight()) * 0.5f;

        void DrawColumn(
            string value,
            MeterColumn column,
            Vector4 color,
            MeterSlotAlignment alignment = MeterSlotAlignment.Right)
        {
            var size = ImGui.CalcTextSize(value);
            var columnX = start.X + column.Offset + ResolveColumnTextOffset(
                column.Width,
                size.X,
                alignment);
            MeterBackground.AddText(drawList, new Vector2(columnX, lineY), ImGui.GetColorU32(color), value);
            previewInteraction?.Observe(
                column.Slot,
                new Vector2(start.X + column.Offset, start.Y),
                new Vector2(start.X + column.Offset + column.Width, end.Y),
                drawList,
                highlightSelection: false);
        }

        void DrawHighestDamageColumn(MeterColumn column)
        {
            var compact = column.Slot?.UseCompactHighestDamage ?? true;
            var color = HighestDamageColor;
            if (row.HighestDamage <= 0 || string.IsNullOrWhiteSpace(row.HighestDamageAction))
            {
                DrawColumn(
                    FormatHighestDamage(row, compact),
                    column,
                    color,
                    MeterSlotAlignment.Center);
                return;
            }

            var amount = FormatHighestDamageAmount(row.HighestDamage, compact);
            var amountWidth = ImGui.CalcTextSize(amount).X;
            var gap = ImGui.CalcTextSize(" ").X;
            var maximumActionWidth = Math.Max(
                1,
                column.Width - amountWidth - gap - SyntheticBoldOffset);
            var action = TrimToWidth(row.HighestDamageAction, maximumActionWidth);
            var actionWidth = ImGui.CalcTextSize(action).X;
            var groupWidth = actionWidth + SyntheticBoldOffset + gap + amountWidth;
            var groupX = start.X + column.Offset + ResolveColumnTextOffset(
                column.Width,
                groupWidth,
                MeterSlotAlignment.Center);
            var packedColor = ImGui.GetColorU32(color);

            DrawBoldText(drawList, new Vector2(groupX, lineY), packedColor, action);
            MeterBackground.AddText(drawList,
                new Vector2(groupX + actionWidth + SyntheticBoldOffset + gap, lineY),
                packedColor,
                amount);
            previewInteraction?.Observe(
                column.Slot,
                new Vector2(start.X + column.Offset, start.Y),
                new Vector2(start.X + column.Offset + column.Width, end.Y),
                drawList,
                highlightSelection: false);
        }

        var highestDamageHovered = false;

        if (layout.Rank is { } rankColumn)
        {
            DrawColumn(
                formatted.Rank,
                rankColumn,
                MeterBackground.Muted(new Vector4(0.68f, 0.71f, 0.76f, 1)));
        }
        if (layout.Identity is { } identity)
        {
            var identityStart = start.X + identity.Offset + 3;
            var identityTextX = DrawJob(identityStart, lineY);
            if (settings.ShowPlayerName)
            {
                var availableNameWidth = Math.Max(
                    12,
                    start.X + identity.Offset + identity.Width - identityTextX - 3);
                var fittedName = TrimToWidth(displayName, availableNameWidth);
                MeterBackground.AddText(drawList,
                    new Vector2(identityTextX, lineY),
                    ImGui.GetColorU32(MeterBackground.Foreground(row.IsLocalPlayer || isLimitBreak ? Gold : MeterBackground.CurrentText)),
                    fittedName);
                if (!string.Equals(fittedName, displayName, StringComparison.Ordinal) &&
                    ImGui.IsMouseHoveringRect(
                        new Vector2(start.X + identity.Offset, start.Y),
                        new Vector2(start.X + identity.Offset + identity.Width, end.Y)))
                {
                    DactUi.Tooltip(displayName);
                }
            }
            previewInteraction?.Observe(
                identity.Slot,
                new Vector2(start.X + identity.Offset, start.Y),
                new Vector2(start.X + identity.Offset + identity.Width, end.Y),
                drawList,
                highlightSelection: false);
        }

        if (layout.Deaths is { } deaths)
        {
            DrawColumn(formatted.Deaths, deaths, new Vector4(0.78f, 0.80f, 0.84f, 1));
        }
        if (layout.DamagePercent is { } damagePercent)
        {
            DrawColumn(
                formatted.DamagePercent,
                damagePercent,
                MeterBackground.Muted(new Vector4(0.72f, 0.78f, 0.84f, 1)));
        }
        if (layout.TotalDamage is { } totalDamage)
        {
            DrawColumn(
                formatted.TotalDamage,
                totalDamage,
                new Vector4(0.86f, 0.78f, 0.58f, 1));
        }
        if (layout.TotalHealing is { } totalHealing)
        {
            DrawColumn(
                formatted.TotalHealing,
                totalHealing,
                new Vector4(0.48f, 0.84f, 0.62f, 1));
        }
        if (layout.HighestDamage is { } highestDamage)
        {
            DrawHighestDamageColumn(highestDamage);
            highestDamageHovered = ImGui.IsMouseHoveringRect(
                new Vector2(start.X + highestDamage.Offset, start.Y),
                new Vector2(start.X + highestDamage.Offset + highestDamage.Width, end.Y));
            if (highestDamageHovered && row.HighestDamage > 0)
            {
                DactUi.Tooltip(text.Format(
                    $"最高单次：{row.HighestDamageAction} {row.HighestDamage:N0}",
                    $"Highest hit: {row.HighestDamageAction} {row.HighestDamage:N0}"));
            }
        }
        if (layout.CriticalHit is { } criticalHit)
        {
            DrawColumn(
                formatted.CriticalHit,
                criticalHit,
                new Vector4(0.82f, 0.68f, 0.92f, 1));
        }
        if (layout.DirectHit is { } directHit)
        {
            DrawColumn(
                formatted.DirectHit,
                directHit,
                new Vector4(0.52f, 0.78f, 0.92f, 1));
        }
        if (layout.CriticalDirectHit is { } criticalDirectHit)
        {
            DrawColumn(
                formatted.CriticalDirectHit,
                criticalDirectHit,
                new Vector4(0.95f, 0.62f, 0.45f, 1));
        }
        if (layout.Hps is { } hps)
        {
            DrawColumn(formatted.Hps, hps, new Vector4(0.48f, 0.84f, 0.62f, 1));
        }
        if (layout.Dps is { } dps)
        {
            DrawColumn(formatted.PersonalDps, dps, PrimaryRateColor(row.IsLocalPlayer));
        }
        if (layout.Rdps is { } rdps)
        {
            DrawColumn(formatted.Rdps, rdps, PrimaryRateColor(row.IsLocalPlayer));
        }
        if (layout.EncDps is { } encDps)
        {
            DrawColumn(formatted.EncDps, encDps, PrimaryRateColor(row.IsLocalPlayer));
        }
        if (layout.ExtDps is { } extDps)
        {
            DrawColumn(formatted.ExtDps, extDps, PrimaryRateColor(row.IsLocalPlayer));
        }
        if (layout.Fflogs is { } fflogsColumn)
        {
            DrawColumn(
                isLimitBreak
                    ? string.Empty
                    : estimate is null ? "--" : estimate.Score.ToString(),
                fflogsColumn,
                estimate?.Color ?? new Vector4(0.66f, 0.69f, 0.74f, 1));
        }

        if (estimate is not null && hovered && !highestDamageHovered)
        {
            DactUi.Tooltip(text.Format(
                $"DPS Parse 预估：{estimate.Score}\n根据本场实际 DPS 与当前 FFLogs 同职业、同副本、同分区的 DPS 分布估算。\nFFLogs 数据更新于：{estimate.DataUpdatedAt.ToLocalTime():yyyy/MM/dd}",
                $"Estimated DPS Parse: {estimate.Score}\nEstimated from this encounter's actual DPS and the current FFLogs DPS distribution for the same job, encounter, and partition.\nFFLogs data updated: {estimate.DataUpdatedAt.ToLocalTime():yyyy/MM/dd}"));
        }
    }

    internal static string FormatCompactNumber(long value)
        => Math.Abs(value) switch
        {
            >= 1_000_000_000 => $"{value / 1_000_000_000d:0.##}b",
            >= 1_000_000 => $"{value / 1_000_000d:0.##}m",
            >= 1_000 => $"{value / 1_000d:0.#}k",
            _ => value.ToString("N0"),
        };

    internal static string FormatHighestDamageAmount(long value, bool compact)
        => compact ? FormatCompactNumber(value) : value.ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    internal static string FormatHighestDamage(CombatantRow row, bool compact = true)
        => row.HighestDamage <= 0
            ? "--"
            : string.IsNullOrWhiteSpace(row.HighestDamageAction)
                ? FormatHighestDamageAmount(row.HighestDamage, compact)
                : $"{row.HighestDamageAction} {FormatHighestDamageAmount(row.HighestDamage, compact)}";

    private static void DrawBoldText(
        ImDrawListPtr drawList,
        Vector2 position,
        uint color,
        string value)
    {
        // Reuse the active table/header font so localized skill names keep identical size
        // and glyph coverage; a subpixel second pass adds weight without a separate font atlas.
        MeterBackground.AddBoldText(drawList, position, color, value, SyntheticBoldOffset);
    }

    internal static float NormalizeBackgroundOpacity(float opacity)
        => float.IsFinite(opacity)
            ? Math.Clamp(opacity, 0, 1)
            : 0.85f;

    internal static Vector4 ApplyBackgroundOpacity(Vector4 color, float opacity)
    {
        color.W *= NormalizeBackgroundOpacity(opacity);
        return color;
    }

    internal static string FormatHitRateValue(double? rate)
        => rate is { } value && double.IsFinite(value)
            ? $"{Math.Clamp(value, 0, 100):N1}%"
            : "--";

    internal static float CalculateCombatantRowHeight(float textLineHeightWithSpacing)
        => Math.Max(28, textLineHeightWithSpacing + 8);

    // The column header, one row and the spacing between them: the smallest list that shows a
    // player without scrolling. The header grows with the font, so this is not a constant.
    internal static float CalculateSingleRowListHeight(float textLineHeightWithSpacing, float itemSpacingY)
        => Math.Max(22, textLineHeightWithSpacing + 4) +
           Math.Max(0, itemSpacingY) +
           CalculateCombatantRowHeight(textLineHeightWithSpacing);

    // Sizes around text. Dalamud's global font scale enlarges the text on top of the meter's own
    // font setting; with fixed sizes the two header lines overlapped from about 150% on. At the
    // default font each returns the size the meter has always had.
    internal static float HeaderSecondLine(float lineHeight)
        => Math.Max(24, MathF.Ceiling(6 + lineHeight));

    internal static float EncounterHeaderHeight(float lineHeight)
        => Math.Max(44, MathF.Ceiling(HeaderSecondLine(lineHeight) + lineHeight + 3));

    internal static float HeaderButtonHeight(float lineHeight)
        => Math.Max(26, MathF.Ceiling(lineHeight + 7));

    internal static float EmptyStateSecondLine(float lineHeight)
        => Math.Max(23, MathF.Ceiling(6 + lineHeight));

    internal static float EmptyStateHeight(float lineHeight)
        => Math.Max(42, MathF.Ceiling(EmptyStateSecondLine(lineHeight) + lineHeight + 2));

    internal static float AllianceTileHeight(float lineHeight)
        => Math.Max(34, MathF.Ceiling(lineHeight + 17));

    // The full header, or the bare drag strip when the header is turned off.
    private static float TopSectionHeight(bool showHeader, float lineHeight)
        => showHeader ? EncounterHeaderHeight(lineHeight) : HeaderButtonHeight(lineHeight);

    internal static float CalculateCompactWindowHeight(
        bool showHeader,
        float textLineHeightWithSpacing,
        float windowPaddingY,
        float itemSpacingY,
        float scrollbarSize,
        bool useHorizontalScroll)
    {
        var topSectionHeight = TopSectionHeight(
            showHeader,
            textLineHeightWithSpacing - Math.Max(0, itemSpacingY));
        var horizontalScrollbarHeight = useHorizontalScroll
            ? Math.Max(0, scrollbarSize)
            : 0;
        return MathF.Ceiling(
            (Math.Max(0, windowPaddingY) * 2) +
            topSectionHeight +
            Math.Max(0, itemSpacingY) +
            CalculateSingleRowListHeight(textLineHeightWithSpacing, itemSpacingY) +
            horizontalScrollbarHeight +
            2);
    }

    internal static float CalculateEmptyStateWindowHeight(
        float windowPaddingY,
        float textLineHeight = DesignLineHeight)
        => MathF.Ceiling(
            (Math.Max(0, windowPaddingY) * 2) +
            EmptyStateHeight(textLineHeight) +
            2);

    internal static float EaseOutCubic(float progress)
    {
        var normalized = Math.Clamp(progress, 0, 1);
        return 1 - MathF.Pow(1 - normalized, 3);
    }

    internal static float CalculateJobIconSize(float rowHeight, float textLineHeight)
        => Math.Min(rowHeight - 4, Math.Max(22, textLineHeight + 4));

    internal static float CalculateMinimumTableWidth(MeterSettings settings, bool showFflogs)
    {
        var width = TableRightPadding * 2;
        var columnCount = 0;

        void Add(bool visible, float columnWidth)
        {
            if (!visible)
            {
                return;
            }

            width += columnWidth;
            columnCount++;
        }

        Add(settings.ShowRank, RankColumnWidth);
        Add(settings.ShowPlayerName || settings.ShowJob, IdentityColumnWidth);
        Add(showFflogs, FflogsColumnWidth);
        Add(settings.ShowDps, RateColumnWidth);
        Add(settings.ShowRdps, RateColumnWidth);
        Add(settings.ShowEncDps, RateColumnWidth);
        Add(settings.ShowExtDps, RateColumnWidth);
        Add(settings.ShowHps, RateColumnWidth);
        Add(settings.ShowCriticalHitRate, HitRateColumnWidth);
        Add(settings.ShowDirectHitRate, HitRateColumnWidth);
        Add(settings.ShowCriticalDirectHitRate, HitRateColumnWidth);
        Add(settings.ShowDamagePercent, DamagePercentColumnWidth);
        Add(settings.ShowHighestDamage, HighestDamageColumnWidth);
        Add(settings.ShowDeaths, DeathsColumnWidth);
        return width + (columnCount * ColumnSpacing);
    }

    private static float CalculateRequiredTableWidth(
        MeterColumnWidths widths,
        float fontScale)
    {
        var scale = Math.Clamp(fontScale, 0.75f, 1.8f);
        var visibleWidths = new float?[]
        {
            widths.Rank,
            widths.Identity,
            widths.Fflogs,
            widths.Dps,
            widths.Rdps,
            widths.EncDps,
            widths.ExtDps,
            widths.Hps,
            widths.CriticalHit,
            widths.DirectHit,
            widths.CriticalDirectHit,
            widths.DamagePercent,
            widths.TotalDamage,
            widths.TotalHealing,
            widths.HighestDamage,
            widths.Deaths,
        }.Where(static width => width is not null)
            .Select(static width => width!.Value)
            .ToArray();
        return ((TableRightPadding * 2) * scale) +
               visibleWidths.Sum() +
               (visibleWidths.Length * ColumnSpacing * scale);
    }

    internal static bool ShouldShowFflogsColumn(bool integrationEnabled, MeterSettings settings)
        => integrationEnabled && settings.ShowFflogs;

    internal static bool ShouldDrawTeamSummary(MeterSettings settings, bool editorPreview = false)
        // The live self card omits totals to stay compact, but the editor must
        // keep enabled summary slots visible and selectable even in self-only mode.
        => !settings.ClassicAllianceView && (editorPreview || !settings.EffectiveClassicCompact);

    internal static TimeSpan ResolveHeaderDuration(Encounter encounter)
    {
        // CombatDuration is the downtime-adjusted damage denominator. The header is a
        // fight clock, so it must keep the wall-clock duration used by HPS and history.
        return encounter.Duration;
    }

    internal static float ResolveStableColumnWidth(
        float nominalWidth,
        float fontScale,
        float headerTextWidth,
        float maximumValueTextWidth,
        float textGap = 0)
        // Text wider than the nominal column fills it, so without the gap it touches its neighbor.
        => Math.Max(
            nominalWidth * Math.Clamp(fontScale, 0.75f, 1.8f),
            Math.Max(
                headerTextWidth + Math.Max(ColumnHeaderHorizontalPadding, textGap),
                maximumValueTextWidth + textGap));

    internal static float ResolveIdentityColumnWidth(
        float availableTableWidth,
        float preferredTableWidth,
        float preferredIdentityWidth,
        float minimumIdentityWidth)
        => Math.Max(
               minimumIdentityWidth,
               preferredIdentityWidth - Math.Max(0, preferredTableWidth - availableTableWidth)) +
           Math.Max(0, availableTableWidth - preferredTableWidth);

    internal static (float Identity, float HighestDamage) ResolveAdaptiveColumnWidths(
        float availableTableWidth,
        float preferredTableWidth,
        float? preferredIdentityWidth,
        float minimumIdentityWidth,
        float? preferredHighestDamageWidth)
    {
        var identity = preferredIdentityWidth is { } identityWidth
            ? Math.Max(
                minimumIdentityWidth,
                identityWidth - Math.Max(0, preferredTableWidth - availableTableWidth))
            : 0;
        var highestDamage = preferredHighestDamageWidth ?? 0;
        var extra = Math.Max(0, availableTableWidth - preferredTableWidth);
        if (preferredHighestDamageWidth is not null)
        {
            // Preserve the established wide-window ratio; the nominal eight-pixel reduction
            // should not compound into a larger change as the window grows.
            var highestDamageShare = preferredIdentityWidth is null ? extra : extra * 0.6f;
            highestDamage += highestDamageShare;
            identity += extra - highestDamageShare;
        }
        else
        {
            identity += extra;
        }
        return (identity, highestDamage);
    }

    internal static float ResolveColumnTextOffset(
        float columnWidth,
        float textWidth,
        MeterSlotAlignment alignment)
        => alignment switch
        {
            MeterSlotAlignment.Left => 3,
            MeterSlotAlignment.Center => Math.Max(0, (columnWidth - textWidth) * 0.5f),
            _ => Math.Max(0, columnWidth - textWidth),
        };

    internal static bool ShouldEnableHorizontalScroll(float availableWidth, float requiredWidth)
        => requiredWidth > availableWidth + 1;

    internal static IReadOnlyList<CombatantRow> SelectVisibleRows(
        IReadOnlyList<CombatantRow> rows,
        bool compactMode)
        => compactMode
            ? rows.Where(static row => row.IsLocalPlayer).ToArray()
            : rows;

    private static double Score(
        CombatantRow row,
        MeterSortMode mode,
        DpsMetric dpsMetric) => mode switch
    {
        MeterSortMode.Hps => row.Hps,
        _ => MeterSlotPresentation.DpsScore(row, dpsMetric),
    };

    internal static Vector4 PrimaryRateColor(bool isLocalPlayer)
        => isLocalPlayer ? LocalRateBright : IceBlue;

    private readonly record struct MeterColumn(
        float Offset,
        float Width,
        MeterSlotDefinition? Slot);

    private sealed record MeterColumnWidths(
        float? Rank,
        float? Identity,
        float? Fflogs,
        float? Dps,
        float? Rdps,
        float? EncDps,
        float? ExtDps,
        float? Hps,
        float? CriticalHit,
        float? DirectHit,
        float? CriticalDirectHit,
        float? DamagePercent,
        float? TotalDamage,
        float? TotalHealing,
        float? HighestDamage,
        float? Deaths);

    private sealed record MeterColumnLayout(
        MeterColumn? Rank,
        MeterColumn? Identity,
        MeterColumn? Fflogs,
        MeterColumn? Dps,
        MeterColumn? Rdps,
        MeterColumn? EncDps,
        MeterColumn? ExtDps,
        MeterColumn? Hps,
        MeterColumn? CriticalHit,
        MeterColumn? DirectHit,
        MeterColumn? CriticalDirectHit,
        MeterColumn? DamagePercent,
        MeterColumn? TotalDamage,
        MeterColumn? TotalHealing,
        MeterColumn? HighestDamage,
        MeterColumn? Deaths);

    internal static Vector4 JobColor(string job)
    {
        var normalized = job.Trim().ToUpperInvariant();
        if (normalized is "PLD" or "WAR" or "DRK" or "GNB") return new Vector4(0.28f, 0.52f, 0.84f, 1);
        if (normalized is "WHM" or "SCH" or "AST" or "SGE") return new Vector4(0.32f, 0.70f, 0.48f, 1);
        if (normalized is "MNK" or "DRG" or "NIN" or "SAM" or "RPR" or "VPR") return new Vector4(0.82f, 0.34f, 0.34f, 1);
        if (normalized is "BRD" or "MCH" or "DNC") return new Vector4(0.76f, 0.58f, 0.28f, 1);
        if (normalized is "BLM" or "SMN" or "RDM" or "PCT" or "BLU") return new Vector4(0.60f, 0.42f, 0.78f, 1);
        return IceBlue;
    }

    private static string TrimToWidth(string value, float maximumWidth)
    {
        if (string.IsNullOrEmpty(value) || ImGui.CalcTextSize(value).X <= maximumWidth)
        {
            return value;
        }

        const string ellipsis = "...";
        var length = value.Length;
        while (length > 1 && ImGui.CalcTextSize(value[..length] + ellipsis).X > maximumWidth)
        {
            length--;
        }
        return value[..length] + ellipsis;
    }

    public override void OnClose()
    {
        configuration.Meter.IsVisible = false;
        saveConfiguration();
    }

    private static string FormatDuration(TimeSpan duration)
        => $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";

    private static string PrimaryRateLabel(MeterSortMode sortMode, MeterSettings settings)
        => sortMode == MeterSortMode.Hps
            ? "HPS"
            : settings.DpsMetric switch
            {
                DpsMetric.Rdps => "rDPS",
                DpsMetric.EncDps => "eDPS",
                DpsMetric.ExtDps => "ExtDPS",
                _ => "DPS",
            };

    private readonly struct FontScaleScope : IDisposable
    {
        public FontScaleScope(float scale)
        {
            ImGui.SetWindowFontScale(Math.Clamp(scale, 0.75f, 1.8f));
        }

        public void Dispose() => ImGui.SetWindowFontScale(1);
    }
}
