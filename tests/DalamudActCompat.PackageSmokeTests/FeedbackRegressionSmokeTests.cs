using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Advanced_Combat_Tracker;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Core.State;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Infrastructure.Storage;
using DalamudActCompat.Meter;
using DalamudActCompat.Parser;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;

internal static class FeedbackRegressionSmokeTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-09-22T16:21:28.219+08:00");
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

    internal static void Run(bool native = false)
    {
        Clock();
        StrikingDummyWithoutEffectResults();
        foreach (var offset in new[] { -90d, 30.325, 3600 }) RuntimeClock(offset);
        if (native) NativeMeter();
        Console.WriteLine("Feedback regression: skewed clocks, live/header/history/reset timing passed.");
    }

    private static void Clock()
    {
        var time = new TestTime();
        var clock = new EncounterEventClock(time);
        clock.Observe(At.AddSeconds(30.325));
        time.Advance(20); time.Wall = At.AddHours(-4);
        Check(Math.Abs((clock.Now - At.AddSeconds(50.325)).TotalSeconds) < .001, "Wall-clock correction changed encounter time.");
        clock.Observe(At.AddSeconds(40));
        Check(Math.Abs((clock.Now - At.AddSeconds(50.325)).TotalSeconds) < .001, "Late packet moved encounter time backwards.");
        Check(!EncounterEventClock.IsNetworkEvent("00|local chat") &&
              !EncounterEventClock.IsNetworkEvent("253|local startup") &&
              EncounterEventClock.IsNetworkEvent("37|effect result"), "Local lines can reanchor the network clock.");
        clock.Reset(); clock.Observe(At.AddSeconds(-30));
        Check(clock.Now == At.AddSeconds(-30), "Parser restart retained its previous clock.");
    }

    // Striking dummies keep their HP (44/44 in the 2026-10-30 log), so the server sent an
    // EffectResult for 2 of 67 hits and the confirmed-only ledger showed ~9.9k of ~1.06M.
    // Only the first hit below gets a result, as on the real dummy.
    private static void StrikingDummyWithoutEffectResults()
    {
        var hits = new (double Seconds, int Amount, bool Result)[] { (0, 20000, true), (5, 30000, false), (10, 25000, false) };
        IEnumerable<string> RawLines(int index)
        {
            var (seconds, amount, result) = hits[index];
            var at = At.AddSeconds(seconds);
            var fields = Enumerable.Repeat("0", 47).ToArray();
            fields[0] = "21"; fields[1] = at.ToString("O"); fields[2] = "10000001"; fields[3] = "Self";
            fields[4] = "07"; fields[5] = "Attack"; fields[6] = "40000010"; fields[7] = "Dummy";
            fields[8] = "3"; fields[9] = ((uint)amount << 16).ToString("X8");
            fields[24] = "44"; fields[25] = "44"; fields[44] = (index + 1).ToString("X8");
            yield return string.Join('|', fields);
            if (result) yield return $"37|{at:O}|40000010|Dummy|{index + 1:X8}|44|";
        }

        var previous = ActGlobals.oFormActMain;
        try
        {
            foreach (var mode in new[] { EncounterMode.OpenWorld, EncounterMode.DutyAttempt })
            {
                ActGlobals.Init();
                var form = (FormActMain)RuntimeHelpers.GetUninitializedObject(typeof(FormActMain)); GC.SuppressFinalize(form);
                ActGlobals.oFormActMain = form;
                typeof(FormActMain).GetField("inCombat", Private)!.SetValue(form, true);
                Advanced_Combat_Tracker.Resources.NotActMainFormatter.SetupEnvironment();
                ActPlayerIdentity[] roster = [new("Self", "", "PLD", true, false) { EntityId = 0x10000001 }];
                using var runtime = new SelfHostedActRuntime(null!, DispatchProxy.Create<IPluginLog, MeterRuntimeLogProxy>(), null!,
                    () => true, () => "Self", () => roster, () => null, null!, DispatchProxy.Create<IFramework, NoOpPluginLogProxy>(), null!,
                    () => new(134, 0, mode, true, false, false), null!, null!, null!, _ => null,
                    () => false, _ => new(), () => new Dictionary<string, HtmlOverlayWindowSettings>(), () => { },
                    () => false, () => false, (_, _) => false);
                typeof(SelfHostedActRuntime).GetField("eventClock", Private)!.SetValue(runtime, new EncounterEventClock(new TestTime()));
                var snapshots = new List<ActEncounterSnapshot>();
                runtime.EncounterChanged += (data, _) => snapshots.Add(data);
                runtime.UpdateFrameworkState(null);
                var encounter = new EncounterData("Self", "Middle La Noscea", null!);
                for (var index = 0; index < hits.Length; index++)
                {
                    var at = At.AddSeconds(hits[index].Seconds);
                    // Raw network lines precede ACT's MasterSwing for the same hit.
                    foreach (var raw in RawLines(index))
                        typeof(SelfHostedActRuntime).GetMethod("OnBeforeLogLineRead", Private)!.Invoke(runtime,
                            [false, new LogLineEventArgs(raw, int.Parse(raw[..2]), at.LocalDateTime, "Middle La Noscea", true)]);
                    var swing = new MasterSwing(2, false, hits[index].Amount, at.LocalDateTime, index, "Attack", "Self", "damage", "Dummy");
                    encounter.AddCombatAction(swing);
                    typeof(SelfHostedActRuntime).GetMethod("OnAfterCombatAction", Private)!.Invoke(runtime, [false, new CombatActionEventArgs(swing)]);
                }
                var self = snapshots[^1].Combatants.Single();
                if (mode == EncounterMode.OpenWorld)
                    Check(self.TotalDamage == 75000 && Math.Abs(snapshots[^1].CombatDuration!.Value.TotalSeconds - 10) < .001,
                        $"Open-world dummy hits without an EffectResult were dropped: {self.TotalDamage} over {snapshots[^1].CombatDuration}.");
                else
                    Check(self.TotalDamage == 20000, $"Duty damage stopped requiring FFLogs-style confirmation: {self.TotalDamage}.");
            }
        }
        finally { ActGlobals.oFormActMain = previous; }
    }

    private static void RuntimeClock(double skew)
    {
        var previous = ActGlobals.oFormActMain;
        ActGlobals.Init();
        var form = (FormActMain)RuntimeHelpers.GetUninitializedObject(typeof(FormActMain)); GC.SuppressFinalize(form);
        ActGlobals.oFormActMain = form;
        typeof(FormActMain).GetField("inCombat", Private)!.SetValue(form, true);
        Advanced_Combat_Tracker.Resources.NotActMainFormatter.SetupEnvironment();
        var time = new TestTime(); var inCombat = true;
        var start = At.AddSeconds(skew);
        // This fixture supplies ACT swings, not HP result packets, so leave the
        // entity ID absent and use ACT totals instead of the effective-HP ledger.
        ActPlayerIdentity[] roster = [new("Self", "", "PLD", true, false)];
        try
        {
            using var runtime = new SelfHostedActRuntime(null!, DispatchProxy.Create<IPluginLog, MeterRuntimeLogProxy>(), null!,
                () => true, () => "Self", () => roster, () => null, null!, DispatchProxy.Create<IFramework, NoOpPluginLogProxy>(), null!,
                () => new(134, 0, EncounterMode.DutyAttempt, inCombat, false, false), null!, null!, null!, _ => null,
                () => false, _ => new(), () => new Dictionary<string, HtmlOverlayWindowSettings>(), () => { },
                () => false, () => false, (_, _) => false, getEncounterResetOptions: () => new(EncounterResetMode.AfterCombat, 5));
            // Keep the runtime's public constructor binary-compatible; inject the
            // deterministic clock only inside this offline fixture.
            typeof(SelfHostedActRuntime).GetField("eventClock", Private)!.SetValue(runtime, new EncounterEventClock(time));
            var snapshots = new List<(ActEncounterSnapshot Data, bool Finished)>(); var resets = 0;
            runtime.EncounterChanged += (data, finished) => snapshots.Add((data, finished));
            runtime.StatisticsReset += _ => resets++;
            runtime.UpdateFrameworkState(null);
            var raw = $"20|{start:O}|10000001|Self|1|Cast|40000001|Boss|1.0";
            typeof(SelfHostedActRuntime).GetMethod("OnBeforeLogLineRead", Private)!.Invoke(runtime,
                [false, new LogLineEventArgs(raw, 20, start.LocalDateTime, "Room", true)]);
            var encounter = new EncounterData("Self", "Room", null!) { Active = true };
            encounter.StartTimes.Add(start.LocalDateTime);
            var tracker = (EncounterDurationTracker)typeof(SelfHostedActRuntime).GetField("encounterDurationTracker", Private)!.GetValue(runtime)!;
            void Hit(int seconds)
            {
                var at = start.AddSeconds(seconds);
                var swing = new MasterSwing(2, false, 100_000, at.LocalDateTime, seconds, "Hit", "Self", "damage", "Boss");
                encounter.AddCombatAction(swing);
                typeof(SelfHostedActRuntime).GetMethod("OnAfterCombatAction", Private)!.Invoke(runtime, [false, new CombatActionEventArgs(swing)]);
            }
            Hit(0);
            tracker.ObserveConfirmedDamage(start, "10000001", "Self", "", "40000001", "Boss");
            time.Advance(20); time.Wall = At.AddHours(4);
            // A captured anchor keeps advancing on the real Stopwatch, so a stalled
            // runner can only lengthen live durations. Bound them by the measured wait
            // instead of a fixed allowance that a slow CI machine can exceed.
            var captured = Stopwatch.GetTimestamp();
            static bool Near(TimeSpan value, double expected, long since) =>
                value.TotalSeconds >= expected - .001 &&
                value.TotalSeconds <= expected + Stopwatch.GetElapsedTime(since).TotalSeconds + .001;
            tracker.ObserveConfirmedDamage(start.AddSeconds(20), "10000001", "Self", "", "40000001", "Boss");
            Hit(20);
            var snapshot = snapshots[^1].Data;
            Check(Math.Abs(snapshot.CombatDuration!.Value.TotalSeconds - 20) < .001 &&
                  Math.Abs(snapshot.Combatants.Single().Dps - 10_000) < .001,
                $"Live skew={skew}: duration={snapshot.CombatDuration}, rows={JsonSerializer.Serialize(snapshot.Combatants)}.");
            var mapped = ActEncounterMapper.Map(snapshot);
            Check(Near(mapped.Duration, 20, captured), $"Live header did not inherit event time: {mapped.Duration}.");
            var delayedAt = Stopwatch.GetTimestamp();
            var delayed = mapped with { TimeAnchor = new(start.AddSeconds(20), delayedAt - 2 * Stopwatch.Frequency) };
            Check(Near(delayed.Duration, 22, delayedAt), $"Header stopped between damage events: {delayed.Duration}.");
            var cumulative = new DutyEncounterAccumulator();
            var live = cumulative.Update(mapped, false, time.Wall);
            Check(Near(live.Duration, 20, captured) && Near(cumulative.CurrentTime - start, 20, captured),
                $"Cumulative meter lost the event clock: {live.Duration}, {cumulative.CurrentTime - start}.");
            var finished = mapped with { EndTime = start.AddSeconds(20) };
            Check(finished.Duration.TotalSeconds == 20, "Finished timing changed after wall-clock correction.");
            var json = JsonSerializer.Serialize(finished);
            Check(!json.Contains("TimeAnchor") && JsonSerializer.Deserialize<Encounter>(json)!.Duration.TotalSeconds == 20,
                "History persisted a process clock or lost its stable duration.");
            inCombat = false; runtime.UpdateFrameworkState(null);
            time.Advance(4.9); runtime.UpdateFrameworkState(null);
            Check(resets == 0, "Clock skew ended the statistics segment early.");
            time.Advance(.2); runtime.UpdateFrameworkState(null);
            Check(resets == 1 && snapshots[^1].Finished, "Monotonic reset deadline did not complete the segment.");
            inCombat = true; time.Advance(1); runtime.UpdateFrameworkState(null); Hit(27);
            Check(!snapshots[^1].Finished && snapshots[^1].Data.Combatants.Single().TotalDamage == 100_000,
                "Event-time cutoff dropped the new pull or retained old damage.");
        }
        finally { ActGlobals.oFormActMain = previous; }
    }

    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Wall = At;
        private long ticks;
        public void Advance(double seconds) => ticks += (long)(seconds * TimeSpan.TicksPerSecond);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => Wall;
    }

    private static unsafe void NativeMeter()
    {
        var library = Environment.GetEnvironmentVariable("DACT_TEST_CIMGUI");
        if (string.IsNullOrEmpty(library)) { Console.WriteLine("Feedback native meter skipped: DACT_TEST_CIMGUI not set."); return; }
        File.Copy(library, Path.Combine(AppContext.BaseDirectory, "cimgui.dll"), true); NativeLibrary.Load(library);
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO(); io.IniFilename = null; io.LogFilename = null; io.DisplaySize = new(1000, 800); io.DeltaTime = 1f / 60;
            ushort* ranges = stackalloc ushort[] { 0x20, 0xff, 0x3000, 0x303f, 0x4e00, 0x9fff, 0xff00, 0xffef, 0 };
            io.Fonts.AddFontFromFileTTF(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc"), 17, default, ranges); io.Fonts.Build();
            var raster = new NativeUiRasterizer(io.Fonts);
            foreach (var scale in new[] { .75f, 1f, 1.06f, 1.4f, 1.8f })
            foreach (var width in new[] { 480f, 700f })
            {
                var config = new PluginConfiguration(); config.Fflogs.Enabled = false; config.Meter.CompactMode = true; config.Meter.FontScale = scale;
                var store = new EncounterStateStore(); var sample = SampleEncounterFactory.Create(DateTimeOffset.UtcNow);
                store.UpdateCurrent(sample with { EndTime = DateTimeOffset.UtcNow, Combatants = sample.Combatants.Take(1).ToArray() });
                var service = new MeterService(store, config.Meter);
                var icons = new JobIconTextureSet(null!, Path.Combine(AppContext.BaseDirectory, "missing-icons"));
                using var logo = new SkinSmokeTests.EmptyTexture();
                var window = new MeterWindow(service, null!, config, new UiText(config), icons, logo, logo, logo, (_, name) => name, () => { });
                foreach (var compact in new[] { true, false, true })
                {
                    config.Meter.CompactMode = compact; var heights = new List<float>();
                    for (var frame = 0; frame < 100; frame++)
                    {
                        ImGui.NewFrame(); window.PreDraw(); ImGui.SetNextWindowPos(new(0, 0));
                        if (frame == 0) ImGui.SetNextWindowSize(new(width, compact ? 119 : 260));
                        ImGui.Begin(window.WindowName, window.Flags | ImGuiWindowFlags.NoSavedSettings); window.Draw();
                        if (frame >= 60) heights.Add(ImGui.GetWindowSize().Y);
                        ImGui.End(); window.PostDraw(); ImGui.Render();
                    }
                    Check(heights.Max() == heights.Min(), $"Meter height still oscillates: font={scale}, width={width}, compact={compact}.");
                    Check(!(bool)typeof(MeterWindow).GetField("isHeightAnimationActive", Private)!.GetValue(window)!, "Settled window keeps restarting animation.");
                    if (scale == 1.06f && width == 700 && compact && Environment.GetEnvironmentVariable("DACT_NATIVE_UI_OUTPUT") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        raster.Save(ImGui.GetDrawData(), Path.Combine(output, "meter-stable.png"));
                    }
                }
            }
        }
        finally { ImGui.DestroyContext(context); }
        Console.WriteLine("Feedback native meter: 5 font sizes, 2 widths, compact/expanded/re-entry, 3000 frames exercised; all 1200 settled frames stable.");
    }
}
