using System.Text;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Core.State;
using DalamudActCompat.Meter;
using DalamudActCompat.Parser;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;

// Verifies encounter text export, chat command sanitization & UTF-8 splitting,
// MeterService quick history switching + auto-return-to-live, offline ACT Network_*.log
// importing/splitting/trimming, and LogReplayController playback & live-combat guard.
internal static class LogReplayAndExportSmokeTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 5, 14, 0, 0, TimeSpan.FromHours(8));

    internal static async Task RunAsync(string testRoot)
    {
        VerifyTextExporterAndChatSafety();
        VerifyMeterQuickHistorySwitching();
        await VerifyLogImporterAndSinglePullExportAsync(testRoot);
        await VerifyLogReplayControllerAsync(testRoot);
        Console.WriteLine("Log import/replay & meter export/history-switch: exporter presets, privacy masking, chat UTF-8 split, quick history switch, offline Network_*.log import/trim and replay passed.");
    }

    private static void VerifyTextExporterAndChatSafety()
    {
        var config = new PluginConfiguration { UiLanguage = "en" };
        var text = new UiText(config);
        var encounter = SampleEncounterFactory.Create(BaseTime);

        var summary = EncounterTextExporter.Format(encounter, config.Meter, text, preset: EncounterExportPreset.PartySummary);
        Check(summary.Contains('[') && summary.Contains(" | "), "Party summary should contain header and player separators.");
        Check(!summary.Contains('\n'), "Party summary must be single-line.");

        var multiline = EncounterTextExporter.Format(encounter, config.Meter, text, preset: EncounterExportPreset.PartyMultiline);
        Check(multiline.Contains('\n'), "Party multiline export should span multiple lines.");

        var self = EncounterTextExporter.Format(encounter, config.Meter, text, preset: EncounterExportPreset.SelfOnly);
        Check(self.Contains("KO", StringComparison.Ordinal), "Self summary should include KO count.");

        var healer = EncounterTextExporter.Format(encounter, config.Meter, text, preset: EncounterExportPreset.HealerSummary);
        Check(healer.Contains("HPS", StringComparison.Ordinal), "Healer summary should include HPS label.");

        var custom = EncounterTextExporter.Format(
            encounter,
            config.Meter,
            text,
            preset: EncounterExportPreset.Custom,
            customTemplate: "CUSTOM {title} ({duration}): {rows}",
            customRowTemplate: "{rank}:{job}={rate}");
        Check(custom.StartsWith("CUSTOM ", StringComparison.Ordinal) && custom.Contains('='), "Custom template failed to expand.");

        // Privacy masking must hide original player names in exported output.
        var originalNonLocal = encounter.Combatants.First(static c => !c.IsLocalPlayer && !MeterService.IsLimitBreak(c)).Name;
        config.Meter.PlayerIdentityMode = PlayerIdentityMode.Anonymous;
        var masked = EncounterTextExporter.Format(encounter, config.Meter, text, preset: EncounterExportPreset.PartySummary);
        Check(!masked.Contains(originalNonLocal, StringComparison.OrdinalIgnoreCase),
            "Anonymous identity mode leaked a real player name during export.");
        config.Meter.PlayerIdentityMode = PlayerIdentityMode.Original;

        // Chat command splitting must enforce UTF-8 byte budget and whitelisted prefixes.
        var chatLines = EncounterTextExporter.BuildChatCommands(
            encounter,
            config.Meter,
            text,
            GameChatChannel.Echo,
            preset: EncounterExportPreset.PartySummary,
            maxUtf8Bytes: 150);
        Check(chatLines.Count is >= 1 and <= EncounterTextExporter.MaximumChatLinesPerExport,
            $"Expected 1..{EncounterTextExporter.MaximumChatLinesPerExport} chat lines, got {chatLines.Count}.");
        foreach (var line in chatLines)
        {
            Check(line.StartsWith("/e ", StringComparison.Ordinal), $"Unexpected chat prefix: {line}");
            Check(EncounterTextExporter.IsAllowedChatCommand(line), $"Generated chat command failed whitelist check: {line}");
            Check(Encoding.UTF8.GetByteCount(line) <= 150, $"Chat command exceeded byte budget: {Encoding.UTF8.GetByteCount(line)}");
        }

        Check(!EncounterTextExporter.IsAllowedChatCommand("/shutdown now"), "Non-chat command must be rejected.");
        Check(!EncounterTextExporter.IsAllowedChatCommand("/e hello\n/logout"), "Multiline injection must be rejected.");
        // Combat numbers are never posted where other players read them.
        foreach (var shared in new[] { "/p 1. PLD 10k", "/a 1. PLD 10k", "/fc 1. PLD 10k", "/cwls1 1. PLD 10k" })
            Check(!EncounterTextExporter.IsAllowedChatCommand(shared), $"Export must not post to a shared channel: {shared}");
    }

    private static void VerifyMeterQuickHistorySwitching()
    {
        var store = new EncounterStateStore();
        var settings = new MeterSettings { AutoReturnToLiveOnCombat = true };
        var meter = new MeterService(store, () => settings);

        var pull1 = CreateSimpleEncounter("Boss A", BaseTime.AddMinutes(-10), active: false, damage: 100_000);
        var pull2 = CreateSimpleEncounter("Boss A", BaseTime.AddMinutes(-5), active: false, damage: 200_000);
        var folder = pull2 with { Id = Guid.NewGuid(), SegmentRecords = [pull1, pull2] };
        var openWorld = CreateSimpleEncounter("Striking Dummy", BaseTime.AddMinutes(-2), active: false, damage: 50_000);
        store.Replace(openWorld, [folder, openWorld]);

        var options = meter.GetQuickHistoryOptions();
        Check(options.Count == 3, $"Expected 3 flattened quick history options, got {options.Count}.");
        Check(options[0].EncounterId == pull2.Id && options[1].EncounterId == pull1.Id && options[2].EncounterId == openWorld.Id,
            "Quick history options should list duty folder pulls newest-first followed by subsequent entries.");

        Check(meter.SelectHistoryEncounter(pull1.Id), "Selecting pull1 from history failed.");
        Check(meter.IsViewingHistory && meter.DisplayEncounter?.Id == pull1.Id,
            "MeterService should display the pinned historical pull.");

        // Auto-return to live when a new active pull begins.
        var livePull = CreateSimpleEncounter("Boss B", BaseTime, active: true, damage: 15_000);
        store.UpdateCurrent(livePull);
        Check(meter.DisplayEncounter?.Id == livePull.Id && !meter.IsViewingHistory,
            "MeterService should auto-return to live when a new active combat starts.");

        // Pin external replay encounter and verify clearing it returns to live.
        meter.PinExternalEncounter(pull2, isReplay: true);
        Check(meter.IsViewingReplay && meter.DisplayEncounter?.Id == pull2.Id,
            "MeterService should display pinned replay encounter.");
        meter.ClearReplayEncounter();
        Check(!meter.IsViewingReplay && meter.DisplayEncounter?.Id == livePull.Id,
            "Clearing replay should restore the live encounter.");

        // When AutoReturnToLiveOnCombat is false, a new combat should not override pinned history.
        settings.AutoReturnToLiveOnCombat = false;
        meter.SelectHistoryEncounter(pull1.Id);
        var livePull2 = CreateSimpleEncounter("Boss C", BaseTime.AddMinutes(1), active: true, damage: 25_000);
        store.UpdateCurrent(livePull2);
        Check(meter.DisplayEncounter?.Id == pull1.Id && meter.IsViewingHistory,
            "AutoReturnToLiveOnCombat=false should preserve historical selection.");
    }

    private static async Task VerifyLogImporterAndSinglePullExportAsync(string testRoot)
    {
        var logPath = Path.Combine(testRoot, "Network_30307_20261205.log");
        var lines = BuildSyntheticTwoPullLog();
        await File.WriteAllLinesAsync(logPath, lines, Encoding.UTF8);

        var session = await NetworkLogImporter.ImportFileAsync(logPath);
        Check(session.TotalLines == lines.Count, $"Expected {lines.Count} lines, got {session.TotalLines}.");
        Check(session.Encounters.Count == 2, $"Expected 2 parsed encounters, got {session.Encounters.Count}.");

        var pull1 = session.Encounters[0];
        var pull2 = session.Encounters[1];
        Check(pull1.Outcome == ImportedLogOutcome.Wipe, $"Pull 1 outcome expected Wipe, got {pull1.Outcome}.");
        Check(pull2.Outcome == ImportedLogOutcome.Cleared, $"Pull 2 outcome expected Cleared, got {pull2.Outcome}.");
        Check(pull1.Snapshot.TerritoryId == 0x04D6, $"Unexpected territory ID: {pull1.Snapshot.TerritoryId:X}.");
        Check(pull1.Snapshot.EnemyName == "Fatebreaker", $"Unexpected pull 1 enemy: {pull1.Snapshot.EnemyName}.");
        Check(pull1.Snapshot.Combatants.Count >= 2, "Expected both SAM and WHM combatants in pull 1.");

        var mapped1 = ActEncounterMapper.Map(pull1.Snapshot);
        var sam = mapped1.Combatants.First(static c => c.Name == "Alice");
        var whm = mapped1.Combatants.First(static c => c.Name == "Bob");
        Check(sam.Job == "SAM" && sam.IsLocalPlayer, $"Expected local SAM Alice, got job={sam.Job}, local={sam.IsLocalPlayer}.");
        Check(sam.TotalDamage == 95_000, $"Expected Alice total damage 95000 (80000 hit + 15000 DoT), got {sam.TotalDamage}.");
        Check(sam.Deaths == 1, $"Expected Alice deaths=1, got {sam.Deaths}.");
        Check(whm.Job == "WHM" && whm.TotalHealing >= 50_000, $"Expected Bob WHM healing >= 50000, got {whm.TotalHealing}.");
        Check(mapped1.ActionSummaries.Count > 0, "Imported encounter should populate skill drill-down ActionSummaries.");
        Check(mapped1.DeathEvents.Count == 1 && mapped1.DeathEvents[0].RecapEvents is { Count: > 0 },
            "Imported encounter should populate death recap events.");

        // Export Pull 2 to a standalone trimmed .log and verify it re-imports cleanly as 1 Cleared encounter.
        var trimmedPath = Path.Combine(testRoot, "Trimmed_Pull2.log");
        await NetworkLogImporter.ExportEncounterLogAsync(logPath, pull2, trimmedPath);
        var reimported = await NetworkLogImporter.ImportFileAsync(trimmedPath);
        Check(reimported.Encounters.Count == 1, $"Trimmed single-pull log should re-import as 1 encounter, got {reimported.Encounters.Count}.");
        Check(reimported.Encounters[0].Outcome == ImportedLogOutcome.Cleared, "Re-imported trimmed pull should preserve Cleared outcome.");
        Check(reimported.Encounters[0].Snapshot.Combatants.Sum(static c => c.TotalDamage) ==
              pull2.Snapshot.Combatants.Sum(static c => c.TotalDamage),
            "Re-imported trimmed pull total damage should match original Pull 2.");
    }

    private static async Task VerifyLogReplayControllerAsync(string testRoot)
    {
        var logPath = Path.Combine(testRoot, "ReplaySource.log");
        var lines = BuildSyntheticTwoPullLog();
        await File.WriteAllLinesAsync(logPath, lines, Encoding.UTF8);
        var session = await NetworkLogImporter.ImportFileAsync(logPath);
        var pull1 = session.Encounters[0];

        var dispatched = new List<(DateTimeOffset Time, string Line, bool Overlay, bool Host)>();
        var previews = new List<ActEncounterSnapshot>();
        var clearedCount = 0;
        var overlayDispatchEnded = 0;

        using var controller = new LogReplayController(
            (time, line, toOverlay, toHost) => dispatched.Add((time, line, toOverlay, toHost)),
            snapshot => previews.Add(snapshot),
            () => clearedCount++,
            onOverlayDispatchEnded: () => overlayDispatchEnded++);

        // Instant replay into overlays only (external hosts disabled).
        controller.Start(logPath, pull1, new LogReplayOptions(
            Speed: 0,
            DispatchToOverlays: true,
            DispatchToExternalHosts: false,
            UpdateLiveMeter: true,
            RebaseTimestamps: true,
            StopOnLiveCombat: true));
        await controller.WaitForCompletionAsync();

        Check(controller.Status.State == LogReplayState.Completed, $"Expected Completed state, got {controller.Status.State}.");
        Check(dispatched.Count >= pull1.ContextHeaderLines.Count + pull1.LineCount,
            $"Expected context + fight lines dispatched, got {dispatched.Count}.");
        Check(dispatched.All(static item => item.Overlay && !item.Host),
            "Replay dispatch flags must match LogReplayOptions.");
        Check(previews.Count > 0, "Replay with UpdateLiveMeter=true should emit live meter preview snapshots.");
        Check(overlayDispatchEnded == 1,
            $"A replay that fed overlays must hand them the live zone and player back once (got {overlayDispatchEnded}).");

        // Only zone and primary-player lines keep their type when replayed into OverlayPlugin;
        // director wipes, combat state and the rest go out as plain lines, so OverlayPlugin
        // cannot end the live ACT encounter on an old fight's wipe.
        Check(SelfHostedActRuntime.ReplayDetectedType($"01|{BaseTime:O}|04D6|Futures Rewritten (Ultimate)|x") == 1 &&
              SelfHostedActRuntime.ReplayDetectedType($"02|{BaseTime:O}|10000001|Alice|x") == 2,
            "Replayed zone and primary-player lines must keep their type.");
        Check(SelfHostedActRuntime.CanDispatchReplayToOverlayPlugin,
            "Replay reaches OverlayPlugin through FormActMain's two log-event delegates; they must be readable.");
        foreach (var plain in new[] { "00", "21", "33", "260", "261", "abc" })
            Check(SelfHostedActRuntime.ReplayDetectedType($"{plain}|{BaseTime:O}|40000010|x") == 0,
                $"Replayed line type {plain} must reach OverlayPlugin as a plain line.");

        // Verify timestamp rebasing produced recent timestamps rather than the synthetic log's timestamp.
        var lastLine = dispatched[^1].Line;
        Check(NetworkLogImporter.TryParseLogLineHeader(lastLine, out _, out var rebasedTime, out _),
            "Rebased replayed line must remain a valid ACT log line.");
        Check(Math.Abs((DateTimeOffset.Now - rebasedTime).TotalMinutes) < 2,
            $"Expected rebased timestamp near now, got {rebasedTime:O}.");

        // Verify NotifyLiveCombatStarted stops an active paced replay and clears preview.
        controller.Start(logPath, pull1, new LogReplayOptions(Speed: 0.25, StopOnLiveCombat: true));
        await Task.Delay(60);
        controller.NotifyLiveCombatStarted();
        Check(controller.Status.State == LogReplayState.Stopped, "Live combat start must stop active replay when StopOnLiveCombat=true.");
        Check(clearedCount >= 1, "Stopping replay on live combat should invoke onReplayCleared.");
    }

    private static List<string> BuildSyntheticTwoPullLog()
    {
        var t = BaseTime;
        return
        [
            $"01|{t:O}|04D6|Futures Rewritten (Ultimate)|deadbeef",
            $"02|{t:O}|10000001|Alice|deadbeef",
            $"03|{t:O}|10000001|Alice|22|64|00000000|00|Carbuncle|0|0|100000|100000|10000|10000|0|0|0|0|deadbeef",
            $"03|{t:O}|10000002|Bob|18|64|00000000|00|Carbuncle|0|0|90000|90000|10000|10000|0|0|0|0|deadbeef",
            $"11|{t:O}|2|10000001|10000002|deadbeef",
            // Pull 1 start
            $"33|{t.AddSeconds(1):O}|800375BF|40000001|00|00|00|00|deadbeef",
            // Alice SAM hits Fatebreaker for 80,000 (0x3880 + 1*65536 => 38804001) crit+DH (param0=0x60 => 00006003)
            BuildActionLine("21", t.AddSeconds(2), "10000001", "Alice", "1D3F", "Midare Setsugekka", "40001001", "Fatebreaker", "00006003", "38804001", 9_000_000, 10_000_000, "00000101"),
            // Alice DoT tick for 15,000 (0x3A98)
            $"24|{t.AddSeconds(5):O}|40001001|Fatebreaker|DoT|4CC|3A98|8985000|10000000|0|0|||0|0|0|0|10000001|Alice|0|100000|100000|deadbeef",
            // Boss hits Alice for 60,000 (0xEA60)
            BuildActionLine("21", t.AddSeconds(7), "40001001", "Fatebreaker", "9001", "Burnished Glory", "10000001", "Alice", "00000003", "EA600000", 100_000, 100_000, "00000102"),
            // Bob WHM heals Alice for 50,000 (0xC350) when Alice HP is 40,000/100,000
            BuildActionLine("21", t.AddSeconds(8), "10000002", "Bob", "0087", "Cure II", "10000001", "Alice", "00200004", "C3500000", 40_000, 100_000, "00000103"),
            // Boss fatal hit + Alice death
            BuildActionLine("21", t.AddSeconds(10), "40001001", "Fatebreaker", "9002", "Powder Mark", "10000001", "Alice", "00002003", "D4C04001", 90_000, 100_000, "00000104"),
            $"25|{t.AddSeconds(10.2):O}|10000001|Alice|40001001|Fatebreaker|deadbeef",
            // Pull 1 wipe
            $"33|{t.AddSeconds(12):O}|800375BF|40000005|00|00|00|00|deadbeef",
            // Pull 2 start + clear
            $"33|{t.AddSeconds(20):O}|800375BF|40000001|00|00|00|00|deadbeef",
            BuildActionLine("21", t.AddSeconds(21), "10000001", "Alice", "1D3F", "Midare Setsugekka", "40001001", "Fatebreaker", "00006003", "38804001", 9_000_000, 10_000_000, "00000201"),
            BuildActionLine("21", t.AddSeconds(25), "10000002", "Bob", "4095", "Glare III", "40001001", "Fatebreaker", "00000003", "75300000", 8_970_000, 10_000_000, "00000202"),
            $"33|{t.AddSeconds(28):O}|800375BF|40000003|00|00|00|00|deadbeef",
        ];
    }

    private static string BuildActionLine(
        string type,
        DateTimeOffset time,
        string sourceId,
        string sourceName,
        string actionIdHex,
        string actionName,
        string targetId,
        string targetName,
        string flagsHex,
        string valueHex,
        long targetHp,
        long targetMaxHp,
        string packetId)
        => $"{type}|{time:O}|{sourceId}|{sourceName}|{actionIdHex}|{actionName}|{targetId}|{targetName}|" +
           $"{flagsHex}|{valueHex}|0|0|0|0|0|0|0|0|0|0|0|0|0|0|" +
           $"{targetHp}|{targetMaxHp}|10000|10000|||0|0|0|0|100000|100000|10000|10000|||0|0|0|0|{packetId}|0|1|deadbeef";

    private static Encounter CreateSimpleEncounter(string enemyName, DateTimeOffset startTime, bool active, long damage)
    {
        var combatant = new Combatant(
            "Alice",
            "Alice",
            "SAM",
            IsLocalPlayer: true,
            TotalDamage: damage,
            TotalHealing: 0,
            Deaths: 0,
            Dps: damage / 60.0,
            Rdps: damage / 60.0);
        return new Encounter(
            Guid.NewGuid(),
            startTime,
            active ? null : startTime.AddMinutes(1),
            "Test Zone",
            enemyName,
            [combatant],
            [],
            [],
            [],
            [],
            [new JobSummary("SAM", damage, 0, 1)])
        {
            CombatDuration = TimeSpan.FromMinutes(1),
        };
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }
}
