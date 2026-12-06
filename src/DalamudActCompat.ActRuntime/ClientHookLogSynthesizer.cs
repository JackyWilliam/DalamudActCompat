using System.Globalization;
using FFXIV_ACT_Plugin.Logfile;

namespace DalamudActCompat.ActRuntime;

internal readonly record struct ClientHookActorSnapshot(
    uint EntityId,
    string Name,
    uint? CurrentHp,
    uint? MaxHp,
    uint? CurrentMp,
    uint? MaxMp,
    float? PosX,
    float? PosY,
    float? PosZ,
    float? Heading,
    uint OwnerId = 0,
    string OwnerName = "")
{
    public static ClientHookActorSnapshot Empty(uint entityId)
        => new(entityId, string.Empty, null, null, null, null, null, null, null, null);
}

internal readonly record struct ClientHookActionEffectPayload(
    uint CasterEntityId,
    uint ActionId,
    ushort SpellId,
    byte ActionType,
    uint GlobalSequence,
    float AnimationLock,
    ushort RotationInt,
    uint[] TargetIds,
    ulong[] Effects);

internal readonly record struct ClientHookActorCastPayload(
    uint CasterEntityId,
    uint TargetEntityId,
    uint ActionId,
    ushort SpellId,
    float CastTime);

internal readonly record struct ClientHookActorControlPayload(
    uint EntityId,
    uint Category,
    uint Arg1,
    uint Arg2,
    uint Arg3,
    uint Arg4,
    uint Arg5,
    uint Arg6,
    uint TargetId);

internal readonly record struct ClientHookMapEffectPayload(
    uint EventId,
    ushort State,
    ushort TimelineIndex,
    byte Index);

internal readonly record struct ClientHookLogEntry(
    LogMessageType MessageType,
    DateTime Timestamp,
    string Payload,
    bool NotifyDataEvent = true);

/// <summary>
/// Tracks active status slots per entity to synthesize deduplicated ACT lines 26/30
/// matching FFXIV_ACT_Plugin's NetworkBuffManager semantics without contending on ScanMemory locks.
/// </summary>
internal sealed class ClientHookStatusTracker
{
    private const float InfiniteDuration = 9999f;
    private const double RefreshThresholdSeconds = 2.0;
    private const double PendingRefreshThresholdSeconds = 0.2;
    private const int MaxStatusSlots = 60;
    private const uint InvalidActorId = 0xE0000000u;

    private readonly Dictionary<uint, TrackedSlot[]> slotsByActor = [];
    private readonly object syncRoot = new();

    private struct TrackedSlot
    {
        public ushort StatusId;
        public ushort Param;
        public uint SourceId;
        public string SourceName;
        public string TargetName;
        public float Duration;
        public DateTime Timestamp;
        public bool RefreshPending;
    }

