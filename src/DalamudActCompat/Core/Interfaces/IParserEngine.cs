using DalamudActCompat.Parser;

namespace DalamudActCompat.Core.Interfaces;

public interface IParserEngine : IAsyncDisposable
{
    event EventHandler<ParserStatus>? StatusChanged;

    ParserStatus Status { get; }

    // A pending/failed restart can leave saved settings ahead of the currently open writer.
    string? ActiveLogDirectory => null;

    // Returns the status this call ended in; Status may already belong to a later operation.
    // A failed start is Faulted, parsing switched off is Disabled, and a start interrupted by
    // the token is Stopped. It only throws when it never got to start: cancelled while waiting
    // for another operation, or disposed.
    Task<ParserStatus> StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    // Same result as StartAsync.
    Task<ParserStatus> RestartAsync(CancellationToken cancellationToken);

    void ResetCurrentEncounter();
}
