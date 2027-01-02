using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;
using System.Numerics;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Meter;

public sealed partial class HorizontalMeterWindow : Window
{
    // The classic meter's colours, so switching the template does not change what a colour means.
    private static readonly Vector4 Gold = MeterWindow.Gold;
    private static readonly Vector4 Frame = MeterWindow.Frame;
    private static readonly Vector4 IceBlue = MeterWindow.IceBlue;
    private static readonly Vector4 DefaultMuted = new(0.68f, 0.72f, 0.77f, 1);
    private static Vector4 Muted => MeterBackground.Muted(DefaultMuted);
    private readonly MeterService meterService;
    private readonly PluginConfiguration configuration;
    private readonly UiText text;
    private readonly WindowDragController headerDrag = new();
    private readonly JobIconTextureSet jobIcons;
    private readonly Action saveConfiguration;
    private readonly Action<string?, CombatDrilldownTab>? onInspectCombatant;
    private readonly Func<uint?, string, string>? localizeZoneName;
    private readonly Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat;
    private readonly Action? onOpenHistoryPage;
    private string? contextMenuCombatantId;
    private string? quickFeedbackText;
    private long quickFeedbackExpiresAt;
    private bool locateOnNextDraw;
    private long locatePreviewExpiresAt;
    private bool pointerInside;
    private CombatantRow? cardUnderPointer;
    // Measured by the last frame; the window is exactly this tall. Until then, one plain bar.
    private float contentHeight = 40;
    private float lastWidth;
    private float previewCardsHeight = 100;
    private float previewBarHeight = 30;
    private bool resizing;

    public HorizontalMeterWindow(
        MeterService meterService,
        PluginConfiguration configuration,
        UiText text,
        JobIconTextureSet jobIcons,
        Action saveConfiguration,
        Action<string?, CombatDrilldownTab>? onInspectCombatant = null,
        Func<uint?, string, string>? localizeZoneName = null,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat = null,
        Action? onOpenHistoryPage = null)
        : base("横版战斗统计###DalamudActCompatHorizontalMeter")
    {
        this.meterService = meterService;
        this.configuration = configuration;
        this.text = text;
        this.jobIcons = jobIcons;
        this.saveConfiguration = saveConfiguration;
        this.onInspectCombatant = onInspectCombatant;
        this.localizeZoneName = localizeZoneName;
        this.onSendToChat = onSendToChat;
        this.onOpenHistoryPage = onOpenHistoryPage;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
    }

    private MeterWindowProfile Profile => configuration.Meter.HorizontalWindow;

    private string? windowTitleLanguage;

