using System.Reflection;
using DactAccount.Protocol;
using DalamudActCompat.Infrastructure.Logging;

namespace DalamudActCompat.Account;

// 服务器后台要显示的插件版本和区服。区服要等游戏加载完才能识别，所以每次发送前都重新取一次。
// PluginFile 和 PluginSignature 用来证明这是官方发布的插件，发布版账号程序只接受签过名的。
internal sealed record AccountHello(string PluginVersion, string? GameRegion, string ConfigDirectory, string RollbackDirectory,
    string? PluginFile = null, string? PluginSignature = null)
{
    public AccountRequest ToRequest() => new()
    {
        Operation = AccountProtocol.Hello,
        ProtocolVersion = AccountProtocol.Version,
        PluginVersion = PluginVersion,
        GameRegion = GameRegion,
        ConfigDirectory = ConfigDirectory,
        RollbackDirectory = RollbackDirectory,
        PluginFile = PluginFile,
        PluginSignature = PluginSignature,
    };

    public static string CurrentPluginVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString(4) ?? "0.0.0.0";
}

// 插件和账号程序之间的唯一入口：保证程序在运行，保存它推送的状态，转发请求。
internal sealed class AccountClient : IDisposable
{
    // 心跳每 5 秒一次；15 秒没有任何数据就当作卡死。
    private static readonly TimeSpan WatchIdleLimit = AccountProtocol.HeartbeatInterval * 3;
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);
    // 用户的操作碰上程序正在重启时等一会儿，不要马上报错。
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan[] RestartDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
    private static readonly TimeSpan StableRun = TimeSpan.FromMinutes(1);
    // 连续几次启动后都没能握手，多半是杀毒软件在启动后才结束它。继续重试只会让杀毒软件不停弹窗。
    private const int MaximumUnreadyStarts = 4;
    private const string BlockedMessage = "账号程序多次启动失败，可能被杀毒软件拦截。请把 DACT 加入信任区，然后点“重试”。";

    private const string UnofficialMessage = "这个 DACT 不是官方发布的版本，不能使用账号功能。请从官方插件库重新安装 DACT。";

    private readonly Func<FileStream> prepareExecutable;
    private readonly Func<AccountHello> describe;
    private readonly PluginLogger? logger;
    private readonly string? loopbackSite;
    private readonly TimeSpan watchIdleLimit;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim retryRequested = new(0, 1);
    private readonly SemaphoreSlim helloGate = new(1, 1);
    private readonly TaskCompletionSource shutdownFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // 状态会从推送连接和各个请求的回复两边到达，必须排队处理，否则封禁和解封的通知可能颠倒。
    private readonly Lock applyLock = new();
    private readonly AccountGate gate;
    private Task worker = Task.CompletedTask;
    private volatile AccountProgram? program;
    private volatile AccountState? state;
    private volatile AccountHello? sentHello;
    private volatile string? problem;
    private long lastRevision;
    private int banLifts;
    private int sendingDuty;
    private int sendingClear;
    private int sendingSkins;
    private int stopping;
    private int unreadyStarts;
    private int programRuns;
    private int readyRun;

    // prepareExecutable 返回校验过的程序，或抛出 AccountProgramException。loopbackSite 只供测试。
    public AccountClient(Func<FileStream> prepareExecutable, Func<AccountHello> describe, PluginLogger? logger = null,
        string? loopbackSite = null, TimeSpan? watchIdleLimit = null, AccountGate? gate = null)
    {
        this.prepareExecutable = prepareExecutable;
        this.describe = describe;
        this.logger = logger;
        this.loopbackSite = loopbackSite;
        this.watchIdleLimit = watchIdleLimit ?? WatchIdleLimit;
        this.gate = gate ?? new AccountGate();
        Friends = new AccountFriends(request => SendAsync(request, CancellationToken.None));
    }

    // 在账号程序的接收线程上触发，不在游戏主线程。
    public event Action<CloudBanNotice>? BanReceived;
    public event Action<CloudBanNotice?>? BanLifted;
    public event Action<HuntView>? HuntsReceived;

    public CloudClientSnapshot Snapshot => gate.Snapshot;
    public AccountFriends Friends { get; }
    public CloudFriendsSession Session => state?.Session ?? default;

    // 不为空表示程序起不来、也不会自动重试，界面要给出重试按钮。
    public string? Problem => problem;
    internal int ProcessId => program?.ProcessId ?? 0;

    // 程序第几次启动成功。
    internal int ProgramRuns => Volatile.Read(ref programRuns);

    // 现在能收请求的是第几次启动的程序；还没起来、正在重启时是 0。新进程不记得之前发给它的内容，
    // 使用者据此知道要重新发。不能只看次数：程序不在的时候次数还是上一个进程的。
    internal int ReadyRun => Volatile.Read(ref readyRun);

    public void Start() => worker = Task.Run(RunAsync);

    public void Retry()
    {
        try { retryRequested.Release(); }
        catch (SemaphoreFullException) { /* 已经在重试。 */ }
    }

    public bool HasRecoveryKeyFor(string username)
        => state?.RecoveryKeyAccounts.Contains(username.Trim(), StringComparer.OrdinalIgnoreCase) == true;

    // 失败不抛异常：账号程序已经把原因写进状态，界面照常显示。只有取消会抛出。
    public async Task<AccountResponse> SendAsync(AccountRequest request, CancellationToken cancellationToken)
    {
        // 封禁会取消插件自己的操作，但卸载时所有请求都必须结束，所以两个都要听。
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        try
        {
            if (await WaitUntilReadyAsync(linked.Token).ConfigureAwait(false) is not { } target)
                return NotRunning();
            await SendHelloAsync(target, linked.Token).ConfigureAwait(false);
            var response = await target.SendAsync(request, linked.Token).ConfigureAwait(false);
            Apply(target, response.State);
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException
                                       or OperationCanceledException or ObjectDisposedException or System.Text.Json.JsonException)
        {
            // 程序在处理途中退出。是否需要重启由接收循环判断。
            if (!lifetime.IsCancellationRequested) logger?.Warning($"Account request {request.Operation} failed: {ex.GetType().Name}");
            return NotRunning();
        }
    }

    // 插件自己做的步骤（打包、覆盖配置）也显示在同一个状态栏里。
    public Task ReportStatusAsync(string message, bool isError, CancellationToken cancellationToken = default)
        => SendAsync(new AccountRequest { Operation = AccountProtocol.ReportStatus, Text = message, IsError = isError }, cancellationToken);

    public void ReportFailure(Exception exception) => _ = ReportStatusAsync(exception.GetBaseException().Message, true);

    // 解封复查不能跟着插件的其他操作一起取消：封禁时那些操作已经全部关掉了。
    public void RecheckBan(string username, string password)
        => _ = SendAsync(new AccountRequest { Operation = AccountProtocol.RecheckBan, Username = username, Password = password }, CancellationToken.None);

    public void CancelDeviceLimit() => _ = SendAsync(new AccountRequest { Operation = AccountProtocol.CancelDeviceLimit }, CancellationToken.None);

    // 只有用户允许向好友显示副本时才为 true。为 false 时插件不要去读副本。
    public bool DutySharing => state?.DutySharing == true;

    // 每半秒调用一次，和账号程序手上的值相同就什么都不做。
    public void ShareDuty(CloudDutyActivity? duty)
    {
        if (state is not { DutySharing: true } current || current.SharedDuty == duty) return;
        SendOnce(ref sendingDuty, new AccountRequest
        { Operation = AccountProtocol.FriendsDuty, Duty = duty, ExpectedSession = current.Session.Generation }, value => sendingDuty = value);
    }

    // 解锁前每帧都会调用；账号程序记下后状态会变成已解锁，不再调用。
    public void ObserveUltimateClear(string accountId, uint instanceContentId)
        => SendOnce(ref sendingClear, new AccountRequest
        { Operation = AccountProtocol.UltimateClear, Id = accountId, InstanceContentId = instanceContentId }, value => sendingClear = value);

    // 上一次还没发完时跳过，由调用方再试。
    public void ReportSkins(string accountId, IReadOnlyList<string> skins)
        => SendOnce(ref sendingSkins, new AccountRequest
        { Operation = AccountProtocol.ReportSkins, Id = accountId, Skins = skins }, value => sendingSkins = value);

    public async Task<CloudFeedbackReceipt> SubmitFeedbackAsync(CloudFeedbackRequest feedback)
        => Require(await SendAsync(new AccountRequest { Operation = AccountProtocol.SubmitFeedback, Feedback = feedback }, CancellationToken.None)
            .ConfigureAwait(false)).FeedbackReceipt!;

    // Returns the list as it is afterwards.
    public async Task<IReadOnlyList<CloudFeedbackItem>> WithdrawFeedbackAsync(string id)
        => Require(await SendAsync(new AccountRequest { Operation = AccountProtocol.WithdrawFeedback, Id = id }, CancellationToken.None)
            .ConfigureAwait(false)).FeedbackItems ?? [];

    public async Task<IReadOnlyList<CloudFeedbackItem>> ListFeedbackAsync()
        => Require(await SendAsync(new AccountRequest { Operation = AccountProtocol.ListFeedback }, CancellationToken.None)
            .ConfigureAwait(false)).FeedbackItems ?? [];

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref stopping, 1) != 0) return;
        if (program is { } running) await running.ShutdownAsync().ConfigureAwait(false);
        shutdownFinished.SetResult();
        await lifetime.CancelAsync().ConfigureAwait(false);
        await worker.ConfigureAwait(false);
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
        // 信号量和令牌不释放：还没走完的请求可能正在用，进程回收即可。
    }

    private static AccountResponse Require(AccountResponse response)
        => response.Ok ? response : throw new AccountRequestException(response.Error ?? AccountProtocol.ErrorFailed, response.Message ?? "");

    private AccountResponse NotRunning() => new()
    { Error = AccountProtocol.ErrorFailed, Message = problem ?? "账号程序没有运行，请稍后重试。" };

    // 上一次还没结束就跳过，由调用方下一帧再试。
    private void SendOnce(ref int sending, AccountRequest request, Action<int> set)
    {
        if (Interlocked.CompareExchange(ref sending, 1, 0) != 0) return;
        _ = RunAsync();

        async Task RunAsync()
        {
            var response = await SendAsync(request, CancellationToken.None).ConfigureAwait(false);
            // 失败时隔几秒再放行，否则会每帧重试。
            if (!response.Ok) await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            set(0);
        }
    }

    private async Task<AccountProgram?> WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + (long)ReadyTimeout.TotalMilliseconds;
        while (true)
        {
            // sentHello 有值才算握手完成；在那之前账号程序会拒绝其他请求。
            if (program is { } running && sentHello is not null) return running;
            if (problem is not null || Volatile.Read(ref stopping) != 0 || Environment.TickCount64 >= deadline) return null;
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }

    // 区服识别出来后要先告诉账号程序，再做后面的操作，否则国服的备份会存成“未知区服”。
    private async Task SendHelloAsync(AccountProgram target, CancellationToken cancellationToken)
    {
        if (describe() == sentHello) return;
        await helloGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var hello = describe();
            if (hello == sentHello || target != program) return;
            var response = await target.SendAsync(hello.ToRequest(), cancellationToken).ConfigureAwait(false);
            if (response.Error == AccountProtocol.ErrorProtocolVersion || (response.Ok && response.ProtocolVersion != AccountProtocol.Version))
                throw new AccountProgramException("账号程序与插件版本不一致，请重新安装 DACT。", retry: false);
            if (response.Error == AccountProtocol.ErrorUnofficialPlugin) throw new AccountProgramException(UnofficialMessage, retry: false);
            if (!response.Ok) throw new InvalidDataException("账号程序拒绝了握手：" + response.Error);
            Apply(target, response.State);
            sentHello = hello;
        }
        finally
        {
            helloGate.Release();
        }
    }

    private async Task RunAsync()
    {
        var failures = 0;
        while (!lifetime.IsCancellationRequested && Volatile.Read(ref stopping) == 0)
        {
            var startedAt = Environment.TickCount64;
            var retry = true;
            var message = AccountGate.RecoveringMessage;
            try
            {
                await RunProgramAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                return;
            }
            catch (AccountProgramException ex)
            {
                retry = ex.Retry;
                message = ex.Message;
                logger?.Error(ex, "Account program is unavailable.");
            }
            catch (Exception ex)
            {
                logger?.Warning($"Account program stopped: {ex.Message}");
            }
            if (Volatile.Read(ref stopping) != 0) return;

            if (retry && unreadyStarts >= MaximumUnreadyStarts)
            {
                retry = false;
                message = BlockedMessage;
            }

            // 正常运行过一阵子的程序再出问题，按第一次处理。
            if (Environment.TickCount64 - startedAt > StableRun.TotalMilliseconds) failures = 0;
            if (!retry) problem = message;
            gate.Lost(message, retry);
            Friends.Disconnected(message);
            try
            {
                if (retry) await retryRequested.WaitAsync(RestartDelays[Math.Min(failures++, RestartDelays.Length - 1)], lifetime.Token).ConfigureAwait(false);
                else await retryRequested.WaitAsync(lifetime.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            problem = null;
            if (!retry) unreadyStarts = 0;
            if (!retry) gate.Lost(AccountGate.StartingMessage, restarting: true);
        }
    }

    // 启动之前一直占着校验过的文件，否则刚校验完就可能被换成别的程序。
    private AccountProgram Launch()
    {
        using var verified = prepareExecutable();
        return AccountProgram.Start(verified.Name, logger, loopbackSite);
    }

    private async Task RunProgramAsync()
    {
        using var running = Launch();
        unreadyStarts++;
        try
        {
            lock (applyLock)
            {
                program = running;
                // 新进程的解封计数从 0 开始。状态编号取自系统时间，时间被往回校正后会比上一个进程的小，
                // 所以也要重新开始；上一个进程迟到的回复由 Apply 里的 source 判断挡住。
                banLifts = 0;
                lastRevision = 0;
            }
            using (var hello = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                hello.CancelAfter(HelloTimeout);
                try
                {
                    await SendHelloAsync(running, hello.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
                {
                    throw new TimeoutException("账号程序启动后没有响应。");
                }
            }
            unreadyStarts = 0;
            Volatile.Write(ref readyRun, Interlocked.Increment(ref programRuns));
            logger?.Information($"Account program {running.ProcessId} is ready.");
            await running.WatchAsync(update => Receive(running, update), watchIdleLimit, lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref readyRun, 0);
            // 收到退出请求后，它先断开这条连接，再通知服务器“已下线”。这时结束进程，好友会一直看到我们在线。
            if (Volatile.Read(ref stopping) != 0) await shutdownFinished.Task.ConfigureAwait(false);
            lock (applyLock)
            {
                program = null;
                sentHello = null;
                state = null;
            }
        }
    }

    private void Receive(AccountProgram source, AccountUpdate update)
    {
        if (update.Account is { } account) Apply(source, account);
        if (update.Conversation is { } conversation) Friends.Receive(conversation);
        if (update.Friends is { } friends) Friends.Receive(friends);
        if (update.Hunts is { } hunts) HuntsReceived?.Invoke(hunts);
        // 至少每 5 秒有一帧，顺便检查区服有没有识别出来。
        if (describe() != sentHello) _ = RefreshHelloAsync();

        async Task RefreshHelloAsync()
        {
            try
            {
                await SendHelloAsync(source, lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.Warning($"Account hello could not be refreshed: {ex.GetType().Name}");
            }
        }
    }

    private void Apply(AccountProgram source, AccountState? next)
    {
        if (next is null) return;
        lock (applyLock)
        {
            // 回复和推送会乱序到达，已停止的程序也可能有迟到的回复，都不能盖掉更新的状态。
            if (source != program || next.Revision <= lastRevision) return;
            lastRevision = next.Revision;
            var previousBan = gate.Snapshot.ActiveBan;
            state = next;
            gate.Update(next.Account with { ActiveBan = next.ActiveBan });
            Friends.SetSession(next.Session);
            if (next.ActiveBan is { } ban && ban != previousBan) BanReceived?.Invoke(ban);
            if (next.BanLiftCount > banLifts)
            {
                banLifts = next.BanLiftCount;
                BanLifted?.Invoke(next.LiftedBan);
            }
        }
    }
}

// 反馈等需要把失败原因直接交给界面的请求。Code 是 AccountProtocol 里的 Error* 值。
internal sealed class AccountRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
