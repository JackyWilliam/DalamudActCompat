using DactAccount.Protocol;

namespace DalamudActCompat.HuntIntel;

// 聊天栏里的句子会一直留着，点的时候可能已经过了很久。先弄清楚它说的目标现在怎么样，免得白换一趟服务器。
// askForList 让账号程序把列表发过来：列表页平时关着，那时手里没有。
// isCovered 是现在收不收那个服务器的情报：不收的话，列表里没有它也说明不了什么。
internal sealed class HuntLateLink(Func<HuntView?> view, Action askForList, Func<int, bool> isCovered, Func<long> seconds)
{
    // 账号程序平时一秒内就回。它没在运行时不能让玩家一直等。
    private const int Patience = 3;
    private (HuntItem Said, Action<HuntItem?> Answer, long Since)? waiting;

    // 给 answer 的是它现在的样子，已经没有它了就是空的。问不出来时，还是那句话里说的样子。
    public void Ask(HuntItem said, Action<HuntItem?> answer)
    {
        waiting = (said, answer, seconds());
        Update();
    }

    public void Cancel() => waiting = null;

    public void Update()
    {
        if (waiting is not { } question) return;
        askForList();
        var known = view();
        if (known?.Items is null && seconds() - question.Since < Patience) return;
        waiting = null;
        question.Answer(Now(question.Said, known));
    }

    private HuntItem? Now(HuntItem said, HuntView? known)
    {
        // 按目标和地方找，不按编号：同一个目标可能已经结束，又出现了新的一次。
        var same = known?.Items?.Where(item => (item.Kind, item.Target, item.World, item.DataCenter, item.Territory, item.Instance)
                                               == (said.Kind, said.Target, said.World, said.DataCenter, said.Territory, said.Instance))
            .OrderBy(item => item.State == HuntState.Ended || item.Elsewhere).FirstOrDefault();
        if (same is not null) return same;
        return known is { Items: not null, Connection: HuntConnection.Connected } && isCovered(said.World) ? null : said;
    }
}
