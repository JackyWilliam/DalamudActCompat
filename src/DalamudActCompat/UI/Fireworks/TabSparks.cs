namespace DalamudActCompat.UI.Fireworks;

// 一颗火星此刻的样子。Back 是离亮头多远（往左为正），Drop 是离线多高（往下为正），都按设计稿像素算。
internal readonly record struct TabSpark(float Back, float Drop, float Radius, float Alpha, float Age);

// 侧栏流光上的火星：从亮头迸出来，往后飘、往下落，边飘边暗。纯计算，不碰界面。
// 每颗的样子只由时钟决定，不保存粒子；间隔都能整除一圈，所以循环接缝处看不出来。
internal static class TabSparks
{
    // Every 隔几秒迸一次，Delay 第一次在第几秒，Life 飞多久。
    // Reach 一共飘多远，负数是往前；Rise 先迸起多高，Fall 最后落到线下多低。
    private readonly record struct Flight(float Every, float Delay, float Life, float Reach, float Rise, float Fall, float Radius);

    private static readonly Flight[] Flights =
    [
        // 一直有的：近处多、迸得高，这里没有字；远处少、贴着线走，免得钻到标签的字后面。
        new(1.5f, .10f, 1.10f, 24, 7f, 3f, 1.1f),
        new(1.5f, .40f, 1.00f, 17, 4.5f, 4.5f, .9f),
        new(1.5f, .75f, 1.20f, 32, 9f, 2f, 1f),
        new(1.5f, 1.05f, 1.15f, 27, 5.5f, 5f, 1.2f),
        new(1.5f, 1.35f, 1.05f, 20, 8f, 4f, .9f),
        new(2f, .05f, 1.50f, 40, 6.5f, 4f, 1.1f),
        new(2f, .55f, 1.60f, 46, 5f, 2.5f, .9f),
        new(2f, 1.10f, 1.45f, 36, 7.5f, 5f, 1f),
        new(2f, 1.60f, 1.65f, 50, 4f, 4.5f, 1.1f),
        new(3f, .30f, 2.10f, 62, 3.5f, 4f, 1f),
        new(3f, 1.30f, 2.20f, 72, 2.5f, 3f, .8f),
        new(3f, 2.30f, 2.15f, 66, 3f, 5f, .9f),
        new(4f, .80f, 2.70f, 86, 2f, 3.5f, .8f),
        new(4f, 2.90f, 2.80f, 80, 2.5f, 4.5f, .9f),

        // 流光扫到头的那一下（第 2.2 秒），往四周迸一小簇。
        new(4f, 2.10f, .80f, 16, 10f, 2f, 1.3f),
        new(4f, 2.12f, .70f, 20, 1f, 5.5f, 1.1f),
        new(4f, 2.15f, .75f, 8, 9f, 4f, 1f),
        new(4f, 2.15f, .70f, -7, 7f, 3f, 1.1f),
        new(4f, 2.18f, .75f, -10, 3.5f, 4.5f, 1f),
        new(4f, 2.20f, .65f, -4, .5f, 5.5f, 1f),
    ];

    public static int Count => Flights.Length;

    public static TabSpark At(int index, float seconds)
    {
        var flight = Flights[index];
        var since = (seconds - flight.Delay) % flight.Every;
        if (since < 0) since += flight.Every;

        var age = since / flight.Life;
        if (age >= 1) return default;

        // 往后飘是先快后慢；高低是一道抛物线，迸起来再落到线下面。
        var back = flight.Reach * (1 - (1 - age) * (1 - age));
        var drop = flight.Fall * age * age - flight.Rise * 4 * age * (1 - age);

        // 出现只用一小会儿，飘到后半段才明显暗下去，途中闪几下。
        var alpha = Math.Min(1, age / .08f) * (1 - age * age) * (.8f + .2f * MathF.Sin(age * MathF.Tau * 4));
        return new TabSpark(back, drop, flight.Radius * (1 - .35f * age), alpha, age);
    }
}
