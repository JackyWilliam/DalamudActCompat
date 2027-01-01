using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 皮肤自己画的部分。公共界面只认下面这些接口，不关心是哪款皮肤：
// 要加一款会动的皮肤，新写实现、挂到它的 SkinPalette.Decor 上就行，公共代码不用再加判断。
// 没有实现的一项就是 null，界面照常用配色画。

// 控制中心的背景。只有主窗口用，次级窗口只换配色。
internal interface IWindowScene
{
    // 窗口外面、窗口后面的图案。
    void DrawBehind(ImDrawListPtr draw, WindowFrame frame);

    // 窗口里面，在所有内容下面。
    void DrawInside(ImDrawListPtr draw, WindowFrame frame);
}

internal readonly record struct WindowFrame(Vector2 Min, Vector2 Max, float Rounding, float Scale)
{
    public Vector2 Size => Max - Min;
}

// 侧栏标签上的光。每个标签每帧都叫一次，画在它的文字下面；没选中时画不画、怎么进场退场，由皮肤自己定。
internal interface ITabLight
{
    void Draw(ImDrawListPtr draw, in TabFace face);
}

// Id 在各个标签之间不重复，皮肤用它记住每个标签各自的动画。
internal readonly record struct TabFace(uint Id, Vector2 Min, float Height, bool Active, bool Hovered, float Scale);

// 侧栏底部的运行灯，画在圆点下面。
internal interface ILampLight
{
    void Draw(ImDrawListPtr draw, Vector2 center, bool running, float scale);
}

// 按钮的底。返回文字和图标该用的颜色。
internal interface IButtonArt
{
    Vector4 Draw(ImDrawListPtr draw, in ButtonFace face);
}

internal readonly record struct ButtonFace(uint Id, ButtonKind Kind, Vector2 Min, Vector2 Max, bool Hovered, bool Held, bool Disabled, float Scale);

// on 和 hover 都是已经缓动过的 0..1。
internal interface IToggleArt
{
    void Draw(ImDrawListPtr draw, Vector2 min, float on, float hover, bool disabled, float scale);
}

internal interface ISliderArt
{
    void Draw(ImDrawListPtr draw, in SliderFace face);
}

internal readonly record struct SliderFace(float Left, float Right, float KnobX, float CenterY, bool Active, float Scale);

// 有标题的卡片左边框上的小标记。
internal interface ICardMark
{
    void Draw(ImDrawListPtr draw, Vector2 center, float scale);
}

internal interface ISkinThumbnail
{
    // 贴图还没读好时返回 false，调用方改用配色画。
    bool Draw(ImDrawListPtr draw, Vector2 min, Vector2 size);
}

// 每帧叫一次：让贴图留在显存里，并告诉皮肤现在是不是在战斗。
internal interface ISkinHeartbeat
{
    void Frame(bool inCombat);
}

internal sealed record SkinDecor
{
    public IWindowScene? Scene { get; init; }

    public ITabLight? Tab { get; init; }

    public ILampLight? Lamp { get; init; }

    public IButtonArt? Buttons { get; init; }

    public IToggleArt? Toggles { get; init; }

    public ISliderArt? Sliders { get; init; }

    public ICardMark? CardMark { get; init; }

    public ISkinThumbnail? Thumbnail { get; init; }

    public ISkinHeartbeat? Heartbeat { get; init; }
}

// 输入框、下拉框和未读数的颜色。大多数皮肤由基本配色推算，需要单独指定时才填。
internal sealed record SkinFieldColors(Vector4 Well, Vector4 Rim, Vector4 Badge);
