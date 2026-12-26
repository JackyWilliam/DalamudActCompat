using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.Infrastructure.Cloud;

internal sealed record CloudRegistrationRequest(
    string Username,
    string Password,
    string ActivationKey,
    bool RememberLogin);

internal sealed record CloudLoginRequest(
    string Username,
    string Password,
    string RecoveryKey,
    bool RememberLogin);

internal sealed record CloudUsernameChangeRequest(string Username, string Password);

internal enum CloudPasswordResetMethod
{
    RecoveryKey,
    AdministratorCode,
}

internal sealed record CloudPasswordResetRequest(
    string Username,
    string ResetCode,
    string NewPassword,
    string RecoveryKey,
    bool RememberLogin,
    CloudPasswordResetMethod Method);

public sealed class CloudUiBridge
{
    internal CloudUiBridge(
        Func<CloudClientSnapshot> getSnapshot,
        Action<CloudRegistrationRequest> register,
        Action<CloudLoginRequest> login,
        Action<CloudPasswordResetRequest> resetPassword,
        Action logout,
        Action refresh,
        Action<string> createInvitation,
        Action upload,
        Action<string> previewRestore,
        Action<string> restore,
        Action rollback,
        Action? createDiscordLinkCode = null,
        Func<string, bool>? hasRecoveryKeyFor = null,
        Action? refreshRecoveryStatus = null,
        Action<IReadOnlyList<string>, bool>? resolveDeviceLimit = null,
        Action? cancelDeviceLimit = null,
        Func<PortableConfigurationBackupPreview?>? getRestorePreview = null,
        Func<bool>? canRetryAccountProgram = null,
        Action? retryAccountProgram = null,
        Func<CloudUsernameChangeRequest, Task<string?>>? changeUsername = null,
        RememberedUsername? rememberedUsername = null,
        Func<CloudPasswordResetRequest, Task<string?>>? changePassword = null)
    {
        GetSnapshot = getSnapshot;
        Register = register;
        Login = login;
        ResetPassword = resetPassword;
        Logout = logout;
        Refresh = refresh;
        CreateInvitation = createInvitation;
        Upload = upload;
        PreviewRestore = previewRestore;
        Restore = restore;
        Rollback = rollback;
        CreateDiscordLinkCode = createDiscordLinkCode ?? (() => { });
        HasRecoveryKeyFor = hasRecoveryKeyFor ?? (_ => false);
        RefreshRecoveryStatus = refreshRecoveryStatus ?? (() => { });
        ResolveDeviceLimit = resolveDeviceLimit ?? ((_, _) => { });
        CancelDeviceLimit = cancelDeviceLimit ?? (() => { });
        GetRestorePreview = getRestorePreview ?? (() => null);
        CanRetryAccountProgram = canRetryAccountProgram ?? (() => false);
        RetryAccountProgram = retryAccountProgram ?? (() => { });
        ChangeUsername = changeUsername ?? (_ => Task.FromResult<string?>(null));
        RememberedUsername = rememberedUsername ?? new RememberedUsername(null);
        ChangePassword = changePassword ?? (_ => Task.FromResult<string?>(null));
    }

    internal Func<CloudClientSnapshot> GetSnapshot { get; }
    internal Action<CloudRegistrationRequest> Register { get; }
    internal Action<CloudLoginRequest> Login { get; }
    internal Action<CloudPasswordResetRequest> ResetPassword { get; }
    internal Action Logout { get; }
    internal Action Refresh { get; }
    internal Action<string> CreateInvitation { get; }
    internal Action Upload { get; }
    internal Action<string> PreviewRestore { get; }
    internal Action<string> Restore { get; }
    internal Action Rollback { get; }
    internal Action CreateDiscordLinkCode { get; }
    internal Func<string, bool> HasRecoveryKeyFor { get; }
    internal Action RefreshRecoveryStatus { get; }
    // The device-limit prompt's answer: device ids to sign out, or true to sign out all others.
    internal Action<IReadOnlyList<string>, bool> ResolveDeviceLimit { get; }
    internal Action CancelDeviceLimit { get; }
    internal Func<PortableConfigurationBackupPreview?> GetRestorePreview { get; }
    // True while the account program is down and will not come back without the player's help
    // (quarantined by antivirus software, for example).
    internal Func<bool> CanRetryAccountProgram { get; }
    internal Action RetryAccountProgram { get; }
    // 结果为 null 表示改好了，否则是失败原因。
    internal Func<CloudUsernameChangeRequest, Task<string?>> ChangeUsername { get; }
    internal RememberedUsername RememberedUsername { get; }
    // 登录着改密码，结果的意思和 ChangeUsername 一样。没登录时找回密码用 ResetPassword。
    internal Func<CloudPasswordResetRequest, Task<string?>> ChangePassword { get; }
}
