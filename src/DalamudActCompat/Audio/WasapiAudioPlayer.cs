using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DalamudActCompat.Audio;

/// <summary>
/// Plays PCM speech buffers and audio files through Windows WASAPI on a specific
/// <see cref="MMDevice"/> with sample-level volume scaling (never modifying the game's
/// Windows Volume Mixer level).
/// </summary>
internal sealed class WasapiAudioPlayer : IDisposable
{
    private const int DefaultLatencyMs = 60;
    private const int MaxConcurrentSounds = 8;

    private readonly ConcurrentDictionary<ActivePlayback, byte> activePlaybacks = new();
    private readonly Action<string> reportError;
    private long nextSequence;
    private int disposed;

    public WasapiAudioPlayer(Action<string> reportError)
    {
        this.reportError = reportError;
    }

    public int ActiveCount => activePlaybacks.Count;

    public Task PlayPcmAsync(
        PcmAudioBuffer buffer,
        string? outputDeviceId,
        float gain,
        out bool fellBackToDefaultDevice,
        CancellationToken cancellationToken)
    {
        fellBackToDefaultDevice = false;
        if (Volatile.Read(ref disposed) != 0 || buffer.Data.Length == 0 || gain <= 0.0001f)
        {
            return Task.CompletedTask;
        }

        var device = OpenDevice(outputDeviceId, out fellBackToDefaultDevice);
        if (device is null)
        {
            reportError("No active Windows audio output device is available for native TTS playback.");
            return Task.CompletedTask;
        }

        return PlayCoreAsync(
            device,
            outputDeviceId,
            isSpeech: true,
            () =>
            {
                var waveFormat = new WaveFormat(buffer.SampleRate, buffer.BitsPerSample, buffer.Channels);
                var memory = new MemoryStream(buffer.Data, writable: false);
                RawSourceWaveStream? raw = null;
                try
                {
                    raw = new RawSourceWaveStream(memory, waveFormat);
                    var sampleProvider = new VolumeSampleProvider(raw.ToSampleProvider())
                    {
                        Volume = Math.Clamp(gain, 0f, 2f),
                    };
                    return new PlaybackSource(sampleProvider, [raw, memory]);
                }
                catch
                {
                    raw?.Dispose();
                    memory.Dispose();
                    throw;
                }
            },
            cancellationToken);
    }

    public Task PlayMp3BytesAsync(
        byte[] mp3Bytes,
        string? outputDeviceId,
        float gain,
        out bool fellBackToDefaultDevice,
        CancellationToken cancellationToken)
    {
        fellBackToDefaultDevice = false;
        if (Volatile.Read(ref disposed) != 0 || mp3Bytes.Length == 0 || gain <= 0.0001f)
        {
            return Task.CompletedTask;
        }

        var device = OpenDevice(outputDeviceId, out fellBackToDefaultDevice);
        if (device is null)
        {
            reportError("No active Windows audio output device is available for Edge Neural TTS playback.");
            return Task.CompletedTask;
        }

        return PlayCoreAsync(
            device,
            outputDeviceId,
            isSpeech: true,
            () =>
            {
                var memory = new MemoryStream(mp3Bytes, writable: false);
                Mp3FileReader? reader = null;
                try
                {
                    reader = new Mp3FileReader(memory);
                    var sampleProvider = new VolumeSampleProvider(reader.ToSampleProvider())
                    {
                        Volume = Math.Clamp(gain, 0f, 2f),
                    };
                    return new PlaybackSource(sampleProvider, [reader, memory]);
                }
                catch
                {
                    reader?.Dispose();
                    memory.Dispose();
                    throw;
                }
            },
            cancellationToken);
    }

    public bool TryPlayFile(
        string filePath,
        string? outputDeviceId,
        float gain,
        out bool fellBackToDefaultDevice)
    {
        fellBackToDefaultDevice = false;
        if (Volatile.Read(ref disposed) != 0 || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (gain <= 0.0001f)
        {
            return true;
        }

        if (!File.Exists(filePath))
        {
            reportError($"Audio file not found: {filePath}");
            return false;
        }

        // Only shed the oldest non-speech SFX when sound bursts exceed MaxConcurrentSounds,
        // so trigger sound effects never cut off an active TTS raid callout.
        ActivePlayback? oldestSfx = null;
        var sfxCount = 0;
        foreach (var playback in activePlaybacks.Keys)
        {
            if (playback.IsSpeech)
            {
                continue;
            }

            sfxCount++;
            if (oldestSfx is null || playback.Sequence < oldestSfx.Sequence)
            {
                oldestSfx = playback;
            }
        }

        if (sfxCount >= MaxConcurrentSounds)
        {
            oldestSfx?.Stop();
        }

        var device = OpenDevice(outputDeviceId, out fellBackToDefaultDevice);
        if (device is null)
        {
            reportError("No active Windows audio output device is available for sound playback.");
            return false;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await PlayCoreAsync(
                    device,
                    outputDeviceId,
                    isSpeech: false,
                    () => OpenAudioFileSource(filePath, gain),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                reportError($"Failed to play audio file '{Path.GetFileName(filePath)}': {ex.Message}");
            }
        });
        return true;
    }

