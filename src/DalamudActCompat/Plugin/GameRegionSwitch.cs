using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Plugin;

// Takes the game region the player chose: saves it and has it put to use in the background, because
// that restarts the parser and the Hosts and must not stall the game.
internal sealed class GameRegionSwitch(
    Func<GameRegionSelection> current,
    Action<GameRegionMode> save,
    Func<GameRegionSelection, Task> refresh,
    Func<Func<Task>, Action?, Task?> startInBackground,
    PluginLogger logger)
{
    public void Choose(GameRegionMode mode)
    {
        if (current().Mode == mode)
        {
            return;
        }

        save(mode);
        var selection = current();
        logger.Information(
            $"Game region mode changed: mode={selection.Mode}, detected={selection.DetectedRegion}, " +
            $"effective={selection.EffectiveRegion}, nativeLanguageCode={selection.NativeClientLanguageCode?.ToString() ?? "unknown"}, " +
            $"language={selection.ClientLanguage}.");
        startInBackground(() => refresh(selection), null);
    }
}
