using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using DalamudActCompat.Audio;
using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Plugin;

// Every line DACT speaks, sent on to other plugins as a message (text, source), so one that moves
// or draws can act on the same callouts the player hears. Read-only: a listener cannot change,
// delay or stop the speech, and nothing is sent back.
// Source is the one DACT's own audio page shows: "game-side-act" (cactbot), "triggernometry",
// "postnamazu", "generic", "matcha", "command", "ui-test" and "dact".
// The line goes out even when all speech is muted: muting is about the player's ears.
// It can arrive on any thread. Before sign-in and Discord binding, or while banned, nothing is
// sent, the same as DACT's other features.
internal sealed class CalloutIpc : IDisposable
{
    internal const string SpokenName = "DalamudActCompat.Callouts.Spoken";

    private readonly ICallGateProvider<string, string, object> spoken;
    private readonly NativeAudioManager audio;
    private readonly Func<bool> isAccessAllowed;
    private readonly PluginLogger? logger;

    public CalloutIpc(IDalamudPluginInterface pluginInterface, NativeAudioManager audio, Func<bool> isAccessAllowed, PluginLogger? logger)
    {
        this.audio = audio;
        this.isAccessAllowed = isAccessAllowed;
        this.logger = logger;
        spoken = pluginInterface.GetIpcProvider<string, string, object>(SpokenName);
        audio.SpeechRequested += OnSpeechRequested;
    }

    public void Dispose() => audio.SpeechRequested -= OnSpeechRequested;

    private void OnSpeechRequested(string text, string source)
    {
        try
        {
            if (isAccessAllowed()) spoken.SendMessage(text, source);
        }
        catch (Exception ex)
        {
            // Someone else's listener failing must never cost the player a callout.
            logger?.Warning($"A plugin listening to callouts failed: {ex.GetBaseException().Message}");
        }
    }
}