    // Windows lets a device only be used from the kind of thread that opened it. Playing happens on
    // pool threads, but buttons and overlays ask on the game's own thread, which is of the other kind.
    private static MMDevice? OpenDevice(string? deviceId, out bool fellBackToDefault)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            return AudioDeviceCatalog.TryResolveOutputDevice(deviceId, out fellBackToDefault);
        }

        var opening = Task.Run(() => (Device: AudioDeviceCatalog.TryResolveOutputDevice(deviceId, out var fellBack), FellBack: fellBack));
        // A wait with a limit: a stuck audio driver must not freeze the game.
        if (!opening.Wait(TimeSpan.FromSeconds(2)))
        {
            _ = opening.ContinueWith(static late => late.Result.Device?.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
            fellBackToDefault = false;
            return null;
        }

        fellBackToDefault = opening.Result.FellBack;
        return opening.Result.Device;
    }

    public void StopAll()
    {
        foreach (var playback in activePlaybacks.Keys)
        {
            playback.Stop();
        }
    }

    public void StopSpeech()
    {
        foreach (var playback in activePlaybacks.Keys)
        {
            if (playback.IsSpeech)
            {
                playback.Stop();
            }
        }
    }

    public void StopSounds()
    {
        foreach (var playback in activePlaybacks.Keys)
        {
            if (!playback.IsSpeech)
            {
                playback.Stop();
            }
        }
    }

    private static PlaybackSource OpenAudioFileSource(string filePath, float gain)
    {
        var reader = new AudioFileReader(filePath)
        {
            Volume = Math.Clamp(gain, 0f, 2f),
        };
        return new PlaybackSource(reader, [reader]);
    }

    private async Task PlayCoreAsync(
        MMDevice initialDevice,
        string? requestedDeviceId,
        bool isSpeech,
        Func<PlaybackSource> sourceFactory,
        CancellationToken cancellationToken)
    {
        var device = initialDevice;
        PlaybackSource? source = null;
        WasapiOut? output = null;
        ActivePlayback? handle = null;
        try
        {
            if (Volatile.Read(ref disposed) != 0 || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            source = sourceFactory();
            try
            {
                output = new WasapiOut(device, AudioClientShareMode.Shared, true, DefaultLatencyMs);
                output.Init(source.Provider);
            }
            catch when (!string.IsNullOrWhiteSpace(requestedDeviceId))
            {
                // Selected device may have been unplugged mid-flight; fall back to default output.
                try { output?.Dispose(); } catch { }
                output = null;
                var fallbackDevice = AudioDeviceCatalog.TryResolveOutputDevice(null, out _);
                if (fallbackDevice is null)
                {
                    throw;
                }

                try { device.Dispose(); } catch { }
                device = fallbackDevice;
                source.Dispose();
                source = sourceFactory();
                output = new WasapiOut(device, AudioClientShareMode.Shared, true, DefaultLatencyMs);
                output.Init(source.Provider);
            }

            var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception is not null)
                {
                    reportError($"WASAPI playback error: {args.Exception.Message}");
                }

                stopped.TrySetResult(true);
            };

            var seq = Interlocked.Increment(ref nextSequence);
            handle = new ActivePlayback(output, stopped, isSpeech, seq);
            activePlaybacks.TryAdd(handle, 0);

            using var registration = cancellationToken.Register(static state => ((ActivePlayback)state!).Stop(), handle);
            if (Volatile.Read(ref disposed) != 0 || cancellationToken.IsCancellationRequested)
            {
                handle.Stop();
                await Task.WhenAny(stopped.Task, Task.Delay(500)).ConfigureAwait(false);
                return;
            }

            output.Play();
            await stopped.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            reportError($"Native WASAPI audio playback failed: {ex.Message}");
        }
        finally
        {
            if (handle is not null)
            {
                activePlaybacks.TryRemove(handle, out _);
            }

            try { output?.Dispose(); } catch { }
            source?.Dispose();
            try { device.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        var snapshot = activePlaybacks.Keys.ToArray();
        foreach (var playback in snapshot)
        {
            playback.Stop();
        }

        if (snapshot.Length > 0)
        {
            try
            {
                Task.WhenAll(snapshot.Select(static p => p.StoppedTask)).Wait(TimeSpan.FromMilliseconds(500));
            }
            catch
            {
            }
        }
    }

    private sealed class ActivePlayback(
        WasapiOut output,
        TaskCompletionSource<bool> stopped,
        bool isSpeech,
        long sequence)
    {
        private int stopping;

        public bool IsSpeech { get; } = isSpeech;
        public long Sequence { get; } = sequence;
        public Task StoppedTask => stopped.Task;

        public void Stop()
        {
            if (Interlocked.Exchange(ref stopping, 1) != 0)
            {
                return;
            }

            try
            {
                output.Stop();
                // Allow WasapiOut's render thread to raise PlaybackStopped cleanly before
                // PlayCoreAsync disposes the device; release after a bounded timeout if it never fires.
                _ = Task.Delay(500).ContinueWith(
                    static (_, state) => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                    stopped,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            catch
            {
                stopped.TrySetResult(true);
            }
        }
    }

    private sealed class PlaybackSource(ISampleProvider provider, IDisposable[] ownedResources) : IDisposable
    {
        public ISampleProvider Provider { get; } = provider;

        public void Dispose()
        {
            foreach (var resource in ownedResources)
            {
                try { resource.Dispose(); } catch { }
            }
        }
    }
}
