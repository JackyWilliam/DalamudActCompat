using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DalamudActCompat.Protocol;

public static class HostProtocol
{
    // 8: an entity delta may send an upsert without its statuses and name it in KeepStatusIds.
    // 9: CommandResult.Detail="handled-by-game" tells the Host not to speak Triggernometry TTS
    //    locally because the game side routed it; a v8 Host ignores Detail and would double-speak.
    public const int CurrentVersion = 9;
    public const int MaximumFrameBytes = 1024 * 1024;
    public const int ControlQueueCapacity = 256;
    public const int DataQueueCapacity = 8192;
    public const int SilverDasherQueueCapacity = 512;
    public const int MatchaNetworkQueueCapacity = 1024;
    public const int MaximumHostThreadCount = 256;
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SuspectAfter = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(5);
}

public enum HostMessagePriority
{
    Control,
    Critical,
    Data,
    State,
    SilverDasherData,
    SilverDasherState,
}

public static class HostMessageTypes
{
    public const string Hello = "hello";
    public const string HelloAck = "hello.ack";
    public const string Heartbeat = "heartbeat";
    public const string Health = "health";
    public const string LogBatch = "event.log.batch";
    public const string CombatLogDirectory = "state.combat-log-directory";
    public const string ZoneChanged = "event.zone";
    public const string CombatStarted = "event.combat.start";
    public const string CombatEnded = "event.combat.end";
    public const string FfxivEntities = "state.ffxiv.entities";
    public const string FfxivEntityDelta = "state.ffxiv.entities.delta";
    public const string PostNamazuSetHeading = "postnamazu.state.heading";
    public const string Snapshot = "snapshot";
    public const string Shutdown = "shutdown";
    public const string ShutdownAck = "shutdown.ack";
    public const string CommandRequest = "command.request";
    public const string CommandResult = "command.result";
    public const string PluginOpen = "plugin.ui.open";
    public const string PluginInvoke = "plugin.invoke";
    public const string TtsRequest = "tts.request";
    public const string Permissions = "permission.snapshot";
    public const string FaultInject = "test.fault.inject";
    public const string Diagnostic = "diagnostic.exception";
    public const string SilverDasherLogBatch = "silverdasher.event.log.batch";
    public const string SilverDasherZoneChanged = "silverdasher.event.zone";
    public const string SilverDasherNetworkReceived = "silverdasher.event.network.received";
    public const string SilverDasherNotification = "silverdasher.notification";
    public const string MatchaNetworkReceived = "matcha.event.network.received";
    public const string MatchaNetworkSent = "matcha.event.network.sent";
    public const string MatchaNotification = "matcha.notification";
    public const string MatchaLogLine = "matcha.log-line";
    public const string MatchaTtsRequest = "matcha.tts.request";
    public const string TtsHandledByGameDetail = "handled-by-game";
}

public sealed record HostEnvelope(
    int ProtocolVersion,
    string SessionId,
    long Sequence,
    string Type,
    HostMessagePriority Priority,
    string? CorrelationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? Deadline,
    JsonElement Payload)
{
    public static HostEnvelope Create<T>(
        string sessionId,
        long sequence,
        string type,
        HostMessagePriority priority,
        T payload,
        string? correlationId = null,
        DateTimeOffset? deadline = null)
        => new(
            HostProtocol.CurrentVersion,
            sessionId,
            sequence,
            type,
            priority,
            correlationId,
            DateTimeOffset.UtcNow,
            deadline,
            // A caller that sends one payload to several Hosts serializes it once and passes
            // the element; serializing an element again would only copy it.
            payload is JsonElement element ? element : JsonSerializer.SerializeToElement(payload));
}

public enum HostGameRegion
{
    Global = 1,
    Chinese = 2,
}

public enum HostClientLanguage
{
    English,
    Japanese,
    German,
    French,
    Chinese,
    Korean,
}

public sealed record HostGameContext(
    HostGameRegion Region,
    HostClientLanguage Language);

public sealed record HostHello(
    string Role,
    string Version,
    int ProcessId,
    IReadOnlyList<int> SupportedProtocolVersions,
    HostGameContext? GameContext = null,
    string? CombatLogDirectory = null);

public sealed record HostHeartbeat(
    long LastReceivedSequence,
    int ControlQueueLength,
    int DataQueueLength,
    long DroppedDataMessages,
    long WorkingSetBytes,
    long PrivateBytes,
    long AvailablePhysicalMemoryBytes,
    int ThreadCount,
    IReadOnlyList<HostPluginHealth> Plugins,
    IReadOnlyList<HostPluginStage> Stages);

