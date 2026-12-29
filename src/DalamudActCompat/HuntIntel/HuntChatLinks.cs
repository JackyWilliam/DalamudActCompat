using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using DactAccount.Protocol;

namespace DalamudActCompat.HuntIntel;

// 聊天栏里的一句。Map 有值时后面跟着它的地图链接。
internal sealed record HuntChatLine(string Text, HuntItem? Map = null, HuntChatGo? Go = null);

// 句子最后能点的字。World 是要先换过去的服务器，前面已经写过或者没有时为空。
internal sealed record HuntChatGo(string? World, string Label, Action Click);

// 聊天栏里能点的字。游戏只记得每句的编号，点了以后按编号找回要做什么。
// 旧的句子一直留在聊天栏里，编号重了就会去错地方，所以每句都用新的。
// start 要比上次运行时用过的都大：重新打开插件后，那时的句子也还在。
// isAllowed 在点的时候才看：说这句话的时候还能用，现在不一定。
internal sealed class HuntChatLinks(IChatGui chatGui, uint start, Func<bool> isAllowed) : IDisposable
{
    // 再早的早就过时了，一直记着只会越积越多。
    private const int Kept = 300;
    private readonly Queue<uint> known = [];
    private uint last = start;

    public DalamudLinkPayload Add(Action click)
    {
        if (known.Count == Kept) chatGui.RemoveChatLinkHandler(known.Dequeue());
        known.Enqueue(++last);
        return chatGui.AddChatLinkHandler(last, (_, _) => { if (isAllowed()) click(); });
    }

    public void Dispose()
    {
        while (known.TryDequeue(out var id)) chatGui.RemoveChatLinkHandler(id);
    }
}
