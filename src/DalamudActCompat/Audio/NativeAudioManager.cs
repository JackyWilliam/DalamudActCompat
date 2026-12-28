using System.Threading.Channels;
using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Audio;

public enum ResolvedTtsBackend
{
    None,
    EdgeTtsDalamud,
    NativeEdgeNeural,
    ExternalFoxTts,
    NativeWindows,
}

/// <summary>
/// Central audio and TTS routing service for DACT. Routes speech from Cactbot, OverlayPlugin,
/// Triggernometry, Matcha, and generic ACT plugins across EdgeTTS.Dalamud IPC, DACT's built-in
/// Microsoft Edge Neural TTS (v2 Sec-MS-GEC + cache + WASAPI routing), external Host ACT.FoxTTS,
/// or DACT's built-in Windows SAPI/OneCore synthesizer + independent WASAPI output device.
/// </summary>
public sealed class NativeAudioManager : IDisposable
{
    private const int MaxSpeechCharacters = 2000;
    private const int MaxOverlapChannels = 6;
    private const int EdgeTtsTransientFailureThreshold = 2;
    private static readonly TimeSpan EdgeTtsTransientFailureWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EdgeTtsTransientFailureBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EdgeTtsModernHardFailureBackoff = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EdgeTtsLegacyFailureBackoff = TimeSpan.FromMinutes(3);

    private readonly Func<AudioSettings> getSettings;
    private readonly IEdgeTtsBridge edgeTts;
    private readonly Func<string, string, int, bool> externalFoxTtsDispatcher;
    private readonly Func<bool> isExternalFoxTtsAvailable;
    private readonly PluginLogger? logger;
    private readonly NativeEdgeTtsSynthesizer? edgeNeuralSynthesizer;
    private readonly NativeWindowsSpeechSynthesizer? nativeSynthesizer;
    private readonly WindowsVoiceRenderer? windowsVoices;
    private readonly WasapiAudioPlayer? wasapiPlayer;
    private readonly Func<string, AudioSettings, bool>? customEdgeNeuralInvoker;
    private readonly Func<string, AudioSettings, bool>? customNativeTtsInvoker;
    private readonly Func<string, int, AudioSettings, bool>? customSoundInvoker;
    private readonly Channel<QueuedSpeechItem> nativeQueue;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task nativeQueueWorker;
    private readonly object speechControlLock = new();
    private readonly object telemetryLock = new();
    private readonly Func<string>? getUiLanguage;
    private CancellationTokenSource? currentUtteranceCancellation;
    private CancellationTokenSource? edgeTtsDispatchCancellation;
    private int activeOverlapCount;
    private int disposed;

    private string? lastEngineUsed;
    private string? lastSource;
    private DateTimeOffset? lastActivityAt;
    private string? lastError;
    private bool usingFallbackDevice;
    private DateTimeOffset edgeTtsBackoffUntilUtc = DateTimeOffset.MinValue;
    private int consecutiveEdgeTtsTransientFailures;
    private DateTimeOffset lastEdgeTtsTransientFailureUtc = DateTimeOffset.MinValue;

    public NativeAudioManager(
        Func<AudioSettings> getSettings,
        IEdgeTtsBridge edgeTts,
        Func<string, string, int, bool> externalFoxTtsDispatcher,
        Func<bool> isExternalFoxTtsAvailable,
        string? edgeNeuralCacheDirectory = null,
        PluginLogger? logger = null,
        Func<string>? getUiLanguage = null)
        : this(
            getSettings,
            edgeTts,
            externalFoxTtsDispatcher,
            isExternalFoxTtsAvailable,
            edgeNeuralCacheDirectory,
            logger,
            useRealAudioHardware: true,
            customEdgeNeuralInvoker: null,
            customNativeTtsInvoker: null,
            customSoundInvoker: null,
            getUiLanguage: getUiLanguage)
    {
    }

