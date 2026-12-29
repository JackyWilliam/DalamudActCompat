using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// A message from the project that, while it is published, every player sees once: after updating to
/// the first version that has it, or when DACT starts for the first time. Later updates do not repeat it.
/// </summary>
internal sealed class ProjectAnnouncementWindow : CenteredNoticeWindow
{
    // Taken down: nobody sees it, not even players who never confirmed it. The window stays for a later
    // message; before turning this on again, the text needs a new CurrentId and a fresh check.
    private static readonly bool Published = false;
    // Change this together with the text: a player who confirmed one message must still see the next.
    // A new check date alone is the same message, so it keeps this and does not show it again.
    internal const string CurrentId = "2026-12-tigeract-attribution";
    private readonly UiText text;
    private readonly Action<string> acknowledge;

    public ProjectAnnouncementWindow(UiText text, string? acknowledgedId, Func<bool> canShow, Action<string> acknowledge)
        : base("##DalamudActCompatProjectAnnouncement", 640, new Vector2(.5f, .42f), new Vector2(.5f), canShow)
    {
        this.text = text;
        this.acknowledge = acknowledge;
        IsOpen = ShouldShow(acknowledgedId);
    }

    internal static bool ShouldShow(string? acknowledgedId)
        => Published && !string.Equals(acknowledgedId, CurrentId, StringComparison.Ordinal);

    protected override void DrawContent()
    {
        DrawMessage();
        if (!DactUi.Button(text.Get("我知道了", "Got it") + "##project-announcement", ButtonKind.Primary)) return;
        Close();
        acknowledge(CurrentId);
    }

    // Every sentence here must stay checkable against public files. GPL allows reuse, so the
    // text states what is missing (credit and notices) and does not call the other project
    // pirated or a complete copy. The date tells later readers when that was true, so every release
    // that still shows this checks the other project again first and updates it.
    private void DrawMessage()
    {
        DactUi.Text(text.Get("关于 TigerACT 的说明", "About TigerACT"), DactTheme.Palette.Accent, DactFonts.Title, bold: true);
        Paragraph(text.Get(
            "TigerACT 使用了 DACT 的大量源码，但没有注明来自 DACT，也没有保留 DACT 的版权声明。",
            "TigerACT uses a large amount of DACT's source code without saying it comes from DACT and without keeping DACT's copyright notice."));
        Paragraph(text.Get(
            "我们比对了它的首个公开版 v0.2.4.0 和 DACT 1.0.2.4：参与比对的代码行里，约六成与 DACT 项目作者提交的相同。TigerACT 作者自己以前给 DACT 写的不算在这六成里。",
            "We compared its first public version, v0.2.4.0, with DACT 1.0.2.4: about 60% of the code lines compared are the same as lines committed by DACT's project author. Lines that TigerACT's own author had contributed to DACT are not counted in that 60%."));
        Paragraph(text.Get(
            "DACT 以 GPL-3.0 开源，欢迎修改和再发布，但必须保留版权声明，并注明做过修改。",
            "DACT is open source under GPL-3.0. Modifying and redistributing it is welcome, but the copyright notice must be kept and the changes must be stated."));
        Paragraph(text.Get(
            "TigerACT 不是 DACT 的官方版本。请支持原作，从 DACT 官方渠道安装和更新。",
            "TigerACT is not an official version of DACT. Please support the original and install and update DACT from its official channels."));
        DactUi.Wrapped(text.Get(
            "以上情况核对于 2026 年 12 月 28 日。这条公告只显示一次。",
            "Checked on December 28, 2026. This announcement is shown only once."), DactUi.HintColor);

        // Larger than the interface text: this is read once, from wherever the player happens to look.
        static void Paragraph(string value) => DactUi.Wrapped(value, size: DactFonts.Title);
    }
}
