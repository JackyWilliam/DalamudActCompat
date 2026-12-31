using System.Numerics;

namespace DalamudActCompat.UI.Fireworks;

// 烟花什么时候炸、怎么炸。数值和设计稿（Figma「零点烟花」的动画）是同一份。
internal static class FireworksShow
{
    public const float LoopSeconds = 12;

    // 柔光先亮后暗；光丝从中心冲出来，再往下坠；火星亮得晚一点，坠得更远。
    private static readonly (float, float)[] HaloAlpha = [(0, 0), (.1f, 1), (.5f, .62f), (1.4f, .4f), (2.8f, 0)];
    private static readonly (float, float)[] HaloScale = [(0, .3f), (.35f, .9f), (1.2f, 1), (2.8f, 1.06f)];
    private static readonly (float, float)[] RaysAlpha = [(0, 0), (.06f, 1), (1.5f, 1), (2.2f, .62f), (3.1f, .14f), (3.6f, 0)];
    private static readonly (float, float)[] RaysScale = [(0, .06f), (.14f, .42f), (.3f, .66f), (.55f, .84f), (.95f, .95f), (1.6f, 1), (3.6f, 1.04f)];
    private static readonly (float, float)[] RaysDrop = [(0, -8), (.95f, -4), (1.6f, 0), (3.6f, 13)];
    private static readonly (float, float)[] SparksAlpha = [(0, 0), (.25f, .3f), (.7f, 1), (1.3f, .7f), (1.7f, 1), (2.2f, .55f), (2.6f, .85f), (3.1f, .3f), (3.4f, .4f), (3.9f, 0)];
    private static readonly (float, float)[] SparksScale = [(0, .1f), (.3f, .6f), (.8f, .9f), (1.7f, 1), (3.9f, 1.05f)];
    private static readonly (float, float)[] SparksDrop = [(0, -10), (.8f, -4), (1.7f, 4), (3.9f, 30)];

    // 升空的光：先快后慢，到顶就灭，紧接着炸开。
    private static readonly (float, float)[] RocketAlpha = [(0, 0), (.15f, .9f), (.95f, .8f), (1.15f, 0)];
    private static readonly (float, float)[] RocketRise = [(0, 0), (.4f, .5f), (.8f, .85f), (1.15f, 1)];

    private static readonly Vector4 Gold = Rgb(0xFFC765);
    private static readonly Vector4 Rose = Rgb(0xFF86A6);
    private static readonly Vector4 Ice = Rgb(0x8CCBFF);

    // 窗口外面的五朵。横向按窗口宽度的比例放，窗口拉宽时跟着散开。
    public static readonly Burst TopSmall = new(FireworksSprites.SmallRays, FireworksSprites.SmallSparks, 46, .2f, Rose, [1.5f]);
    public static readonly Burst TopGold = new(FireworksSprites.GoldRays, FireworksSprites.GoldSparks, 132, .3f, Gold, [.4f, 8.4f]);
    public static readonly Burst TopRose = new(FireworksSprites.RoseRays, FireworksSprites.RoseSparks, 78, .2f, Rose, [4.3f]);
    public static readonly Burst RightIce = new(FireworksSprites.IceRays, FireworksSprites.IceSparks, 104, .3f, Ice, [2.6f, 10.4f]);
    public static readonly Burst LeftRose = new(FireworksSprites.LowRays, FireworksSprites.LowSparks, 74, .26f, Rose, [5.7f]);

    // 水面上的两朵。
    public static readonly Burst WaterGold = new(FireworksSprites.WaterGoldRays, FireworksSprites.WaterGoldSparks, 150, .22f, Gold, [3.4f, 9.6f]);
    public static readonly Burst WaterIce = new(FireworksSprites.WaterIceRays, FireworksSprites.WaterIceSparks, 84, .16f, Ice, [6.8f]);

    public static readonly Rocket RightRocket = new([1.45f, 9.25f]);
    public static readonly Rocket LeftRocket = new([4.55f]);

    // 倒影跟着水面的烟花亮起来，再慢慢暗回去。
    public static readonly LoopTrack GoldMirror = Mirror([3.4f, 9.6f], .22f);
    public static readonly LoopTrack IceMirror = Mirror([6.8f], .15f);

    private static LoopTrack Mirror(float[] starts, float low)
        => LoopTrack.Repeat(LoopSeconds, starts, [(0, low), (.15f, 1), (1.5f, .9f), (3.6f, low)]);

    private static Vector4 Rgb(uint rgb) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);

    // 一朵烟花：两张图加一团柔光，各有自己的透明度、大小和下坠。
    internal sealed class Burst(Sprite rays, Sprite sparks, float radius, float gravity, Vector4 color, float[] starts)
    {
        public Sprite Rays { get; } = rays;

        public Sprite Sparks { get; } = sparks;

        public Vector4 Color { get; } = color;

        // 柔光的半径和它比烟花中心低多少，设计稿像素。
        public float HaloRadius { get; } = radius * 1.5f;

        public float HaloDrop { get; } = radius * gravity * .35f;

        public Pose Halo { get; } = new(Track(starts, HaloAlpha), Track(starts, HaloScale), null);

        public Pose RaysPose { get; } = new(Track(starts, RaysAlpha), Track(starts, RaysScale), Track(starts, RaysDrop));

        public Pose SparksPose { get; } = new(Track(starts, SparksAlpha), Track(starts, SparksScale), Track(starts, SparksDrop));
    }

    internal sealed class Rocket(float[] starts)
    {
        public LoopTrack Alpha { get; } = Track(starts, RocketAlpha);

        // 0 在起点，1 到顶。
        public LoopTrack Rise { get; } = Track(starts, RocketRise);
    }

    internal sealed record Pose(LoopTrack Alpha, LoopTrack Scale, LoopTrack? Drop);

    private static LoopTrack Track(float[] starts, (float, float)[] knots) => LoopTrack.Repeat(LoopSeconds, starts, knots);
}
