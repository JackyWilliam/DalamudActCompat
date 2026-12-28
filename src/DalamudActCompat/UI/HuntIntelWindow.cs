using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// The hunt intel list in a window of its own, so it can stay on screen while the player travels and
// the control centre is closed. Framed like 运行状态, as every secondary window is.
internal sealed class HuntIntelWindow : Window
{
    private readonly HuntIntelFeature hunts;
    private readonly UiText text;
    private readonly ISharedImmediateTexture logoTexture;
    private readonly Action<bool> openPage;
    private readonly HuntListView list;
    private readonly WindowDragController headerDrag = new();
    private readonly WindowFade fade = new();
    private bool outerFrameStylePushed;

    // openPage opens the 狩猎情报 page of the control centre; true goes straight to its settings.
    public HuntIntelWindow(HuntIntelFeature hunts, UiText text, ISharedImmediateTexture logoTexture, Action saveConfiguration, Action<bool> openPage)
        : base("狩猎情报###DalamudActCompatHunts")
    {
        this.hunts = hunts;
        this.text = text;
        this.logoTexture = logoTexture;
        this.openPage = openPage;
        list = new HuntListView(hunts, text, saveConfiguration, () => openPage(true));
        Size = new Vector2(400, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340, 200),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    }

    // The command closes the window the way its own button does.
    public void ToggleAnimated()
    {
        if (IsOpen) fade.RequestClose();
        else IsOpen = true;
    }

    public override void OnOpen() => fade.Opened();

    public override void PreDraw()
    {
        headerDrag.PrepareNextWindow();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        DactTheme.PushStyleColor(ImGuiCol.Border, new Vector4(.208f, .251f, .420f, 1));
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        outerFrameStylePushed = true;
        Flags = DactTheme.WindowFlags(Flags);
        // Pushed last so it nests inside this window's other style pushes (WindowFade).
        if (!fade.Push()) IsOpen = false;
    }

    public override void PostDraw()
    {
        fade.Pop();
        if (!outerFrameStylePushed) return;
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
        outerFrameStylePushed = false;
    }

    public override void Draw()
    {
        WindowName = text.Get("狩猎情报###DalamudActCompatHunts", "Hunt intel###DalamudActCompatHunts");
        ControlCenterWindow.PushTheme();
        try
        {
            DactUi.BeginFrame();
            DactTheme.DrawGameWindow();
            list.Update();
            var s = DactUi.S;
            var min = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var line = Math.Max(1, s);
            var vapor = DactTheme.Palette.Vapor;
            DrawHeader(min, size.X, 48 * s);
            if (!vapor)
                ImGui.GetWindowDrawList().AddRectFilled(new Vector2(min.X, min.Y + 48 * s), new Vector2(min.X + size.X, min.Y + 48 * s + line),
                    DactUi.U32(DactUi.DividerColor));
            // Everything stays inside 艾欧泽亚's metal rim, like the contents of 运行状态.
            var side = DactTheme.GameFrameSideInset + 12 * s;
            var top = min.Y + 48 * s + (vapor ? 3 * s : line) + 10 * s;
            var width = size.X - 2 * side;
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * s);
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.SetCursorScreenPos(new Vector2(min.X + side, top));
            if (ImGui.BeginChild("hunt-window-body", new Vector2(width, min.Y + size.Y - DactTheme.GameFrameBottomInset - 10 * s - top), false,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            {
                using (DactUi.Gap(8)) DrawBody(width);
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            if (vapor) VaporMacSkin.DrawOverlayEffects(ImGui.GetWindowDrawList(), s);
        }
        finally
        {
            ControlCenterWindow.PopTheme();
        }
    }

    private void DrawBody(float width)
    {
        if (!hunts.Settings.Enabled)
        {
            DactUi.Hint(text.Get("狩猎情报已关闭。", "Hunt intel is off."));
            if (DactUi.Button(text.Get("去打开", "Turn it on") + "##hunt-window-start", ButtonKind.Primary)) openPage(false);
            return;
        }
        // Only a connection that needs explaining takes up a line here; normally the list starts at once.
        var (status, tone) = list.Status();
        if (tone != PillTone.Ok) DactUi.Pill(status, tone, maxWidth: width);
        list.DrawFilter(width);
        // The filter stays put while the rows scroll under it.
        if (ImGui.BeginChild("hunt-window-rows", Vector2.Zero, false))
        {
            if (DactTheme.Palette.Vapor) VaporMacSkin.DrawScrollbar();
            list.DrawRows();
        }
        ImGui.EndChild();
    }

    private void DrawHeader(Vector2 min, float width, float height)
    {
        var s = DactUi.S;
        var draw = ImGui.GetWindowDrawList();
        if (DactTheme.Palette.Vapor) VaporMacSkin.DrawTitleBar(draw, min, width, height, s);
        var logo = new Vector2(min.X + 14 * s, min.Y + (height - 26 * s) * .5f);
        var title = text.Get("狩猎情报", "Hunt intel");
        var count = list.Count == 0 ? string.Empty : text.Format($"{list.Count} 条", $"{list.Count} entries");
        var x = logo.X + 36 * s;
        var dragLeft = x + DactUi.TextWidth(title) + 10 * s + DactUi.TextWidth(count, DactFonts.Small) + 8 * s;
        if (DactTheme.Palette.Vapor)
            VaporMacSkin.DrawTitlePlate(draw, new Vector2(logo.X - 6 * s, min.Y + 6 * s), new Vector2(dragLeft, min.Y + height - 6 * s), s);
        if (DactTheme.Palette.Vapor) VaporMacSkin.DrawLogo(draw, logo, 26 * s);
        else draw.AddImageRounded(logoTexture.GetWrapOrEmpty().Handle, logo, logo + new Vector2(26 * s), Vector2.Zero, Vector2.One,
            ImGui.GetColorU32(Vector4.One), 6 * s);
        DactUi.DrawText(draw, new Vector2(x, min.Y), height, title, DactTheme.Palette.Text);
        DactUi.DrawText(draw, new Vector2(x + DactUi.TextWidth(title) + 10 * s, min.Y), height, count, DactUi.HintColor, DactFonts.Small);

        var right = min.X + width - 10 * s - 28 * s;
        ImGui.SetCursorScreenPos(new Vector2(right, min.Y + (height - 28 * s) * .5f));
        if (DactUi.IconButton("##hunt-window-close", "close", text.Get("关闭", "Close"))) fade.RequestClose();
        right -= 34 * s;
        ImGui.SetCursorScreenPos(new Vector2(right, min.Y + (height - 28 * s) * .5f));
        if (DactUi.IconButton("##hunt-window-settings", "gear", text.Get("设置", "Settings"))) openPage(true);
        // The whole rest of the header moves the window, title included: it is a small window and
        // the free part alone would be a small target.
        ImGui.SetCursorScreenPos(min);
        ImGui.InvisibleButton("##hunt-window-drag", new Vector2(right - 6 * s - min.X, height));
        headerDrag.HandleItem();
    }
}
