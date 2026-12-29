using DalamudActCompat.Parser;

namespace DalamudActCompat.Compatibility.PluginHost;

public sealed record BundledPluginInstallOutcome(
    bool RuntimeReady,
    string? RuntimeWarning,
    bool ParserNeedsRestart = false,
    bool HostNeedsRestart = false)
{
    public static BundledPluginInstallOutcome Ready { get; } = new(true, null);

    public static BundledPluginInstallOutcome RuntimeRecoveryPending(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var failures = exception is AggregateException aggregate
            ? aggregate.Flatten().InnerExceptions
            : (IReadOnlyCollection<Exception>)[exception];
        // Kept apart because each needs its own step from the player, and naming one must not
        // hide the other.
        return new(
            false,
            exception.GetBaseException().Message,
            failures.Any(static failure => failure is ParserRecoveryException),
            failures.Any(static failure => failure is not ParserRecoveryException));
    }
}
