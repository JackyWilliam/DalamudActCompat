using DalamudActCompat.Audio;
using DalamudActCompat.Plugin;

internal static class NativeAudioSmokeTests
{
    public static async Task RunAsync()
    {
        ValidateSettingsNormalizationAndConfigRoundTrip();
        ValidateEdgeTtsOptionsClamping();
        ValidateSecMsGecV2TokenFormat();
        ValidateRoutingAndFallbackMatrix();
        ValidateEdgeTtsTransientTimeoutTolerance();
        ValidateLegacyEdgeV1AutoBypass();
        ValidateTriggernometryCoordination();
        ValidateSoundRoutingAndFriendDeviceProvider();
        ValidateWasapiDeviceCatalog();
        await ValidateNativeWindowsSpeechSynthesisAsync().ConfigureAwait(false);
        Console.WriteLine("NativeAudioSmokeTests: all checks passed.");
    }

    private static void ValidateSettingsNormalizationAndConfigRoundTrip()
    {
        var settings = new AudioSettings
        {
            TtsBackend = (TtsBackendMode)999,
            QueuePolicy = (TtsQueuePolicy)(-1),
            MasterVolume = 250,
            TtsVolume = -10,
            SoundVolume = 150,
            BuiltInEdgeVoice = "",
            BuiltInEdgeSpeed = 500,
            BuiltInEdgePitch = 10,
            BuiltInEdgeProxy = null!,
            NativeTtsRate = 99,
            EdgeTtsSpeed = 500,
            EdgeTtsPitch = 0,
            EdgeTtsVolume = 120,
            MaxQueueLength = 0,
            OutputDeviceId = null!,
            OutputDeviceName = null!,
            NativeVoiceId = null!,
        };

        var changed = settings.Normalize();
        Assert(changed, "Out-of-range AudioSettings should report changed on Normalize().");
        Assert(settings.TtsBackend == TtsBackendMode.ExternalFoxTts, "Invalid backend should normalize to ACT.FoxTTS.");
        // A user who never opens the audio page keeps the old routing: FoxTTS only, nothing
        // online, silent when FoxTTS is off.
        var fresh = new AudioSettings();
        var freshOrder = NativeAudioManager.BuildBackendOrder(fresh);
        Assert(fresh.TtsBackend == TtsBackendMode.ExternalFoxTts && !fresh.AllowFallback &&
               freshOrder.Count == 1 && freshOrder[0] == ResolvedTtsBackend.ExternalFoxTts,
            "Default audio settings must route callouts to ACT.FoxTTS only.");
        Assert(settings.QueuePolicy == TtsQueuePolicy.Queue, "Invalid queue policy should normalize to Queue.");
        Assert(settings.MasterVolume == 100, "MasterVolume should clamp to 100.");
        Assert(settings.TtsVolume == 0, "TtsVolume should clamp to 0.");
        Assert(settings.SoundVolume == 100, "SoundVolume should clamp to 100.");
        Assert(settings.BuiltInEdgeVoice == NativeEdgeTtsSynthesizer.DefaultVoice, "Empty BuiltInEdgeVoice should normalize to default.");
        Assert(settings.BuiltInEdgeSpeed == 200, "BuiltInEdgeSpeed should clamp to 200.");
        Assert(settings.BuiltInEdgePitch == 50, "BuiltInEdgePitch should clamp to 50.");
        Assert(settings.NativeTtsRate == 10, "NativeTtsRate should clamp to +10.");
        Assert(settings.EdgeTtsSpeed == 200, "EdgeTtsSpeed should clamp to 200.");
        Assert(settings.EdgeTtsPitch == 1, "EdgeTtsPitch should clamp to 1.");
        Assert(settings.EdgeTtsVolume == 100, "EdgeTtsVolume should clamp to 100.");
        Assert(settings.MaxQueueLength == 1, "MaxQueueLength should clamp to 1.");
        Assert(settings.OutputDeviceId == string.Empty, "Null OutputDeviceId should normalize to empty.");

        var config = new PluginConfiguration();
        config.Audio.TtsBackend = TtsBackendMode.NativeEdgeNeural;
        config.Audio.BuiltInEdgeVoice = "zh-CN-YunxiNeural";
        config.Audio.BuiltInEdgeSpeed = 120;
        config.Audio.BuiltInEdgePitch = 105;
        config.Audio.OutputDeviceId = "{0.0.0.00000000}.{test-device}";
        config.Audio.OutputDeviceName = "CABLE Input (VB-Audio Virtual Cable)";
        config.Audio.MasterVolume = 80;
        config.Audio.TtsVolume = 75;

        var snapshot = config.CreateSnapshot();
        var restored = new PluginConfiguration();
        restored.RestoreFrom(snapshot);
        Assert(restored.Audio.TtsBackend == TtsBackendMode.NativeEdgeNeural, "RestoreFrom should preserve TtsBackend.");
        Assert(restored.Audio.BuiltInEdgeVoice == "zh-CN-YunxiNeural", "RestoreFrom should preserve BuiltInEdgeVoice.");
        Assert(restored.Audio.BuiltInEdgeSpeed == 120, "RestoreFrom should preserve BuiltInEdgeSpeed.");
        Assert(restored.Audio.OutputDeviceId == config.Audio.OutputDeviceId, "RestoreFrom should preserve OutputDeviceId.");
        Assert(Math.Abs(restored.Audio.ComputeEffectiveTtsGain() - 0.6f) < 0.001f, "Effective TTS gain should multiply Master * Tts.");
    }

