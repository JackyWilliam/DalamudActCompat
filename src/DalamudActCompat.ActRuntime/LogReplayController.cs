using System.Text;

namespace DalamudActCompat.ActRuntime;

public enum LogReplayState
{
    Idle = 0,
    Playing = 1,
    Paused = 2,
    Completed = 3,
    Stopped = 4,
    Error = 5,
}

public sealed record LogReplayOptions(
    double Speed = 1.0,
    bool DispatchToOverlays = true,
    bool DispatchToExternalHosts = false,
    bool UpdateLiveMeter = true,
    bool RebaseTimestamps = true,
    bool StopOnLiveCombat = true);

public sealed record LogReplayStatus(
    LogReplayState State,
    string FileName,
    string EncounterTitle,
    int CurrentLineIndex,
    int TotalLines,
    TimeSpan Elapsed,
    TimeSpan TotalDuration,
    double Speed,
    string LastLinePreview,
    string? ErrorMessage = null)
{
    public static LogReplayStatus Empty { get; } = new(
        LogReplayState.Idle,
        string.Empty,
        string.Empty,
        0,
        0,
        TimeSpan.Zero,
        TimeSpan.Zero,
        1.0,
        string.Empty);

    public double ProgressFraction => TotalLines <= 0
        ? 0
        : Math.Clamp((double)CurrentLineIndex / TotalLines, 0.0, 1.0);
}

/// <summary>
/// Replays historical ACT Network_*.log encounters at configurable speed into OverlayPlugin,
/// Cactbot, external Host plugins, and/or live meter preview without touching active disk logs.
/// </summary>
public sealed class LogReplayController : IDisposable
{
    private static readonly TimeSpan MaximumSingleStepWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MeterPreviewRefreshInterval = TimeSpan.FromMilliseconds(220);

    private readonly Action<DateTimeOffset, string, bool, bool> dispatchLine;
    private readonly Action<ActEncounterSnapshot>? onLivePreviewUpdated;
    private readonly Action? onReplayCleared;
    private readonly Func<uint, string?>? resolveStatusName;
    private readonly Action? onOverlayDispatchEnded;
    private readonly object syncRoot = new();

    private CancellationTokenSource? activeCts;
    private Task activeTask = Task.CompletedTask;
    private LogReplayStatus status = LogReplayStatus.Empty;
    private volatile bool paused;
    private double playbackSpeed = 1.0;
    private string? activeSourcePath;
    private ImportedLogEncounter? activeEncounter;
    private LogReplayOptions activeOptions = new();
    private bool disposed;

    public LogReplayController(
        Action<DateTimeOffset, string, bool, bool> dispatchLine,
        Action<ActEncounterSnapshot>? onLivePreviewUpdated = null,
        Action? onReplayCleared = null,
        Func<uint, string?>? resolveStatusName = null,
        Action? onOverlayDispatchEnded = null)
    {
        this.dispatchLine = dispatchLine ?? throw new ArgumentNullException(nameof(dispatchLine));
        this.onLivePreviewUpdated = onLivePreviewUpdated;
        this.onReplayCleared = onReplayCleared;
        this.resolveStatusName = resolveStatusName;
        this.onOverlayDispatchEnded = onOverlayDispatchEnded;
    }

    // A replay that fed overlays may have switched their zone and player to the old log's;
    // however it ends (finished, stopped, failed), they get the live ones back.
    private void EndOverlayDispatch(LogReplayOptions options)
    {
        if (!options.DispatchToOverlays)
        {
            return;
        }

        try
        {
            onOverlayDispatchEnded?.Invoke();
        }
        catch
        {
            // Restoring is best effort; the next real zone change fixes the overlays anyway.
        }
    }

    public LogReplayStatus Status
    {
        get
        {
            lock (syncRoot)
            {
                return status;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            var current = Status.State;
            return current is LogReplayState.Playing or LogReplayState.Paused;
        }
    }

    public bool StopOnLiveCombat
    {
        get
        {
            lock (syncRoot)
            {
                return activeOptions.StopOnLiveCombat;
            }
        }
    }

    public void Start(
        string sourceLogPath,
        ImportedLogEncounter encounter,
        LogReplayOptions options,
        int startOffsetLines = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLogPath);
        ArgumentNullException.ThrowIfNull(encounter);
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(disposed, this);

        CancellationTokenSource nextCts;
        lock (syncRoot)
        {
            CancelCurrentUnsafe();
            nextCts = new CancellationTokenSource();
            activeCts = nextCts;
            paused = false;
            playbackSpeed = NormalizeSpeed(options.Speed);
            activeSourcePath = sourceLogPath;
            activeEncounter = encounter;
            activeOptions = options with { Speed = playbackSpeed };
            status = new LogReplayStatus(
                LogReplayState.Playing,
                Path.GetFileName(sourceLogPath),
                encounter.Snapshot.EnemyName,
                Math.Clamp(startOffsetLines, 0, Math.Max(0, encounter.LineCount)),
                Math.Max(1, encounter.LineCount),
                TimeSpan.Zero,
                encounter.Snapshot.CombatDuration ?? TimeSpan.Zero,
                playbackSpeed,
                string.Empty);
            activeTask = Task.Run(() => RunReplayLoop(sourceLogPath, encounter, activeOptions, startOffsetLines, nextCts.Token));
        }
    }

