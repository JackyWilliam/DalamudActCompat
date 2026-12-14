using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI;

namespace DalamudActCompat.Overlay;

public enum GameUiFusionReason
{
    None,
    Cutscene,
    Gpose,
    GameUiHidden,
    ZoneTransition,
    QuestDialogue,
}

public readonly record struct GameUiContextSnapshot(
    bool IsInCutscene,
    bool IsInGpose,
    bool IsGameUiHidden,
    bool IsBetweenAreas,
    bool IsInQuestDialogue);

public readonly record struct GameUiFusionDecision(
    bool SuppressOverlays,
    bool SuppressMeter,
    GameUiFusionReason Reason)
{
    public static GameUiFusionDecision Visible { get; } = new(false, false, GameUiFusionReason.None);
}

/// <summary>
/// Evaluates native FFXIV client UI states (cutscenes, GPose, ScrollLock UI hide,
/// zone loading, quest dialogue) so overlays and meters yield cleanly to the game UI.
/// </summary>
public static class GameUiFusionPolicy
{
    public static GameUiContextSnapshot Capture(
        ICondition condition,
        IClientState clientState,
        IGameGui gameGui,
        IUiBuilder uiBuilder)
    {
        var cutscene = uiBuilder.CutsceneActive ||
                       condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                       condition[ConditionFlag.WatchingCutscene] ||
                       condition[ConditionFlag.WatchingCutscene78];
        var gpose = clientState.IsGPosing;
        var uiHidden = gameGui.GameUiHidden;
        var betweenAreas = condition[ConditionFlag.BetweenAreas] ||
                           condition[ConditionFlag.BetweenAreas51];
        var questDialogue = condition[ConditionFlag.OccupiedInQuestEvent];

        return new GameUiContextSnapshot(
            cutscene,
            gpose,
            uiHidden,
            betweenAreas,
            questDialogue);
    }

    public static GameUiFusionDecision Evaluate(
        GameUiFusionSettings settings,
        GameUiContextSnapshot context)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // The hiding rules belong to in-game rendering. WinForms overlays and the meter behave
        // as before in the classic mode: Dalamud alone decides when its UI is hidden.
        if (settings.RenderMode != OverlayRenderMode.NativeInGame)
        {
            return GameUiFusionDecision.Visible;
        }

        var reason = GameUiFusionReason.None;
        if (settings.HideWhenGameUiHidden && context.IsGameUiHidden)
        {
            reason = GameUiFusionReason.GameUiHidden;
        }
        else if (settings.HideDuringGpose && context.IsInGpose)
        {
            reason = GameUiFusionReason.Gpose;
        }
        else if (settings.HideDuringCutscene && context.IsInCutscene)
        {
            reason = GameUiFusionReason.Cutscene;
        }
        else if (settings.HideDuringZoneTransition && context.IsBetweenAreas)
        {
            reason = GameUiFusionReason.ZoneTransition;
        }
        else if (settings.HideDuringQuestDialogue && context.IsInQuestDialogue)
        {
            reason = GameUiFusionReason.QuestDialogue;
        }

        if (reason == GameUiFusionReason.None)
        {
            return GameUiFusionDecision.Visible;
        }

        return new GameUiFusionDecision(
            SuppressOverlays: true,
            SuppressMeter: settings.ApplyFusionToCombatMeter,
            Reason: reason);
    }

    public static void SyncDalamudUiHideFlags(IUiBuilder uiBuilder, GameUiFusionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(uiBuilder);
        ArgumentNullException.ThrowIfNull(settings);

        // Dalamud skips Draw() entirely when Disable* is false. Keep Draw() running when
        // ApplyFusionToCombatMeter is disabled so combat meters stay visible while our own
        // fusionDecision.SuppressOverlays still hides overlays and pauses offscreen screencasts.
        if (settings.RenderMode != OverlayRenderMode.NativeInGame)
        {
            // Dalamud's own defaults, which DACT never changed before in-game rendering.
            uiBuilder.DisableCutsceneUiHide = false;
            uiBuilder.DisableGposeUiHide = false;
            uiBuilder.DisableUserUiHide = false;
            return;
        }

        var letDalamudHideAll = settings.ApplyFusionToCombatMeter;
        uiBuilder.DisableCutsceneUiHide = !letDalamudHideAll || !settings.HideDuringCutscene;
        uiBuilder.DisableGposeUiHide = !letDalamudHideAll || !settings.HideDuringGpose;
        uiBuilder.DisableUserUiHide = !letDalamudHideAll || !settings.HideWhenGameUiHidden;
    }

    public static string DescribeReason(GameUiFusionReason reason, UiText text)
        => reason switch
        {
            GameUiFusionReason.Cutscene => text.Get("过场动画中自动隐藏", "Hidden during cutscene"),
            GameUiFusionReason.Gpose => text.Get("拍照模式中自动隐藏", "Hidden during GPose"),
            GameUiFusionReason.GameUiHidden => text.Get("游戏界面已隐藏 (ScrollLock)", "Game UI hidden (ScrollLock)"),
            GameUiFusionReason.ZoneTransition => text.Get("过图加载中自动隐藏", "Hidden during zone transition"),
            GameUiFusionReason.QuestDialogue => text.Get("剧情对话中自动隐藏", "Hidden during quest dialogue"),
            _ => text.Get("正常显示", "Visible"),
        };

    public static string DescribeReason(GameUiFusionReason reason, bool chinese)
        => reason switch
        {
            GameUiFusionReason.Cutscene => chinese ? "过场动画中自动隐藏" : "Hidden during cutscene",
            GameUiFusionReason.Gpose => chinese ? "拍照模式中自动隐藏" : "Hidden during GPose",
            GameUiFusionReason.GameUiHidden => chinese ? "游戏界面已隐藏 (ScrollLock)" : "Game UI hidden (ScrollLock)",
            GameUiFusionReason.ZoneTransition => chinese ? "过图加载中自动隐藏" : "Hidden during zone transition",
            GameUiFusionReason.QuestDialogue => chinese ? "剧情对话中自动隐藏" : "Hidden during quest dialogue",
            _ => chinese ? "正常显示" : "Visible",
        };
}
