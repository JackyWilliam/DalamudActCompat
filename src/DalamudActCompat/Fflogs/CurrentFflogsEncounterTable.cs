using System.Globalization;

namespace DalamudActCompat.Fflogs;

internal sealed record CurrentFflogsEncounter(
    uint TerritoryId,
    int Phase,
    int EncounterId,
    string EncounterName,
    int Difficulty);

internal sealed record FflogsRankingScope(
    string DisplayRegion,
    string CacheRegion,
    string? ServerRegion,
    int? Partition,
    bool FindNewestPartition = false);

internal static class CurrentFflogsEncounterTable
{
    // FFLogs zone 73 is the currently supported AAC Heavyweight ranking tier.
    // Keeping the active tier in one table makes a tier rollover an explicit,
    // reviewable data change and prevents stale cached encounters from opening.
    internal const int ZoneId = 73;
    internal const string ZoneName = "AAC Heavyweight";
    private const int LegacyUltimatesZoneId = 59;
    internal const string RankingMetric = "dps";
    private static readonly FflogsRankingScope ChineseRankingScope = new(
        "CN",
        "CN",
        "CN",
        9);
    // FFLogs treats both filters as optional. Leaving them unset follows its current
    // worldwide partition without guessing a patch number that can change independently.
    private static readonly FflogsRankingScope GlobalRankingScope = new(
        "Global",
        "GLOBAL-LATEST",
        null,
        null);
    // China's partition number differs between FFLogs zones and grows with every patch (Dragonsong's
    // Reprise is at 39 while the savage tier is at 9), and FFLogs' own "latest" is the global one.
    // The service therefore looks the newest Chinese partition up in the zone's own list.
    private static readonly FflogsRankingScope ChineseUltimateRankingScope = new(
        "CN",
        "CN-LATEST",
        "CN",
        null,
        FindNewestPartition: true);

    private static readonly IReadOnlyDictionary<uint, DutyEntry> Duties =
        new Dictionary<uint, DutyEntry>
        {
            [1320] = new(101, "Vamp Fatale", 100),
            [1321] = new(101, "Vamp Fatale", 101),
            [1322] = new(102, "Red Hot and Deep Blue", 100),
            [1323] = new(102, "Red Hot and Deep Blue", 101),
            [1324] = new(103, "The Tyrant", 100),
            [1325] = new(103, "The Tyrant", 101),
            [1326] = new(104, "Lindwurm", 100),
            [1327] = new(104, "Lindwurm", 101, 105, "Lindwurm II"),
            // Ultimates keep their rankings open for the whole expansion. FFLogs lists the older ones
            // together as "Ultimates (Legacy)" with new numbers, gives each current one its own zone,
            // and calls their only difficulty Normal (100).
            [733] = new(1073, "The Unending Coil of Bahamut", 100, ZoneId: LegacyUltimatesZoneId),
            [777] = new(1074, "The Weapon's Refrain", 100, ZoneId: LegacyUltimatesZoneId),
            [887] = new(1075, "The Epic of Alexander", 100, ZoneId: LegacyUltimatesZoneId),
            [968] = new(1076, "Dragonsong's Reprise", 100, ZoneId: LegacyUltimatesZoneId),
            [1122] = new(1077, "The Omega Protocol", 100, ZoneId: LegacyUltimatesZoneId),
            [1238] = new(1079, "Futures Rewritten", 100, ZoneId: 65),
            [1363] = new(1085, "Dancing Mad", 100, ZoneId: 76),
        };

    private static readonly HashSet<int> EncounterIds =
        Duties.Values
            .SelectMany(static duty => duty.PhaseTwoEncounterId is int phaseTwoId
                ? new[] { duty.PhaseOneEncounterId, phaseTwoId }
                : new[] { duty.PhaseOneEncounterId })
            .ToHashSet();

    private static readonly IReadOnlyDictionary<int, int> UltimateZones =
        Duties.Values
            .Where(static duty => duty.ZoneId != ZoneId)
            .ToDictionary(static duty => duty.PhaseOneEncounterId, static duty => duty.ZoneId);

    private static readonly HashSet<(int EncounterId, int Difficulty)> Rankings =
        Duties.Values
            .SelectMany(static duty => duty.PhaseTwoEncounterId is int phaseTwoId
                ? new[]
                {
                    (duty.PhaseOneEncounterId, duty.Difficulty),
                    (phaseTwoId, duty.Difficulty),
                }
                : new[] { (duty.PhaseOneEncounterId, duty.Difficulty) })
            .ToHashSet();