    public void RecordStatusSet(
        DateTime timestamp,
        uint targetId,
        int slotIndex,
        ushort statusId,
        ushort param,
        float duration,
        uint sourceId,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        Func<ushort, string> resolveStatusName,
        Func<ushort, bool> isIgnoredStatus,
        ILogFormat logFormat,
        List<ClientHookLogEntry> output)
    {
        if (targetId == 0 || targetId == InvalidActorId || slotIndex is < 0 or >= MaxStatusSlots)
        {
            return;
        }

        if (statusId == 0)
        {
            RecordStatusRemove(timestamp, targetId, slotIndex, resolveActor, resolveStatusName, logFormat, output);
            return;
        }

        if (isIgnoredStatus(statusId))
        {
            return;
        }

        var normalizedDuration = duration <= 0f || duration > InfiniteDuration || !float.IsFinite(duration)
            ? InfiniteDuration
            : duration;

        lock (syncRoot)
        {
            if (!slotsByActor.TryGetValue(targetId, out var slots))
            {
                slots = new TrackedSlot[MaxStatusSlots];
                slotsByActor[targetId] = slots;
            }

            ref var existing = ref slots[slotIndex];
            var shouldEmitAdd = false;

            if (existing.StatusId == 0)
            {
                shouldEmitAdd = true;
            }
            else if (existing.StatusId == statusId && existing.SourceId == InvalidActorId)
            {
                // ActorControl(22) populated this slot before SetStatus delivered the real source/duration.
                shouldEmitAdd = true;
            }
            else if (existing.StatusId == statusId && existing.SourceId == sourceId)
            {
                if (normalizedDuration != InfiniteDuration)
                {
                    var expectedEnd = existing.Timestamp.AddSeconds(existing.Duration);
                    var newEnd = timestamp.AddSeconds(normalizedDuration);
                    var delta = Math.Abs((newEnd - expectedEnd).TotalSeconds);
                    if (delta > RefreshThresholdSeconds)
                    {
                        shouldEmitAdd = true;
                    }
                    else if (existing.RefreshPending && delta > PendingRefreshThresholdSeconds)
                    {
                        shouldEmitAdd = true;
                        existing.RefreshPending = false;
                    }
                }

                if (existing.Param != param)
                {
                    shouldEmitAdd = true;
                }
            }
            else
            {
                EmitRemoveLocked(timestamp, targetId, ref existing, resolveActor, resolveStatusName, logFormat, output);
                shouldEmitAdd = true;
            }

            if (!shouldEmitAdd)
            {
                return;
            }

            var target = resolveActor(targetId);
            var source = resolveActor(sourceId);
            existing.StatusId = statusId;
            existing.Param = param;
            existing.SourceId = sourceId;
            existing.SourceName = source.Name;
            existing.TargetName = target.Name;
            existing.Duration = normalizedDuration;
            existing.Timestamp = timestamp;
            existing.RefreshPending = false;

            var payload = logFormat.FormatNetworkBuffMessage(
                statusId,
                resolveStatusName(statusId),
                normalizedDuration,
                sourceId,
                source.Name,
                targetId,
                target.Name,
                param,
                target.MaxHp,
                source.MaxHp);
            output.Add(new ClientHookLogEntry(LogMessageType.StatusAdd, timestamp, payload));
        }
    }

    public void RecordStatusUpdateMissingInfo(
        DateTime timestamp,
        uint targetId,
        int slotIndex,
        ushort statusId,
        ushort param,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        Func<ushort, string> resolveStatusName,
        Func<ushort, bool> isIgnoredStatus,
        ILogFormat logFormat,
        List<ClientHookLogEntry> output)
    {
        if (targetId == 0 || targetId == InvalidActorId || slotIndex is < 0 or >= MaxStatusSlots || statusId == 0 || isIgnoredStatus(statusId))
        {
            return;
        }

        lock (syncRoot)
        {
            if (!slotsByActor.TryGetValue(targetId, out var slots))
            {
                slots = new TrackedSlot[MaxStatusSlots];
                slotsByActor[targetId] = slots;
            }

            ref var existing = ref slots[slotIndex];
            var shouldEmit = existing.StatusId == 0 || existing.Param != param;
            if (!shouldEmit)
            {
                return;
            }

            var sourceId = existing.StatusId != 0 ? existing.SourceId : InvalidActorId;
            var target = resolveActor(targetId);
            var source = resolveActor(sourceId);
            if (existing.StatusId == 0)
            {
                existing.SourceId = sourceId;
                existing.SourceName = source.Name;
                existing.Duration = InfiniteDuration;
                existing.Timestamp = timestamp;
            }

            existing.StatusId = statusId;
            existing.Param = param;
            existing.TargetName = target.Name;

            var payload = logFormat.FormatNetworkBuffMessage(
                existing.StatusId,
                resolveStatusName(existing.StatusId),
                existing.Duration,
                existing.SourceId,
                existing.SourceName,
                targetId,
                target.Name,
                existing.Param,
                target.MaxHp,
                source.MaxHp);
            output.Add(new ClientHookLogEntry(LogMessageType.StatusAdd, timestamp, payload));
        }
    }