public sealed record HostPluginHealth(
    string PluginId,
    string State,
    long CompletedEvents,
    long Exceptions,
    long SlowCalls,
    long LastDurationMilliseconds,
    string? ActiveCallback,
    long ActiveMilliseconds,
    bool CircuitOpen);

public sealed record HostPluginStage(
    string PluginId,
    string Stage,
    string State,
    string Detail,
    DateTimeOffset UpdatedAt);

// An extension that failed to start because the player has not granted one of its capabilities
// (SilverDasher without NativeGameMemory under the safe defaults). The stage detail then carries
// only that capability, so the extension row names the permission to switch on instead of
// showing the stack trace; the full exception still goes to the Host log.
public static class HostCapabilityDenial
{
    private const string Prefix = "missing-capability:";

    public static string Format(string capability) => Prefix + capability;

    public static bool TryParse(string? detail, out string capability)
    {
        capability = detail is not null && detail.StartsWith(Prefix, StringComparison.Ordinal)
            ? detail[Prefix.Length..]
            : string.Empty;
        return capability.Length > 0;
    }
}

public sealed record HostHealth(
    string State,
    string Detail,
    DateTimeOffset Since);

// EntityEpoch: the entity capture (HostFfxivEntitySnapshot/Delta.Epoch) that began after this
// line left the game process. Plugins that read entities while handling the line must not see
// it before that capture is applied; 0 means the sender makes no such promise.
public sealed record HostLogEvent(
    DateTimeOffset Timestamp,
    string Line,
    bool IsImport,
    string? ActLine = null,
    long EntityEpoch = 0);

public sealed record HostZoneEvent(
    uint TerritoryId,
    string ZoneName,
    DateTimeOffset Timestamp);

public sealed record HostSilverDasherNetworkEvent(
    string Connection,
    long Epoch,
    byte[] Message);

public sealed record HostSilverDasherNotification(
    string Message,
    string Detail);

public sealed record HostMatchaNetworkEvent(
    string Connection,
    long Epoch,
    byte[] Message);

public enum HostMatchaNotificationKind
{
    General,
    WorldChanged,
    DutyEntered,
}

public sealed record HostMatchaNotification(
    string Message,
    HostMatchaNotificationKind Kind = HostMatchaNotificationKind.General);

public sealed record HostMatchaLogLine(string Line);

public sealed record HostCombatEvent(
    bool InCombat,
    DateTimeOffset Timestamp);

// Epoch increases with every capture of the game's object table; see HostLogEvent.EntityEpoch.
public sealed record HostFfxivEntitySnapshot(
    uint TerritoryId,
    uint CurrentPlayerId,
    DateTimeOffset Timestamp,
    IReadOnlyList<HostFfxivCombatant> Combatants,
    long Epoch = 0);

// KeepStatusIds: upserts whose statuses equal the baseline's (remaining times aside, which only
// a full snapshot refreshes). They are sent with an empty status list and the Host keeps the
// ones it has. Statuses are most of an actor's size, and in a crowded fight nearly every actor
// moves on every capture while its statuses stay the same.
public sealed record HostFfxivEntityDelta(
    uint TerritoryId,
    uint CurrentPlayerId,
    DateTimeOffset BaseTimestamp,
    DateTimeOffset Timestamp,
    IReadOnlyList<HostFfxivCombatant> Upserts,
    IReadOnlyList<uint> RemovedIds,
    long Epoch = 0,
    IReadOnlyList<uint>? KeepStatusIds = null);

public sealed record HostPostNamazuHeading(
    long Address,
    float Heading,
    DateTimeOffset Timestamp);

public sealed record HostFfxivCombatant(
    uint Id,
    uint OwnerId,
    byte Type,
    int Job,
    int Level,
    string Name,
    uint CurrentHp,
    uint MaxHp,
    uint CurrentMp,
    uint MaxMp,
    uint CurrentCp,
    uint MaxCp,
    uint CurrentGp,
    uint MaxGp,
    bool IsCasting,
    uint CastId,
    uint CastTargetId,
    float CastTime,
    float MaxCastTime,
    float PosX,
    float PosY,
    float PosZ,
    float Heading,
    uint CurrentWorldId,
    uint WorldId,
    string WorldName,
    uint BNpcNameId,
    uint BNpcId,
    uint TargetId,
    byte EffectiveDistance,
    int PartyType,
    long Address,
    IReadOnlyList<HostFfxivStatus> Statuses);

public sealed record HostFfxivStatus(
    ushort Id,
    ushort Param,
    float RemainingTime,
    uint SourceId);

public sealed record HostCommandRequest(
    string PluginId,
    string Command,
    IReadOnlyDictionary<string, string> Arguments);

