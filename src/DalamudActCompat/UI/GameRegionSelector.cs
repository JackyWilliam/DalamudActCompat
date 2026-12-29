using Dalamud.Bindings.ImGui;
using DalamudActCompat.Plugin;
using DalamudActCompat.Protocol;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

internal static class GameRegionSelector
{
    public static void Draw(
        UiText text,
        GameRegionSelection selection,
        Action<GameRegionMode> setMode)
    {
        var label = text.Get("游戏区域", "Game region");
        ImGui.SetNextItemWidth(Math.Min(ImGui.CalcItemWidth(), Math.Max(1,
            ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X - ImGui.GetStyle().ItemInnerSpacing.X)));
        if (DactTheme.BeginCombo(
                label,
                FormatMode(text, selection.Mode, selection.EffectiveRegion)))
        {
            foreach (var mode in Enum.GetValues<GameRegionMode>())
            {
                if (ImGui.Selectable(
                        FormatMode(text, mode, ResolvePreviewRegion(mode, selection)),
                        mode == selection.Mode))
                {
                    setMode(mode);
                }

                if (mode == selection.Mode)
                {
                    ImGui.SetItemDefaultFocus();
                }
            }
            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
        {
            DactUi.Tooltip(text.Get(
                "自动模式读取游戏 Framework 的原生客户端区域值，不使用 Dalamud 语言或安装路径；手动切换会立即刷新解析器和正在运行的扩展 Host。",
                "Auto reads the game's native client region value from Framework, not the Dalamud language or installation path. A manual change immediately refreshes the parser and active extension Hosts."));
        }

        // Region chooses packet/opcode tables, while language continues to follow the client
        // so a manual override never changes localized action names or log parsing.
        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(FormatDetectionStatus(text, selection));
        ImGui.PopTextWrapPos();
    }

    // 1.0 stacked field: label, full-width select, detection status as the hint.
    public static void DrawField(UiText text, GameRegionSelection selection, Action<GameRegionMode> setMode)
    {
        var modes = Enum.GetValues<GameRegionMode>();
        DactUi.BeginField(text.Get("游戏区域", "Game region"));
        var index = Array.IndexOf(modes, selection.Mode);
        if (DactUi.Select("game-region", modes.Select(mode => FormatMode(text, mode, ResolvePreviewRegion(mode, selection))).ToArray(), ref index) &&
            index >= 0 && modes[index] != selection.Mode)
            setMode(modes[index]);
        if (ImGui.IsItemHovered())
            DactUi.Tooltip(text.Get(
                "自动模式读取游戏 Framework 的原生客户端区域值，不使用 Dalamud 语言或安装路径；手动切换会立即刷新解析器和正在运行的扩展 Host。",
                "Auto reads the game's native client region value from Framework, not the Dalamud language or installation path. A manual change immediately refreshes the parser and active extension Hosts."));
        DactUi.EndField(FormatDetectionStatus(text, selection));
    }

    private static HostGameRegion ResolvePreviewRegion(
        GameRegionMode mode,
        GameRegionSelection selection)
        => mode switch
        {
            GameRegionMode.Chinese => HostGameRegion.Chinese,
            GameRegionMode.Global => HostGameRegion.Global,
            _ => selection.DetectedRegion,
        };

    private static string FormatMode(
        UiText text,
        GameRegionMode mode,
        HostGameRegion region)
        => mode switch
        {
            GameRegionMode.Chinese => text.Get("国服（手动）", "China (manual)"),
            GameRegionMode.Global => text.Get("国际服（手动）", "Global (manual)"),
            _ => text.Format(
                $"自动检测（{FormatRegion(text, region)}）",
                $"Auto ({FormatRegion(text, region)})"),
        };

    internal static string FormatRegion(UiText text, HostGameRegion region)
        => region == HostGameRegion.Chinese
            ? text.Get("国服", "China")
            : text.Get("国际服", "Global");

    private static string FormatLanguage(UiText text, HostClientLanguage language)
        => language switch
        {
            HostClientLanguage.Chinese => text.Get("简体中文", "Simplified Chinese"),
            HostClientLanguage.Japanese => text.Get("日语", "Japanese"),
            HostClientLanguage.German => text.Get("德语", "German"),
            HostClientLanguage.French => text.Get("法语", "French"),
            HostClientLanguage.Korean => text.Get("韩语", "Korean"),
            _ => text.Get("英语", "English"),
        };

    private static string FormatDetectionStatus(UiText text, GameRegionSelection selection)
    {
        var language = FormatLanguage(text, selection.ClientLanguage);
        if (!selection.HasDetectedRegion)
        {
            return selection.IsManualOverride
                ? text.Format(
                    $"当前：{FormatRegion(text, selection.EffectiveRegion)}（手动） · 无法读取游戏区域 · 语言：{language}",
                    $"Current: {FormatRegion(text, selection.EffectiveRegion)} (manual) · Game region unavailable · Language: {language}")
                : text.Format(
                    $"无法读取游戏区域，暂按国际服处理 · 可手动选择 · 语言：{language}",
                    $"Game region unavailable; using Global · Manual selection is available · Language: {language}");
        }

        return selection.IsManualOverride
            ? text.Format(
                $"当前：{FormatRegion(text, selection.EffectiveRegion)}（手动） · 自动检测：{FormatRegion(text, selection.DetectedRegion)}（游戏客户端） · 语言：{language}",
                $"Current: {FormatRegion(text, selection.EffectiveRegion)} (manual) · Detected: {FormatRegion(text, selection.DetectedRegion)} (game client) · Language: {language}")
            : text.Format(
                $"已自动检测：{FormatRegion(text, selection.EffectiveRegion)}（游戏客户端） · 语言：{language}",
                $"Detected: {FormatRegion(text, selection.EffectiveRegion)} (game client) · Language: {language}");
    }
}
