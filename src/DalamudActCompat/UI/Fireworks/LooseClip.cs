using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI.Fireworks;

// 光晕和小标记会伸出控件一点，而卡片和分栏会把伸出去的部分切掉，边缘像被刀切过。
// 这里把裁切范围放宽几像素，但不超出整个页面区域，滚动时才不会漏到标题栏上。
internal static class LooseClip
{
    public static void Push(ImDrawListPtr draw, float reach)
    {
        // 用 InnerClipRect：分栏时 ImGui 会把窗口的 ClipRect 临时改成当前这一栏。
        var limit = Page(ImGuiP.GetCurrentWindow()).InnerClipRect;
        var min = Vector2.Max(draw.GetClipRectMin() - new Vector2(reach), limit.Min);
        var max = Vector2.Min(draw.GetClipRectMax() + new Vector2(reach), limit.Max);
        draw.PushClipRect(min, max, false);
    }

    // 最外层的子窗口就是能滚动的那一页；不在子窗口里时就是窗口自己。
    private static ImGuiWindowPtr Page(ImGuiWindowPtr window)
    {
        while (IsChild(window) && !window.ParentWindow.IsNull)
        {
            var parent = window.ParentWindow;
            if (!IsChild(parent)) break;
            window = parent;
        }
        return window;
    }

    private static bool IsChild(ImGuiWindowPtr window) => (window.Flags & ImGuiWindowFlags.ChildWindow) != 0;
}
