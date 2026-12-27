namespace DalamudActCompat.Audio;

/// <summary>One rendered utterance: PCM from Windows, or MP3 when DACT spoke the voice itself.</summary>
internal sealed record RenderedSpeech(PcmAudioBuffer? Pcm, byte[]? Mp3);

/// <summary>
/// Renders the voice picked in the Windows voice list. Some of those voices are not offline at all:
/// NaturalVoiceSAPIAdapter lists Microsoft Edge's online voices there. Microsoft changes the handshake
/// now and then, and an adapter that has not been updated is refused ("Invalid HTTP status.") on every
/// callout. DACT speaks the same voice with its own handshake then: the text already goes to that same
/// service, so this is not the backup engine the fallback switch is about.
/// </summary>
internal sealed class WindowsVoiceRenderer(
    Func<string, AudioSettings, CancellationToken, Task<PcmAudioBuffer?>> speakWithWindows,
    Func<string, string, int, AudioSettings, CancellationToken, Task<byte[]>> speakWithEdge,
    Action<string>? log = null)
{
    // The adapter's voice ids end in Edge-zh-CN-YunxiaNeural or Azure-zh-CN-YunxiaNeural.
    private const string AdapterVoices = @"\TokenEnums\NaturalVoiceEnumerator\";
    private const string EdgePrefix = "Edge-";
    private const string AzurePrefix = "Azure-";

    // All Edge voices share the adapter's handshake, and an update needs a game restart because the
    // game holds its DLL. Trying it again would only delay every callout by one more refused request.
    private volatile bool adapterRefused;

    public async Task<RenderedSpeech> RenderAsync(string text, AudioSettings settings, CancellationToken cancellationToken)
    {
        var edgeVoice = GetEdgeVoice(settings.NativeVoiceId);
        var adapterError = "no audio";
        if (edgeVoice is null || !adapterRefused)
        {
            try
            {
                var pcm = await speakWithWindows(text, settings, cancellationToken).ConfigureAwait(false);
                // Newer adapters report a dropped connection as silence instead of an error.
                if (pcm is not null || edgeVoice is null)
                {
                    return new RenderedSpeech(pcm, null);
                }
            }
            catch (Exception ex) when (edgeVoice is not null && ex is not OperationCanceledException)
            {
                adapterError = ex.GetBaseException().Message;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var mp3 = await speakWithEdge(text, edgeVoice, ToEdgeSpeed(settings.NativeTtsRate), settings, cancellationToken)
            .ConfigureAwait(false);
        // Only when DACT can speak the voice: without a network both fail, and that says nothing about the adapter.
        if (mp3.Length > 0 && !adapterRefused)
        {
            adapterRefused = true;
            log?.Invoke($"[Audio] The installed online voice engine failed ({adapterError}). DACT speaks {edgeVoice} itself until it is restarted.");
        }

        return new RenderedSpeech(null, mp3);
    }

    /// <summary>True for a voice in the Windows list that cannot speak without a network.</summary>
    internal static bool NeedsNetwork(string? voiceId)
        => GetAdapterVoice(voiceId) is { } name
            && (name.StartsWith(EdgePrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(AzurePrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The Edge voice name behind a Windows voice, or null. Azure voices use the player's own key and stay with the adapter.</summary>
    internal static string? GetEdgeVoice(string? voiceId)
        => GetAdapterVoice(voiceId) is { } name
            && name.StartsWith(EdgePrefix, StringComparison.OrdinalIgnoreCase)
            && name.Length > EdgePrefix.Length
                ? name[EdgePrefix.Length..]
                : null;

    // The adapter's own scale (20 % a step up, 6.7 % a step down), so the voice keeps the pace the player set.
    internal static int ToEdgeSpeed(int sapiRate)
        => 100 + (sapiRate >= 0 ? sapiRate * 20 : sapiRate * 20 / 3);

    private static string? GetAdapterVoice(string? voiceId)
    {
        var start = voiceId?.IndexOf(AdapterVoices, StringComparison.OrdinalIgnoreCase) ?? -1;
        return start < 0 ? null : voiceId![(start + AdapterVoices.Length)..];
    }
}
