using Dalamud.Plugin;

namespace DalamudActCompat.Infrastructure;

// Recognizes plugins from AlmondPlugins (https://www.256663.xyz/); running one unlocks the
// 千禧粉梦 skin.
internal static class AlmondPluginDetector
{
    internal static bool IsAlmond(IExposedPlugin plugin)
        => IsAlmond(plugin.Manifest.Author, plugin.Manifest.RepoUrl, plugin.Manifest.InstalledFromUrl);

    // The name alone cannot tell: AlmondPlugins also ships Chinese builds of BossMod Reborn and
    // Rotation Solver under the original plugins' internal names. The author covers local builds,
    // the addresses cover packages that kept the original author.
    internal static bool IsAlmond(string? author, string? repository, string? installedFrom)
        => Has(author, "AlmondCookie") || IsAlmondAddress(repository) || IsAlmondAddress(installedFrom);

    private static bool IsAlmondAddress(string? address)
        => Has(address, "hyirax/AlmondPlugins") || Has(address, "chainya/almond-plugins-cn");

    private static bool Has(string? value, string part)
        => value?.Contains(part, StringComparison.OrdinalIgnoreCase) == true;
}