    public override bool DrawConditions()
    {
        if (!configuration.Meter.IsVisible || !Profile.IsEnabled)
        {
            return false;
        }

        var lang = text.Language;
        if (windowTitleLanguage != lang)
        {
            windowTitleLanguage = lang;
            WindowName = text.Get(
                "横版战斗统计###DalamudActCompatHorizontalMeter",
                "Horizontal Combat Meter###DalamudActCompatHorizontalMeter");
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

    /// <summary>
    /// This meter is see-through by default, so nothing shows how far it reaches although it takes
    /// the mouse over all of it. Its extent is visible whenever that matters: while it can be moved,
    /// while the pointer is on a locked one, while its layout is edited and right after locating it.
    /// A locked meter the mouse passes through stays a clean overlay.
    /// </summary>
    private bool ShowsExtent
        => !Profile.IsLocked || Profile.IsEditing || pointerInside || Environment.TickCount64 < locatePreviewExpiresAt;

    public override void PreDraw()
    {
        var canDrag = !Profile.IsLocked && !locateOnNextDraw;
        var viewport = ImGui.GetMainViewport();
        if (locateOnNextDraw)
        {
            ImGui.SetNextWindowPos(
                viewport.Pos + (viewport.Size * 0.42f),
                ImGuiCond.Always,
                new Vector2(0.5f));
            locateOnNextDraw = false;
        }
        else
        {
            // Top centre, where ACT's horizontal overlays usually sit.
            ImGui.SetNextWindowPos(
                viewport.Pos + new Vector2(viewport.Size.X * 0.5f, 8), ImGuiCond.FirstUseEver, new Vector2(0.5f, 0));
            ImGui.SetNextWindowSize(new Vector2(Math.Min(1200, viewport.Size.X * 0.7f), contentHeight), ImGuiCond.FirstUseEver);
        }
        // The player sets the width, the content the height: a taller window would be an invisible
        // area that still takes the mouse. Heights saved by older versions shrink to fit here too.
        ImGui.SetNextWindowSizeConstraints(new Vector2(MinimumWidth, contentHeight), new Vector2(float.MaxValue, contentHeight));

        headerDrag.PrepareNextWindow(canDrag);
        Flags = ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoScrollWithMouse;
        if (Profile.IsLocked)
        {
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        }
        if (PassesMouseThrough)
        {
            Flags |= ImGuiWindowFlags.NoInputs;
        }

        // Paint once at the window level; transparent children avoid stacking
        // opacity when the user chooses a translucent background.
        ImGui.SetNextWindowBgAlpha(MeterWindow.NormalizeBackgroundOpacity(Profile.BackgroundOpacity));
        MeterBackground.PushText(Profile, cards: true);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, MeterBackground.Color(Profile));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        // Not scaled by the background opacity: a transparent panel is the one that needs its edge.
        var showsExtent = ShowsExtent;
        ImGui.PushStyleColor(ImGuiCol.Border, showsExtent ? Frame : Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Frame);
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, Gold);
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive, Gold);
        ImGui.PushStyleColor(ImGuiCol.SeparatorActive, Gold);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, showsExtent ? 1 : 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 7);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Padding);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(8);
        MeterBackground.PopText();
    }

    public override void Draw()
    {
        // Used by the next frame, whose border is drawn before its content. A window that passes the
        // mouse through is never hovered. A drag keeps the frame even when the pointer runs ahead.
        pointerInside = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        TrackResize();
        var encounter = meterService.ShownEncounter;
        IReadOnlyList<CombatantRow> ranked = [];
        IReadOnlyList<CombatantRow> rows = [];
        if (encounter is not null)
        {
            ranked = MeterSlotPresentation.SortAndRank(
                meterService.GetRows(encounter),
                Profile.SortMode,
                Profile.DpsSortMetric);
            var live = encounter;
            rows = SelectShownRows(ranked, configuration.Meter.FollowsParserScope, () => ResolvePartyGroup(live, ranked));
        }

        var origin = ImGui.GetCursorScreenPos();
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X);
        var height = DrawMeter(encounter, ranked, rows, width);
        contentHeight = MathF.Ceiling(height + (2 * Padding.Y));

        // Submitted after the buttons, which therefore keep their clicks: everything else in the
        // window moves it. ACT's overlays work the same way, and there is no handle to look for.
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("horizontal-meter-drag", new Vector2(width, Math.Max(1, height)));
        headerDrag.HandleItem(enabled: !Profile.IsLocked);
        if (!Profile.IsLocked && (ImGui.IsItemHovered() || ImGui.IsItemActive()))
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
        // Asking the item, not the mouse position: a meter that passes the mouse through used to open
        // its tooltip and menu over the game all the same.
        if (ImGui.IsItemHovered() && !ImGui.IsItemActive() && cardUnderPointer is { } card)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && onInspectCombatant is not null)
            {
                contextMenuCombatantId = card.Id;
                ImGui.OpenPopup("horizontal-row-ctx");
            }
            DescribeCard(encounter!, card);
        }

        DrawPopups(encounter);
    }

    // Which of the ranked rows this meter shows, for the window and for the style editor's
    // preview. The party group is only asked for when it is needed: resolving it can save a choice.
    internal static IReadOnlyList<CombatantRow> SelectShownRows(
        IReadOnlyList<CombatantRow> ranked,
        bool followsParserScope,
        Func<int> partyGroup)
        => MeterSlotPresentation.WithLimitBreak(
            followsParserScope ? ranked : MeterSlotPresentation.SelectParty(ranked, partyGroup()),
            ranked);

    internal void DrawEditorPreview(
        Encounter encounter,
        IReadOnlyList<CombatantRow> rows,
        MeterPreviewInteraction previewInteraction)
    {
        var ranked = MeterSlotPresentation.SortAndRank(rows, Profile.SortMode, Profile.DpsSortMetric);
        var shown = SelectShownRows(ranked, configuration.Meter.FollowsParserScope,
            () => ResolvePartyGroup(encounter, ranked, persistChanges: false));
        // The pane is much smaller than a meter, down to one card across. The cards scroll in it, and
        // the bar below them stays in view: its totals are slots to select like any other.
        cardUnderPointer = null;
        var room = ImGui.GetContentRegionAvail();
        var cardsRoom = Math.Max(ImGui.GetFontSize() * 2, room.Y - previewBarHeight - ImGui.GetStyle().ItemSpacing.Y);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        if (ImGui.BeginChild("horizontal-preview-cards", new Vector2(room.X, Math.Min(cardsRoom, previewCardsHeight))))
        {
            using var fontScale = new MeterFontScaleScope(Profile.FontScale);
            var origin = ImGui.GetCursorScreenPos();
            var width = Math.Max(1, ImGui.GetContentRegionAvail().X);
            previewCardsHeight = shown.Count == 0 ? 1 : MathF.Ceiling(DrawCards(encounter, shown, origin, width, false, previewInteraction));
            ImGui.SetCursorScreenPos(origin);
            ImGui.Dummy(new Vector2(width, previewCardsHeight));
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        using (new MeterFontScaleScope(Profile.FontScale))
        {
            var origin = ImGui.GetCursorScreenPos();
            previewBarHeight = MathF.Ceiling(DrawInfoBar(encounter, ranked, shown.Count > 0, origin, room.X, previewInteraction));
            ImGui.SetCursorScreenPos(origin);
            ImGui.Dummy(new Vector2(room.X, previewBarHeight));
        }
        if (cardUnderPointer is { } card && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
        {
            DescribeCard(encounter, card);
        }
    }

    internal static readonly Vector2 Padding = new(6, 5);

    // Two readable cards side by side at the default text scale.
    internal const float MinimumWidth = 280;

    private bool PassesMouseThrough => Profile.IsLocked && Profile.ClickThroughWhenLocked;

    private void DescribeCard(Encounter encounter, CombatantRow row)
    {
        var name = MeterSlotPresentation.DisplayName(row, encounter, configuration.Meter, text);
        DactUi.Tooltip(row.HighestDamage <= 0
            ? name
            : name + "\n" + text.Format(
                $"最高单次：{row.HighestDamageAction} {row.HighestDamage:N0}",
                $"Highest hit: {row.HighestDamageAction} {row.HighestDamage:N0}"));
    }

    // While an edge is dragged the numbers follow the pointer, where the player is looking.
    private void TrackResize()
    {
        var width = ImGui.GetWindowWidth();
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) resizing = false;
        else if (lastWidth > 0 && Math.Abs(width - lastWidth) > 0.5f && !Profile.IsLocked) resizing = true;
        lastWidth = width;
        if (resizing) DactUi.Tooltip(DescribeSize());
    }

    private string DescribeSize() => $"{ImGui.GetWindowWidth():0} × {contentHeight:0}";

    /// <summary>
    /// The size and how to change it, beside the info bar where that leaves room and on a line of its
    /// own otherwise. Returns the new bottom of the content.
    /// </summary>
    private float DrawExtent(ImDrawListPtr draw, Vector2 origin, float width, float textY, float side, float bottom)
    {
        var feedback = !string.IsNullOrEmpty(quickFeedbackText) && Environment.TickCount64 < quickFeedbackExpiresAt
            ? quickFeedbackText
            : null;
        if (!ShowsExtent && feedback is null) return bottom;

        var size = DescribeSize();
        var hint = feedback ?? (Profile.IsLocked
            ? text.Get("已锁定", "Locked")
            : text.Get("按住拖动，拉左右边缩放", "Drag to move, side edges to resize"));
        var hintWidth = ImGui.CalcTextSize(hint).X;
        // The resize grip sits in the corner where the hint would end.
        var grip = Profile.IsLocked ? 0 : ImGui.GetFontSize() * 1.2f;
        var room = side - ImGui.GetFontSize() - grip;
        if (ImGui.CalcTextSize(size).X <= room && hintWidth <= room)
        {
            MeterBackground.AddShadowedText(draw, new(origin.X, textY), LabelColor, size);
            MeterBackground.AddShadowedText(draw, new(origin.X + width - grip - hintWidth, textY), feedback is null ? LabelColor : Gold, hint);
            return bottom;
        }
        // Merely pointing at a locked meter must not change its height.
        if (Profile.IsLocked && feedback is null) return bottom;

        var line = MeterSlotPresentation.TrimToWidth(feedback ?? $"{size} · {hint}", width);
        MeterBackground.AddShadowedText(draw,
            new(origin.X + ((width - ImGui.CalcTextSize(line).X) / 2), bottom + 3), feedback is null ? LabelColor : Gold, line);
        return bottom + 3 + ImGui.GetTextLineHeight();
    }

    private const float ControlGap = 4;

    private sealed record Control(string Id, string Label, Vector4 Color, string? Tooltip, Action Click);

    // The classic header's buttons, in its order and colours, so both meters work the same way.
    private List<Control> ResolveControls(Encounter? encounter, IReadOnlyList<CombatantRow> rows, bool embeddedPreview)
    {
        var controls = new List<Control>();
        var healing = MeterSortModeOptions.Normalize(Profile.SortMode) == MeterSortMode.Hps;
        if (!embeddedPreview)
        {
            controls.Add(new(
                "horizontal-history-btn",
                meterService.IsViewingReplay
                    ? text.Get("回放", "Replay")
                    : meterService.IsViewingHistory ? text.Get("历史", "Hist") : text.Get("场次", "History"),
                meterService.IsViewingHistory || meterService.IsViewingReplay ? Gold : IceBlue,
                text.Get("快捷切换实时战斗或历史场次", "Quickly switch between live combat and historical fights"),
                () => ImGui.OpenPopup("horizontal-history-popup")));
            if (encounter is not null && MeterPhaseMenu.IsOffered(meterService))
            {
                controls.Add(new(
                    "horizontal-phase-btn",
                    MeterPhaseMenu.ButtonLabel(meterService, text),
                    encounter.ShownPhase > 0 ? Gold : IceBlue,
                    MeterPhaseMenu.Tooltip(text),
                    () => ImGui.OpenPopup("horizontal-phase-popup")));
            }
            if (encounter is not null)
            {
                controls.Add(new(
                    "horizontal-export-btn",
                    text.Get("导出", "Export"),
                    Gold,
                    text.Get("导出战绩到剪贴板或游戏聊天", "Export summary to clipboard or game chat"),
                    () => ImGui.OpenPopup("horizontal-export-popup")));
            }
        }
        controls.Add(new(
            "horizontal-mode-btn",
            healing ? text.Get("HPS 榜", "HPS") : text.Get("DPS 榜", "DPS"),
            healing ? MeterWindow.HealingGreen : IceBlue,
            healing ? text.Get("切换到 DPS 榜", "Switch to DPS") : text.Get("切换到 HPS 榜", "Switch to HPS"),
            () =>
            {
                var mode = healing ? MeterSortMode.Dps : MeterSortMode.Hps;
                Profile.SortMode = mode;
                configuration.Meter.SortMode = mode;
                MeterSlotPresentation.ReplacePrimaryMetric(Profile, mode);
                Persist();
            }));
        if (!configuration.Meter.FollowsParserScope && encounter is not null && MeterSlotPresentation.IsAlliance(encounter, rows))
        {
            for (var group = 1; group <= 3; group++)
            {
                var party = group;
                controls.Add(new(
                    $"horizontal-party-{party}",
                    ((char)('A' + party - 1)).ToString(),
                    configuration.Meter.HorizontalPartyGroup == party ? Gold : LabelColor,
                    null,
                    () =>
                    {
                        if (rows.All(row => row.PartyGroup != party)) return;
                        configuration.Meter.HorizontalPartyGroup = party;
                        Persist();
                    }));
            }
        }
        return controls;

        // The editor saves its own changes, or drops them on Cancel.
        void Persist()
        {
            if (!embeddedPreview) saveConfiguration();
        }
    }

    private void DrawControl(ImDrawListPtr draw, Control control, Vector2 start, float height, float textY, float pad)
    {
        var width = ImGui.CalcTextSize(control.Label).X + pad;
        ImGui.SetCursorScreenPos(start);
        ImGui.InvisibleButton(control.Id, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        if (hovered && control.Tooltip is { } tooltip) DactUi.Tooltip(tooltip);
        // The classic header's buttons, inset so that the frame around them stays visible.
        var (min, max) = (start + new Vector2(0, 3), start + new Vector2(width, height - 3));
        draw.AddRectFilled(min, max, ImGui.GetColorU32(MeterBackground.Card(Profile, hovered ? MeterWindow.NavyHover : MeterWindow.NavyButton)), 4);
        draw.AddRect(min, max, ImGui.GetColorU32(control.Color with { W = hovered ? 1 : 0.7f }), 4);
        MeterBackground.AddShadowedText(draw, start + new Vector2(pad / 2, textY), hovered ? MeterBackground.CurrentText : control.Color, control.Label);
        if (ImGui.IsItemClicked()) control.Click();
    }

    private void DrawPopups(Encounter? encounter)
    {
        if (contextMenuCombatantId is { } targetId && ImGui.BeginPopup("horizontal-row-ctx"))
        {
            if (ImGui.MenuItem(text.Get("查看技能与承伤明细", "Inspect skills & damage taken")))
            {
                onInspectCombatant!(targetId, CombatDrilldownTab.OutgoingDamage);
            }
            if (ImGui.MenuItem(text.Get("查看治疗与过量明细", "Inspect healing & overheal")))
            {
                onInspectCombatant!(targetId, CombatDrilldownTab.OutgoingHealing);
            }
            if (ImGui.MenuItem(text.Get("查看死亡回放", "Inspect death recap")))
            {
                onInspectCombatant!(targetId, CombatDrilldownTab.DeathRecap);
            }
            ImGui.EndPopup();
        }
        MeterQuickActions.DrawHistoryPopup(
            "horizontal-history-popup",
            meterService,
            configuration.Meter,
            text,
            localizeZoneName,
            saveConfiguration,
            onOpenHistoryPage);
        MeterPhaseMenu.DrawPopup("horizontal-phase-popup", meterService, text);
        MeterQuickActions.DrawExportPopup(
            "horizontal-export-popup",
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

    private int ResolvePartyGroup(
        Encounter encounter,
        IReadOnlyList<CombatantRow> rows,
        bool persistChanges = true)
    {
        if (!MeterSlotPresentation.IsAlliance(encounter, rows))
        {
            return 0;
        }

        var availableGroups = rows.Select(static row => row.PartyGroup)
            .Where(static group => group is > 0 and <= 3)
            .Distinct()
            .ToArray();
        var selected = configuration.Meter.HorizontalPartyGroup;
        if (!availableGroups.Contains(selected))
        {
            selected = MeterSlotPresentation.ResolveLocalPartyGroup(rows);
            if (!availableGroups.Contains(selected))
            {
                selected = availableGroups.FirstOrDefault();
            }
            if (configuration.Meter.HorizontalPartyGroup != selected)
            {
                configuration.Meter.HorizontalPartyGroup = selected;
                if (persistChanges)
                {
                    saveConfiguration();
                }
            }
        }
        return selected;
    }
}
