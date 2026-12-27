using DalamudActCompat.Infrastructure.Ipc;

namespace DalamudActCompat.Infrastructure.Processes;

public enum HostMemoryProtectionState
{
    Disabled,
    Normal,
    Monitoring,
    DeferredForCombat,
    EmergencyCountdown,
    Recycling,
    Ignored,
    CircuitOpen,
}

public sealed record HostMemoryProtectionSnapshot(
    HostMemoryProtectionState State,
    long WorkingSetBytes,
    long PrivateBytes,
    long AvailablePhysicalMemoryBytes,
    DateTimeOffset? ThresholdSince,
    DateTimeOffset? CountdownEndsAt,
    string Detail)
{
    public static HostMemoryProtectionSnapshot Disabled { get; } = new(
        HostMemoryProtectionState.Disabled,
        0,
        0,
        0,
        null,
        null,
        "Memory protection is disabled for this Host.");

    // How often the limit was crossed since the plugin loaded, and how high memory went. A short
    // spike is back to Normal a second later, so the state alone cannot show that it happened.
    public int BreachCount { get; init; }

    public DateTimeOffset? LastBreachAt { get; init; }

    public long PeakPrivateBytes { get; init; }
}

internal sealed class HostMemoryProtectionPolicy
{
    internal const long AutomaticRecycleBytes = 3L * 1024 * 1024 * 1024;
    internal const long EmergencyRecycleBytes = 4L * 1024 * 1024 * 1024;
    internal const long LowAvailableMemoryBytes = 2L * 1024 * 1024 * 1024;
    internal static readonly TimeSpan SustainedLimitDuration = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan EmergencyCountdown = TimeSpan.FromSeconds(10);

    private readonly object syncRoot = new();
    private DateTimeOffset? thresholdSince;
    private DateTimeOffset? emergencyCountdownEndsAt;
    private bool ignored;
    // Kept across Host sessions: a recovery restarts the Host, and that is when they are needed.
    private int breachCount;
    private DateTimeOffset? lastBreachAt;
    private long peakPrivateBytes;
    private HostResourceSample lastSample = new(DateTimeOffset.MinValue, 0, 0, 0, 0);
    private HostMemoryProtectionSnapshot snapshot = new(
        HostMemoryProtectionState.Normal,
        0,
        0,
        0,
        null,
        null,
        "Shared Host memory is below the automatic protection threshold.");

    public HostMemoryProtectionSnapshot Snapshot
    {
        get
        {
            lock (syncRoot)
            {
                return snapshot;
            }
        }
    }

    public HostMemoryProtectionObservation Observe(HostResourceSample sample, bool inCombat)
    {
        // Heartbeats arrive on the pipe reader while the ignore button runs on Dalamud's
        // framework thread; one lock keeps countdown and ignore transitions atomic.
        lock (syncRoot)
        {
            lastSample = sample;
            peakPrivateBytes = Math.Max(peakPrivateBytes, sample.PrivateBytes);
            if (ignored)
            {
                return SetSnapshot(
                    HostMemoryProtectionState.Ignored,
                    "Automatic memory recovery is ignored for the current Host session.",
                    shouldRecycle: false);
            }

            if (sample.PrivateBytes < AutomaticRecycleBytes)
            {
                thresholdSince = null;
                emergencyCountdownEndsAt = null;
                return SetSnapshot(
                    HostMemoryProtectionState.Normal,
                    "Shared Host memory is below the automatic protection threshold.",
                    shouldRecycle: false);
            }

            if (thresholdSince is null)
            {
                thresholdSince = sample.Timestamp;
                breachCount++;
                lastBreachAt = sample.Timestamp;
            }

            var lowSystemMemory = sample.AvailablePhysicalMemoryBytes > 0 &&
                                  sample.AvailablePhysicalMemoryBytes < LowAvailableMemoryBytes;
            var emergency = sample.PrivateBytes >= EmergencyRecycleBytes || lowSystemMemory;
            if (emergency)
            {
                emergencyCountdownEndsAt ??= sample.Timestamp + EmergencyCountdown;
                var shouldRecycle = sample.Timestamp >= emergencyCountdownEndsAt.Value;
                return SetSnapshot(
                    HostMemoryProtectionState.EmergencyCountdown,
                    lowSystemMemory
                        ? "System memory is low while the shared Host is above 3 GiB."
                        : "Shared Host private memory reached the 4 GiB emergency threshold.",
                    shouldRecycle);
            }

            emergencyCountdownEndsAt = null;
            if (sample.Timestamp - thresholdSince.Value < SustainedLimitDuration)
            {
                return SetSnapshot(
                    HostMemoryProtectionState.Monitoring,
                    "Shared Host private memory must remain above 3 GiB for 15 seconds.",
                    shouldRecycle: false);
            }

            if (inCombat)
            {
                return SetSnapshot(
                    HostMemoryProtectionState.DeferredForCombat,
                    "Automatic recovery is waiting for combat to end.",
                    shouldRecycle: false);
            }

            return SetSnapshot(
                HostMemoryProtectionState.Monitoring,
                "Shared Host private memory remained above 3 GiB outside combat.",
                shouldRecycle: true);
        }
    }

