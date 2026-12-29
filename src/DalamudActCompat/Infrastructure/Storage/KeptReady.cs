namespace DalamudActCompat.Infrastructure.Storage;

/// <summary>
/// Something read from disk, kept ready for a window that asks for it on every frame. Reading
/// anew for each frame cost a quarter of the player's frame rate on the main page.
/// </summary>
/// <param name="read">Also runs on a background thread, and has to answer a disk failure itself.</param>
/// <param name="version">Changes when DACT itself changed what is on disk; the next reader then waits for a fresh read.</param>
/// <param name="refreshInterval">How old a change that DACT did not make itself may get while a window keeps asking.</param>
internal sealed class KeptReady<TValue, TVersion>(
    Func<TValue> read,
    Func<TVersion> version,
    TimeProvider time,
    TimeSpan refreshInterval)
    where TValue : class
{
    private readonly object sync = new();
    private TValue? value;
    private TVersion? readFor;
    private long readAt;
    private long askedAt;
    private int stored;
    private Task refresh = Task.CompletedTask;

    /// <summary>The background read in progress, for tests that have to wait for it.</summary>
    internal Task Refreshing
    {
        get { lock (sync) return refresh; }
    }

    public TValue Read()
    {
        lock (sync)
        {
            var wanted = version();
            var now = time.GetTimestamp();
            // Nobody asked for a while: the window was closed and is being opened again, and
            // must not show what was true when it was closed.
            var reopened = time.GetElapsedTime(askedAt, now) >= refreshInterval;
            askedAt = now;
            if (value is null || reopened || !EqualityComparer<TVersion>.Default.Equals(readFor, wanted))
            {
                // Rare, and the old state must not be shown, so this one waits for the disk.
                Store(read(), wanted, now);
            }
            else if (refresh.IsCompleted && time.GetElapsedTime(readAt, now) >= refreshInterval)
            {
                var startedAfter = stored;
                refresh = Task.Run(() => Refresh(startedAfter, wanted));
            }

            return value!;
        }
    }

    private void Refresh(int startedAfter, TVersion startedFor)
    {
        var found = read();
        lock (sync)
        {
            // A read that waited for the disk meanwhile is newer than this one.
            if (stored == startedAfter) Store(found, startedFor, time.GetTimestamp());
        }
    }

    private void Store(TValue found, TVersion foundFor, long at)
    {
        value = found;
        readFor = foundFor;
        readAt = at;
        stored++;
    }
}
