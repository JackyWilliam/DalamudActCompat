using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DalamudActCompat.Protocol;
using FFXIV_ACT_Plugin.Logfile;
using FFXIV_ACT_Plugin.Memory;
using FFXIV_ACT_Plugin.Resource;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using ClientPacketDispatcher = FFXIVClientStructs.FFXIV.Client.Network.PacketDispatcher;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Opcode-free Day-0 client hook parser layer.
/// Hooks already-decrypted game handlers via FFXIVClientStructs addresses and synthesizes
/// standard FFXIV_ACT_Plugin / OverlayPlugin log lines directly into ILogOutput.
/// </summary>
internal sealed unsafe class ClientHookParserManager : IDisposable
{
    private const long ErrorLogIntervalMs = 5_000;

    private readonly IPluginLog log;
    private readonly ILogOutput logOutput;
    private readonly DataEvent? dataEvent;
    private readonly ICombatantManager? combatantManager;
    private readonly IActionList? actionList;
    private readonly IStatusList? statusList;
    private readonly IReadOnlyDictionary<uint, string> luminaActionNames;
    private readonly IReadOnlyDictionary<ushort, string> luminaStatusNames;
    private readonly ClientHookLogSynthesizer synthesizer;

    private readonly Hook<ActionEffectHandler.Delegates.Receive>? actionEffectHook;
    private readonly Hook<ClientPacketDispatcher.Delegates.HandleActorCastPacket>? actorCastHook;
    private readonly Hook<ClientPacketDispatcher.Delegates.HandleActorControlPacket>? actorControlHook;
    private readonly Hook<ClientPacketDispatcher.Delegates.HandleMapEffectPacket>? mapEffectHook;
    private readonly Hook<StatusManager.Delegates.SetStatus>? statusSetHook;
    private readonly Hook<StatusManager.Delegates.RemoveStatus>? statusRemoveHook;

    private readonly string backendName;
    private readonly string gameVersion;
    private readonly bool opcodeProfileVerified;
    private readonly List<string> activeHooks = [];
    private readonly List<string> unavailableHooks = [];
    private readonly ThreadLocal<List<ClientHookLogEntry>> scratchEntries = new(() => new List<ClientHookLogEntry>(8));

    private long synthesizedLineCount;
    private long lastErrorLogTicks;
    private long lastMarkerLocalDateTicks;
    private volatile bool disposed;

    public IReadOnlyList<string> ActiveHooks => activeHooks;

    public IReadOnlyList<string> UnavailableHooks => unavailableHooks;

    public long SynthesizedLineCount => Interlocked.Read(ref synthesizedLineCount);

