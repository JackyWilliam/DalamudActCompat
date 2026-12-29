using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Parser;

internal sealed class DutyEncounterAccumulator
{
    private readonly Dictionary<string, CombatantTotals> completedCombatants =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CombatantTotals> completedParsedPlayers =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> completedSegmentIds = [];
    private readonly HashSet<Guid> segmentIds = [];
    private readonly List<Encounter> completedSegments = [];
    private readonly List<ActionSummary> completedActionSummaries = [];
    private readonly List<DeathEvent> completedDeathEvents = [];
    private readonly List<string> displayRoster = [];
    private double completedDurationSeconds;
    private int partyCapacity;
    private Guid sessionId;
    private DateTimeOffset? startTime;
    private uint? territoryId;
    private string zoneName = string.Empty;
    private Encounter? latestSegment;

    public bool HasData => latestSegment is not null || completedCombatants.Count > 0;

    public DateTimeOffset CurrentTime => latestSegment?.TimeAnchor?.Now ?? DateTimeOffset.UtcNow;

    public string ZoneName => zoneName;

    public IReadOnlyCollection<Guid> SegmentIds => segmentIds;

    public Encounter Update(
        Encounter segment,
        bool finished,
        DateTimeOffset now,
        IReadOnlyList<string>? currentPartyMemberIds = null,
        int observedPartyCapacity = 0)
    {
        ArgumentNullException.ThrowIfNull(segment);
        BeginOrUpdateSession(segment);
        UpdateDisplayRoster(segment, currentPartyMemberIds, observedPartyCapacity);
        latestSegment = segment;
        segmentIds.Add(segment.Id);
        if (finished && completedSegmentIds.Add(segment.Id))
        {
            var segmentDurationSeconds = ResolveSegmentDurationSeconds(segment, now);
            AddCombatants(segment.Combatants, segmentDurationSeconds);
            AddCombatants(segment.ParsedPlayers ?? segment.Combatants, segmentDurationSeconds, completedParsedPlayers);
            completedActionSummaries.AddRange(segment.ActionSummaries);
            completedDeathEvents.AddRange(segment.DeathEvents);
            completedDurationSeconds += segmentDurationSeconds;
            completedSegments.Add(CompleteSegmentRecord(segment, now));
        }

        var activeSegment = !finished && !completedSegmentIds.Contains(segment.Id)
            ? segment
            : null;
        return Build(activeSegment, endTime: null, now);
    }

    /// <summary>
    /// Keeps the FFLogs estimates of the pull so far. The duty may be gone by the time the pull is
    /// completed, and with it the ranking to compare with.
    /// </summary>
    public void KeepEstimates(Encounter pull)
    {
        foreach (var combatant in pull.Combatants)
        {
            if (completedCombatants.TryGetValue(CombatantKey(combatant), out var totals)) totals.KeepEstimate(combatant);
        }
    }

    public Encounter? Complete(DateTimeOffset endTime)
    {
        if (!HasData || startTime is null)
        {
            Reset();
            return null;
        }

        if (latestSegment is not null && completedSegmentIds.Add(latestSegment.Id))
        {
            var segmentDurationSeconds = ResolveSegmentDurationSeconds(latestSegment, endTime);
            AddCombatants(latestSegment.Combatants, segmentDurationSeconds);
            AddCombatants(latestSegment.ParsedPlayers ?? latestSegment.Combatants, segmentDurationSeconds, completedParsedPlayers);
            completedActionSummaries.AddRange(latestSegment.ActionSummaries);
            completedDeathEvents.AddRange(latestSegment.DeathEvents);
            completedDurationSeconds += segmentDurationSeconds;
            completedSegments.Add(CompleteSegmentRecord(latestSegment, endTime));
        }

        var completed = Build(activeSegment: null, endTime, endTime);
        Reset();
        return completed;
    }

    public void Reset()
    {
        completedCombatants.Clear();
        completedParsedPlayers.Clear();
        completedSegmentIds.Clear();
        segmentIds.Clear();
        completedSegments.Clear();
        completedActionSummaries.Clear();
        completedDeathEvents.Clear();
        displayRoster.Clear();
        completedDurationSeconds = 0;
        partyCapacity = 0;
        sessionId = Guid.Empty;
        startTime = null;
        territoryId = null;
        zoneName = string.Empty;
        latestSegment = null;
    }

