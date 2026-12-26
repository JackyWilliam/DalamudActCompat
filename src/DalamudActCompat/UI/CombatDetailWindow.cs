using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Encounters;
using DalamudActCompat.Meter;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// Standalone window for inspecting live or recent combat drill-down details directly from
/// the combat meter or the /actcompat detail command.
/// </summary>
public sealed class CombatDetailWindow : Window
{
    private readonly MeterService meterService;
    private readonly PluginConfiguration configuration;
    private readonly UiText text;
    private readonly ISharedImmediateTexture logoTexture;
    private readonly Func<uint?, string, string> localizeZoneName;
    private readonly Action saveConfiguration;
    private readonly Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat;
    private readonly WindowDragController headerDrag = new();
    private readonly CombatDrilldownView drilldown = new();
    private bool frameStylePushed;

    internal JobIconTextureSet? JobIcons { get; set; }

    private string? exportFeedbackText;
    private long exportFeedbackUntil;

    public CombatDetailWindow(
        MeterService meterService,
        PluginConfiguration configuration,
        UiText text,
        ISharedImmediateTexture logoTexture,
        Func<uint?, string, string> localizeZoneName,
        Action? saveConfiguration = null,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat = null)
        : base("战斗明细###DalamudActCompatCombatDetail")
    {
        this.meterService = meterService;
        this.configuration = configuration;
        this.text = text;
        this.logoTexture = logoTexture;
        this.localizeZoneName = localizeZoneName;
        this.saveConfiguration = saveConfiguration ?? (() => { });
        this.onSendToChat = onSendToChat;
        Size = new Vector2(760, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(660, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse;
    }

    public void OpenForCombatant(string? combatantId, CombatDrilldownTab tab = CombatDrilldownTab.OutgoingDamage)
    {
        drilldown.SelectCombatant(combatantId, tab);
        IsOpen = true;
    }

    public override void PreDraw()
    {
        headerDrag.PrepareNextWindow();
        var palette = DactTheme.Palette;
        // Framed like the main window: the header and the member list run to the edges.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, palette.Vapor ? 2 : palette.Knit ? 4 : 10);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        DactTheme.PushStyleColor(ImGuiCol.WindowBg, palette.Surface);
        DactTheme.PushStyleColor(ImGuiCol.Border, palette.Border);
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, palette.Muted with { W = .25f });
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive, palette.Muted with { W = .4f });
        frameStylePushed = true;
        Flags = DactTheme.WindowFlags(Flags);
    }

    public override void PostDraw()
    {
        if (!frameStylePushed)
        {
            return;
        }

        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(3);
        frameStylePushed = false;
    }

