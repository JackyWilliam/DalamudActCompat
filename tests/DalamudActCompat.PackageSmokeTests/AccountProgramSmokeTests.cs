using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Infrastructure.Storage;

// 插件怎样启动、监督账号程序，以及它出问题时 DACT 的表现。登录、加密和服务器接口在账号程序自己的仓库里测。
internal static class AccountProgramSmokeTests
{
    private static readonly string TestExecutable = Path.Combine(AppContext.BaseDirectory, "DalamudActCompat.PackageSmokeTests.exe");
    private static readonly CloudBanNotice Ban = new("BAN-1", "permanent", DateTimeOffset.UnixEpoch, null, "测试");
    private static void Check(bool ok, string message) { if (!ok) throw new Exception("Account program: " + message); }

    internal static async Task RunAsync(string testRoot)
    {
        var root = Path.Combine(testRoot, "account-program");
        Directory.CreateDirectory(root);
        Grace();
        Install(root);
        Leftovers();
        // 要等完四次重启间隔，和其他测试同时跑。
        var blocked = BlockedAsync(root);
        await ShippedProgramAsync(root);
        await RestartAsync(root);
        await VersionMismatchAsync(root);
        await BansAsync(root);
        await ImpostorAsync(root);
        await BackupsAsync(root);
        await blocked;
        Console.WriteLine("Account program: shipped package, handshake, crash/hang restart with grace, version mismatch, bans, impostor pipe, region update and backups passed.");
    }

    private static CloudClientSnapshot Usable(string name = "fixture")
        => CloudClientSnapshot.SignedOut("已登录") with { IsSignedIn = true, Username = name, Recovery = new(DiscordBound: true) };

    private static void Grace()
    {
        long now = 1_000_000;
        var gate = new AccountGate(() => now);
        void Expect(bool usable, string message) => Check(gate.Snapshot.CanUseDact == usable, message);
        Check(gate.Snapshot is { IsBusy: true, StatusMessage: AccountGate.StartingMessage, CanUseDact: false }, "the state before the first report was not 'starting'.");
        gate.Lost("停止", restarting: true);
        Expect(false, "a login that was never confirmed got a grace period.");

        gate.Update(Usable());
        gate.Lost("停止", restarting: true);
        Expect(true, "a crash stopped DACT immediately.");
        Check(gate.Snapshot is { StatusIsError: true, StatusMessage: "停止", Username: "fixture" }, "the grace period hid that the program had stopped.");
        now += 240_000;
        gate.Update(CloudClientSnapshot.SignedOut("正在验证登录…") with { IsBusy = true });
        Expect(true, "the login check after a restart interrupted DACT.");
        gate.Lost("又停止", restarting: true);
        now += 59_999; Expect(true, "the grace period ended early.");
        now += 1; Expect(false, "crashing again extended the grace period.");

        gate.Update(Usable());
        gate.Lost("停止", restarting: true);
        gate.Update(CloudClientSnapshot.SignedOut());
        now += 9_999; Expect(true, "a program that had only just started ended the grace period.");
        gate.Update(CloudClientSnapshot.SignedOut() with { IsBusy = true });
        now += 5_000; Expect(true, "a check in progress counted as signed out.");
        gate.Update(CloudClientSnapshot.SignedOut("连不上服务器") with { StatusIsError = true });
        now += 20_000; Expect(true, "an unreachable server counted as signed out.");
        gate.Update(Usable() with { Recovery = null });
        now += 20_000; Expect(true, "a restored login whose Discord status was still unknown counted as signed out.");
        gate.Update(CloudClientSnapshot.SignedOut());
        now += 9_999; Expect(true, "waiting for the Discord status started the sign-out countdown.");
        now += 1; Expect(false, "a confirmed sign-out kept DACT running until the grace period ended.");

        gate.Update(Usable());
        gate.Update(CloudClientSnapshot.SignedOut());
        Expect(false, "a normal sign-out got a grace period.");
        gate.Update(Usable());
        gate.Lost("停止", restarting: true);
        gate.Update(CloudClientSnapshot.SignedOut() with { ActiveBan = Ban });
        Expect(false, "a ban received during the grace period was ignored.");
        gate.Lost("停止", restarting: true);
        Check(gate.Snapshot is { ActiveBan: not null, CanUseDact: false }, "stopping the account program lifted a ban.");
    }

