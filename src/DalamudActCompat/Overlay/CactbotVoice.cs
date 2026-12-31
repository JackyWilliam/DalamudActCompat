using DalamudActCompat.ActRuntime;

namespace DalamudActCompat.Overlay;

// Cactbot speaks from the page that runs its triggers. The timeline-only page does not load them,
// so with nothing else open no call is ever heard, whatever its settings say. A player had turned
// on speech for one set of triggers and took it for a broken setting (反馈 6be9d573, 2026-12-30).
internal static class CactbotVoice
{
    internal static bool IsTimelineAlone(IReadOnlyDictionary<string, HtmlOverlayWindowSettings> overlays)
    {
        return IsOpen(SelfHostedActRuntime.CactbotTimelineOverlayName) &&
               !IsOpen(SelfHostedActRuntime.CactbotAlertsOverlayName) &&
               !IsOpen(SelfHostedActRuntime.CactbotOverlayName);

        bool IsOpen(string name) => overlays.TryGetValue(name, out var settings) && settings.IsVisible;
    }
}
