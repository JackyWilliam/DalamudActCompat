using System.Text.Json;

namespace DalamudActCompat.Infrastructure.Cloud;

/// <summary>
/// 登录页的“记住用户名”：保存最近一次登录成功的用户名，退出登录、登录失效或重启游戏后自动填好。不保存密码。
/// </summary>
/// <remarks>
/// 单独存一个文件，不放进插件设置：设置会进云备份，换电脑恢复后会带出别人的名字；新装的电脑多了
/// 这一项，也不再算“默认配置”，自动同步会用它把云端的旧备份挤掉。
/// </remarks>
internal sealed class RememberedUsername
{
    internal const string FileName = "login-name.json";
    private readonly string? path;
    private readonly Action<Exception> failed;
    private readonly int retryMilliseconds;
    private bool signedIn;
    // 不为 null 表示文件还没写进去，到这个时间再试。
    private long? retryAt;
    private bool unsavedSwitch;

    /// <param name="path">为 null 时只记在内存里。</param>
    internal RememberedUsername(string? path, Action<Exception>? failed = null, int retryMilliseconds = 2000)
    {
        this.path = path;
        this.failed = failed ?? (_ => { });
        this.retryMilliseconds = retryMilliseconds;
        try
        {
            if (Read() is not { } saved) return;
            Enabled = saved.Remember;
            Username = saved.Remember ? saved.Username : null;
        }
        catch (Exception ex)
        {
            // 只是少填一个输入框，读不出来不能影响登录。
            this.failed(ex);
        }
    }

    internal bool Enabled { get; private set; } = true;

    internal string? Username { get; private set; }

    /// <summary>登录成功过几次。登录页据此判断是不是又回到了登录页，每次只填一遍。</summary>
    internal int SignIns { get; private set; }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        if (!enabled) Username = null;
        Save(switched: true);
    }

    /// <summary>每帧调用。登录中改了用户名也会跟着更新。</summary>
    internal void Update(CloudClientSnapshot snapshot)
    {
        if (retryAt <= Environment.TickCount64) Save(switched: false);
        if (snapshot is not { IsSignedIn: true, Username: { Length: > 0 } name })
        {
            signedIn = false;
            return;
        }

        if (!signedIn) SignIns++;
        signedIn = true;
        if (!Enabled || Username == name) return;
        Username = name;
        Save(switched: false);
    }

    private Document? Read()
        => path is null || !File.Exists(path) ? null : JsonSerializer.Deserialize<Document>(File.ReadAllText(path));

    // switched：用户在这个窗口里动了开关，以这里为准。
    private void Save(bool switched)
    {
        if (path is null) return;
        // 开关还没写进文件时，文件里的旧值不算别的窗口关掉的。
        switched |= unsavedSwitch;
        // 几个游戏窗口共用配置目录，先写临时文件再替换，别的窗口不会读到一半。
        var temporary = $"{path}.tmp-{Environment.ProcessId}";
        try
        {
            if (!switched && IsSwitchedOffElsewhere())
            {
                Enabled = false;
                Username = null;
            }
            else
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(new Document(Enabled, Username)));
                File.Move(temporary, path, overwrite: true);
            }
            retryAt = null;
            unsavedSwitch = false;
        }
        catch (Exception ex)
        {
            try { File.Delete(temporary); } catch (Exception) { /* 下次写入会覆盖它。 */ }
            // 关掉开关后名字必须真的从文件里消失，所以一直试到写进去为止；日志只记第一次。
            if (retryAt is null) failed(ex);
            retryAt = Environment.TickCount64 + retryMilliseconds;
            unsavedSwitch = switched;
        }
    }

    // 另一个游戏窗口关掉了开关。记名字不能把它重新打开。
    private bool IsSwitchedOffElsewhere()
    {
        try { return Read() is { Remember: false }; }
        catch (JsonException) { return false; }
    }

    private sealed record Document(bool Remember, string? Username);
}
