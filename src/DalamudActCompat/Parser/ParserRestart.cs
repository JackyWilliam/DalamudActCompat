using DalamudActCompat.Core.Interfaces;
using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Parser;

// Both restarts look alike but must not be swapped: a changed setting must not bring back a
// parser that the player stopped.
// Both wait their turn, because an install or a cloud operation keeps the parser down while it
// changes the files the parser would open. A sign-out or unload ends the session and the wait.
internal sealed class ParserRestart(
    IParserEngine parser,
    Func<CancellationToken, Task<IDisposable>> waitForTurn,
    Func<CancellationToken> currentSession,
    PluginLogger logger)
{
    // The player asked for it, so it also starts a parser that is not running.
    public async Task RestartAsync()
    {
        var session = currentSession();
        try
        {
            using var turn = await waitForTurn(session).ConfigureAwait(false);
            // The player cannot cancel it, so a stuck parser must not hold it forever. Waiting for
            // another operation is not the parser being stuck and does not count.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(session);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var status = await parser.RestartAsync(timeout.Token).ConfigureAwait(false);
            // A start that fails or runs out of time ends in a state, not in an exception.
            ParserRecovery.EnsureResumed(status, timeout.Token);
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested)
        {
            // Signed out or unloading: the parser has to stay down.
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Parser restart failed.");
        }
    }

    // For a changed setting. A stopped parser stays as the player left it and reads the setting
    // at its next start. Returns whether a restart left the parser running, because only then can
    // the caller reopen what the restart closed. Switched off meanwhile is no failure, but not running.
    public async Task<bool> RestartForSettingAsync()
    {
        // Asked before the wait as well: whoever has stopped the parser starts it with the new setting.
        if (!MayUseOldSetting)
        {
            return false;
        }

        var session = currentSession();
        try
        {
            using var turn = await waitForTurn(session).ConfigureAwait(false);
            if (!MayUseOldSetting)
            {
                return false;
            }

            var status = await parser.RestartAsync(session).ConfigureAwait(false);
            return status.State == ParserState.Running;
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested)
        {
            return false;
        }
    }

    // One that is starting may have read the setting before it changed. Its restart waits for that start.
    private bool MayUseOldSetting => parser.Status.State is ParserState.Running or ParserState.Initializing;
}
