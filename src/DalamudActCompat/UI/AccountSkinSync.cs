namespace DalamudActCompat.UI;

// 让这台电脑上的皮肤记录和账号上的保持一致：账号上有的补到本机，本机有的报到账号上。
// 两边都只增不减，所以国服、国际服和别的电脑得到的会合在一起，不会互相覆盖。
internal sealed class AccountSkinSync(Action<string, IReadOnlyList<string>> report, Func<long>? clock = null)
{
    // 报上去以后，账号状态里很快就会有。过了这么久还没有，就是没报成，再报一次。
    private const long RetryMilliseconds = 30_000;

    private readonly Func<long> clock = clock ?? (() => Environment.TickCount64);

    private string? checkedAccount;
    private IReadOnlyList<string>? checkedOwned;
    private HashSet<string>? checkedLocal;
    private int checkedCount;
    private long nextReport;

    // 每帧调用。返回 true 表示本机多了皮肤，需要保存设置。
    // owned 为空表示还没查到，或者服务器还没有这个功能，这时什么都不做。
    public bool Update(string? accountId, IReadOnlyList<string>? owned, HashSet<string> local)
    {
        if (accountId is null || owned is null) return false;

        var now = clock();
        if (!Changed(accountId, owned, local) && now < nextReport) return false;

        var received = Receive(owned, local);
        Report(accountId, owned, local, now);

        checkedAccount = accountId;
        checkedOwned = owned;
        checkedLocal = local;
        checkedCount = local.Count;
        return received;
    }

    // 恢复备份会换掉整个集合，只比较数量看不出来。
    private bool Changed(string accountId, IReadOnlyList<string> owned, HashSet<string> local)
        => checkedAccount != accountId || !ReferenceEquals(checkedOwned, owned) ||
           !ReferenceEquals(checkedLocal, local) || checkedCount != local.Count;

    // 这个版本不认识的皮肤先不管，更新以后自然会补上。
    private static bool Receive(IReadOnlyList<string> owned, HashSet<string> local)
    {
        var before = local.Count;
        local.UnionWith(owned.Where(SkinCatalog.IsEarned));
        return local.Count > before;
    }

    private void Report(string accountId, IReadOnlyList<string> owned, HashSet<string> local, long now)
    {
        var missing = local.Where(SkinCatalog.IsEarned).Except(owned, StringComparer.Ordinal).ToArray();
        if (missing.Length == 0)
        {
            nextReport = long.MaxValue;
            return;
        }

        report(accountId, missing);
        nextReport = now + RetryMilliseconds;
    }
}
