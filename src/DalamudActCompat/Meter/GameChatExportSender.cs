using Dalamud.Plugin.Services;
using DalamudActCompat.Infrastructure.Logging;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace DalamudActCompat.Meter;

/// <summary>
/// Sends user-initiated encounter export summaries to whitelisted FFXIV chat channels
/// on the Dalamud framework thread with strict sanitization and rate limiting.
/// </summary>
public sealed class GameChatExportSender : IDisposable
{
    private static readonly TimeSpan LineSpacing = TimeSpan.FromMilliseconds(160);
    private readonly IFramework framework;
    private readonly PluginLogger logger;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim sendGate = new(1, 1);
    private bool disposed;

    public GameChatExportSender(IFramework framework, PluginLogger logger)
    {
        this.framework = framework;
        this.logger = logger;
    }

    public Task<bool> SendCommandsAsync(IReadOnlyList<string> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (disposed || commands.Count == 0)
        {
            return Task.FromResult(false);
        }

        var validated = new List<string>(Math.Min(commands.Count, EncounterTextExporter.MaximumChatLinesPerExport));
        foreach (var command in commands)
        {
            if (validated.Count >= EncounterTextExporter.MaximumChatLinesPerExport)
            {
                break;
            }

            if (EncounterTextExporter.IsAllowedChatCommand(command))
            {
                validated.Add(command);
            }
        }

        if (validated.Count == 0)
        {
            return Task.FromResult(false);
        }

        return SendValidatedAsync(validated, lifetime.Token);
    }

    private async Task<bool> SendValidatedAsync(IReadOnlyList<string> commands, CancellationToken cancellationToken)
    {
        try
        {
            await sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        try
        {
            for (var index = 0; index < commands.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var line = commands[index];
                await framework.RunOnFrameworkThread(() => ExecuteChatLine(line)).ConfigureAwait(false);
                if (index + 1 < commands.Count)
                {
                    await Task.Delay(LineSpacing, cancellationToken).ConfigureAwait(false);
                }
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            logger.Warning($"Failed to send encounter summary to game chat: {ex.Message}");
            return false;
        }
        finally
        {
            sendGate.Release();
        }
    }

    private static unsafe void ExecuteChatLine(string command)
    {
        var uiModule = UIModule.Instance();
        if (uiModule is null)
        {
            throw new InvalidOperationException("FFXIV UIModule is unavailable.");
        }

        var shellModule = uiModule->GetRaptureShellModule();
        if (shellModule is null)
        {
            throw new InvalidOperationException("FFXIV RaptureShellModule is unavailable.");
        }

        using var message = new Utf8String(command);
        shellModule->ExecuteCommandInner(&message, uiModule);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        sendGate.Dispose();
    }
}
