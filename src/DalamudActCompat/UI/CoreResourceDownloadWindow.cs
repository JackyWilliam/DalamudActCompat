using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Infrastructure.Resources;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// Asks whether to download the core components. They are optional: the answer "not now" is
/// remembered, and the extensions page still offers the download afterwards.
/// </summary>
internal sealed class CoreResourceDownloadWindow : CenteredNoticeWindow
{
    private const float ProgressHeight = 8;

    private readonly UiText text;
    private readonly Func<ResourcePackOperationStatus> getStatus;
    private readonly Func<long> getDownloadSize;
    private readonly Action startDownload;
    private readonly Action cancelDownload;
    private readonly Action declineDownload;

    // Whether the player opened it. Only then may it cover a fight.
    private bool asked;

    // Looked up in the background when it opens: it takes reading what is installed.
    private Task<long>? downloadSize;

    public CoreResourceDownloadWindow(
        UiText text,
        Func<ResourcePackOperationStatus> getStatus,
        Func<long> getDownloadSize,
        Action startDownload,
        Action cancelDownload,
        Action declineDownload,
        Func<bool> isQuiet)
        : base("###DalamudActCompatCoreResourceDownload", 460, new Vector2(.5f), new Vector2(.5f), isQuiet)
    {
        this.text = text;
        this.getStatus = getStatus;
        this.getDownloadSize = getDownloadSize;
        this.startDownload = startDownload;
        this.cancelDownload = cancelDownload;
        this.declineDownload = declineDownload;
    }

    /// <summary>The player asked for it, by opening DACT or from the extensions page.</summary>
    public void Open()
    {
        asked = true;
        OpenWithSize();
    }

    /// <summary>A download failed by itself. This can wait until nothing is being fought.</summary>
    public void OpenWhenQuiet()
    {
        asked = false;
        OpenWithSize();
    }

    private void OpenWithSize()
    {
        downloadSize = Task.Run(getDownloadSize);
        Show();
    }

    protected override bool MayShow => asked || base.MayShow;

    public void Dismiss() => Close();

    protected override void DrawContent()
    {
        var status = getStatus();
        DactUi.Text(text.Get("核心组件", "Core components"), DactTheme.Palette.Gold, DactFonts.H2);
        DactUi.Wrapped(text.Get(
            "不下载也能用战斗统计和悬浮窗。触发器、鲶鱼精邮差这类 ACT 扩展，还有 FFLogs 上传，要有它才能用。",
            "The meter and overlays work without them. ACT extensions such as Triggernometry and PostNamazu, and FFLogs uploads, need them."));

        if (status.State == ResourcePackOperationState.Downloading) DrawProgress(status);
        else DrawQuestion(status);
    }

    private void DrawProgress(ResourcePackOperationStatus status)
    {
        DactUi.Text(text.Format($"下载中 {status.ProgressPercent}%", $"Downloading {status.ProgressPercent}%"));
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, DactTheme.Palette.Accent);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, DactUi.Field);
        ImGui.ProgressBar(status.ProgressPercent / 100f, new Vector2(-1, ProgressHeight * DactUi.S), string.Empty);
        ImGui.PopStyleColor(2);

        // The window has no close button, so waiting for a slow download needs a way out.
        if (DactUi.Button(text.Get("在后台下载", "Continue in the background") + "##core-background", ButtonKind.Primary)) Close();
        var cancel = text.Get("取消下载", "Cancel download");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(cancel));
        if (DactUi.Button(cancel + "##core-cancel")) cancelDownload();
    }

    private void DrawQuestion(ResourcePackOperationStatus status)
    {
        var failed = !string.IsNullOrWhiteSpace(status.FailureMessage);
        if (failed)
        {
            DactUi.Wrapped(text.Get(
                "上次没有下载成功，可能是连不上 GitHub。可以换个网络再试。",
                "The last download failed, possibly because GitHub could not be reached. Try again on another network."),
                DactUi.Danger, DactFonts.Small);
        }

        DactUi.Text(text.Get("是否下载核心组件？", "Download core components?"));
        if (downloadSize is { IsCompletedSuccessfully: true, Result: > 0 and var bytes })
        {
            var size = Math.Max(1, (int)Math.Round(bytes / 1_000_000d));
            ImGui.SameLine(0, 8 * DactUi.S);
            DactUi.Text(text.Format($"约 {size} MB", $"about {size} MB"), DactUi.HintColor);
        }

        var download = failed ? text.Get("重试下载", "Retry download") : text.Get("下载", "Download");
        if (DactUi.Button(download + "##core-download", ButtonKind.Primary, "download")) startDownload();

        var decline = text.Get("暂不下载", "Not now");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(decline));
        if (DactUi.Button(decline + "##core-decline"))
        {
            declineDownload();
            Close();
        }

        if (!failed)
        {
            DactUi.Hint(text.Get(
                "选「暂不下载」以后不会再弹出来。想要的时候，到「扩展」页点「下载扩展组件」。",
                "After Not now this does not come up again. To get them later, use Download extension components on the Extensions page."));
            return;
        }

        // Without it, somebody who only wants the window out of the way would switch the download
        // off for good, and after the next update the extensions they use would be gone.
        var close = text.Get("先关掉", "Close");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(close, ButtonKind.Ghost));
        if (DactUi.Button(close + "##core-close", ButtonKind.Ghost)) Close();

        DactUi.Hint(text.Get(
            "「暂不下载」以后不会再弹出来，更新后也不会自动下载；想要时到「扩展」页点「下载扩展组件」。「先关掉」只关这一次，下次打开 DACT 会再试。",
            "After Not now this does not come up again and updates do not download them either; get them from Download extension components on the Extensions page. Close only closes it this time, and DACT tries again the next time it opens."));
    }
}