    public override void Draw()
    {
        DactUi.BeginFrame();
        WindowName = text.Get("战斗明细###DalamudActCompatCombatDetail", "Combat Details###DalamudActCompatCombatDetail");
        ControlCenterWindow.PushTheme();
        try
        {
            DactTheme.DrawGameWindow();
            var s = DactUi.S;
            var line = Math.Max(1, s);
            var knit = DactTheme.Palette.Knit;
            var vapor = DactTheme.Palette.Vapor;
            var windowMin = ImGui.GetWindowPos();
            var windowSize = ImGui.GetWindowSize();
            var draw = ImGui.GetWindowDrawList();
            var encounter = meterService.DisplayEncounter;
            var headerHeight = 48 * s;
            DrawHeader(encounter, windowMin, windowSize.X, headerHeight);
            // The knitted title ends in a braid of its own, 千禧粉梦's in a glowing line.
            var bodyTop = windowMin.Y + headerHeight + (knit ? 6 * s : vapor ? 3 * s : line);
            if (!knit && !vapor)
                draw.AddRectFilled(new Vector2(windowMin.X, windowMin.Y + headerHeight), new Vector2(windowMin.X + windowSize.X, bodyTop), DactUi.U32(DactUi.DividerColor));
            var bodyBottom = windowMin.Y + windowSize.Y - Math.Max(line, DactTheme.GameFrameBottomInset);
            var side = DactTheme.GameFrameSideInset;
            var padding = 14 * s;
            if (encounter is null)
            {
                ImGui.SetCursorScreenPos(new Vector2(windowMin.X + side + padding, bodyTop + padding));
                BeginPane("combat-detail-empty", new Vector2(windowSize.X - (side + padding) * 2, bodyBottom - bodyTop - padding), Vector2.Zero, 8);
                DactUi.Wrapped(
                    text.Get("当前没有可查看的战斗数据。进入战斗或生成样本后即可在这里查看明细。",
                        "No active encounter data yet. Start a fight or load a sample encounter to inspect details here."),
                    DactTheme.Palette.Muted);
                EndPane();
                return;
            }

            var listWidth = Math.Clamp(windowSize.X * .28f, 186 * s, 240 * s);
            var separator = windowMin.X + side + listWidth;
            if (vapor) VaporMacSkin.DrawSidebarBackdrop(draw, new Vector2(windowMin.X + 2 * line, bodyTop), new Vector2(separator, bodyBottom - line), s);
            ImGui.SetCursorScreenPos(new Vector2(windowMin.X + side, bodyTop));
            BeginPane("combat-detail-members", new Vector2(listWidth, bodyBottom - bodyTop), new Vector2(8, 10) * s, 2);
            DrawMembers(encounter);
            EndPane();
            if (!vapor) draw.AddRectFilled(new Vector2(separator, bodyTop), new Vector2(separator + line, bodyBottom), DactUi.U32(DactUi.DividerColor));

            ImGui.SetCursorScreenPos(new Vector2(separator + line + padding, bodyTop + 12 * s));
            BeginPane("combat-detail-body", new Vector2(windowMin.X + windowSize.X - side - 10 * s - separator - line - padding, bodyBottom - bodyTop - 12 * s - 8 * s), Vector2.Zero, 8,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            drilldown.DrawPane(encounter, configuration.Meter, text, "live-detail");
            EndPane();
        }
        finally
        {
            ControlCenterWindow.PopTheme();
        }
    }

    // Fight, actions and close in one row; the free part between them moves the window.
    private void DrawHeader(Encounter? encounter, Vector2 windowMin, float width, float height)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var draw = ImGui.GetWindowDrawList();
        BrandedWindowChrome.DrawHeaderBackdrop(draw, windowMin, width, height, s);
        var logoSize = 24 * s;
        var logoMin = new Vector2(windowMin.X + 14 * s, windowMin.Y + (height - logoSize) * .5f);

        var right = windowMin.X + width - (palette.Glass ? 16 : 10) * s;
        right -= 28 * s;
        ImGui.SetCursorScreenPos(new Vector2(right, windowMin.Y + (height - 28 * s) * .5f));
        if (DactUi.IconButton("##detail-close", "close", text.Get("关闭窗口", "Close window"))) IsOpen = false;
        right -= 6 * s;

        var title = text.Get("战斗明细", "Combat Details");
        var titleLeft = logoMin.X + logoSize + 10 * s;
        var fightLeft = titleLeft + DactUi.TextWidth(title) + 12 * s;
        if (encounter is not null) right = DrawActions(encounter, windowMin.Y, height, right, fightLeft);

        var fight = string.Empty;
        var fitted = string.Empty;
        var copied = false;
        if (encounter is not null)
        {
            copied = !string.IsNullOrEmpty(exportFeedbackText) && Environment.TickCount64 < exportFeedbackUntil;
            fight = copied ? exportFeedbackText! : FormatFight(encounter);
            using (DactFonts.Push(DactFonts.Small)) fitted = DactUi.Fit(fight, right - 8 * s - fightLeft);
        }

        if (palette.Vapor)
        {
            // The striped title bar needs a plain plate under the text, as in the main window.
            var textRight = fitted.Length > 0 ? fightLeft + DactUi.TextWidth(fitted, DactFonts.Small) : titleLeft + DactUi.TextWidth(title);
            VaporMacSkin.DrawTitlePlate(draw, new Vector2(logoMin.X - 6 * s, windowMin.Y + 6 * s), new Vector2(textRight + 8 * s, windowMin.Y + height - 6 * s), s);
            VaporMacSkin.DrawLogo(draw, logoMin, logoSize);
            VaporMacSkin.DrawOverlayEffects(draw, s);
        }
        else draw.AddImageRounded(logoTexture.GetWrapOrEmpty().Handle, logoMin, logoMin + new Vector2(logoSize), Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One), 6 * s);
        DactUi.DrawText(draw, new Vector2(titleLeft, windowMin.Y), height, title, palette.Text);
        DactUi.DrawText(draw, new Vector2(fightLeft, windowMin.Y), height, fitted, copied ? palette.Accent : palette.Muted, DactFonts.Small);

