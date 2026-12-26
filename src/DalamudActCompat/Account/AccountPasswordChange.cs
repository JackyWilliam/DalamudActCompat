using DactAccount.Protocol;
using DalamudActCompat.Infrastructure.Cloud;

namespace DalamudActCompat.Account;

internal static class AccountPasswordChange
{
    internal static AccountRequest Request(CloudPasswordResetRequest request) => new()
    {
        Operation = AccountProtocol.ResetPassword,
        Username = request.Username,
        ResetCode = request.ResetCode,
        Password = request.NewPassword,
        RecoveryKey = request.RecoveryKey,
        UseRecoveryKey = request.Method == CloudPasswordResetMethod.RecoveryKey,
        RememberLogin = request.RememberLogin,
    };

    // 登录着改密码。服务器一改好就注销这个账号的所有登录，包括正在用的这个；后台请求（好友、心跳）
    // 如果赶在新登录保存之前收到“登录已失效”，账号程序会先退出登录，再把这次改密码报告成失败，
    // 而密码其实已经改好了。重置码也用掉了，再试一次只会更糊涂，所以直接用新密码登录。
    // 重置码不对时不会退出登录，不会走到这里。
    internal static async Task<AccountResponse> RunAsync(CloudPasswordResetRequest request, Func<AccountRequest, Task<AccountResponse>> send)
    {
        var changed = await send(Request(request)).ConfigureAwait(false);
        if (changed.Ok || changed.State?.Account is not { IsSignedIn: false, ActiveBan: null }) return changed;
        return await send(new AccountRequest
        {
            Operation = AccountProtocol.Login,
            Username = request.Username,
            Password = request.NewPassword,
            RememberLogin = request.RememberLogin,
        }).ConfigureAwait(false);
    }
}
