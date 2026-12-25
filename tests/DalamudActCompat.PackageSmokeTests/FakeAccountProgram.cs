using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

// 测试程序自己兼任“假的账号程序”。AccountClient 照常启动它、核对进程号、收发管道消息，
// 于是可以测真程序不会配合的情况：崩溃、卡死、版本不一致、封禁。这里没有任何服务器接口。
// 启动参数里的测试地址在这里是一个目录，父进程用里面的文件指定它启动时的行为。
internal static class FakeAccountProgram
{
    internal const string StateFile = "state.json";
    internal const string RefuseVersionFile = "refuse-version";
    internal const string RefuseStartFile = "refuse-start";
    internal const string EarlierRevisionFile = "earlier-revision";
    internal const string RefuseRollbackFile = "refuse-rollback";
    internal const string LogFile = "requests.log";
    internal const string CloudFile = "cloud.zip";
    internal const string RollbackFile = "rollback.saved";
    internal const string SetState = "test-state";
    internal const string Exit = "test-exit";
    internal const string Hang = "test-hang";
    private static readonly TimeSpan Heartbeat = TimeSpan.FromMilliseconds(200);
    private static readonly SemaphoreSlim Changed = new(0);
    private static readonly Lock Sync = new();
    private static AccountState state = null!;
    private static string? uploadedFingerprint;
    private static volatile bool hanging;
    private static long clockOffset;

    internal static bool IsRequested(string[] args) => args is [AccountProtocol.PipeArgument, _, AccountProtocol.ParentArgument, _, AccountProtocol.LoopbackSiteArgument, _];

    internal static async Task<int> RunAsync(string[] args)
    {
        var (pipeName, directory) = (args[1], args[5]);
        using var parent = Process.GetProcessById(int.Parse(args[3]));
        // 测试进程异常退出时不能留下残留。
        _ = parent.WaitForExitAsync().ContinueWith(_ => Environment.Exit(3), TaskScheduler.Default);
        // 杀毒软件在启动后立刻结束它，看起来就是这样。
        if (File.Exists(Path.Combine(directory, RefuseStartFile)))
        {
            Log(directory, "start");
            return 1;
        }
        // 系统时间被往回校正后重启，编号比上一个进程的小。
        clockOffset = File.Exists(Path.Combine(directory, EarlierRevisionFile)) ? TimeSpan.FromHours(-8).Ticks : 0;
        var file = Path.Combine(directory, StateFile);
        Put(File.Exists(file)
            ? JsonSerializer.Deserialize(await File.ReadAllBytesAsync(file), AccountProtocolJson.Default.AccountState)!
            : new AccountState { Account = CloudClientSnapshot.SignedOut() });
        Log(directory, "start");
        while (true)
        {
            var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync();
            _ = ServeAsync(pipe, directory);
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, string directory)
    {
        await using var connection = pipe;
        try
        {
            if (await AccountProtocol.ReadAsync(pipe, AccountProtocolJson.Default.AccountRequest, AccountProtocol.MaximumRequestBytes, default) is not { } request) return;
            Log(directory, request.Operation == AccountProtocol.Hello ? $"hello {request.GameRegion ?? "unknown"}" : request.Operation);
            if (request.Operation == AccountProtocol.Watch)
            {
                await WatchAsync(pipe);
                return;
            }
            if (hanging) await Task.Delay(Timeout.Infinite);
            await AccountProtocol.WriteAsync(pipe, Handle(request, directory), AccountProtocolJson.Default.AccountResponse, AccountProtocol.MaximumReplyBytes, default);
            if (request.Operation is Exit or AccountProtocol.Shutdown) Environment.Exit(request.Operation == Exit ? 1 : 0);
        }
        catch (IOException)
        {
            // 对方取消了请求。
        }
    }

    private static async Task WatchAsync(Stream pipe)
    {
        long sent = 0;
        while (!hanging)
        {
            var current = state;
            var update = current.Revision > sent ? new AccountUpdate { Account = current } : new AccountUpdate();
            sent = current.Revision;
            await AccountProtocol.WriteAsync(pipe, update, AccountProtocolJson.Default.AccountUpdate, AccountProtocol.MaximumReplyBytes, default);
            await Changed.WaitAsync(Heartbeat);
        }
        await Task.Delay(Timeout.Infinite);
    }

    private static AccountResponse Handle(AccountRequest request, string directory)
    {
        var cloud = Path.Combine(directory, CloudFile);
        var rollback = Path.Combine(directory, RollbackFile);
        switch (request.Operation)
        {
            case AccountProtocol.Hello:
                return File.Exists(Path.Combine(directory, RefuseVersionFile))
                    ? new() { Error = AccountProtocol.ErrorProtocolVersion, ProtocolVersion = AccountProtocol.Version + 1 } : Done();
            case AccountProtocol.ReportStatus:
                Put(Copy(state, state.Account with { StatusMessage = request.Text!, StatusIsError = request.IsError }));
                return Done();
            case AccountProtocol.Upload:
                if (request.ExpectedSession != state.Session.Generation) return new() { Error = AccountProtocol.ErrorSessionChanged };
                if (request.IsDefaultConfiguration || (request.SkipIfUnchanged && request.ContentFingerprint == uploadedFingerprint)) return Done(uploaded: false);
                File.Copy(request.SourcePath!, cloud, overwrite: true);
                uploadedFingerprint = request.ContentFingerprint;
                return Done(uploaded: true);
            case AccountProtocol.DownloadBackup:
                File.Copy(cloud, request.DestinationPath!);
                return Done();
            case AccountProtocol.OpenRollback:
                File.Copy(rollback, request.DestinationPath!);
                return Done();
            case AccountProtocol.ProtectRollback:
                if (File.Exists(Path.Combine(directory, RefuseRollbackFile))) return new() { Error = AccountProtocol.ErrorFailed, Message = "磁盘已满" };
                File.Copy(request.SourcePath!, rollback, overwrite: true);
                return new() { Ok = true, RollbackPath = rollback, State = state };
            case SetState:
                Put(JsonSerializer.Deserialize(request.Text!, AccountProtocolJson.Default.AccountState)!);
                return new() { Ok = true };
            case Hang:
                hanging = true;
                return new() { Ok = true };
            default:
                return Done();
        }
    }

    private static AccountResponse Done(bool? uploaded = null)
        => new() { Ok = true, ProtocolVersion = AccountProtocol.Version, State = state, Uploaded = uploaded };

    private static AccountState Copy(AccountState source, CloudClientSnapshot account) => new()
    {
        Account = account, Session = source.Session, ActiveBan = source.ActiveBan, BanLiftCount = source.BanLiftCount,
        LiftedBan = source.LiftedBan, RecoveryKeyAccounts = source.RecoveryKeyAccounts,
    };

    private static void Put(AccountState next)
    {
        lock (Sync)
        {
            state = new AccountState
            {
                // 用时间做编号，重启后自然比上一个进程的大。
                Revision = Math.Max(DateTime.UtcNow.Ticks + clockOffset, (state?.Revision ?? 0) + 1),
                Account = next.Account, Session = next.Session, ActiveBan = next.ActiveBan, BanLiftCount = next.BanLiftCount,
                LiftedBan = next.LiftedBan, RecoveryKeyAccounts = next.RecoveryKeyAccounts,
            };
        }
        Changed.Release();
    }

    private static void Log(string directory, string line)
    {
        lock (Sync) File.AppendAllText(Path.Combine(directory, LogFile), line + "\n");
    }
}