    public void StartFromLines(
        IReadOnlyList<string> allLines,
        ImportedLogEncounter encounter,
        LogReplayOptions options,
        string virtualName = "memory.log",
        int startOffsetLines = 0)
    {
        ArgumentNullException.ThrowIfNull(allLines);
        ArgumentNullException.ThrowIfNull(encounter);
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(disposed, this);

        CancellationTokenSource nextCts;
        lock (syncRoot)
        {
            CancelCurrentUnsafe();
            nextCts = new CancellationTokenSource();
            activeCts = nextCts;
            paused = false;
            playbackSpeed = NormalizeSpeed(options.Speed);
            activeSourcePath = null;
            activeEncounter = encounter;
            activeOptions = options with { Speed = playbackSpeed };
            status = new LogReplayStatus(
                LogReplayState.Playing,
                virtualName,
                encounter.Snapshot.EnemyName,
                Math.Clamp(startOffsetLines, 0, Math.Max(0, encounter.LineCount)),
                Math.Max(1, encounter.LineCount),
                TimeSpan.Zero,
                encounter.Snapshot.CombatDuration ?? TimeSpan.Zero,
                playbackSpeed,
                string.Empty);
            activeTask = Task.Run(() => RunReplayFromMemory(allLines, encounter, activeOptions, startOffsetLines, nextCts.Token));
        }
    }

    public void Pause()
    {
        lock (syncRoot)
        {
            if (status.State != LogReplayState.Playing)
            {
                return;
            }

            paused = true;
            status = status with { State = LogReplayState.Paused };
        }
    }

    public void Resume()
    {
        lock (syncRoot)
        {
            if (status.State != LogReplayState.Paused)
            {
                return;
            }

            paused = false;
            status = status with { State = LogReplayState.Playing };
        }
    }

    public void SetSpeed(double speed)
    {
        var normalized = NormalizeSpeed(speed);
        lock (syncRoot)
        {
            playbackSpeed = normalized;
            activeOptions = activeOptions with { Speed = normalized };
            status = status with { Speed = normalized };
        }
    }

    public void SeekToFraction(double fraction)
    {
        string? path;
        ImportedLogEncounter? encounter;
        LogReplayOptions options;
        lock (syncRoot)
        {
            path = activeSourcePath;
            encounter = activeEncounter;
            options = activeOptions with { Speed = playbackSpeed };
        }

        if (string.IsNullOrWhiteSpace(path) || encounter is null)
        {
            return;
        }

        var clamped = Math.Clamp(fraction, 0.0, 0.99);
        var targetOffset = (int)Math.Round(clamped * Math.Max(0, encounter.LineCount - 1));
        Start(path, encounter, options, targetOffset);
    }

    public void Stop(bool clearMeterPreview = true)
    {
        lock (syncRoot)
        {
            CancelCurrentUnsafe();
            paused = false;
            if (status.State is LogReplayState.Playing or LogReplayState.Paused)
            {
                status = status with { State = LogReplayState.Stopped };
            }
        }

        if (clearMeterPreview)
        {
            onReplayCleared?.Invoke();
        }
    }

    public void NotifyLiveCombatStarted()
    {
        if (IsRunning && StopOnLiveCombat)
        {
            Stop(clearMeterPreview: true);
        }
    }

    public Task WaitForCompletionAsync()
    {
        lock (syncRoot)
        {
            return activeTask;
        }
    }

