using DactAccount.Protocol;

namespace DalamudActCompat.HuntIntel;

// 把看到的内容交给账号程序，保存它返回的列表，显示它要求的提醒。判断都不在这里。
// programRuns 是现在能收请求的那个程序的编号，0 表示它还没准备好。
internal sealed class HuntIntelService(
    Func<HuntIntelSettings> settings,
    IHuntGame game,
    Func<AccountRequest, CancellationToken, Task<AccountResponse>> send,
    Func<int> programRuns,
    Action<HuntAlert> show,
    Action<string> warn,
    HuntIslandGroups islands,
    Func<long>? clock = null) : IDisposable
{
    private const long ReadInterval = 1_000;
    private const long RepeatInterval = 30_000;
    private const long RetryInterval = 5_000;
    // 页面最后一次画出来之后，过这么久就算关了。
    private const long ListLinger = 1_500;
    private const int MaximumFailures = 5;
    // 在一张地图上待很久也不会一直变长。账号程序每条都已经看过了。
    private const int MaximumMessages = 20;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private readonly CancellationTokenSource lifetime = new();
    private volatile HuntView? view;
    private HuntView? handled;
    private Task<string?>? pending;
    private byte[] pendingContent = [];
    private int pendingRun;
    private byte[] sentContent = [];
    private int sentRun;
    private int unsupportedRun = -1;
    private long sentAt;
    private long nextReadAt;
    private long listShownAt = long.MinValue / 2;
    private long killsShownAt = long.MinValue / 2;
    private int killsWorld;
    private long lastAlert;
    private int visit;
    private HuntMessage[] messages = [];
    private long lastMessageAt;
    private bool wasLoading;
    private bool active;
    private bool used;
    private bool resumed;
    private int failures;

    // 为空表示还没有收到，或者功能关着。
    public HuntView? View => view;

    // 玩家所在的服务器和同一大区的服务器；还没进游戏时是 0 和空的。
    public int World { get; private set; }
    public IReadOnlyList<int> DataCenterWorlds { get; private set; } = [];

    // 随包的账号程序还不认识这个功能。
    public bool IsUnsupported => unsupportedRun >= 0 && unsupportedRun == programRuns();

    // 列表页每帧画的时候调用。只有开着时才让账号程序把整个列表发过来。
    public void KeepListOpen()
    {
        if (now() - listShownAt > ListLinger) nextReadAt = 0;
        listShownAt = now();
    }

    // 上次击杀时间那一页每帧画的时候调用。只有开着时才去问，而且一次只问一个服务器。
    public void KeepKillsOpen(int world)
    {
        if (world != killsWorld || now() - killsShownAt > ListLinger) nextReadAt = 0;
        (killsWorld, killsShownAt) = (world, now());
    }

    // 游戏显示了一条系统消息，在主线程调用。绝大多数都不是要留意的。
    public void Hear(int message)
    {
        if (view?.WatchMessages.Contains(message) != true) return;
        // 账号程序靠时间认出哪些是新的，同一毫秒的两条也要分得开。
        lastMessageAt = Math.Max(lastMessageAt + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        messages = [.. messages.TakeLast(MaximumMessages - 1), new(message, lastMessageAt)];
        nextReadAt = 0;
    }

    // 在账号程序的接收线程上调用。
    public void Receive(HuntView next) => view = next;

    // 每帧在主线程调用。
    public void Update()
    {
        if (failures >= MaximumFailures && settings().Enabled) return;
        try
        {
            Step(settings(), now());
        }
        catch (Exception exception)
        {
            if (failures++ == 0) warn("Hunt intel failed: " + exception);
            if (failures == MaximumFailures) view = null;
            nextReadAt = now() + RetryInterval;
        }
    }

    private void Step(HuntIntelSettings current, long time)
    {
        if (pending is { IsCompleted: true }) Finish(time);
        if (!current.Enabled)
        {
            view = null;
            failures = 0;
            if (active) Stop();
            return;
        }
        active = true;
        // 载入很快时可能落在两次读取之间，所以每帧都看一眼。
        var loading = game.IsLoading;
        if (loading && !wasLoading)
        {
            visit++;
            // 消息说的是那时所在的地图。
            messages = [];
        }
        wasLoading = loading;
        ShowAlerts();
        if (time < nextReadAt || pending is not null || IsUnsupported) return;
        nextReadAt = time + ReadInterval;

        var last = view;
        var run = programRuns();
        if (run != 0 && used && run != sentRun) resumed = true;
        var scene = game.ReadScene(last, visit) is { } seen ? seen with { Messages = messages } : null;
        // 读条和 PvP 时读不到服务器，沿用之前的，否则页面会闪一下。
        if (scene is { World: > 0 }) (World, DataCenterWorlds) = (scene.World, scene.DataCenterWorlds);
        // 岛里有没勾的，要知道是哪些 FATE 才能说。先说全部都看，没勾的就会冒出来。
        var groups = current.HiddenIslandGroups.Count > 0 ? islands.Known : [];
        if (groups is null) return;
        // 现在交出去只会排队，等程序起来才送到，那时“是不是重启”已经变了：
        // 刚启动的会被当成重启，重启的反而会把报过的目标再报一遍。所以等它准备好再发。
        if (run == 0) return;
        var input = new HuntInput
        {
            Settings = current.ToMessage(groups),
            Scene = scene,
            ShowList = time - listShownAt <= ListLinger,
            KillsWorld = time - killsShownAt <= ListLinger ? killsWorld : 0,
            Resumed = resumed,
        };
        var content = Serialize(input);
        if (run == sentRun && time - sentAt < RepeatInterval && content.AsSpan().SequenceEqual(sentContent)) return;
        Send(input, content, run, time);
    }

    private void Send(HuntInput input, byte[] content, int run, long time)
    {
        (pendingContent, pendingRun, sentAt) = (content, run, time);
        pending = Task.Run(async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(SendTimeout);
            try
            {
                var response = await Deliver(input).ConfigureAwait(false);
                if (response.Error == AccountProtocol.ErrorHuntSheetsRequired)
                {
                    var complete = new HuntInput
                    { Settings = input.Settings, Scene = input.Scene, ShowList = input.ShowList, KillsWorld = input.KillsWorld, Resumed = input.Resumed, Sheets = game.ReadSheets() };
                    response = await Deliver(complete).ConfigureAwait(false);
                }
                return response.Ok ? null : response.Error ?? AccountProtocol.ErrorFailed;
            }
            catch (OperationCanceledException)
            {
                return AccountProtocol.ErrorCanceled;
            }

            // 读表要一会儿，中间程序可能换了一个。这份是写给原来那个的，作废重来。
            Task<AccountResponse> Deliver(HuntInput message) => programRuns() == run
                ? send(new() { Operation = AccountProtocol.Hunts, Hunts = message }, timeout.Token)
                : throw new OperationCanceledException();
        });
    }

    private void Finish(long time)
    {
        var done = pending!;
        pending = null;
        switch (done.GetAwaiter().GetResult())
        {
            case null:
                (sentContent, sentRun, used, failures) = (pendingContent, pendingRun, true, 0);
                break;
            case AccountProtocol.ErrorInvalidRequest:
                unsupportedRun = pendingRun;
                view = null;
                break;
            default:
                // 账号程序正在重启，或者暂时处理不了。清空已发送的内容，过几秒重新发。
                sentContent = [];
                nextReadAt = time + RetryInterval;
                break;
        }
    }

    private void Stop()
    {
        // 等上一次发完再说关闭，否则两条会乱序到达。
        if (pending is not null) return;
        (active, resumed, sentContent, nextReadAt, unsupportedRun) = (false, used, [], 0, -1);
        if (used && programRuns() == sentRun) Send(new(), [], sentRun, now());
    }

    private void ShowAlerts()
    {
        var current = view;
        if (current is null || ReferenceEquals(current, handled)) return;
        handled = current;
        foreach (var alert in current.Alerts)
        {
            if (alert.Id <= lastAlert) continue;
            lastAlert = alert.Id;
            show(alert);
        }
    }

    private static byte[] Serialize(HuntInput input) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(input, AccountProtocolJson.Default.HuntInput);

    public void Dispose() => lifetime.Cancel();
}
