using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.Compatibility.PluginHost;

/// <summary>
/// The installed extensions, ready for a page that asks on every frame. Looking them up opens
/// every manifest and DLL on disk.
/// </summary>
internal sealed class InstalledPluginCatalog(
    Func<IReadOnlyList<InstalledActPlugin>> scan,
    Func<InstalledPluginCatalogVersion> currentVersion,
    Func<string, bool> isDisabled,
    TimeProvider time)
{
    // Only for changes DACT did not make itself: a folder deleted in Explorer, or an extension
    // that updated its own DLL. DACT's own changes come with a new version and show at once.
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly KeptReady<IReadOnlyList<InstalledActPlugin>, InstalledPluginCatalogVersion> onDisk =
        new(scan, currentVersion, time, RefreshInterval);
    private readonly object sync = new();
    private IReadOnlyList<InstalledActPlugin>? switchedFrom;
    private IReadOnlyList<InstalledActPlugin> switched = [];

    internal Task Refreshing => onDisk.Refreshing;

    public IReadOnlyList<InstalledActPlugin> Read()
    {
        var found = onDisk.Read();
        lock (sync)
        {
            // A switch on the extensions page has to answer in the same frame, and it changes no
            // file. The same list is handed out again while nothing changed.
            if (!ReferenceEquals(found, switchedFrom) || switched.Any(plugin => plugin.Enabled == isDisabled(plugin.Manifest.Id)))
            {
                switchedFrom = found;
                switched = found.All(plugin => plugin.Enabled != isDisabled(plugin.Manifest.Id))
                    ? found
                    : found.Select(plugin => plugin with { Enabled = !isDisabled(plugin.Manifest.Id) }).ToArray();
            }

            return switched;
        }
    }
}

/// <summary>What DACT itself changed: the folder in use, and how often it installed or removed something there.</summary>
internal readonly record struct InstalledPluginCatalogVersion(string Directory, int PackageChanges);
