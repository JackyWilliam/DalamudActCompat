namespace DalamudActCompat.Infrastructure.Processes;

// The part of a Host that starting and stopping it needs. Sending events to it belongs to the
// event routing, which keeps the supervisor itself.
internal interface IManagedHost : IAsyncDisposable
{
    HostSupervisorState State { get; }

    // An explicit start: it also ends a pause the player asked for.
    Task StartAsync(CancellationToken cancellationToken);

    // Returns false when the player paused this Host or it kept failing.
    Task<bool> StartAutomaticallyAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken, bool userRequested = false);

    // Returns false when the Host was stopped on purpose, before or during the restart.
    Task<bool> RestartAsync(CancellationToken cancellationToken);

    Task WaitForPluginStartupAsync(CancellationToken cancellationToken);
}
