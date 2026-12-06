using Dalamud.Bindings.ImGui;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

internal static class ParserCaptureModeSelector
{
    private static readonly ParserCaptureMode[] Options =
        [ParserCaptureMode.Auto, ParserCaptureMode.OpcodePacket, ParserCaptureMode.ClientHook];

    public static void DrawField(
        UiText text,
        PluginConfiguration configuration,
        ParserCaptureStatus? captureStatus,
        Action<ParserCaptureMode>? setMode)
    {
        var current = Day0ParserPolicy.Normalize(configuration.ParserCaptureMode);
        DactUi.BeginField(text.Get("解析数据源（Day-0）", "Parser capture backend (Day-0)"));
        var index = Array.IndexOf(Options, current);
        var changed = DactUi.Select(
            "parser-capture-mode",
            Options.Select(mode => Format(text, mode)).ToArray(),
            ref index);
        if (ImGui.IsItemHovered())
        {
            DactUi.Tooltip(text.Get(
                "自动模式：已适配版本沿用原版 Opcode 抓包（支持 FF Logs 排榜），遇到未适配新版本或抓包初始化失败时自动切换为免 Opcode 的客户端 Hook 解析。切换后会自动重启解析器。",
                "Auto keeps the verified opcode packet pipeline on supported builds (FF Logs ranking-safe) and automatically falls back to opcode-free client hooks on Day-0 builds or hook failures. Changing this restarts the parser."));
        }

        var hint = captureStatus is null || captureStatus.ActiveBackend == ParserCaptureBackend.Inactive
            ? text.Get("已适配版本默认使用原版抓包，不影响现有功能。", "Verified builds keep the original packet pipeline with zero impact.")
            : FormatRuntimeSummary(text, captureStatus);
        DactUi.EndField(hint);

        if (!changed || index < 0 || Options[index] == current)
        {
            return;
        }

        var next = Options[index];
        if (setMode is not null)
        {
            setMode(next);
        }
        else
        {
            configuration.ParserCaptureMode = next;
        }
    }

    internal static string Format(UiText text, ParserCaptureMode mode) => mode switch
    {
        ParserCaptureMode.OpcodePacket => text.Get("仅原版 Opcode 抓包", "Opcode packet only"),
        ParserCaptureMode.ClientHook => text.Get("强制客户端 Hook（免 Opcode）", "Force client hooks (opcode-free)"),
        _ => text.Get("自动（原版抓包 + Day-0 Hook 兜底）", "Auto (Opcode + Day-0 Hook fallback)"),
    };

    internal static string FormatBackendLabel(UiText text, ParserCaptureBackend backend) => backend switch
    {
        ParserCaptureBackend.OpcodePacket => text.Get("原版 Opcode 抓包", "Opcode packet"),
        ParserCaptureBackend.ClientHookAutoFallback => text.Get("Day-0 客户端 Hook（自动兜底）", "Day-0 Client Hook (auto fallback)"),
        ParserCaptureBackend.ClientHookForced => text.Get("客户端 Hook（手动强制）", "Client Hook (forced)"),
        _ => text.Get("未运行", "Inactive"),
    };

    private static string FormatRuntimeSummary(UiText text, ParserCaptureStatus status)
    {
        var label = FormatBackendLabel(text, status.ActiveBackend);
        if (status.IsClientHookActive)
        {
            return text.Format(
                $"当前：{label}（{status.ActiveHooks.Count} 个 Hook，已合成 {status.SynthesizedLineCount} 行，已封锁 FFLogs 上传）",
                $"Active: {label} ({status.ActiveHooks.Count} hooks, {status.SynthesizedLineCount} lines synthesized; FFLogs upload blocked)");
        }

        return status.IsRankingSafe
            ? text.Format(
                $"当前：{label}（已验证 / 可上传 FFLogs）",
                $"Active: {label} (verified / FFLogs upload enabled)")
            : text.Format(
                $"当前：{label}（未验证 / 已封锁 FFLogs 上传）",
                $"Active: {label} (unverified / FFLogs upload blocked)");
    }
}