    private void BeginOrUpdateSession(Encounter segment)
    {
        if (sessionId == Guid.Empty)
        {
            sessionId = Guid.NewGuid();
            startTime = segment.StartTime;
        }
        else if (segment.StartTime < startTime)
        {
            startTime = segment.StartTime;
        }

        if (!string.IsNullOrWhiteSpace(segment.ZoneName))
        {
            zoneName = segment.ZoneName;
        }
        if (segment.TerritoryId is > 0)
        {
            territoryId = segment.TerritoryId;
        }
    }

    private void AddCombatants(
        IEnumerable<Combatant> combatants,
        double encounterDurationSeconds,
        Dictionary<string, CombatantTotals>? target = null)
    {
        target ??= completedCombatants;
        foreach (var combatant in combatants)
        {
            var key = CombatantKey(combatant);
            if (!target.TryGetValue(key, out var totals))
            {
                totals = new CombatantTotals();
                target.Add(key, totals);
            }

            totals.Add(combatant, encounterDurationSeconds);
        }
    }

    private void UpdateDisplayRoster(
        Encounter segment,
        IReadOnlyList<string>? currentPartyMemberIds,
        int observedPartyCapacity)
    {
        if (currentPartyMemberIds is null)
        {
            return;
        }

        var currentRoster = currentPartyMemberIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        partyCapacity = Math.Max(
            partyCapacity,
            Math.Max(observedPartyCapacity, currentRoster.Length));
        if (currentRoster.Length == 0 || partyCapacity == 0)
        {
            return;
        }

        var nextRoster = new List<string>(partyCapacity);
        AddRosterMembers(nextRoster, currentRoster);
        if (nextRoster.Count < partyCapacity)
        {
            // During a vacancy the most recent roster fills the empty slot. Once a replacement
            // makes the live roster full, this branch is skipped and the departed member leaves
            // the current pull's ranking without transferring their totals to another player.
            AddRosterMembers(nextRoster, displayRoster);
            AddRosterMembers(
                nextRoster,
                segment.Combatants
                    .Where(static combatant => !IsLimitBreak(combatant))
                    .Select(CombatantKey));
        }

        displayRoster.Clear();
        displayRoster.AddRange(nextRoster);
    }