public sealed record HostCommandResult(
    bool Success,
    string Status,
    string? Detail);

public sealed record HostPluginInvocation(
    string PluginId,
    string Action,
    IReadOnlyDictionary<string, string> Arguments);

// SpeedPercent is relative to the speed the player set for the voice.
public sealed record HostTtsRequest(
    string Text,
    string Source,
    int SpeedPercent = 100);

public sealed record HostPermissionSnapshot(
    IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedCapabilities,
    IReadOnlyList<string> AllowedPluginIds);

public sealed record HostFaultInjection(
    string Kind,
    int DurationMilliseconds);

public sealed record HostDiagnostic(
    DateTimeOffset Timestamp,
    string PluginId,
    string Phase,
    string ExceptionType,
    string Message,
    string StackTrace,
    string SourceAssembly,
    string SourceType,
    string SourceMethod,
    int ThreadId,
    string? ThreadName,
    bool IsWindowsFormsThread,
    long RepeatCount);

[JsonSerializable(typeof(HostEnvelope))]
internal sealed partial class HostProtocolJsonContext : JsonSerializerContext;

public static class HostFrameCodec
{
    private sealed class PooledFrameBufferWriter : IBufferWriter<byte>, IDisposable
    {
        private byte[] buffer;
        private int written;

        public PooledFrameBufferWriter(int initialCapacity = 4096)
        {
            buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
            written = sizeof(int);
        }

        public int PayloadLength => written - sizeof(int);

        public ReadOnlyMemory<byte> FinalizeFrame()
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, sizeof(int)), PayloadLength);
            return new ReadOnlyMemory<byte>(buffer, 0, written);
        }

        public void Advance(int count)
        {
            written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return buffer.AsMemory(written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return buffer.AsSpan(written);
        }

        private void EnsureCapacity(int sizeHint)
        {
            var required = Math.Max(sizeHint, 256);
            if (buffer.Length - written >= required)
            {
                return;
            }

            var newSize = Math.Max(buffer.Length * 2, written + required);
            var next = ArrayPool<byte>.Shared.Rent(newSize);
            Buffer.BlockCopy(buffer, 0, next, 0, written);
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = next;
        }

        public void Dispose()
        {
            var rented = buffer;
            buffer = Array.Empty<byte>();
            if (rented.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static async ValueTask WriteAsync(
        Stream stream,
        HostEnvelope envelope,
        CancellationToken cancellationToken)
    {
        using var frameWriter = new PooledFrameBufferWriter();
        using (var jsonWriter = new Utf8JsonWriter(frameWriter))
        {
            JsonSerializer.Serialize(jsonWriter, envelope, HostProtocolJsonContext.Default.HostEnvelope);
        }

        if (frameWriter.PayloadLength > HostProtocol.MaximumFrameBytes)
        {
            throw new InvalidDataException(
                $"IPC frame is {frameWriter.PayloadLength} bytes; maximum is {HostProtocol.MaximumFrameBytes}.");
        }

        await stream.WriteAsync(frameWriter.FinalizeFrame(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<HostEnvelope?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var header = ArrayPool<byte>.Shared.Rent(sizeof(int));
        int length;
        try
        {
            if (!await ReadExactlyOrEofAsync(stream, header.AsMemory(0, sizeof(int)), cancellationToken)
                    .ConfigureAwait(false))
            {
                return null;
            }

            length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, sizeof(int)));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }

        if (length is <= 0 or > HostProtocol.MaximumFrameBytes)
        {
            throw new InvalidDataException(
                $"IPC frame length {length} is outside the allowed range.");
        }

        var payload = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            if (!await ReadExactlyOrEofAsync(stream, payload.AsMemory(0, length), cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new EndOfStreamException("IPC stream ended in the middle of a frame.");
            }

            var envelope = JsonSerializer.Deserialize(
                               payload.AsSpan(0, length),
                               HostProtocolJsonContext.Default.HostEnvelope)
                           ?? throw new InvalidDataException("IPC frame contains no envelope.");
            if (envelope.ProtocolVersion != HostProtocol.CurrentVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported IPC protocol {envelope.ProtocolVersion}; expected {HostProtocol.CurrentVersion}.");
            }

            if (string.IsNullOrWhiteSpace(envelope.SessionId) ||
                string.IsNullOrWhiteSpace(envelope.Type))
            {
                throw new InvalidDataException("IPC envelope is missing session or message type.");
            }

            return envelope;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }

    private static async ValueTask<bool> ReadExactlyOrEofAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                return offset == 0 ? false : throw new EndOfStreamException();
            }

            offset += read;
        }

        return true;
    }
}