    private static void ValidateEdgeTtsOptionsClamping()
    {
        var settings = new AudioSettings
        {
            MasterVolume = 50,
            EdgeTtsSpeed = 150,
            EdgeTtsPitch = 90,
            EdgeTtsVolume = 80,
        };
        var (speed, pitch, volume) = EdgeTtsDalamudClient.ClampEdgeTtsOptions(settings);
        Assert(speed == 150, $"Expected EdgeTTS speed 150, got {speed}.");
        Assert(pitch == 90, $"Expected EdgeTTS pitch 90, got {pitch}.");
        Assert(volume == 40, $"Expected EdgeTTS combined volume 40 (50% * 80%), got {volume}.");
    }

    private static void ValidateSecMsGecV2TokenFormat()
    {
        var token = NativeEdgeTtsSynthesizer.ComputeSecMsGecToken(new DateTime(2026, 12, 6, 9, 30, 0, DateTimeKind.Utc));
        var parts = token.Split('-');
        Assert(parts.Length == 2 && parts[0].Length == 16 && parts[1].Length == 64,
            $"Sec-MS-GEC v2 token must be 16-hex CS64 + '-' + 64-hex digest, got '{token}'.");
        Assert(NativeEdgeTtsSynthesizer.TryCreateProxy("http://127.0.0.1:7890") is not null, "Valid HTTP proxy should parse.");
        Assert(NativeEdgeTtsSynthesizer.TryCreateProxy("socks5://127.0.0.1:7891") is not null, "Valid SOCKS5 proxy should parse.");
        Assert(NativeEdgeTtsSynthesizer.TryCreateProxy("ftp://invalid") is null, "Unsupported proxy scheme must be rejected.");
    }

