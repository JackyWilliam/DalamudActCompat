namespace DalamudActCompat.Audio;

public enum TtsBackendMode
{
    // Automatic priority: healthy modern EdgeTTS.Dalamud -> DACT Built-in Edge Neural TTS (v2)
    // -> External ACT.FoxTTS -> Native Windows SAPI/OneCore TTS.
    Auto = 0,
    // Route TTS through EdgeTTS.Dalamud Dalamud IPC.
    EdgeTtsDalamud = 1,
    // Route TTS through DACT's built-in Windows SAPI/OneCore synthesizer + independent WASAPI output device.
    NativeWindows = 2,
    // Route TTS through the isolated external Host ACT.FoxTTS plugin.
    ExternalFoxTts = 3,
    // Route TTS through DACT's built-in Microsoft Edge Neural TTS (v2 protocol + cache + WASAPI device routing).
    NativeEdgeNeural = 4,
}

public enum TtsQueuePolicy
{
    // Speak utterances in order on a bounded queue.
    Queue = 0,
    // Cancel the current utterance immediately and speak the newest callout.
    Interrupt = 1,
    // Allow overlapping native TTS utterances up to a bounded channel limit.
    Overlap = 2,
}

public sealed class AudioSettings
{
    public const int DefaultMaxQueueLength = 16;

    // Until now every callout went to ACT.FoxTTS in the Host and stayed silent when FoxTTS was
    // off. Defaulting to FoxTTS with no fallback keeps exactly that: the other engines (the
    // built-in Edge voice sends the callout text to Microsoft) are used only once a user
    // picks one, or picks Auto, on the audio page.
    public TtsBackendMode TtsBackend { get; set; } = TtsBackendMode.ExternalFoxTts;

    public bool AllowFallback { get; set; }

    public bool MuteAllTts { get; set; }

    public bool MuteAllSounds { get; set; }

    // Empty string selects the Windows default multimedia render device.
    public string OutputDeviceId { get; set; } = string.Empty;

    // Remembered friendly name so the UI can still describe a disconnected device cleanly.
    public string OutputDeviceName { get; set; } = string.Empty;

    public int MasterVolume { get; set; } = 100;

    public int TtsVolume { get; set; } = 100;

    public int SoundVolume { get; set; } = 100;

    // Built-in Edge Neural TTS (v2 protocol + independent WASAPI output device).
    public string BuiltInEdgeVoice { get; set; } = NativeEdgeTtsSynthesizer.DefaultVoice;

    public int BuiltInEdgeSpeed { get; set; } = 100;

    public int BuiltInEdgePitch { get; set; } = 100;

    public string BuiltInEdgeProxy { get; set; } = string.Empty;

    // Windows SAPI/OneCore rate range: -10 (slowest) to +10 (fastest), 0 is normal.
    public int NativeTtsRate { get; set; }

    // Empty string selects the system default voice.
    public string NativeVoiceId { get; set; } = string.Empty;

    public bool IncludeOneCoreVoices { get; set; } = true;

    public TtsQueuePolicy QueuePolicy { get; set; } = TtsQueuePolicy.Queue;

    public bool RouteFriendNotificationSound { get; set; } = true;

    // When false, EdgeTTS.Dalamud uses its own voice/speed/pitch/volume configuration.
    // When true, DACT calls EdgeTTS.SpeakWithOptions with the overrides below.
    public bool EdgeTtsOverrideOptions { get; set; }

    public int EdgeTtsSpeed { get; set; } = 100;

    public int EdgeTtsPitch { get; set; } = 100;

    public int EdgeTtsVolume { get; set; } = 100;

    public int MaxQueueLength { get; set; } = DefaultMaxQueueLength;

    // How fast this one line is spoken, relative to the player's own speed. Never saved.
    internal int SpeedPercent { get; private set; } = 100;

    // The same settings for one line that is to be spoken faster or slower. ACT.FoxTTS and
    // EdgeTTS.Dalamud keep their speed themselves, so those are handed SpeedPercent instead.
    internal AudioSettings WithSpeed(int percent)
    {
        var copy = Clone();
        copy.SpeedPercent = percent;
        if (percent == 100) return copy;
        copy.BuiltInEdgeSpeed = Scale(BuiltInEdgeSpeed, percent, 50);
        copy.EdgeTtsSpeed = Scale(EdgeTtsSpeed, percent, 1);
        copy.NativeTtsRate = WindowsVoiceRenderer.ScaleRate(NativeVoiceId, NativeTtsRate, percent);
        return copy;

        static int Scale(int speed, int percent, int least) => Math.Clamp((int)Math.Round(speed * percent / 100.0), least, 200);
    }

