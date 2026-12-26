using System.Collections.Immutable;
using DactAccount.Protocol;
using DalamudActCompat.Infrastructure.Cloud;

namespace DalamudActCompat.Account;

// 界面这一侧的好友和聊天：保存账号程序推送来的内容，并把点击变成请求。
// 界面在游戏的绘制线程调用，这里的方法都立即返回；操作结果随后出现在 Snapshot 里。
internal sealed class AccountFriends(Func<AccountRequest, Task<AccountResponse>> send)
{
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromSeconds(5);
    private readonly Lock sync = new();
    private readonly Dictionary<string, FriendConversationView> incoming = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Through, long SentAt)> sentReads = new(StringComparer.Ordinal);
    private volatile FriendsChatSnapshot snapshot = FriendsChatSnapshot.Empty(default);
    // 用户点下但还没有结果的操作，一次只有一个。
    private Guid? pending;
    // 正在进行的查找，以及要不要藏起账号程序带来的查找结果。
    private Guid? pendingLookup;
    private bool lookupHidden;

    public FriendsChatSnapshot Snapshot => snapshot;

    // 登录、退出或换账号。旧账号的内容必须立即消失，不能等下一次好友列表。
    public void SetSession(CloudFriendsSession session)
    {
        lock (sync)
        {
            if (snapshot.Session == session) return;
            ResetLocked(FriendsChatSnapshot.Empty(session));
        }
    }

    public void Disconnected(string status)
    {
        lock (sync) ResetLocked(FriendsChatSnapshot.Empty(default) with { Status = status });
    }

    // 会话是一条一条到的，等收到好友列表才算齐，然后一次性换上。先显示一半的话，
    // “历史已加载完”会早于历史本身，旧消息会被当成新消息弹出来。
    public void Receive(FriendConversationView conversation)
    {
        lock (sync) incoming[conversation.Chat.Id] = conversation;
    }

    public void Receive(FriendsState state)
    {
        lock (sync)
        {
            var conversations = state.Session == snapshot.Session
                ? snapshot.Conversations : ImmutableDictionary<string, FriendConversationView>.Empty;
            var existing = state.ConversationIds.ToHashSet(StringComparer.Ordinal);
            conversations = conversations.RemoveRange(conversations.Keys.Where(id => !existing.Contains(id))).SetItems(incoming);
            incoming.Clear();
            // 好友帧和账号帧走同一条连接、账号在前，会话不同说明这一帧已经过时。
            if (state.Session != snapshot.Session) return;
            if (state.LastFinishedOperation is { } finished && finished == pending) pending = null;
            if (pendingLookup is not null && pendingLookup == state.LastFinishedOperation)
            {
                pendingLookup = null;
                // 查找失败时，账号程序仍带着上一次找到的人。不藏起来的话，会把申请发给上一个人。
                // 先失败、再查找成功时，状态要等下次刷新才恢复成 ready，所以还要看提示文字。
                lookupHidden = state.State != "ready" && state.Status is not ("已找到账号。" or "未找到可添加的账号。");
            }
            snapshot = new FriendsChatSnapshot(state.Session, state.State, state.Status, pending is not null,
                state.Friends, lookupHidden ? null : state.Lookup, conversations)
            {
                InitialSyncComplete = state.InitialSyncComplete,
                NotificationBaseline = state.NotificationBaseline,
                Remarks = state.Remarks.ToImmutableDictionary(),
                LastSavedRemark = state.LastSavedRemark,
                RemarkStatus = state.RemarkStatus,
            };
        }
    }

    public void Refresh()
    {
        if (snapshot.Session is { IsSignedIn: true } session)
            _ = send(new AccountRequest { Operation = AccountProtocol.FriendsRefresh, ExpectedSession = session.Generation });
    }

    // 按用户名和按账号 ID 是两种查找，互不代替。两种都走同一个请求：ID 前面加 #，用户名里不可能有 #，
    // 服务器据此区分。账号程序只转发文字，所以不用为此更新。
    public bool Lookup(string username) => !username.Contains('#') && StartLookup(username.Trim());

    public bool LookupNumber(string text) => TryParseAccountNumber(text, out var number) && StartLookup("#" + number);

    // 中文输入法会打出全角数字，别人发来的 ID 前面也可能带 #。
    public static bool TryParseAccountNumber(string text, out string number)
    {
        number = string.Concat(text.Trim().Select(c => c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c)).TrimStart('#', '＃').TrimStart('0');
        return number.Length is > 0 and <= 9 && number.All(char.IsAsciiDigit);
    }

    private bool StartLookup(string text) => Begin((operation, session) => new()
    { Operation = AccountProtocol.FriendsLookup, Text = text, OperationId = operation, ExpectedSession = session }, lookup: true) is not null;

    public bool Request(string username) => Begin((operation, session) => new()
    { Operation = AccountProtocol.FriendsRequest, Text = username, OperationId = operation, ExpectedSession = session }) is not null;

    public bool Accept(string id) => Begin(AccountProtocol.FriendsAccept, id);
    public bool Decline(string id) => Begin(AccountProtocol.FriendsDecline, id);
    public bool Remove(string id) => Begin(AccountProtocol.FriendsRemove, id);
    public bool Discard(string id) => Begin(AccountProtocol.ChatDiscard, id);

    public Guid? SetRemark(string relationId, string value, CloudFriendsSession expectedSession, long expectedRevision)
        => !FriendRemark.IsValid(value.Trim()) ? null : Begin((operation, session) => new()
        {
            Operation = AccountProtocol.FriendsRemark, Id = relationId, Text = value.Trim(), Revision = expectedRevision,
            OperationId = operation, ExpectedSession = session,
        }, expectedSession);

    public bool UpdatePresence(CloudPresenceSettings settings) => Begin((operation, session) => new()
    { Operation = AccountProtocol.FriendsPresence, Presence = settings, OperationId = operation, ExpectedSession = session }) is not null;

    public Guid? Send(string id, string text, string? quick = null, CloudFriendsSession? expectedSession = null)
        => Begin((operation, session) => new()
        {
            Operation = AccountProtocol.ChatSend, Id = id, Text = text, QuickMessageId = quick,
            OperationId = operation, ExpectedSession = session,
        }, expectedSession);

    public bool Retry(string id, CloudFriendsSession? expectedSession = null, Guid? expectedOperation = null)
        => Begin((operation, session) => new()
        {
            Operation = AccountProtocol.ChatRetry, Id = id, PendingOperation = expectedOperation,
            OperationId = operation, ExpectedSession = session,
        }, expectedSession) is not null;

    // 聊天窗口打开时每帧都会调用，所以同一位置短时间内只发一次。
    public void MarkRead(string id, long through)
    {
        var state = snapshot;
        if (through < 1 || state.State != "ready" || state.Conversations.GetValueOrDefault(id)?.Unread != true) return;
        var now = Environment.TickCount64;
        lock (sync)
        {
            if (sentReads.TryGetValue(id, out var sent) && sent.Through >= through && now - sent.SentAt < ReadRetryDelay.TotalMilliseconds) return;
            sentReads[id] = (through, now);
        }
        _ = send(new AccountRequest { Operation = AccountProtocol.ChatRead, Id = id, Through = through, ExpectedSession = state.Session.Generation });
    }

    private bool Begin(string name, string id) => Begin((operation, session) => new()
    { Operation = name, Id = id, OperationId = operation, ExpectedSession = session }) is not null;

    // 返回操作编号；没登录、换了账号或上一个操作没结束时返回 null，什么都不做。
    private Guid? Begin(Func<Guid, long, AccountRequest> build, CloudFriendsSession? expectedSession = null, bool lookup = false)
    {
        var operation = Guid.NewGuid();
        AccountRequest request;
        lock (sync)
        {
            var session = snapshot.Session;
            if (!session.IsSignedIn || pending is not null || (expectedSession is { } expected && expected != session)) return null;
            pending = operation;
            snapshot = snapshot with { Busy = true };
            if (lookup)
            {
                pendingLookup = operation;
                lookupHidden = true;
                snapshot = snapshot with { Lookup = null };
            }
            request = build(operation, session.Generation);
        }
        _ = CompleteAsync();
        return operation;

        async Task CompleteAsync()
        {
            // 成功只表示账号程序开始做了，做完以好友帧里的操作编号为准；没开始做就在这里结束，
            // 界面会把没发出去的文字放回输入框。
            if ((await send(request).ConfigureAwait(false)).Ok) return;
            lock (sync)
            {
                if (pending != operation) return;
                pending = null;
                snapshot = snapshot with { Busy = false };
            }
        }
    }

    private void ResetLocked(FriendsChatSnapshot next)
    {
        incoming.Clear();
        sentReads.Clear();
        pending = pendingLookup = null;
        lookupHidden = false;
        snapshot = next;
    }
}
