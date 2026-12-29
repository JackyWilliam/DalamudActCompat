using DalamudActCompat.Core.Interfaces;

namespace DalamudActCompat.Parser;

internal enum ParserRestartEnding
{
    // It was off, or was stopped while the restart waited.
    NotNeeded,
    AccessEnded,
    // The session ended before the restart did.
    Cancelled,
    Finished,
    Failed,
}

// Status is how a finished restart left the parser. Problem says why the parser is not back, and is
// empty when that no longer matters because the session ended.
internal readonly record struct ParserRestartOutcome(ParserRestartEnding Ending, ParserStatus? Status = null, Exception? Problem = null);

// Restarts the parser because something it only reads when it starts has changed. One that is off is
// left alone: it reads the change at its next start.
internal sealed class ActiveParserRestart(
    IParserEngine parser,
    Func<CancellationToken, Task<IDisposable>> waitForTurn,
    Func<bool> accessAllowed,
    TimeSpan deadline)
{
    // A failed one counts: the change may be what it needs to come back.
    public bool IsNeeded => ParserFailed || parser.Status.State is ParserState.Running or ParserState.Initializing;

    public bool ParserFailed => parser.Status.State == ParserState.Faulted;

    public async Task<ParserRestartOutcome> RunAsync(CancellationToken session)
    {
        try
        {
            // Another operation may keep the parser down while it changes its files.
            using var turn = await waitForTurn(session).ConfigureAwait(false);
            // The player cannot cancel it, so a stuck parser must not hold its turn forever. Waiting
            // for another operation is not the parser being stuck and does not count.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(session);
            timeout.CancelAfter(deadline);
            if (!accessAllowed())
            {
                return new(ParserRestartEnding.AccessEnded);
            }
            // Whatever stopped it during the wait wants it to stay down.
            if (!IsNeeded)
            {
                return new(ParserRestartEnding.NotNeeded);
            }
            var status = await parser.RestartAsync(timeout.Token).ConfigureAwait(false);
            return new(ParserRestartEnding.Finished, status, session.IsCancellationRequested ? null : WhyNotBack(status, timeout.Token));
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested)
        {
            return new(ParserRestartEnding.Cancelled);
        }
        catch (Exception ex)
        {
            return new(ParserRestartEnding.Failed, Problem: ex);
        }
    }

    private static Exception? WhyNotBack(ParserStatus status, CancellationToken deadline)
    {
        try
        {
            ParserRecovery.EnsureResumed(status, deadline);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