    private void RunReplayLoop(
        string sourceLogPath,
        ImportedLogEncounter encounter,
        LogReplayOptions options,
        int startOffsetLines,
        CancellationToken cancellationToken)
    {
        try
        {
            var fightLines = ReadEncounterLines(sourceLogPath, encounter.StartLineNumber, encounter.EndLineNumber, cancellationToken);
            ExecuteReplay(fightLines, encounter, options, startOffsetLines, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (syncRoot)
            {
                status = status with
                {
                    State = LogReplayState.Error,
                    ErrorMessage = ex.Message,
                };
            }
        }
        finally
        {
            EndOverlayDispatch(options);
        }
    }

    private void RunReplayFromMemory(
        IReadOnlyList<string> allLines,
        ImportedLogEncounter encounter,
        LogReplayOptions options,
        int startOffsetLines,
        CancellationToken cancellationToken)
    {
        try
        {
            var fightLines = new List<string>(Math.Max(1, encounter.LineCount));
            for (var index = encounter.StartLineNumber; index <= encounter.EndLineNumber && index < allLines.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                fightLines.Add(allLines[index]);
            }

            ExecuteReplay(fightLines, encounter, options, startOffsetLines, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (syncRoot)
            {
                status = status with
                {
                    State = LogReplayState.Error,
                    ErrorMessage = ex.Message,
                };
            }
        }
        finally
        {
            EndOverlayDispatch(options);
        }
    }

    private void ExecuteReplay(
        IReadOnlyList<string> fightLines,
        ImportedLogEncounter encounter,
        LogReplayOptions options,
        int startOffsetLines,
        CancellationToken cancellationToken)
    {
        if (fightLines.Count == 0)
        {
            lock (syncRoot)
            {
                status = status with { State = LogReplayState.Completed, CurrentLineIndex = 0, TotalLines = 0 };
            }
            return;
        }

        // Seed OverlayPlugin / Hosts with zone, primary player, combatants, and party list first.
        var seedNow = DateTimeOffset.Now;
        if (options.DispatchToOverlays || options.DispatchToExternalHosts)
        {
            foreach (var header in encounter.ContextHeaderLines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dispatched = options.RebaseTimestamps
                    ? NetworkLogImporter.RebaseLogLineTimestamp(header, seedNow)
                    : header;
                dispatchLine(seedNow, dispatched, options.DispatchToOverlays, options.DispatchToExternalHosts);
            }
        }

        // Build progressive preview session from context headers + fight lines up to startOffsetLines.
        ProgressivePreviewSession? preview = options.UpdateLiveMeter && onLivePreviewUpdated is not null
            ? new ProgressivePreviewSession(encounter, resolveStatusName)
            : null;
        preview?.SeedHeaders(encounter.ContextHeaderLines);

        var clampedStart = Math.Clamp(startOffsetLines, 0, Math.Max(0, fightLines.Count - 1));
        var firstTimestamp = ExtractFirstTimestamp(fightLines) ?? encounter.Snapshot.StartTime;
        var totalDuration = encounter.Snapshot.CombatDuration ?? TimeSpan.Zero;
        DateTimeOffset? previousLineTime = null;
        var lastMeterEmit = DateTimeOffset.MinValue;

        for (var i = 0; i < fightLines.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rawLine = fightLines[i];
            NetworkLogImporter.TryParseLogLineHeader(rawLine, out _, out var lineTime, out _);

            if (i < clampedStart)
            {
                preview?.ObserveLine(rawLine, i);
                if (lineTime != default)
                {
                    previousLineTime = lineTime;
                }
                continue;
            }

            while (paused)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Thread.Sleep(30);
            }

            var speed = Volatile.Read(ref playbackSpeed);
            if (speed > 0 && previousLineTime is { } prev && lineTime > prev)
            {
                var delta = lineTime - prev;
                if (delta > MaximumSingleStepWait)
                {
                    delta = MaximumSingleStepWait;
                }

                var waitMs = delta.TotalMilliseconds / speed;
                if (waitMs >= 4)
                {
                    WaitInterruptible(TimeSpan.FromMilliseconds(waitMs), cancellationToken);
                }
            }

            if (lineTime != default)
            {
                previousLineTime = lineTime;
            }

            var now = DateTimeOffset.Now;
            var effectiveTime = options.RebaseTimestamps || lineTime == default ? now : lineTime;
            var dispatchedLine = options.RebaseTimestamps
                ? NetworkLogImporter.RebaseLogLineTimestamp(rawLine, effectiveTime)
                : rawLine;

            if (options.DispatchToOverlays || options.DispatchToExternalHosts)
            {
                dispatchLine(effectiveTime, dispatchedLine, options.DispatchToOverlays, options.DispatchToExternalHosts);
            }

            preview?.ObserveLine(rawLine, i);
            if (preview is not null && (now - lastMeterEmit >= MeterPreviewRefreshInterval || i == fightLines.Count - 1))
            {
                lastMeterEmit = now;
                var liveSnapshot = preview.BuildSnapshot(lineTime == default ? firstTimestamp : lineTime, isActive: i < fightLines.Count - 1);
                // Stop clears the meter preview; a snapshot built just before it must not pin
                // the replay back onto the meter afterwards.
                if (liveSnapshot is not null && !cancellationToken.IsCancellationRequested)
                {
                    onLivePreviewUpdated?.Invoke(liveSnapshot);
                }
            }

            var elapsed = lineTime != default && lineTime >= firstTimestamp
                ? lineTime - firstTimestamp
                : TimeSpan.Zero;
            if (totalDuration > TimeSpan.Zero && elapsed > totalDuration)
            {
                elapsed = totalDuration;
            }

            lock (syncRoot)
            {
                status = status with
                {
                    State = paused ? LogReplayState.Paused : LogReplayState.Playing,
                    CurrentLineIndex = i + 1,
                    TotalLines = fightLines.Count,
                    Elapsed = elapsed,
                    TotalDuration = totalDuration > TimeSpan.Zero ? totalDuration : elapsed,
                    Speed = speed,
                    LastLinePreview = TrimPreview(rawLine),
                };
            }
        }

        lock (syncRoot)
        {
            status = status with
            {
                State = LogReplayState.Completed,
                CurrentLineIndex = fightLines.Count,
                TotalLines = fightLines.Count,
                Elapsed = totalDuration > TimeSpan.Zero ? totalDuration : status.Elapsed,
            };
        }
    }

    private void WaitInterruptible(TimeSpan duration, CancellationToken cancellationToken)
    {
        var remainingMs = duration.TotalMilliseconds;
        while (remainingMs > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (paused)
            {
                Thread.Sleep(30);
                continue;
            }

            var slice = (int)Math.Min(remainingMs, 50);
            if (slice > 0)
            {
                cancellationToken.WaitHandle.WaitOne(slice);
            }
            remainingMs -= Math.Max(slice, 1);
        }
    }

    private static List<string> ReadEncounterLines(
        string sourceLogPath,
        int startLine,
        int endLine,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>(Math.Max(1, endLine - startLine + 1));
        using var stream = new FileStream(sourceLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536);
        var current = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (current >= startLine && current <= endLine)
            {
                lines.Add(line);
            }
            current++;
            if (current > endLine)
            {
                break;
            }
        }

        return lines;
    }

