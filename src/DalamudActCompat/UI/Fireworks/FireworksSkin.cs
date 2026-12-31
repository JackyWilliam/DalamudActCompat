using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI.Fireworks;

// 元旦皮肤「零点烟花」：配色，加上把各部分接到一起。图案来自 Assets/fireworks-skin.png，
// 由 tools/fireworks-skin 画出并生成坐标表；动画全部由同一个 12 秒时钟算出来。
internal static class FireworksSkin
{
    private static readonly SpriteSheet Sheet = new(() => Source?.Invoke(), new Vector2(FireworksSprites.AtlasWidth, FireworksSprites.AtlasHeight));
    private static readonly LoopClock Clock = new(FireworksShow.LoopSeconds, () => DactMotion.Disabled);
    private static readonly ControlGlow Glow = new(Sheet, Clock);

    // 贴图由插件启动时接进来；测试里换成自己读的图。
    internal static Func<IDalamudTextureWrap?>? Source { get; set; }

    internal static SkinPalette Palette { get; } = new(
        Surface: FireworksColors.Rgb(0x0D1326),
        Raised: FireworksColors.Rgb(0x161E38),
        Hover: FireworksColors.Rgb(0x232D50),
        Gold: FireworksColors.Rgb(0xF2C879),
        Accent: FireworksColors.Rgb(0x9CD2F5),
        Text: FireworksColors.Rgb(0xF4F1E8),
        Muted: FireworksColors.Rgb(0xA8B0CA),
        Border: FireworksColors.Rgb(0x36426C),
        Decor: new SkinDecor
        {
            Scene = new FireworksScene(Sheet, Clock),
            Tab = new FireworksTabLight(Sheet, Clock, Glow),
            Lamp = new FireworksLamp(Clock, Glow),
            Buttons = new FireworksButtons(Clock, Glow),
            Toggles = new FireworksToggles(Clock, Glow),
            Sliders = new FireworksSliders(Clock, Glow),
            CardMark = new FireworksCardMark(Sheet),
            Thumbnail = new FireworksThumbnail(Sheet),
            Heartbeat = new Pulse(),
        },
        Fields: new SkinFieldColors(FireworksColors.Well, FireworksColors.Rim, FireworksColors.Badge));

    // 截图和测试用：停在指定的一刻。
    internal static void Seek(float seconds) => Clock.Seek(seconds);

    private sealed class Pulse : ISkinHeartbeat
    {
        public void Frame(bool inCombat)
        {
            Clock.Paused = inCombat;
            Clock.Tick(ImGui.GetFrameCount(), ImGui.GetIO().DeltaTime);
            _ = Sheet.Ready;
        }
    }
}
