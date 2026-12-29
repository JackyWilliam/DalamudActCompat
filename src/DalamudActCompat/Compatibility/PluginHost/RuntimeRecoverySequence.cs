using DalamudActCompat.Parser;

namespace DalamudActCompat.Compatibility.PluginHost;

// Brings back the components a maintenance operation paused. Each one owns its deadline: a
// component that fails or uses its whole window must not leave another one stopped, because
// nothing restarts a maintenance-stopped component automatically.
internal sealed class RuntimeRecoverySequence(
    Func<bool> mayRestore,
    TimeSpan componentTimeout,
    CancellationToken sessionToken,
    CancellationToken shutdownToken = default)
{
    private readonly List<Exception> failures = [];

    internal IReadOnlyList<Exception> Failures => failures;

    internal async Task RestoreAsync(Func<CancellationToken, Task> restore)
    {
        // A ban or sign-out can arrive while the operation still owns the topology lock. No
        // component may start after enforcement began, and a quick re-sign-in must not inherit
        // the old session's restart.
        if (sessionToken.IsCancellationRequested || !mayRestore())
        {
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken, sessionToken);
        deadline.CancelAfter(componentTimeout);
        try
        {
            await restore(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
            // Sign-out owns the final stop; an interrupted restart is not a failure.
        }
        catch (Exception ex)
        {
            failures.Add(ex);
        }
    }

    internal Task RestoreParserAsync(Func<CancellationToken, Task<ParserStatus>> start)
        => RestoreAsync(async token =>
        {
            try
            {
                var status = await start(token).ConfigureAwait(false);
                // Sign-out stops the parser anyway, so how this restart ended no longer matters.
                if (!sessionToken.IsCancellationRequested) ParserRecovery.EnsureResumed(status, token);
            }
            // A missed deadline arrives as a bare cancellation, which no longer says which
            // component is down.
            catch (Exception ex) when (ex is not OperationCanceledException ||
                                       !(sessionToken.IsCancellationRequested || shutdownToken.IsCancellationRequested))
            {
                throw new ParserRecoveryException(ex);
            }
        });
}