    public void IgnoreCurrentSession()
    {
        lock (syncRoot)
        {
            ignored = true;
            emergencyCountdownEndsAt = null;
            _ = SetSnapshot(
                HostMemoryProtectionState.Ignored,
                "Automatic memory recovery is ignored for the current Host session.",
                shouldRecycle: false);
        }
    }

    public void ResetForNewSession()
    {
        lock (syncRoot)
        {
            ignored = false;
            thresholdSince = null;
            emergencyCountdownEndsAt = null;
            snapshot = new HostMemoryProtectionSnapshot(
                HostMemoryProtectionState.Normal,
                0,
                0,
                0,
                null,
                null,
                "Shared Host memory is below the automatic protection threshold.")
            {
                BreachCount = breachCount,
                LastBreachAt = lastBreachAt,
                PeakPrivateBytes = peakPrivateBytes,
            };
        }
    }

    public void MarkRecycling(string detail)
    {
        lock (syncRoot)
        {
            snapshot = CreateSnapshot(HostMemoryProtectionState.Recycling, detail);
        }
    }

    public void MarkCircuitOpen(string detail)
    {
        lock (syncRoot)
        {
            snapshot = CreateSnapshot(HostMemoryProtectionState.CircuitOpen, detail);
        }
    }

    private HostMemoryProtectionObservation SetSnapshot(
        HostMemoryProtectionState state,
        string detail,
        bool shouldRecycle)
    {
        var previousState = snapshot.State;
        snapshot = CreateSnapshot(state, detail);
        return new HostMemoryProtectionObservation(
            snapshot,
            shouldRecycle,
            previousState != state);
    }

    private HostMemoryProtectionSnapshot CreateSnapshot(
        HostMemoryProtectionState state,
        string detail)
        => new(
            state,
            lastSample.WorkingSetBytes,
            lastSample.PrivateBytes,
            lastSample.AvailablePhysicalMemoryBytes,
            thresholdSince,
            emergencyCountdownEndsAt,
            detail)
        {
            BreachCount = breachCount,
            LastBreachAt = lastBreachAt,
            PeakPrivateBytes = peakPrivateBytes,
        };
}

// Decides which protection changes the player is told about. Memory that hovers around a limit
// changes state every second or so, and each change used to raise a notice and reopen the status
// window in the middle of a fight.
internal sealed class HostMemoryProtectionNotices
{
    internal static readonly TimeSpan RepeatInterval = TimeSpan.FromMinutes(5);

    // Shorter, because this notice is the player's only chance to keep the Host from restarting.
    internal static readonly TimeSpan EmergencyRepeatInterval = TimeSpan.FromMinutes(1);

    private readonly Dictionary<HostMemoryProtectionState, DateTimeOffset> lastShown = [];

    public bool ShouldShow(HostMemoryProtectionState state, bool inCombat, DateTimeOffset now)
    {
        switch (state)
        {
            case HostMemoryProtectionState.Normal:
            case HostMemoryProtectionState.Disabled:
            // Nothing happens to the Host yet; if it lasts, DeferredForCombat follows in 15 seconds.
            case HostMemoryProtectionState.Monitoring when inCombat:
                return false;
            // The Host really restarts or stops, or the player just pressed the button.
            case HostMemoryProtectionState.Recycling:
            case HostMemoryProtectionState.Ignored:
            case HostMemoryProtectionState.CircuitOpen:
                return true;
        }

        var interval = state == HostMemoryProtectionState.EmergencyCountdown ? EmergencyRepeatInterval : RepeatInterval;
        if (lastShown.TryGetValue(state, out var shownAt) && now - shownAt < interval) return false;
        lastShown[state] = now;
        return true;
    }
}

internal sealed record HostMemoryProtectionObservation(
    HostMemoryProtectionSnapshot Snapshot,
    bool ShouldRecycle,
    bool StateChanged);

public sealed class HostMemoryProtectionEventArgs(
    HostMemoryProtectionSnapshot snapshot) : EventArgs
{
    public HostMemoryProtectionSnapshot Snapshot { get; } = snapshot;
}