    private static void ValidateRoutingAndFallbackMatrix()
    {
        var settings = new AudioSettings { TtsBackend = TtsBackendMode.Auto, AllowFallback = true };
        var edge = new FakeEdgeTtsBridge { Status = new EdgeTtsStatus(true, true, true, "1.1.0.0", SupportsStopIpc: true) };
        var foxAvailable = true;
        var builtInEdgeAvailable = true;
        var builtInEdgeCalls = new List<string>();
        var foxCalls = new List<string>();
        var nativeCalls = new List<string>();

        using var manager = new NativeAudioManager(
            () => settings,
            edge,
            (text, _) => { foxCalls.Add(text); return true; },
            () => foxAvailable,
            edgeNeuralCacheDirectory: null,
            logger: null,
            useRealAudioHardware: false,
            customEdgeNeuralInvoker: (text, _) =>
            {
                if (!builtInEdgeAvailable) return false;
                builtInEdgeCalls.Add(text);
                return true;
            },
            customNativeTtsInvoker: (text, _) => { nativeCalls.Add(text); return true; },
            customSoundInvoker: null);

        // 1. Auto prefers modern EdgeTTS.Dalamud when loaded & IPC ready.
        Assert(manager.Speak("spread", "cactbot"), "Auto should succeed via modern EdgeTTS.Dalamud.");
        Assert(edge.Spoken.SequenceEqual(["spread"]), "Auto should route to modern EdgeTTS.Dalamud first.");

        // 2. If EdgeTTS.Dalamud unloads while FoxTTS is active, Auto preserves existing FoxTTS users first.
        edge.Status = new EdgeTtsStatus(true, false, false, "1.1.0.0", SupportsStopIpc: false);
        Assert(manager.Speak("flare", "cactbot"), "Auto should preserve ExternalFoxTts when available.");
        Assert(foxCalls.SequenceEqual(["flare"]), "Auto should route to ExternalFoxTts before Built-in Edge Neural.");

        // 3. When FoxTTS is unavailable, Auto uses DACT Built-in Edge Neural v2, then Native Windows TTS.
        foxAvailable = false;
        Assert(manager.Speak("stack", "cactbot"), "Auto should use Built-in Edge Neural v2 when FoxTTS is unavailable.");
        Assert(builtInEdgeCalls.SequenceEqual(["stack"]), "Built-in Edge Neural v2 should handle callouts when FoxTTS is unavailable.");

        builtInEdgeAvailable = false;
        Assert(manager.Speak("tankbuster", "cactbot"), "Auto should fall back to Native Windows TTS.");
        Assert(nativeCalls.SequenceEqual(["tankbuster"]), "Auto should route to Native Windows TTS fourth.");

        // 4. Pinned EdgeTTS with AllowFallback=false fails cleanly when EdgeTTS is unavailable.
        settings.TtsBackend = TtsBackendMode.EdgeTtsDalamud;
        settings.AllowFallback = false;
        Assert(!manager.Speak("blocked", "cactbot"), "Strict EdgeTTS mode must fail when EdgeTTS is unavailable.");

        // 5. Runtime synthesis failure in EdgeTTS falls back to Built-in Edge Neural v2 & marks degraded backoff.
        edge.Status = new EdgeTtsStatus(true, true, true, "1.1.0.0", SupportsStopIpc: true);
        edge.ShouldThrowFailure = true;
        builtInEdgeAvailable = true;
        settings.AllowFallback = true;
        Assert(manager.Speak("recover", "cactbot"), "Failed EdgeTTS call should fall back to Built-in Edge Neural v2.");
        Assert(builtInEdgeCalls.SequenceEqual(["stack", "recover"]), "Built-in Edge Neural v2 should catch failed EdgeTTS calls.");
        Assert(manager.GetTelemetry().EdgeTtsDegraded, "Failed EdgeTTS synthesis should mark EdgeTTS degraded/backoff.");

        // 5b. While in backoff, regular callouts bypass EdgeTTS with 0ms delay.
        var attemptsBefore = edge.Attempts;
        Assert(manager.Speak("fast-fallback", "cactbot"), "Callout during EdgeTTS backoff should use fallback immediately.");
        Assert(edge.Attempts == attemptsBefore, "Callout during backoff must not re-probe EdgeTTS.");

        // 5c. UI test in EdgeTtsDalamud mode re-probes EdgeTTS and clears degraded state on recovery.
        edge.ShouldThrowFailure = false;
        Assert(manager.Speak("probe-ok", "ui-test"), "UI test should re-probe EdgeTTS even during backoff.");
        Assert(!manager.GetTelemetry().EdgeTtsDegraded, "Successful EdgeTTS probe should clear degraded state.");

        // 5d. StopAll forwards to EdgeTTS.Stop IPC as well.
        manager.StopAll();
        Assert(edge.StopCount == 1, "StopAll should forward to EdgeTTS.Stop IPC.");

        // 6. MuteAllTts suppresses all backends without error.
        settings.MuteAllTts = true;
        Assert(manager.Speak("silent", "cactbot"), "Muted TTS should return handled=true.");
    }