    public void RecordStatusRemove(
        DateTime timestamp,
        uint targetId,
        int slotIndex,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        Func<ushort, string> resolveStatusName,
        ILogFormat logFormat,
        List<ClientHookLogEntry> output)
    {
        if (targetId == 0 || targetId == InvalidActorId || slotIndex is < 0 or >= MaxStatusSlots)
        {
            return;
        }

        lock (syncRoot)
        {
            if (!slotsByActor.TryGetValue(targetId, out var slots))
            {
                return;
            }

            ref var existing = ref slots[slotIndex];
            if (existing.StatusId == 0)
            {
                return;
            }

            EmitRemoveLocked(timestamp, targetId, ref existing, resolveActor, resolveStatusName, logFormat, output);
            var hasRemaining = false;
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i].StatusId != 0)
                {
                    hasRemaining = true;
                    break;
                }
            }

            if (!hasRemaining)
            {
                slotsByActor.Remove(targetId);
            }
        }
    }

    public void MarkRefreshPending(uint targetId, ushort statusId)
    {
        if (targetId == 0 || statusId == 0)
        {
            return;
        }

        lock (syncRoot)
        {
            if (!slotsByActor.TryGetValue(targetId, out var slots))
            {
                return;
            }

            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i].StatusId == statusId)
                {
                    slots[i].RefreshPending = true;
                }
            }
        }
    }

    public void Reset()
    {
        lock (syncRoot)
        {
            slotsByActor.Clear();
        }
    }

    private static void EmitRemoveLocked(
        DateTime timestamp,
        uint targetId,
        ref TrackedSlot existing,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        Func<ushort, string> resolveStatusName,
        ILogFormat logFormat,
        List<ClientHookLogEntry> output)
    {
        var target = resolveActor(targetId);
        var source = resolveActor(existing.SourceId);
        var payload = logFormat.FormatNetworkBuffMessage(
            existing.StatusId,
            resolveStatusName(existing.StatusId),
            0f,
            existing.SourceId,
            string.IsNullOrEmpty(existing.SourceName) ? source.Name : existing.SourceName,
            targetId,
            string.IsNullOrEmpty(existing.TargetName) ? target.Name : existing.TargetName,
            existing.Param,
            target.MaxHp,
            source.MaxHp);
        existing = default;
        output.Add(new ClientHookLogEntry(LogMessageType.StatusRemove, timestamp, payload));
    }
}

/// <summary>
/// Tracks active target signs (Head Markers 1..17) to emit ACT line 29 Add/Change/Delete events.
/// </summary>
internal sealed class ClientHookSignTracker
{
    private const uint InvalidActorId = 0xE0000000u;
    private readonly Dictionary<byte, uint> targetBySign = [];
    private readonly object syncRoot = new();

    public void RecordSign(
        DateTime timestamp,
        uint sourceId,
        uint targetId,
        byte signId,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        ILogFormat logFormat,
        List<ClientHookLogEntry> output)
    {
        var normalizedSourceId = sourceId == InvalidActorId ? 0u : sourceId;
        var normalizedTargetId = targetId == InvalidActorId ? 0u : targetId;
        uint previousTargetId;

        lock (syncRoot)
        {
            targetBySign.TryGetValue(signId, out previousTargetId);
            if (normalizedTargetId == 0)
            {
                if (previousTargetId == 0)
                {
                    return;
                }

                targetBySign.Remove(signId);
            }
            else
            {
                targetBySign[signId] = normalizedTargetId;
            }
        }

        var source = resolveActor(normalizedSourceId);
        // Match FFXIV_ACT_Plugin NetworkMarkerManager.UpdateSign: emit Delete for any prior target,
        // then Add for the new target (never "Change").
        if (previousTargetId != 0)
        {
            var previousTarget = resolveActor(previousTargetId);
            var deletePayload = logFormat.FormatNetworkSignMessage(
                "Delete",
                signId,
                normalizedSourceId,
                source.Name,
                previousTargetId,
                previousTarget.Name);
            output.Add(new ClientHookLogEntry(LogMessageType.SignMarker, timestamp, deletePayload));
        }

        if (normalizedTargetId != 0)
        {
            var nextTarget = resolveActor(normalizedTargetId);
            var addPayload = logFormat.FormatNetworkSignMessage(
                "Add",
                signId,
                normalizedSourceId,
                source.Name,
                normalizedTargetId,
                nextTarget.Name);
            output.Add(new ClientHookLogEntry(LogMessageType.SignMarker, timestamp, addPayload));
        }
    }

