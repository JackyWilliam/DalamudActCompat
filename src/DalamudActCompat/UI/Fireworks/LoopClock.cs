namespace DalamudActCompat.UI.Fireworks;

// 整款皮肤共用的时钟：背景和控件都按它走，所以始终是同一个循环。
// 战斗中停下来，并慢慢过渡到静止画面，而不是定在半朵烟花上；测试和截图关掉动画时直接是静止画面。
internal sealed class LoopClock(float loop, Func<bool> motionDisabled)
{
    private const float RestSeconds = .6f;

    private int frame = -1;

    // 一圈里的第几秒。
    public float Seconds { get; private set; }

    // 0 是正常播放，1 是完全静止。
    public float Rest { get; private set; }

    public bool Paused { get; set; }

    // 一帧里会被好几处调用，只有第一次算数。
    public void Tick(int currentFrame, float delta)
    {
        if (motionDisabled())
        {
            Rest = 1;
            return;
        }
        if (currentFrame == frame) return;
        frame = currentFrame;

        // 游戏卡住很久后第一帧的间隔会很大，不让动画跟着猛跳。
        delta = Math.Clamp(delta, 0, .1f);
        Rest = Math.Clamp(Rest + (Paused ? delta : -delta) / RestSeconds, 0, 1);
        if (!Paused) Seconds = (Seconds + delta) % loop;
    }

    // 截图和测试用：停在指定的一刻。
    public void Seek(float seconds)
    {
        Seconds = seconds % loop;
        Rest = 0;
    }

    // 静止时用 rest，播放时用轨道的值，中间平滑过渡。
    public float Blend(float moving, float rest) => moving + (rest - moving) * Rest;

    // 来回呼吸的光。period 要能整除一圈，接缝才连得上。
    public float Breathe(float low, float high, float period, float phase = 0)
    {
        var wave = .5f + .5f * MathF.Sin((Seconds / period + phase) * MathF.Tau);
        return Blend(low + (high - low) * wave, (low + high) * .5f);
    }

    // 每隔 period 秒扫过一次的光：返回走到哪了（0..1），不在扫的时候返回 null。
    public float? Sweep(float period, float delay, float duration)
    {
        if (Rest >= 1) return null;
        var t = (Seconds % period - delay) / duration;
        return t is > 0 and < 1 ? t : null;
    }
}