    private static void ValidateEdgeTtsTransientTimeoutTolerance()
    {
        var modernStatus = new EdgeTtsStatus(true, true, true, "1.0.9.0", SupportsStopIpc: true);
        var legacyStatus = new EdgeTtsStatus(true, true, true, "1.0.1.0", SupportsStopIpc: false);
        Assert(
            EdgeTtsDalamudClient.GetPreflightTimeout(modernStatus) == EdgeTtsDalamudClient.ModernSynthesisPreflightTimeout,
            "Modern EdgeTTS.Dalamud should use the longer 8s preflight timeout.");
        Assert(
            EdgeTtsDalamudClient.GetPreflightTimeout(legacyStatus) == EdgeTtsDalamudClient.LegacySynthesisPreflightTimeout,
            "Legacy v1 EdgeTTS.Dalamud should keep the fast 2.5s preflight timeout.");

        var settings = new AudioSettings { TtsBackend = TtsBackendMode.Auto, AllowFallback = true };
        var edge = new FakeEdgeTtsBridge { Status = modernStatus };
        var builtInEdgeCalls = new List<string>();

        using var manager = new NativeAudioManager(
            () => settings,
            edge,
            (_, _) => false,
            () => false,
            edgeNeuralCacheDirectory: null,
            logger: null,
            useRealAudioHardware: false,
            customEdgeNeuralInvoker: (text, _) => { builtInEdgeCalls.Add(text); return true; },
            customNativeTtsInvoker: null,
            customSoundInvoker: null);

        // 1. A single transient timeout falls back for that utterance without putting EdgeTTS into backoff.
        edge.TransientTimeout = true;
        Assert(manager.Speak("timeout-once", "cactbot"), "Transient EdgeTTS timeout should fall back cleanly.");
        Assert(builtInEdgeCalls.SequenceEqual(["timeout-once"]), "Fallback should speak the timed-out utterance.");
        Assert(!manager.GetTelemetry().EdgeTtsDegraded, "A single transient timeout must not disable EdgeTTS.Dalamud.");

        // 2. Next callout still tries EdgeTTS.Dalamud and resets the transient counter on success.
        edge.TransientTimeout = false;
        Assert(manager.Speak("next-ok", "cactbot"), "Next callout should still route to EdgeTTS.Dalamud.");
        Assert(edge.Spoken.SequenceEqual(["next-ok"]), "EdgeTTS.Dalamud should handle the next utterance directly.");

        // 3. Two consecutive transient timeouts enter short backoff to protect against sustained stalls.
        edge.TransientTimeout = true;
        Assert(manager.Speak("timeout-1", "cactbot"), "First consecutive timeout should fall back.");
        Assert(!manager.GetTelemetry().EdgeTtsDegraded, "First timeout after recovery must not enter backoff.");
        Assert(manager.Speak("timeout-2", "cactbot"), "Second consecutive timeout should fall back.");
        Assert(manager.GetTelemetry().EdgeTtsDegraded, "Two consecutive transient timeouts should enter backoff.");

        // 4. UI test in Auto mode re-probes EdgeTTS.Dalamud and clears degraded backoff on recovery.
        edge.TransientTimeout = false;
        Assert(manager.Speak("auto-ui-probe", "ui-test"), "UI test in Auto mode should re-probe EdgeTTS.Dalamud.");
        Assert(!manager.GetTelemetry().EdgeTtsDegraded, "Successful Auto-mode UI probe should clear degraded state.");
        Assert(edge.Spoken.SequenceEqual(["next-ok", "auto-ui-probe"]), "Recovered Auto-mode UI test should speak via EdgeTTS.");
    }

