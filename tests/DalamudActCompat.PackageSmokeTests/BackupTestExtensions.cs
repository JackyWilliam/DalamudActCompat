using DalamudActCompat.Infrastructure.Storage;

internal static class BackupTestExtensions
{
    // 恢复前的配置平时由账号程序加密保存；测试直接留一份副本当回滚文件。
    internal static Task<PortableConfigurationBackupRestoreResult> RestoreKeepingAsync(
        this PortableConfigurationBackupService service, string archive, string configDirectory, string rollback)
        => service.RestoreAsync(archive, configDirectory, (saved, _) =>
        {
            File.Copy(saved, rollback);
            return Task.CompletedTask;
        }, CancellationToken.None);
}
