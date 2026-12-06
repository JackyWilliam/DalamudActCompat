using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DalamudActCompat.Audio;

public sealed record PcmAudioBuffer(
    byte[] Data,
    int SampleRate,
    int BitsPerSample,
    int Channels);

/// <summary>
/// Synthesizes text to in-memory PCM audio via Windows SAPI 5 COM on a dedicated STA thread,
/// supporting both classic Desktop SAPI voices and Windows 10/11 OneCore voices. Because output
/// stays in memory, the caller can route playback to any independent WASAPI audio device.
/// </summary>
public sealed class NativeWindowsSpeechSynthesizer : IDisposable
{
    private const string ClassicVoicesCategory = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices";
    private const string OneCoreVoicesCategory = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices";

    // SpeechAudioFormatType.SAFT22kHz16BitMono = 22 (22050 Hz, 16-bit, mono PCM).
    private const int Saft22kHz16BitMono = 22;
    private const int OutputSampleRate = 22050;
    private const int OutputBitsPerSample = 16;
    private const int OutputChannels = 1;

    private readonly BlockingCollection<WorkItem> workQueue = new(new ConcurrentQueue<WorkItem>());
    private readonly Thread staThread;
    private int disposed;

    public NativeWindowsSpeechSynthesizer()
    {
        staThread = new Thread(RunStaLoop)
        {
            IsBackground = true,
            Name = "DACT-NativeSpeech-STA",
        };
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
    }

    public Task<IReadOnlyList<NativeSpeechVoiceInfo>> GetVoicesAsync(
        bool includeOneCore,
        CancellationToken cancellationToken = default)
        => EnqueueAsync<IReadOnlyList<NativeSpeechVoiceInfo>>(
            () => EnumerateVoicesOnSta(includeOneCore),
            cancellationToken);

    public Task<PcmAudioBuffer?> SynthesizeAsync(
        string text,
        string? voiceId,
        int rate,
        bool includeOneCore,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult<PcmAudioBuffer?>(null);
        }