    public void Reset()
    {
        lock (syncRoot)
        {
            targetBySign.Clear();
        }
    }
}

/// <summary>
/// Converts decoded client-hook event payloads into standard FFXIV_ACT_Plugin / OverlayPlugin log lines.
/// </summary>
internal sealed class ClientHookLogSynthesizer
{
    internal const uint InvalidActorId = 0xE0000000u;
    internal const byte ActionTypeItem = 2;
    internal const byte ActionTypeMountOrEvent = 13;
    internal const uint IronJawsActionId = 3560u;
    internal const ushort CausticBiteStatusId = 1200;
    internal const ushort StormBiteStatusId = 1201;
    internal const LogMessageType MapEffectMessageType = (LogMessageType)257;

    // Matches FFXIV_ACT_Plugin.Resource.StatusList._ignoreStatusList (FC actions and noisy system buffs).
    internal static readonly HashSet<ushort> DefaultIgnoredStatusIds =
    [
        353, 354, 355, 356, 357, 360, 361, 362, 363, 364,
        365, 366, 367, 368, 413, 414, 902, 2932,
    ];

    // ActorControl categories matching FFXIV_ACT_Plugin.Network.PacketHandlers.ActorControl*.
    internal const uint CategoryDeath = 6u;
    internal const uint CategoryCancelAbility = 15u;
    internal const uint CategoryUpdateEffect = 22u;
    internal const uint CategoryLegacyHotDot = 23u;
    internal const uint CategoryTargetIcon = 34u;
    internal const uint CategoryTether = 35u;
    internal const uint CategorySetTargetable = 54u;
    internal const uint CategoryDirectorUpdate = 109u;
    internal const uint CategorySetTargetSign = 502u;
    internal const uint CategoryLimitBreak = 505u;
    internal const uint CategoryHoT = 1540u;
    internal const uint CategoryDoT = 1541u;

    private readonly ILogFormat logFormat;
    private readonly Func<uint, ClientHookActorSnapshot> resolveActor;
    private readonly Func<uint, string> resolveActionName;
    private readonly Func<ushort, string> resolveStatusName;
    private readonly Func<ushort, bool> isIgnoredStatus;

    public ClientHookStatusTracker StatusTracker { get; } = new();

    public ClientHookSignTracker SignTracker { get; } = new();

    public ClientHookLogSynthesizer(
        ILogFormat logFormat,
        Func<uint, ClientHookActorSnapshot> resolveActor,
        Func<uint, string> resolveActionName,
        Func<ushort, string> resolveStatusName,
        Func<ushort, bool>? isIgnoredStatus = null)
    {
        this.logFormat = logFormat;
        this.resolveActor = resolveActor;
        this.resolveActionName = resolveActionName;
        this.resolveStatusName = resolveStatusName;
        this.isIgnoredStatus = isIgnoredStatus ?? DefaultIgnoredStatusIds.Contains;
    }

    public static uint ResolveSkillId(byte actionType, uint actionId, ushort spellId)
        => actionType switch
        {
            ActionTypeMountOrEvent => 218_103_808u + actionId,
            ActionTypeItem => 33_554_432u + actionId,
            _ => spellId != 0 ? spellId : actionId,
        };

