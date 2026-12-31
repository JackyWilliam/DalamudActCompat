namespace DalamudActCompat.UI.Fireworks;

// 一圈里随时间变化的一个数，例如某朵烟花的透明度。纯计算，不碰界面。
// 首尾两点的值相同，所以循环接缝处看不出来。
internal sealed class LoopTrack
{
    private readonly float[] times;
    private readonly float[] values;

    private LoopTrack(float[] times, float[] values)
    {
        this.times = times;
        this.values = values;
    }

    // 把同一段变化按几个开始时间排进一圈。跨过末尾的那次会折回开头。
    public static LoopTrack Repeat(float loop, float[] starts, (float Time, float Value)[] knots)
    {
        var points = starts
            .SelectMany(start => knots.Select(knot => (Time: (start + knot.Time) % loop, knot.Value)))
            .OrderBy(point => point.Time)
            .ToArray();

        // 0 秒和最后一秒是同一时刻，用两边的点插出它的值。
        var last = points[^1];
        var first = points[0];
        var span = first.Time + loop - last.Time;
        var seam = span > 0
            ? last.Value + (first.Value - last.Value) * (loop - last.Time) / span
            : first.Value;

        var inner = points.Where(point => point.Time > .001f && point.Time < loop - .001f).ToArray();
        return new LoopTrack(
            [0, .. inner.Select(point => point.Time), loop],
            [seam, .. inner.Select(point => point.Value), seam]);
    }

    // seconds 要在 0 到一圈之间。
    public float At(float seconds)
    {
        for (var i = 1; i < times.Length; i++)
        {
            if (seconds > times[i]) continue;
            var span = times[i] - times[i - 1];
            if (span <= 0) return values[i];
            return values[i - 1] + (values[i] - values[i - 1]) * (seconds - times[i - 1]) / span;
        }
        return values[^1];
    }
}