        var clampedRate = Math.Clamp(rate, -10, 10);
        return EnqueueAsync(
            () => SynthesizeOnSta(text, voiceId, clampedRate, includeOneCore),
            cancellationToken);
    }

    private Task<T> EnqueueAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return Task.FromCanceled<T>(new CancellationToken(true));
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancellationToken.IsCancellationRequested)
        {
            tcs.TrySetCanceled(cancellationToken);
            return tcs.Task;
        }

        var item = new WorkItem(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                tcs.TrySetResult(action());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        try
        {
            workQueue.Add(item, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            tcs.TrySetCanceled();
        }
        catch (OperationCanceledException)
        {
            tcs.TrySetCanceled(cancellationToken);
        }

        return tcs.Task;
    }

    private void RunStaLoop()
    {
        foreach (var item in workQueue.GetConsumingEnumerable())
        {
            try
            {
                item.Execute();
            }
            catch
            {
                // Individual TaskCompletionSources capture all caller-visible exceptions.
            }
        }
    }

    private static IReadOnlyList<NativeSpeechVoiceInfo> EnumerateVoicesOnSta(bool includeOneCore)
    {
        var results = new List<NativeSpeechVoiceInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        CollectCategoryVoices(ClassicVoicesCategory, isOneCore: false, results, seen);
        if (includeOneCore)
        {
            CollectCategoryVoices(OneCoreVoicesCategory, isOneCore: true, results, seen);
        }

        return results;
    }

    private static void CollectCategoryVoices(
        string categoryId,
        bool isOneCore,
        List<NativeSpeechVoiceInfo> results,
        HashSet<string> seen)
    {
        object? category = null;
        object? tokens = null;
        try
        {
            var categoryType = Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory");
            if (categoryType is null)
            {
                return;
            }

            category = Activator.CreateInstance(categoryType);
            if (category is null)
            {
                return;
            }

            InvokeMethod(category, "SetId", categoryId, false);
            tokens = InvokeMethod(category, "EnumerateTokens", string.Empty, string.Empty);
            if (tokens is null)
            {
                return;
            }

            var count = Convert.ToInt32(GetProperty(tokens, "Count") ?? 0);
            for (var i = 0; i < count; i++)
            {
                object? token = null;
                try
                {
                    token = InvokeMethod(tokens, "Item", i);
                    if (token is null)
                    {
                        continue;
                    }

                    var id = GetProperty(token, "Id")?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    {
                        continue;
                    }

                    var description = InvokeMethod(token, "GetDescription", 0)?.ToString();
                    var displayName = string.IsNullOrWhiteSpace(description) ? id : description;
                    results.Add(new NativeSpeechVoiceInfo(id, displayName, isOneCore));
                }
                catch
                {
                    // Skip broken or inaccessible voice tokens.
                }
                finally
                {
                    ReleaseCom(token);
                }
            }
        }
        catch
        {
            // OneCore category may not exist on older Windows editions.
        }
        finally
        {
            ReleaseCom(tokens);
            ReleaseCom(category);
        }
    }

    private static PcmAudioBuffer? SynthesizeOnSta(
        string text,
        string? voiceId,
        int rate,
        bool includeOneCore)
    {
        object? voice = null;
        object? stream = null;
        object? format = null;
        object? selectedToken = null;
        try
        {
            var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice")
                ?? throw new InvalidOperationException("Windows SAPI.SpVoice COM class is not available.");
            var streamType = Type.GetTypeFromProgID("SAPI.SpMemoryStream")
                ?? throw new InvalidOperationException("Windows SAPI.SpMemoryStream COM class is not available.");

            voice = Activator.CreateInstance(voiceType)
                ?? throw new InvalidOperationException("Failed to create SAPI.SpVoice instance.");
            stream = Activator.CreateInstance(streamType)
                ?? throw new InvalidOperationException("Failed to create SAPI.SpMemoryStream instance.");

            format = GetProperty(stream, "Format");
            if (format is not null)
            {
                SetProperty(format, "Type", Saft22kHz16BitMono);
            }

            if (!string.IsNullOrWhiteSpace(voiceId))
            {
                selectedToken = TryCreateVoiceToken(voiceId, includeOneCore);
                if (selectedToken is not null)
                {
                    SetProperty(voice, "Voice", selectedToken);
                }
            }

            SetProperty(voice, "Rate", rate);
            SetProperty(voice, "Volume", 100);
            SetProperty(voice, "AudioOutputStream", stream);

            // SVSFDefault (0): synchronous into SpMemoryStream (pure in-memory render).
            InvokeMethod(voice, "Speak", text, 0);

            var raw = InvokeMethod(stream, "GetData");
            if (raw is not byte[] pcmBytes || pcmBytes.Length == 0)
            {
                return null;
            }

            return new PcmAudioBuffer(pcmBytes, OutputSampleRate, OutputBitsPerSample, OutputChannels);
        }
        finally
        {
            if (voice is not null)
            {
                try { SetProperty(voice, "AudioOutputStream", null); } catch { }
            }

            ReleaseCom(selectedToken);
            ReleaseCom(format);
            ReleaseCom(stream);
            ReleaseCom(voice);
        }
    }

    private static object? TryCreateVoiceToken(string voiceId, bool includeOneCore)
    {
        if (!includeOneCore && voiceId.Contains("Speech_OneCore", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        object? token = null;
        try
        {
            var tokenType = Type.GetTypeFromProgID("SAPI.SpObjectToken");
            if (tokenType is null)
            {
                return null;
            }

            token = Activator.CreateInstance(tokenType);
            if (token is null)
            {
                return null;
            }

            InvokeMethod(token, "SetId", voiceId, string.Empty, false);
            return token;
        }
        catch
        {
            ReleaseCom(token);
            return null;
        }
    }

    private static object? InvokeMethod(object target, string name, params object?[] args)
        => target.GetType().InvokeMember(
            name,
            BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
            null,
            target,
            args);

    private static object? GetProperty(object target, string name)
        => target.GetType().InvokeMember(
            name,
            BindingFlags.GetProperty | BindingFlags.Public | BindingFlags.Instance,
            null,
            target,
            null);

    private static void SetProperty(object target, string name, object? value)
        => target.GetType().InvokeMember(
            name,
            BindingFlags.SetProperty | BindingFlags.Public | BindingFlags.Instance,
            null,
            target,
            [value]);

    private static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObject);
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        workQueue.CompleteAdding();
        if (staThread.IsAlive && Thread.CurrentThread != staThread)
        {
            staThread.Join(TimeSpan.FromSeconds(2));
        }

        if (!staThread.IsAlive)
        {
            workQueue.Dispose();
        }
    }

    private sealed record WorkItem(Action Execute);
}
