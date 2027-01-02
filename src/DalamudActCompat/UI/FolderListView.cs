using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

/// <summary>
/// 设置 · 数据与日志 · 文件位置: every folder with its own buttons. One "change folder" button for
/// one folder used to stand above a list of the others, and players took it for the only one that can move.
/// </summary>
internal sealed class FolderListView
{
    private sealed record Feedback(bool Success, string Message);

    // Written by whichever thread finishes a change, read while drawing.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Feedback> feedback = new();

    public void Draw(IReadOnlyList<IFolderChoice> folders, UiText text)
    {
        foreach (var folder in folders) DrawFolder(folder, text);
    }

    private void DrawFolder(IFolderChoice folder, UiText text)
    {
        var s = DactUi.S;
        ImGui.PushID(folder.Id);
        DactUi.BeginField(folder.Name);
        DactUi.PathField(folder.Path);

        if (folder.Waiting is { } waiting)
        {
            DactUi.Wrapped(waiting, DactTheme.Palette.Accent, DactFonts.Small);
            if (DactUi.Button(text.Get("取消搬动", "Cancel the move") + "##folder-cancel")) Try(folder, text, folder.CancelWaiting);
        }
        else
        {
            DrawButtons(folder, text);
        }

        if (feedback.TryGetValue(folder.Id, out var last) && last.Message.Length > 0)
        {
            DactUi.Wrapped(last.Message, last.Success ? DactTheme.Palette.Accent : DactUi.Danger, DactFonts.Small);
        }

        DactUi.EndField();
        ImGui.PopID();
    }

    private void DrawButtons(IFolderChoice folder, UiText text)
    {
        var change = text.Get("更改...", "Change...");
        if (DactUi.Button(change + "##folder-change")) folder.Choose(Remember(folder));
        if (ImGui.IsItemHovered()) DactUi.Tooltip(folder.Explanation);

        var open = text.Get("打开", "Open");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(open, icon: "folder"));
        if (DactUi.Button(open + "##folder-open", icon: "folder")) Try(folder, text, folder.Open);

        // Without the button the folder is where it is by default, so nothing has to say so.
        if (folder.IsDefault) return;
        var restore = text.Get("恢复默认", "Restore default");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(restore));
        if (DactUi.Button(restore + "##folder-default")) folder.RestoreDefault(Remember(folder));
        if (ImGui.IsItemHovered()) DactUi.Tooltip(folder.Explanation);
    }

    // A folder can be on a drive that was unplugged since. An error must not get out of a window
    // that is half drawn; it belongs under the folder it is about.
    private void Try(IFolderChoice folder, UiText text, Action action)
    {
        var report = Remember(folder);
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            report(false, text.Format($"没有成功：{ex.Message}", $"That did not work: {ex.Message}"));
        }
    }

    private FolderReport Remember(IFolderChoice folder)
    {
        // The last answer was about the last click.
        feedback.TryRemove(folder.Id, out _);
        return (success, message) => feedback[folder.Id] = new Feedback(success, message);
    }
}
