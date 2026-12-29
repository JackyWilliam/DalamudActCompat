using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// The slider for the size of DACT's own windows (see InterfaceSize; feedback d0f1b013: on a 4K
/// screen the text is tiny). The window it sits in is one of those windows, so a new size is
/// taken when the mouse is let go: a window that resized while the slider is dragged would pull
/// the slider away from the cursor, and every size passed on the way would have Dalamud build a
/// set of fonts. That takes a while, so the field says that it is working, when it is done and
/// when it could not be done.
/// </summary>
internal sealed class InterfaceSizeField
{
    /// <summary>How long a finished change is confirmed.</summary>
    internal static readonly TimeSpan ConfirmationTime = TimeSpan.FromSeconds(4);

    private int? dragged;

    /// <param name="percent">The stored size; set when the player has let go on another one.</param>
    /// <param name="retry">Builds the fonts of the chosen size again after that failed.</param>
    public bool Draw(UiText text, ref int percent, InterfaceSizeStatus status, Action retry)
    {
        DactUi.BeginField(text.Get("界面大小", "Interface size"));
        var steps = (dragged ?? percent) / InterfaceSize.Step;
        var moved = DactUi.SliderInt("interface-size", ref steps,
            InterfaceSize.Smallest / InterfaceSize.Step, InterfaceSize.Largest / InterfaceSize.Step, $"{steps * InterfaceSize.Step}%");
        var settled = Settle(moved ? steps * InterfaceSize.Step : null, ImGui.IsMouseDown(ImGuiMouseButton.Left));
        var changed = settled is { } next && next != percent;
        if (changed) percent = settled!.Value;
        DrawStatus(text, status, retry);
        DactUi.EndField();
        return changed;
    }

    private static void DrawStatus(UiText text, InterfaceSizeStatus status, Action retry)
    {
        if (status.State == InterfaceSizeState.Preparing) LoadingBar.Draw(ImGui.GetContentRegionAvail().X);
        var color = status.State switch
        {
            InterfaceSizeState.Preparing => DactTheme.Palette.Text,
            InterfaceSizeState.Failed => DactUi.Danger,
            _ => IsJustDone(status) ? DactTheme.Palette.Accent : DactUi.HintColor,
        };
        DactUi.Wrapped(Describe(text, status), color, DactFonts.Small);
        if (status.State == InterfaceSizeState.Failed && DactUi.Button(text.Get("再试一次", "Try again") + "##interface-size-retry")) retry();
    }

    /// <summary>The size to take now, if any: the one the slider was left on, once the mouse is let go.</summary>
    internal int? Settle(int? movedTo, bool mouseHeld)
    {
        if (movedTo is { } value) dragged = value;
        if (mouseHeld || dragged is not { } settled) return null;
        dragged = null;
        return settled;
    }

    internal static string Describe(UiText text, InterfaceSizeStatus status) => status.State switch
    {
        InterfaceSizeState.Preparing => text.Format(
            $"正在准备 {status.Percent}% 的字体（{Seconds(status)} 秒），好了会自动换过去。",
            $"Preparing the fonts for {status.Percent}% ({Seconds(status)} s). The size changes by itself when they are ready."),
        InterfaceSizeState.Failed => text.Format(
            $"{status.Percent}% 的字体没有准备好，现在还是 {status.ShownPercent}%。",
            $"The fonts for {status.Percent}% could not be prepared; the size is still {status.ShownPercent}%."),
        _ when IsJustDone(status) => text.Format($"已换成 {status.Percent}%。", $"Now at {status.Percent}%."),
        _ => text.Get("只改 DACT 自己的窗口，战斗统计和悬浮窗不变。", "Changes DACT's own windows only; the combat meter and overlays stay as they are."),
    };

    private static bool IsJustDone(InterfaceSizeStatus status)
        => status is { State: InterfaceSizeState.Settled, Elapsed: { } elapsed } && elapsed < ConfirmationTime;

    private static int Seconds(InterfaceSizeStatus status) => (int)status.Elapsed.GetValueOrDefault().TotalSeconds;
}
