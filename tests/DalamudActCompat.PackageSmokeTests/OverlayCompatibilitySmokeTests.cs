using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using Dalamud.Plugin.Services;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Meter;
using RainbowMage.OverlayPlugin;

// Player feedback a50f567d: the Skyline meter overlay behaved differently in DACT than in the
// Chinese ACT. The own row was not "YOU" (and so not in the own-row colour), the zone name was
// English, and the settings import prompt could not be typed into after a click elsewhere.
internal static class OverlayCompatibilitySmokeTests
{
    internal static async Task RunAsync(string projectRoot)
    {
        OwnRowIsNamedYou(projectRoot);
        ZoneNamesForOverlays();
        await OnStaThreadAsync(PageDialogs);
        Console.WriteLine("Overlay compatibility: the own row named YOU on every parser start, ACT-style zone names for overlays with a safe fallback, and DACT's own page dialogs passed.");
    }

    // Needs the WebView2 runtime and opens real windows, so it runs only when asked for
    // (--overlay-dialog-live-only), like the Cactbot render check. A real page calls prompt(),
    // confirm() and alert(); the answers given in DACT's window must be what the page receives.
    internal static async Task RunLiveAsync(string root, string loaderPath)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var folder = Path.Combine(root, "overlay-dialog-live");
        Directory.CreateDirectory(folder);
        var page = Path.Combine(folder, "page.html");
        await File.WriteAllTextAsync(page, """
            <!doctype html><meta charset="utf-8">
            <body style="margin:0;color:white;background:#182030">page dialogs
            <script>
              window.answers = [];
              window.ask = () => {
                answers.push(prompt('Ctrl+V', 'old'));
                answers.push(confirm('sure?'));
                alert('done');
                answers.push('end');
              };
              window.ready = true;
            </script>
            """);
        var settings = new HtmlOverlayWindowSettings { Left = 80, Top = 80, Width = 420, Height = 160, IsLocked = true };
        var log = DispatchProxy.Create<IPluginLog, NoOpPluginLogProxy>();
        using var overlay = new HtmlOverlayForm(
            new Uri(page), Path.Combine(folder, "profile"), loaderPath, "Dialog smoke", true, settings,
            new System.Drawing.Size(420, 160), false, log);
        overlay.Show();

        T? Field<T>(string name) where T : class
            => (T?)typeof(HtmlOverlayForm).GetField(name, Private)!.GetValue(overlay);
        Form? form = null;
        await Until(() => Task.FromResult((form = Field<Form>("form")) is { IsHandleCreated: true }), "The overlay window did not open.");
        // The browser object belongs to the overlay's own thread. This project does not
        // reference WebView2 itself, so the two members are reached by name.
        Task<string> Script(string code) => form!.Invoke(() =>
        {
            var view = Field<Control>("webView");
            var core = view?.GetType().GetProperty("CoreWebView2")!.GetValue(view);
            return core is null
                ? Task.FromResult("null")
                : (Task<string>)core.GetType().GetMethod("ExecuteScriptAsync")!.Invoke(core, [code])!;
        });
        await Until(async () => await Script("window.ready===true") == "true", "The test page did not load.");

        async Task Answer(string message, string? expectedText, string? newText, bool confirm)
            => await Until(() => Task.FromResult(form!.Invoke(() =>
            {
                if (Field<OverlayScriptDialog>("scriptDialog") is not { Visible: true } dialog ||
                    Descendants(dialog).OfType<Label>().Single().Text != message)
                {
                    return false;
                }

                var box = Descendants(dialog).OfType<TextBox>().SingleOrDefault();
                Check(box?.Text == expectedText, $"\"{message}\" opened with text \"{box?.Text}\" instead of \"{expectedText}\".");
                if (box is not null && newText is not null) box.Text = newText;
                if (confirm) dialog.Confirm();
                else dialog.Close();
                return true;
            })), $"DACT's window for \"{message}\" did not open.");

