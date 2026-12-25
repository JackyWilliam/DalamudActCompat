using System.Reflection;
using System.Runtime.CompilerServices;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Plugin;

internal static class DiscordBindingSmokeTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run()
    {
        ValidateBindingNotifications();
        RuntimeAccess();
        Console.WriteLine("Discord gate: binding notices, unbound/banned/signed-out runtime access and stale framework authorization passed.");
    }

    // 解析、悬浮窗和命令都看这个判断。账号状态可能在两次主线程检查之间变化，所以每次都要重新看账号，
    // 不能只看主线程上次记下的“已授权”。
    private static void RuntimeAccess()
    {
        var gate = new AccountGate();
        using var client = Client(gate);
        var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        typeof(Plugin).GetField("accountClient", Hidden)!.SetValue(plugin, client);
        typeof(Plugin).GetField("cloudRuntimeAuthorized", Hidden)!.SetValue(plugin, 1);
        bool Allowed() => (bool)typeof(Plugin).GetMethod("IsDactAccessAllowed", Hidden)!.Invoke(plugin, null)!;
        Check(!Allowed(), "Runtime started before the account program reported anything.");
        var account = CloudClientSnapshot.SignedOut() with { IsSignedIn = true, Username = "fixture" };
        gate.Update(account);
        Check(!Allowed(), "A login with unknown binding started DACT.");
        gate.Update(account with { Recovery = new(DiscordBound: false) });
        Check(!Allowed(), "An unbound login started DACT.");
        gate.Update(account with { Recovery = new(DiscordBound: true) });
        Check(Allowed(), "A bound login could not start DACT.");
        gate.Update(account with { Recovery = new(DiscordBound: true), ActiveBan = new("fixture", "permanent", DateTimeOffset.UtcNow, null, null) });
        Check(!Allowed(), "A banned account kept DACT running.");
        gate.Update(account with { Recovery = new(DiscordBound: true) });
        gate.Update(CloudClientSnapshot.SignedOut());
        Check(!Allowed(), "A stale framework authorization survived sign-out.");
    }

    private static void ValidateBindingNotifications()
    {
        var notifications = new DiscordBindingNotifications();
        var signedOut = CloudClientSnapshot.SignedOut();
        Check(notifications.Update(signedOut) is null &&
              notifications.Update(signedOut with { IsBusy = true }) is null,
            "Automatic login produced an unrelated account notification.");
        var account = signedOut with { IsSignedIn = true, Username = "fixture" };
        Check(notifications.Update(account) == DiscordBindingNotice.Verifying && notifications.Update(account) is null,
            "An unknown binding was treated as failure or repeated every frame.");
        account = account with { Recovery = new(DiscordBound: false) };
        Check(notifications.Update(account) == DiscordBindingNotice.Unbound && notifications.Update(account) is null,
            "Confirmed missing binding did not produce one specific result notice.");
        account = account with { RecoveryStatusError = "network unavailable" };
        Check(notifications.Update(account) == DiscordBindingNotice.Failed && notifications.Update(account) is null,
            "A network verification failure was hidden or repeated on every poll.");
        account = account with { Recovery = null, RecoveryStatusError = null };
        Check(notifications.Update(account) == DiscordBindingNotice.Verifying,
            "A retry with unknown status claimed the account was unbound.");
        account = account with { Recovery = new(DiscordBound: true) };
        Check(notifications.Update(account) == DiscordBindingNotice.Verified && notifications.Update(account) is null,
            "Binding verification success did not produce exactly one result notice.");
        Check(notifications.Update(account with { Username = "other" }) == DiscordBindingNotice.Verified,
            "A different account inherited the previous account's notification state.");
        Check(notifications.Update(signedOut) is null, "Sign-out produced a binding notice.");
    }

    // 没有启动账号程序，只提供一个“已登录并绑定”的状态。
    internal static AccountClient BoundFixture()
    {
        var gate = new AccountGate();
        gate.Update(CloudClientSnapshot.SignedOut() with { IsSignedIn = true, Recovery = new(DiscordBound: true) });
        return Client(gate);
    }

    private static AccountClient Client(AccountGate gate) => new(
        () => throw new InvalidOperationException("This fixture never starts the account program."),
        () => throw new InvalidOperationException("This fixture never starts the account program."), gate: gate);

    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
}