    public void SynthesizeActionEffect(
        DateTime timestamp,
        in ClientHookActionEffectPayload payload,
        List<ClientHookLogEntry> output)
    {
        var caster = resolveActor(payload.CasterEntityId);
        var skillId = ResolveSkillId(payload.ActionType, payload.ActionId, payload.SpellId);
        var skillName = resolveActionName(skillId);
        var targetCount = Math.Min(payload.TargetIds.Length, 32);

        if (targetCount == 0)
        {
            var line = logFormat.FormatNetworkAbilityMessage(
                payload.CasterEntityId,
                caster.Name,
                skillId,
                skillName,
                InvalidActorId,
                string.Empty,
                caster.CurrentHp,
                caster.MaxHp,
                caster.CurrentMp,
                caster.MaxMp,
                caster.PosX,
                caster.PosY,
                caster.PosZ,
                caster.Heading,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                0uL,
                0uL,
                0uL,
                0uL,
                0uL,
                0uL,
                0uL,
                0uL,
                payload.GlobalSequence,
                0,
                0,
                caster.OwnerId,
                caster.OwnerName,
                payload.ActionType,
                payload.ActionId,
                payload.SpellId,
                payload.AnimationLock,
                payload.RotationInt);
            output.Add(new ClientHookLogEntry(LogMessageType.ActionEffect, timestamp, line));
            return;
        }

        byte validTargets = 0;
        for (var i = 0; i < targetCount; i++)
        {
            if (payload.TargetIds[i] != 0)
            {
                validTargets++;
            }
        }

        if (validTargets == 0)
        {
            return;
        }

        var messageType = validTargets <= 1 ? LogMessageType.ActionEffect : LogMessageType.AOEActionEffect;
        var effects = payload.Effects;

        for (byte index = 0; index < targetCount; index++)
        {
            var targetId = payload.TargetIds[index];
            if (targetId == 0)
            {
                continue;
            }

            var target = resolveActor(targetId);
            var effectBase = index * 8;
            var e0 = effectBase + 0 < effects.Length ? effects[effectBase + 0] : 0uL;
            var e1 = effectBase + 1 < effects.Length ? effects[effectBase + 1] : 0uL;
            var e2 = effectBase + 2 < effects.Length ? effects[effectBase + 2] : 0uL;
            var e3 = effectBase + 3 < effects.Length ? effects[effectBase + 3] : 0uL;
            var e4 = effectBase + 4 < effects.Length ? effects[effectBase + 4] : 0uL;
            var e5 = effectBase + 5 < effects.Length ? effects[effectBase + 5] : 0uL;
            var e6 = effectBase + 6 < effects.Length ? effects[effectBase + 6] : 0uL;
            var e7 = effectBase + 7 < effects.Length ? effects[effectBase + 7] : 0uL;

            var line = logFormat.FormatNetworkAbilityMessage(
                payload.CasterEntityId,
                caster.Name,
                skillId,
                skillName,
                targetId,
                target.Name,
                caster.CurrentHp,
                caster.MaxHp,
                caster.CurrentMp,
                caster.MaxMp,
                caster.PosX,
                caster.PosY,
                caster.PosZ,
                caster.Heading,
                target.CurrentHp,
                target.MaxHp,
                target.CurrentMp,
                target.MaxMp,
                target.PosX,
                target.PosY,
                target.PosZ,
                target.Heading,
                e0,
                e1,
                e2,
                e3,
                e4,
                e5,
                e6,
                e7,
                payload.GlobalSequence,
                index,
                validTargets,
                caster.OwnerId,
                caster.OwnerName,
                payload.ActionType,
                payload.ActionId,
                payload.SpellId,
                payload.AnimationLock,
                payload.RotationInt);
            output.Add(new ClientHookLogEntry(messageType, timestamp, line));

            if (skillId == IronJawsActionId)
            {
                StatusTracker.MarkRefreshPending(targetId, CausticBiteStatusId);
                StatusTracker.MarkRefreshPending(targetId, StormBiteStatusId);
            }
        }
    }

    public void SynthesizeActorCast(
        DateTime timestamp,
        in ClientHookActorCastPayload payload,
        List<ClientHookLogEntry> output)
    {
        // ActorCastPacket.SpellId (offset 0) maps to Machina Server_ActorCast.ActionID;
        // ActorCastPacket.ActionId (offset 4) is SheetID and must only be a fallback.
        var skillId = payload.SpellId != 0 ? (uint)payload.SpellId : payload.ActionId;
        var caster = resolveActor(payload.CasterEntityId);
        var target = resolveActor(payload.TargetEntityId);
        var line = logFormat.FormatNetworkCastMessage(
            payload.CasterEntityId,
            caster.Name,
            payload.TargetEntityId,
            target.Name,
            skillId,
            resolveActionName(skillId),
            payload.CastTime,
            caster.PosX,
            caster.PosY,
            caster.PosZ,
            caster.Heading);
        output.Add(new ClientHookLogEntry(LogMessageType.StartsCasting, timestamp, line));
    }