    private static DateTimeOffset? ExtractFirstTimestamp(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            if (NetworkLogImporter.TryParseLogLineHeader(line, out _, out var ts, out _))
            {
                return ts;
            }
        }

        return null;
    }

    private static string TrimPreview(string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        return line.Length <= 110 ? line : line[..110] + "…";
    }

    private static double NormalizeSpeed(double speed)
    {
        if (double.IsNaN(speed) || speed <= 0)
        {
            return 0; // Instant mode
        }

        return Math.Clamp(speed, 0.25, 32.0);
    }

    private void CancelCurrentUnsafe()
    {
        if (activeCts is null)
        {
            return;
        }

        try
        {
            activeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        activeCts.Dispose();
        activeCts = null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Stop(clearMeterPreview: false);
    }

    private sealed class ProgressivePreviewSession
    {
        private readonly ImportedLogEncounter encounter;
        private readonly Func<uint, string?>? resolveStatusName;
        private readonly Dictionary<string, string> ownerByActorId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> actorNameById = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, NetworkLogImporter.ActorInfo> actorsById = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> partyMemberIds = new(StringComparer.OrdinalIgnoreCase);
        private string primaryPlayerId = string.Empty;
        private string primaryPlayerName = string.Empty;
        private NetworkLogImporter.ActiveEncounterBuilder? builder;

        public ProgressivePreviewSession(ImportedLogEncounter encounter, Func<uint, string?>? resolveStatusName)
        {
            this.encounter = encounter;
            this.resolveStatusName = resolveStatusName;
        }

        public void SeedHeaders(IReadOnlyList<string> headers)
        {
            foreach (var header in headers)
            {
                if (!NetworkLogImporter.TryParseLogLineHeader(header, out var type, out _, out var fields))
                {
                    continue;
                }

                ObserveContext(type, fields);
            }

            builder = new NetworkLogImporter.ActiveEncounterBuilder(
                "replay",
                encounter.Index,
                encounter.Snapshot.TerritoryId,
                encounter.Snapshot.ZoneName,
                encounter.Snapshot.StartTime,
                encounter.StartLineNumber,
                encounter.ContextHeaderLines,
                BuildIdentities(),
                ownerByActorId,
                actorNameById,
                actorsById,
                resolveStatusName);
        }

        public void ObserveLine(string rawLine, int offset)
        {
            if (builder is null || !NetworkLogImporter.TryParseLogLineHeader(rawLine, out var type, out var ts, out var fields))
            {
                return;
            }

            if (type is "02" or "03" or "11")
            {
                ObserveContext(type, fields);
                builder.RefreshContext(BuildIdentities(), ownerByActorId, actorNameById, actorsById);
            }

            builder.ObserveRawLine(ts, rawLine, fields, encounter.StartLineNumber + offset);
        }

        public ActEncounterSnapshot? BuildSnapshot(DateTimeOffset currentTime, bool isActive)
            => builder is { HasMeaningfulCombat: true }
                ? builder.BuildLivePreviewSnapshot(currentTime, isActive)
                : null;

        private void ObserveContext(string type, string[] fields)
        {
            if (type == "02" && fields.Length >= 4)
            {
                primaryPlayerId = NetworkLogImporter.NormalizeActorId(fields[2]);
                primaryPlayerName = fields[3].Trim();
                if (!string.IsNullOrEmpty(primaryPlayerId) && !string.IsNullOrEmpty(primaryPlayerName))
                {
                    actorNameById[primaryPlayerId] = primaryPlayerName;
                }
            }
            else if (type == "03" && fields.Length >= 7)
            {
                var actorId = NetworkLogImporter.NormalizeActorId(fields[2]);
                var name = fields[3].Trim();
                byte.TryParse(fields[4], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var jobId);
                var ownerId = NetworkLogImporter.NormalizeActorId(fields[6]);
                if (!string.IsNullOrEmpty(ownerId) && ownerId != "0" && ownerId != "00000000")
                {
                    ownerByActorId[actorId] = ownerId;
                }
                if (!string.IsNullOrEmpty(name))
                {
                    actorNameById[actorId] = name;
                }
                var jobCode = ResolveJobCode(jobId);
                actorsById[actorId] = new NetworkLogImporter.ActorInfo(actorId, name, jobId, jobCode, ownerId);
            }
            else if (type == "11" && fields.Length >= 4 &&
                     int.TryParse(fields[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var count))
            {
                partyMemberIds.Clear();
                for (var i = 0; i < count && i + 3 < fields.Length; i++)
                {
                    var id = NetworkLogImporter.NormalizeActorId(fields[i + 3]);
                    if (!string.IsNullOrEmpty(id))
                    {
                        partyMemberIds.Add(id);
                    }
                }
            }
        }

        private IReadOnlyList<ActPlayerIdentity> BuildIdentities()
        {
            var list = new List<ActPlayerIdentity>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var actorId in actorsById.Keys.Prepend(primaryPlayerId).Concat(partyMemberIds))
            {
                if (string.IsNullOrEmpty(actorId) || !NetworkLogImporter.IsPlayerActorId(actorId) || !seen.Add(actorId))
                {
                    continue;
                }
                if (!uint.TryParse(actorId, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var entityId))
                {
                    continue;
                }

                actorsById.TryGetValue(actorId, out var info);
                var name = info?.Name;
                if (string.IsNullOrWhiteSpace(name)) actorNameById.TryGetValue(actorId, out name);
                if (string.IsNullOrWhiteSpace(name) && string.Equals(actorId, primaryPlayerId, StringComparison.OrdinalIgnoreCase)) name = primaryPlayerName;
                if (string.IsNullOrWhiteSpace(name)) name = actorId;
                list.Add(new ActPlayerIdentity(
                    name,
                    string.Empty,
                    info?.JobCode ?? string.Empty,
                    string.Equals(actorId, primaryPlayerId, StringComparison.OrdinalIgnoreCase),
                    IsDead: false)
                {
                    EntityId = entityId,
                    PartyGroup = partyMemberIds.Contains(actorId) ? 1 : 0,
                });
            }

            return list;
        }

        private static string ResolveJobCode(byte jobId) => jobId switch
        {
            1 => "GLA", 2 => "PGL", 3 => "MRD", 4 => "LNC", 5 => "ARC", 6 => "CNJ", 7 => "THM",
            19 => "PLD", 20 => "MNK", 21 => "WAR", 22 => "DRG", 23 => "BRD", 24 => "WHM", 25 => "BLM",
            26 => "ACN", 27 => "SMN", 28 => "SCH", 29 => "ROG", 30 => "NIN", 31 => "MCH", 32 => "DRK",
            33 => "AST", 34 => "SAM", 35 => "RDM", 36 => "BLU", 37 => "GNB", 38 => "DNC", 39 => "RPR",
            40 => "SGE", 41 => "VPR", 42 => "PCT",
            _ => string.Empty,
        };
    }
}
