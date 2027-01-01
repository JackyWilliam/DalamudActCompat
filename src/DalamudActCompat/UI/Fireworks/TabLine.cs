namespace DalamudActCompat.UI.Fireworks;

// 侧栏一个标签下的流光划到哪了：0 是没有，1 是划满。纯计算，不碰界面。
// 鼠标移上来先从左边划出一小段，点下去就从这一小段接着划满；换到别的标签时，原来那条直接消失。
internal sealed class TabLine
{
    // 悬停时划出多长。
    public const float HoverReach = .28f;

    // 越大越快。15 大约 0.35 秒划满。
    private const float Pace = 15;

    private float speed;
    private bool wasActive;

    // 第一次看到就已经选中的标签（刚打开窗口）直接是满的，不用再划一遍。
    public TabLine(bool active)
    {
        wasActive = active;
        Reach = active ? 1 : 0;
    }

    public float Reach { get; private set; }

    // 悬停那一小段是 0，划满是 1。火星和扫光按它慢慢出现。
    public float Fullness => Math.Clamp((Reach - HoverReach) / (1 - HoverReach), 0, 1);

    public void Advance(bool active, bool hovered, float delta)
    {
        if (wasActive && !active)
        {
            Reach = 0;
            speed = 0;
        }
        wasActive = active;

        // 位置和速度都接着上一刻走，所以悬停途中点下去也不会断开或顿一下。
        // 这是刚好不会冲过头的弹簧，用公式直接算，卡顿很久的一帧也不会算飞。
        var target = active ? 1 : hovered ? HoverReach : 0;
        var offset = Reach - target;
        var push = speed + Pace * offset;
        var fade = MathF.Exp(-Pace * delta);
        Reach = target + (offset + push * delta) * fade;
        speed = (speed - Pace * push * delta) * fade;

        if (MathF.Abs(Reach - target) > .002f || MathF.Abs(speed) > .02f) return;
        Reach = target;
        speed = 0;
    }

    // 关掉动效时不划，直接到位。
    public void Settle(bool active, bool hovered)
    {
        wasActive = active;
        speed = 0;
        Reach = active ? 1 : hovered ? HoverReach : 0;
    }
}
