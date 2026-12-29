using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// The first-use guide for hunt intel. The feature starts switched on, so the first thing it offers
/// is to switch it off; the steps after that start from the current choices.
/// </summary>
internal sealed class HuntGuideWindow(HuntIntelFeature hunts, UiText text, Func<bool> isPending, Action finish, Func<bool> canShow, Action saveConfiguration)
    : CenteredNoticeWindow("##DalamudActCompatHuntGuide", 640, new Vector2(.5f, .18f), new Vector2(.5f, 0),
        // Whoever has already switched the feature off has answered the question.
        () => isPending() && hunts.Settings.Enabled && canShow())
{
    // Every usual step fits in the first height, so the buttons stay under the mouse: a second click
    // must not land on a switch of the next step. What is unfolded adds to it, up to the second.
    private const float UsualStep = 400;
    private const float LongestStep = 496;
    private static readonly int Steps = HuntSettingsEditor.Groups.Length;
    private readonly HuntSettingsEditor editor = new(hunts, text, treesOpen: false);
    private readonly float[] heights = new float[Steps + 1];
    private int step;
    private bool again;

    // Asked for from the settings: the offer has been answered, so it starts with the first choices
    // and can be left at any step.
    public void Restart()
    {
        (step, again) = (1, true);
        Show();
    }

    protected override void DrawContent()
    {
        // What there is to tick arrives with the list. Asked for from the start, it is there by the first step.
        hunts.KeepListOpen();
        if (step == 0) DrawOffer();
        else DrawStep();
    }

    // The buttons below stay as they are, so only the step itself changes under the mouse.
    private void DrawChoices(HuntSettingsGroup group)
    {
        using var entering = DactMotion.Enter("hunt-guide", step, rise: 0);
        DactUi.Text(editor.Title(group), DactTheme.Palette.Accent, DactFonts.Title);
        DactUi.Hint(text.Format($"第 {step} 步，共 {Steps} 步", $"Step {step} of {Steps}"));
        var longest = Math.Min(LongestStep * DactUi.S, ImGui.GetMainViewport().WorkSize.Y * .6f);
        // How high a step is only shows once it has been drawn.
        var height = Math.Max(UsualStep * DactUi.S, heights[step]);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        if (ImGui.BeginChild("hunt-guide-step-" + step, new Vector2(0, Math.Min(height, longest)), false,
                // Otherwise the scrollbar flashes, and wraps the text differently, while a step grows.
                height <= longest ? ImGuiWindowFlags.NoScrollbar : ImGuiWindowFlags.None))
        {
            if (editor.Draw(group)) saveConfiguration();
            heights[step] = ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y;
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private void DrawOffer()
    {
        DactUi.Text(text.Get("新功能：狩猎情报", "New: hunt intel"), DactTheme.Palette.Accent, DactFonts.Title);
        DactUi.Wrapped(text.Get("附近出现 S 级狩猎怪、特殊 FATE 和紧急遭遇战时提醒你，还能看到其他玩家找到的。",
            "It tells you when a rank S mark, a special FATE or a critical engagement appears near you, and shows what other players have found."));
        DactUi.Wrapped(text.Get("已经打开了。跟着选几步就好，以后随时能在「狩猎情报」页里改。",
            "It is on already. A few short steps set it up, and you can change it all later on the Hunt intel page."));
        if (DactUi.Button(text.Get("开始设置", "Set it up") + "##hunt-guide-start", ButtonKind.Primary)) step = 1;
        ImGui.SameLine(0, 8 * DactUi.S);
        if (DactUi.Button(text.Get("不需要", "No, thanks") + "##hunt-guide-decline"))
        {
            hunts.Settings.Enabled = false;
            Finish();
        }
        DactUi.Hint(text.Get("点「不需要」会关掉狩猎情报，这个向导也不再出现。", "No, thanks switches hunt intel off, and this guide will not appear again."));
    }

    private void DrawStep()
    {
        DrawChoices(HuntSettingsEditor.Groups[step - 1]);
        // Before the first step is the offer, which whoever came back has already answered.
        var canGoBack = step > 1 || !again;
        var back = canGoBack && DactUi.Button(text.Get("上一步", "Back") + "##hunt-guide-back");
        if (again)
        {
            if (canGoBack) ImGui.SameLine(0, 8 * DactUi.S);
            if (DactUi.Button(text.Get("退出", "Exit") + "##hunt-guide-exit"))
            {
                Finish();
                return;
            }
        }
        var next = step < Steps ? text.Get("下一步", "Next") : text.Get("完成", "Done");
        ImGui.SameLine(ImGui.GetContentRegionMax().X - DactUi.ButtonWidth(next, ButtonKind.Primary));
        var forward = DactUi.Button(next + "##hunt-guide-next", ButtonKind.Primary);
        if (back) step--;
        else if (forward && step < Steps) step++;
        else if (forward) Finish();
    }

    private void Finish()
    {
        Close();
        finish();
    }
}
