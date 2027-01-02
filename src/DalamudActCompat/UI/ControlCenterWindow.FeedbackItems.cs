using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// “我的反馈”里的一条，以及撤回还没人回复的反馈。
public sealed partial class ControlCenterWindow
{
    private const float FeedbackItemHeight = 64;

    // 点过一次「撤回」，等玩家再确认的那一条。
    private string? feedbackToWithdraw;
    private Task<IReadOnlyList<CloudFeedbackItem>>? feedbackWithdrawing;
    private string? feedbackWithdrawError;

    // 撤回以后，返回新的列表。
    internal Func<string, Task<IReadOnlyList<CloudFeedbackItem>>>? WithdrawFeedback { get; set; }

    private void ResetFeedbackWithdrawal()
    {
        feedbackToWithdraw = null;
        feedbackWithdrawError = null;
    }

    private void StartFeedbackWithdrawal(string id)
    {
        ResetFeedbackWithdrawal();
        feedbackWithdrawing = WithdrawFeedback?.Invoke(id);
    }

    // 没撤成时原来的列表还在，只在上面说明原因。
    private void FinishFeedbackWithdrawal()
    {
        if (feedbackWithdrawing is not { IsCompleted: true } finished)
        {
            return;
        }

        feedbackWithdrawing = null;
        if (finished.IsCompletedSuccessfully)
        {
            myFeedbackLoading = finished;
        }
        else
        {
            feedbackWithdrawError = WithdrawalErrorText(finished.Exception?.GetBaseException());
        }
    }

    private string WithdrawalErrorText(Exception? error) => error switch
    {
        AccountRequestException { Code: AccountProtocol.ErrorUnsupported } => text.Get("服务器暂时不支持撤回，请稍后再试。", "The server cannot withdraw feedback yet; please try again later."),
        AccountRequestException { Code: AccountProtocol.ErrorRefused } refused => text.SystemMessage(refused.Message),
        _ => text.Format($"撤回失败：{text.SystemMessage(error?.Message ?? "")}", $"Withdrawing failed: {text.SystemMessage(error?.Message ?? "")}"),
    };

    private void DrawFeedbackItem(CloudFeedbackItem item, float width)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, FeedbackItemHeight * s);
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushID(item.Id);
        draw.AddRectFilled(start, start + size, DactUi.U32(DactUi.Field), 8 * s);

        var kind = FeedbackKindLabel(item.Kind);
        DactUi.DrawPill(draw, start + new Vector2(10 * s, 8 * s), kind, PillTone.Off, false);
        var sentAt = item.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm");
        DactUi.DrawText(draw, start + new Vector2(18 * s + DactUi.PillWidth(kind, false), 8 * s), 22 * s, sentAt, palette.Muted, DactFonts.Small);

        string excerpt;
        using (DactFonts.Push(DactFonts.Small)) excerpt = DactUi.Fit(item.Text.ReplaceLineEndings(" "), width - 20 * s);
        DactUi.DrawText(draw, start + new Vector2(10 * s, 36 * s), 20 * s, excerpt, palette.Text, DactFonts.Small);

        var right = start + new Vector2(width - 10 * s, 0);
        if (feedbackToWithdraw == item.Id) DrawWithdrawalConfirmation(item, right);
        else DrawFeedbackStatus(item, right);

        // 上面是按坐标摆的，这里才把整条的位置占下来。
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
        ImGui.PopID();
    }

    private string FeedbackKindLabel(string kind) => kind switch
    {
        CloudFeedbackKind.Idea => text.Get("建议", "Idea"),
        CloudFeedbackKind.Other => text.Get("其他", "Other"),
        _ => text.Get("问题", "Problem"),
    };

    private (string Label, PillTone Tone) FeedbackStatus(CloudFeedbackItem item) => item switch
    {
        { WithdrawnAt: not null } => (text.Get("已撤回", "Withdrawn"), PillTone.Off),
        { Status: "replied" } => (text.Get("已回复", "Replied"), PillTone.Ok),
        { Status: "closed" } => (text.Get("已关闭", "Closed"), PillTone.Off),
        _ => (text.Get("已收到", "Received"), PillTone.Warn),
    };

    private void DrawFeedbackStatus(CloudFeedbackItem item, Vector2 right)
    {
        var s = DactUi.S;
        var (status, tone) = FeedbackStatus(item);
        var left = right.X - DactUi.PillWidth(status);
        DactUi.DrawPill(ImGui.GetWindowDrawList(), new Vector2(left, right.Y + 8 * s), status, tone);

        var canWithdraw = item.Status == "open" && WithdrawFeedback is not null;
        if (!canWithdraw)
        {
            return;
        }

        var label = text.Get("撤回", "Withdraw");
        ImGui.SetCursorScreenPos(new Vector2(left - 6 * s - DactUi.ButtonWidth(label, ButtonKind.Ghost), right.Y + 4 * s));
        if (DactUi.Button(label + "##withdraw", ButtonKind.Ghost, disabled: feedbackWithdrawing is not null))
        {
            feedbackToWithdraw = item.Id;
        }
    }

    // 撤回以后不能自己恢复，所以要再点一次。
    private void DrawWithdrawalConfirmation(CloudFeedbackItem item, Vector2 right)
    {
        var s = DactUi.S;
        var confirm = text.Get("确定撤回", "Withdraw it");
        var keep = text.Get("不撤了", "Keep it");
        var width = DactUi.ButtonWidth(confirm, ButtonKind.Danger) + 4 * s + DactUi.ButtonWidth(keep, ButtonKind.Ghost);
        ImGui.SetCursorScreenPos(new Vector2(right.X - width, right.Y + 4 * s));
        if (DactUi.Button(confirm + "##withdraw-confirm", ButtonKind.Danger)) StartFeedbackWithdrawal(item.Id);
        ImGui.SameLine(0, 4 * s);
        if (DactUi.Button(keep + "##withdraw-keep", ButtonKind.Ghost)) feedbackToWithdraw = null;
    }
}
