using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DactAccount.Protocol;
using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Infrastructure.Processes;

namespace DalamudActCompat.Account;

// 一个正在运行的账号程序。登录、好友和云备份都在它里面，插件只通过管道和它说话。
internal sealed class AccountProgram : IDisposable
{
    // 冷启动只要几十毫秒；慢硬盘或杀毒软件扫描时多给一些时间。
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);
    // 账号程序退出前会告诉服务器“已下线”，自己最多等 6 秒。
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(6);
    private readonly Process process;
    private readonly string pipeName;
    private readonly CancellationTokenSource exited = new();

    private AccountProgram(Process process, string pipeName)
    {
        this.process = process;
        this.pipeName = pipeName;
        ProcessId = process.Id;
        // 进程已经没了就不用等满连接超时，可以马上重启。
        process.Exited += (_, _) => exited.Cancel();
        process.EnableRaisingEvents = true;
    }

    // 先记下来：进程对象释放后就读不到了，而那时可能还有请求没走完。
    public int ProcessId { get; }

    public static AccountProgram Start(string executable, PluginLogger? logger, string? loopbackSite)
    {
        var pipeName = $"DactAccount-{Environment.ProcessId}-{Guid.NewGuid():N}";
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // 必须读走输出，否则写满后会把账号程序卡住。
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
        };
        start.ArgumentList.Add(AccountProtocol.PipeArgument);
        start.ArgumentList.Add(pipeName);
        start.ArgumentList.Add(AccountProtocol.ParentArgument);
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        if (loopbackSite is not null)
        {
            start.ArgumentList.Add(AccountProtocol.LoopbackSiteArgument);
            start.ArgumentList.Add(loopbackSite);
        }
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // 杀毒软件拦截启动时，Windows 报的是“拒绝访问”或“包含病毒”。
            throw new AccountProgramException("账号程序无法启动，可能被杀毒软件拦截：" + ex.Message, retry: false);
        }
        if (process is null) throw new AccountProgramException("账号程序无法启动。", retry: true);
        process.OutputDataReceived += (_, line) => Forward(logger, line.Data);
        process.ErrorDataReceived += (_, line) => Forward(logger, line.Data is null ? null : "W|" + line.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new AccountProgram(process, pipeName);
    }

    // 每个请求用一条新连接；取消就是关闭连接。
    public async Task<AccountResponse> SendAsync(AccountRequest request, CancellationToken cancellationToken)
    {
        await using var pipe = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        await AccountProtocol.WriteAsync(pipe, request, AccountProtocolJson.Default.AccountRequest,
            AccountProtocol.MaximumRequestBytes, cancellationToken).ConfigureAwait(false);
        return await AccountProtocol.ReadAsync(pipe, AccountProtocolJson.Default.AccountResponse,
                AccountProtocol.MaximumReplyBytes, cancellationToken).ConfigureAwait(false)
            ?? throw new EndOfStreamException("账号程序没有回复。");
    }

    // 一直接收状态，直到对方断开。超过 idleLimit 没有任何数据（连心跳都没有）说明对方卡死了。
    public async Task WatchAsync(Action<AccountUpdate> received, TimeSpan idleLimit, CancellationToken cancellationToken)
    {
        await using var pipe = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        await AccountProtocol.WriteAsync(pipe, new AccountRequest { Operation = AccountProtocol.Watch },
            AccountProtocolJson.Default.AccountRequest, AccountProtocol.MaximumRequestBytes, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            idle.CancelAfter(idleLimit);
            AccountUpdate? update;
            try
            {
                update = await AccountProtocol.ReadAsync(pipe, AccountProtocolJson.Default.AccountUpdate,
                    AccountProtocol.MaximumReplyBytes, idle.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("账号程序没有响应。");
            }
            if (update is null) return;
            if (update.Error is { } error) throw new InvalidDataException("账号程序拒绝了状态连接：" + error);
            received(update);
        }
    }

    // 先让它自己收尾，超时再结束。
    public async Task ShutdownAsync()
    {
        using var limit = new CancellationTokenSource(ShutdownTimeout);
        try
        {
            await SendAsync(new AccountRequest { Operation = AccountProtocol.Shutdown }, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidDataException)
        {
            // 它可能已经在退出，来不及回复；是否真的退出由下面的等待判断。
        }
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
            // 超时：由 Dispose 结束进程。或者它刚好在这之前出错，已经处理掉了。
        }
    }

    public void Dispose()
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 它刚好自己退出了。
        }
        process.Dispose();
    }

    private async Task<NamedPipeClientStream> ConnectAsync(CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, exited.Token);
            try
            {
                await pipe.ConnectAsync(ConnectTimeout, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException("账号程序已经退出。");
            }
            // 请求里有密码，发送前必须确认对方就是刚启动的那个进程。
            PipeServerIdentity.Require(pipe, ProcessId);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // 账号程序的每行输出以级别开头，例如 "W|"。
    private static void Forward(PluginLogger? logger, string? line)
    {
        if (string.IsNullOrEmpty(line) || logger is null) return;
        var marked = line.Length > 2 && line[1] == '|';
        var message = "[Account] " + (marked ? line[2..] : line);
        if (marked && line[0] == 'W') logger.Warning(message);
        else logger.Information(message);
    }
}

