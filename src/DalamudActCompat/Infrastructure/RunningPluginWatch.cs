using Dalamud.Plugin;

namespace DalamudActCompat.Infrastructure;

// Tells whether some other plugin is installed and running. Meant to be asked every frame: plugins
// finish loading after DACT and can be switched on or off at any time, so it keeps looking, but
// goes through the list at most once per interval.
internal sealed class RunningPluginWatch(IDalamudPluginInterface pluginInterface, Func<IExposedPlugin, bool> matches, Func<long>? clock = null)
{
    internal const long IntervalMilliseconds = 5000;
    private readonly Func<long> milliseconds = clock ?? (() => Environment.TickCount64);
    private long? nextCheck;
    private bool running;

    public bool Running()
    {
        var now = milliseconds();
        if (now < nextCheck) return running;
        nextCheck = now + IntervalMilliseconds;
        try
        {
            running = pluginInterface.InstalledPlugins.Any(plugin => plugin.IsLoaded && matches(plugin));
        }
        catch (Exception)
        {
            // Dalamud can refuse the list while plugins are being loaded or removed; the last answer
            // stands until the next check.
        }
        return running;
    }
}
