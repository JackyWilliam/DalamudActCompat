using DactAccount.Protocol;

namespace DalamudActCompat.Account;

// 决定界面和功能开关看到的账号状态。
// 账号程序意外停止时，5 分钟内继续显示停止前的登录，免得打本时悬浮窗和解析全部停掉；封禁不享受这个宽限。
internal sealed class AccountGate(Func<long>? clock = null)
{
    internal static readonly TimeSpan Grace = TimeSpan.FromMinutes(5);
    // 重启后的程序明确表示没有登录（不是正在验证，也不是连不上服务器），就不用等满 5 分钟。
    // 留 10 秒是因为它刚启动、还没读登录文件时也会短暂地这样报告。
    internal static readonly TimeSpan SignedOutConfirmation = TimeSpan.FromSeconds(10);
    // 登录着改密码会换成新的登录：人没变，只是绑定状态要重新查，通常不到一秒。
    // 这时停掉解析和悬浮窗，正在打的那场就白打了。
    internal static readonly TimeSpan SessionRenewal = TimeSpan.FromSeconds(10);
    internal const string StartingMessage = "正在启动账号程序…";
    internal const string RecoveringMessage = "账号程序意外停止，正在恢复；DACT 功能暂时不受影响。";

    private sealed record View(CloudClientSnapshot Current, CloudClientSnapshot? Kept, long KeepUntil, long SignedOutSince = long.MaxValue);

    private readonly Func<long> clock = clock ?? (() => Environment.TickCount64);
    private readonly Lock sync = new();
    private volatile View view = new(CloudClientSnapshot.SignedOut(StartingMessage) with { IsBusy = true }, null, 0);

    // 每帧都会读，所以不加锁、不创建对象。
    public CloudClientSnapshot Snapshot
    {
        get
        {
            var current = view;
            if (current.Kept is not { } kept) return current.Current;
            var now = clock();
            return now < current.KeepUntil && now - SignedOutConfirmation.TotalMilliseconds < current.SignedOutSince ? kept : current.Current;
        }
    }

    public void Update(CloudClientSnapshot state)
    {
        lock (sync)
        {
            // 重启后的程序要先向服务器确认登录，确认前是“未登录”。这段时间继续用保留的状态；
            // 确认成功或收到封禁就立即换成真实状态。
            if (state.CanUseDact || state.ActiveBan is not null) view = new(state, null, 0);
            else if (view.Current is { CanUseDact: true } last && state is { IsSignedIn: true, Recovery: null } && state.Username == last.Username)
                view = new(state, last, clock() + (long)SessionRenewal.TotalMilliseconds);
            // 已登录但绑定状态还没查到（Recovery 为空），是确认到一半，不是没登录。
            else if (state.IsBusy || state.StatusIsError || state is { IsSignedIn: true, Recovery: null }) view = view with { Current = state, SignedOutSince = long.MaxValue };
            else view = view with { Current = state, SignedOutSince = Math.Min(view.SignedOutSince, clock()) };
        }
    }

    // 程序没在运行。restarting 为 false 表示不会自动重试，要用户处理。
    public void Lost(string message, bool restarting)
    {
        lock (sync)
        {
            var last = view.Current;
            var stopped = CloudClientSnapshot.SignedOut(message) with
            {
                Username = last.Username,
                // 停掉账号程序不能解除封禁。
                ActiveBan = last.ActiveBan,
                IsBusy = restarting,
                StatusIsError = true,
            };
            // 从第一次停止开始计时。反复崩溃不重新计时，否则宽限可以无限延长。
            view = last.CanUseDact
                ? new(stopped, last with { IsBusy = true, StatusMessage = message, StatusIsError = true }, clock() + (long)Grace.TotalMilliseconds)
                : view with { Current = stopped, SignedOutSince = long.MaxValue };
        }
    }
}
