using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Infrastructure.Processes;

// Unload has a single chance to end what DACT started. A part that fails to shut down is logged
// and the parts after it still get their turn; otherwise the Host processes, which are ended last,
// would survive and keep their files in use.
internal sealed class ShutdownSteps(PluginLogger logger)
{
    public void Run(string part, Action shutDown)
    {
        try
        {
            shutDown();
        }
        catch (Exception ex)
        {
            Report(ex, part);
        }
    }

    public async Task RunAsync(string part, Func<Task> shutDown)
    {
        try
        {
            await shutDown().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Report(ex, part);
        }
    }

    private void Report(Exception ex, string part) => logger.Error(ex, $"{part} failed during shutdown.");
}