    private void AddRosterMembers(List<string> target, IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (target.Count == partyCapacity)
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(candidate) ||
                target.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            target.Add(candidate);
        }
    }

    private Encounter Build(
        Encounter? activeSegment,
        DateTimeOffset? endTime,
        DateTimeOffset now)
    {
        var activeDurationSeconds = activeSegment is null
            ? 0
            : ResolveSegmentDurationSeconds(activeSegment, now);
        var merged = completedCombatants.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Clone(),
            StringComparer.OrdinalIgnoreCase);
        if (activeSegment is not null)
        {
            foreach (var combatant in activeSegment.Combatants)
            {
                var key = CombatantKey(combatant);
                if (!merged.TryGetValue(key, out var totals))
                {
                    totals = new CombatantTotals();
                    merged.Add(key, totals);
                }

                totals.Add(combatant, activeDurationSeconds);
            }
        }

        var sessionStart = startTime ?? now;
        var durationSeconds = Math.Max(
            1,
            completedDurationSeconds + activeDurationSeconds);
        // Accumulate the parser view independently of roster replacement. Switching
        // display policy must not erase recorded non-party players or count a segment twice.
        var parsed = completedParsedPlayers.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        if (activeSegment is not null)
            AddCombatants(activeSegment.ParsedPlayers ?? activeSegment.Combatants, activeDurationSeconds, parsed);
        var visibleRoster = displayRoster.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var combatants = merged
            .Where(pair =>
                visibleRoster.Count == 0 ||
                visibleRoster.Contains(pair.Key) ||
                pair.Value.IsLimitBreak)
            .Select(pair => pair.Value.ToCombatant(durationSeconds))
            .ToArray();
        var jobs = combatants
            .Where(static combatant => !string.IsNullOrWhiteSpace(combatant.Job))
            .GroupBy(static combatant => combatant.Job, StringComparer.OrdinalIgnoreCase)
            .Select(static group => new JobSummary(
                group.Key,
                group.Sum(static combatant => combatant.TotalDamage),
                group.Sum(static combatant => combatant.TotalHealing),
                group.Count()))
            .ToArray();
        var displayName = string.IsNullOrWhiteSpace(zoneName)
            ? activeSegment?.EnemyName ?? "Duty"
            : zoneName;
        var mergedActions = MergeActionSummaries(
            completedActionSummaries,
            activeSegment?.ActionSummaries,
            visibleRoster);
        var mergedDeaths = MergeDeathEvents(
            completedDeathEvents,
            activeSegment?.DeathEvents,
            visibleRoster);
        return new Encounter(
            sessionId,
            sessionStart,
            endTime,
            zoneName,
            displayName,
            combatants,
            Array.Empty<DamageEvent>(),
            Array.Empty<HealEvent>(),
            mergedDeaths,
            mergedActions,
            jobs)
        {
            // FFLogs comparisons must use a concrete ACT record, never the pull folder
            // aggregate that can span several phase records.
            FflogsRankingEncounter = activeSegment ?? latestSegment,
            TimeAnchor = (activeSegment ?? latestSegment)?.TimeAnchor,
            TerritoryId = territoryId,
            IsTransitioning = (activeSegment ?? latestSegment)?.IsTransitioning == true,
            PartyCapacity = partyCapacity,
            ParsedPlayers = parsed.Values.Select(value => value.ToCombatant(durationSeconds)).ToArray(),
            ParserContext = (activeSegment ?? latestSegment)?.ParserContext,
            SegmentRecords = BuildSegmentRecords(activeSegment),
            // ACT treats merged fragments as the sum of their active encounter durations.
            // Transition downtime inside one pull must not lower DPS.
            CombatDuration = TimeSpan.FromSeconds(durationSeconds),
        };
    }

    private IReadOnlyList<Encounter> BuildSegmentRecords(Encounter? activeSegment)
    {
        if (activeSegment is null || completedSegmentIds.Contains(activeSegment.Id))
        {
            return completedSegments.ToArray();
        }

        return completedSegments.Append(WithoutDetails(activeSegment)).ToArray();
    }

    // The pull itself carries the merged skill breakdown and death recap (built from
    // completedActionSummaries / completedDeathEvents, not from these records). The ACT
    // fragments kept as SegmentRecords would only store the same details a second time, and
    // every pull is written to the history file.
    private static Encounter WithoutDetails(Encounter segment)
        => segment with { ActionSummaries = [], DeathEvents = [] };

    private static Encounter CompleteSegmentRecord(
        Encounter segment,
        DateTimeOffset fallbackEndTime)
        => WithoutDetails(segment) with
        {
            EndTime = segment.EndTime ?? fallbackEndTime,
            SegmentRecords = [],
        };

    private static double ResolveSegmentDurationSeconds(
        Encounter segment,
        DateTimeOffset fallbackEndTime)
        => segment.CombatDuration is { } combatDuration && combatDuration > TimeSpan.Zero
            ? Math.Max(1, combatDuration.TotalSeconds)
            : Math.Max(
                1,
                (segment.EndTime.GetValueOrDefault(fallbackEndTime) - segment.StartTime)
                .TotalSeconds);

    private static IReadOnlyList<ActionSummary> MergeActionSummaries(
        IReadOnlyList<ActionSummary> completed,
        IReadOnlyList<ActionSummary>? active,
        HashSet<string> visibleRoster)
    {
        if (completed.Count == 0 && (active is null || active.Count == 0))
        {
            return Array.Empty<ActionSummary>();
        }

        var buckets = new Dictionary<ActionMergeKey, ActionSummary>();
        void MergeList(IEnumerable<ActionSummary> source)
        {
            foreach (var item in source)
            {
                if (visibleRoster.Count > 0 &&
                    !visibleRoster.Contains(item.CombatantId) &&
                    !string.Equals(item.CombatantId, ChineseCombatChatContext.LimitBreakActorName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = new ActionMergeKey(
                    item.CombatantId,
                    item.EffectiveKind,
                    item.ActionName,
                    item.CounterpartyName ?? string.Empty);
                if (!buckets.TryGetValue(key, out var existing))
                {
                    buckets[key] = item;
                    continue;
                }

                var minAmount = existing.MinAmount == 0
                    ? item.MinAmount
                    : item.MinAmount == 0
                        ? existing.MinAmount
                        : Math.Min(existing.MinAmount, item.MinAmount);
                buckets[key] = existing with
                {
                    TotalDamage = existing.TotalDamage + item.TotalDamage,
                    TotalHealing = existing.TotalHealing + item.TotalHealing,
                    TotalOverheal = existing.TotalOverheal + item.TotalOverheal,
                    Uses = existing.Uses + item.Uses,
                    Crits = existing.Crits + item.Crits,
                    DirectHits = existing.DirectHits + item.DirectHits,
                    CriticalDirectHits = existing.CriticalDirectHits + item.CriticalDirectHits,
                    MinAmount = minAmount,
                    MaxAmount = Math.Max(existing.MaxAmount, item.MaxAmount),
                };
            }
        }

        MergeList(completed);
        if (active is not null)
        {
            MergeList(active);
        }

        return buckets.Values.ToArray();
    }

    private static IReadOnlyList<DeathEvent> MergeDeathEvents(
        IReadOnlyList<DeathEvent> completed,
        IReadOnlyList<DeathEvent>? active,
        HashSet<string> visibleRoster)
    {
        if (completed.Count == 0 && (active is null || active.Count == 0))
        {
            return Array.Empty<DeathEvent>();
        }

        var result = new List<DeathEvent>(completed.Count + (active?.Count ?? 0));
        var combined = active is null ? completed : completed.Concat(active);
        foreach (var item in combined.OrderBy(static death => death.Timestamp))
        {
            if (visibleRoster.Count > 0 && !visibleRoster.Contains(item.CombatantId))
            {
                continue;
            }

            if (result.Any(existing =>
                    string.Equals(existing.CombatantId, item.CombatantId, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs((existing.Timestamp - item.Timestamp).TotalSeconds) <= 1.0))
            {
                continue;
            }

            result.Add(item);
        }

        return result.ToArray();
    }

    private readonly struct ActionMergeKey(
        string combatantId,
        ActionSummaryKind kind,
        string actionName,
        string counterpartyName) : IEquatable<ActionMergeKey>
    {
        public string CombatantId { get; } = combatantId;
        public ActionSummaryKind Kind { get; } = kind;
        public string ActionName { get; } = actionName;
        public string CounterpartyName { get; } = counterpartyName;

        public bool Equals(ActionMergeKey other)
            => Kind == other.Kind &&
               string.Equals(CombatantId, other.CombatantId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(ActionName, other.ActionName, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(CounterpartyName, other.CounterpartyName, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is ActionMergeKey other && Equals(other);

        public override int GetHashCode()
            => HashCode.Combine(
                (int)Kind,
                StringComparer.OrdinalIgnoreCase.GetHashCode(CombatantId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(ActionName),
                StringComparer.OrdinalIgnoreCase.GetHashCode(CounterpartyName));
    }

    private static string CombatantKey(Combatant combatant)
        => string.IsNullOrWhiteSpace(combatant.Id)
            ? combatant.Name
            : combatant.Id;

    private static bool IsLimitBreak(Combatant combatant)
        => string.Equals(
            combatant.Name,
            ChineseCombatChatContext.LimitBreakActorName,
            StringComparison.OrdinalIgnoreCase);

    private sealed class CombatantTotals
    {
        private string id = string.Empty;
        private string name = string.Empty;
        private string job = string.Empty;
        private bool isLocalPlayer;
        private long totalDamage;
        private long totalHealing;
        private long totalDamageTaken;
        private long totalHealingTaken;
        private long totalOverheal;
        private int healHits;
        private int criticalHeals;
        private int deaths;
        private int damageHits;
        private int criticalHits;
        private int directHits;
        private int criticalDirectHits;
        private string highestDamageAction = string.Empty;
        private long highestDamage;
        private int partyGroup;
        private double? fflogsPercentile;
        private string? fflogsEncounterName;
        private DateTimeOffset? fflogsDataUpdatedAt;
        private string? fflogsMetric;
        private bool fflogsDataStale;
        private double personalDamageDurationSeconds;
        private double externalDamageDurationSeconds;
        private double raidContributionDamage;

        public bool IsLimitBreak
            => string.Equals(
                name,
                ChineseCombatChatContext.LimitBreakActorName,
                StringComparison.OrdinalIgnoreCase);

        public void Add(Combatant combatant, double encounterDurationSeconds)
        {
            if (!string.IsNullOrWhiteSpace(combatant.Id))
            {
                id = combatant.Id;
            }
            if (!string.IsNullOrWhiteSpace(combatant.Name))
            {
                name = combatant.Name;
            }
            if (!string.IsNullOrWhiteSpace(combatant.Job))
            {
                job = combatant.Job;
            }
            isLocalPlayer |= combatant.IsLocalPlayer;
            totalDamage += combatant.TotalDamage;
            totalHealing += combatant.TotalHealing;
            totalDamageTaken += combatant.TotalDamageTaken;
            totalHealingTaken += combatant.TotalHealingTaken;
            totalOverheal += combatant.TotalOverheal;
            healHits += combatant.HealHits;
            criticalHeals += combatant.CriticalHeals;
            deaths += combatant.Deaths;
            damageHits += combatant.DamageHits;
            criticalHits += combatant.CriticalHits;
            directHits += combatant.DirectHits;
            criticalDirectHits += combatant.CriticalDirectHits;
            // A duty total is a running maximum, not a sum across encounter segments.
            if (combatant.HighestDamage > highestDamage)
            {
                highestDamage = combatant.HighestDamage;
                highestDamageAction = combatant.HighestDamageAction;
            }
            if (combatant.PartyGroup > 0)
            {
                partyGroup = combatant.PartyGroup;
            }
            KeepEstimate(combatant);
            personalDamageDurationSeconds += ResolveDamageDuration(
                combatant.TotalDamage,
                combatant.Dps,
                encounterDurationSeconds);
            externalDamageDurationSeconds += ResolveDamageDuration(
                combatant.TotalDamage,
                combatant.ExtDps,
                encounterDurationSeconds);
            raidContributionDamage += (combatant.Rdps > 0
                    ? combatant.Rdps
                    : combatant.EncDps > 0
                        ? combatant.EncDps
                        : combatant.TotalDamage / Math.Max(1, encounterDurationSeconds)) *
                encounterDurationSeconds;
        }

        public CombatantTotals Clone()
            => new()
            {
                id = id,
                name = name,
                job = job,
                isLocalPlayer = isLocalPlayer,
                totalDamage = totalDamage,
                totalHealing = totalHealing,
                totalDamageTaken = totalDamageTaken,
                totalHealingTaken = totalHealingTaken,
                totalOverheal = totalOverheal,
                healHits = healHits,
                criticalHeals = criticalHeals,
                deaths = deaths,
                damageHits = damageHits,
                criticalHits = criticalHits,
                directHits = directHits,
                criticalDirectHits = criticalDirectHits,
                highestDamageAction = highestDamageAction,
                highestDamage = highestDamage,
                partyGroup = partyGroup,
                fflogsPercentile = fflogsPercentile,
                fflogsEncounterName = fflogsEncounterName,
                fflogsDataUpdatedAt = fflogsDataUpdatedAt,
                fflogsMetric = fflogsMetric,
                fflogsDataStale = fflogsDataStale,
                personalDamageDurationSeconds = personalDamageDurationSeconds,
                externalDamageDurationSeconds = externalDamageDurationSeconds,
                raidContributionDamage = raidContributionDamage,
            };

        public void KeepEstimate(Combatant combatant)
        {
            if (combatant.FflogsPercentile is { } percentile &&
                double.IsFinite(percentile) &&
                percentile >= 0 &&
                percentile <= 100 &&
                !string.IsNullOrWhiteSpace(combatant.FflogsEncounterName))
            {
                fflogsPercentile = percentile;
                fflogsEncounterName = combatant.FflogsEncounterName;
                fflogsDataUpdatedAt = combatant.FflogsDataUpdatedAt;
                fflogsMetric = combatant.FflogsMetric;
                fflogsDataStale = combatant.FflogsDataStale;
            }
        }

        public Combatant ToCombatant(double durationSeconds)
        {
            var encounterRate = totalDamage / durationSeconds;
            var personalRate = totalDamage / Math.Max(
                1,
                personalDamageDurationSeconds > 0
                    ? personalDamageDurationSeconds
                    : durationSeconds);
            var externalRate = totalDamage / Math.Max(
                1,
                externalDamageDurationSeconds > 0
                    ? externalDamageDurationSeconds
                    : durationSeconds);
            return new Combatant(
                id,
                name,
                job,
                isLocalPlayer,
                totalDamage,
                totalHealing,
                deaths,
                personalRate,
                encounterRate,
                externalRate,
                damageHits,
                criticalHits,
                criticalDirectHits,
                fflogsPercentile,
                fflogsEncounterName,
                raidContributionDamage / durationSeconds,
                fflogsDataUpdatedAt,
                fflogsMetric,
                fflogsDataStale,
                directHits,
                highestDamageAction,
                highestDamage,
                partyGroup,
                totalDamageTaken,
                totalHealingTaken,
                Math.Min(totalHealing, totalOverheal),
                healHits,
                criticalHeals);
        }

        private static double ResolveDamageDuration(
            long damage,
            double rate,
            double encounterDurationSeconds)
            => damage > 0 && double.IsFinite(rate) && rate > 0
                ? damage / rate
                : damage > 0
                    ? encounterDurationSeconds
                    : 0;
    }
}