    public AudioSettings Clone() => new()
    {
        TtsBackend = TtsBackend,
        AllowFallback = AllowFallback,
        MuteAllTts = MuteAllTts,
        MuteAllSounds = MuteAllSounds,
        OutputDeviceId = OutputDeviceId,
        OutputDeviceName = OutputDeviceName,
        MasterVolume = MasterVolume,
        TtsVolume = TtsVolume,
        SoundVolume = SoundVolume,
        BuiltInEdgeVoice = BuiltInEdgeVoice,
        BuiltInEdgeSpeed = BuiltInEdgeSpeed,
        BuiltInEdgePitch = BuiltInEdgePitch,
        BuiltInEdgeProxy = BuiltInEdgeProxy,
        NativeTtsRate = NativeTtsRate,
        NativeVoiceId = NativeVoiceId,
        IncludeOneCoreVoices = IncludeOneCoreVoices,
        QueuePolicy = QueuePolicy,
        RouteFriendNotificationSound = RouteFriendNotificationSound,
        EdgeTtsOverrideOptions = EdgeTtsOverrideOptions,
        EdgeTtsSpeed = EdgeTtsSpeed,
        EdgeTtsPitch = EdgeTtsPitch,
        EdgeTtsVolume = EdgeTtsVolume,
        MaxQueueLength = MaxQueueLength,
        SpeedPercent = SpeedPercent,
    };

    public bool Normalize()
    {
        var changed = false;

        if (!Enum.IsDefined(TtsBackend))
        {
            TtsBackend = TtsBackendMode.ExternalFoxTts;
            changed = true;
        }

        if (!Enum.IsDefined(QueuePolicy))
        {
            QueuePolicy = TtsQueuePolicy.Queue;
            changed = true;
        }

        if (OutputDeviceId is null)
        {
            OutputDeviceId = string.Empty;
            changed = true;
        }

        if (OutputDeviceName is null)
        {
            OutputDeviceName = string.Empty;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(BuiltInEdgeVoice))
        {
            BuiltInEdgeVoice = NativeEdgeTtsSynthesizer.DefaultVoice;
            changed = true;
        }

        if (BuiltInEdgeProxy is null)
        {
            BuiltInEdgeProxy = string.Empty;
            changed = true;
        }

        if (NativeVoiceId is null)
        {
            NativeVoiceId = string.Empty;
            changed = true;
        }

        changed |= ClampProperty(MasterVolume, 0, 100, v => MasterVolume = v);
        changed |= ClampProperty(TtsVolume, 0, 100, v => TtsVolume = v);
        changed |= ClampProperty(SoundVolume, 0, 100, v => SoundVolume = v);
        changed |= ClampProperty(BuiltInEdgeSpeed, 50, 200, v => BuiltInEdgeSpeed = v);
        changed |= ClampProperty(BuiltInEdgePitch, 50, 200, v => BuiltInEdgePitch = v);
        changed |= ClampProperty(NativeTtsRate, -10, 10, v => NativeTtsRate = v);
        changed |= ClampProperty(EdgeTtsSpeed, 1, 200, v => EdgeTtsSpeed = v);
        changed |= ClampProperty(EdgeTtsPitch, 1, 200, v => EdgeTtsPitch = v);
        changed |= ClampProperty(EdgeTtsVolume, 0, 100, v => EdgeTtsVolume = v);
        changed |= ClampProperty(MaxQueueLength, 1, 64, v => MaxQueueLength = v);

        return changed;
    }

    public float ComputeEffectiveTtsGain()
        => Math.Clamp(MasterVolume, 0, 100) / 100f * (Math.Clamp(TtsVolume, 0, 100) / 100f);

    public float ComputeEffectiveSoundGain(int requestVolumePercent = 100)
        => Math.Clamp(MasterVolume, 0, 100) / 100f
           * (Math.Clamp(SoundVolume, 0, 100) / 100f)
           * (Math.Clamp(requestVolumePercent, 0, 100) / 100f);

    private static bool ClampProperty(int current, int min, int max, Action<int> assign)
    {
        var clamped = Math.Clamp(current, min, max);
        if (clamped == current)
        {
            return false;
        }

        assign(clamped);
        return true;
    }
}

public sealed record AudioOutputDeviceInfo(
    string Id,
    string Name,
    bool IsDefault);

public sealed record NativeSpeechVoiceInfo(
    string Id,
    string Name,
    bool IsOneCore);

public sealed record EdgeTtsStatus(
    bool IsInstalled,
    bool IsLoaded,
    bool IsIpcReady,
    string? Version = null,
    bool SupportsStopIpc = false)
{
    public bool IsAvailable => IsLoaded && IsIpcReady;

    // EdgeTTS.Dalamud <= 1.0.1.0 uses the deprecated Edge v1 (1-134.0.3124.66) handshake
    // which Microsoft's endpoint rejects with HTTP 403 on uncached phrases.
    // Newer builds expose EdgeTTS.Stop and use the v2 (2-143.0.3650.75) Sec-MS-GEC handshake.
    public bool IsLegacyV1Protocol =>
        IsAvailable &&
        !SupportsStopIpc &&
        System.Version.TryParse(Version, out var parsed) &&
        parsed <= new Version(1, 0, 1, 0);
}

public sealed record AudioRuntimeTelemetry(
    TtsBackendMode ConfiguredBackend,
    string EffectiveBackendName,
    EdgeTtsStatus EdgeTtsStatus,
    bool FoxTtsAvailable,
    string SelectedDeviceName,
    bool UsingFallbackDevice,
    int PendingQueueCount,
    string? LastEngineUsed,
    string? LastSource,
    DateTimeOffset? LastActivityAt,
    string? LastError,
    bool EdgeTtsDegraded = false);
