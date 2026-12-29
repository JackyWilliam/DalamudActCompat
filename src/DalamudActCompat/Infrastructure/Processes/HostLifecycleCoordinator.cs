using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Infrastructure.Processes;

// One flag per Host.
internal readonly record struct HostSelection(bool Shared, bool Matcha, bool Generic);

// Asked again after every wait, because signing out or removing a plugin can happen meanwhile.
internal sealed record HostStartRules(
    Func<bool> AccessAllowed,
    Func<bool> MatchaConfigured,
    Func<bool> GenericConfigured);

internal enum HostReconnectResult
{
    AllBack,
    SomeStayedDown,
    AccessEnded,
}

// Decides in which order the three Hosts start and stop, and whether a start may override a pause
// the player asked for. Matcha needs a running shared Host; the generic Host depends on neither.
// Each supervisor keeps its own process, retries and pause flag, because only its lifecycle lock
// can guard them.
internal sealed class HostLifecycleCoordinator(
    IManagedHost shared,
    IManagedHost matcha,
    IManagedHost generic,
    HostStartRules rules,
    Action<bool> routeMatchaEvents,
    PluginLogger logger)
{
    private readonly SemaphoreSlim topologyLock = new(1, 1);
    private string topologyOwner = "none";

    public HostSelection Running => new(IsRunning(shared), IsRunning(matcha), IsRunning(generic));

    // Held for a whole operation that touches several Hosts, so two of them cannot interleave.
    // An operation that also needs the cactbot file gate takes that gate first.
    public async Task<IDisposable> EnterAsync(string operation, CancellationToken cancellationToken = default)
    {
        await topologyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        return Own(operation);
    }

    // ---- Whole operations. These take the topology lock themselves. ----

    public async Task StartAllAsync(Func<bool> mayStart, CancellationToken cancellationToken)
    {
        if (!mayStart())
        {
            logger.Information("ACT plugin Host startup skipped because DACT is not allowed to start services.");
            return;
        }

        try
        {
            using var topology = await EnterAsync("Host startup", cancellationToken).ConfigureAwait(false);
            if (!mayStart())
            {
                return;
            }
            await HostStartupSequence.StartAsync(
                async token =>
                {
                    if (!await shared.StartAutomaticallyAsync(token).ConfigureAwait(false)) return false;
                    await shared.WaitForPluginStartupAsync(token).ConfigureAwait(false);
                    return true;
                },
                token => StartMatchaAsync(token, throwOnFailure: true),
                token => StartGenericAsync(token),
                (role, ex) => logger.Error(ex, $"ACT Host '{role}' startup failed; other independent roles may continue."),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.Information("Independent ACT Host startup was cancelled by plugin shutdown or sign-out.");
        }
        catch (Exception ex)
        {
            logger.Error(
                ex,
                "Independent ACT Host did not start. In-process parsing and overlays remain available, " +
                "but traditional ACT plugins stay unloaded because hard crash isolation is not active.");
        }
    }

    // The final stop after access ended. whileStopped runs under the same lock, for a component
    // that an operation holding it could have resumed.
    public async Task StopAllAsync(string reason, Func<Task>? whileStopped = null)
    {
        try
        {
            // Final stops must not be skipped because another topology operation is slow.
            // Holders only have cooperative deadlines, which a synchronous parser stop or file
            // call can outlast, so keep ownership of the stop and name the holder meanwhile.
            while (!await topologyLock.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false))
            {
                logger.Warning(
                    $"{reason} is still waiting for '{Volatile.Read(ref topologyOwner)}'; " +
                    "ACT services will be stopped once it finishes.");
            }
            using var topology = Own($"{reason} stop");
            await StopEveryHostAsync(reason).ConfigureAwait(false);
            if (whileStopped is not null)
            {
                await whileStopped().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"{reason} could not acquire the ACT Host topology lock.");
        }
    }

    public async Task StopAllForSimplifiedModeAsync()
    {
        using var topology = await EnterAsync("simplified mode stop").ConfigureAwait(false);
        if (await StopEveryHostAsync("Simplified mode").ConfigureAwait(false))
        {
            logger.Information("Simplified mode stopped every DACT-managed ACT plugin host.");
        }
    }

    public async Task RestartSharedAsync()
    {
        using var topology = await EnterAsync("shared Host UI restart").ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await shared.StopAsync(timeout.Token).ConfigureAwait(false);
            if (!rules.AccessAllowed())
            {
                return;
            }
            await shared.StartAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "ACT Host UI restart failed.");
        }
    }

    public async Task RestartMatchaAsync()
    {
        using var topology = await EnterAsync("Matcha Host UI restart").ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await StopMatchaAsync(timeout.Token).ConfigureAwait(false);
            if (!rules.AccessAllowed())
            {
                return;
            }
            if (!IsRunning(shared))
            {
                logger.Warning("Matcha Host was not restarted because the shared ACT Host is not running.");
                return;
            }

            await shared.WaitForPluginStartupAsync(timeout.Token).ConfigureAwait(false);
            await StartMatchaAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            routeMatchaEvents(false);
            logger.Error(ex, "Matcha Host UI restart failed; the shared ACT Host was not restarted.");
        }
    }

    public async Task RestartGenericAsync()
    {
        using var topology = await EnterAsync("generic Host UI restart").ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await StopUnlessStoppedAsync(generic, timeout.Token).ConfigureAwait(false);
            await StartGenericAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Generic ACT Host UI restart failed.");
        }
    }

    // Every Host reads the region while it connects, and changing it under loaded ACT plugins is
    // unsafe, so each running one has to reconnect. Each has its own deadline and error boundary,
    // because nothing restarts a Host that was stopped here.
    public async Task<HostReconnectResult> ReconnectRunningAsync(CancellationToken sessionToken)
    {
        const string operation = "Game region switch";
        using var topology = await EnterAsync(operation).ConfigureAwait(false);
        if (!MayStart())
        {
            return HostReconnectResult.AccessEnded;
        }

        var before = Running;
        // A stop that fails is only logged: whether the Host is back depends on its next start.
        if (before.Generic)
        {
            await StopWithinDeadlineAsync(operation, "generic Host", generic).ConfigureAwait(false);
        }
        if (before.Matcha)
        {
            routeMatchaEvents(false);
            await StopWithinDeadlineAsync(operation, "Matcha Host", matcha).ConfigureAwait(false);
        }
        if (before.Shared)
        {
            await StopWithinDeadlineAsync(operation, "shared Host", shared).ConfigureAwait(false);
        }

        // Matcha cannot come back without the shared Host it depends on.
        var allBack = !before.Matcha || before.Shared;
        await HostStartupSequence.StartAsync(
            async token =>
            {
                if (!before.Shared || !MayStart()) return false;
                await RestoreSharedAsync(token).ConfigureAwait(false);
                return true;
            },
            token => before.Matcha && MayStart() ? StartMatchaAsync(token, throwOnFailure: true) : Task.CompletedTask,
            token => before.Generic && MayStart() ? StartGenericAsync(token) : Task.CompletedTask,
            (role, ex) =>
            {
                allBack = false;
                logger.Error(ex, $"ACT Host '{role}' did not come back after the game region switch.");
            },
            CancellationToken.None).ConfigureAwait(false);

        // The stop that waits for the lock takes down whatever came back.
        if (!MayStart()) return HostReconnectResult.AccessEnded;
        return allBack ? HostReconnectResult.AllBack : HostReconnectResult.SomeStayedDown;

        // Unload cancels the session and waits for this operation while access still looks allowed.
        bool MayStart() => rules.AccessAllowed() && !sessionToken.IsCancellationRequested;
    }

    // A pause lasts until the player starts that Host again; no operation below may end it.
    public Task PauseSharedAsync() => PauseAsync("shared Host", shared);

    public Task PauseMatchaAsync() => PauseAsync("Matcha Host", matcha);

    public Task PauseGenericAsync() => PauseAsync("generic Host", generic);

    private async Task PauseAsync(string name, IManagedHost host)
    {
        using var topology = await EnterAsync($"{name} UI stop").ConfigureAwait(false);
        try
        {
            if (host == matcha) routeMatchaEvents(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await host.StopAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"{name} UI stop failed.");
        }
    }

    // ---- Steps of a longer operation. The caller holds the topology lock from EnterAsync. ----

    // Restarts the Hosts whose permissions changed and starts configured ones that are not running.
    public async Task RefreshPermissionsAsync(
        HostSelection changed,
        CancellationToken stopDeadline,
        CancellationToken sessionToken)
    {
        var matchaConfigured = rules.MatchaConfigured();
        // A running Host keeps the capability snapshot it started with. Stop Matcha
        // before any shared-Host dependency check, so a revocation always takes effect.
        if (!matchaConfigured || (changed.Matcha && IsRunning(matcha)))
        {
            routeMatchaEvents(false);
            try
            {
                await StopUnlessStoppedAsync(matcha, stopDeadline).ConfigureAwait(false);
                if (!matchaConfigured)
                {
                    logger.Information("Matcha was disabled without restarting the shared ACT Host.");
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Matcha Host could not be stopped for its permission refresh.");
            }
        }

        // Each role gets its own deadline and error boundary, as at startup: a failed
        // or slow shared restart must not leave generic grants unapplied.
        await HostStartupSequence.StartAsync(
                async token =>
                {
                    if (rules.AccessAllowed() && changed.Shared &&
                        await shared.RestartAsync(token).ConfigureAwait(false))
                    {
                        logger.Information("Shared ACT Host restarted after its configuration changed.");
                    }

                    if (IsRunning(shared))
                    {
                        return true;
                    }

                    if (matchaConfigured && !IsRunning(matcha))
                    {
                        logger.Warning(
                            "Matcha configuration was saved, but its Host remains stopped because the shared ACT Host is not running.");
                    }
                    return false;
                },
                async token =>
                {
                    if (!matchaConfigured)
                    {
                        return;
                    }

                    await shared.WaitForPluginStartupAsync(token).ConfigureAwait(false);
                    if (!IsRunning(matcha))
                    {
                        await StartMatchaAsync(token).ConfigureAwait(false);
                    }
                },
                async token =>
                {
                    if (!rules.GenericConfigured())
                    {
                        await StopUnlessStoppedAsync(generic, token).ConfigureAwait(false);
                        return;
                    }
                    if (IsRunning(generic))
                    {
                        if (!changed.Generic) return;
                        await generic.StopAsync(token).ConfigureAwait(false);
                    }
                    await StartGenericAsync(token).ConfigureAwait(false);
                },
                (role, ex) => logger.Error(
                    ex,
                    $"ACT Host '{role}' permission refresh failed; the other Hosts were refreshed independently."),
                sessionToken,
                TimeSpan.FromSeconds(20))
            .ConfigureAwait(false);
    }

    public async Task StopForPackageChangeAsync(IManagedHost target, CancellationToken cancellationToken)
    {
        // A shared-host restart also invalidates Matcha's dependency on that host.
        if (target == shared || target == matcha)
        {
            routeMatchaEvents(false);
            await StopUnlessStoppedAsync(matcha, cancellationToken).ConfigureAwait(false);
        }
        await StopUnlessStoppedAsync(target, cancellationToken).ConfigureAwait(false);
    }

    // Only consenting to a plugin is an explicit start. Removing one, or cleaning up after a
    // failed preflight, restores the previous topology and must keep a user's Host pause.
    public async Task StartAfterPackageChangeAsync(
        IManagedHost target,
        bool userRequested,
        CancellationToken cancellationToken)
    {
        if (!rules.AccessAllowed()) return;
        if (target == generic)
        {
            await StartGenericAsync(cancellationToken, userRequested).ConfigureAwait(false);
            return;
        }

        if (target == shared)
        {
            if (!await StartAsync(shared, userRequested, cancellationToken).ConfigureAwait(false)) return;
            await shared.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
        }
        if (IsRunning(shared))
        {
            await StartMatchaAsync(cancellationToken, throwOnFailure: true,
                userRequested: userRequested && target == matcha).ConfigureAwait(false);
        }
    }

    // Callers make sure the shared Host finished its plugin startup first.
    public async Task StartMatchaAsync(
        CancellationToken cancellationToken,
        bool throwOnFailure = false,
        bool userRequested = false)
    {
        if (!rules.AccessAllowed())
        {
            routeMatchaEvents(false);
            return;
        }
        if (!rules.MatchaConfigured())
        {
            routeMatchaEvents(false);
            await StopUnlessStoppedAsync(matcha, cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            routeMatchaEvents(true);
            if (!rules.AccessAllowed() ||
                !await StartAsync(matcha, userRequested, cancellationToken).ConfigureAwait(false))
            {
                routeMatchaEvents(false);
                return;
            }
            await matcha.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
            logger.Information(
                "Matcha dedicated Host started after the shared ACT Host completed plugin initialization.");
        }
        catch (Exception ex)
        {
            routeMatchaEvents(false);
            logger.Error(
                ex,
                "Matcha dedicated Host did not start. The shared ACT Host and all existing extensions remain untouched.");
            if (throwOnFailure)
            {
                throw;
            }
        }
    }

    public async Task StartGenericAsync(CancellationToken cancellationToken, bool userRequested = false)
    {
        if (!rules.AccessAllowed())
        {
            return;
        }
        if (!rules.GenericConfigured())
        {
            await StopUnlessStoppedAsync(generic, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!await StartAsync(generic, userRequested, cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        await generic.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
        logger.Information("Generic ACT Host is running for user-installed non-specialized plugins.");
    }

    // For a caller that already knows the shared Host is running but not how far it got. Throws
    // when Matcha does not start, because only the caller can tell the player.
    public async Task ResumeMatchaAsync(CancellationToken cancellationToken)
    {
        await shared.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
        await StartMatchaAsync(cancellationToken, throwOnFailure: true).ConfigureAwait(false);
    }

    // Either brings back a Host the operation stopped itself or was asked for by the player, so there
    // is no pause to respect. The caller has just checked that access still exists.
    public Task StartSharedAsync(CancellationToken cancellationToken) => shared.StartAsync(cancellationToken);

    public Task StopSharedAsync(CancellationToken cancellationToken) => shared.StopAsync(cancellationToken);

    // For a file a plugin reads while it loads and writes back while it unloads. The shared Host
    // comes back even when the change failed.
    public async Task RestartSharedAroundAsync(Action change, CancellationToken cancellationToken)
    {
        await shared.StopAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            change();
        }
        finally
        {
            if (rules.AccessAllowed())
            {
                await shared.StartAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task RestoreSharedAsync(CancellationToken cancellationToken)
    {
        await shared.StartAsync(cancellationToken).ConfigureAwait(false);
        await shared.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
    }

    // Quiets the given Hosts for work on their files. The gate closes even when Matcha is not
    // running, because its next start opens it again.
    public async Task StopAsync(HostSelection hosts, CancellationToken cancellationToken)
    {
        routeMatchaEvents(false);
        if (hosts.Matcha) await matcha.StopAsync(cancellationToken).ConfigureAwait(false);
        if (hosts.Generic) await generic.StopAsync(cancellationToken).ConfigureAwait(false);
        if (hosts.Shared) await shared.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopMatchaAsync(CancellationToken cancellationToken)
    {
        // Closed first, so no event is queued for a Host that is going away.
        routeMatchaEvents(false);
        await matcha.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DisposeHostsAsync()
    {
        var steps = new ShutdownSteps(logger);
        steps.Run("Matcha event routing", () => routeMatchaEvents(false));
        await steps.RunAsync("Matcha Host", () => matcha.DisposeAsync().AsTask()).ConfigureAwait(false);
        await steps.RunAsync("Generic Host", () => generic.DisposeAsync().AsTask()).ConfigureAwait(false);
        await steps.RunAsync("Shared Host", () => shared.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    private static bool IsRunning(IManagedHost host) => host.State == HostSupervisorState.Running;

    private static async Task<bool> StartAsync(IManagedHost host, bool userRequested, CancellationToken cancellationToken)
    {
        if (!userRequested)
        {
            return await host.StartAutomaticallyAsync(cancellationToken).ConfigureAwait(false);
        }
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static Task StopUnlessStoppedAsync(IManagedHost host, CancellationToken cancellationToken)
        => host.State == HostSupervisorState.Stopped ? Task.CompletedTask : host.StopAsync(cancellationToken);

    // Matcha goes before the shared Host it depends on. Returns whether all of them stopped cleanly.
    private async Task<bool> StopEveryHostAsync(string reason)
    {
        var genericStopped = await StopWithinDeadlineAsync(reason, "generic Host", generic).ConfigureAwait(false);
        var matchaStopped = await StopWithinDeadlineAsync(reason, "Matcha Host", matcha).ConfigureAwait(false);
        var sharedStopped = await StopWithinDeadlineAsync(reason, "shared Host", shared).ConfigureAwait(false);
        return genericStopped && matchaStopped && sharedStopped;
    }

    private async Task<bool> StopWithinDeadlineAsync(string reason, string name, IManagedHost host)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await host.StopAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            // Continue with the other Hosts, so one broken extension cannot keep them alive
            // after access has been revoked.
            logger.Error(ex, $"{reason} could not stop {name} cleanly.");
            return false;
        }
    }

    private Ownership Own(string operation)
    {
        // Only the current holder writes this, so a long-waiting stop can name the operation.
        Volatile.Write(ref topologyOwner, $"{operation} (since {DateTimeOffset.Now:HH:mm:ss})");
        return new Ownership(topologyLock);
    }

    private sealed class Ownership(SemaphoreSlim held) : IDisposable
    {
        public void Dispose() => held.Release();
    }
}
