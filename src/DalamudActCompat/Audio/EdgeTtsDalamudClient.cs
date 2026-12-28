using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace DalamudActCompat.Audio;

public sealed record EdgeTtsSpeakResult(bool Succeeded, string? Error = null, bool IsTransient = false);

public interface IEdgeTtsBridge
{
    EdgeTtsStatus GetStatus();

    Task<EdgeTtsSpeakResult> TrySpeakAsync(
        string text,
        AudioSettings settings,
        CancellationToken cancellationToken);

    void Stop();

    bool TryOpenSettings();
}

/// <summary>
/// Integrates with AtmoOmen's EdgeTTS.Dalamud plugin via Dalamud IPC.
/// Supports both latest upstream signatures (<c>object?</c> option args + <c>EdgeTTS.Stop</c>)
/// and legacy 1.0.1.0 signatures (<c>int?</c> option args). Preflights synthesis with a short
/// timeout before playback so silent upstream 403 errors fail fast and allow fallback.
/// </summary>
public sealed class EdgeTtsDalamudClient : IEdgeTtsBridge
{
    public const string PluginInternalName = "EdgeTTS.Dalamud";
    public const string SpeakIpcName = "EdgeTTS.Speak";
    public const string SpeakWithOptionsIpcName = "EdgeTTS.SpeakWithOptions";
    public const string SynthesizeAsyncIpcName = "EdgeTTS.SynthesizeAsync";
    public const string SynthesizeWithOptionsAsyncIpcName = "EdgeTTS.SynthesizeWithOptionsAsync";
    public const string StopIpcName = "EdgeTTS.Stop";
    public const string SettingsCommand = "/edgetts";

    internal static readonly TimeSpan ModernSynthesisPreflightTimeout = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan LegacySynthesisPreflightTimeout = TimeSpan.FromSeconds(2.5);

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager? commandManager;
    private readonly ICallGateSubscriber<string, object> speakSubscriber;
    private readonly ICallGateSubscriber<string, object?, object?, object?, object> speakWithOptionsModernSubscriber;
    private readonly ICallGateSubscriber<string, int?, int?, int?, object> speakWithOptionsLegacySubscriber;
    private readonly ICallGateSubscriber<string, CancellationToken, Task> synthesizeAsyncSubscriber;
    private readonly ICallGateSubscriber<string, object?, object?, object?, CancellationToken, Task> synthesizeWithOptionsModernSubscriber;
    private readonly ICallGateSubscriber<string, int?, int?, int?, CancellationToken, Task> synthesizeWithOptionsLegacySubscriber;
    private readonly ICallGateSubscriber<object> stopSubscriber;

    public EdgeTtsDalamudClient(
        IDalamudPluginInterface pluginInterface,
        ICommandManager? commandManager = null)
    {
        this.pluginInterface = pluginInterface ?? throw new ArgumentNullException(nameof(pluginInterface));
        this.commandManager = commandManager;
        speakSubscriber = pluginInterface.GetIpcSubscriber<string, object>(SpeakIpcName);
        speakWithOptionsModernSubscriber = pluginInterface.GetIpcSubscriber<string, object?, object?, object?, object>(SpeakWithOptionsIpcName);
        speakWithOptionsLegacySubscriber = pluginInterface.GetIpcSubscriber<string, int?, int?, int?, object>(SpeakWithOptionsIpcName);
        synthesizeAsyncSubscriber = pluginInterface.GetIpcSubscriber<string, CancellationToken, Task>(SynthesizeAsyncIpcName);
        synthesizeWithOptionsModernSubscriber = pluginInterface.GetIpcSubscriber<string, object?, object?, object?, CancellationToken, Task>(SynthesizeWithOptionsAsyncIpcName);
        synthesizeWithOptionsLegacySubscriber = pluginInterface.GetIpcSubscriber<string, int?, int?, int?, CancellationToken, Task>(SynthesizeWithOptionsAsyncIpcName);
        stopSubscriber = pluginInterface.GetIpcSubscriber<object>(StopIpcName);
    }

