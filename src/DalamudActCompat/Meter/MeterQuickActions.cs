using Dalamud.Bindings.ImGui;
using DalamudActCompat.Core.Models;
using DalamudActCompat.UI;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Meter;

/// <summary>
/// Shared quick-history switcher and encounter export popup menus used across the
/// Classic, Horizontal, and Role-Split combat meters as well as history views.
/// </summary>
internal static class MeterQuickActions
{
    public static void DrawHistoryPopup(
        string popupId,
        MeterService meterService,
        MeterSettings settings,
        UiText text,
        Func<uint?, string, string>? localizeZoneName,
        Action saveConfiguration,
        Action? onOpenHistoryPage = null)
    {
        if (!ImGui.BeginPopup(popupId))
        {
            return;
        }

        var viewingHistory = meterService.IsViewingHistory || meterService.IsViewingReplay;
        var liveLabel = text.Get("● 实时战斗（当前）", "● Live combat (current)");
        if (ImGui.Selectable(liveLabel, !viewingHistory))
        {
            meterService.SelectLiveEncounter();
        }

        ImGui.Separator();
        var options = meterService.GetQuickHistoryOptions(localizeZoneName, maxEntries: 20);
        if (options.Count == 0)
        {
            ImGui.TextDisabled(text.Get("暂无已保存的历史战斗", "No saved historical fights yet"));
        }
        else
        {
            var selectedId = meterService.SelectedHistoryEncounterId;
            for (var index = 0; index < options.Count; index++)
            {
                var option = options[index];
                var duration = $"{(int)option.Duration.TotalMinutes:00}:{option.Duration.Seconds:00}";
                var time = option.StartTime.LocalDateTime.ToString("HH:mm");
                var title = string.IsNullOrWhiteSpace(option.Title)
                    ? text.Get("战斗记录", "Encounter")
                    : option.Title;
                var dps = option.TotalDamage / Math.Max(1.0, option.Duration.TotalSeconds);
                var dpsText = dps >= 10_000 ? $"{dps / 1_000:0.0}k" : dps.ToString("N0");
                var label = $"{title}  ({duration} · {dpsText} · {time})##meter-hist-{option.EncounterId:N}-{index}";
                var isSelected = viewingHistory && selectedId == option.EncounterId;
                if (ImGui.Selectable(label, isSelected))
                {
                    meterService.SelectHistoryEncounter(option.EncounterId);
                }
            }
        }

        ImGui.Separator();
        var autoReturn = settings.AutoReturnToLiveOnCombat;
        if (ImGui.MenuItem(
                text.Get("开怪时自动切回实时", "Auto-return to live on pull"),
                string.Empty,
                autoReturn))
        {
            settings.AutoReturnToLiveOnCombat = !autoReturn;
            saveConfiguration();
        }

        if (onOpenHistoryPage is not null &&
            ImGui.MenuItem(text.Get("打开战斗记录与日志回放…", "Open Encounter History & Log Replay…")))
        {
            onOpenHistoryPage();
        }

        ImGui.EndPopup();
    }

    public static void DrawExportPopup(
        string popupId,
        Encounter? encounter,
        MeterSettings settings,
        UiText text,
        Func<uint?, string, string>? localizeZoneName,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat,
        Action<string>? onNotifyFeedback = null)
    {
        if (!ImGui.BeginPopup(popupId))
        {
            return;
        }

        if (encounter is null)
        {
            ImGui.TextDisabled(text.Get("当前没有可导出的战斗数据", "No encounter data to export"));
            ImGui.EndPopup();
            return;
        }

        DrawExportMenuItems(encounter, settings, text, localizeZoneName, onSendToChat, onNotifyFeedback);
        ImGui.EndPopup();
    }

