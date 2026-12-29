using DalamudActCompat.Infrastructure.Diagnostics;
using DalamudActCompat.Parser;

namespace DalamudActCompat.Compatibility.PluginHost;

// Nothing restarts what a maintenance operation could not bring back, so the player is told which
// restart to click, once, however many parts failed. Why they failed is for the log.
internal sealed class RuntimeRecoveryException : Exception
{
    private RuntimeRecoveryException(string instruction, IReadOnlyList<Exception> failures)
        : base(instruction, failures.Count == 1 ? failures[0] : new AggregateException(failures))
    {
    }

    // The player is shown the base exception's message.
    public override Exception GetBaseException() => this;

    internal static Exception For(IReadOnlyList<Exception> failures)
    {
        var parserIsDown = failures.Any(static failure => failure is ParserRecoveryException);
        // A parser that is down on its own already says what to do.
        if (parserIsDown && failures.Count == 1)
        {
            return failures[0];
        }

        return new RuntimeRecoveryException(
            parserIsDown ? FailureText.ParserAndHostsNotBack : FailureText.HostsNotBack, failures);
    }
}