    public void SynthesizeActorControl(
        DateTime timestamp,
        in ClientHookActorControlPayload payload,
        List<ClientHookLogEntry> output)
    {
        switch (payload.Category)
        {
            case CategoryDoT:
            case CategoryHoT:
                SynthesizePeriodicTick(
                    timestamp,
                    payload.EntityId,
                    isHeal: payload.Category == CategoryHoT,
                    buffId: payload.Arg1,
                    amount: payload.Arg2,
                    sourceId: payload.Arg3,
                    damageType: payload.Arg4,
                    output);
                break;

            case CategoryLegacyHotDot:
                if (payload.Arg2 is 3u or 4u)
                {
                    SynthesizePeriodicTick(
                        timestamp,
                        payload.EntityId,
                        isHeal: payload.Arg2 == 4u,
                        buffId: payload.Arg1,
                        amount: payload.Arg3,
                        sourceId: payload.Arg4,
                        damageType: 0u,
                        output);
                }
                break;

            case CategoryCancelAbility:
            {
                var actor = resolveActor(payload.EntityId);
                var line = logFormat.FormatNetworkCancelMessage(
                    payload.EntityId,
                    actor.Name,
                    payload.Arg3,
                    resolveActionName(payload.Arg3),
                    cancelled: payload.Arg4 == 0,
                    interrupted: payload.Arg4 == 1);
                output.Add(new ClientHookLogEntry(LogMessageType.CancelAction, timestamp, line));
                break;
            }

            case CategoryDeath:
            {
                var victim = resolveActor(payload.EntityId);
                var killer = resolveActor(payload.Arg1);
                var line = logFormat.FormatNetworkDeathMessage(
                    payload.EntityId,
                    victim.Name,
                    payload.Arg1,
                    killer.Name);
                output.Add(new ClientHookLogEntry(LogMessageType.Death, timestamp, line));
                break;
            }

            case CategoryTargetIcon:
            {
                var target = resolveActor(payload.EntityId);
                var line = logFormat.FormatNetworkTargetIconMessage(
                    payload.EntityId,
                    target.Name,
                    0u,
                    0u,
                    payload.Arg1,
                    payload.Arg2,
                    payload.Arg3,
                    payload.Arg4);
                output.Add(new ClientHookLogEntry(LogMessageType.TargetIcon, timestamp, line));
                break;
            }

            case CategoryTether:
            {
                var actor = resolveActor(payload.EntityId);
                var partner = resolveActor(payload.Arg3);
                var line = logFormat.FormatNetworkTetherMessage(
                    payload.EntityId,
                    actor.Name,
                    payload.Arg3,
                    partner.Name,
                    0u,
                    payload.Arg1,
                    payload.Arg2,
                    payload.Arg3,
                    payload.Arg4,
                    0u);
                output.Add(new ClientHookLogEntry(LogMessageType.Tether, timestamp, line));
                break;
            }

            case CategorySetTargetable:
            {
                var actor = resolveActor(payload.EntityId);
                var line = logFormat.FormatNetworkTargettableMessage(
                    payload.EntityId,
                    actor.Name,
                    payload.EntityId,
                    actor.Name,
                    (byte)(payload.Arg1 & 0xFF));
                output.Add(new ClientHookLogEntry(LogMessageType.NameToggle, timestamp, line));
                break;
            }

            case CategoryDirectorUpdate:
            {
                if ((payload.Arg2 & 0xFFFF) != 0 && (payload.Arg2 & 0xFF000000u) != 0)
                {
                    var line = logFormat.FormatUIntArray(
                        payload.Arg1,
                        payload.Arg2,
                        payload.Arg3,
                        payload.Arg4,
                        payload.Arg5,
                        payload.Arg6);
                    output.Add(new ClientHookLogEntry(LogMessageType.Director, timestamp, line));
                }
                break;
            }

            case CategoryLimitBreak:
            {
                var line = logFormat.FormatNetworkLimitBreakfMessage(
                    (byte)(payload.Arg1 & 0xFF),
                    payload.Arg2 & 0xFFFF);
                output.Add(new ClientHookLogEntry(LogMessageType.LimitBreak, timestamp, line));
                break;
            }

            case CategorySetTargetSign:
            {
                SignTracker.RecordSign(
                    timestamp,
                    sourceId: payload.Arg2,
                    targetId: payload.TargetId,
                    signId: (byte)(payload.Arg1 & 0xFF),
                    resolveActor,
                    logFormat,
                    output);
                break;
            }

            case CategoryUpdateEffect:
            {
                StatusTracker.RecordStatusUpdateMissingInfo(
                    timestamp,
                    payload.EntityId,
                    slotIndex: (byte)payload.Arg1,
                    statusId: (ushort)(payload.Arg2 & 0xFFFF),
                    param: (ushort)(payload.Arg3 & 0xFFFF),
                    resolveActor,
                    resolveStatusName,
                    isIgnoredStatus,
                    logFormat,
                    output);
                break;
            }
        }
    }

