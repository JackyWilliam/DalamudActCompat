using System.Runtime.ExceptionServices;
using DalamudActCompat.Infrastructure.Diagnostics;
using DalamudActCompat.Parser;

namespace DalamudActCompat.Compatibility.PluginHost;

internal static class BundledPluginInstallCoordinator
{
    public static async Task ExecuteAsync(
        bool hostWasRunning,
        bool parserWasRunning,
        Func<CancellationToken, Task> stopHost,
        Func<CancellationToken, Task> stopParser,
        Func<CancellationToken, Task> install,
        Func<CancellationToken, Task> startHost,
        Func<CancellationToken, Task<ParserStatus>> startParser,
        Func<bool> shouldResume,
        CancellationToken cancellationToken,
        TimeSpan resumeTimeout,
        CancellationToken resumeCancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stopHost);
        ArgumentNullException.ThrowIfNull(stopParser);
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(startHost);
        ArgumentNullException.ThrowIfNull(startParser);
        ArgumentNullException.ThrowIfNull(shouldResume);

        Exception? operationFailure = null;
        var hostPauseAttempted = false;
        var parserPauseAttempted = false;
        try
        {
            if (hostWasRunning)
            {
                hostPauseAttempted = true;
                await stopHost(cancellationToken).ConfigureAwait(false);
            }

            if (parserWasRunning)
            {
                parserPauseAttempted = true;
                await stopParser(cancellationToken).ConfigureAwait(false);
            }

            await install(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            operationFailure = ex;
        }

        // resumeCancellationToken ends with the sign-in session that started the install,
        // so a sign-out (or a quick re-sign-in) cannot be followed by this old resume.
        // Authorization can also end while the Host restarts; the sequence checks again
        // before the parser.
        var recovery = new RuntimeRecoverySequence(shouldResume, resumeTimeout, resumeCancellationToken);
        if (hostPauseAttempted)
        {
            await recovery.RestoreAsync(startHost).ConfigureAwait(false);
        }
        if (parserPauseAttempted)
        {
            await recovery.RestoreParserAsync(startParser).ConfigureAwait(false);
        }
        var resumeFailures = recovery.Failures;

        if (operationFailure is not null && resumeFailures.Count > 0)
        {
            throw new AggregateException(
                FailureText.InstallAndRecovery,
                operationFailure,
                RuntimeRecoveryException.For(resumeFailures));
        }

        if (operationFailure is not null)
        {
            ExceptionDispatchInfo.Capture(operationFailure).Throw();
        }

        if (resumeFailures.Count > 0)
        {
            throw new AggregateException(
                FailureText.InstallRecovery,
                resumeFailures);
        }
    }
}
