using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using Dalamud.Plugin.Services;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Overlay;
using DalamudActCompat.Plugin;
using Newtonsoft.Json;

internal static class NativeOverlayFusionSmokeTests
{
    internal static void Run()
    {
        ValidateUnpremultiplyAccuracy();
        ValidatePhysicalToCssCoordinateMapping();
        ValidatePngDecodeRoundTrip();
        ValidateGameUiFusionPolicy();
        ValidateCactbotNativeSnapshotAndInterpolation();
        ValidateNativeCactbotLayoutAndTextFit();
        ValidateCssHexColorParsing();
        ValidateConfigurationDefaultsAndSerialization();
        Console.WriteLine("Native overlay fusion: frame un-premultiplication, GameUiFusionPolicy, Cactbot native bridge, and configuration defaults passed.");
    }

    internal static async Task RunLiveAsync(string root, string loaderPath)
    {
        var folder = Path.Combine(root, "native-overlay-fusion-live");
        var raidbossDir = Path.Combine(folder, "ui", "raidboss");
        Directory.CreateDirectory(raidbossDir);
        var page = Path.Combine(raidbossDir, "raidboss.html");
        await File.WriteAllTextAsync(page, """
            <!doctype html><meta charset="utf-8">
            <style>
              html, body { margin: 0; width: 100%; height: 100%; background: transparent; overflow: hidden; }
              #btn { position: fixed; left: 50%; top: 50%; width: 44%; height: 44%; transform: translate(-50%,-50%); background: rgba(20, 140, 220, 0.9); color: #fff; border: 0; }
              #sel { position: fixed; left: 10px; top: 10px; width: 160px; height: 28px; }
              #selOut { position: fixed; left: 10px; top: 180px; width: 30px; height: 30px; background: rgb(10, 10, 10); }
            </style>
            <body>
              <div id="container">
                <div id="timeline">
                  <timer-bar id="t1" lefttext="Flare" righttext="remain" duration="10" value="4.5" fg="#ff6644" class="soon"></timer-bar>
                </div>
                <div id="popup-text-container">
                  <div id="popup-text-alarm"><div class="holder"><div>GET OUT</div></div></div>
                  <div id="popup-text-alert"><div class="holder"><div>MITIGATE</div></div></div>
                  <div id="popup-text-info"><div class="holder"><div>STACK</div></div></div>
                </div>
              </div>
              <select id="sel" onchange="if(this.value==='opt2'){ document.getElementById('selOut').style.background='rgb(0,220,80)'; }">
                <option value="opt1">Option One</option>
                <option value="opt2">Option Two</option>
              </select>
              <div id="selOut"></div>
              <button id="btn" onclick="this.style.background='rgba(220,40,40,1)'; window.__clicked = true;">TEST</button>
            </body>
            """);

        var settings = new HtmlOverlayWindowSettings
        {
            Width = 420,
            Height = 220,
            IsLocked = false,
            IsClickThrough = false,
        };
        var log = DispatchProxy.Create<IPluginLog, NoOpPluginLogProxy>();
        using var host = new OffscreenHtmlOverlayHost(
            new Uri(page),
            Path.Combine(folder, "profile"),
            loaderPath,
            "Native Fusion Smoke",
            overlayMode: true,
            settings,
            new Size(420, 220),
            debugMode: false,
            log);

        host.SetCapturePolicy(captureVisualsEnabled: true, fps: 30);
        host.Show();

        // Verify the hidden host HWND is NEVER shown on screen.
        await WaitUntilAsync(
            () =>
            {
                var field = typeof(OffscreenHtmlOverlayHost).GetField("hostWindow", BindingFlags.Instance | BindingFlags.NonPublic);
                return field?.GetValue(host) is Form f && f.IsHandleCreated;
            },
            TimeSpan.FromSeconds(10),
            "Offscreen host window handle was not created.");

        var hiddenForm = (Form)typeof(OffscreenHtmlOverlayHost)
            .GetField("hostWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(host)!;
        Check(!hiddenForm.Visible, "Offscreen WebView2 host must never become a visible desktop WinForms window.");

        // Wait for first transparent RGBA frame.
        OffscreenFrameSnapshot frame = default;
        await WaitUntilAsync(
            () => host.TryGetLatestFrame(out frame) && frame.Width > 0 && frame.Height > 0,
            TimeSpan.FromSeconds(15),
            "Offscreen WebView2 host did not produce a captured RGBA frame.");

        // Top-right corner must be fully transparent (alpha == 0).
        var cornerOffset = ((2 * frame.Width) + (frame.Width - 3)) * 4;
        Check(frame.RgbaPixels[cornerOffset + 3] == 0,
            $"Expected transparent corner pixel (alpha=0), got alpha={frame.RgbaPixels[cornerOffset + 3]}.");

        // Button center at 50% of the physical 420x220 viewport (CSS-independent!)
        var btnX = frame.Width / 2;
        var btnY = frame.Height / 2;
        var btnOffset = ((btnY * frame.Width) + btnX) * 4;
        var r = frame.RgbaPixels[btnOffset];
        var g = frame.RgbaPixels[btnOffset + 1];
        var b = frame.RgbaPixels[btnOffset + 2];
        var a = frame.RgbaPixels[btnOffset + 3];
        Check(a is >= 220 and <= 238, $"Expected semi-transparent button alpha ~230, got {a}.");
        Check(r is >= 14 and <= 28 && g is >= 130 and <= 150 && b is >= 210 and <= 230,
            $"Expected straight-alpha RGB ~(20,140,220), got ({r},{g},{b},{a}).");

        // Verify Cactbot native bridge extracted both alerts and timelines cleanly.
        await WaitUntilAsync(
            () => host.LatestCactbotSnapshot.Alarms.Count == 1 && host.LatestCactbotSnapshot.Timelines.Count == 1,
            TimeSpan.FromSeconds(10),
            "Cactbot native bridge did not report alarm and timeline items.");

        var snapshot = host.LatestCactbotSnapshot;
        Check(snapshot.Alarms[0].Text == "GET OUT", $"Unexpected alarm text: {snapshot.Alarms[0].Text}");
        Check(snapshot.Alerts[0].Text == "MITIGATE", $"Unexpected alert text: {snapshot.Alerts[0].Text}");
        Check(snapshot.Infos[0].Text == "STACK", $"Unexpected info text: {snapshot.Infos[0].Text}");
        Check(snapshot.Timelines[0].LeftText == "Flare" && snapshot.Timelines[0].IsSoon,
            $"Unexpected timeline item: {snapshot.Timelines[0]}");

        // Verify CDP mouse click at physical 50% (mapped through DPI + ZoomFactor) changes button color to red.
        host.ForwardMouseMove(210, 110, 0);
        host.ForwardMouseButton(true, 0, 210, 110, 1, 1);
        host.ForwardMouseButton(false, 0, 210, 110, 1, 0);

        await WaitUntilAsync(
            () =>
            {
                if (!host.TryGetLatestFrame(out var next) || next.FrameId <= frame.FrameId)
                {
                    return false;
                }

                var cx = next.Width / 2;
                var cy = next.Height / 2;
                var idx = ((cy * next.Width) + cx) * 4;
                return idx + 3 < next.RgbaPixels.Length && next.RgbaPixels[idx] > 180 && next.RgbaPixels[idx + 2] < 80;
            },
            TimeSpan.FromSeconds(8),
            "CDP mouse click did not trigger button repaint in offscreen WebView2.");

        Check(!hiddenForm.Visible, "Host window must remain hidden after receiving mouse input.");

        // Verify <select> dropdown polyfill opens in-DOM popup and fires change when selecting Option Two.
        var dpi = (float)OffscreenHtmlOverlayHost.ResolveProcessDpiScale();
        var selX = 60f * dpi;
        var selY = 24f * dpi;
        host.ForwardMouseMove(selX, selY, 0);
        host.ForwardMouseButton(true, 0, selX, selY, 1, 1);
        host.ForwardMouseButton(false, 0, selX, selY, 1, 0);
        await Task.Delay(250);

        // Second option row sits ~46 CSS px below select bottom (top=10, height=28 -> bottom=38, +4px pad + ~30px row1 + ~14px mid row2 ≈ 86 CSS px)
        var opt2Y = 86f * dpi;
        host.ForwardMouseMove(selX, opt2Y, 0);
        host.ForwardMouseButton(true, 0, selX, opt2Y, 1, 1);
        host.ForwardMouseButton(false, 0, selX, opt2Y, 1, 0);

        await WaitUntilAsync(
            () =>
            {
                if (!host.TryGetLatestFrame(out var next))
                {
                    return false;
                }

                // Sample #selOut indicator at CSS (20, 195) -> physical (20*dpi, 195*dpi)
                var sx = Math.Clamp((int)(20f * dpi), 0, next.Width - 1);
                var sy = Math.Clamp((int)(195f * dpi), 0, next.Height - 1);
                var idx = ((sy * next.Width) + sx) * 4;
                return idx + 3 < next.RgbaPixels.Length && next.RgbaPixels[idx + 1] > 180 && next.RgbaPixels[idx] < 50;
            },
            TimeSpan.FromSeconds(8),
            "Offscreen <select> dropdown did not open and dispatch change for Option Two.");

        // Switching to Native Cactbot capture policy pauses screencast cleanly,
        // and re-enabling captureVisuals on an idle page must emit an immediate seed frame.
        host.SetCapturePolicy(captureVisualsEnabled: false, fps: 30);
        await Task.Delay(150);
        host.TryGetLatestFrame(out var beforeResume);
        host.SetCapturePolicy(captureVisualsEnabled: true, fps: 30);
        await WaitUntilAsync(
            () => host.TryGetLatestFrame(out var resumed) && resumed.FrameId > beforeResume.FrameId,
            TimeSpan.FromSeconds(5),
            "Re-enabling visual capture on an idle offscreen overlay did not produce an immediate seed frame.");

        host.SetCapturePolicy(captureVisualsEnabled: false, fps: 30);
        host.Dispose();
        await host.ShutdownCompletion.WaitAsync(TimeSpan.FromSeconds(10));
        Console.WriteLine("Native overlay fusion (live WebView2): zero-window offscreen transparent capture, straight-alpha un-premultiply, CDP input, and Cactbot native bridge passed.");
    }

    private static void ValidatePhysicalToCssCoordinateMapping()
    {
        // 4K display at 150% DPI (900x500 physical -> 600x334 deviceWidth/Height), ZoomFactor = 1.0
        var (x1, y1) = OffscreenHtmlOverlayHost.MapPhysicalToCssPoint(675f, 375f, 900, 500, 600, 334, 1.5, 1.0);
        Check(Math.Abs(x1 - 450.0) < 0.01 && Math.Abs(y1 - 250.5) < 0.01,
            $"150% DPI Zoom 1.0 mapping mismatch: ({x1:0.00}, {y1:0.00}).");

        // Same display with ZoomFactor = 1.25 -> CSS viewport becomes 480x267.2
        var (x2, y2) = OffscreenHtmlOverlayHost.MapPhysicalToCssPoint(675f, 375f, 900, 500, 600, 334, 1.5, 1.25);
        Check(Math.Abs(x2 - 360.0) < 0.01 && Math.Abs(y2 - 200.4) < 0.01,
            $"150% DPI Zoom 1.25 mapping mismatch: ({x2:0.00}, {y2:0.00}).");

        // Fallback before first screencast metadata arrives (deviceWidth = 0)
        var (x3, y3) = OffscreenHtmlOverlayHost.MapPhysicalToCssPoint(675f, 375f, 900, 500, 0, 0, 1.5, 1.25);
        Check(Math.Abs(x3 - 360.0) < 0.01 && Math.Abs(y3 - 200.0) < 0.01,
            $"Fallback DPI+Zoom mapping mismatch: ({x3:0.00}, {y3:0.00}).");
    }

    private static void ValidateUnpremultiplyAccuracy()
    {
        // Premultiplied BGRA for:
        // Pixel 0: transparent (0,0,0,0)
        // Pixel 1: rgba(20, 140, 220, 0.9) => premul BGRA ≈ (198, 126, 18, 230)
        // Pixel 2: opaque rgba(255, 128, 64, 255) => BGRA (64, 128, 255, 255)
        byte[] src =
        [
            0, 0, 0, 0,
            198, 126, 18, 230,
            64, 128, 255, 255,
        ];
        var dst = new byte[src.Length];
        OffscreenFrameDecoder.UnpremultiplyBgraRowToRgba(src, dst);

        Check(dst[0] == 0 && dst[1] == 0 && dst[2] == 0 && dst[3] == 0, "Transparent pixel must remain zero.");
        Check(Math.Abs(dst[4] - 20) <= 1 && Math.Abs(dst[5] - 140) <= 1 && Math.Abs(dst[6] - 220) <= 1 && dst[7] == 230,
            $"Semi-transparent un-premultiply mismatch: ({dst[4]},{dst[5]},{dst[6]},{dst[7]}).");
        Check(dst[8] == 255 && dst[9] == 128 && dst[10] == 64 && dst[11] == 255,
            $"Opaque pixel channel swap mismatch: ({dst[8]},{dst[9]},{dst[10]},{dst[11]}).");
    }

    private static void ValidatePngDecodeRoundTrip()
    {
        using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
        bmp.SetPixel(0, 0, Color.FromArgb(0, 0, 0, 0));
        bmp.SetPixel(1, 0, Color.FromArgb(255, 10, 200, 150));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var rgba = OffscreenFrameDecoder.DecodePngToStraightRgba(ms.ToArray(), out var width, out var height);
        Check(width == 4 && height == 4 && rgba.Length == 64, $"Unexpected decoded dimensions {width}x{height}.");
        Check(rgba[3] == 0, "Corner pixel should stay transparent.");
        Check(rgba[4] == 10 && rgba[5] == 200 && rgba[6] == 150 && rgba[7] == 255,
            $"Unexpected opaque decoded pixel ({rgba[4]},{rgba[5]},{rgba[6]},{rgba[7]}).");
    }

    private static void ValidateGameUiFusionPolicy()
    {
        var settings = new GameUiFusionSettings();
        // In-game rendering is opt-in; the classic windows keep their old behaviour, so none
        // of the hiding rules apply to them.
        Check(settings.RenderMode == OverlayRenderMode.LegacyWinForms, "Default render mode must be LegacyWinForms.");
        Check(settings.NativeCactbotRaidboss, "Default NativeCactbotRaidboss must be true.");
        var legacyCutscene = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(true, true, true, true, true));
        Check(!legacyCutscene.SuppressOverlays && !legacyCutscene.SuppressMeter && legacyCutscene.Reason == GameUiFusionReason.None,
            "The classic mode must not hide overlays or the meter on its own.");

        settings.RenderMode = OverlayRenderMode.NativeInGame;
        var normal = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(false, false, false, false, false));
        Check(!normal.SuppressOverlays && !normal.SuppressMeter && normal.Reason == GameUiFusionReason.None,
            "Normal gameplay must not suppress overlays or meter.");