    private static void ValidateLegacyEdgeV1AutoBypass()
    {
        var settings = new AudioSettings { TtsBackend = TtsBackendMode.Auto, AllowFallback = true };
        var legacyEdge = new FakeEdgeTtsBridge
        {
            Status = new EdgeTtsStatus(true, true, true, "1.0.1.0", SupportsStopIpc: false),
        };
        var builtInEdgeCalls = new List<string>();

        using var manager = new NativeAudioManager(
            () => settings,
            legacyEdge,
            (_, _) => false,
            () => false,
            edgeNeuralCacheDirectory: null,
            logger: null,
            useRealAudioHardware: false,
            customEdgeNeuralInvoker: (text, _) => { builtInEdgeCalls.Add(text); return true; },
            customNativeTtsInvoker: null,
            customSoundInvoker: null);

        Assert(legacyEdge.Status.IsLegacyV1Protocol, "1.0.1.0 without EdgeTTS.Stop must be identified as legacy v1 protocol.");
        Assert(manager.Speak("left-safe", "cactbot"), "Auto mode with legacy EdgeTTS 1.0.1.0 should speak via Built-in Edge v2.");
        Assert(legacyEdge.Attempts == 0, "Auto mode must bypass legacy 1.0.1.0 without incurring a 403 timeout wait.");
        Assert(builtInEdgeCalls.SequenceEqual(["left-safe"]), "Built-in Edge v2 should handle callouts immediately.");
        Assert(manager.GetTelemetry().LastError is null, "Bypassing legacy 1.0.1.0 should produce zero errors.");
    }

    private static void ValidateTriggernometryCoordination()
    {
        var settings = new AudioSettings { TtsBackend = TtsBackendMode.ExternalFoxTts, AllowFallback = true };
        var edge = new FakeEdgeTtsBridge { Status = new EdgeTtsStatus(true, true, true, "1.1.0.0", SupportsStopIpc: true) };
        var foxAvailable = true;
        var builtInCalls = new List<string>();
        var nativeCalls = new List<string>();

        using var manager = new NativeAudioManager(
            () => settings,
            edge,
            (_, _) => true,
            () => foxAvailable,
            edgeNeuralCacheDirectory: null,
            logger: null,
            useRealAudioHardware: false,
            customEdgeNeuralInvoker: (text, _) => { builtInCalls.Add(text); return true; },
            customNativeTtsInvoker: (text, _) => { nativeCalls.Add(text); return true; },
            customSoundInvoker: null);

        Assert(!manager.TryHandleTriggernometryTts("host-fox"),
            "ExternalFoxTts should delegate Triggernometry TTS back to the Shared Host.");

        settings.TtsBackend = TtsBackendMode.NativeEdgeNeural;
        Assert(manager.TryHandleTriggernometryTts("builtin-edge-tn"),
            "NativeEdgeNeural mode should handle Triggernometry TTS on game side.");
        Assert(builtInCalls.SequenceEqual(["builtin-edge-tn"]), "Built-in Edge Neural should receive Triggernometry utterance.");

        settings.TtsBackend = TtsBackendMode.NativeWindows;
        Assert(manager.TryHandleTriggernometryTts("native-tn"),
            "NativeWindows mode should handle Triggernometry TTS on game side.");
        Assert(nativeCalls.SequenceEqual(["native-tn"]), "Native Windows TTS should speak the utterance.");

        // Strict non-FoxTTS backend with AllowFallback=false must NOT fall back to Host FoxTTS.
        edge.Status = new EdgeTtsStatus(true, false, false, "1.1.0.0", SupportsStopIpc: false);
        settings.TtsBackend = TtsBackendMode.EdgeTtsDalamud;
        settings.AllowFallback = false;
        Assert(manager.TryHandleTriggernometryTts("strict-no-fox"),
            "Pinned EdgeTTS with AllowFallback=false must consume Triggernometry TTS instead of delegating to Host FoxTTS.");
    }

