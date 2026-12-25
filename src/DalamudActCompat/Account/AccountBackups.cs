using DactAccount.Protocol;
using DalamudActCompat.Infrastructure.Storage;

namespace DalamudActCompat.Account;

// 云备份里要读写本机配置的那一半：打包、预览、覆盖。加密、上传和下载由账号程序做。
// 失败原因都写进账号状态栏；返回 false 表示配置没有变化。
internal sealed class AccountBackups(AccountClient account, PortableConfigurationBackupService files, string configDirectory)
{
    private sealed record PreviewResult(long Session, PortableConfigurationBackupPreview Value);

    internal const string WorkspacePrefix = "DalamudActCompat-cloud-";
    private static readonly TimeSpan CancelReportLimit = TimeSpan.FromSeconds(2);
    private volatile PreviewResult? preview;

    // 换账号后旧账号的预览自动失效。
    public PortableConfigurationBackupPreview? RestorePreview
        => preview is { } current && current.Session == account.Session.Generation ? current.Value : null;

    // 预览里的“新增、修改、删除”数量是和当时的本机配置比较的。上传或刷新列表说明用户又动过了，要重新预览。
    public void ForgetPreview() => preview = null;

    public Task<bool> UploadAsync(bool automatic, CancellationToken cancellationToken) => RunAsync(async workspace =>
    {
        ForgetPreview();
        // 必须在打包之前记下会话：打包期间换了账号，账号程序会拒绝把这份配置传给新账号。
        var session = account.Session.Generation;
        var archive = Path.Combine(workspace, "configuration.dactbackup");
        var exported = await files.ExportAsync(configDirectory, archive, cancellationToken).ConfigureAwait(false);
        var response = await account.SendAsync(new AccountRequest
        {
            Operation = AccountProtocol.Upload,
            SourcePath = archive,
            ContentFingerprint = exported.ContentFingerprint,
            IsDefaultConfiguration = exported.IsDefaultConfiguration,
            SkipIfUnchanged = automatic,
            ExpectedSession = session,
        }, cancellationToken).ConfigureAwait(false);
        return response is { Ok: true, Uploaded: true };
    }, cancellationToken);

    public Task PreviewAsync(string backupId, CancellationToken cancellationToken) => RunAsync(async workspace =>
    {
        preview = null;
        var session = account.Session.Generation;
        if (await OpenAsync(workspace, AccountProtocol.DownloadBackup, backupId, cancellationToken).ConfigureAwait(false) is not { } archive)
            return false;
        var result = await files.PreviewRestoreAsync(archive, configDirectory, cancellationToken).ConfigureAwait(false);
        preview = new PreviewResult(session, result);
        await account.ReportStatusAsync("预览完成；确认后才会覆盖本机配置。", false).ConfigureAwait(false);
        return true;
    }, cancellationToken);

    public Task<bool> RestoreAsync(string backupId, CancellationToken cancellationToken)
        => ReplaceAsync(AccountProtocol.DownloadBackup, backupId, "before-cloud-restore",
            "恢复完成。请重载 DACT，使全部配置安全生效。", cancellationToken);

    public Task<bool> RollbackAsync(CancellationToken cancellationToken)
        => ReplaceAsync(AccountProtocol.OpenRollback, null, "before-manual-rollback",
            "已回滚。请重载 DACT，使全部配置安全生效。", cancellationToken);

    private Task<bool> ReplaceAsync(string source, string? id, string rollbackLabel, string done, CancellationToken cancellationToken)
        => RunAsync(async workspace =>
        {
            var session = account.Session.Generation;
            if (await OpenAsync(workspace, source, id, cancellationToken).ConfigureAwait(false) is not { } archive) return false;
            await files.RestoreAsync(archive, configDirectory, async (rollback, token) =>
            {
                var saved = await account.SendAsync(new AccountRequest
                {
                    Operation = AccountProtocol.ProtectRollback,
                    SourcePath = rollback,
                    Text = rollbackLabel,
                    ExpectedSession = session,
                }, token).ConfigureAwait(false);
                // 没有回滚文件就不能覆盖，否则恢复错了无法撤销。
                if (saved is not { Ok: true, RollbackPath: not null }) throw new IOException(saved.Message ?? "无法保存恢复前的配置，没有覆盖本机配置。");
            }, cancellationToken).ConfigureAwait(false);
            preview = null;
            await account.ReportStatusAsync(done, false).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    // 让账号程序把解密后的配置写到临时目录。返回 null 表示失败，原因已在状态里。
    private async Task<string?> OpenAsync(string workspace, string operation, string? id, CancellationToken cancellationToken)
    {
        var archive = Path.Combine(workspace, "restore.dactbackup");
        var response = await account.SendAsync(new AccountRequest
        { Operation = operation, Id = id, DestinationPath = archive }, cancellationToken).ConfigureAwait(false);
        return response.Ok ? archive : null;
    }

    // 游戏在备份途中崩溃时，没有加密的配置会留在临时目录里，下次启动时清掉。
    // 只清一小时以前的：另一个游戏窗口可能正在备份。
    public static void RemoveLeftovers()
    {
        try
        {
            foreach (var directory in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(WorkspacePrefix + "*"))
                if (DateTime.UtcNow - directory.LastWriteTimeUtc > TimeSpan.FromHours(1)) directory.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 正被占用，下次启动再清。 */ }
    }

    // 临时目录里是没有加密的配置，不论成败都要立即删除。
    private async Task<bool> RunAsync(Func<string, Task<bool>> operation, CancellationToken cancellationToken)
    {
        var workspace = Directory.CreateTempSubdirectory(WorkspacePrefix).FullName;
        try
        {
            return await operation(workspace).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 卸载插件时也会走到这里，而卸载要等这个操作结束，所以不能一直等没有响应的账号程序。
            using var limit = new CancellationTokenSource(CancelReportLimit);
            try { await account.ReportStatusAsync("操作已取消。", false, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { /* 只是少显示一句提示。 */ }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
                                       or Newtonsoft.Json.JsonException or System.Text.Json.JsonException)
        {
            await account.ReportStatusAsync(ex.GetBaseException().Message, true).ConfigureAwait(false);
            return false;
        }
        finally
        {
            try { Directory.Delete(workspace, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 不能因为清理失败改变恢复结果。 */ }
        }
    }
}