    public ClientHookParserManager(
        FFXIV_ACT_Plugin.FFXIV_ACT_Plugin ffxivActPlugin,
        IDataManager dataManager,
        IGameInteropProvider hooks,
        IPluginLog log,
        string backendName = "ClientHook",
        string gameVersion = "",
        bool opcodeProfileVerified = false)
    {
        this.log = log;
        this.backendName = backendName;
        this.gameVersion = gameVersion;
        this.opcodeProfileVerified = opcodeProfileVerified;

        var dataCollection = ffxivActPlugin._dataCollection
            ?? throw new InvalidOperationException("FFXIV_ACT_Plugin data collection is not initialized.");
        logOutput = dataCollection._logOutput
            ?? throw new InvalidOperationException("FFXIV_ACT_Plugin log output is not initialized.");
        var logFormat = dataCollection._logFormat
            ?? throw new InvalidOperationException("FFXIV_ACT_Plugin log format is not initialized.");

        dataEvent = ResolveOptionalService<DataEvent>(ffxivActPlugin);
        combatantManager = ResolveOptionalService<ICombatantManager>(ffxivActPlugin);
        actionList = ResolveOptionalService<IActionList>(ffxivActPlugin);
        statusList = ResolveOptionalService<IStatusList>(ffxivActPlugin);

        luminaActionNames = LoadLuminaActionNames(dataManager, log);
        luminaStatusNames = LoadLuminaStatusNames(dataManager, log);

        synthesizer = new ClientHookLogSynthesizer(
            logFormat,
            ResolveActorSnapshot,
            ResolveActionName,
            ResolveStatusName,
            IsIgnoredStatus);

        actionEffectHook = TryCreateHook<ActionEffectHandler.Delegates.Receive>(
            "ActionEffect",
            ActionEffectHandler.Addresses.Receive.Value,
            OnActionEffectReceive,
            hooks);
        actorCastHook = TryCreateHook<ClientPacketDispatcher.Delegates.HandleActorCastPacket>(
            "ActorCast",
            ClientPacketDispatcher.Addresses.HandleActorCastPacket.Value,
            OnActorCast,
            hooks);
        actorControlHook = TryCreateHook<ClientPacketDispatcher.Delegates.HandleActorControlPacket>(
            "ActorControl",
            ClientPacketDispatcher.Addresses.HandleActorControlPacket.Value,
            OnActorControl,
            hooks);
        mapEffectHook = TryCreateHook<ClientPacketDispatcher.Delegates.HandleMapEffectPacket>(
            "MapEffect",
            ClientPacketDispatcher.Addresses.HandleMapEffectPacket.Value,
            OnMapEffect,
            hooks);
        statusSetHook = TryCreateHook<StatusManager.Delegates.SetStatus>(
            "StatusSet",
            StatusManager.Addresses.SetStatus.Value,
            OnStatusSet,
            hooks);
        statusRemoveHook = TryCreateHook<StatusManager.Delegates.RemoveStatus>(
            "StatusRemove",
            StatusManager.Addresses.RemoveStatus.Value,
            OnStatusRemove,
            hooks);

        if (activeHooks.Count == 0)
        {
            Dispose();
            throw new InvalidOperationException(
                "None of the Day-0 client hooks could be resolved in the current FFXIVClientStructs table.");
        }

        try
        {
            EnableAll();
            WriteNonOpcodeCaptureMarker(TruncateToMilliseconds(DateTime.Now));
        }
        catch
        {
            Dispose();
            throw;
        }
        log.Information(
            $"[Day0ClientHook] Enabled {activeHooks.Count}/{activeHooks.Count + unavailableHooks.Count} hooks " +
            $"(active: {string.Join(", ", activeHooks)}" +
            $"{(unavailableHooks.Count > 0 ? $"; unavailable: {string.Join(", ", unavailableHooks)}" : string.Empty)}).");
    }

    public void ResetZoneState()
    {
        synthesizer.ResetZoneState();
        WriteNonOpcodeCaptureMarker(TruncateToMilliseconds(DateTime.Now));
    }

