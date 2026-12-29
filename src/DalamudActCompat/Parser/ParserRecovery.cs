using DalamudActCompat.Infrastructure.Diagnostics;

namespace DalamudActCompat.Parser;

// Decides whether a parser that was paused for maintenance is back.
internal static class ParserRecovery
{
    // Disabled means the player switched parsing off during the pause: staying off is
    // what they asked for, so it is not a failed recovery.
    internal static bool IsResumed(ParserStatus status)
        => status.State is ParserState.Running or ParserState.Disabled;

    internal static void EnsureResumed(ParserStatus status, CancellationToken cancellationToken)
    {
        if (IsResumed(status))
        {
            return;
        }

        // The engine reports an interrupted start as Stopped. Only the caller knows whether
        // its session or its deadline ended, so hand the cancellation back to it.
        if (status.State == ParserState.Stopped)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        throw new InvalidOperationException(
            $"The parser is {status.State} after its restart: {status.Message} {status.Detail}".TrimEnd());
    }
}

// Nothing restarts the parser on its own, so the player has to be told what to do.
internal sealed class ParserRecoveryException(Exception cause)
    : Exception(FailureText.ParserNotBack, cause)
{
    // The player is shown the base exception's message; the cause is for the log.
    public override Exception GetBaseException() => this;
}
