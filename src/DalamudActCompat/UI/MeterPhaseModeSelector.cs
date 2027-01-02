using DalamudActCompat.Meter;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>战斗统计 · 统计: whether the meters offer phases, and what they show first.</summary>
internal static class MeterPhaseModeSelector
{
    public static bool DrawField(UiText text, PluginConfiguration configuration)
    {
        var settings = configuration.Meter;
        var options = Enum.GetValues<MeterPhaseMode>();
        var index = Array.IndexOf(options, settings.PhaseMode);

        DactUi.BeginField(text.Get("分 P 数据", "Phase data"));
        var changed = DactUi.Select("meter-phase-mode", options.Select(option => Label(text, option)).ToArray(), ref index) &&
                      index >= 0 && options[index] != settings.PhaseMode;
        if (changed) settings.PhaseMode = options[index];
        DactUi.EndField(text.Get(
            "绝境战里可以按 P 看统计窗口的各项数据，P 的编号和 FFLogs 一样。打开后，统计窗口上会多一个选 P 的按钮。",
            "In ultimate raids the meter can show its data by phase, numbered as on FFLogs. When on, the meter gets a button to choose the phase."));
        return changed;
    }

    private static string Label(UiText text, MeterPhaseMode mode) => mode switch
    {
        MeterPhaseMode.WholeFight => text.Get("打开，先看整场", "On, whole fight first"),
        MeterPhaseMode.CurrentPhase => text.Get("打开，跟着当前 P", "On, follow the current phase"),
        _ => text.Get("关闭，只看整场", "Off, whole fight only"),
    };
}
