using Dalamud.Interface;
using Dalamud.Plugin;

namespace DalamudActCompat.Infrastructure;

// Finds another plugin the player installed and opens its window.
internal sealed class OtherPlugins(IDalamudPluginInterface pluginInterface, Action<string> warn)
{
    // By its internal name or by the name players see. A plugin whose internal name clashed with
    // somebody else's had to change it (探路者 did twice in one night, 2026-12-31) and kept the
    // other; one that only shares the internal name shows itself under a name of its own.
    public static bool Is(IExposedPlugin installed, string plugin) => installed.InternalName == plugin || installed.Name == plugin;

    public void Open(string name)
    {
        try
        {
            var plugin = pluginInterface.InstalledPlugins.FirstOrDefault(plugin => Is(plugin, name) && plugin.IsLoaded);
            if (plugin is { HasConfigUi: true }) plugin.OpenConfigUi();
            else if (plugin is { HasMainUi: true }) plugin.OpenMainUi();
            // A fork that works the same goes by another name, but the installer still leads to it.
            else pluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, name);
        }
        catch (Exception exception)
        {
            // This runs the other plugin's own code, whose failure must not break our window.
            warn($"The window of {name} could not be opened: {exception.Message}");
        }
    }
}
