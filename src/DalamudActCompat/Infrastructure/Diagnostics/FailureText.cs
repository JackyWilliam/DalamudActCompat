namespace DalamudActCompat.Infrastructure.Diagnostics;

// DACT's own sentences that can end up in one message together with other failures. They stand
// here once, because the window has to find exactly these again to translate them.
internal static class FailureText
{
    public const string ParserNotBack = "解析器没有恢复，请到「设置 · 解析器与诊断」点「重启解析器」。";
    public const string HostsNotBack = "扩展 Host 没有恢复，请到「运行状态」先重启共享 Host，再重启其他没有运行的 Host。";
    public const string ParserAndHostsNotBack = "解析器和扩展 Host 都没有完全恢复。请到「设置 · 解析器与诊断」点「重启解析器」，再到「运行状态」先重启共享 Host，然后重启其他没有运行的 Host。";
    public const string CloudOperationAndRecovery = "云端操作失败，解析器和 Host 也没有完全恢复。";
    public const string CloudRestoreAndRollback = "恢复配置失败，原来的文件也没有全部放回去。";
    public const string CloudRestoreUnreadable = "恢复下来的配置读取失败，已换回原来的文件。";
    public const string CloudRestoreUnreadableAndKept = "云端配置已经恢复到本机，但读取失败，也没能换回原来的文件。";
    public const string CactbotAndRollback = "Cactbot 安装失败，之前安装的版本也没有完全恢复。";
    public const string FactoryResetAndHosts = "中途出错，有扩展 Host 也没有恢复。";
    public const string FactoryResetAndRecovery = "中途出错，有的恢复步骤也没有完成。";
    public const string FactoryResetRollback = "重置前的文件没有全部放回去。";
    public const string InstallAndRecovery = "安装中途出错，解析器和 Host 也没有完全恢复。";
    public const string InstallRecovery = "安装已完成，但解析器和 Host 没有完全恢复。";
    public const string InstallAndMatcha = "安装中途出错，抹茶 Host 也没有恢复。";
    public const string PluginFileNotSupported = "只能选 ACT 插件的 DLL、ZIP 或安装包（.exe）。";
    public const string PluginNotFoundInPackage = "这个文件里没有找到 ACT 插件，没有安装。请选作者发的插件 DLL、ZIP 或安装包。";
    public const string SetupProgramNotSupported = "这个安装包的打包方式 DACT 认不出来，里面的插件取不出来，没有安装。请向作者要 DLL 或 ZIP 再导入。";

    // The Host's own account of what failed follows it as it is.
    public const string HostPluginsFailed = "扩展 Host 里的插件没有启动成功：";

    // {0} is the state the Host was left in, kept for the log.
    public const string HostStoppedWhileStartingFormat = "扩展 Host 没有启动完就停了（状态：{0}）。";

    public static string HostStoppedWhileStarting(object state)
        => string.Format(System.Globalization.CultureInfo.InvariantCulture, HostStoppedWhileStartingFormat, state);
}
