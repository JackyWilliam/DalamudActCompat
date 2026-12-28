using System.Runtime.CompilerServices;
using Dalamud.Game.Chat;
using Dalamud.Plugin.Services;

namespace DalamudActCompat.HuntIntel;

// 把游戏刚显示的系统消息的编号交出去。只有编号，不碰内容，也不碰别人说的话。
internal sealed class HuntGameMessages : IDisposable
{
    private readonly IChatGui chatGui;
    private readonly Action<int> hear;
    private bool listening;

    public HuntGameMessages(IChatGui chatGui, Action<int> hear, Action<string> warn)
    {
        (this.chatGui, this.hear) = (chatGui, hear);
        // 旧的卫月没有这个事件。少了它只是晚一点知道，不能让整个插件都加载不了。
        try { Listen(); }
        catch (Exception exception) when (exception is MissingMemberException or TypeLoadException) { warn("Zone-wide hunt messages are not available: " + exception.GetType().Name); }
    }

    // 找不到成员的错误在进入方法时抛出，所以必须是单独的方法。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Listen()
    {
        chatGui.LogMessage += OnMessage;
        listening = true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void StopListening() => chatGui.LogMessage -= OnMessage;

    private void OnMessage(ILogMessage message) => hear((int)message.LogMessageId);

    public void Dispose()
    {
        if (listening) StopListening();
    }
}
