using DalamudActCompat.Plugin;

namespace DalamudActCompat.UI;

/// <summary>
/// Whether the result of an import or removal still shows on the Extensions page. Good news needs no
/// answer and goes away by itself. Everything else stays: a failure until the player has read why, a
/// permission question until it is answered, and a step that is still running until it is done.
/// </summary>
internal sealed class InstallNotice
{
    // Long enough to read the plugin's name and the line below it.
    internal const double StaySeconds = 5;

    private ThirdPartyPluginInstallStatus? current;
    private double since;

    /// <param name="now">Any clock in seconds. It starts when the player can see the notice, so one
    /// that came while the page was closed is not missed.</param>
    public bool Shows(ThirdPartyPluginInstallStatus status, double now)
    {
        if (!ReferenceEquals(status, current))
        {
            current = status;
            since = now;
        }

        return status.State switch
        {
            ThirdPartyPluginInstallState.Idle => false,
            ThirdPartyPluginInstallState.Ready or ThirdPartyPluginInstallState.Removed => now - since < StaySeconds,
            _ => true,
        };
    }
}
