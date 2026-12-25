using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;
using Newtonsoft.Json;

internal static class AccountNativeUiSmokeTests
{
    internal static unsafe void Run()
    {
        var library = Environment.GetEnvironmentVariable("DACT_TEST_CIMGUI");
        if (string.IsNullOrEmpty(library)) return;
        File.Copy(library, Path.Combine(AppContext.BaseDirectory, "cimgui.dll"), true); NativeLibrary.Load(library);
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO(); io.IniFilename = null; io.LogFilename = null; io.DisplaySize = new(1080, 720); io.DeltaTime = 1f / 60;
            ushort* ranges = stackalloc ushort[] { 0x20, 0x024f, 0x2000, 0x30ff, 0x4e00, 0x9fff, 0xff00, 0xffef, 0 };
            io.Fonts.AddFontFromFileTTF(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc"), 16, default, ranges);
            Check(io.Fonts.Build(), "Account font atlas failed.");
            var raster = new NativeUiRasterizer(io.Fonts);
            using var logo = new SkinSmokeTests.EmptyTexture();
            using (var bitmap = new System.Drawing.Bitmap(Path.Combine(AppContext.BaseDirectory, "Assets", "dact-logo.png")))
            {
                var pixels = new byte[bitmap.Width * bitmap.Height * 4];
                for (var y = 0; y < bitmap.Height; y++) for (var x = 0; x < bitmap.Width; x++)
                { var c = bitmap.GetPixel(x, y); var i = (y * bitmap.Width + x) * 4; pixels[i] = c.R; pixels[i+1] = c.G; pixels[i+2] = c.B; pixels[i+3] = c.A; }
                raster.AddTexture(logo.Handle, pixels, bitmap.Width, bitmap.Height);
            }
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var window = (ControlCenterWindow)RuntimeHelpers.GetUninitializedObject(typeof(ControlCenterWindow));
            void Set(string field, object value) => typeof(ControlCenterWindow).GetField(field, hidden)!.SetValue(window, value);
            void Draw(string method, CloudClientSnapshot account) => typeof(ControlCenterWindow).GetMethod(method, hidden)!.Invoke(window, [account]);
            var config = new PluginConfiguration(); var text = new UiText(config);
            var snapshot = CloudClientSnapshot.SignedOut();
            var checks = 0; var logouts = 0; var bindingCodes = 0;
            var logins = new List<CloudLoginRequest>();
            var cloud = new CloudUiBridge(() => snapshot, _ => { }, request => logins.Add(request), _ => { }, () => logouts++, () => { }, _ => { },
                () => { }, _ => { }, _ => { }, () => { }, refreshRecoveryStatus: () => checks++, createDiscordLinkCode: () => bindingCodes++);
            Set("text", text); Set("cloud", cloud); Set("logoTexture", logo); Set("cloudRememberLogin", true);
            // The uninitialized window skips field initializers; the 1.0 form centring cache needs one.
            Set("authFormHeights", new Dictionary<string, float>(StringComparer.Ordinal));
            foreach (var field in new[] { "cloudUsername", "cloudPassword", "cloudPasswordConfirmation", "cloudActivationKey", "cloudResetCode", "cloudRecoveryKey" }) Set(field, "");
            var page = typeof(ControlCenterWindow).GetNestedType("CloudAuthenticationPage", BindingFlags.NonPublic)!;
            var size = new Vector2(992, 610); var drag = new WindowDragController();
            void Frame()
            {
                ImGui.NewFrame();
                using (DactTheme.PushFrame())
                {
                    ControlCenterWindow.PushTheme();
                    ImGui.SetNextWindowPos(new(35, 35)); ImGui.SetNextWindowSize(size);
                    ImGui.PushStyleColor(ImGuiCol.WindowBg, DactTheme.Palette.Surface);
                    ImGui.Begin("account-native", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings);
                    BrandedWindowChrome.Draw(drag, logo, text.Get("主页", "Home"), text.Get("未启动", "Stopped"), DactTheme.Palette.Accent, "0.4.5.8", "account-native");
                    if (!snapshot.IsSignedIn || snapshot.CanUseDact) Set("cloudDiscordCodeRequestedFor", null!);
                    if (ImGui.BeginChild("account-authentication-gate", new(-1, -1), false))
                        Draw(snapshot.IsSignedIn ? "DrawDiscordBindingGate" : "DrawAuthenticationGate", snapshot);
                    ImGui.EndChild(); ImGui.End(); ImGui.PopStyleColor(); ControlCenterWindow.PopTheme();
                }
                ImGui.Render();
            }
            void Save(string name)
            {
                // Let the native navigation animation settle before rasterizing.
                for (var i = 0; i < 24; i++) Frame();
                if (Environment.GetEnvironmentVariable("DACT_NATIVE_UI_OUTPUT") is { } output)
                { Directory.CreateDirectory(output); raster.Save(ImGui.GetDrawData(), Path.Combine(output, name + ".png")); }
            }
            foreach (var language in new[] { "zh-CN", "en" })
            foreach (var scale in new[] { 1f, 1.4f })
            {
                config.UiLanguage = language; io.FontGlobalScale = scale;
                size = scale == 1 ? new(992, 610) : new(760, 520);
                foreach (var mode in new[] { "Login", "Register", "ResetPassword" })
                {
                    Set("cloudAuthenticationPage", Enum.Parse(page, mode)); Set("cloudResetPasswordStep", false);
                    Save($"{mode}-{language}-{scale * 100:0}");
                    ImGuiWindowPtr hero = default, form = default;
                    for (var i = 0; i < context.Windows.Size; i++)
                    {
                        var w = context.Windows[i];
                        if (!w.Active) continue;
                        var name = Marshal.PtrToStringUTF8((nint)w.Name) ?? "";
                        if (hero.Handle == null && name.Contains("auth-brand")) hero = w;
                        if (form.Handle == null && name.Contains("auth-form")) form = w;
                    }
                    Check(hero.Handle != null && form.Handle != null && form.Pos.X > hero.Pos.X && Math.Abs(form.Pos.Y - hero.Pos.Y) < 2,
                        "Authentication changed to a portrait layout.");
                }
            }
            // The form is centred from last frame's height. At non-integer UI scales (Dalamud font
            // scale, e.g. 118%/125%) that height used to change with the sub-pixel start, so the form
            // kept shaking by a pixel; once settled it must keep the same height on every frame.
            var formHeights = (Dictionary<string, float>)typeof(ControlCenterWindow).GetField("authFormHeights", hidden)!.GetValue(window)!;
            config.UiLanguage = "zh-CN"; size = new(920, 640);
            foreach (var scale in new[] { 1f, 1.06f, 1.18f, 1.25f, 1.4f })
            foreach (var mode in new[] { "Login", "Register", "ResetPassword" })
            {
                io.FontGlobalScale = scale;
                Set("cloudAuthenticationPage", Enum.Parse(page, mode)); Set("cloudResetPasswordStep", false);
                formHeights.Clear();
                for (var i = 0; i < 24; i++) Frame();
                var settled = new HashSet<string>();
                for (var i = 0; i < 16; i++) { Frame(); settled.Add(string.Join(";", formHeights.Select(p => $"{p.Key}={p.Value:R}"))); }
                Check(settled.Count == 1, $"Authentication form {mode} at {scale * 100:0}% kept moving: {string.Join(" | ", settled)}");
            }
            // Window heights where the form only just fits switch between centred and top-aligned;
            // sweep them pixel by pixel so neither side can flip the other back.
            foreach (var scale in new[] { 1f, 1.18f })
            foreach (var mode in new[] { "Login", "Register" })
            for (var height = 380; height <= 640; height++)
            {
                io.FontGlobalScale = scale; size = new(920, height);
                Set("cloudAuthenticationPage", Enum.Parse(page, mode));
                formHeights.Clear();
                for (var i = 0; i < 8; i++) Frame();
                var settled = new HashSet<string>();
                for (var i = 0; i < 6; i++) { Frame(); settled.Add(string.Join(";", formHeights.Select(p => $"{p.Key}={p.Value:R}"))); }
                Check(settled.Count == 1, $"Authentication form {mode} at {scale * 100:0}%, height {height}, kept moving: {string.Join(" | ", settled)}");
            }
            io.FontGlobalScale = 1; size = new(992, 610);

            // 开屏动画 setting: 启动游戏后首次 plays on the launch's first open only, 每次打开 also on
            // every reopen, 关闭 never; within one open the next frame never restarts it.
            var splashPlayed = typeof(ControlCenterWindow).GetField("splashPlayedThisSession", BindingFlags.Static | BindingFlags.NonPublic)!;
            var splashStarted = typeof(ControlCenterWindow).GetField("splashStartedAt", hidden)!;
            var beginSplash = typeof(ControlCenterWindow).GetMethod("BeginSplashIfFirstOpen", hidden)!;
            Set("configuration", config);
            bool Plays(SplashAnimationMode mode, bool firstOfLaunch, bool reopened)
            {
                config.SplashAnimation = mode;
                splashPlayed.SetValue(null, !firstOfLaunch);
                splashStarted.SetValue(window, -1d);
                if (reopened) window.OnOpen();
                beginSplash.Invoke(window, null);
                var played = (double)splashStarted.GetValue(window)! >= 0;
                splashStarted.SetValue(window, -1d);
                beginSplash.Invoke(window, null);
                Check((double)splashStarted.GetValue(window)! < 0, $"Splash {mode} restarted on the next frame of the same open.");
                return played;
            }
            Check(Plays(SplashAnimationMode.FirstOpenPerLaunch, true, true) && !Plays(SplashAnimationMode.FirstOpenPerLaunch, false, true),
                "Splash on first open per launch played on a reopen or not at all.");
            Check(Plays(SplashAnimationMode.EveryOpen, true, false) && Plays(SplashAnimationMode.EveryOpen, false, true) &&
                  !Plays(SplashAnimationMode.EveryOpen, false, false), "Splash on every open missed a reopen or replayed without one.");
            Check(!Plays(SplashAnimationMode.Off, true, true), "Splash played while switched off.");
            // Closing ends a running splash. ImGui's clock keeps going while the window is closed, so a
            // run cut short used to resume midway on a quick reopen, or be found already over after a
            // longer one and send that open straight to the page.
            Set("skinSettings", Activator.CreateInstance(typeof(ControlCenterWindow).GetField("skinSettings", hidden)!.FieldType, nonPublic: true)!);
            Set("saveConfiguration", (Action)(() => { }));
            var transition = typeof(ControlCenterWindow).GetField("visibilityTransition", hidden)!;
            var transitionBefore = transition.GetValue(window);
            bool StartsOver(double ranFor, Action closeAndReopen)
            {
                config.SplashAnimation = SplashAnimationMode.EveryOpen;
                splashPlayed.SetValue(null, true);
                splashStarted.SetValue(window, ImGui.GetTime() - ranFor);
                closeAndReopen();
                beginSplash.Invoke(window, null);
                var startedOver = (double)splashStarted.GetValue(window)! == ImGui.GetTime();
                splashStarted.SetValue(window, -1d);
                return startedOver;
            }
            foreach (var ranFor in new[] { .7, 10 })
            {
                Check(StartsOver(ranFor, () => { window.OnClose(); window.OnOpen(); }),
                    $"Splash on every open carried on a run closed {ranFor}s in instead of starting over.");
                // Reopening during the close fade gets no OnClose/OnOpen from Dalamud.
                Check(StartsOver(ranFor, () => { window.IsOpen = true; window.HideAnimated(); window.ShowAnimated(); }),
                    $"Splash on every open carried on a run reopened during the close fade {ranFor}s in.");
            }
            window.IsOpen = false; transition.SetValue(window, transitionBefore);
            Check(JsonConvert.DeserializeObject<PluginConfiguration>("{}")!.SplashAnimation == SplashAnimationMode.FirstOpenPerLaunch,
                "A configuration written before the splash setting did not keep the 1.0 splash behaviour.");
            splashPlayed.SetValue(null, true);

            Set("cloudAuthenticationPage", Enum.Parse(page, "Login"));
            Set("cloudUsername", "keyboard_user"); Set("cloudPassword", "fixture-password");
            Frame(); Frame();
            io.AddMousePosEvent(630, 356); Frame(); io.AddMouseButtonEvent(0, true); Frame(); io.AddMouseButtonEvent(0, false); Frame();
            io.AddKeyEvent(ImGuiKey.Enter, true); Frame(); io.AddKeyEvent(ImGuiKey.Enter, false); Frame();
            Check(logins.Count == 1 && logins[0].Username == "keyboard_user" && logins[0].Password == "fixture-password",
                "Enter in the password field did not submit exactly one login.");
            Set("cloudUsername", "");
            snapshot = snapshot with { IsSignedIn = true, Username = "binding_user", Recovery = new(true, true, false, 3, 0, true) };
            Save("binding-required"); Check(context.OpenPopupStack.Size == 0, "Binding opened a global modal over the game.");
            Check(bindingCodes == 1, "The binding UI did not prepare exactly one code, or regenerated it every frame.");
            snapshot = snapshot with { DiscordLinkCode = new("native-fixture-code", DateTimeOffset.UtcNow.AddMinutes(10)) };
            Save("binding-ready");
            Check(bindingCodes == 1, "A valid code was replaced while the user was in Discord.");
            io.AddMousePosEvent(5, 5); Frame(); Frame();
            Check(!io.WantCaptureMouse, "DACT captured mouse input outside its window during required binding.");
            io.AddMouseButtonEvent(0, true); Frame(); io.AddMouseButtonEvent(0, false); Frame();
            Check(!io.WantCaptureMouse && !snapshot.CanUseDact, "An outside click was blocked or bypassed binding.");
            snapshot = snapshot with { DiscordLinkCode = new("native-fixture-code", DateTimeOffset.UtcNow.AddMinutes(-1)) };
            Save("binding-expired");
            Check(bindingCodes == 1, "An expired code caused an automatic generation loop.");
            io.AddKeyEvent(ImGuiKey.Escape, true); Frame(); io.AddKeyEvent(ImGuiKey.Escape, false); Frame();
            Check(context.OpenPopupStack.Size == 0 && !snapshot.CanUseDact, "Escape bypassed binding or introduced a global modal.");
            snapshot = snapshot with { Recovery = new(true, true, true, 3, 1, true) }; Frame(); Frame();
            Check(context.OpenPopupStack.Size == 0, "Server-confirmed binding opened a modal.");
            snapshot = snapshot with { Recovery = null, RecoveryStatusError = "暂时无法连接绑定服务。" }; Save("binding-offline");
            Check(context.OpenPopupStack.Size == 0, "Offline binding blocked the whole game.");
            snapshot = CloudClientSnapshot.SignedOut(); Frame(); Frame();
            Check(context.OpenPopupStack.Size == 0, "Sign-out left a stale binding popup.");
            snapshot = snapshot with { IsSignedIn = true, Username = "binding_user", Recovery = new(true, true, false, 3, 0, true) };
            Frame(); Frame();
            Check(bindingCodes == 2, "A new login could not prepare its own binding code.");
            // 设备已满: a second refusal with exactly the same list must ask again.
            snapshot = CloudClientSnapshot.SignedOut(); Frame(); Frame();
            var signedInAt = DateTimeOffset.UnixEpoch;
            for (var refusal = 1; refusal <= 2; refusal++)
            {
                snapshot = snapshot with { DeviceLimit = new(1, [new("device-1", "OTHER-PC", signedInAt, signedInAt)]) };
                Frame(); Frame();
                Check(context.OpenPopupStack.Size == 1, $"Device limit refusal {refusal} did not open its dialog.");
                snapshot = snapshot with { DeviceLimit = null };
                for (var i = 0; i < 40; i++) Frame();
                Check(context.OpenPopupStack.Size == 0, "The answered device limit dialog stayed open.");
            }
            Console.WriteLine("Native account UI: horizontal login/register/recovery, CN/EN at 100%/140%, still forms at 100-140% scale, window-local binding, outside click passthrough, one-time code preparation and sign-out transitions passed.");
        }
        finally { DactTheme.SetCurrent(new(), false, 0); ImGui.DestroyContext(context); }
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