        ImGui.SetCursorScreenPos(new Vector2(windowMin.X, windowMin.Y));
        ImGui.InvisibleButton("##detail-drag", new Vector2(Math.Max(1, right - 4 * s - windowMin.X), height));
        headerDrag.HandleItem();
        if (fitted != fight && ImGui.IsItemHovered() && !ImGui.IsItemActive()) DactUi.Tooltip(fight);
    }

    private string FormatFight(Encounter encounter)
    {
        var duration = $"{(int)encounter.EffectiveDuration.TotalMinutes:00}:{encounter.EffectiveDuration.Seconds:00}";
        var source = meterService.IsViewingReplay ? text.Get("回放", "Replay") : meterService.IsViewingHistory ? text.Get("历史", "History") : null;
        return $"{(source is null ? string.Empty : source + " · ")}{localizeZoneName(encounter.TerritoryId, encounter.ZoneName)} · {duration}";
    }

    // Right to left from right; returns the new right edge. Captions give way to icons when they
    // would leave the fight's name no room.
    private float DrawActions(Encounter encounter, float top, float height, float right, float fightLeft)
    {
        var s = DactUi.S;
        var viewingPast = meterService.IsViewingHistory || meterService.IsViewingReplay;
        (string Id, string Label, string Icon, Action Run)[] actions =
        [
            ("export", text.Get("导出战绩", "Export"), "copy", () => ImGui.OpenPopup("detail-export-popup")),
            ("history", text.Get("切换场次", "Switch fight"), "history", () => ImGui.OpenPopup("detail-history-popup")),
            ("live", text.Get("返回实时", "Back to live"), "reset", meterService.SelectLiveEncounter),
        ];
        if (!viewingPast) actions = actions[..2];
        var captions = right - fightLeft - actions.Sum(action => DactUi.ButtonWidth(action.Label, ButtonKind.Secondary, action.Icon) + 6 * s) >= 150 * s;
        foreach (var action in actions)
        {
            var size = captions ? new Vector2(DactUi.ButtonWidth(action.Label, ButtonKind.Secondary, action.Icon), 30 * s) : new Vector2(28 * s);
            right -= size.X;
            ImGui.SetCursorScreenPos(new Vector2(right, top + (height - size.Y) * .5f));
            if (captions ? DactUi.Button($"{action.Label}##detail-{action.Id}", ButtonKind.Secondary, action.Icon) : DactUi.IconButton($"##detail-{action.Id}", action.Icon, action.Label))
                action.Run();
            // The menu hangs under its button instead of covering it at the mouse.
            if (ImGui.IsPopupOpen($"detail-{action.Id}-popup"))
                ImGui.SetNextWindowPos(new Vector2(right + size.X, top + (height + size.Y) * .5f + 4 * s), ImGuiCond.Always, new Vector2(1, 0));
            if (action.Id is "history" or "export") DrawMenu(action.Id, encounter);
            right -= 6 * s;
        }
        return right;
    }

    private void DrawMenu(string id, Encounter encounter)
    {
        // The window itself has no padding; its menus need their own.
        var s = DactUi.S;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8 * s);
        if (id == "history") MeterQuickActions.DrawHistoryPopup(
            "detail-history-popup",
            meterService,
            configuration.Meter,
            text,
            localizeZoneName,
            saveConfiguration);
        else MeterQuickActions.DrawExportPopup(
            "detail-export-popup",
            encounter,
            configuration.Meter,
            text,
            localizeZoneName,
            onSendToChat,
            message =>
            {
                exportFeedbackText = message;
                exportFeedbackUntil = Environment.TickCount64 + 2_400;
            });
        ImGui.PopStyleVar(2);
    }

    // Everyone in the fight, with their part of what the open tab counts.
    private void DrawMembers(Encounter encounter)
    {
        Func<Combatant, long> count = drilldown.ActiveTab switch
        {
            CombatDrilldownTab.OutgoingHealing => static member => member.TotalHealing,
            CombatDrilldownTab.IncomingDamage => static member => member.TotalDamageTaken,
            CombatDrilldownTab.IncomingHealing => static member => member.TotalHealingTaken,
            CombatDrilldownTab.DeathRecap => static member => member.Deaths,
            _ => static member => member.TotalDamage,
        };
        var total = encounter.Combatants.Sum(count);
        var deaths = drilldown.ActiveTab == CombatDrilldownTab.DeathRecap;
        if (DrawMemberRow("detail-all", null, text.Get("全部队员", "All party"), deaths && total > 0 ? total.ToString("N0") : string.Empty, drilldown.SelectedCombatantId is null))
            drilldown.SelectCombatant(null);
        // The meter's order, whichever tab is open: a row never moves away because of a tab click.
        var seconds = Math.Max(1, encounter.EffectiveDuration.TotalSeconds);
        foreach (var member in EncounterWindow.OrderCombatantsForDisplay(encounter, seconds, MeterSortMode.Dps, configuration.Meter.DpsMetric))
        {
            var name = MeterService.IsLimitBreak(member)
                ? MeterWindow.LimitBreakDisplayName
                : PlayerIdentityFormatter.Format(member, encounter.Combatants, configuration.Meter, text);
            var value = count(member);
            var label = value <= 0 ? string.Empty : deaths ? value.ToString("N0") : $"{value * 100.0 / total:0.0}%";
            var selected = string.Equals(drilldown.SelectedCombatantId, member.Id, StringComparison.OrdinalIgnoreCase);
            if (DrawMemberRow($"detail-member-{member.Id}", member, name, label, selected)) drilldown.ToggleCombatant(member.Id);
        }
    }

    private bool DrawMemberRow(string id, Combatant? member, string name, string value, bool selected)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 30 * s);
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (selected || hovered)
            draw.AddRectFilled(start, start + size, DactUi.U32(selected ? palette.Accent with { W = .16f } : palette.Hover), 6 * s);
        if (selected)
            draw.AddRect(start, start + size, DactUi.U32(palette.Accent with { W = .65f }), 6 * s, ImDrawFlags.None, Math.Max(1, s));
        var x = start.X + 8 * s;
        if (member is null)
        {
            // As wide as a job tag, so the names below line up with this one.
            DactIcons.Draw(draw, "users", new Vector2(x + 2 * s, start.Y + 7 * s), 16 * s, palette.Muted);
            x += 20 * s + 8 * s;
        }
        else x += JobTag.Draw(draw, new Vector2(x, start.Y + 5 * s), member, configuration.Meter, JobIcons) + 8 * s;
        var right = start.X + size.X - 8 * s;
        if (value.Length > 0)
        {
            var valueWidth = DactUi.TextWidth(value, DactFonts.Small);
            DactUi.DrawText(draw, new Vector2(right - valueWidth, start.Y), size.Y, value, palette.Muted, DactFonts.Small);
            right -= valueWidth + 8 * s;
        }
        var fitted = DactUi.Fit(name, right - x);
        DactUi.DrawText(draw, new Vector2(x, start.Y), size.Y, fitted, member?.IsLocalPlayer == true ? palette.Gold : palette.Text);
        if (hovered && fitted != name) DactUi.Tooltip(name);
        return clicked;
    }

    private static void BeginPane(string id, Vector2 size, Vector2 padding, float gap, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        var s = DactUi.S;
        var muted = DactTheme.Palette.Muted;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, gap) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * s);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, muted with { W = .28f });
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, muted with { W = .45f });
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, muted with { W = .6f });
        ImGui.BeginChild(id, size, false, flags | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.AlwaysUseWindowPadding);
        if (DactTheme.Palette.Knit) KnitSkin.DrawScrollbar();
        else if (DactTheme.Palette.Vapor) VaporMacSkin.DrawScrollbar();
    }

    private static void EndPane()
    {
        ImGui.EndChild();
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar(3);
    }
}
