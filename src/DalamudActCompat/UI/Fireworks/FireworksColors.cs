using System.Numerics;

namespace DalamudActCompat.UI.Fireworks;

// 设计稿「DACT 节日配色 · 零点烟花」里，基本配色之外的几个颜色。
internal static class FireworksColors
{
    public static readonly Vector4 Well = Rgb(0x090E1D);
    public static readonly Vector4 Rim = Rgb(0x56649A);
    public static readonly Vector4 Badge = Rgb(0xD9405C);
    public static readonly Vector4 Primary = Rgb(0xF0C06A);
    public static readonly Vector4 PrimaryInk = Rgb(0x1E1608);
    public static readonly Vector4 Button = Rgb(0x1E2848);
    public static readonly Vector4 Danger = Rgb(0x8E2A40);
    public static readonly Vector4 DangerRim = Rgb(0xFF9AA6);
    public static readonly Vector4 DangerInk = Rgb(0xFFF0F0);
    public static readonly Vector4 Spark = Rgb(0xFFF4D2);
    public static readonly Vector4 Ember = Rgb(0xFFC765);
    public static readonly Vector4 Cinder = Rgb(0xFFD98F);

    public static Vector4 Rgb(uint rgb, float alpha = 1)
        => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
}