// 随插件发布的账号程序压缩包，以及它应有的校验值。
internal sealed record AccountPackage(string Archive, string ExecutableSha256)
{
    private const string ExecutableName = "DactAccount.exe";
    public const string LockFileName = "account.lock.json";
    // 发布时由 tools/sign-plugin.ps1 生成；自己编译的版本没有它。
    public const string PluginSignatureFileName = "plugin.sig";
    private const int InstallAttempts = 5;

    // 解压到这里而不是插件目录或配置目录：运行中的 exe 会锁住所在目录，
    // 插件更新要删旧插件目录，恢复出厂设置要整体移走配置目录。
    public static string DefaultInstallRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DalamudActCompat", "Account");

    public static AccountPackage Read(string directory)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, LockFileName)));
            var root = document.RootElement;
            return new AccountPackage(
                Path.Combine(directory, root.GetProperty("relativeArchive").GetString()!),
                root.GetProperty("executableSha256").GetString()!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw Damaged(ex);
        }
    }

    public static string? ReadPluginSignature(string directory)
    {
        try
        {
            return File.ReadAllText(Path.Combine(directory, PluginSignatureFileName)).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 没有签名不在这里报错，由账号程序决定接不接受。
            return null;
        }
    }

    // 返回校验过的 exe，已经解压过且内容没变就直接用。返回的文件关闭之前，别的程序不能改写或替换它。
    public FileStream Install(string installRoot)
    {
        // 目录名带校验值：两个游戏窗口可能正运行着不同版本，不能互相覆盖。
        var directory = Path.Combine(installRoot, ExecutableSha256[..16]);
        var executable = Path.Combine(directory, ExecutableName);
        FileStream? verified;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                verified = OpenVerified(executable);
                if (verified is null)
                {
                    Extract(directory, executable);
                    verified = OpenVerified(executable) ?? throw new IOException("账号程序解压后被改动了。");
                }
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < InstallAttempts)
            {
                // 两个游戏窗口同时启动时，另一个可能刚装好并运行了它，这时改名会被拒绝，重新检查就能用。
                // 杀毒软件扫描时也会短暂占用文件。
                Thread.Sleep(200 * attempt);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw Damaged(ex);
            }
        }
        RemoveOtherVersions(installRoot, directory);
        return verified;
    }

    private void Extract(string directory, string executable)
    {
        Directory.CreateDirectory(directory);
        // 先写临时文件再改名，另一个窗口不会读到写了一半的程序。
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var archive = ZipFile.OpenRead(Archive))
            {
                var entry = archive.GetEntry(ExecutableName) ?? throw new InvalidDataException("压缩包里没有账号程序。");
                entry.ExtractToFile(temporary);
            }
            using (var extracted = OpenVerified(temporary))
            {
                if (extracted is null) throw new InvalidDataException("账号程序的校验值不对。");
            }
            File.Move(temporary, executable, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // 文件不存在或内容不对时返回 null。
    private FileStream? OpenVerified(string path)
    {
        if (!File.Exists(path)) return null;
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(stream)).Equals(ExecutableSha256, StringComparison.OrdinalIgnoreCase)) return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        stream.Dispose();
        return null;
    }

    private static void RemoveOtherVersions(string installRoot, string current)
    {
        foreach (var directory in Directory.EnumerateDirectories(installRoot))
        {
            if (directory.Equals(current, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                // 先删 exe：另一个窗口还在用时这一步就会失败，整个目录保持完整。
                File.Delete(Path.Combine(directory, ExecutableName));
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 还在使用，下次启动再清。
            }
        }
    }

    private static AccountProgramException Damaged(Exception cause)
        => new("账号程序缺失或损坏，可能被杀毒软件隔离。请把 DACT 加入信任区，然后重新安装。", retry: false, cause);
}

// 账号程序起不来的原因，Message 直接显示给用户。retry 为 false 表示自动重试没有意义，
// 反复释放被隔离的文件只会让杀毒软件不停弹窗，所以等用户处理后手动重试。
internal sealed class AccountProgramException(string message, bool retry, Exception? cause = null) : Exception(message, cause)
{
    public bool Retry { get; } = retry;
}