    public EdgeTtsStatus GetStatus()
    {
        var installed = false;
        var loaded = false;
        string? version = null;
        try
        {
            foreach (var plugin in pluginInterface.InstalledPlugins)
            {
                if (!string.Equals(plugin.InternalName, PluginInternalName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                installed = true;
                if (plugin.IsLoaded)
                {
                    loaded = true;
                    version = plugin.Version.ToString();
                }
                else
                {
                    version ??= plugin.Version.ToString();
                }
            }
        }
        catch
        {
            // InstalledPlugins may throw during early unload; fall through to IPC gate check.
        }

        var ipcReady = false;
        var supportsStop = false;
        try
        {
            ipcReady = speakSubscriber.HasAction || speakWithOptionsModernSubscriber.HasAction;
            supportsStop = stopSubscriber.HasAction;
        }
        catch
        {
            ipcReady = false;
            supportsStop = false;
        }

        return new EdgeTtsStatus(installed, loaded || ipcReady, ipcReady, version, supportsStop);
    }

    internal static TimeSpan GetPreflightTimeout(EdgeTtsStatus status)
        => status.IsLegacyV1Protocol ? LegacySynthesisPreflightTimeout : ModernSynthesisPreflightTimeout;

    public async Task<EdgeTtsSpeakResult> TrySpeakAsync(
        string text,
        AudioSettings settings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new EdgeTtsSpeakResult(true);
        }

        var status = GetStatus();
        var preflightTimeout = GetPreflightTimeout(status);

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(preflightTimeout);

            if (settings.EdgeTtsOverrideOptions)
            {
                var (speed, pitch, volume) = ClampEdgeTtsOptions(settings);
                await PreflightSynthesizeWithOptionsAsync(text, speed, pitch, volume, timeoutCts.Token)
                    .ConfigureAwait(false);
                InvokeSpeakWithOptions(text, speed, pitch, volume);
                return new EdgeTtsSpeakResult(true);
            }

            // The plugin does not say what speed it is set to, so this is relative to a normal one.
            // Everything else stays as the player set it there.
            if (settings.SpeedPercent != 100 && speakWithOptionsModernSubscriber.HasAction)
            {
                var speed = Math.Clamp(settings.SpeedPercent, 1, 200);
                await PreflightSynthesizeWithOptionsAsync(text, speed, null, null, timeoutCts.Token).ConfigureAwait(false);
                InvokeSpeakWithOptions(text, speed, null, null);
                return new EdgeTtsSpeakResult(true);
            }

            if (synthesizeAsyncSubscriber.HasFunction)
            {
                var task = synthesizeAsyncSubscriber.InvokeFunc(text, timeoutCts.Token);
                if (task is not null)
                {
                    await task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
            }

            if (speakSubscriber.HasAction)
            {
                speakSubscriber.InvokeAction(text);
                return new EdgeTtsSpeakResult(true);
            }

            if (speakWithOptionsModernSubscriber.HasAction)
            {
                InvokeSpeakWithOptions(text, null, null, null);
                return new EdgeTtsSpeakResult(true);
            }

            return new EdgeTtsSpeakResult(false, "EdgeTTS.Dalamud IPC is not active.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (status.IsLegacyV1Protocol)
            {
                return new EdgeTtsSpeakResult(
                    false,
                    "EdgeTTS.Dalamud synthesis timed out (legacy v1 403 or slow network).",
                    IsTransient: false);
            }

            return new EdgeTtsSpeakResult(
                false,
                $"EdgeTTS.Dalamud synthesis timed out after {preflightTimeout.TotalSeconds:0.#}s (slow network).",
                IsTransient: true);
        }
        catch (IpcNotReadyError)
        {
            return new EdgeTtsSpeakResult(false, "EdgeTTS.Dalamud IPC is not ready.");
        }
        catch (IpcError ex)
        {
            return new EdgeTtsSpeakResult(false, $"EdgeTTS.Dalamud IPC failed: {ex.Message}");
        }
        catch (Exception ex)
        {
            var detail = ex.GetBaseException().Message;
            return new EdgeTtsSpeakResult(false, $"EdgeTTS.Dalamud synthesis failed: {detail}");
        }
    }

    public void Stop()
    {
        try
        {
            if (stopSubscriber.HasAction)
            {
                stopSubscriber.InvokeAction();
            }
        }
        catch
        {
        }
    }

    public bool TryOpenSettings()
    {
        if (commandManager is null)
        {
            return false;
        }

        try
        {
            return commandManager.ProcessCommand(SettingsCommand);
        }
        catch
        {
            return false;
        }
    }

    private async Task PreflightSynthesizeWithOptionsAsync(
        string text,
        int? speed,
        int? pitch,
        int? volume,
        CancellationToken cancellationToken)
    {
        if (!synthesizeWithOptionsModernSubscriber.HasFunction)
        {
            if (synthesizeAsyncSubscriber.HasFunction)
            {
                var fallbackTask = synthesizeAsyncSubscriber.InvokeFunc(text, cancellationToken);
                if (fallbackTask is not null)
                {
                    await fallbackTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            return;
        }

        try
        {
            var task = synthesizeWithOptionsModernSubscriber.InvokeFunc(text, speed, pitch, volume, cancellationToken);
            if (task is not null)
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IpcTypeMismatchError)
        {
            // Compatibility with EdgeTTS.Dalamud 1.0.1.0 which registered int? instead of object?.
            var task = synthesizeWithOptionsLegacySubscriber.InvokeFunc(text, speed, pitch, volume, cancellationToken);
            if (task is not null)
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void InvokeSpeakWithOptions(string text, int? speed, int? pitch, int? volume)
    {
        if (!speakWithOptionsModernSubscriber.HasAction)
        {
            speakSubscriber.InvokeAction(text);
            return;
        }

        try
        {
            speakWithOptionsModernSubscriber.InvokeAction(text, speed, pitch, volume);
        }
        catch (IpcTypeMismatchError)
        {
            speakWithOptionsLegacySubscriber.InvokeAction(text, speed, pitch, volume);
        }
    }

    internal static (int Speed, int Pitch, int Volume) ClampEdgeTtsOptions(AudioSettings settings)
    {
        var speed = Math.Clamp(settings.EdgeTtsSpeed, 1, 200);
        var pitch = Math.Clamp(settings.EdgeTtsPitch, 1, 200);
        var combinedVolume = (int)Math.Round(
            Math.Clamp(settings.EdgeTtsVolume, 0, 100) * (Math.Clamp(settings.MasterVolume, 0, 100) / 100.0));
        return (speed, pitch, Math.Clamp(combinedVolume, 0, 100));
    }
}
