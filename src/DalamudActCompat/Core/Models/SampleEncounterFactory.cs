namespace DalamudActCompat.Core.Models;

public static class SampleEncounterFactory
{
    public static Encounter Create(DateTimeOffset now)
    {
        var start = now - TimeSpan.FromSeconds(120);
        var deathAt = start + TimeSpan.FromSeconds(78);
        var combatants = new[]
        {
            new Combatant("local", "You", "SAM", true, 1_245_000, 18_000, 0,
                Dps: 10_375, EncDps: 10_375, DamageHits: 72, CriticalHits: 24, CriticalDirectHits: 10,
                DirectHits: 28, HighestDamageAction: "Midare Setsugekka", HighestDamage: 88_400,
                TotalDamageTaken: 142_000, TotalHealingTaken: 175_000, TotalOverheal: 4_000, HealHits: 2, CriticalHeals: 0),
            new Combatant("p2", "Party Member A", "WHM", false, 420_000, 965_000, 0,
                Dps: 3_500, EncDps: 3_500, DamageHits: 44, CriticalHits: 11, CriticalDirectHits: 2,
                DirectHits: 9, HighestDamageAction: "Afflatus Misery", HighestDamage: 62_100,
                TotalDamageTaken: 118_000, TotalHealingTaken: 152_000, TotalOverheal: 225_000, HealHits: 58, CriticalHeals: 14),
            new Combatant("p3", "Party Member B", "DRG", false, 1_030_000, 12_000, 1,
                Dps: 8_583, EncDps: 8_583, DamageHits: 66, CriticalHits: 21, CriticalDirectHits: 8,
                DirectHits: 22, HighestDamageAction: "Stardiver", HighestDamage: 74_200,
                TotalDamageTaken: 268_000, TotalHealingTaken: 164_000, TotalOverheal: 2_000, HealHits: 1, CriticalHeals: 0),
            new Combatant("p4", "Party Member C", "BRD", false, 880_000, 24_000, 0,
                Dps: 7_333, EncDps: 7_333, DamageHits: 84, CriticalHits: 28, CriticalDirectHits: 9,
                DirectHits: 26, HighestDamageAction: "Apex Arrow", HighestDamage: 54_800,
                TotalDamageTaken: 126_000, TotalHealingTaken: 148_000, TotalOverheal: 6_000, HealHits: 2, CriticalHeals: 0),
        };

        var actions = new[]
        {
            new ActionSummary("local", "Midare Setsugekka", 442_000, 0, 6, 6, 3, 3, 68_200, 88_400, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("local", "Gekko", 295_000, 0, 14, 5, 6, 2, 16_400, 31_200, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("local", "Kasha", 268_000, 0, 13, 4, 5, 2, 16_100, 30_400, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("p2", "Glare III", 298_000, 0, 28, 7, 6, 1, 9_200, 16_400, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("p2", "Afflatus Misery", 122_000, 0, 2, 1, 1, 1, 59_900, 62_100, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("p2", "Afflatus Rapture", 0, 480_000, 20, 6, 0, 0, 19_000, 34_000, 112_000, ActionSummaryKind.OutgoingHealing),
            new ActionSummary("p2", "Medica III", 0, 315_000, 24, 5, 0, 0, 10_200, 18_500, 84_000, ActionSummaryKind.OutgoingHealing),
            new ActionSummary("p2", "Tetragrammaton", 0, 170_000, 4, 2, 0, 0, 34_000, 56_000, 29_000, ActionSummaryKind.OutgoingHealing),
            new ActionSummary("p3", "Stardiver", 284_000, 0, 4, 2, 2, 1, 58_000, 74_200, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("p3", "Heavens' Thrust", 412_000, 0, 18, 6, 7, 3, 18_500, 32_100, 0, ActionSummaryKind.OutgoingDamage),
            new ActionSummary("p3", "Raidwide Nova", 156_000, 0, 2, 0, 0, 0, 74_000, 82_000, 0, ActionSummaryKind.IncomingDamage, "Training Dummy"),
            new ActionSummary("p3", "Fatal Cleave", 112_000, 0, 1, 1, 0, 0, 112_000, 112_000, 0, ActionSummaryKind.IncomingDamage, "Training Dummy"),
            new ActionSummary("p3", "Afflatus Rapture", 0, 96_000, 4, 1, 0, 0, 21_000, 30_000, 18_000, ActionSummaryKind.IncomingHealing, "p2"),
            new ActionSummary("p3", "Tetragrammaton", 0, 68_000, 2, 1, 0, 0, 31_000, 37_000, 8_000, ActionSummaryKind.IncomingHealing, "p2"),
            new ActionSummary("local", "Raidwide Nova", 142_000, 0, 2, 0, 0, 0, 69_000, 73_000, 0, ActionSummaryKind.IncomingDamage, "Training Dummy"),
            new ActionSummary("local", "Afflatus Rapture", 0, 175_000, 7, 2, 0, 0, 21_000, 31_000, 24_000, ActionSummaryKind.IncomingHealing, "p2"),
        };

        var deaths = new[]
        {
            new DeathEvent(
                deathAt,
                "p3",
                "Party Member B",
                "Training Dummy",
                "Fatal Cleave",
                112_000,
                new[]
                {
                    new DeathRecapEvent(deathAt - TimeSpan.FromSeconds(5.4), DeathRecapEventKind.Damage, "Training Dummy", "Raidwide Nova", 82_000, 0, false, false, 78_000, 160_000),
                    new DeathRecapEvent(deathAt - TimeSpan.FromSeconds(2.9), DeathRecapEventKind.Healing, "Party Member A", "Afflatus Rapture", 28_000, 0, false, false, 106_000, 160_000, "p2"),
                    new DeathRecapEvent(deathAt - TimeSpan.FromSeconds(0.4), DeathRecapEventKind.Damage, "Training Dummy", "Fatal Cleave", 112_000, 0, true, false, 0, 160_000),
                }),
        };

        return new Encounter(
            Guid.NewGuid(),
            start,
            null,
            "Sample Zone",
            "Training Dummy",
            combatants,
            Array.Empty<DamageEvent>(),
            Array.Empty<HealEvent>(),
            deaths,
            actions,
            new[]
            {
                new JobSummary("SAM", 1_245_000, 18_000, 1),
                new JobSummary("WHM", 420_000, 965_000, 1),
                new JobSummary("DRG", 1_030_000, 12_000, 1),
                new JobSummary("BRD", 880_000, 24_000, 1),
            });
    }
}
