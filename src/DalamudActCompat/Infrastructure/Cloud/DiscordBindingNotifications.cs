namespace DalamudActCompat.Infrastructure.Cloud;

internal enum DiscordBindingNotice
{
    Verifying,
    Verified,
    Unbound,
    Failed,
}

// Framework polls every frame. Only binding transitions produce notices; login
// and logout remain silent, and an unknown binding is never called "unbound".
internal sealed class DiscordBindingNotifications
{
    private string? username;
    private string? accountNumber;
    private DiscordBindingNotice? previous;

    internal DiscordBindingNotice? Update(CloudClientSnapshot account)
    {
        if (!account.IsSignedIn || account.ActiveBan is not null)
        {
            username = null;
            accountNumber = null;
            previous = null;
            return null;
        }
        if (!string.Equals(username, account.Username, StringComparison.Ordinal))
        {
            username = account.Username;
            // 改用户名不是换账号，不用再提示一次“绑定验证成功”。
            if (accountNumber is null || accountNumber != account.AccountNumber) previous = null;
        }
        accountNumber = account.AccountNumber;

        var next = !string.IsNullOrWhiteSpace(account.RecoveryStatusError) ? DiscordBindingNotice.Failed :
            account.Recovery is null ? DiscordBindingNotice.Verifying :
            account.Recovery.DiscordBound ? DiscordBindingNotice.Verified : DiscordBindingNotice.Unbound;
        if (next == previous) return null;
        previous = next;
        return next;
    }
}
