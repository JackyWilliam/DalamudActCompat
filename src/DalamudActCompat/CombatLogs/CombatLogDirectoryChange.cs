using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Parser;

namespace DalamudActCompat.CombatLogs;

internal enum CombatLogChangeStep
{
    Busy,
    Unusable,
    AlreadyInUse,
    NotSaved,
    SavedForNextStart,
    Restarting,
    Changed,
    ParserNotBack,
    AccessEnded,
    Cancelled,
    Unloading,
    RestartFailed,
}

// Detail is the system's own message for a folder that cannot be used.
internal readonly record struct CombatLogChangeReport(CombatLogChangeStep Step, string? Detail = null);

// Checks whether a folder can take the logs, creating it if needed.
internal delegate bool PrepareLogFolder(string requested, out string normalized, out string error);

// Decides in which order a new log folder is checked, saved and taken into use, and how that ended.
// The parser only opens its file when it starts, so a running one has to restart.
internal sealed class CombatLogDirectoryChange(
    CombatLogDirectory directory,
    PrepareLogFolder prepareFolder,
    ActiveParserRestart parserRestart,
    Func<Func<Task>, Action?, Task?> startInBackground,
    Func<CancellationToken> currentSession,
    PluginLogger logger)
{
    private int inProgress;

    public void Apply(string requestedDirectory, Action<CombatLogChangeReport> report)
    {
        // Keep ownership through restart completion so older requests cannot report over a newer selection.
        if (Interlocked.CompareExchange(ref inProgress, 1, 0) != 0)
        {
            report(new(CombatLogChangeStep.Busy));
            return;
        }
        var handedOff = false;
        try
        {
            handedOff = SaveAndStartRestart(requestedDirectory, report);
        }
        finally
        {
            if (!handedOff) Interlocked.Exchange(ref inProgress, 0);
        }
    }

    // Returns whether a restart now owns the change and will release it.
    private bool SaveAndStartRestart(string requestedDirectory, Action<CombatLogChangeReport> report)
    {
        if (!prepareFolder(requestedDirectory, out var newDirectory, out var error))
        {
            report(new(CombatLogChangeStep.Unusable, error));
            return false;
        }

        var previousDirectory = directory.Saved;
        if (IsSameFolder(previousDirectory, newDirectory))
        {
            // Choosing it again is how the player retries after a restart that failed.
            if (!parserRestart.ParserFailed && IsSameFolder(directory.Active, newDirectory))
            {
                report(new(CombatLogChangeStep.AlreadyInUse));
                return false;
            }
        }
        else
        {
            if (!directory.TrySave(newDirectory))
            {
                report(new(CombatLogChangeStep.NotSaved));
                return false;
            }

            // Existing logs belong to the user and may still be needed for an upload, so a
            // directory switch changes only future writes and never migrates or removes files.
            logger.Information(
                $"FFLogs upload log directory changed from '{previousDirectory}' to '{newDirectory}'. " +
                "Existing log files were left in place.");
        }

        if (!parserRestart.IsNeeded)
        {
            report(new(CombatLogChangeStep.SavedForNextStart));
            return false;
        }

        report(new(CombatLogChangeStep.Restarting));
        var started = false;
        var session = currentSession();
        var operation = startInBackground(async () =>
        {
            started = true;
            var restart = await parserRestart.RunAsync(session).ConfigureAwait(false);
            if (restart.Ending == ParserRestartEnding.Failed)
            {
                logger.Error(restart.Problem!, "Parser restart after changing the FFLogs upload log directory failed.");
            }
            report(new(StepAfter(restart)));
        }, () =>
        {
            try
            {
                if (!started) report(new(CombatLogChangeStep.Cancelled));
            }
            finally { Interlocked.Exchange(ref inProgress, 0); }
        });
        if (operation is null)
        {
            report(new(CombatLogChangeStep.Unloading));
            return false;
        }
        // The tracked task owns admission until success, failure, or a skipped restart.
        return true;
    }

    private static CombatLogChangeStep StepAfter(ParserRestartOutcome restart) => restart.Ending switch
    {
        ParserRestartEnding.Finished when restart.Status is { State: ParserState.Running } => CombatLogChangeStep.Changed,
        ParserRestartEnding.Finished => CombatLogChangeStep.ParserNotBack,
        ParserRestartEnding.NotNeeded => CombatLogChangeStep.SavedForNextStart,
        ParserRestartEnding.AccessEnded => CombatLogChangeStep.AccessEnded,
        ParserRestartEnding.Cancelled => CombatLogChangeStep.Cancelled,
        _ => CombatLogChangeStep.RestartFailed,
    };

    private static bool IsSameFolder(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
