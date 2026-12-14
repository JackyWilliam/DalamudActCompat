using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// Non-modal notice displayed once per unverified game version when Day-0 automatic
/// client-hook fallback activates after a game update.
/// </summary>
internal sealed class Day0HookNoticeWindow : Window
{
    private readonly UiText text;
    private readonly WindowDragController headerDrag = new();
    private readonly WindowFade fade = new();
    private readonly ISharedImmediateTexture logoTexture;
    private readonly Action<string> onAcknowledge;
    private ParserCaptureStatus? status;
    private string? acknowledgedGameVersion;
    private bool locateOnNextDraw;
    private bool outerFrameStylePushed;
    private bool suppressCloseAcknowledge;

    public Day0HookNoticeWindow(
        UiText text,
        ISharedImmediateTexture logoTexture,
        Action<string> onAcknowledge)
        : base("Day-0 客户端 Hook 解析提示###DalamudActCompatDay0HookNotice")
    {
        this.text = text;
        this.logoTexture = logoTexture;
        this.onAcknowledge = onAcknowledge;
        Size = new Vector2(580, 390);
        SizeCondition = ImGuiCond.Always;
        ShowCloseButton = false;
        RespectCloseHotkey = true;
        // Normal non-focus-stealing window so game controls are never interrupted on patch day.
        Flags = ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoSavedSettings |
                ImGuiWindowFlags.NoNavInputs |
                ImGuiWindowFlags.NoNavFocus |
                ImGuiWindowFlags.NoFocusOnAppearing;
    }

    public void Show(ParserCaptureStatus captureStatus)
    {
        status = captureStatus;
        acknowledgedGameVersion = null;
        suppressCloseAcknowledge = false;
        locateOnNextDraw = true;
        IsOpen = true;
    }

    public void CloseWithoutAcknowledging()
    {
        suppressCloseAcknowledge = true;
        IsOpen = false;
    }

    public override void OnOpen() => fade.Opened();

    public override void OnClose()
    {
        if (suppressCloseAcknowledge)
        {
            suppressCloseAcknowledge = false;
            return;
        }

        AcknowledgeCurrentVersion();
    }

    public override void PreDraw()
    {
        headerDrag.PrepareNextWindow(!locateOnNextDraw);
        if (locateOnNextDraw)
        {
            var viewport = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(
                viewport.Pos + (viewport.Size * 0.5f),
                ImGuiCond.Always,
                new Vector2(0.5f));
            locateOnNextDraw = false;
        }

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        DactTheme.PushStyleColor(ImGuiCol.Border, new Vector4(.208f, .251f, .420f, 1));
        outerFrameStylePushed = true;
        Flags = DactTheme.WindowFlags(Flags);
        if (!fade.Push())
        {
            CloseWithoutAcknowledging();
        }
    }

    public override void PostDraw()
    {
        fade.Pop();
        if (!outerFrameStylePushed)
        {
            return;
        }

        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        outerFrameStylePushed = false;
    }

