using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// A window that appears on its own and stays until it is answered: no title bar, no close button,
/// one thin border.
/// </summary>
internal abstract class CenteredNoticeWindow : Window
{
    private readonly Func<bool> canShow;
    private readonly Vector2 anchor;
    private readonly Vector2 pivot;
    private readonly float width;
    private readonly ImGuiWindowFlags usualFlags;
    private readonly WindowFade fade = new();
    private int lastFrame = -2;
    private bool closing;
    private bool stylePushed;

    // The window's pivot sits on the screen's anchor, both as fractions of the size.
    protected CenteredNoticeWindow(string id, float width, Vector2 anchor, Vector2 pivot, Func<bool> canShow)
        : base(id,
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize |
            // Never take keyboard focus from the game: the player may be moving when it appears.
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoNavInputs)
    {
        this.canShow = canShow;
        this.anchor = anchor;
        this.pivot = pivot;
        this.width = width;
        usualFlags = Flags;
        ShowCloseButton = false;
        // Only its own buttons answer it, so Esc pressed for a game menu cannot dismiss it unseen.
        RespectCloseHotkey = false;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    // Open but held back (combat, duty, another required window) is not on screen. One that is
    // fading out has been answered.
    public bool IsVisible => IsOpen && !closing && MayShow;

    protected virtual bool MayShow => canShow();

    // An answer usually makes canShow false at once, and the window still has to fade out.
    public override bool DrawConditions() => closing || MayShow;

    // Use these instead of IsOpen, which makes the window pop in and out.
    protected void Show()
    {
        (IsOpen, closing, lastFrame) = (true, false, -2);
    }

    protected void Close()
    {
        closing = true;
        fade.RequestClose();
    }

    public override void OnClose() => closing = false;

    public override void PreDraw()
    {
        DactUi.BeginFrame();
        // It opens long before it is let through, so OnOpen would be too early.
        var frame = ImGui.GetFrameCount();
        if (!closing && frame - lastFrame > 1) fade.Opened();
        lastFrame = frame;
        // The answer has been given: another click while it fades must not give a second one.
        Flags = closing ? usualFlags | ImGuiWindowFlags.NoMouseInputs : usualFlags;
        var s = DactUi.S;
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSizeConstraints(new Vector2(width * s, 0), new Vector2(width * s, float.MaxValue));
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * anchor, ImGuiCond.Always, pivot);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(24 * s, 22 * s));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, Math.Max(1, s));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, DactUi.PaneFill(DactTheme.Palette.Raised));
        ImGui.PushStyleColor(ImGuiCol.Border, DactUi.PaneBorder(DactTheme.Palette.Accent with { W = .55f }));
        stylePushed = true;
        if (!fade.Push()) IsOpen = false;
    }

    public sealed override void Draw()
    {
        ControlCenterWindow.PushTheme();
        try
        {
            DactUi.DrawSkinPane();
            using (DactUi.Gap(12)) DrawContent();
        }
        finally
        {
            ControlCenterWindow.PopTheme();
        }
    }

    protected abstract void DrawContent();

    public override void PostDraw()
    {
        if (!stylePushed) return;
        fade.Pop();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
        stylePushed = false;
    }
}