        var cutscene = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(true, false, false, false, false));
        Check(cutscene.SuppressOverlays && cutscene.SuppressMeter && cutscene.Reason == GameUiFusionReason.Cutscene,
            "Cutscene must suppress overlays and meter by default.");

        var gpose = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(false, true, false, false, false));
        Check(gpose.SuppressOverlays && gpose.Reason == GameUiFusionReason.Gpose, "GPose must suppress overlays.");

        var uiHidden = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(false, false, true, false, false));
        Check(uiHidden.SuppressOverlays && uiHidden.Reason == GameUiFusionReason.GameUiHidden,
            "ScrollLock GameUiHidden must suppress overlays.");

        var questDefault = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(false, false, false, false, true));
        Check(!questDefault.SuppressOverlays, "Quest dialogue suppression must default to off.");

        settings.HideDuringQuestDialogue = true;
        settings.ApplyFusionToCombatMeter = false;
        var questEnabled = GameUiFusionPolicy.Evaluate(settings, new GameUiContextSnapshot(false, false, false, false, true));
        Check(questEnabled.SuppressOverlays && !questEnabled.SuppressMeter && questEnabled.Reason == GameUiFusionReason.QuestDialogue,
            "Quest dialogue suppression should hide overlays while keeping meter visible when ApplyFusionToCombatMeter=false.");
    }

    private static void ValidateCactbotNativeSnapshotAndInterpolation()
    {
        var baseTick = Stopwatch.GetTimestamp();
        const string json = """
            {
              "alertsDisabled": false,
              "timelineDisabled": false,
              "alarms": ["Tank Buster"],
              "alerts": ["Spread"],
              "infos": ["Heal up"],
              "timelines": [
                {
                  "key": "t1",
                  "leftText": "Akh Morn",
                  "centerText": "",
                  "rightText": "6.0",
                  "duration": 10.0,
                  "remaining": 6.0,
                  "elapsed": 4.0,
                  "isSoon": true,
                  "isRemoving": false,
                  "styleFill": "empty",
                  "fg": "#ff4444",
                  "bg": "#000000"
                }
              ]
            }
            """;

        var snapshot = CactbotNativeBridge.ParseSnapshot(json, baseTick, version: 1);
        Check(snapshot.Alarms.Count == 1 && snapshot.Alarms[0].Text == "Tank Buster", "Alarm parse failed.");
        Check(snapshot.Alerts.Count == 1 && snapshot.Alerts[0].Text == "Spread", "Alert parse failed.");
        Check(snapshot.Infos.Count == 1 && snapshot.Infos[0].Text == "Heal up", "Info parse failed.");
        Check(snapshot.Timelines.Count == 1 && snapshot.Timelines[0].LeftText == "Akh Morn", "Timeline parse failed.");

        var twoSecondsLater = baseTick + (Stopwatch.Frequency * 2);
        var remaining = CactbotNativeBridge.ComputeInterpolatedRemainingSeconds(snapshot.Timelines[0], twoSecondsLater);
        Check(Math.Abs(remaining - 4.0) < 0.05, $"Expected interpolated remaining ~4.0s, got {remaining:0.00}s.");

        var progress = CactbotNativeBridge.ComputeProgressFraction(snapshot.Timelines[0], remaining);
        Check(Math.Abs(progress - 0.4f) < 0.02f, $"Expected progress 0.4, got {progress:0.00}.");

        // Verify Cactbot TimerBar dynamic token expansion ("remain", "elapsed", "duration", "percent").
        Check(CactbotNativeBridge.FormatTimerText("remain", 4.32, 10.0, 0.432f) == "4.3",
            "Timer token 'remain' did not format remaining seconds.");
        Check(CactbotNativeBridge.FormatTimerText("elapsed", 4.3, 10.0, 0.43f) == "5.7",
            "Timer token 'elapsed' did not format elapsed seconds.");
        Check(CactbotNativeBridge.FormatTimerText("duration", 4.3, 10.0, 0.43f) == "4.3 / 10",
            "Timer token 'duration' did not format remaining/duration.");
        Check(CactbotNativeBridge.FormatTimerText("percent", 4.3, 10.0, 0.43f) == "43.0%",
            "Timer token 'percent' did not format percentage.");
        Check(CactbotNativeBridge.FormatTimerText("Akh Morn", 4.3, 10.0, 0.43f) == "Akh Morn",
            "Literal timer text must remain unchanged.");
    }

    private static void ValidateNativeCactbotLayoutAndTextFit()
    {
        // Compact/square window (570x558 at 1.5x scale) must give Alerts full window width (570px) so text never clips.
        var compact = NativeCactbotOverlayRenderer.ComputeAdaptiveLayout(
            new System.Numerics.Vector2(100, 100),
            new System.Numerics.Vector2(570, 558),
            showTimeline: true,
            showAlerts: true,
            scale: 1.5f);
        Check(Math.Abs(compact.AlertArea.X - 570f) < 0.5f,
            $"Compact layout must allocate full width to alerts, got {compact.AlertArea.X}.");
        Check(compact.AlertOrigin.Y > compact.TimelineOrigin.Y + compact.TimelineArea.Y,
            "Compact layout must stack alert band cleanly below timeline band.");

        // Wide landscape window (1350x500 at 1.5x scale) uses side-by-side split.
        var wide = NativeCactbotOverlayRenderer.ComputeAdaptiveLayout(
            new System.Numerics.Vector2(0, 0),
            new System.Numerics.Vector2(1350, 500),
            showTimeline: true,
            showAlerts: true,
            scale: 1.5f);
        Check(wide.AlertOrigin.X > wide.TimelineArea.X && wide.AlertArea.X > 600f,
            $"Wide layout must place spacious alert stage beside timeline, got originX={wide.AlertOrigin.X}, width={wide.AlertArea.X}.");

        // Narrow/short/high-DPI windows during interactive resizing must never throw ArgumentException from Math.Clamp.
        foreach (var (w, h, scale) in new (float W, float H, float Scale)[]
        {
            (0f, 0f, 1.0f),
            (64f, 48f, 1.0f),
            (180f, 120f, 1.5f),
            (280f, 200f, 2.0f),
            (320f, 140f, 3.0f),
        })
        {
            var layout = NativeCactbotOverlayRenderer.ComputeAdaptiveLayout(
                new System.Numerics.Vector2(10, 20),
                new System.Numerics.Vector2(w, h),
                showTimeline: true,
                showAlerts: true,
                scale: scale);
            Check(layout.TimelineArea.X >= 0f && layout.TimelineArea.Y >= 0f &&
                  layout.AlertArea.X >= 0f && layout.AlertArea.Y >= 0f,
                $"Adaptive layout returned negative area for {w}x{h} @ {scale}x.");
            Check(layout.TimelineArea.X <= w + 0.5f && layout.AlertArea.X <= w + 0.5f,
                $"Adaptive layout overflowed width for {w}x{h} @ {scale}x.");
            if (w > 0f && h > 0f)
            {
                Check(layout.TimelineArea.Y + layout.AlertArea.Y <= h + 0.5f,
                    $"Stacked adaptive layout overflowed height for {w}x{h} @ {scale}x.");
            }
        }

        // Urgency blend must transition smoothly without jumping back to calm at 0.0s completion.
        Check(NativeCactbotOverlayRenderer.ComputeUrgencyBlend(10.0, false) == 0f, "10s remaining should be calm.");
        Check(NativeCactbotOverlayRenderer.ComputeUrgencyBlend(5.0, false) is > 0.2f and < 0.8f, "5s remaining should be mid-blend.");
        Check(NativeCactbotOverlayRenderer.ComputeUrgencyBlend(1.8, false) == 1f, "1.8s remaining should reach full warm blend.");
        Check(NativeCactbotOverlayRenderer.ComputeUrgencyBlend(0.0, false) == 1f, "0.0s remaining must stay warm and never snap back to calm.");
        Check(NativeCactbotOverlayRenderer.ComputeUrgencyBlend(-0.5, false) == 1f, "Past-zero remaining must stay warm.");

        // Long CJK callout must auto-wrap / auto-fit inside maxWidth without clipping.
        var (lines, fittedSize) = NativeCactbotOverlayRenderer.WrapAndFitText(
            "木人处集合分摊，然后分散处理点名",
            desiredFontSize: 28f,
            minimumFontSize: 16f,
            maxWidth: 260f,
            measureAtUnitFontSize: static s => s.Length * 0.95f);
        Check(lines.Length == 2, $"Expected 2 wrapped lines for long CJK callout, got {lines.Length}.");
        foreach (var line in lines)
        {
            var width = line.Length * 0.95f * fittedSize;
            Check(width <= 261f, $"Wrapped line '{line}' still overflowed maxWidth ({width:0.0} > 260).");
        }
    }

    private static void ValidateCssHexColorParsing()
    {
        Check(NativeCactbotOverlayRenderer.TryParseCssHexColor("#f80", out var shortHex) &&
              shortHex.X > 0.99f && Math.Abs(shortHex.Y - (0x88 / 255f)) < 0.01f && shortHex.Z < 0.01f,
            "Short CSS hex color #f80 failed to parse.");
        Check(NativeCactbotOverlayRenderer.TryParseCssHexColor("#3366cc", out var fullHex) &&
              Math.Abs(fullHex.X - (0x33 / 255f)) < 0.01f && Math.Abs(fullHex.Z - (0xcc / 255f)) < 0.01f,
            "Full CSS hex color #3366cc failed to parse.");
        Check(NativeCactbotOverlayRenderer.TryParseCssColor("rgb(136, 136, 255)", out var rgbColor) &&
              Math.Abs(rgbColor.X - (136f / 255f)) < 0.01f && rgbColor.Z > 0.99f,
            "CSS rgb() color failed to parse.");
        Check(NativeCactbotOverlayRenderer.TryParseCssColor("black", out var namedBlack) &&
              namedBlack.X < 0.01f && namedBlack.W > 0.99f,
            "CSS named color 'black' failed to parse.");
        Check(!NativeCactbotOverlayRenderer.TryParseCssHexColor("not-a-color", out _),
            "Invalid CSS hex color must fail cleanly.");
    }

    private static void ValidateConfigurationDefaultsAndSerialization()
    {
        var restored = JsonConvert.DeserializeObject<PluginConfiguration>("{}")!;
        restored.ApplyMigrations();
        Check(restored.OverlayFusion is not null, "OverlayFusion must be initialized after migration.");
        Check(restored.OverlayFusion!.RenderMode == OverlayRenderMode.LegacyWinForms,
            "A configuration from before in-game rendering must stay on the classic windows.");
        Check(restored.OverlayFusion.OffscreenOverlayTargetFps == 30,
            "Default offscreen overlay FPS cap must be 30.");

        restored.OverlayFusion.RenderMode = OverlayRenderMode.NativeInGame;
        restored.OverlayFusion.OffscreenOverlayTargetFps = 999;
        restored.OverlayFusion.Normalize();
        Check(restored.OverlayFusion.OffscreenOverlayTargetFps == 60, "FPS cap must clamp to 60.");

        var snapshot = restored.CreateSnapshot();
        var target = new PluginConfiguration();
        target.RestoreFrom(snapshot);
        Check(target.OverlayFusion.RenderMode == OverlayRenderMode.NativeInGame &&
              target.OverlayFusion.OffscreenOverlayTargetFps == 60,
            "Configuration snapshot restore must preserve OverlayFusion settings.");
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout, string failureMessage)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        throw new InvalidOperationException(failureMessage);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private class NoOpPluginLogProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}
