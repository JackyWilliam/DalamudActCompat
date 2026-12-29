using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Infrastructure.Processes;
using DalamudActCompat.Parser;
using DalamudActCompat.Protocol;

namespace DalamudActCompat.Plugin;

internal readonly record struct GameRegionRefreshResult(HostGameRegion Region, bool ParserIsBack, bool HostsAreBack);

// Puts a saved game region to use: the parser and the running Hosts only read it when they start, so
// they restart one after the other, and the player is told how that went.
internal sealed class GameRegionRefresh(
    Func<GameRegionSelection> current,
    ActiveParserRestart parserRestart,
    Func<CancellationToken, Task<HostReconnectResult>> reconnectHosts,
    Func<bool> accessAllowed,
    Func<CancellationToken> currentSession,
    Func<GameRegionRefreshResult, Task> report,
    PluginLogger logger)
{
    public async Task RunAsync(GameRegionSelection requested)
    {
        if (!accessAllowed())
        {
            return;
        }
        var session = currentSession();
        var restart = parserRestart.IsNeeded
            ? await parserRestart.RunAsync(session).ConfigureAwait(false)
            : new ParserRestartOutcome(ParserRestartEnding.NotNeeded);
        if (restart.Ending is ParserRestartEnding.AccessEnded or ParserRestartEnding.Cancelled)
        {
            return;
        }
        // Nothing restarts the parser or a Host afterwards, so one that fails or uses up its time
        // must neither keep the others down nor go unmentioned.
        if (restart.Problem is { } problem)
        {
            logger.Warning($"The parser did not come back after the game region switch: {new ParserRecoveryException(problem)}");
        }

        var hosts = await reconnectHosts(session).ConfigureAwait(false);
        if (hosts == HostReconnectResult.AccessEnded)
        {
            return;
        }

        // The region in use by now, which is not the requested one when the player chose again meanwhile.
        await report(new(current().EffectiveRegion, restart.Problem is null, hosts == HostReconnectResult.AllBack)).ConfigureAwait(false);

        if (requested.Mode != current().Mode)
        {
            logger.Information(
                "A newer game-region selection superseded this refresh; the latest selection will own the final restart.");
        }
    }
}