    internal NativeAudioManager(
        Func<AudioSettings> getSettings,
        IEdgeTtsBridge edgeTts,
        Func<string, string, int, bool> externalFoxTtsDispatcher,
        Func<bool> isExternalFoxTtsAvailable,
        string? edgeNeuralCacheDirectory,
        PluginLogger? logger,
        bool useRealAudioHardware,
        Func<string, AudioSettings, bool>? customEdgeNeuralInvoker,
        Func<string, AudioSettings, bool>? customNativeTtsInvoker,
        Func<string, int, AudioSettings, bool>? customSoundInvoker,
        Func<string>? getUiLanguage = null)
    {
        this.getSettings = getSettings ?? throw new ArgumentNullException(nameof(getSettings));
        this.edgeTts = edgeTts ?? throw new ArgumentNullException(nameof(edgeTts));
        this.externalFoxTtsDispatcher = externalFoxTtsDispatcher ?? throw new ArgumentNullException(nameof(externalFoxTtsDispatcher));
        this.isExternalFoxTtsAvailable = isExternalFoxTtsAvailable ?? throw new ArgumentNullException(nameof(isExternalFoxTtsAvailable));
        this.logger = logger;
        this.customEdgeNeuralInvoker = customEdgeNeuralInvoker;
        this.customNativeTtsInvoker = customNativeTtsInvoker;
        this.customSoundInvoker = customSoundInvoker;
        this.getUiLanguage = getUiLanguage;

        if (useRealAudioHardware)
        {
            var cacheDir = string.IsNullOrWhiteSpace(edgeNeuralCacheDirectory)
                ? Path.Combine(Path.GetTempPath(), "DACT", "EdgeTTSCache")
                : edgeNeuralCacheDirectory;
            edgeNeuralSynthesizer = new NativeEdgeTtsSynthesizer(cacheDir);
            nativeSynthesizer = new NativeWindowsSpeechSynthesizer();
            windowsVoices = new WindowsVoiceRenderer(
                (text, settings, token) => nativeSynthesizer.SynthesizeAsync(
                    text, settings.NativeVoiceId, settings.NativeTtsRate, settings.IncludeOneCoreVoices, token),
                (text, voice, speed, settings, token) => edgeNeuralSynthesizer.SynthesizeMp3Async(
                    text, voice, speed, pitch: 100, settings.BuiltInEdgeProxy, token),
                message => logger?.Information(message));
            wasapiPlayer = new WasapiAudioPlayer(RecordError);
        }

        nativeQueue = Channel.CreateBounded<QueuedSpeechItem>(new BoundedChannelOptions(64)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
            AllowSynchronousContinuations = false,
        });
        nativeQueueWorker = Task.Run(RunNativeQueueAsync);
    }

    /// <summary>
    /// Raised once for each line DACT is asked to speak, before the backend choice and the mute
    /// switch, on the caller's thread.
    /// </summary>
    internal event Action<string, string>? SpeechRequested;

    // speedPercent is relative to the speed the player set for the voice, whichever voice it is.
    public bool Speak(string text, string source = "dact", int speedPercent = 100)
    {
        if (Volatile.Read(ref disposed) != 0 || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalizedText = text.Trim();
        if (normalizedText.Length > MaxSpeechCharacters)
        {
            normalizedText = normalizedText[..MaxSpeechCharacters];
        }

        SpeechRequested?.Invoke(normalizedText, source);
        var settings = SnapshotSettings().WithSpeed(speedPercent);
        if (settings.MuteAllTts)
        {
            RecordActivity("Muted", source, clearError: false);
            return true;
        }

        var forceEdgePluginProbe =
            string.Equals(source, "ui-test", StringComparison.OrdinalIgnoreCase) &&
            settings.TtsBackend is TtsBackendMode.EdgeTtsDalamud or TtsBackendMode.Auto;
        if (forceEdgePluginProbe)
        {
            ClearEdgeTtsBackoff();
        }

        var order = BuildBackendOrder(settings);
        return DispatchAcrossBackends(order, 0, normalizedText, source, settings, forceEdgePluginProbe);
    }

    /// <summary>
    /// Decides whether the game side should handle a Triggernometry TTS request (returning true so
    /// the Shared Host skips its local ACT.FoxTTS playback), or let Shared Host ACT.FoxTTS speak it
    /// (returning false).
    /// </summary>
    public bool TryHandleTriggernometryTts(string text, string source = "triggernometry")
    {
        if (Volatile.Read(ref disposed) != 0 || string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        SpeechRequested?.Invoke(text.Trim(), source);
        var settings = SnapshotSettings();
        if (settings.MuteAllTts)
        {
            RecordActivity("Muted", source, clearError: false);
            return true;
        }

        var order = BuildBackendOrder(settings);
        for (var i = 0; i < order.Count; i++)
        {
            var backend = order[i];
            if (backend == ResolvedTtsBackend.ExternalFoxTts)
            {
                if (isExternalFoxTtsAvailable())
                {
                    RecordActivity("ACT.FoxTTS (Host)", source, clearError: false);
                    return false;
                }

                continue;
            }

            if (backend == ResolvedTtsBackend.EdgeTtsDalamud)
            {
                if (!CanUseEdgeTtsPlugin(settings, forceProbe: false))
                {
                    continue;
                }

                StartEdgeTtsDispatchAsync(order, i, text.Trim(), source, settings);
                return true;
            }

            if (TrySpeakWithBackendSync(backend, order, i, text.Trim(), source, settings))
            {
                return true;
            }
        }

        // Respect AllowFallback=false: when the user pinned a non-FoxTTS backend with fallback
        // disabled, consume the request instead of silently falling through to Host FoxTTS.
        if (!settings.AllowFallback && settings.TtsBackend != TtsBackendMode.Auto)
        {
            return settings.TtsBackend != TtsBackendMode.ExternalFoxTts;
        }

        return !isExternalFoxTtsAvailable();
    }

    public bool PlaySoundFile(string filePath, int volumePercent = 100, string source = "act")
    {
        if (Volatile.Read(ref disposed) != 0 || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var settings = SnapshotSettings();
        if (settings.MuteAllSounds)
        {
            RecordActivity("Sound Muted", source, clearError: false);
            return true;
        }

        if (customSoundInvoker is not null)
        {
            var ok = customSoundInvoker(filePath, volumePercent, settings);
            if (ok)
            {
                RecordActivity("Native WASAPI Sound", source, clearError: false);
            }
            return ok;
        }

        if (wasapiPlayer is null)
        {
            return false;
        }

        var gain = settings.ComputeEffectiveSoundGain(volumePercent);
        var started = wasapiPlayer.TryPlayFile(filePath, settings.OutputDeviceId, gain, out var fellBack);
        lock (telemetryLock)
        {
            usingFallbackDevice = fellBack;
        }

        if (started)
        {
            RecordActivity("Native WASAPI Sound", source, clearError: false);
        }

        return started;
    }

    public void StopAll()
    {
        StopTts();
        StopSounds();
    }

    public void StopTts()
    {
        while (nativeQueue.Reader.TryRead(out _))
        {
        }

        CancelCurrentUtterance();
        CancelEdgeTtsDispatch();
        wasapiPlayer?.StopSpeech();
        edgeTts.Stop();
    }

    public void StopSounds()
    {
        wasapiPlayer?.StopSounds();
    }

    public int ClearBuiltInEdgeCache()
        => edgeNeuralSynthesizer?.ClearCache() ?? 0;

    public void ResetEdgeTtsHealth()
    {
        ClearEdgeTtsBackoff();
        lock (telemetryLock)
        {
            lastError = null;
        }
    }

    public bool TryOpenEdgeTtsSettings() => edgeTts.TryOpenSettings();

    public Task<IReadOnlyList<NativeSpeechVoiceInfo>> GetNativeVoicesAsync(
        bool includeOneCore,
        CancellationToken cancellationToken = default)
        => nativeSynthesizer is not null
            ? nativeSynthesizer.GetVoicesAsync(includeOneCore, cancellationToken)
            : Task.FromResult<IReadOnlyList<NativeSpeechVoiceInfo>>([]);

    public IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices()
        => AudioDeviceCatalog.GetActiveOutputDevices();

    public string? GetFriendNotificationDeviceId()
    {
        var settings = SnapshotSettings();
        return settings.RouteFriendNotificationSound && !string.IsNullOrWhiteSpace(settings.OutputDeviceId)
            ? settings.OutputDeviceId
            : null;
    }

    public string? GetSelectedOutputDeviceId()
    {
        var settings = SnapshotSettings();
        return string.IsNullOrWhiteSpace(settings.OutputDeviceId) ? null : settings.OutputDeviceId;
    }

    public AudioRuntimeTelemetry GetTelemetry()
    {
        var settings = SnapshotSettings();
        var primary = GetEffectiveBackend(settings, out var edgeStatus, out var edgeDegraded, out var foxAvailable);
        var effectiveName = primary switch
        {
            ResolvedTtsBackend.EdgeTtsDalamud => "EdgeTTS.Dalamud",
            ResolvedTtsBackend.NativeEdgeNeural => "DACT Edge Neural (v2)",
            ResolvedTtsBackend.ExternalFoxTts => "ACT.FoxTTS (Host)",
            ResolvedTtsBackend.NativeWindows => "Native Windows TTS",
            _ => "None",
        };

        var deviceName = string.IsNullOrWhiteSpace(settings.OutputDeviceId)
            ? "System Default"
            : string.IsNullOrWhiteSpace(settings.OutputDeviceName)
                ? settings.OutputDeviceId
                : settings.OutputDeviceName;

        lock (telemetryLock)
        {
            return new AudioRuntimeTelemetry(
                settings.TtsBackend,
                effectiveName,
                edgeStatus,
                foxAvailable,
                deviceName,
                usingFallbackDevice,
                Math.Max(0, nativeQueue.Reader.Count),
                lastEngineUsed,
                lastSource,
                lastActivityAt,
                lastError,
                edgeDegraded);
        }
    }

    /// <summary>The voice a line would be spoken with right now.</summary>
    internal ResolvedTtsBackend EffectiveBackend => GetEffectiveBackend(SnapshotSettings(), out _, out _, out _);

    private ResolvedTtsBackend GetEffectiveBackend(AudioSettings settings, out EdgeTtsStatus edgeStatus, out bool edgeDegraded, out bool foxAvailable)
    {
        edgeStatus = edgeTts.GetStatus();
        edgeDegraded = IsEdgeTtsInBackoff();
        var edgeUsable = edgeStatus.IsAvailable && !edgeDegraded &&
                         (settings.TtsBackend == TtsBackendMode.EdgeTtsDalamud || !edgeStatus.IsLegacyV1Protocol);
        foxAvailable = isExternalFoxTtsAvailable();
        return ResolveActiveBackend(settings, edgeUsable ? edgeStatus : edgeStatus with { IsIpcReady = false }, foxAvailable);
    }

    internal static IReadOnlyList<ResolvedTtsBackend> BuildBackendOrder(AudioSettings settings)
    {
        if (!settings.AllowFallback && settings.TtsBackend != TtsBackendMode.Auto)
        {
            return settings.TtsBackend switch
            {
                TtsBackendMode.EdgeTtsDalamud => [ResolvedTtsBackend.EdgeTtsDalamud],
                TtsBackendMode.NativeEdgeNeural => [ResolvedTtsBackend.NativeEdgeNeural],
                TtsBackendMode.NativeWindows => [ResolvedTtsBackend.NativeWindows],
                TtsBackendMode.ExternalFoxTts => [ResolvedTtsBackend.ExternalFoxTts],
                _ => [ResolvedTtsBackend.NativeEdgeNeural],
            };
        }

        return settings.TtsBackend switch
        {
            TtsBackendMode.EdgeTtsDalamud =>
            [
                ResolvedTtsBackend.EdgeTtsDalamud,
                ResolvedTtsBackend.NativeEdgeNeural,
                ResolvedTtsBackend.ExternalFoxTts,
                ResolvedTtsBackend.NativeWindows,
            ],
            TtsBackendMode.NativeEdgeNeural =>
            [
                ResolvedTtsBackend.NativeEdgeNeural,
                ResolvedTtsBackend.EdgeTtsDalamud,
                ResolvedTtsBackend.ExternalFoxTts,
                ResolvedTtsBackend.NativeWindows,
            ],
            TtsBackendMode.NativeWindows =>
            [
                ResolvedTtsBackend.NativeWindows,
                ResolvedTtsBackend.NativeEdgeNeural,
                ResolvedTtsBackend.EdgeTtsDalamud,
                ResolvedTtsBackend.ExternalFoxTts,
            ],
            TtsBackendMode.ExternalFoxTts =>
            [
                ResolvedTtsBackend.ExternalFoxTts,
                ResolvedTtsBackend.NativeEdgeNeural,
                ResolvedTtsBackend.EdgeTtsDalamud,
                ResolvedTtsBackend.NativeWindows,
            ],
            // Preserve existing users' ACT.FoxTTS voice in Auto mode when FoxTTS is enabled and
            // running in the shared Host; use Built-in Edge Neural v2 otherwise.
            _ =>
            [
                ResolvedTtsBackend.EdgeTtsDalamud,
                ResolvedTtsBackend.ExternalFoxTts,
                ResolvedTtsBackend.NativeEdgeNeural,
                ResolvedTtsBackend.NativeWindows,
            ],
        };
    }

    internal static ResolvedTtsBackend ResolveActiveBackend(
        AudioSettings settings,
        EdgeTtsStatus edgeStatus,
        bool foxAvailable)
    {
        foreach (var backend in BuildBackendOrder(settings))
        {
            switch (backend)
            {
                case ResolvedTtsBackend.EdgeTtsDalamud when edgeStatus.IsAvailable:
                    return ResolvedTtsBackend.EdgeTtsDalamud;
                case ResolvedTtsBackend.NativeEdgeNeural:
                    return ResolvedTtsBackend.NativeEdgeNeural;
                case ResolvedTtsBackend.ExternalFoxTts when foxAvailable:
                    return ResolvedTtsBackend.ExternalFoxTts;
                case ResolvedTtsBackend.NativeWindows:
                    return ResolvedTtsBackend.NativeWindows;
            }
        }

        return ResolvedTtsBackend.None;
    }

    private bool CanUseEdgeTtsPlugin(AudioSettings settings, bool forceProbe)
    {
        var status = edgeTts.GetStatus();
        if (!status.IsAvailable)
        {
            return false;
        }

        // In Auto mode, skip legacy EdgeTTS.Dalamud <= 1.0.1.0 (which hits HTTP 403 on uncached
        // text due to the deprecated v1 handshake) so DACT's built-in v2 Edge Neural engine runs
        // immediately with zero timeout lag and zero errors.
        if (settings.TtsBackend == TtsBackendMode.Auto && status.IsLegacyV1Protocol)
        {
            return false;
        }

        return forceProbe || !IsEdgeTtsInBackoff();
    }

    private bool DispatchAcrossBackends(
        IReadOnlyList<ResolvedTtsBackend> order,
        int startIndex,
        string text,
        string source,
        AudioSettings settings,
        bool forceEdgeProbe)
    {
        for (var i = startIndex; i < order.Count; i++)
        {
            var backend = order[i];
            if (backend == ResolvedTtsBackend.EdgeTtsDalamud)
            {
                if (!CanUseEdgeTtsPlugin(settings, forceEdgeProbe))
                {
                    continue;
                }

                StartEdgeTtsDispatchAsync(order, i, text, source, settings);
                return true;
            }

            if (TrySpeakWithBackendSync(backend, order, i, text, source, settings))
            {
                return true;
            }
        }

        return false;
    }

    private void StartEdgeTtsDispatchAsync(
        IReadOnlyList<ResolvedTtsBackend> order,
        int edgeIndex,
        string text,
        string source,
        AudioSettings settings)
    {
        if (settings.QueuePolicy == TtsQueuePolicy.Interrupt)
        {
            CancelEdgeTtsDispatch();
            edgeTts.Stop();
        }

        CancellationToken dispatchToken;
        lock (speechControlLock)
        {
            edgeTtsDispatchCancellation ??= CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            dispatchToken = edgeTtsDispatchCancellation.Token;
        }

        var task = edgeTts.TrySpeakAsync(text, settings, dispatchToken);
        if (task.IsCompleted)
        {
            HandleEdgeTtsResult(task, order, edgeIndex, text, source, settings, dispatchToken);
            return;
        }

        _ = task.ContinueWith(
            completed => HandleEdgeTtsResult(completed, order, edgeIndex, text, source, settings, dispatchToken),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void HandleEdgeTtsResult(
        Task<EdgeTtsSpeakResult> completedTask,
        IReadOnlyList<ResolvedTtsBackend> order,
        int edgeIndex,
        string text,
        string source,
        AudioSettings settings,
        CancellationToken dispatchToken)
    {
        if (Volatile.Read(ref disposed) != 0 || dispatchToken.IsCancellationRequested)
        {
            return;
        }

        EdgeTtsSpeakResult result;
        if (completedTask.IsFaulted)
        {
            var message = completedTask.Exception?.GetBaseException().Message ?? "EdgeTTS.Dalamud failed.";
            result = new EdgeTtsSpeakResult(false, message);
        }
        else if (completedTask.IsCanceled)
        {
            result = new EdgeTtsSpeakResult(false, "EdgeTTS.Dalamud synthesis was cancelled.");
        }
        else
        {
            result = completedTask.Result;
        }

        if (result.Succeeded)
        {
            ClearEdgeTtsBackoff();
            RecordActivity("EdgeTTS.Dalamud", source, clearError: true);
            return;
        }

        var enteredBackoff = RecordEdgeTtsFailure(result.IsTransient);
        var detail = result.Error ?? "EdgeTTS.Dalamud synthesis failed.";
        RecordError(enteredBackoff
            ? detail
            : $"{detail} Falling back for this utterance without disabling EdgeTTS.Dalamud.");

        var liveSettings = SnapshotSettings().WithSpeed(settings.SpeedPercent);
        if (!liveSettings.MuteAllTts && settings.AllowFallback && edgeIndex + 1 < order.Count)
        {
            DispatchAcrossBackends(order, edgeIndex + 1, text, source, liveSettings, forceEdgeProbe: false);
        }
    }

    private bool TrySpeakWithBackendSync(
        ResolvedTtsBackend backend,
        IReadOnlyList<ResolvedTtsBackend> order,
        int currentIndex,
        string text,
        string source,
        AudioSettings settings)
    {
        switch (backend)
        {
            case ResolvedTtsBackend.NativeEdgeNeural:
                return DispatchLocalWasapiTts(
                    useEdgeNeural: true,
                    order,
                    currentIndex,
                    text,
                    source,
                    settings);

            case ResolvedTtsBackend.ExternalFoxTts:
                if (!isExternalFoxTtsAvailable())
                {
                    return false;
                }

                if (externalFoxTtsDispatcher(text, source, settings.SpeedPercent))
                {
                    RecordActivity("ACT.FoxTTS (Host)", source, clearError: true);
                    return true;
                }

                RecordError("External ACT Host rejected the TTS request.");
                return false;

            case ResolvedTtsBackend.NativeWindows:
                return DispatchLocalWasapiTts(
                    useEdgeNeural: false,
                    order,
                    currentIndex,
                    text,
                    source,
                    settings);

            default:
                return false;
        }
    }

    private bool DispatchLocalWasapiTts(
        bool useEdgeNeural,
        IReadOnlyList<ResolvedTtsBackend> order,
        int currentIndex,
        string text,
        string source,
        AudioSettings settings)
    {
        var engineLabel = useEdgeNeural ? "DACT Edge Neural (v2)" : "Native Windows TTS";
        if (useEdgeNeural && customEdgeNeuralInvoker is not null)
        {
            var ok = customEdgeNeuralInvoker(text, settings);
            if (ok)
            {
                RecordActivity(engineLabel, source, clearError: true);
            }
            return ok;
        }

        if (!useEdgeNeural && customNativeTtsInvoker is not null)
        {
            var ok = customNativeTtsInvoker(text, settings);
            if (ok)
            {
                RecordActivity(engineLabel, source, clearError: true);
            }
            return ok;
        }

        if (wasapiPlayer is null || (useEdgeNeural ? edgeNeuralSynthesizer is null : nativeSynthesizer is null))
        {
            return false;
        }

        var item = new QueuedSpeechItem(text, source, settings, useEdgeNeural, order, currentIndex);

        if (settings.QueuePolicy == TtsQueuePolicy.Overlap)
        {
            if (Interlocked.Increment(ref activeOverlapCount) > MaxOverlapChannels)
            {
                Interlocked.Decrement(ref activeOverlapCount);
                RecordError("Native TTS overlap limit reached; utterance dropped.");
                return false;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await SpeakLocalItemAsync(item, lifetime.Token).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref activeOverlapCount);
                }
            });
            RecordActivity(engineLabel, source, clearError: true);
            return true;
        }

        if (settings.QueuePolicy == TtsQueuePolicy.Interrupt)
        {
            while (nativeQueue.Reader.TryRead(out _))
            {
            }

            CancelCurrentUtterance();
        }
        else
        {
            var maxQueue = Math.Clamp(settings.MaxQueueLength, 1, 64);
            while (nativeQueue.Reader.Count >= maxQueue && nativeQueue.Reader.TryRead(out _))
            {
            }
        }

        if (!nativeQueue.Writer.TryWrite(item))
        {
            RecordError("Native TTS queue rejected the request.");
            return false;
        }

        RecordActivity(engineLabel, source, clearError: true);
        return true;
    }

    private async Task RunNativeQueueAsync()
    {
        try
        {
            await foreach (var item in nativeQueue.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
            {
                CancellationTokenSource utteranceCts;
                lock (speechControlLock)
                {
                    currentUtteranceCancellation?.Dispose();
                    currentUtteranceCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    utteranceCts = currentUtteranceCancellation;
                }

                try
                {
                    await SpeakLocalItemAsync(item, utteranceCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    RecordError($"Native TTS playback failed: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SpeakLocalItemAsync(QueuedSpeechItem item, CancellationToken cancellationToken)
    {
        if (wasapiPlayer is null)
        {
            return;
        }

        var gain = item.Settings.ComputeEffectiveTtsGain();
        if (item.UseEdgeNeural)
        {
            if (edgeNeuralSynthesizer is null)
            {
                return;
            }

            var effectiveVoice = string.IsNullOrWhiteSpace(item.Settings.BuiltInEdgeVoice)
                ? NativeEdgeTtsSynthesizer.ResolveDefaultVoiceForLanguage(getUiLanguage?.Invoke())
                : item.Settings.BuiltInEdgeVoice;
            byte[] mp3;
            try
            {
                mp3 = await edgeNeuralSynthesizer.SynthesizeMp3Async(
                    item.Text,
                    effectiveVoice,
                    item.Settings.BuiltInEdgeSpeed,
                    item.Settings.BuiltInEdgePitch,
                    item.Settings.BuiltInEdgeProxy,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                RecordError(ex.GetBaseException().Message);
                if (item.Settings.AllowFallback && item.CurrentIndex + 1 < item.Order.Count)
                {
                    DispatchAcrossBackends(
                        item.Order,
                        item.CurrentIndex + 1,
                        item.Text,
                        item.Source,
                        item.Settings,
                        forceEdgeProbe: false);
                }

                return;
            }

            if (mp3.Length == 0 || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await PlayMp3Async(mp3, item.Settings, gain, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (windowsVoices is null)
        {
            return;
        }

        RenderedSpeech speech;
        try
        {
            speech = await windowsVoices.RenderAsync(item.Text, item.Settings, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            RecordError(ex.GetBaseException().Message);
            var liveSettings = SnapshotSettings();
            if (!liveSettings.MuteAllTts && item.Settings.AllowFallback && item.CurrentIndex + 1 < item.Order.Count)
            {
                DispatchAcrossBackends(
                    item.Order,
                    item.CurrentIndex + 1,
                    item.Text,
                    item.Source,
                    liveSettings,
                    forceEdgeProbe: false);
            }

            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (speech.Mp3 is { Length: > 0 } spokenByDact)
        {
            // The status card shows who really spoke.
            RecordActivity("DACT Edge Neural (v2)", item.Source, clearError: false);
            await PlayMp3Async(spokenByDact, item.Settings, gain, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (speech.Pcm is null)
        {
            return;
        }

        var pcmTask = wasapiPlayer.PlayPcmAsync(
            speech.Pcm,
            item.Settings.OutputDeviceId,
            gain,
            out var fellBackPcm,
            cancellationToken);

        lock (telemetryLock)
        {
            usingFallbackDevice = fellBackPcm;
        }

        await pcmTask.ConfigureAwait(false);
    }

    private async Task PlayMp3Async(byte[] mp3, AudioSettings settings, float gain, CancellationToken cancellationToken)
    {
        var playback = wasapiPlayer!.PlayMp3BytesAsync(
            mp3,
            settings.OutputDeviceId,
            gain,
            out var fellBack,
            cancellationToken);
        lock (telemetryLock)
        {
            usingFallbackDevice = fellBack;
        }

        await playback.ConfigureAwait(false);
    }

    private bool IsEdgeTtsInBackoff()
    {
        lock (telemetryLock)
        {
            return DateTimeOffset.UtcNow < edgeTtsBackoffUntilUtc;
        }
    }

    private bool RecordEdgeTtsFailure(bool isTransient)
    {
        var now = DateTimeOffset.UtcNow;
        var isLegacy = edgeTts.GetStatus().IsLegacyV1Protocol;
        lock (telemetryLock)
        {
            if (isTransient && !isLegacy)
            {
                if (now - lastEdgeTtsTransientFailureUtc > EdgeTtsTransientFailureWindow)
                {
                    consecutiveEdgeTtsTransientFailures = 0;
                }

                lastEdgeTtsTransientFailureUtc = now;
                consecutiveEdgeTtsTransientFailures++;
                if (consecutiveEdgeTtsTransientFailures < EdgeTtsTransientFailureThreshold)
                {
                    return false;
                }

                edgeTtsBackoffUntilUtc = now + EdgeTtsTransientFailureBackoff;
                return true;
            }

            consecutiveEdgeTtsTransientFailures = 0;
            lastEdgeTtsTransientFailureUtc = DateTimeOffset.MinValue;
            edgeTtsBackoffUntilUtc = now + (isLegacy ? EdgeTtsLegacyFailureBackoff : EdgeTtsModernHardFailureBackoff);
            return true;
        }
    }

    private void ClearEdgeTtsBackoff()
    {
        lock (telemetryLock)
        {
            edgeTtsBackoffUntilUtc = DateTimeOffset.MinValue;
            consecutiveEdgeTtsTransientFailures = 0;
            lastEdgeTtsTransientFailureUtc = DateTimeOffset.MinValue;
        }
    }

    private void CancelCurrentUtterance()
    {
        lock (speechControlLock)
        {
            try
            {
                currentUtteranceCancellation?.Cancel();
            }
            catch
            {
            }
        }
    }

    private void CancelEdgeTtsDispatch()
    {
        lock (speechControlLock)
        {
            try
            {
                edgeTtsDispatchCancellation?.Cancel();
                edgeTtsDispatchCancellation?.Dispose();
            }
            catch
            {
            }

            edgeTtsDispatchCancellation = null;
        }
    }

    private AudioSettings SnapshotSettings()
    {
        var snapshot = (getSettings() ?? new AudioSettings()).Clone();
        snapshot.Normalize();
        return snapshot;
    }

    private void RecordActivity(string engine, string source, bool clearError)
    {
        lock (telemetryLock)
        {
            lastEngineUsed = engine;
            lastSource = source;
            lastActivityAt = DateTimeOffset.UtcNow;
            if (clearError)
            {
                lastError = null;
            }
        }
    }

    private void RecordError(string message)
    {
        lock (telemetryLock)
        {
            lastError = message;
        }

        logger?.Warning($"[Audio] {message}");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        nativeQueue.Writer.TryComplete();
        try { lifetime.Cancel(); } catch { }
        CancelCurrentUtterance();
        wasapiPlayer?.Dispose();
        edgeNeuralSynthesizer?.Dispose();
        nativeSynthesizer?.Dispose();
        try { nativeQueueWorker.Wait(TimeSpan.FromSeconds(1)); } catch { }
        lock (speechControlLock)
        {
            currentUtteranceCancellation?.Dispose();
            currentUtteranceCancellation = null;
            edgeTtsDispatchCancellation?.Dispose();
            edgeTtsDispatchCancellation = null;
        }
        lifetime.Dispose();
    }

    private sealed record QueuedSpeechItem(
        string Text,
        string Source,
        AudioSettings Settings,
        bool UseEdgeNeural,
        IReadOnlyList<ResolvedTtsBackend> Order,
        int CurrentIndex);
}
