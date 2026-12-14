using Advanced_Combat_Tracker;
using System.Globalization;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Incrementally aggregates per-combatant skill breakdowns (outgoing/incoming damage and healing,
/// overheal, crit/direct-hit stats) and bounded pre-death timelines for death recaps.
/// </summary>
internal sealed class EncounterDetailTracker
{
    private static readonly TimeSpan PreEncounterRawLineLifetime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DeathRecapWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DeathDeduplicationWindow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PendingEffectResultLifetime = TimeSpan.FromSeconds(4);
    private const int MaxBufferedRecapEventsPerPlayer = 32;
    private const int MaxSnapshotRecapEventsPerDeath = 20;
    private const int MaxTrackedDeathsPerEncounter = 128;

    private readonly object syncRoot = new();
    private readonly Func<string, string, bool>? includeCombatEvent;
    private readonly Func<uint, string?>? resolveStatusName;
    private readonly Dictionary<string, string> ownerIdsByActorId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActPlayerIdentity> trackedByActorId = new(StringComparer.OrdinalIgnoreCase);
    // The observed-player list is a snapshot replaced only when it changes, so the same
    // reference means there is nothing new to register (see UpdateTrackedIdentitiesUnsafe).
    private IReadOnlyList<ActPlayerIdentity>? lastRegisteredIdentities;
    private readonly Dictionary<string, ActPlayerIdentity> trackedByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BufferedRawLine> preEncounterRawLines = [];

    // Action summaries are tracked per pipeline so duty effective-damage totals match
    // EffectiveDamageLedger without double-counting, while open-world and fallback fights
    // still retain full per-skill detail.
    private readonly Dictionary<ActionBucketKey, ActionBucket> effectiveOutgoingDamage = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> swingOutgoingDamage = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> rawOutgoingHealing = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> swingOutgoingHealing = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> rawIncomingDamage = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> swingIncomingDamage = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> rawIncomingHealing = [];
    private readonly Dictionary<ActionBucketKey, ActionBucket> swingIncomingHealing = [];

    // Per-player bounded ring buffers for death recaps, keyed by canonical player DisplayName.
    private readonly Dictionary<string, List<MutableRecapEvent>> recapBuffersByPlayer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PendingRecapKey, MutableRecapEvent> pendingEffectResults = [];
    private readonly List<ActDeathEventSnapshot> recordedDeaths = [];

    private bool encounterActive;
    private bool observedRawHealing;
    private bool observedRawIncomingDamage;

    public EncounterDetailTracker(
        Func<string, string, bool>? includeCombatEvent = null,
        Func<uint, string?>? resolveStatusName = null)
    {
        this.includeCombatEvent = includeCombatEvent;
        this.resolveStatusName = resolveStatusName;
    }

    public void StartEncounter(IReadOnlyList<ActPlayerIdentity> identities)
    {
        ArgumentNullException.ThrowIfNull(identities);
        lock (syncRoot)
        {
            ClearEncounterDataUnsafe();
            // Start each fight from the players around now; otherwise every player seen
            // since the parser started (a city full of them) stays registered all session.
            trackedByActorId.Clear();
            trackedByName.Clear();
            lastRegisteredIdentities = null;
            UpdateTrackedIdentitiesUnsafe(identities);
            encounterActive = true;
            foreach (var buffered in preEncounterRawLines)
            {
                ObserveActiveRawLineUnsafe(
                    buffered.Timestamp,
                    buffered.RawLine.TrimEnd('\r', '\n').Split('|'));
            }
            preEncounterRawLines.Clear();
        }
    }

    public void FinishEncounter()
    {
        lock (syncRoot)
        {
            ClearEncounterDataUnsafe();
            preEncounterRawLines.Clear();
            encounterActive = false;
        }
    }

    public void Reset()
    {
        lock (syncRoot)
        {
            ClearEncounterDataUnsafe();
            preEncounterRawLines.Clear();
            ownerIdsByActorId.Clear();
            trackedByActorId.Clear();
            trackedByName.Clear();
            lastRegisteredIdentities = null;
            encounterActive = false;
        }
    }

    public void ObserveRawLine(
        DateTimeOffset timestamp,
        string rawLine,
        IReadOnlyList<ActPlayerIdentity> identities)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return;
        }

        var fields = rawLine.TrimEnd('\r', '\n').Split('|');
        // Every parsed line passes through here; only these types carry anything the details
        // use, and the rest must not pay for the lock and the identity refresh.
        if (fields.Length < 2 || fields[0] is not ("03" or "21" or "22" or "24" or "25" or "37"))
        {
            return;
        }

        lock (syncRoot)
        {
            UpdateTrackedIdentitiesUnsafe(identities);
            if (fields[0] == "03")
            {
                ObserveActorUnsafe(fields);
                return;
            }

            if (!encounterActive)
            {
                if (fields[0] is "21" or "22" or "24" or "25" or "37")
                {
                    preEncounterRawLines.RemoveAll(
                        item => timestamp - item.Timestamp > PreEncounterRawLineLifetime);
                    preEncounterRawLines.Add(new BufferedRawLine(timestamp, rawLine));
                }
                return;
            }

            ObserveActiveRawLineUnsafe(timestamp, fields);
        }
    }

    public void ObserveEffectiveDamage(EffectiveDamageEvent item, ActPlayerIdentity owner)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(owner);
        if (item.Amount <= 0)
        {
            return;
        }

        lock (syncRoot)
        {
            if (!encounterActive)
            {
                return;
            }

            RegisterTrackedIdentityUnsafe(owner);
            var actionName = NormalizeActionName(item.AbilityName, item.IsPeriodic ? "DoT" : "Attack");
            AddActionSampleUnsafe(
                effectiveOutgoingDamage,
                new ActionBucketKey(
                    owner.DisplayName,
                    ActActionSummaryKind.OutgoingDamage,
                    actionName,
                    string.Empty),
                item.Amount,
                overheal: 0,
                isDamage: true,
                item.Critical,
                item.DirectHit);
        }
    }

    public void ObserveCombatAction(
        MasterSwing swing,
        IReadOnlyList<ActPlayerIdentity> identities,
        ActPlayerIdentity? attackerIdentity,
        ActPlayerIdentity? victimIdentity)
    {
        ArgumentNullException.ThrowIfNull(swing);
        ArgumentNullException.ThrowIfNull(identities);

        lock (syncRoot)
        {
            if (!encounterActive)
            {
                return;
            }

            UpdateTrackedIdentitiesUnsafe(identities);
            if (attackerIdentity is not null)
            {
                RegisterTrackedIdentityUnsafe(attackerIdentity);
            }
            if (victimIdentity is not null)
            {
                RegisterTrackedIdentityUnsafe(victimIdentity);
            }

            var timestamp = swing.Time == default ? DateTimeOffset.UtcNow : new DateTimeOffset(swing.Time);
            if (swing.Damage == Dnum.Death)
            {
                if (victimIdentity is not null)
                {
                    RecordDeathUnsafe(
                        timestamp,
                        victimIdentity.DisplayName,
                        victimIdentity.DisplayName,
                        swing.Attacker,
                        NormalizeActionName(swing.AttackType, string.Empty));
                }
                return;
            }

            var amount = (long)swing.Damage;
            if (amount <= 0)
            {
                return;
            }

            var isDirectHit = swing.Tags.TryGetValue("DirectHit", out var directHit) &&
                              string.Equals(directHit?.ToString(), "True", StringComparison.OrdinalIgnoreCase);
            var actionName = NormalizeActionName(swing.AttackType, "Attack");
            var isLimitBreak = string.Equals(
                swing.Attacker,
                ChineseCombatChatContext.LimitBreakActorName,
                StringComparison.OrdinalIgnoreCase);

            if (RaidDpsEstimator.IsDamageSwing(swing))
            {
                if ((attackerIdentity is not null || isLimitBreak) && victimIdentity is null)
                {
                    var attackerKey = isLimitBreak
                        ? ChineseCombatChatContext.LimitBreakActorName
                        : attackerIdentity!.DisplayName;
                    AddActionSampleUnsafe(
                        swingOutgoingDamage,
                        new ActionBucketKey(
                            attackerKey,
                            ActActionSummaryKind.OutgoingDamage,
                            actionName,
                            string.Empty),
                        amount,
                        overheal: 0,
                        isDamage: true,
                        swing.Critical,
                        isDirectHit);
                }

                if (victimIdentity is not null && attackerIdentity is null && !isLimitBreak)
                {
                    var sourceName = string.IsNullOrWhiteSpace(swing.Attacker)
                        ? "Unknown"
                        : swing.Attacker.Trim();
                    AddActionSampleUnsafe(
                        swingIncomingDamage,
                        new ActionBucketKey(
                            victimIdentity.DisplayName,
                            ActActionSummaryKind.IncomingDamage,
                            actionName,
                            sourceName),
                        amount,
                        overheal: 0,
                        isDamage: true,
                        swing.Critical,
                        isDirectHit);

                    if (!observedRawIncomingDamage)
                    {
                        AddRecapEventUnsafe(
                            victimIdentity.DisplayName,
                            new MutableRecapEvent(
                                timestamp,
                                ActDeathRecapEventKind.Damage,
                                sourceName,
                                actionName,
                                amount,
                                overheal: 0,
                                swing.Critical,
                                isDirectHit,
                                targetHpAfter: null,
                                targetMaxHp: null,
                                sourceId: null));
                    }
                }
                return;
            }

            if (IsHealingSwing(swing))
            {
                var overheal = ResolveSwingOverheal(swing, amount);
                if (attackerIdentity is not null)
                {
                    AddActionSampleUnsafe(
                        swingOutgoingHealing,
                        new ActionBucketKey(
                            attackerIdentity.DisplayName,
                            ActActionSummaryKind.OutgoingHealing,
                            actionName,
                            string.Empty),
                        amount,
                        overheal,
                        isDamage: false,
                        swing.Critical,
                        isDirectHit: false);
                }

                if (victimIdentity is not null)
                {
                    var healerLabel = attackerIdentity?.DisplayName
                        ?? (string.IsNullOrWhiteSpace(swing.Attacker) ? "Unknown" : swing.Attacker.Trim());
                    AddActionSampleUnsafe(
                        swingIncomingHealing,
                        new ActionBucketKey(
                            victimIdentity.DisplayName,
                            ActActionSummaryKind.IncomingHealing,
                            actionName,
                            healerLabel),
                        amount,
                        overheal,
                        isDamage: false,
                        swing.Critical,
                        isDirectHit: false);

                    if (!observedRawHealing)
                    {
                        AddRecapEventUnsafe(
                            victimIdentity.DisplayName,
                            new MutableRecapEvent(
                                timestamp,
                                ActDeathRecapEventKind.Healing,
                                healerLabel,
                                actionName,
                                amount,
                                overheal,
                                swing.Critical,
                                isDirect: false,
                                targetHpAfter: null,
                                targetMaxHp: null,
                                sourceId: attackerIdentity?.DisplayName));
                    }
                }
            }
        }
    }

    public void ObserveFallbackDamage(
        string actorDisplayName,
        string actionName,
        long amount,
        bool isCritical,
        bool isDirectHit)
    {
        if (string.IsNullOrWhiteSpace(actorDisplayName) || amount <= 0)
        {
            return;
        }

        lock (syncRoot)
        {
            AddActionSampleUnsafe(
                swingOutgoingDamage,
                new ActionBucketKey(
                    actorDisplayName,
                    ActActionSummaryKind.OutgoingDamage,
                    NormalizeActionName(actionName, "Attack"),
                    string.Empty),
                amount,
                overheal: 0,
                isDamage: true,
                isCritical,
                isDirectHit);
        }
    }

    public void ObserveObservedDeath(DateTimeOffset timestamp, ActPlayerIdentity victim)
    {
        ArgumentNullException.ThrowIfNull(victim);
        lock (syncRoot)
        {
            if (!encounterActive)
            {
                return;
            }

            RegisterTrackedIdentityUnsafe(victim);
            RecordDeathUnsafe(
                timestamp,
                victim.DisplayName,
                victim.DisplayName,
                lastDamageSource: null,
                lastDamageAction: null);
        }
    }

    public EncounterDetailSnapshot BuildSnapshot(
        EncounterMode mode,
        IReadOnlySet<string>? allowedCombatantIds = null)
    {
        lock (syncRoot)
        {
            var outgoingDamageByPlayer = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var summaries = new List<ActActionSummarySnapshot>();

            // In duties, prefer committed effective-damage summaries (matching FFLogs/meter totals)
            // for every player who has them, and fall back to swing summaries for Limit Break or
            // combatants without EffectResult-confirmed events.
            var useEffectiveDamage = mode != EncounterMode.OpenWorld;
            if (useEffectiveDamage)
            {
                foreach (var (key, bucket) in effectiveOutgoingDamage)
                {
                    if (!IsAllowedCombatant(key.CombatantId, allowedCombatantIds))
                    {
                        continue;
                    }
                    outgoingDamageByPlayer.Add(key.CombatantId);
                    summaries.Add(bucket.ToSnapshot(key));
                }
            }

            foreach (var (key, bucket) in swingOutgoingDamage)
            {
                if (!IsAllowedCombatant(key.CombatantId, allowedCombatantIds))
                {
                    continue;
                }
                if (useEffectiveDamage && outgoingDamageByPlayer.Contains(key.CombatantId))
                {
                    continue;
                }
                summaries.Add(bucket.ToSnapshot(key));
            }

            var outgoingHealSource = observedRawHealing ? rawOutgoingHealing : swingOutgoingHealing;
            var incomingHealSource = observedRawHealing ? rawIncomingHealing : swingIncomingHealing;
            var incomingDamageSource = observedRawIncomingDamage ? rawIncomingDamage : swingIncomingDamage;

            var totalsByPlayer = new Dictionary<string, MutableCombatantDetailTotals>(StringComparer.OrdinalIgnoreCase);

            foreach (var (key, bucket) in outgoingHealSource)
            {
                if (!IsAllowedCombatant(key.CombatantId, allowedCombatantIds))
                {
                    continue;
                }
                summaries.Add(bucket.ToSnapshot(key));
                var totals = GetOrAddTotals(totalsByPlayer, key.CombatantId);
                totals.TotalOverheal += bucket.TotalOverheal;
                totals.HealHits += bucket.Uses;
                totals.CriticalHeals += bucket.Crits;
            }

            foreach (var (key, bucket) in incomingDamageSource)
            {
                if (!IsAllowedCombatant(key.CombatantId, allowedCombatantIds))
                {
                    continue;
                }
                summaries.Add(bucket.ToSnapshot(key));
                var totals = GetOrAddTotals(totalsByPlayer, key.CombatantId);
                totals.TotalDamageTaken += bucket.TotalDamage;
            }

            foreach (var (key, bucket) in incomingHealSource)
            {
                if (!IsAllowedCombatant(key.CombatantId, allowedCombatantIds))
                {
                    continue;
                }
                summaries.Add(bucket.ToSnapshot(key));
                var totals = GetOrAddTotals(totalsByPlayer, key.CombatantId);
                totals.TotalHealingTaken += bucket.TotalHealing;
            }

            var deaths = recordedDeaths
                .Where(death => IsAllowedCombatant(death.CombatantId, allowedCombatantIds))
                .OrderBy(static death => death.Timestamp)
                .ToArray();

            var readonlyTotals = totalsByPlayer.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.ToRecord(),
                StringComparer.OrdinalIgnoreCase);

            return new EncounterDetailSnapshot(
                readonlyTotals,
                summaries,
                deaths);
        }
    }

    private void ClearEncounterDataUnsafe()
    {
        effectiveOutgoingDamage.Clear();
        swingOutgoingDamage.Clear();
        rawOutgoingHealing.Clear();
        swingOutgoingHealing.Clear();
        rawIncomingDamage.Clear();
        swingIncomingDamage.Clear();
        rawIncomingHealing.Clear();
        swingIncomingHealing.Clear();
        recapBuffersByPlayer.Clear();
        pendingEffectResults.Clear();
        recordedDeaths.Clear();
        observedRawHealing = false;
        observedRawIncomingDamage = false;
    }

    private void ObserveActorUnsafe(IReadOnlyList<string> fields)
    {
        if (fields.Count < 7 || !IsActorId(fields[2]))
        {
            return;
        }

        var actorId = NormalizeActorId(fields[2]);
        if (IsActorId(fields[6]))
        {
            ownerIdsByActorId[actorId] = NormalizeActorId(fields[6]);
        }
        else
        {
            ownerIdsByActorId.Remove(actorId);
        }
    }

    private void ObserveActiveRawLineUnsafe(DateTimeOffset timestamp, IReadOnlyList<string> fields)
    {
        PrunePendingEffectResultsUnsafe(timestamp);
        switch (fields[0])
        {
            case "21":
            case "22":
                ObserveActionEffectUnsafe(timestamp, fields);
                break;
            case "24":
                ObservePeriodicEffectUnsafe(timestamp, fields);
                break;
            case "25":
                ObserveDeathLineUnsafe(timestamp, fields);
                break;
            case "37":
                ObserveEffectResultUnsafe(fields);
                break;
        }
    }

    private void ObserveActionEffectUnsafe(DateTimeOffset timestamp, IReadOnlyList<string> fields)
    {
        if (fields.Count < 26)
        {
            return;
        }

        var sourceId = NormalizeActorId(fields[2]);
        var sourceName = fields[3].Trim();
        var actionName = NormalizeActionName(fields[5], "Attack");
        var targetId = NormalizeActorId(fields[6]);
        var targetName = fields[7].Trim();
        var ownerId = fields.Count > 46 && IsActorId(fields[46])
            ? NormalizeActorId(fields[46])
            : ownerIdsByActorId.GetValueOrDefault(sourceId, string.Empty);

        var sourcePlayer = ResolveTrackedPlayerUnsafe(sourceId, ownerId, sourceName);
        var targetPlayer = ResolveTrackedPlayerUnsafe(targetId, string.Empty, targetName);
        if (sourcePlayer is null && targetPlayer is null)
        {
            return;
        }

        if (!IncludesEventUnsafe(sourceId, ownerId, targetId))
        {
            return;
        }

        var targetHp = ParseDecimalLong(fields[24]);
        var targetMaxHp = ParseDecimalLong(fields[25]);
        var packetId = fields.Count > 44 ? NormalizePacketId(fields[44]) : string.Empty;

        var runningHp = targetHp;
        for (var effectIndex = 8; effectIndex < 24; effectIndex += 2)
        {
            if (FfxivActionEffectDecoder.TryDecodeHealing(
                    fields[effectIndex],
                    fields[effectIndex + 1],
                    out var healAmount,
                    out var healCritical) && healAmount > 0)
            {
                var overheal = ComputeOverheal(healAmount, runningHp, targetMaxHp);
                if (runningHp.HasValue && targetMaxHp is > 0)
                {
                    runningHp = Math.Min(targetMaxHp.Value, runningHp.Value + healAmount);
                }

                if (sourcePlayer is not null)
                {
                    observedRawHealing = true;
                    AddActionSampleUnsafe(
                        rawOutgoingHealing,
                        new ActionBucketKey(
                            sourcePlayer.DisplayName,
                            ActActionSummaryKind.OutgoingHealing,
                            actionName,
                            string.Empty),
                        healAmount,
                        overheal,
                        isDamage: false,
                        healCritical,
                        isDirectHit: false);
                }

                if (targetPlayer is not null)
                {
                    observedRawHealing = true;
                    var healerLabel = sourcePlayer?.DisplayName
                        ?? (!string.IsNullOrWhiteSpace(sourceName) ? sourceName : "Unknown");
                    AddActionSampleUnsafe(
                        rawIncomingHealing,
                        new ActionBucketKey(
                            targetPlayer.DisplayName,
                            ActActionSummaryKind.IncomingHealing,
                            actionName,
                            healerLabel),
                        healAmount,
                        overheal,
                        isDamage: false,
                        healCritical,
                        isDirectHit: false);

                    var recap = new MutableRecapEvent(
                        timestamp,
                        ActDeathRecapEventKind.Healing,
                        healerLabel,
                        actionName,
                        healAmount,
                        overheal,
                        healCritical,
                        isDirect: false,
                        runningHp,
                        targetMaxHp,
                        sourcePlayer?.DisplayName);
                    AddRecapEventUnsafe(targetPlayer.DisplayName, recap);
                    RegisterPendingEffectResultUnsafe(packetId, targetId, recap);
                }
                continue;
            }

            if (targetPlayer is null)
            {
                continue;
            }

            if (FfxivActionEffectDecoder.TryDecodeDamage(
                    fields[effectIndex],
                    fields[effectIndex + 1],
                    out var damageAmount,
                    out var damageCritical,
                    out var damageDirectHit) && damageAmount > 0)
            {
                if (runningHp.HasValue)
                {
                    runningHp = Math.Max(0, runningHp.Value - damageAmount);
                }

                observedRawIncomingDamage = true;
                var attackerLabel = sourcePlayer?.DisplayName
                    ?? (!string.IsNullOrWhiteSpace(sourceName) ? sourceName : "Unknown");
                AddActionSampleUnsafe(
                    rawIncomingDamage,
                    new ActionBucketKey(
                        targetPlayer.DisplayName,
                        ActActionSummaryKind.IncomingDamage,
                        actionName,
                        attackerLabel),
                    damageAmount,
                    overheal: 0,
                    isDamage: true,
                    damageCritical,
                    damageDirectHit);

                var recap = new MutableRecapEvent(
                    timestamp,
                    ActDeathRecapEventKind.Damage,
                    attackerLabel,
                    actionName,
                    damageAmount,
                    overheal: 0,
                    damageCritical,
                    damageDirectHit,
                    runningHp,
                    targetMaxHp,
                    sourcePlayer?.DisplayName);
                AddRecapEventUnsafe(targetPlayer.DisplayName, recap);
                RegisterPendingEffectResultUnsafe(packetId, targetId, recap);
            }
        }
    }

    private void ObservePeriodicEffectUnsafe(DateTimeOffset timestamp, IReadOnlyList<string> fields)
    {
        if (fields.Count < 20 ||
            !long.TryParse(fields[6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var amount) ||
            amount <= 0)
        {
            return;
        }

        var targetId = NormalizeActorId(fields[2]);
        var targetName = fields[3].Trim();
        var effectKind = fields[4];
        var sourceId = NormalizeActorId(fields[17]);
        var sourceName = fields[18].Trim();
        var ownerId = ownerIdsByActorId.GetValueOrDefault(sourceId, string.Empty);

        var sourcePlayer = ResolveTrackedPlayerUnsafe(sourceId, ownerId, sourceName);
        var targetPlayer = ResolveTrackedPlayerUnsafe(targetId, string.Empty, targetName);
        if (sourcePlayer is null && targetPlayer is null)
        {
            return;
        }

        if (!IncludesEventUnsafe(sourceId, ownerId, targetId))
        {
            return;
        }

        var targetHp = ParseDecimalLong(fields[7]);
        var targetMaxHp = ParseDecimalLong(fields[8]);
        var statusName = ResolvePeriodicActionName(fields[5], effectKind);

        if (string.Equals(effectKind, "HoT", StringComparison.Ordinal))
        {
            var overheal = ComputeOverheal(amount, targetHp, targetMaxHp);
            var hpAfter = targetHp.HasValue && targetMaxHp is > 0
                ? Math.Min(targetMaxHp.Value, targetHp.Value + amount)
                : targetHp;

            if (sourcePlayer is not null)
            {
                observedRawHealing = true;
                AddActionSampleUnsafe(
                    rawOutgoingHealing,
                    new ActionBucketKey(
                        sourcePlayer.DisplayName,
                        ActActionSummaryKind.OutgoingHealing,
                        statusName,
                        string.Empty),
                    amount,
                    overheal,
                    isDamage: false,
                    isCritical: false,
                    isDirectHit: false);
            }

            if (targetPlayer is not null)
            {
                observedRawHealing = true;
                var healerLabel = sourcePlayer?.DisplayName
                    ?? (!string.IsNullOrWhiteSpace(sourceName) ? sourceName : "HoT");
                AddActionSampleUnsafe(
                    rawIncomingHealing,
                    new ActionBucketKey(
                        targetPlayer.DisplayName,
                        ActActionSummaryKind.IncomingHealing,
                        statusName,
                        healerLabel),
                    amount,
                    overheal,
                    isDamage: false,
                    isCritical: false,
                    isDirectHit: false);

                AddRecapEventUnsafe(
                    targetPlayer.DisplayName,
                    new MutableRecapEvent(
                        timestamp,
                        ActDeathRecapEventKind.Healing,
                        healerLabel,
                        statusName,
                        amount,
                        overheal,
                        isCritical: false,
                        isDirect: false,
                        hpAfter,
                        targetMaxHp,
                        sourcePlayer?.DisplayName));
            }
            return;
        }

        if (string.Equals(effectKind, "DoT", StringComparison.Ordinal) && targetPlayer is not null)
        {
            observedRawIncomingDamage = true;
            var attackerLabel = sourcePlayer?.DisplayName
                ?? (!string.IsNullOrWhiteSpace(sourceName) ? sourceName : "DoT");
            var hpAfter = targetHp.HasValue ? Math.Max(0, targetHp.Value - amount) : (long?)null;

            AddActionSampleUnsafe(
                rawIncomingDamage,
                new ActionBucketKey(
                    targetPlayer.DisplayName,
                    ActActionSummaryKind.IncomingDamage,
                    statusName,
                    attackerLabel),
                amount,
                overheal: 0,
                isDamage: true,
                isCritical: false,
                isDirectHit: false);

            AddRecapEventUnsafe(
                targetPlayer.DisplayName,
                new MutableRecapEvent(
                    timestamp,
                    ActDeathRecapEventKind.Damage,
                    attackerLabel,
                    statusName,
                    amount,
                    overheal: 0,
                    isCritical: false,
                    isDirect: false,
                    hpAfter,
                    targetMaxHp,
                    sourcePlayer?.DisplayName));
        }
    }

    private void ObserveEffectResultUnsafe(IReadOnlyList<string> fields)
    {
        if (fields.Count < 7 ||
            !long.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var resultHp))
        {
            return;
        }

        var targetId = NormalizeActorId(fields[2]);
        var packetId = NormalizePacketId(fields[4]);
        if (string.IsNullOrEmpty(targetId) || string.IsNullOrEmpty(packetId))
        {
            return;
        }

        var key = new PendingRecapKey(packetId, targetId);
        if (!pendingEffectResults.Remove(key, out var recap))
        {
            return;
        }

        recap.TargetHpAfter = resultHp;
        if (long.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxHp) && maxHp > 0)
        {
            recap.TargetMaxHp = maxHp;
        }
    }

    private void ObserveDeathLineUnsafe(DateTimeOffset timestamp, IReadOnlyList<string> fields)
    {
        if (fields.Count < 6)
        {
            return;
        }

        var victimId = NormalizeActorId(fields[2]);
        var victimName = fields[3].Trim();
        var killerName = fields[5].Trim();
        var victimPlayer = ResolveTrackedPlayerUnsafe(victimId, string.Empty, victimName);
        if (victimPlayer is null)
        {
            return;
        }

        RecordDeathUnsafe(
            timestamp,
            victimPlayer.DisplayName,
            victimPlayer.DisplayName,
            string.IsNullOrWhiteSpace(killerName) ? null : killerName,
            lastDamageAction: null);
    }

    private void RecordDeathUnsafe(
        DateTimeOffset timestamp,
        string combatantId,
        string combatantName,
        string? lastDamageSource,
        string? lastDamageAction)
    {
        if (recordedDeaths.Count >= MaxTrackedDeathsPerEncounter)
        {
            return;
        }

        // Deduplicate multiple death signals (line 25, MasterSwing Death, Dalamud HP=0) for the same death.
        for (var index = recordedDeaths.Count - 1; index >= 0; index--)
        {
            var existing = recordedDeaths[index];
            if (!string.Equals(existing.CombatantId, combatantId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (Math.Abs((timestamp - existing.Timestamp).TotalSeconds) <= DeathDeduplicationWindow.TotalSeconds)
            {
                // Enrich killer/action if the earlier signal lacked them.
                if ((string.IsNullOrWhiteSpace(existing.LastDamageSource) && !string.IsNullOrWhiteSpace(lastDamageSource)) ||
                    (string.IsNullOrWhiteSpace(existing.LastDamageAction) && !string.IsNullOrWhiteSpace(lastDamageAction)))
                {
                    recordedDeaths[index] = existing with
                    {
                        LastDamageSource = string.IsNullOrWhiteSpace(existing.LastDamageSource)
                            ? lastDamageSource
                            : existing.LastDamageSource,
                        LastDamageAction = string.IsNullOrWhiteSpace(existing.LastDamageAction)
                            ? lastDamageAction
                            : existing.LastDamageAction,
                    };
                }
                return;
            }
            break;
        }

        var recapSnapshots = Array.Empty<ActDeathRecapEventSnapshot>();
        if (recapBuffersByPlayer.TryGetValue(combatantId, out var buffer) && buffer.Count > 0)
        {
            var cutoff = timestamp - DeathRecapWindow;
            recapSnapshots = buffer
                .Where(item => item.Timestamp >= cutoff && item.Timestamp <= timestamp + TimeSpan.FromSeconds(1))
                .TakeLast(MaxSnapshotRecapEventsPerDeath)
                .Select(static item => item.ToSnapshot())
                .ToArray();
            buffer.Clear();
        }

        var lastDamage = recapSnapshots.LastOrDefault(static item => item.Kind == ActDeathRecapEventKind.Damage);
        var resolvedSource = !string.IsNullOrWhiteSpace(lastDamageSource)
            ? lastDamageSource
            : lastDamage?.SourceName;
        var resolvedAction = !string.IsNullOrWhiteSpace(lastDamageAction)
            ? lastDamageAction
            : lastDamage?.ActionName;
        var resolvedAmount = lastDamage?.Amount ?? 0;

        recordedDeaths.Add(new ActDeathEventSnapshot(
            timestamp,
            combatantId,
            combatantName,
            resolvedSource,
            resolvedAction,
            resolvedAmount,
            recapSnapshots));
    }

    private void AddRecapEventUnsafe(string playerDisplayName, MutableRecapEvent recap)
    {
        if (!recapBuffersByPlayer.TryGetValue(playerDisplayName, out var buffer))
        {
            buffer = new List<MutableRecapEvent>(MaxBufferedRecapEventsPerPlayer);
            recapBuffersByPlayer.Add(playerDisplayName, buffer);
        }

        buffer.Add(recap);
        var cutoff = recap.Timestamp - DeathRecapWindow - TimeSpan.FromSeconds(5);
        while (buffer.Count > MaxBufferedRecapEventsPerPlayer ||
               (buffer.Count > 0 && buffer[0].Timestamp < cutoff))
        {
            buffer.RemoveAt(0);
        }
    }

    private void RegisterPendingEffectResultUnsafe(
        string packetId,
        string targetId,
        MutableRecapEvent recap)
    {
        if (string.IsNullOrEmpty(packetId) || string.IsNullOrEmpty(targetId))
        {
            return;
        }

        pendingEffectResults[new PendingRecapKey(packetId, targetId)] = recap;
    }

    private void PrunePendingEffectResultsUnsafe(DateTimeOffset timestamp)
    {
        if (pendingEffectResults.Count <= 32)
        {
            return;
        }

        var cutoff = timestamp - PendingEffectResultLifetime;
        var expired = pendingEffectResults
            .Where(pair => pair.Value.Timestamp < cutoff)
            .Select(static pair => pair.Key)
            .ToArray();
        foreach (var key in expired)
        {
            pendingEffectResults.Remove(key);
        }
    }

    private void UpdateTrackedIdentitiesUnsafe(IReadOnlyList<ActPlayerIdentity> identities)
    {
        if (ReferenceEquals(identities, lastRegisteredIdentities))
        {
            return;
        }

        lastRegisteredIdentities = identities;
        foreach (var identity in identities)
        {
            RegisterTrackedIdentityUnsafe(identity);
        }
    }

    private void RegisterTrackedIdentityUnsafe(ActPlayerIdentity identity)
    {
        if (identity.EntityId != 0)
        {
            trackedByActorId[FormatActorId(identity.EntityId)] = identity;
        }
        if (!string.IsNullOrWhiteSpace(identity.Name))
        {
            trackedByName[identity.Name] = identity;
        }
        if (!string.IsNullOrWhiteSpace(identity.DisplayName))
        {
            trackedByName[identity.DisplayName] = identity;
        }
    }

    private ActPlayerIdentity? ResolveTrackedPlayerUnsafe(
        string actorId,
        string ownerId,
        string actorName)
    {
        if (!string.IsNullOrEmpty(ownerId) && trackedByActorId.TryGetValue(ownerId, out var owner))
        {
            return owner;
        }
        if (!string.IsNullOrEmpty(actorId) && trackedByActorId.TryGetValue(actorId, out var direct))
        {
            return direct;
        }
        if (!string.IsNullOrEmpty(actorId) &&
            ownerIdsByActorId.TryGetValue(actorId, out var mappedOwnerId) &&
            trackedByActorId.TryGetValue(mappedOwnerId, out var mappedOwner))
        {
            return mappedOwner;
        }
        if (!string.IsNullOrWhiteSpace(actorName) && trackedByName.TryGetValue(actorName, out var byName))
        {
            return byName;
        }
        return null;
    }

    private bool IncludesEventUnsafe(string sourceId, string ownerId, string targetId)
        => includeCombatEvent?.Invoke(
            string.IsNullOrWhiteSpace(ownerId) ? sourceId : ownerId,
            ownerIdsByActorId.GetValueOrDefault(targetId, targetId)) ?? true;

    private string ResolvePeriodicActionName(string statusHex, string fallbackKind)
    {
        if (uint.TryParse(statusHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var statusId) &&
            statusId != 0 &&
            resolveStatusName?.Invoke(statusId) is { Length: > 0 } resolved)
        {
            return resolved;
        }

        return fallbackKind;
    }

    private static void AddActionSampleUnsafe(
        Dictionary<ActionBucketKey, ActionBucket> target,
        ActionBucketKey key,
        long amount,
        long overheal,
        bool isDamage,
        bool isCritical,
        bool isDirectHit)
    {
        if (!target.TryGetValue(key, out var bucket))
        {
            bucket = new ActionBucket();
            target.Add(key, bucket);
        }

        bucket.Add(amount, overheal, isDamage, isCritical, isDirectHit);
    }

    private static MutableCombatantDetailTotals GetOrAddTotals(
        Dictionary<string, MutableCombatantDetailTotals> target,
        string combatantId)
    {
        if (!target.TryGetValue(combatantId, out var totals))
        {
            totals = new MutableCombatantDetailTotals();
            target.Add(combatantId, totals);
        }

        return totals;
    }

    private static bool IsAllowedCombatant(string combatantId, IReadOnlySet<string>? allowed)
        => allowed is null || allowed.Count == 0 || allowed.Contains(combatantId);

    private static long ComputeOverheal(long amount, long? currentHp, long? maxHp)
    {
        if (amount <= 0 || !currentHp.HasValue || !maxHp.HasValue || maxHp.Value <= 0)
        {
            return 0;
        }

        var missingHp = Math.Max(0, maxHp.Value - Math.Max(0, currentHp.Value));
        return Math.Max(0, amount - missingHp);
    }

    private static bool IsHealingSwing(MasterSwing swing)
        => CombatantData.HealingSwingTypes.Contains(swing.SwingType) || swing.SwingType == 4;

    private static long ResolveSwingOverheal(MasterSwing swing, long healAmount)
    {
        if (!swing.Tags.TryGetValue("Overheal", out var raw) || raw is null)
        {
            return 0;
        }

        var text = raw.ToString()?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        if (text.EndsWith('%') &&
            double.TryParse(text.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            return Math.Clamp((long)Math.Round(healAmount * pct / 100.0), 0, healAmount);
        }

        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
        {
            // FFXIV_ACT_Plugin can tag Overheal as an integer percentage (0..100) or raw amount.
            return parsed <= 100 && healAmount > 100
                ? Math.Clamp((long)Math.Round(healAmount * parsed / 100.0), 0, healAmount)
                : Math.Clamp(parsed, 0, healAmount);
        }

        return 0;
    }

    private static string NormalizeActionName(string? name, string fallback)
        => string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

    private static long? ParseDecimalLong(string value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static bool IsActorId(string value)
        => value.Length == 8 && uint.TryParse(
            value,
            NumberStyles.HexNumber,
            CultureInfo.InvariantCulture,
            out var actorId) && actorId != 0;

    private static string NormalizeActorId(string? value)
        => uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var actorId) && actorId != 0
            ? FormatActorId(actorId)
            : string.Empty;

    private static string NormalizePacketId(string value)
        => value.Trim().ToUpperInvariant();

    private static string FormatActorId(uint actorId)
        => actorId == 0 ? string.Empty : actorId.ToString("X8", CultureInfo.InvariantCulture);

    private readonly record struct PendingRecapKey(string PacketId, string TargetId);

    private sealed record BufferedRawLine(DateTimeOffset Timestamp, string RawLine);

    private readonly struct ActionBucketKey(
        string combatantId,
        ActActionSummaryKind kind,
        string actionName,
        string counterpartyName) : IEquatable<ActionBucketKey>
    {
        public string CombatantId { get; } = combatantId;
        public ActActionSummaryKind Kind { get; } = kind;
        public string ActionName { get; } = actionName;
        public string CounterpartyName { get; } = counterpartyName;

        public bool Equals(ActionBucketKey other)
            => Kind == other.Kind &&
               string.Equals(CombatantId, other.CombatantId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(ActionName, other.ActionName, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(CounterpartyName, other.CounterpartyName, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is ActionBucketKey other && Equals(other);

        public override int GetHashCode()
            => HashCode.Combine(
                (int)Kind,
                StringComparer.OrdinalIgnoreCase.GetHashCode(CombatantId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(ActionName),
                StringComparer.OrdinalIgnoreCase.GetHashCode(CounterpartyName));
    }

    private sealed class ActionBucket
    {
        public long TotalDamage { get; private set; }
        public long TotalHealing { get; private set; }
        public long TotalOverheal { get; private set; }
        public int Uses { get; private set; }
        public int Crits { get; private set; }
        public int DirectHits { get; private set; }
        public int CriticalDirectHits { get; private set; }
        public long MinAmount { get; private set; }
        public long MaxAmount { get; private set; }

        public void Add(
            long amount,
            long overheal,
            bool isDamage,
            bool isCritical,
            bool isDirectHit)
        {
            if (isDamage)
            {
                TotalDamage += amount;
            }
            else
            {
                TotalHealing += amount;
                TotalOverheal += Math.Clamp(overheal, 0, amount);
            }

            Uses++;
            if (isCritical) Crits++;
            if (isDirectHit) DirectHits++;
            if (isCritical && isDirectHit) CriticalDirectHits++;
            if (Uses == 1 || amount < MinAmount) MinAmount = amount;
            if (amount > MaxAmount) MaxAmount = amount;
        }

        public ActActionSummarySnapshot ToSnapshot(ActionBucketKey key)
            => new(
                key.CombatantId,
                key.ActionName,
                TotalDamage,
                TotalHealing,
                Uses,
                Crits,
                DirectHits,
                CriticalDirectHits,
                MinAmount,
                MaxAmount,
                TotalOverheal,
                key.Kind,
                key.CounterpartyName);
    }

    private sealed class MutableCombatantDetailTotals
    {
        public long TotalDamageTaken { get; set; }
        public long TotalHealingTaken { get; set; }
        public long TotalOverheal { get; set; }
        public int HealHits { get; set; }
        public int CriticalHeals { get; set; }

        public CombatantDetailTotals ToRecord()
            => new(TotalDamageTaken, TotalHealingTaken, TotalOverheal, HealHits, CriticalHeals);
    }

    private sealed class MutableRecapEvent(
        DateTimeOffset timestamp,
        ActDeathRecapEventKind kind,
        string sourceName,
        string actionName,
        long amount,
        long overheal,
        bool isCritical,
        bool isDirect,
        long? targetHpAfter,
        long? targetMaxHp,
        string? sourceId)
    {
        public DateTimeOffset Timestamp { get; } = timestamp;
        public ActDeathRecapEventKind Kind { get; } = kind;
        public string SourceName { get; } = sourceName;
        public string ActionName { get; } = actionName;
        public long Amount { get; } = amount;
        public long Overheal { get; } = overheal;
        public bool IsCritical { get; } = isCritical;
        public bool IsDirect { get; } = isDirect;
        public long? TargetHpAfter { get; set; } = targetHpAfter;
        public long? TargetMaxHp { get; set; } = targetMaxHp;
        public string? SourceId { get; } = sourceId;

        public ActDeathRecapEventSnapshot ToSnapshot()
            => new(
                Timestamp,
                Kind,
                SourceName,
                ActionName,
                Amount,
                Overheal,
                IsCritical,
                IsDirect,
                TargetHpAfter,
                TargetMaxHp,
                SourceId);
    }
}

internal readonly record struct CombatantDetailTotals(
    long TotalDamageTaken,
    long TotalHealingTaken,
    long TotalOverheal,
    int HealHits,
    int CriticalHeals);

internal sealed record EncounterDetailSnapshot(
    IReadOnlyDictionary<string, CombatantDetailTotals> TotalsByCombatant,
    IReadOnlyList<ActActionSummarySnapshot> ActionSummaries,
    IReadOnlyList<ActDeathEventSnapshot> DeathEvents);