    private static void ValidateSoundRoutingAndFriendDeviceProvider()
    {
        var settings = new AudioSettings
        {
            OutputDeviceId = "device-vb-cable",
            RouteFriendNotificationSound = true,
            MasterVolume = 80,
            SoundVolume = 50,
        };
        var played = new List<(string File, int Vol, string Device)>();

        using var manager = new NativeAudioManager(
            () => settings,
            new FakeEdgeTtsBridge(),
            (_, _) => false,
            () => false,
            edgeNeuralCacheDirectory: null,
            logger: null,
            useRealAudioHardware: false,
            customEdgeNeuralInvoker: null,
            customNativeTtsInvoker: null,
            customSoundInvoker: (file, vol, cfg) =>
            {
                played.Add((file, vol, cfg.OutputDeviceId));
                return true;
            });

        Assert(manager.GetFriendNotificationDeviceId() == "device-vb-cable",
            "Friend notification sound should receive the configured independent audio device.");
        settings.RouteFriendNotificationSound = false;
        Assert(manager.GetFriendNotificationDeviceId() is null,
            "Disabling friend sound routing should return null device ID.");

        Assert(manager.PlaySoundFile("alert.wav", 70, "overlay"), "PlaySoundFile should succeed when unmuted.");
        Assert(played.Count == 1 && played[0] == ("alert.wav", 70, "device-vb-cable"),
            "PlaySoundFile should forward file, volume, and OutputDeviceId.");

        settings.MuteAllSounds = true;
        Assert(manager.PlaySoundFile("muted.wav", 100, "overlay"), "Muted PlaySoundFile should return true cleanly.");
        Assert(played.Count == 1, "Muted PlaySoundFile must not invoke the player.");
    }

    private static void ValidateWasapiDeviceCatalog()
    {
        var devices = AudioDeviceCatalog.GetActiveOutputDevices();
        using var resolved = AudioDeviceCatalog.TryResolveOutputDevice(
            "{0.0.0.00000000}.{non-existent-device-id}",
            out var fellBack);
        if (devices.Count > 0)
        {
            Assert(resolved is not null, "Disconnected device ID should fall back to the default active WASAPI device.");
            Assert(fellBack, "Fallback flag should be true when requested device ID does not exist.");
        }
    }

    private static async Task ValidateNativeWindowsSpeechSynthesisAsync()
    {
        using var synth = new NativeWindowsSpeechSynthesizer();
        var voices = await synth.GetVoicesAsync(includeOneCore: true).ConfigureAwait(false);
        if (voices.Count == 0)
        {
            Console.WriteLine("NativeAudioSmokeTests: no Windows SAPI/OneCore voices found on this host; skipping PCM synthesis check.");
            return;
        }

        var pcm = await synth.SynthesizeAsync(
            "DACT audio routing test",
            voices[0].Id,
            rate: 1,
            includeOneCore: true).ConfigureAwait(false);
        Assert(pcm is not null && pcm.Data.Length > 1000,
            $"Native Windows SAPI/OneCore synthesis should produce non-empty PCM bytes (got {pcm?.Data.Length ?? 0}).");
        Assert(pcm!.SampleRate == 22050 && pcm.BitsPerSample == 16 && pcm.Channels == 1,
            "PCM format should match 22050Hz 16-bit mono.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class FakeEdgeTtsBridge : IEdgeTtsBridge
    {
        public EdgeTtsStatus Status { get; set; } = new(false, false, false);

        public bool ShouldThrowFailure { get; set; }

        public bool TransientTimeout { get; set; }

        public int Attempts { get; private set; }

        public int StopCount { get; private set; }

        public List<string> Spoken { get; } = [];

        public EdgeTtsStatus GetStatus() => Status;

        public Task<EdgeTtsSpeakResult> TrySpeakAsync(
            string text,
            AudioSettings settings,
            CancellationToken cancellationToken)
        {
            Attempts++;
            if (TransientTimeout)
            {
                return Task.FromResult(new EdgeTtsSpeakResult(false, "Simulated EdgeTTS slow network timeout.", IsTransient: true));
            }

            if (ShouldThrowFailure)
            {
                return Task.FromResult(new EdgeTtsSpeakResult(false, "Simulated EdgeTTS synthesis HTTP 403 fault."));
            }

            Spoken.Add(text);
            return Task.FromResult(new EdgeTtsSpeakResult(true));
        }

        public void Stop() => StopCount++;

        public bool TryOpenSettings() => Status.IsAvailable;
    }
}