    // 游戏在备份中途崩溃会留下没有加密的配置；另一个游戏窗口正在用的不能删。
    private static void Leftovers()
    {
        var crashed = Directory.CreateTempSubdirectory(AccountBackups.WorkspacePrefix);
        var active = Directory.CreateTempSubdirectory(AccountBackups.WorkspacePrefix);
        try
        {
            File.WriteAllText(Path.Combine(crashed.FullName, "backup.zip"), "fixture");
            crashed.LastWriteTimeUtc = DateTime.UtcNow.AddHours(-2);
            AccountBackups.RemoveLeftovers();
            Check(!Directory.Exists(crashed.FullName) && Directory.Exists(active.FullName), "an unencrypted configuration left by a crash was kept, or one in use was deleted.");
        }
        finally { active.Delete(true); }
    }

    private static AccountPackage ShippedPackage() => AccountPackage.Read(Path.Combine(AppContext.BaseDirectory, "account"));

    private static void Install(string root)
    {
        var shipped = ShippedPackage();
        var target = Path.Combine(root, "install");
        var old = Path.Combine(target, "0123456789abcdef"); Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "DactAccount.exe"), "old version");
        var executable = shipped.Install(target);
        string Hash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(executable)));
        Check(Hash().Equals(shipped.ExecutableSha256, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(old), "installing the shipped package failed or kept an unused version.");
        var written = File.GetLastWriteTimeUtc(executable);
        Check(shipped.Install(target) == executable && File.GetLastWriteTimeUtc(executable) == written, "an intact program was extracted again.");
        File.AppendAllText(executable, "changed");
        shipped.Install(target);
        Check(Hash().Equals(shipped.ExecutableSha256, StringComparison.OrdinalIgnoreCase), "a modified program was started instead of being replaced.");

        // 两个游戏窗口同时启动：另一个正占着这个文件，稍后才放开。
        var shared = Path.Combine(root, "install-busy", shipped.ExecutableSha256[..16], "DactAccount.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(shared)!);
        var other = new FileStream(shared, FileMode.Create, FileAccess.Write, FileShare.None);
        var waiting = Task.Run(() => shipped.Install(Path.Combine(root, "install-busy")));
        Thread.Sleep(300);
        Check(!waiting.IsCompleted, "a file in use by another game client was reported as damaged.");
        other.Dispose();
        Check(waiting.GetAwaiter().GetResult() == shared && Directory.GetFiles(Path.GetDirectoryName(shared)!).Length == 1, "installing beside another game client failed.");

        void Rejected(AccountPackage package, string what)
        {
            var directory = Path.Combine(root, "rejected-" + Guid.NewGuid().ToString("N"));
            try { package.Install(directory); }
            catch (AccountProgramException ex)
            {
                Check(!ex.Retry && !Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any(), $"{what} was retried automatically or left files behind.");
                return;
            }
            throw new Exception($"Account program: {what} was accepted.");
        }
        Rejected(shipped with { ExecutableSha256 = new string('0', 64) }, "a program with the wrong checksum");
        Rejected(shipped with { Archive = Path.Combine(root, "missing.zip") }, "a missing package");
        var damaged = Path.Combine(root, "damaged.zip"); File.WriteAllBytes(damaged, File.ReadAllBytes(shipped.Archive)[..^4096]);
        Rejected(shipped with { Archive = damaged }, "a truncated package");
        try { AccountPackage.Read(root); throw new Exception("Account program: a missing lock file was accepted."); }
        catch (AccountProgramException ex) { Check(!ex.Retry, "a missing lock file was retried automatically."); }
    }

    // 随插件发布的那个 exe。本机假网站对一切请求都回答 404，所以只能验证到登录失败为止。
    private static async Task ShippedProgramAsync(string root)
    {
        using var site = new TcpListener(IPAddress.Loopback, 0); site.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var connection = await site.AcceptTcpClientAsync();
                _ = Task.Run(async () =>
                {
                    using (connection)
                    {
                        await connection.GetStream().ReadAsync(new byte[16384]);
                        await connection.GetStream().WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                    }
                });
            }
        });
        var config = Path.Combine(root, "shipped", "DalamudActCompat"); Directory.CreateDirectory(config);
        var hello = new AccountHello("1.0.2.4", "CN", config, Path.Combine(config, "rollback"));
        var executable = ShippedPackage().Install(Path.Combine(root, "install"));
        using var client = new AccountClient(() => executable, () => hello, loopbackSite: $"http://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/");
        client.Start();
        await Until(() => client.Snapshot is { IsBusy: false, IsSignedIn: false } && client.ProcessId != 0, "the shipped program never reported its state");
        var login = await client.SendAsync(new AccountRequest { Operation = AccountProtocol.Login, Username = "nobody", Password = "wrong-password" }, default);
        Check(client.Snapshot is { IsSignedIn: false, StatusIsError: true } && !client.Snapshot.StatusMessage.Contains("wrong-password"), $"a failed login was not shown (ok={login.Ok}).");
        var process = Process.GetProcessById(client.ProcessId);
        var stop = Stopwatch.StartNew();
        await client.StopAsync();
        Check(process.WaitForExit(1000) && stop.ElapsedMilliseconds < 7000, "unloading the plugin left the shipped program running.");

        // 协议版本由真程序自己核对。
        using var direct = AccountProgram.Start(executable, null, $"http://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var refused = await direct.SendAsync(new AccountRequest { Operation = AccountProtocol.Hello, ProtocolVersion = AccountProtocol.Version - 1, ConfigDirectory = config, RollbackDirectory = config }, limit.Token);
        Check(refused is { Ok: false, Error: AccountProtocol.ErrorProtocolVersion }, "the shipped program accepted another protocol version.");
    }

    private sealed class Fake : IDisposable
    {
        public string Root { get; }
        public string? Region { get; set; }
        public AccountClient Client { get; }

        public Fake(string root, string name, AccountState? start)
        {
            Root = Path.Combine(root, name); Directory.CreateDirectory(Root);
            if (start is not null) File.WriteAllText(Path.Combine(Root, FakeAccountProgram.StateFile), Json(start));
            Client = new AccountClient(() => TestExecutable, () => new AccountHello("1.0.2.4", Region, Root, Root), loopbackSite: Root, watchIdleLimit: TimeSpan.FromSeconds(2));
        }

        public string[] Log => File.Exists(Path.Combine(Root, FakeAccountProgram.LogFile)) ? File.ReadAllLines(Path.Combine(Root, FakeAccountProgram.LogFile)) : [];
        public void Put(string file) => File.WriteAllText(Path.Combine(Root, file), "");
        public void Remove(string file) => File.Delete(Path.Combine(Root, file));
        public Task<AccountResponse> Do(string operation, string? text = null) => Client.SendAsync(new AccountRequest { Operation = operation, Text = text }, default);
        public Task Set(AccountState state) => Do(FakeAccountProgram.SetState, Json(state));
        public void Dispose() => Client.Dispose();
        private static string Json(AccountState state) => JsonSerializer.Serialize(state, AccountProtocolJson.Default.AccountState);
    }

    private static AccountState SignedIn(long session = 1, string name = "fixture") => new() { Account = Usable(name), Session = new(session, true, name) };

    private static async Task RestartAsync(string root)
    {
        using var fake = new Fake(root, "restart", SignedIn());
        var client = fake.Client; client.Start();
        await Until(() => client.Snapshot is { CanUseDact: true, IsBusy: false }, "the saved login was not adopted");
        Check(client.Session is { Generation: 1, Username: "fixture" } && client.Friends.Snapshot.Session == client.Session, "the friends page did not follow the login.");
        // 区服要等游戏加载完才识别出来。
        fake.Region = "CN";
        await Until(() => fake.Log.Contains("hello CN"), "a region detected later was never reported");

        foreach (var failure in new[] { FakeAccountProgram.Exit, FakeAccountProgram.Hang })
        {
            var before = client.ProcessId;
            var stopped = Process.GetProcessById(before);
            await fake.Do(failure);
            // 卡死要等接收超时才能发现，期间 DACT 必须照常可用。
            var usable = true;
            await Until(() => { usable &= client.Snapshot.CanUseDact; return client.ProcessId != before && client.ProcessId != 0 && client.Snapshot is { CanUseDact: true, IsBusy: false }; }, $"no recovery after {failure}");
            Check(usable, $"{failure} interrupted DACT before the program was back.");
            Check(stopped.WaitForExit(2000), $"{failure} left the old process running.");
        }

        fake.Put(FakeAccountProgram.EarlierRevisionFile);
        var earlier = client.ProcessId;
        await fake.Do(FakeAccountProgram.Exit);
        await Until(() => client.ProcessId != earlier && client.ProcessId != 0 && client.Snapshot is { CanUseDact: true, IsBusy: false }, "a restart after the clock moved back was ignored");

        var pending = fake.Do(AccountProtocol.RefreshBackups);
        Check((await pending).Ok, "a request after recovery failed.");
        var last = Process.GetProcessById(client.ProcessId);
        await client.StopAsync();
        Check(last.WaitForExit(2000) && fake.Log.Last() == AccountProtocol.Shutdown, "unloading did not shut the program down cleanly.");
        Check(!(await fake.Do(AccountProtocol.RefreshBackups)).Ok, "a request after unloading was accepted.");
    }

    private static async Task BlockedAsync(string root)
    {
        using var fake = new Fake(root, "blocked", SignedIn());
        fake.Put(FakeAccountProgram.RefuseStartFile);
        fake.Client.Start();
        await Until(() => fake.Client.Problem is not null, "a program that never answers was restarted forever");
        Check(fake.Client.Snapshot is { IsBusy: false, StatusIsError: true } && fake.Log.Length == 4, $"a blocked program was started {fake.Log.Length} times or left the page loading.");
        fake.Remove(FakeAccountProgram.RefuseStartFile);
        fake.Client.Retry();
        await Until(() => fake.Client is { Problem: null, Snapshot.CanUseDact: true }, "a program that was unblocked could not be started again");
    }

    private static async Task VersionMismatchAsync(string root)
    {
        using var fake = new Fake(root, "version", SignedIn());
        fake.Put(FakeAccountProgram.RefuseVersionFile);
        fake.Client.Start();
        await Until(() => fake.Client.Problem is not null, "an incompatible program was not reported");
        Check(fake.Client.Snapshot is { CanUseDact: false, IsBusy: false, StatusIsError: true }, "an incompatible program was used or left the page loading.");
        await Task.Delay(1500);
        Check(fake.Log.Count(line => line == "start") == 1, "an incompatible program was restarted in a loop.");
        var refused = await fake.Do(AccountProtocol.RefreshBackups);
        Check(!refused.Ok && refused.Message == fake.Client.Problem, "a request did not explain why the program is unavailable.");
        fake.Remove(FakeAccountProgram.RefuseVersionFile);
        fake.Client.Retry();
        await Until(() => fake.Client is { Problem: null, Snapshot.CanUseDact: true }, "the retry button did not start the program again");
    }

    private static async Task BansAsync(string root)
    {
        using var fake = new Fake(root, "bans", SignedIn());
        int received = 0, lifted = 0; CloudBanNotice? liftedBan = null;
        fake.Client.BanReceived += ban => { if (ban == Ban) received++; };
        fake.Client.BanLifted += ban => { lifted++; liftedBan = ban; };
        fake.Client.Start();
        await Until(() => fake.Client.Snapshot.CanUseDact, "the ban fixture never signed in");
        var banned = new AccountState { Account = CloudClientSnapshot.SignedOut("账号已被封禁") with { Username = "fixture" }, ActiveBan = Ban };
        await fake.Set(banned);
        await Until(() => received == 1, "a ban was not announced");
        Check(fake.Client.Snapshot is { CanUseDact: false, ActiveBan: not null }, "a ban did not stop DACT.");
        await File.WriteAllTextAsync(Path.Combine(fake.Root, FakeAccountProgram.StateFile), JsonSerializer.Serialize(banned, AccountProtocolJson.Default.AccountState));
        var before = fake.Client.ProcessId;
        await fake.Do(FakeAccountProgram.Exit);
        await Until(() => { Check(!fake.Client.Snapshot.CanUseDact && fake.Client.Snapshot.ActiveBan is not null, "killing the account program lifted a ban."); return fake.Client.ProcessId != before && fake.Client.ProcessId != 0; }, "no restart while banned");
        await fake.Set(new AccountState { Account = Usable(), Session = new(2, true, "fixture"), BanLiftCount = 1, LiftedBan = Ban });
        await Until(() => lifted == 1, "a lifted ban was not announced");
        Check(liftedBan == Ban && fake.Client.Snapshot.CanUseDact && received == 1, "a lifted ban kept DACT stopped or was announced twice.");
    }

    // 请求里有密码：管道另一端不是刚启动的那个进程时，一个字节都不能发出去。
    private static async Task ImpostorAsync(string root)
    {
        var directory = Path.Combine(root, "impostor"); Directory.CreateDirectory(directory);
        var pipeName = "DactAccount-test-" + Guid.NewGuid().ToString("N");
        await using var impostor = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var real = AccountProgram.Start(TestExecutable, null, directory);
        var process = Process.GetProcessById(real.ProcessId);
        using var target = (AccountProgram)typeof(AccountProgram).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single().Invoke([process, pipeName]);
        var waiting = impostor.WaitForConnectionAsync();
        try
        {
            await target.SendAsync(new AccountRequest { Operation = AccountProtocol.Login, Username = "fixture", Password = "secret" }, default);
            throw new Exception("Account program: another process received a login request.");
        }
        catch (IOException refused) when (refused.Message.Contains("not served by", StringComparison.Ordinal)) { }
        await waiting;
        var buffer = new byte[1];
        int read;
        try { read = await impostor.ReadAsync(buffer); } catch (IOException) { read = 0; }
        Check(read == 0, "another process received part of a login request.");
    }

    private static async Task BackupsAsync(string root)
    {
        using var fake = new Fake(root, "backups", SignedIn());
        var pluginConfigs = Path.Combine(fake.Root, "pluginConfigs");
        var config = Path.Combine(pluginConfigs, "DalamudActCompat"); Directory.CreateDirectory(Path.Combine(config, "Config"));
        var main = Path.Combine(pluginConfigs, "DalamudActCompat.json");
        var triggers = Path.Combine(config, "Config", "Triggernometry.config.xml");
        await File.WriteAllTextAsync(main, """{"Version":16,"Marker":"cloud"}""");
        await File.WriteAllTextAsync(triggers, "<triggers>cloud</triggers>");
        var client = fake.Client;
        var backups = new AccountBackups(client, new PortableConfigurationBackupService(), config);
        client.Start();
        await Until(() => client.Snapshot is { CanUseDact: true, IsBusy: false }, "the backup fixture never signed in");
        // 打包好的配置没有加密，做完必须立刻删掉。
        string[] Leftovers() => Directory.GetDirectories(Path.GetTempPath(), "DalamudActCompat-cloud-*");
        var existing = Leftovers();

        Check(await backups.UploadAsync(automatic: true, default) && !await backups.UploadAsync(automatic: true, default), "automatic sync did not upload once and then skip the unchanged configuration.");
        Check(await backups.UploadAsync(automatic: false, default), "a manual upload was skipped.");
        await File.WriteAllTextAsync(triggers, "<triggers>local</triggers>");
        await backups.PreviewAsync("backup-1", default);
        Check(backups.RestorePreview is { ChangedFiles: >= 1 } && await File.ReadAllTextAsync(triggers) == "<triggers>local</triggers>", $"the preview was missing or changed the configuration ({backups.RestorePreview?.ChangedFiles.ToString() ?? client.Snapshot.StatusMessage}).");
        await backups.UploadAsync(automatic: true, default);
        Check(backups.RestorePreview is null, "a preview compared with older settings was kept after an upload.");
        await File.WriteAllTextAsync(triggers, "<triggers>cloud</triggers>");
        await backups.UploadAsync(automatic: false, default);
        await File.WriteAllTextAsync(triggers, "<triggers>local</triggers>");

        fake.Put(FakeAccountProgram.RefuseRollbackFile);
        Check(!await backups.RestoreAsync("backup-1", default) && await File.ReadAllTextAsync(triggers) == "<triggers>local</triggers>" &&
              client.Snapshot is { StatusIsError: true, StatusMessage: "磁盘已满" }, "restore replaced the configuration without a rollback copy, or hid the reason.");
        fake.Remove(FakeAccountProgram.RefuseRollbackFile);
        Check(await backups.RestoreAsync("backup-1", default) && await File.ReadAllTextAsync(triggers) == "<triggers>cloud</triggers>" && backups.RestorePreview is null,
            "restore did not apply the cloud configuration.");
        Check(await backups.RollbackAsync(default) && await File.ReadAllTextAsync(triggers) == "<triggers>local</triggers>", "rollback did not bring back the previous configuration.");

        await backups.PreviewAsync("backup-1", default);
        await fake.Set(SignedIn(2, "other"));
        await Until(() => client.Session.Generation == 2, "the account switch was not reported");
        Check(backups.RestorePreview is null, "another account could restore the previous account's preview.");
        await File.WriteAllTextAsync(Path.Combine(fake.Root, FakeAccountProgram.CloudFile), "not a zip");
        Check(!await backups.RestoreAsync("backup-1", default) && await File.ReadAllTextAsync(triggers) == "<triggers>local</triggers>" && client.Snapshot.StatusIsError,
            "a damaged backup changed the configuration or was not reported.");
        using var canceled = new CancellationTokenSource(); await canceled.CancelAsync();
        Check(!await backups.UploadAsync(automatic: false, canceled.Token) && client.Snapshot is { StatusIsError: false, StatusMessage: "操作已取消。" }, "a canceled upload was not reported as canceled.");
        Check(!Leftovers().Except(existing).Any(), "an unencrypted configuration package was left in the temp folder.");
        Check(File.ReadAllText(Path.Combine(fake.Root, FakeAccountProgram.LogFile)).Contains(AccountProtocol.ProtectRollback), "restore never saved the previous configuration.");
    }

    private static async Task Until(Func<bool> condition, string message)
    {
        var limit = Stopwatch.StartNew();
        while (!condition())
        {
            if (limit.Elapsed > TimeSpan.FromSeconds(20)) throw new Exception("Account program: " + message + ".");
            await Task.Delay(20);
        }
    }
}