    public void SynthesizeStatusSet(
        DateTime timestamp,
        uint targetId,
        int slotIndex,
        ushort statusId,
        ushort param,
        float remainingSeconds,
        uint sourceId,
        List<ClientHookLogEntry> output)
        => StatusTracker.RecordStatusSet(
            timestamp,
            targetId,
            slotIndex,
            statusId,
            param,
            remainingSeconds,
            sourceId,
            resolveActor,
            resolveStatusName,
            isIgnoredStatus,
            logFormat,
            output);

    public void SynthesizeStatusRemove(
        DateTime timestamp,
        uint targetId,
        int slotIndex,
        List<ClientHookLogEntry> output)
        => StatusTracker.RecordStatusRemove(
            timestamp,
            targetId,
            slotIndex,
            resolveActor,
            resolveStatusName,
            logFormat,
            output);

    public static ClientHookLogEntry SynthesizeMapEffect(
        DateTime timestamp,
        in ClientHookMapEffectPayload payload)
    {
        var instanceId = payload.EventId == 0
            ? string.Empty
            : payload.EventId.ToString("X8", CultureInfo.InvariantCulture);
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{instanceId}|{payload.TimelineIndex:X4}{payload.State:X4}|{payload.Index:X2}||");
        return new ClientHookLogEntry(MapEffectMessageType, timestamp, line, NotifyDataEvent: false);
    }

    public void ResetZoneState()
    {
        StatusTracker.Reset();
        SignTracker.Reset();
    }

    private void SynthesizePeriodicTick(
        DateTime timestamp,
        uint targetId,
        bool isHeal,
        uint buffId,
        uint amount,
        uint sourceId,
        uint damageType,
        List<ClientHookLogEntry> output)
    {
        var target = resolveActor(targetId);
        var hasSource = sourceId != 0 && sourceId != InvalidActorId;
        var source = hasSource ? resolveActor(sourceId) : ClientHookActorSnapshot.Empty(sourceId);
        var line = logFormat.FormatNetworkDoTMessage(
            targetId,
            target.Name,
            isHeal,
            buffId,
            amount,
            target.CurrentHp,
            target.MaxHp,
            target.CurrentMp,
            target.MaxMp,
            target.PosX,
            target.PosY,
            target.PosZ,
            target.Heading,
            sourceId,
            source.Name,
            damageType,
            hasSource ? source.CurrentHp : null,
            hasSource ? source.MaxHp : null,
            hasSource ? source.CurrentMp : null,
            hasSource ? source.MaxMp : null,
            hasSource ? source.PosX : null,
            hasSource ? source.PosY : null,
            hasSource ? source.PosZ : null,
            hasSource ? source.Heading : null);
        output.Add(new ClientHookLogEntry(LogMessageType.DoTHoT, timestamp, line));
    }
}