        // The page is paused inside ask() until every dialog is answered, so it is started
        // from a timer; a direct call would not return to this test.
        await Script("setTimeout(ask, 0); true");
        await Answer("Ctrl+V", "old", "SKYLINE_V3_SETTINGS_live", confirm: true);
        await Answer("sure?", null, null, confirm: true);
        await Answer("done", null, null, confirm: true);
        await Until(async () => await Script("answers.join('|')") == "\"SKYLINE_V3_SETTINGS_live|true|end\"",
            "The page did not receive the confirmed answers.");

        // Closing the window is a cancel: prompt() gives null, confirm() false, and the page goes on.
        await Script("answers.length = 0; setTimeout(ask, 0); true");
        await Answer("Ctrl+V", "old", "typed but not confirmed", confirm: false);
        await Answer("sure?", null, null, confirm: false);
        await Answer("done", null, null, confirm: false);
        await Until(async () => await Script("answers.join('|')") == "\"|false|end\"",
            "A closed dialog was not reported to the page as cancelled.");
        Check(form!.Invoke(() => Field<OverlayScriptDialog>("scriptDialog")) is null, "An answered dialog was left behind.");
        Console.WriteLine("Overlay page dialogs (live WebView2): prompt, confirm and alert were answered in DACT's window and reached the page, confirmed and cancelled.");
    }

    private static async Task Until(Func<Task<bool>> condition, string failure)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new Exception(failure);
            await Task.Delay(50);
        }
    }

    private static void OwnRowIsNamedYou(string projectRoot)
    {
        Check(SelfHostedActRuntime.ActSelfName == "YOU", "ACT's name for the local player is \"YOU\".");
        // The name is a process-wide static inside the parser. Starting the parser is the only
        // place it is written, and starting needs the game, so the wiring is checked in source:
        // the character's name, known only after login, must not come back.
        var source = File.ReadAllText(Path.Combine(
            projectRoot, "src", "DalamudActCompat.ActRuntime", "SelfHostedActRuntime.cs"));
        Check(source.Contains("configuration.PlayerCharacterName = ActSelfName;", StringComparison.Ordinal) &&
              !source.Contains("PlayerCharacterName = playerName()", StringComparison.Ordinal),
            "The parser no longer names the local player \"YOU\" on every start; overlays that find the own row by that name lose it after an in-game restart.");
    }

    private static void ZoneNamesForOverlays()
    {
        // A duty is shown under its own name, as ACT shows it; other territories under the place.
        Check(ZoneNameLocalizer.ChooseActName("禁地优雷卡 丰水之地", "丰水之地") == "禁地优雷卡 丰水之地" &&
              ZoneNameLocalizer.ChooseActName("", "西萨纳兰") == "西萨纳兰" &&
              ZoneNameLocalizer.ChooseActName(null, null) == string.Empty,
            "The ACT-style zone name must be the duty's name where there is one, else the place name.");
        var territories = new Dictionary<uint, string> { [827] = "禁地优雷卡 丰水之地", [140] = " " };
        Check(ZoneNameLocalizer.ResolveActName(827, "the Forbidden Land, Eureka Hydatos", territories) == "禁地优雷卡 丰水之地" &&
              ZoneNameLocalizer.ResolveActName(999, "Unknown Zone", territories) == "Unknown Zone" &&
              ZoneNameLocalizer.ResolveActName(null, "Western Thanalan", territories) == "Western Thanalan" &&
              ZoneNameLocalizer.ResolveActName(140, "Western Thanalan", territories) == "Western Thanalan",
            "A territory without a usable name must keep the parser's zone name.");

        var previous = OverlayZoneNames.Localizer;
        try
        {
            OverlayZoneNames.Localizer = null;
            Check(OverlayZoneNames.ForOverlay("Western Thanalan") == "Western Thanalan",
                "Without a localizer overlays must get the parser's zone name unchanged.");
            OverlayZoneNames.Localizer = name => name == "Western Thanalan" ? "西萨纳兰" : name == "Blank" ? " " : name;
            Check(OverlayZoneNames.ForOverlay("Western Thanalan") == "西萨纳兰" &&
                  OverlayZoneNames.ForOverlay("Blank") == "Blank" &&
                  OverlayZoneNames.ForOverlay("") == "",
                "Overlay zone names were not localized, or an empty translation replaced the name.");
            OverlayZoneNames.Localizer = static _ => throw new InvalidOperationException("lookup failed");
            Check(OverlayZoneNames.ForOverlay("Western Thanalan") == "Western Thanalan",
                "A failing zone-name lookup must not cost overlays their combat data.");
        }
        finally
        {
            OverlayZoneNames.Localizer = previous;
        }
    }

    private static void PageDialogs()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
        var anchor = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 800, 600);

        // prompt(): the text typed into the window is what the page receives.
        var closed = false;
        var prompt = new OverlayScriptDialog("DPS+", "Ctrl+V", "", cancellable: true, anchor, activate: false);
        prompt.FormClosed += (_, _) => closed = true;
        prompt.Show();
        Application.DoEvents();
        var input = Descendants(prompt).OfType<TextBox>().Single();
        // Exported settings are long; the default 32767-character limit would cut them short.
        var settings = "SKYLINE_V3_SETTINGS_" + new string('A', 40_000);
        Check(input.MaxLength == 0, "The prompt's text box still limits how much can be pasted.");
        input.Text = settings;
        Check(prompt.Visible && !prompt.Accepted, "The prompt was answered before the player chose.");
        // Same switch as the other native UI suites: with an output folder set, the window is
        // saved as a picture so its layout can be looked at.
        if (Environment.GetEnvironmentVariable("DACT_NATIVE_UI_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            input.Text = "SKYLINE_V3_SETTINGS_eyJsYW5nIjoiemgifQ==_";
            using var picture = new System.Drawing.Bitmap(prompt.Width, prompt.Height);
            prompt.DrawToBitmap(picture, new System.Drawing.Rectangle(System.Drawing.Point.Empty, prompt.Size));
            picture.Save(Path.Combine(output, "overlay-script-dialog.png"));
            input.Text = settings;
        }
        prompt.Confirm();
        Check(closed && prompt.Accepted && prompt.InputText == settings,
            "Confirming a prompt did not hand back the text that was entered.");

        // Closing the window in any other way is a cancel, and so is the cancel button.
        var cancelled = new OverlayScriptDialog("DPS+", "?", "kept", cancellable: true, anchor, activate: false);
        cancelled.Show();
        Application.DoEvents();
        Check(Descendants(cancelled).OfType<Button>().Count() == 2, "A prompt needs a confirm and a cancel button.");
        cancelled.Close();
        Check(!cancelled.Accepted, "Closing a prompt without confirming was reported as confirmed.");

        // alert(): one button, no text box; a page's ampersand is text, not a mnemonic.
        var alert = new OverlayScriptDialog("DPS+", "A & B", null, cancellable: false, anchor, activate: false);
        alert.Show();
        Application.DoEvents();
        Check(Descendants(alert).OfType<Button>().Count() == 1 && !Descendants(alert).OfType<TextBox>().Any() &&
              Descendants(alert).OfType<Label>().Single() is { Text: "A & B", UseMnemonic: false },
            "An alert must show its text as written with a single button.");
        alert.Close();

        Check(OverlayScriptDialog.TrimMessage(new string('x', OverlayScriptDialog.MaximumMessageLength + 50)).Length ==
              OverlayScriptDialog.MaximumMessageLength + 1 &&
              OverlayScriptDialog.TrimMessage(null) == string.Empty &&
              OverlayScriptDialog.TrimMessage("short") == "short",
            "A page's message must be capped without touching short ones.");
        Check(OverlayScriptDialog.ButtonLabels(CultureInfo.GetCultureInfo("zh-CN")) == ("确定", "取消") &&
              OverlayScriptDialog.ButtonLabels(CultureInfo.GetCultureInfo("zh-TW")) == ("確定", "取消") &&
              OverlayScriptDialog.ButtonLabels(CultureInfo.GetCultureInfo("ja-JP")).Cancel == "キャンセル" &&
              OverlayScriptDialog.ButtonLabels(CultureInfo.GetCultureInfo("en-US")) == ("OK", "Cancel"),
            "The dialog buttons do not follow the Windows display language.");
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    // WinForms controls belong to a single-threaded apartment; the test runner's thread is not one.
    private static async Task OnStaThreadAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
