namespace DalamudActCompat.Infrastructure.Processes;

/// <summary>
/// Decides which Hosts receive a combat log line.
/// </summary>
internal sealed class HostLogFeed(ActHostSupervisor shared, ActHostSupervisor generic, HostLogContext context)
{
    public void PublishLive(DateTimeOffset timestamp, string rawLine, string actLine, bool isImport)
    {
        if (!isImport)
        {
            context.Observe(rawLine, actLine);
        }

        shared.PublishLog(timestamp, rawLine, actLine, isImport);
        generic.PublishLog(timestamp, rawLine, actLine, isImport);
    }

    /// <summary>
    /// Sends a line of an old fight to the Host that runs the triggers, and nowhere else.
    /// </summary>
    public void PublishReplay(DateTimeOffset timestamp, string rawLine, string actLine)
    {
        // The generic Host runs plugins the player installed. DACT cannot know which of them
        // upload what they read, and a replayed line looks live to them, so they would send
        // their author's server old fights as new data.
        shared.PublishReplayLog(timestamp, rawLine, actLine);
    }
}
