using System.Drawing;

namespace DalamudActCompat.ActRuntime;

public enum OverlayRenderMode
{
    NativeInGame = 0,
    LegacyWinForms = 1,
}

public sealed class GameUiFusionSettings
{
    // In-game rendering is opt-in: it changes how every HTML overlay and Cactbot is drawn and
    // positioned, and has not been tested in the game yet. Existing users keep the WinForms
    // windows they have until they switch it on themselves.
    public OverlayRenderMode RenderMode { get; set; } = OverlayRenderMode.LegacyWinForms;

    public bool NativeCactbotRaidboss { get; set; } = true;

    public bool HideDuringCutscene { get; set; } = true;

    public bool HideDuringGpose { get; set; } = true;

    public bool HideWhenGameUiHidden { get; set; } = true;

    public bool HideDuringZoneTransition { get; set; } = true;

    public bool HideDuringQuestDialogue { get; set; }

    public bool ApplyFusionToCombatMeter { get; set; } = true;

    public int OffscreenOverlayTargetFps { get; set; } = 30;

    public bool Normalize()
    {
        var changed = false;
        if (!Enum.IsDefined(RenderMode))
        {
            RenderMode = OverlayRenderMode.LegacyWinForms;
            changed = true;
        }

        var normalizedFps = OffscreenOverlayTargetFps switch
        {
            <= 15 => 15,
            <= 30 => 30,
            _ => 60,
        };
        if (OffscreenOverlayTargetFps != normalizedFps)
        {
            OffscreenOverlayTargetFps = normalizedFps;
            changed = true;
        }

        return changed;
    }

    public GameUiFusionSettings Clone() => new()
    {
        RenderMode = RenderMode,
        NativeCactbotRaidboss = NativeCactbotRaidboss,
        HideDuringCutscene = HideDuringCutscene,
        HideDuringGpose = HideDuringGpose,
        HideWhenGameUiHidden = HideWhenGameUiHidden,
        HideDuringZoneTransition = HideDuringZoneTransition,
        HideDuringQuestDialogue = HideDuringQuestDialogue,
        ApplyFusionToCombatMeter = ApplyFusionToCombatMeter,
        OffscreenOverlayTargetFps = OffscreenOverlayTargetFps,
    };
}

public enum OffscreenOverlayStatus
{
    Idle,
    Initializing,
    Ready,
    Error,
}

public readonly record struct OffscreenFrameSnapshot(
    byte[] RgbaPixels,
    int Width,
    int Height,
    long FrameId);

public enum NativeCactbotAlertLevel
{
    Info,
    Alert,
    Alarm,
}

public sealed record NativeCactbotAlertItem(
    NativeCactbotAlertLevel Level,
    string Text,
    long ObservedTimestamp);

public sealed record NativeCactbotTimelineItem(
    string Key,
    string LeftText,
    string CenterText,
    string RightText,
    double DurationSeconds,
    double RemainingSeconds,
    double ElapsedSeconds,
    bool IsSoon,
    bool IsRemoving,
    string StyleFill,
    string ForegroundColor,
    string BackgroundColor,
    long SyncedTimestamp,
    string Toward = "right");

public sealed record NativeCactbotSnapshot(
    bool AlertsDisabled,
    bool TimelineDisabled,
    IReadOnlyList<NativeCactbotAlertItem> Alarms,
    IReadOnlyList<NativeCactbotAlertItem> Alerts,
    IReadOnlyList<NativeCactbotAlertItem> Infos,
    IReadOnlyList<NativeCactbotTimelineItem> Timelines,
    long CapturedTimestamp,
    long Version,
    bool IsTimelineReversed = false,
    int MaxTimelineRows = 6)
{
    public static NativeCactbotSnapshot Empty { get; } = new(
        false,
        false,
        [],
        [],
        [],
        [],
        0,
        0);
}

/// <summary>An overlay page, however it gets on screen.</summary>
public interface IHtmlOverlayHost : IDisposable
{
    string OverlayTitle { get; }

    bool IsOverlayMode { get; }

    bool IsShown { get; }

    bool IsVisibleEditing { get; }

    IReadOnlyCollection<int> BrowserProcessIds { get; }

    Task ShutdownCompletion { get; }

    bool Navigate(Uri uri);

    bool Reload();

    void Show();

    void Hide();

    void SetTemporarilyHidden(bool hidden);

    void SetCombatState(bool inCombat);

    void ApplySettings();

    void ResetRegistrationAndLayout();

    string ChooseCactbotDirectory(string currentDirectory);
}

/// <summary>
/// A page without a window of its own: DACT draws it inside the game and hands it the input.
/// A desktop window does both itself, so it must not have to pretend here.
/// </summary>
public interface IOffscreenOverlayHost : IHtmlOverlayHost
{
    bool IsSuppressedOrHidden { get; }

    bool IsCactbotRaidboss { get; }

    OffscreenOverlayStatus Status { get; }

    string StatusDetail { get; }

    HtmlOverlayWindowSettings? Settings { get; }

    Size DefaultSize { get; }

    int ViewportWidth { get; }

    int ViewportHeight { get; }

    NativeCactbotSnapshot LatestCactbotSnapshot { get; }

    bool TryGetLatestFrame(out OffscreenFrameSnapshot frame);

    void ResizeViewport(int width, int height);

    void SetCapturePolicy(bool captureVisuals, int targetFps);

    void ForwardMouseMove(float x, float y, int buttons);

    void ForwardMouseButton(bool down, int button, float x, float y, int clickCount, int buttons);

    void ForwardMouseWheel(float x, float y, float deltaX, float deltaY);

    void ForwardKeyEvent(bool down, int virtualKey, string key, string code, int modifiers);

    void ForwardTextInput(string text);
}
