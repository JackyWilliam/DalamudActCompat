using System.Globalization;
using System.Text.Json;
using Advanced_Combat_Tracker;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Meter;
using DalamudActCompat.Parser;
using DalamudActCompat.Plugin;
using DalamudActCompat.UI;

// Verifies the end-to-end combat drill-down pipeline: per-skill outgoing/incoming damage and
// healing with overheal, EffectResult-refined pre-death timelines, death deduplication,
// multi-segment duty accumulation, legacy JSON compatibility, and privacy ID masking.
internal static class CombatDrilldownSmokeTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    internal static void Run()
    {
        VerifyTrackerDutyAndDeathRecap();
        VerifyTrackerOpenWorldAndFallback();
        VerifyMapperAndMultiSegmentAccumulation();
        VerifyJsonRoundTripAndLegacyCompatibility();
        VerifyPrivacyMasking();
        VerifySampleEncounterDetails();
        Console.WriteLine("Combat drill-down: skill breakdown, incoming damage/healing, overheal, EffectResult-refined death recap, multi-segment merging, legacy JSON and ID masking passed.");
    }

    private static void VerifyTrackerDutyAndDeathRecap()
    {
        var sam = new ActPlayerIdentity("Alice", "Carbuncle", "SAM", true, false) { EntityId = 0x10000001, PartyGroup = 0 };
        var whm = new ActPlayerIdentity("Bob", "Carbuncle", "WHM", false, false) { EntityId = 0x10000002, PartyGroup = 0 };
        IReadOnlyList<ActPlayerIdentity> party = [sam, whm];

        var tracker = new EncounterDetailTracker(
            resolveStatusName: id => id == 0x9E ? "Regen" : null);
        tracker.StartEncounter(party);

        // Register pet 40000010 owned by Bob (WHM).
        tracker.ObserveRawLine(
            BaseTime,
            $"03|{BaseTime:O}|40000010|Lilybell|00|64|10000002|00|Carbuncle|0|0|10000|10000|0|0|0|0|0|0",
            party);

        // Duty effective outgoing damage for SAM (2 hits: one crit+DH, one normal).
        tracker.ObserveEffectiveDamage(
            new EffectiveDamageEvent(BaseTime.AddSeconds(1), "10000001", "Alice", "", "40001001", "Boss", "Midare Setsugekka", 80_000, Critical: true, DirectHit: true, IsPeriodic: false),
            sam);
        tracker.ObserveEffectiveDamage(
            new EffectiveDamageEvent(BaseTime.AddSeconds(3), "10000001", "Alice", "", "40001001", "Boss", "Midare Setsugekka", 45_000, Critical: false, DirectHit: false, IsPeriodic: false),
            sam);
        // A duplicate MasterSwing for SAM in duty mode must NOT double-count when EffectiveDamageEvent exists.
        tracker.ObserveCombatAction(
            new MasterSwing(1, true, new Dnum(80_000), BaseTime.AddSeconds(1).UtcDateTime, 1, "Midare Setsugekka", "Alice", "Slashing", "Boss"),
            party,
            sam,
            null);

        // Boss hits Alice for 60,000 (0xEA60) when Alice HP is 100,000 / 100,000; packet 00000101.
        // EffectResult (line 37) confirms shielded HP after hit is 55,000 (15,000 absorbed by shield!).
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(5),
            BuildActionLine("21", BaseTime.AddSeconds(5), "40001001", "Boss", "1234", "Raidwide", "10000001", "Alice",
                "710003", "EA600000", 100_000, 100_000, "00000101"),
            party);
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(5.1),
            $"37|{BaseTime.AddSeconds(5.1):O}|10000001|Alice|00000101|55000|100000|10000|10000|0||0|0|0|0|0",
            party);

        // Bob casts Cure II (crit heal: flags 0x00200004, value 0xC3500000 = 50,000) when Alice is 55,000/100,000 -> missing 45,000 -> overheal 5,000!
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(7),
            BuildActionLine("21", BaseTime.AddSeconds(7), "10000002", "Bob", "0087", "Cure II", "10000001", "Alice",
                "00200004", "C3500000", 55_000, 100_000, "00000102"),
            party);

        // Bob's pet Lilybell emits a HoT tick (status 0x9E -> "Regen") of 0x2710 (10,000) at full HP 100,000/100,000 -> 100% overheal (10,000).
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(8),
            $"24|{BaseTime.AddSeconds(8):O}|10000001|Alice|HoT|9E|2710|100000|100000|10000|10000|||0|0|0|0|40000010|Lilybell|0|100000|100000",
            party);

        // Boss hits Alice for fatal 120,000 (0xD4C0 + 1*65536 => flags2=0x40, flags1=0x01 => D4C04001) crit (param0=0x20 => 00002003).
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(10),
            BuildActionLine("21", BaseTime.AddSeconds(10), "40001001", "Boss", "5678", "Tankbuster", "10000001", "Alice",
                "00002003", "D4C04001", 100_000, 100_000, "00000103"),
            party);

        // Death line 25, followed immediately by redundant MasterSwing Death and Dalamud HP=0 -> must deduplicate to 1 DeathEvent!
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(10.2),
            $"25|{BaseTime.AddSeconds(10.2):O}|10000001|Alice|40001001|Boss|deadbeef",
            party);
        tracker.ObserveCombatAction(
            new MasterSwing(1, false, Dnum.Death, BaseTime.AddSeconds(10.3).UtcDateTime, 2, "Tankbuster", "Boss", "Physical", "Alice"),
            party,
            null,
            sam);
        tracker.ObserveObservedDeath(BaseTime.AddSeconds(10.5), sam);

        var snapshot = tracker.BuildSnapshot(EncounterMode.DutyAttempt);

        // Outgoing damage for Alice: 2 hits totaling 125,000 (min 45,000, max 80,000, 1 crit, 1 DH, 1 CDH).
        var aliceOutgoing = snapshot.ActionSummaries.Single(s =>
            s.CombatantId == sam.DisplayName && s.Kind == ActActionSummaryKind.OutgoingDamage);
        Check(aliceOutgoing.Uses == 2 && aliceOutgoing.TotalDamage == 125_000 &&
              aliceOutgoing.MinAmount == 45_000 && aliceOutgoing.MaxAmount == 80_000 &&
              aliceOutgoing.Crits == 1 && aliceOutgoing.DirectHits == 1 && aliceOutgoing.CriticalDirectHits == 1,
            $"Unexpected Alice outgoing damage summary: {aliceOutgoing}");

        // Outgoing healing for Bob (including pet HoT "Regen"): Cure II (50k, 5k OH, 1 crit) + Regen (10k, 10k OH).
        var bobHeals = snapshot.ActionSummaries
            .Where(s => s.CombatantId == whm.DisplayName && s.Kind == ActActionSummaryKind.OutgoingHealing)
            .ToDictionary(s => s.ActionName);
        Check(bobHeals.Count == 2 &&
              bobHeals["Cure II"].TotalHealing == 50_000 && bobHeals["Cure II"].TotalOverheal == 5_000 && bobHeals["Cure II"].Crits == 1 &&
              bobHeals["Regen"].TotalHealing == 10_000 && bobHeals["Regen"].TotalOverheal == 10_000,
            "Bob outgoing healing and pet HoT attribution mismatch.");

        // Totals by combatant:
        var aliceTotals = snapshot.TotalsByCombatant[sam.DisplayName];
        var bobTotals = snapshot.TotalsByCombatant[whm.DisplayName];
        Check(aliceTotals.TotalDamageTaken == 180_000 && aliceTotals.TotalHealingTaken == 60_000,
            $"Unexpected Alice taken totals: {aliceTotals}");
        Check(bobTotals.TotalOverheal == 15_000 && bobTotals.HealHits == 2 && bobTotals.CriticalHeals == 1,
            $"Unexpected Bob healing totals: {bobTotals}");

        // Death recap: deduplicated to 1 death, 4 pre-death events, first hit HP refined to 55,000 by line 37!
        Check(snapshot.DeathEvents.Count == 1, $"Expected 1 deduplicated death, got {snapshot.DeathEvents.Count}");
        var death = snapshot.DeathEvents[0];
        Check(death.CombatantId == sam.DisplayName &&
              death.LastDamageSource == "Boss" &&
              death.LastDamageAction == "Tankbuster" &&
              death.LastDamageAmount == 120_000,
            $"Unexpected death header: {death}");
        Check(death.RecapEvents is { Count: 4 } &&
              death.RecapEvents[0].ActionName == "Raidwide" && death.RecapEvents[0].TargetHpAfter == 55_000 &&
              death.RecapEvents[1].Kind == ActDeathRecapEventKind.Healing && death.RecapEvents[1].Overheal == 5_000 &&
              death.RecapEvents[2].ActionName == "Regen" && death.RecapEvents[2].Overheal == 10_000 &&
              death.RecapEvents[3].ActionName == "Tankbuster" && death.RecapEvents[3].TargetHpAfter == 0,
            "Death recap timeline events or EffectResult HP refinement mismatch.");

        // After raise, a second death 15s later must only include post-raise events (no stale events from death #1).
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(24),
            BuildActionLine("21", BaseTime.AddSeconds(24), "40001001", "Boss", "9999", "Aftershock", "10000001", "Alice",
                "710003", "C3500000", 50_000, 100_000, "00000104"),
            party);
        tracker.ObserveRawLine(
            BaseTime.AddSeconds(24.2),
            $"25|{BaseTime.AddSeconds(24.2):O}|10000001|Alice|40001001|Boss|deadbeef2",
            party);

        var secondSnapshot = tracker.BuildSnapshot(EncounterMode.DutyAttempt);
        Check(secondSnapshot.DeathEvents.Count == 2 &&
              secondSnapshot.DeathEvents[1].LastDamageAction == "Aftershock" &&
              secondSnapshot.DeathEvents[1].RecapEvents is [{ ActionName: "Aftershock", Amount: 50_000 }],
            "Second death after raise leaked stale pre-death events or failed to capture new recap.");
    }

    private static void VerifyTrackerOpenWorldAndFallback()
    {
        var sam = new ActPlayerIdentity("Alice", "Carbuncle", "SAM", true, false) { EntityId = 0x10000001, PartyGroup = 0 };
        IReadOnlyList<ActPlayerIdentity> party = [sam];
        var tracker = new EncounterDetailTracker();
        tracker.StartEncounter(party);

        var swing = new MasterSwing(1, true, new Dnum(32_000), BaseTime.UtcDateTime, 1, "Hakaze", "Alice", "Slashing", "Dummy");
        swing.Tags["DirectHit"] = "True";
        tracker.ObserveCombatAction(swing, party, sam, null);

        var lbSwing = new MasterSwing(1, false, new Dnum(250_000), BaseTime.AddSeconds(2).UtcDateTime, 2, "Doom of the Living", "Limit Break", "Physical", "Dummy");
        tracker.ObserveCombatAction(lbSwing, party, null, null);

        var snapshot = tracker.BuildSnapshot(EncounterMode.OpenWorld);
        Check(snapshot.ActionSummaries.Any(s => s.CombatantId == sam.DisplayName && s.ActionName == "Hakaze" && s.TotalDamage == 32_000 && s.CriticalDirectHits == 1),
            "Open-world MasterSwing outgoing damage breakdown missing.");
        Check(snapshot.ActionSummaries.Any(s => s.CombatantId == "Limit Break" && s.ActionName == "Doom of the Living" && s.TotalDamage == 250_000),
            "Limit Break outgoing damage breakdown missing.");
    }

    private static void VerifyMapperAndMultiSegmentAccumulation()
    {
        var snap1 = new ActEncounterSnapshot(
            Guid.NewGuid(),
            BaseTime,
            BaseTime.AddSeconds(30),
            "Duty Zone",
            "Phase 1",
            [
                new ActCombatantSnapshot("Alice@Carbuncle", "Alice@Carbuncle", "SAM", true, 300_000, 0, 0,
                    TotalDamageTaken: 50_000, TotalHealingTaken: 40_000),
                new ActCombatantSnapshot("Bob@Carbuncle", "Bob@Carbuncle", "WHM", false, 100_000, 200_000, 0,
                    TotalDamageTaken: 30_000, TotalHealingTaken: 30_000, TotalOverheal: 40_000, HealHits: 10, CriticalHeals: 2),
            ])
        {
            ActionSummaries =
            [
                new ActActionSummarySnapshot("Alice@Carbuncle", "Gekko", 180_000, 0, 6, 2, 3, 1, 25_000, 35_000, 0, ActActionSummaryKind.OutgoingDamage),
                new ActActionSummarySnapshot("Bob@Carbuncle", "Medica III", 0, 200_000, 10, 2, 0, 0, 18_000, 24_000, 40_000, ActActionSummaryKind.OutgoingHealing),
            ],
            DeathEvents =
            [
                new ActDeathEventSnapshot(BaseTime.AddSeconds(20), "Alice@Carbuncle", "Alice@Carbuncle", "Boss", "Cleave", 90_000,
                    [new ActDeathRecapEventSnapshot(BaseTime.AddSeconds(19.5), ActDeathRecapEventKind.Damage, "Boss", "Cleave", 90_000, 0, true, false, 0, 90_000)]),
            ],
        };

        var snap2 = new ActEncounterSnapshot(
            Guid.NewGuid(),
            BaseTime.AddSeconds(35),
            BaseTime.AddSeconds(65),
            "Duty Zone",
            "Phase 2",
            [
                new ActCombatantSnapshot("Alice@Carbuncle", "Alice@Carbuncle", "SAM", true, 400_000, 0, 1,
                    TotalDamageTaken: 80_000, TotalHealingTaken: 60_000),
                new ActCombatantSnapshot("Bob@Carbuncle", "Bob@Carbuncle", "WHM", false, 120_000, 250_000, 0,
                    TotalDamageTaken: 40_000, TotalHealingTaken: 35_000, TotalOverheal: 60_000, HealHits: 12, CriticalHeals: 3),
            ])
        {
            ActionSummaries =
            [
                new ActActionSummarySnapshot("Alice@Carbuncle", "Gekko", 220_000, 0, 7, 3, 2, 1, 22_000, 39_000, 0, ActActionSummaryKind.OutgoingDamage),
                new ActActionSummarySnapshot("Bob@Carbuncle", "Medica III", 0, 250_000, 12, 3, 0, 0, 17_000, 27_000, 60_000, ActActionSummaryKind.OutgoingHealing),
            ],
            DeathEvents =
            [
                // Duplicate of death 1 within 1s must be dropped; a new death at +55s must be kept.
                new ActDeathEventSnapshot(BaseTime.AddSeconds(20.4), "Alice@Carbuncle", "Alice@Carbuncle", "Boss", "Cleave", 90_000),
                new ActDeathEventSnapshot(BaseTime.AddSeconds(55), "Bob@Carbuncle", "Bob@Carbuncle", "Boss", "Enrage", 999_999),
            ],
        };

        var seg1 = ActEncounterMapper.Map(snap1);
        var seg2 = ActEncounterMapper.Map(snap2);

        var accumulator = new DutyEncounterAccumulator();
        accumulator.Update(seg1, finished: true, BaseTime.AddSeconds(30), ["Alice@Carbuncle", "Bob@Carbuncle"], 2);
        accumulator.Update(seg2, finished: true, BaseTime.AddSeconds(65), ["Alice@Carbuncle", "Bob@Carbuncle"], 2);
        var merged = accumulator.Complete(BaseTime.AddSeconds(65))!;

        var alice = merged.Combatants.Single(c => c.Id == "Alice@Carbuncle");
        var bob = merged.Combatants.Single(c => c.Id == "Bob@Carbuncle");
        Check(alice.TotalDamageTaken == 130_000 && alice.TotalHealingTaken == 100_000,
            $"Merged Alice taken totals mismatch: {alice}");
        Check(bob.TotalOverheal == 100_000 && bob.EffectiveHealing == 350_000 && bob.HealHits == 22 && bob.CriticalHeals == 5,
            $"Merged Bob healing totals mismatch: {bob}");

        var gekko = merged.ActionSummaries.Single(a => a.CombatantId == "Alice@Carbuncle" && a.ActionName == "Gekko");
        Check(gekko.TotalDamage == 400_000 && gekko.Uses == 13 && gekko.MinAmount == 22_000 && gekko.MaxAmount == 39_000 &&
              gekko.Crits == 5 && gekko.DirectHits == 5 && gekko.CriticalDirectHits == 2,
            $"Merged Gekko action summary mismatch: {gekko}");

        var medica = merged.ActionSummaries.Single(a => a.CombatantId == "Bob@Carbuncle" && a.ActionName == "Medica III");
        Check(medica.TotalHealing == 450_000 && medica.TotalOverheal == 100_000 && medica.EffectiveHealing == 350_000,
            $"Merged Medica III summary mismatch: {medica}");

        Check(merged.DeathEvents.Count == 2 &&
              merged.DeathEvents[0].CombatantId == "Alice@Carbuncle" &&
              merged.DeathEvents[1].CombatantId == "Bob@Carbuncle",
            $"Merged death events count/order mismatch: {merged.DeathEvents.Count}");
    }

    private static void VerifyJsonRoundTripAndLegacyCompatibility()
    {
        var sample = SampleEncounterFactory.Create(BaseTime);
        var json = JsonSerializer.Serialize(sample);
        var restored = JsonSerializer.Deserialize<Encounter>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Check(restored.ActionSummaries.Count == sample.ActionSummaries.Count &&
              restored.DeathEvents.Count == sample.DeathEvents.Count &&
              restored.DeathEvents[0].RecapEvents?.Count == 3,
            "JSON round-trip lost drill-down summaries or death recap events.");

        // Legacy ActionSummary JSON without Kind / TotalOverheal / CounterpartyName must infer healing cleanly.
        const string legacyActionJson = """{"CombatantId":"p2","ActionName":"Cure","TotalDamage":0,"TotalHealing":12000,"Uses":3,"Crits":1,"DirectHits":0}""";
        var legacyAction = JsonSerializer.Deserialize<ActionSummary>(legacyActionJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Check(legacyAction.EffectiveKind == ActionSummaryKind.OutgoingHealing && legacyAction.EffectiveHealing == 12_000,
            "Legacy ActionSummary deserialization failed to infer OutgoingHealing.");

        const string legacyDeathJson = """{"Timestamp":"2026-12-05T12:01:00+00:00","CombatantId":"p3","CombatantName":"Party Member B","LastDamageSource":"Boss"}""";
        var legacyDeath = JsonSerializer.Deserialize<DeathEvent>(legacyDeathJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Check(legacyDeath.LastDamageSource == "Boss" && legacyDeath.RecapEvents is null,
            "Legacy DeathEvent deserialization failed.");
    }

    private static void VerifyPrivacyMasking()
    {
        var config = new PluginConfiguration { UiLanguage = "en" };
        config.Meter.PlayerIdentityMode = PlayerIdentityMode.Anonymous;
        var text = new UiText(config);
        IReadOnlyList<Combatant> party =
        [
            new Combatant("Alice@Carbuncle", "Alice@Carbuncle", "SAM", true, 1000, 0, 0),
            new Combatant("Bob@Carbuncle", "Bob@Carbuncle", "WHM", false, 500, 2000, 0),
        ];

        var maskedHealer = PlayerIdentityFormatter.FormatPartyOrRawName("Bob@Carbuncle", "Bob@Carbuncle", party, config.Meter, text);
        var bossName = PlayerIdentityFormatter.FormatPartyOrRawName(null, "Omega-M", party, config.Meter, text);
        Check(maskedHealer == "Player 1" && bossName == "Omega-M",
            $"Privacy masking mismatch: healer='{maskedHealer}', boss='{bossName}'");
    }

    private static void VerifySampleEncounterDetails()
    {
        var sample = SampleEncounterFactory.Create(BaseTime);
        var kinds = sample.ActionSummaries.Select(static s => s.EffectiveKind).Distinct().ToHashSet();
        Check(kinds.Contains(ActionSummaryKind.OutgoingDamage) &&
              kinds.Contains(ActionSummaryKind.OutgoingHealing) &&
              kinds.Contains(ActionSummaryKind.IncomingDamage) &&
              kinds.Contains(ActionSummaryKind.IncomingHealing) &&
              sample.DeathEvents.Count == 1 &&
              sample.DeathEvents[0].RecapEvents is { Count: 3 },
            "SampleEncounterFactory must populate all four drill-down kinds and a death recap.");
    }

    private static string BuildActionLine(
        string lineType,
        DateTimeOffset timestamp,
        string sourceId,
        string sourceName,
        string actionId,
        string actionName,
        string targetId,
        string targetName,
        string effectFlags,
        string effectValue,
        long targetHp,
        long targetMaxHp,
        string packetId)
    {
        var fields = new string[47];
        Array.Fill(fields, "0");
        fields[0] = lineType;
        fields[1] = timestamp.ToString("O", CultureInfo.InvariantCulture);
        fields[2] = sourceId;
        fields[3] = sourceName;
        fields[4] = actionId;
        fields[5] = actionName;
        fields[6] = targetId;
        fields[7] = targetName;
        fields[8] = effectFlags;
        fields[9] = effectValue;
        fields[24] = targetHp.ToString(CultureInfo.InvariantCulture);
        fields[25] = targetMaxHp.ToString(CultureInfo.InvariantCulture);
        fields[44] = packetId;
        fields[46] = "";
        return string.Join('|', fields);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