    private void WriteNonOpcodeCaptureMarker(DateTime timestamp)
    {
        try
        {
            var marker = FflogsCaptureGuard.FormatLogMarkerMessage(
                backendName,
                gameVersion,
                opcodeProfileVerified);
            logOutput.WriteLine(LogMessageType.Debug, TruncateToMilliseconds(timestamp), marker);
            Volatile.Write(ref lastMarkerLocalDateTicks, timestamp.Date.Ticks);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[Day0ClientHook] Failed to write non-opcode capture marker to log output.");
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        DisposeHook(actionEffectHook);
        DisposeHook(actorCastHook);
        DisposeHook(actorControlHook);
        DisposeHook(mapEffectHook);
        DisposeHook(statusSetHook);
        DisposeHook(statusRemoveHook);
        scratchEntries.Dispose();
    }

    private Hook<TDelegate>? TryCreateHook<TDelegate>(
        string hookName,
        nint address,
        TDelegate detour,
        IGameInteropProvider hooks)
        where TDelegate : Delegate
    {
        if (address == nint.Zero)
        {
            unavailableHooks.Add(hookName);
            log.Warning($"[Day0ClientHook] Hook '{hookName}' address resolved to zero; skipping.");
            return null;
        }

        try
        {
            // Compile the detour before installing it. A FFXIVClientStructs field or delegate
            // that changed on patch day then fails here and the hook is skipped, instead of
            // throwing a MissingFieldException on the game thread when the game first calls it.
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(detour.Method.MethodHandle);
            var hook = hooks.HookFromAddress(address, detour);
            activeHooks.Add(hookName);
            return hook;
        }
        catch (Exception ex)
        {
            unavailableHooks.Add(hookName);
            log.Warning(ex, $"[Day0ClientHook] Failed to create hook '{hookName}' at 0x{address:X}.");
            return null;
        }
    }

    private void EnableAll()
    {
        actionEffectHook?.Enable();
        actorCastHook?.Enable();
        actorControlHook?.Enable();
        mapEffectHook?.Enable();
        statusSetHook?.Enable();
        statusRemoveHook?.Enable();
    }

    private static void DisposeHook<TDelegate>(Hook<TDelegate>? hook) where TDelegate : Delegate
    {
        if (hook is null)
        {
            return;
        }

        try
        {
            hook.Disable();
        }
        catch
        {
            // Ignore shutdown disable faults so remaining hooks still release cleanly.
        }

        try
        {
            hook.Dispose();
        }
        catch
        {
            // Ignore shutdown dispose faults.
        }
    }

    private void OnActionEffectReceive(
        uint casterEntityId,
        Character* casterPtr,
        Vector3* targetPos,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds)
    {
        try
        {
            if (!disposed && header != null)
            {
                var targetCount = targetEntityIds != null
                    ? Math.Min((int)header->NumTargets, 32)
                    : 0;
                var targetIds = targetCount > 0
                    ? new uint[targetCount]
                    : Array.Empty<uint>();
                var rawEffects = targetCount > 0 && effects != null
                    ? new ulong[targetCount * 8]
                    : Array.Empty<ulong>();

                for (var i = 0; i < targetCount; i++)
                {
                    targetIds[i] = targetEntityIds![i].ObjectId;
                    if (effects != null)
                    {
                        var effectPtr = (ulong*)&effects[i];
                        var destBase = i * 8;
                        for (var slot = 0; slot < 8; slot++)
                        {
                            rawEffects[destBase + slot] = effectPtr[slot];
                        }
                    }
                }

                var payload = new ClientHookActionEffectPayload(
                    casterEntityId,
                    header->ActionId,
                    header->SpellId,
                    header->ActionType,
                    header->GlobalSequence,
                    header->AnimationLock,
                    header->RotationInt,
                    targetIds,
                    rawEffects);

                var entries = GetScratchBuffer();
                synthesizer.SynthesizeActionEffect(GetCurrentTimestamp(), in payload, entries);
                EmitEntries(entries);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("ActionEffect", ex);
        }
        finally
        {
            actionEffectHook!.OriginalDisposeSafe(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);
        }
    }

    private void OnActorCast(uint entityId, ActorCastPacket* packet)
    {
        try
        {
            if (!disposed && packet != null)
            {
                var payload = new ClientHookActorCastPayload(
                    entityId,
                    packet->TargetEntityId,
                    packet->ActionId,
                    packet->SpellId,
                    packet->CastTime);

                var entries = GetScratchBuffer();
                synthesizer.SynthesizeActorCast(GetCurrentTimestamp(), in payload, entries);
                EmitEntries(entries);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("ActorCast", ex);
        }
        finally
        {
            actorCastHook!.OriginalDisposeSafe(entityId, packet);
        }
    }

    private void OnActorControl(
        uint entityId,
        uint category,
        uint arg1,
        uint arg2,
        uint arg3,
        uint arg4,
        uint arg5,
        uint arg6,
        uint arg7,
        uint arg8,
        GameObjectId targetId,
        bool isRecorded)
    {
        try
        {
            if (!disposed)
            {
                var payload = new ClientHookActorControlPayload(
                    entityId,
                    category,
                    arg1,
                    arg2,
                    arg3,
                    arg4,
                    arg5,
                    arg6,
                    targetId.ObjectId);

                var entries = GetScratchBuffer();
                synthesizer.SynthesizeActorControl(GetCurrentTimestamp(), in payload, entries);
                EmitEntries(entries);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("ActorControl", ex);
        }
        finally
        {
            actorControlHook!.OriginalDisposeSafe(
                entityId,
                category,
                arg1,
                arg2,
                arg3,
                arg4,
                arg5,
                arg6,
                arg7,
                arg8,
                targetId,
                isRecorded);
        }
    }

    private void OnMapEffect(MapEffectPacket* packet)
    {
        try
        {
            if (!disposed && packet != null)
            {
                var payload = new ClientHookMapEffectPayload(
                    packet->EventId,
                    packet->State,
                    packet->TimelineIndex,
                    packet->Index);
                var entry = ClientHookLogSynthesizer.SynthesizeMapEffect(GetCurrentTimestamp(), in payload);
                EmitEntry(in entry);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("MapEffect", ex);
        }
        finally
        {
            mapEffectHook!.OriginalDisposeSafe(packet);
        }
    }

    private bool OnStatusSet(
        StatusManager* thisPtr,
        int statusIndex,
        ushort statusId,
        float remaining,
        ushort param,
        GameObjectId sourceObject,
        bool refreshFlags)
    {
        var result = statusSetHook!.OriginalDisposeSafe(
            thisPtr,
            statusIndex,
            statusId,
            remaining,
            param,
            sourceObject,
            refreshFlags);

        try
        {
            if (!disposed && thisPtr != null && thisPtr->Owner != null)
            {
                var targetId = thisPtr->Owner->EntityId;
                var sourceId = sourceObject.ObjectId;
                var entries = GetScratchBuffer();
                synthesizer.SynthesizeStatusSet(
                    GetCurrentTimestamp(),
                    targetId,
                    statusIndex,
                    statusId,
                    param,
                    remaining,
                    sourceId,
                    entries);
                EmitEntries(entries);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("StatusSet", ex);
        }

        return result;
    }

    private void OnStatusRemove(StatusManager* thisPtr, int statusIndex, byte u2)
    {
        try
        {
            if (!disposed && thisPtr != null && thisPtr->Owner != null)
            {
                var targetId = thisPtr->Owner->EntityId;
                var entries = GetScratchBuffer();
                synthesizer.SynthesizeStatusRemove(
                    GetCurrentTimestamp(),
                    targetId,
                    statusIndex,
                    entries);
                EmitEntries(entries);
            }
        }
        catch (Exception ex)
        {
            LogRateLimitedError("StatusRemove", ex);
        }
        finally
        {
            statusRemoveHook!.OriginalDisposeSafe(thisPtr, statusIndex, u2);
        }
    }

    private List<ClientHookLogEntry> GetScratchBuffer()
    {
        try
        {
            var list = scratchEntries.Value!;
            list.Clear();
            return list;
        }
        catch (ObjectDisposedException)
        {
            return new List<ClientHookLogEntry>(8);
        }
    }

    private void EmitEntries(List<ClientHookLogEntry> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            EmitEntry(in entry);
        }
    }

    private void EmitEntry(in ClientHookLogEntry entry)
    {
        // Re-emit the non-opcode marker if FFXIV_ACT_Plugin rotated the daily log file at midnight.
        if (Volatile.Read(ref lastMarkerLocalDateTicks) != entry.Timestamp.Date.Ticks)
        {
            WriteNonOpcodeCaptureMarker(entry.Timestamp);
        }

        logOutput.WriteLine(entry.MessageType, entry.Timestamp, entry.Payload);
        if (entry.NotifyDataEvent)
        {
            dataEvent?.OnParsedLogLine(entry.MessageType, entry.Payload);
        }

        Interlocked.Increment(ref synthesizedLineCount);
    }

    internal static DateTime TruncateToMilliseconds(DateTime value)
        => new(value.Ticks - (value.Ticks % TimeSpan.TicksPerMillisecond), value.Kind);

    internal static (float PosX, float PosY, float PosZ) MapWorldPositionToAct(Vector3 worldPosition)
    {
        var actPosition = ActCoordinateMapper.FromDalamud(worldPosition.X, worldPosition.Y, worldPosition.Z);
        return (actPosition.X, actPosition.Y, actPosition.Z);
    }

    private static DateTime GetCurrentTimestamp() => TruncateToMilliseconds(DateTime.Now);

    private ClientHookActorSnapshot ResolveActorSnapshot(uint entityId)
    {
        if (entityId == 0 || entityId == ClientHookLogSynthesizer.InvalidActorId)
        {
            return ClientHookActorSnapshot.Empty(entityId);
        }

        var manager = GameObjectManager.Instance();
        if (manager != null)
        {
            var gameObject = manager->Objects.GetObjectByEntityId(entityId);
            if (gameObject != null)
            {
                var name = gameObject->NameString;
                var ownerId = gameObject->OwnerId;
                var ownerName = string.Empty;
                if (ownerId != 0 && ownerId != ClientHookLogSynthesizer.InvalidActorId)
                {
                    var ownerObject = manager->Objects.GetObjectByEntityId(ownerId);
                    if (ownerObject != null)
                    {
                        ownerName = ownerObject->NameString;
                    }
                    else if (combatantManager?.GetCombatantById(ownerId) is { } ownerCombatant)
                    {
                        ownerName = ownerCombatant.Name ?? string.Empty;
                    }
                }
                else
                {
                    ownerId = 0;
                }

                uint? currentHp = null;
                uint? maxHp = null;
                uint? currentMp = null;
                uint? maxMp = null;
                if (gameObject->IsCharacter())
                {
                    var character = (Character*)gameObject;
                    currentHp = character->CharacterData.Health;
                    maxHp = character->CharacterData.MaxHealth;
                    currentMp = character->CharacterData.Mana;
                    maxMp = character->CharacterData.MaxMana;
                }

                var (posX, posY, posZ) = MapWorldPositionToAct(gameObject->Position);
                return new ClientHookActorSnapshot(
                    entityId,
                    name,
                    currentHp,
                    maxHp,
                    currentMp,
                    maxMp,
                    posX,
                    posY,
                    posZ,
                    gameObject->Rotation,
                    ownerId,
                    ownerName);
            }
        }

        if (combatantManager?.GetCombatantById(entityId) is { } combatant)
        {
            var ownerId = combatant.OwnerID;
            var ownerName = ownerId != 0
                ? combatantManager.GetCombatantById(ownerId)?.Name ?? string.Empty
                : string.Empty;
            return new ClientHookActorSnapshot(
                entityId,
                combatant.Name ?? string.Empty,
                combatant.CurrentHP,
                combatant.MaxHP,
                combatant.CurrentMP,
                combatant.MaxMP,
                combatant.PosX,
                combatant.PosY,
                combatant.PosZ,
                combatant.Heading,
                ownerId,
                ownerName);
        }

        return ClientHookActorSnapshot.Empty(entityId);
    }

    private string ResolveActionName(uint skillId)
    {
        if (luminaActionNames.TryGetValue(skillId, out var name) && !string.IsNullOrEmpty(name))
        {
            return name;
        }

        return actionList?.GetActionNameByID(skillId) ?? string.Empty;
    }

    private string ResolveStatusName(ushort statusId)
    {
        if (luminaStatusNames.TryGetValue(statusId, out var name) && !string.IsNullOrEmpty(name))
        {
            return name;
        }

        return statusList?.GetStatusNameByID(statusId) ?? string.Empty;
    }

    private bool IsIgnoredStatus(ushort statusId)
        => statusList?.IsIgnoreStatus(statusId) == true ||
           ClientHookLogSynthesizer.DefaultIgnoredStatusIds.Contains(statusId);

    private static TService? ResolveOptionalService<TService>(FFXIV_ACT_Plugin.FFXIV_ACT_Plugin plugin)
        where TService : class
    {
        try
        {
            return (plugin._iocContainer as IServiceProvider)?.GetService(typeof(TService)) as TService;
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyDictionary<uint, string> LoadLuminaActionNames(
        IDataManager dataManager,
        IPluginLog log)
    {
        var names = new Dictionary<uint, string>(32_768);
        try
        {
            var sheet = dataManager.GetExcelSheet<LuminaAction>();
            if (sheet is null)
            {
                return names;
            }

            foreach (var row in sheet)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names[row.RowId] = name;
                }
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[Day0ClientHook] Failed to preload Lumina Action names; falling back to FFXIV_ACT_Plugin resource table.");
        }

        return names;
    }

    private static IReadOnlyDictionary<ushort, string> LoadLuminaStatusNames(
        IDataManager dataManager,
        IPluginLog log)
    {
        var names = new Dictionary<ushort, string>(4_096);
        try
        {
            var sheet = dataManager.GetExcelSheet<LuminaStatus>();
            if (sheet is null)
            {
                return names;
            }

            foreach (var row in sheet)
            {
                if (row.RowId == 0 || row.RowId > ushort.MaxValue)
                {
                    continue;
                }

                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names[(ushort)row.RowId] = name;
                }
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[Day0ClientHook] Failed to preload Lumina Status names; falling back to FFXIV_ACT_Plugin resource table.");
        }

        return names;
    }

    private void LogRateLimitedError(string hookName, Exception ex)
    {
        var now = Environment.TickCount64;
        var previous = Volatile.Read(ref lastErrorLogTicks);
        if (now - previous < ErrorLogIntervalMs ||
            Interlocked.CompareExchange(ref lastErrorLogTicks, now, previous) != previous)
        {
            return;
        }

        log.Error(ex, $"[Day0ClientHook] Unhandled exception in '{hookName}' detour.");
    }
}