    public static void DrawExportMenuItems(
        Encounter encounter,
        MeterSettings settings,
        UiText text,
        Func<uint?, string, string>? localizeZoneName,
        Action<Encounter, GameChatChannel, EncounterExportPreset>? onSendToChat,
        Action<string>? onNotifyFeedback = null)
    {
        if (ImGui.MenuItem(text.Get("复制全队摘要（单行）", "Copy party summary (one line)")))
        {
            CopyPreset(encounter, settings, text, localizeZoneName, EncounterExportPreset.PartySummary, onNotifyFeedback);
        }

        if (ImGui.MenuItem(text.Get("复制全队明细（多行）", "Copy party breakdown (multi-line)")))
        {
            CopyPreset(encounter, settings, text, localizeZoneName, EncounterExportPreset.PartyMultiline, onNotifyFeedback);
        }

        if (ImGui.MenuItem(text.Get("复制个人战绩摘要", "Copy self summary")))
        {
            CopyPreset(encounter, settings, text, localizeZoneName, EncounterExportPreset.SelfOnly, onNotifyFeedback);
        }

        if (ImGui.MenuItem(text.Get("复制治疗与过量摘要", "Copy healer & overheal summary")))
        {
            CopyPreset(encounter, settings, text, localizeZoneName, EncounterExportPreset.HealerSummary, onNotifyFeedback);
        }

        if (!string.IsNullOrWhiteSpace(settings.ExportCustomTemplate) &&
            ImGui.MenuItem(text.Get("复制自定义模板格式", "Copy custom template")))
        {
            CopyPreset(encounter, settings, text, localizeZoneName, EncounterExportPreset.Custom, onNotifyFeedback);
        }

        if (onSendToChat is not null)
        {
            ImGui.Separator();
            if (ImGui.BeginMenu(text.Get("发送到游戏聊天", "Send to game chat")))
            {
                if (ImGui.MenuItem(text.Get("默语 (/e) · 全队摘要", "Echo (/e) · Party summary")))
                {
                    onSendToChat(encounter, GameChatChannel.Echo, EncounterExportPreset.PartySummary);
                    onNotifyFeedback?.Invoke(text.Get("已发送到默语频道", "Sent to Echo chat"));
                }

                if (ImGui.MenuItem(text.Get("默语 (/e) · 仅个人", "Echo (/e) · Self only")))
                {
                    onSendToChat(encounter, GameChatChannel.Echo, EncounterExportPreset.SelfOnly);
                    onNotifyFeedback?.Invoke(text.Get("已发送到默语频道", "Sent to Echo chat"));
                }

                ImGui.Separator();
                if (ImGui.MenuItem(text.Get("小队 (/p) · 全队摘要", "Party (/p) · Party summary")))
                {
                    onSendToChat(encounter, GameChatChannel.Party, EncounterExportPreset.PartySummary);
                    onNotifyFeedback?.Invoke(text.Get("已发送到小队频道", "Sent to Party chat"));
                }

                if (ImGui.MenuItem(text.Get("团队 (/a) · 全队摘要", "Alliance (/a) · Party summary")))
                {
                    onSendToChat(encounter, GameChatChannel.Alliance, EncounterExportPreset.PartySummary);
                    onNotifyFeedback?.Invoke(text.Get("已发送到团队频道", "Sent to Alliance chat"));
                }

                if (ImGui.MenuItem(text.Get("部队 (/fc) · 全队摘要", "Free Company (/fc) · Party summary")))
                {
                    onSendToChat(encounter, GameChatChannel.FreeCompany, EncounterExportPreset.PartySummary);
                    onNotifyFeedback?.Invoke(text.Get("已发送到部队频道", "Sent to Free Company chat"));
                }

                ImGui.EndMenu();
            }
        }
    }

    private static void CopyPreset(
        Encounter encounter,
        MeterSettings settings,
        UiText text,
        Func<uint?, string, string>? localizeZoneName,
        EncounterExportPreset preset,
        Action<string>? onNotifyFeedback)
    {
        var formatted = EncounterTextExporter.Format(
            encounter,
            settings,
            text,
            localizeZoneName,
            preset,
            settings.ExportCustomTemplate,
            settings.ExportCustomRowTemplate);
        ImGui.SetClipboardText(formatted);
        onNotifyFeedback?.Invoke(text.Get("已复制战绩到剪贴板", "Copied encounter summary to clipboard"));
    }
}