    // The fights in which FFLogs divides by the whole time, transitions included. In all others it
    // leaves out the time in which no enemy can be hit. There is no pattern to it and the API does
    // not say, so it was read off two public kills of each fight here (damage divided by the DPS
    // shown, against the length of the fight) on 2026-12-29. A new fight has to be looked up too.
    private static readonly HashSet<int> DowntimeCounted = [101, 103, 105, 1073, 1074, 1075, 1076];

    private static readonly HashSet<uint> LindwurmPhaseTwoActions =
    [
        0xBBD8,
        0xBBD9,
        0xBBDA,
        0xBBDB,
        0xBBDC,
        0xBBDD,
        0xBBDE,
        0xBBDF,
        0xBBE1,
        0xBCF3,
    ];

    internal static bool CountsDowntime(int encounterId) => DowntimeCounted.Contains(encounterId);

    internal static bool IsSupportedEncounter(int encounterId)
        => EncounterIds.Contains(encounterId);

    internal static bool IsSupportedRanking(int encounterId, int difficulty)
        => Rankings.Contains((encounterId, difficulty));

    internal static FflogsRankingScope GetRankingScope(bool chineseRegion)
        => chineseRegion ? ChineseRankingScope : GlobalRankingScope;

    // The population one encounter is compared with; no encounter means the raid tier's.
    internal static FflogsRankingScope GetEncounterScope(bool chineseRegion, int? encounterId)
        => chineseRegion && encounterId is { } id && UltimateZones.ContainsKey(id)
            ? ChineseUltimateRankingScope
            : GetRankingScope(chineseRegion);

    internal static int GetZoneId(int? encounterId)
        => encounterId is { } id && UltimateZones.TryGetValue(id, out var zoneId) ? zoneId : ZoneId;

    // FFLogs ranks an ultimate as one fight from pull to kill. ACT may close a record at a phase
    // change, so the record in progress alone would compare one phase with whole-fight rankings.
    internal static bool RanksWholePull(uint? territoryId)
        => territoryId is { } id && Duties.TryGetValue(id, out var duty) && duty.ZoneId != ZoneId;

    internal static bool TryGetRankingScope(
        int encounterId,
        string region,
        int? partition,
        out FflogsRankingScope scope)
    {
        foreach (var chineseRegion in new[] { true, false })
        {
            scope = GetEncounterScope(chineseRegion, encounterId);
            if (string.Equals(region, scope.CacheRegion, StringComparison.OrdinalIgnoreCase) &&
                partition == scope.Partition)
            {
                return true;
            }
        }

        scope = null!;
        return false;
    }

    internal static bool TryResolve(uint territoryId, int phase, out CurrentFflogsEncounter encounter)
    {
        if (!Duties.TryGetValue(territoryId, out var duty))
        {
            encounter = null!;
            return false;
        }

        var usePhaseTwo = phase >= 2 && duty.PhaseTwoEncounterId is not null;
        encounter = new CurrentFflogsEncounter(
            territoryId,
            usePhaseTwo ? 2 : 1,
            usePhaseTwo ? duty.PhaseTwoEncounterId!.Value : duty.PhaseOneEncounterId,
            usePhaseTwo ? duty.PhaseTwoEncounterName! : duty.PhaseOneEncounterName,
            duty.Difficulty);
        return true;
    }

    internal static int ObservePhase(uint territoryId, int currentPhase, string actLine)
    {
        if (territoryId != 1327 || currentPhase >= 2 || string.IsNullOrWhiteSpace(actLine))
        {
            return currentPhase;
        }

        var fields = actLine.Split('|');
        if (fields.Length <= 4 || (fields[0] != "20" && fields[0] != "21"))
        {
            return currentPhase;
        }

        return uint.TryParse(fields[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var actionId) &&
               LindwurmPhaseTwoActions.Contains(actionId)
            ? 2
            : currentPhase;
    }

    private sealed record DutyEntry(
        int PhaseOneEncounterId,
        string PhaseOneEncounterName,
        int Difficulty,
        int? PhaseTwoEncounterId = null,
        string? PhaseTwoEncounterName = null,
        int ZoneId = ZoneId);
}
