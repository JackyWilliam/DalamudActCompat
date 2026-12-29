using System.Numerics;
using DactAccount.Protocol;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.HuntIntel;

// 屏幕边上的提醒气泡，和好友来信的气泡同一种样子：没有标题栏和关闭按钮，几秒后自己消失。
internal sealed class HuntAlertOverlay(UiText text, Action<HuntItem> open, Action openList, Action stopTravel)
{
    private const int ShownFor = 6_000;
    // 要读完一整句话。
    private const int NoticeShownFor = 12_000;
    private const int NoticeLines = 4;
    private const int FadeFor = 800;
    private const float SlideFor = 220;
    private const int MaximumVisible = 3;
    private const float LineHeight = 18;
    private const ImGuiWindowFlags Flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoBackground;

    // IsNotice 表示说的是为什么要等、为什么停下，一句话要写全，不能截断。
    private sealed record Bubble(int Id, string Title, string? Detail, HuntItem? Item, bool IsListed, long ShownAt, Action Click, bool IsNotice = false)
    {
        public long ExpiresAt { get; set; } = ShownAt + (IsNotice ? NoticeShownFor : ShownFor);
    }

    private readonly List<Bubble> bubbles = [];
    private int lastId;

    // isListed 表示它在列表最上面，开着列表就看得到。
    public void Add(string title, string? detail, HuntItem? item, bool isListed = true)
    {
        // “有几条新情报”没有单独的位置，点它就看列表。
        Insert(new(++lastId, title, detail, item, isListed, Environment.TickCount64, item is null ? openList : () => open(item)));
    }

    // 点了一条之后要说的话。retry 是再点一次就接着去，没有就是点了也没用。
    // 只留最新的一句：前一句说的是上一次点的。
    public void AddNotice(string title, string message, Action? retry)
    {
        bubbles.RemoveAll(bubble => bubble.IsNotice);
        Insert(new(++lastId, title, message, null, false, Environment.TickCount64, retry ?? openList, IsNotice: true));
    }

    private void Insert(Bubble bubble)
    {
        bubbles.Insert(0, bubble);
        if (bubbles.Count > MaximumVisible) bubbles.RemoveAt(MaximumVisible);
    }

    // 列表里正看得到的就不再弹：同一件事说两遍，还会挡住列表。没有单独目标的那条传 null。
    public void Dismiss(Func<HuntItem?, bool> listed) => bubbles.RemoveAll(bubble => bubble.IsListed && listed(bubble.Item));

    // destination 是正在去的地方，step 是走到哪一步了。它一直显示到停下为止，因为这是随时能叫停的地方。
    public void Draw(bool inCombat, bool onRight, string? destination, string? step = null)
    {
        var now = Environment.TickCount64;
        bubbles.RemoveAll(bubble => now >= bubble.ExpiresAt);
        if (bubbles.Count == 0 && destination is null) return;
        DactUi.BeginFrame();
        var s = DactUi.S;
        var viewport = ImGui.GetMainViewport();
        var size = new Vector2(Math.Min(300 * s, viewport.WorkSize.X - 16), 60 * s);
        var gap = 8 * s;
        var shown = bubbles.Select(bubble => (Bubble: bubble, Lines: Lines(bubble, size.X - 52 * s))).ToArray();
        var height = shown.Sum(item => HeightOf(item.Lines.Count) + gap) + (destination is null ? 0 : size.Y + gap);
        var top = viewport.WorkPos.Y + Math.Max(8, (viewport.WorkSize.Y - height) / 2);
        var settled = onRight ? viewport.WorkPos.X + viewport.WorkSize.X - 8 - size.X : viewport.WorkPos.X + 8;
        var outside = onRight ? viewport.WorkPos.X + viewport.WorkSize.X : viewport.WorkPos.X - size.X;
        if (destination is not null)
        {
            // 战斗中也要能点到，那时最可能想停下。
            var stop = text.Get("点一下停下", "Click to stop");
            if (DrawBubble("travel", "external", text.Format($"正在前往 {destination}", $"On the way to {destination}"), [step is null ? stop : $"{step} · {stop}"],
                    new Vector2(settled, top), size, 1, true)) stopTravel();
            top += size.Y + gap;
        }
        foreach (var (bubble, lines) in shown)
        {
            var own = size with { Y = HeightOf(lines.Count) };
            var slide = 1 - MathF.Pow(1 - Math.Clamp((now - bubble.ShownAt) / SlideFor, 0, 1), 3);
            var opacity = Math.Clamp((bubble.ExpiresAt - now) / (float)FadeFor, 0, 1);
            // 战斗中不接鼠标，免得挡住点怪。
            if (DrawBubble(bubble.Id.ToString(), bubble.IsNotice ? "help" : "target", bubble.Title, lines, new Vector2(outside + (settled - outside) * slide, top), own, opacity, !inCombat))
            {
                bubble.ExpiresAt = Math.Min(bubble.ExpiresAt, now + FadeFor / 3);
                bubble.Click();
            }
            top += own.Y + gap;
        }
    }

    private static IReadOnlyList<string> Lines(Bubble bubble, float width)
    {
        if (bubble.Detail is not { } detail) return [];
        if (!bubble.IsNotice) return [detail];
        using var font = DactFonts.Push(DactFonts.Small);
        var lines = DactUi.WrapLines(detail, width);
        return lines.Count <= NoticeLines ? lines : [.. lines.Take(NoticeLines - 1), string.Concat(lines.Skip(NoticeLines - 1))];
    }

    private static float HeightOf(int lines) => (60 + Math.Max(0, lines - 1) * LineHeight) * DactUi.S;

    private static bool DrawBubble(string id, string icon, string title, IReadOnlyList<string> detail, Vector2 min, Vector2 size, float opacity, bool clickable)
    {
        var s = DactUi.S;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * opacity);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.SetNextWindowPos(min);
        ImGui.SetNextWindowSize(size);
        var clicked = false;
        if (ImGui.Begin("##DACTHunt-" + id, Flags | (clickable ? 0 : ImGuiWindowFlags.NoInputs)))
        {
            // 不抢焦点的新窗口会排在最底下，要自己提到其他 DACT 窗口上面。
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            clicked = clickable && ImGui.InvisibleButton("##open", size);
            var palette = DactTheme.Palette;
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, min + size, DactUi.U32(clickable && ImGui.IsItemHovered() ? palette.Hover with { W = 1 } : palette.Raised with { W = 1 }), 10 * s);
            draw.AddRect(min, min + size, DactUi.U32(DactUi.CardBorder), 10 * s, ImDrawFlags.None, Math.Max(1, s));
            DactIcons.Draw(draw, icon, new Vector2(min.X + 12 * s, min.Y + (size.Y - 18 * s) / 2), 18 * s, palette.Accent);
            var left = min.X + 40 * s;
            var width = size.X - 52 * s;
            if (detail.Count == 0) DactUi.DrawText(draw, new Vector2(left, min.Y), size.Y, DactUi.Fit(title, width), palette.Text);
            else
            {
                DactUi.DrawText(draw, new Vector2(left, min.Y + 9 * s), 22 * s, DactUi.Fit(title, width), palette.Text);
                for (var line = 0; line < detail.Count; line++)
                {
                    string shown;
                    using (DactFonts.Push(DactFonts.Small)) shown = DactUi.Fit(detail[line], width);
                    DactUi.DrawText(draw, new Vector2(left, min.Y + (31 + line * LineHeight) * s), 20 * s, shown, palette.Muted, DactFonts.Small);
                }
            }
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
        return clicked;
    }
}
