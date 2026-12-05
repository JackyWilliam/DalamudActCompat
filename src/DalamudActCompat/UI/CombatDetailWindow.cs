using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using DalamudActCompat.Core.Models;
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
            MinimumSize = new Vector2(540, 380),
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
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        DactTheme.PushStyleColor(ImGuiCol.WindowBg, palette.Surface);
        DactTheme.PushStyleColor(ImGuiCol.Border, palette.Border);
        frameStylePushed = true;
        Flags = DactTheme.WindowFlags(Flags);
    }

    public override void PostDraw()
    {
        if (!frameStylePushed)
        {
            return;
        }

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
        frameStylePushed = false;
    }

    public override void Draw()
    {
        DactUi.BeginFrame();
        WindowName = text.Get("战斗明细###DalamudActCompatCombatDetail", "Combat Details###DalamudActCompatCombatDetail");
        var palette = DactTheme.Palette;
        if (BrandedWindowChrome.Draw(
                headerDrag,
                logoTexture,
                text.Get("战斗明细", "Combat Details"),
                text.Get("技能构成、承伤治疗与死亡回放", "Skills, damage taken, healing and death recap"),
                palette.Accent,
                ControlCenterWindow.FormatVersionLabel(typeof(CombatDetailWindow).Assembly.GetName().Version),
                "combat-detail",
                text: text))
        {
            IsOpen = false;
        }

        var encounter = meterService.DisplayEncounter;
        if (encounter is null)
        {
            DactUi.Wrapped(
                text.Get("当前没有可查看的战斗数据。进入战斗或生成样本后即可在这里查看明细。",
                    "No active encounter data yet. Start a fight or load a sample encounter to inspect details here."),
                palette.Muted);
            return;
        }

        var s = DactUi.S;
        var zone = localizeZoneName(encounter.TerritoryId, encounter.ZoneName);
        var duration = $"{(int)encounter.EffectiveDuration.TotalMinutes:00}:{encounter.EffectiveDuration.Seconds:00}";
        var sourceTag = meterService.IsViewingReplay
            ? text.Get(" [回放]", " [Replay]")
            : meterService.IsViewingHistory
                ? text.Get(" [历史]", " [History]")
                : string.Empty;
        var summaryLine = !string.IsNullOrEmpty(exportFeedbackText) && Environment.TickCount64 < exportFeedbackUntil
            ? $"{zone} · {duration}{sourceTag} · {exportFeedbackText}"
            : $"{zone} · {duration}{sourceTag}";
        var switchLabel = text.Get("切换场次", "Switch fight");
        var exportLabel = text.Get("导出战绩", "Export");
        DactUi.Wrapped(summaryLine, DactUi.HintColor, DactFonts.Small);
        if (DactUi.Button(switchLabel + "##detail-history", ButtonKind.Secondary, "history"))
        {
            ImGui.OpenPopup("detail-history-popup");
        }
        ImGui.SameLine(0, 6 * s);
        if (DactUi.Button(exportLabel + "##detail-export", ButtonKind.Secondary, "copy"))
        {
            ImGui.OpenPopup("detail-export-popup");
        }
        if (meterService.IsViewingHistory || meterService.IsViewingReplay)
        {
            ImGui.SameLine(0, 6 * s);
            if (DactUi.Button(text.Get("返回实时", "Back to live") + "##detail-live", ButtonKind.Ghost))
            {
                meterService.SelectLiveEncounter();
            }
        }
        MeterQuickActions.DrawHistoryPopup(
            "detail-history-popup",
            meterService,
            configuration.Meter,
            text,
            localizeZoneName,
            saveConfiguration);
        MeterQuickActions.DrawExportPopup(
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
        DactUi.Space(4);

        // Quick party member filter pills at the top for fast switching during a pull or right after a wipe.
        DrawMemberFilterBar(encounter);
        DactUi.Space(6);

        ImGui.BeginChild("combat-detail-body", new Vector2(-1, -1), false);
        drilldown.Draw(encounter, configuration.Meter, text, "live-detail", wrapInCard: false);
        ImGui.EndChild();
    }

    private void DrawMemberFilterBar(Encounter encounter)
    {
        var s = DactUi.S;
        var allLabel = text.Get("全部队员", "All party");
        if (DactUi.Button(
                allLabel + "##detail-all",
                drilldown.SelectedCombatantId is null ? ButtonKind.Primary : ButtonKind.Secondary))
        {
            drilldown.SelectCombatant(null);
        }

        foreach (var combatant in encounter.Combatants)
        {
            var label = MeterService.IsLimitBreak(combatant)
                ? MeterWindow.LimitBreakDisplayName
                : PlayerIdentityFormatter.Format(combatant, encounter.Combatants, configuration.Meter, text);
            var chipText = string.IsNullOrWhiteSpace(combatant.Job) || MeterService.IsLimitBreak(combatant)
                ? label
                : $"{JobDisplayFormatter.FormatText(combatant.Job, configuration.Meter.JobDisplayStyle)} {label}";
            var buttonWidth = DactUi.ButtonWidth(chipText);
            if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + buttonWidth <=
                ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X)
            {
                ImGui.SameLine(0, 6 * s);
            }
            var selected = string.Equals(drilldown.SelectedCombatantId, combatant.Id, StringComparison.OrdinalIgnoreCase);
            if (DactUi.Button($"{chipText}##detail-member-{combatant.Id}", selected ? ButtonKind.Primary : ButtonKind.Secondary))
            {
                drilldown.ToggleCombatant(combatant.Id);
            }
        }
    }
}