    public override void Draw()
    {
        var current = status;
        if (current is null)
        {
            IsOpen = false;
            return;
        }

        WindowName = text.Get(
            "Day-0 免 Opcode 解析提示###DalamudActCompatDay0HookNotice",
            "Day-0 Client Hook Parser Notice###DalamudActCompatDay0HookNotice");
        ControlCenterWindow.PushTheme();
        try
        {
            DactUi.BeginFrame();
            DactTheme.DrawGameWindow();
            var s = DactUi.S;
            var min = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var line = Math.Max(1, s);
            var footer = 60 * s;
            var draw = ImGui.GetWindowDrawList();

            DrawHeader(min, size.X, 48 * s);
            draw.AddRectFilled(
                new Vector2(min.X, min.Y + 48 * s),
                new Vector2(min.X + size.X, min.Y + 48 * s + line),
                DactUi.U32(DactUi.DividerColor));

            ImGui.SetCursorScreenPos(new Vector2(min.X, min.Y + 48 * s + line));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(22, 18) * s);
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * s);
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            if (ImGui.BeginChild(
                    "day0-hook-notice-content",
                    new Vector2(-1, size.Y - 48 * s - line - footer),
                    false,
                    ImGuiWindowFlags.AlwaysUseWindowPadding))
            {
                using (DactUi.Gap(12))
                {
                    DrawContent(current);
                }
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(2);

            var footerTop = min.Y + size.Y - footer;
            draw.AddRectFilled(
                new Vector2(min.X, footerTop),
                new Vector2(min.X + size.X, footerTop + line),
                DactUi.U32(DactUi.DividerColor));

            var version = string.IsNullOrWhiteSpace(current.GameVersion) ? "unknown" : current.GameVersion;
            var footerHint = text.Format(
                $"当前版本（{version}）仅提示一次，不会重复弹出。",
                $"Shown once for version {version}; it will not repeat.");
            var confirm = text.Get("我知道了", "Got it");
            var buttonWidth = Math.Max(116 * s, DactUi.ButtonWidth(confirm, ButtonKind.Primary));
            var hintMaxWidth = Math.Max(80 * s, size.X - 44 * s - buttonWidth - 12 * s);
            DactUi.DrawText(
                draw,
                new Vector2(min.X + 22 * s, footerTop),
                footer,
                DactUi.Fit(footerHint, hintMaxWidth),
                DactUi.HintColor,
                DactFonts.Small);

            ImGui.SetCursorScreenPos(new Vector2(min.X + size.X - 22 * s - buttonWidth, footerTop + (footer - 32 * s) * .5f));
            if (DactUi.Button(confirm + "##day0-hook-confirm", ButtonKind.Primary, width: buttonWidth))
            {
                AcknowledgeCurrentVersion();
                IsOpen = false;
            }
        }
        finally
        {
            ControlCenterWindow.PopTheme();
        }
    }

    private void DrawHeader(Vector2 min, float width, float height)
    {
        var s = DactUi.S;
        var draw = ImGui.GetWindowDrawList();
        var logo = new Vector2(min.X + 14 * s, min.Y + (height - 26 * s) * .5f);
        draw.AddImageRounded(
            logoTexture.GetWrapOrEmpty().Handle,
            logo,
            logo + new Vector2(26 * s),
            Vector2.Zero,
            Vector2.One,
            ImGui.GetColorU32(Vector4.One),
            6 * s);

        var title = text.Get("Day-0 免 Opcode 解析", "Day-0 Client Hook Parser");
        var x = logo.X + 36 * s;
        DactUi.DrawText(draw, new Vector2(x, min.Y), height, title, DactTheme.Palette.Text);
        var dragLeft = x + DactUi.TextWidth(title) + 10 * s;

        var pill = text.Get("自动回退模式", "Auto Fallback");
        var right = min.X + width - 16 * s - DactUi.PillWidth(pill);
        DactUi.DrawPill(draw, new Vector2(right, min.Y + (height - 22 * s) * .5f), pill, PillTone.Warn);

        if (right - 8 * s > dragLeft)
        {
            ImGui.SetCursorScreenPos(new Vector2(dragLeft, min.Y));
            ImGui.InvisibleButton("##day0-hook-drag", new Vector2(right - 8 * s - dragLeft, height));
            headerDrag.HandleItem();
        }
    }

    private void DrawContent(ParserCaptureStatus current)
    {
        var version = string.IsNullOrWhiteSpace(current.GameVersion) ? "unknown" : current.GameVersion;
        DactUi.BeginCard("day0-hook-notice-card", null);
        DactUi.Text(
            text.Get(
                "已自动切换为免 Opcode 客户端 Hook 解析",
                "Switched automatically to opcode-free client hook parsing"),
            DactTheme.Palette.Accent,
            DactFonts.H2);
        DactUi.Wrapped(
            text.Format(
                $"检测到游戏版本已更新至 {version}，当前尚未适配原版 Opcode 抓包表。为保证版本更新当天不断档，DACT 已自动启用客户端 Hook 解析层。",
                $"The game updated to {version}, which does not yet have a verified opcode table. To avoid patch-day downtime, DACT automatically activated the opcode-free client hook parser."));
        DactUi.Divider();
        DactUi.Wrapped(
            text.Get(
                "• 实时统计、伤害明细、悬浮窗，以及 Cactbot 和触发器的大部分报点可以继续使用；少数依赖客户端 Hook 合成不了的数据（部分机制和 OverlayPlugin 扩展事件）的报点可能不响。",
                "• Live meters, combat details, overlays, and most Cactbot and trigger callouts keep working; a few that rely on data the client hooks cannot provide (some mechanics and OverlayPlugin extension events) may not fire."));
        DactUi.Wrapped(
            text.Get(
                "• 为避免向 FFLogs 提交与原版抓包存在差异的日志，已自动封锁本次解析记录的 FFLogs 上传（含实时上传与历史单场上传）。待新版本 Opcode 更新后将自动切回原版抓包并恢复上传。",
                "• Because hook-synthesized logs differ from original packet captures, FFLogs upload (including live upload and single-pull upload) is blocked for these logs. Uploads will resume automatically once opcodes are updated."),
            DactUi.Danger);
        DactUi.EndCard();
    }

    private void AcknowledgeCurrentVersion()
    {
        var version = status?.GameVersion?.Trim();
        if (string.IsNullOrEmpty(version) ||
            string.Equals(acknowledgedGameVersion, version, StringComparison.Ordinal))
        {
            return;
        }

        acknowledgedGameVersion = version;
        onAcknowledge(version);
    }
}
