using System.Collections.Concurrent;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;

// 好友和聊天在插件这一侧的规则：什么时候替换显示内容、什么时候算做完、换账号时丢掉什么。
internal static class AccountFriendsSmokeTests
{
    private static readonly CloudFriendsSession Session = new(7, true, "isolated_a");
    private static readonly CloudApiUser Self = new("self", "isolated_a");
    private static readonly CloudApiUser Peer = new("peer", "isolated_b");
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static async Task RunAsync()
    {
        ConversationsArriveTogether();
        SessionChangeDropsEverything();
        await OperationResultsAsync();
        await ReadMarksAsync();
        RemarkRules();
        Console.WriteLine("Account friends: atomic conversation swap, stale sessions, operation results, rejected starts, read throttling and remark rules passed.");
    }

    private static (AccountFriends Friends, ConcurrentQueue<AccountRequest> Sent) Create(Func<AccountRequest, Task<AccountResponse>>? reply = null)
    {
        var sent = new ConcurrentQueue<AccountRequest>();
        var friends = new AccountFriends(request =>
        {
            sent.Enqueue(request);
            return reply?.Invoke(request) ?? Task.FromResult(new AccountResponse { Ok = true });
        });
        friends.SetSession(Session);
        return (friends, sent);
    }

    private static FriendConversationView Conversation(string id, int unread = 1)
        => new(new(id, "friend", 1, Peer, 0, unread, unread, [], [], 1, CloudChatPolicy.Notice), null, "", unread > 0) { UnreadCount = unread };

    private static FriendsState State(CloudFriendsSession session, Guid? finished = null, params string[] conversations) => new()
    {
        Session = session, State = "ready", Status = "好友服务已连接。", ConversationIds = conversations, LastFinishedOperation = finished,
        InitialSyncComplete = true, NotificationBaseline = 5, Friends = new([], 0, [], CloudChatPolicy.Notice, Self),
        Remarks = new Dictionary<string, string> { [Peer.Id] = "固定队奶妈" },
    };

    private static void ConversationsArriveTogether()
    {
        var (friends, _) = Create();
        friends.Receive(Conversation("a")); friends.Receive(Conversation("b"));
        Check(friends.Snapshot.Conversations.IsEmpty && !friends.Snapshot.InitialSyncComplete, "A partial conversation batch was shown.");
        friends.Receive(State(Session, null, "a", "b"));
        Check(friends.Snapshot is { InitialSyncComplete: true, NotificationBaseline: 5, State: "ready" } && friends.Snapshot.Conversations.Count == 2 &&
              friends.Snapshot.FriendDisplayName(Peer.Id, "改名后的账号") == "固定队奶妈（改名后的账号）", "A complete batch was not shown as a whole.");
        friends.Receive(State(Session, null, "b"));
        Check(friends.Snapshot.Conversations.Keys.Single() == "b", "A conversation the account program no longer lists stayed visible.");
    }

    private static void SessionChangeDropsEverything()
    {
        var (friends, sent) = Create();
        friends.Receive(Conversation("a")); friends.Receive(State(Session, null, "a"));
        friends.Receive(Conversation("late"));
        var next = new CloudFriendsSession(8, true, "isolated_c");
        friends.SetSession(next);
        Check(friends.Snapshot is { Friends: null, State: "loading", InitialSyncComplete: false } && friends.Snapshot.Conversations.IsEmpty && friends.Snapshot.Remarks.IsEmpty,
            "Switching accounts left the previous account's friends, chats or remarks visible.");
        friends.Receive(Conversation("a")); friends.Receive(State(Session, null, "a"));
        Check(friends.Snapshot.Friends is null && friends.Snapshot.Conversations.IsEmpty, "A late frame of the previous account was shown under the new one.");
        friends.Receive(State(next));
        Check(friends.Snapshot.Conversations.IsEmpty && friends.Snapshot.State == "ready", "The previous account's conversation leaked into the new account's first frame.");
        Check(friends.Send("a", "旧窗口里的回复", expectedSession: Session) is null && !friends.Retry("a", Session) &&
              friends.SetRemark("relation", "旧窗口里的备注", Session, 0) is null && sent.IsEmpty,
            "An action from the previous account's window was sent for the new account.");
        friends.SetSession(default);
        Check(friends.Snapshot.State == "signed-out" && !friends.Accept("request") && sent.IsEmpty, "A signed-out client still sent friend requests.");
        friends.SetSession(next); friends.Receive(State(next)); friends.Disconnected("账号程序意外停止");
        Check(friends.Snapshot is { Friends: null, Status: "账号程序意外停止", Session.IsSignedIn: false }, "A stopped account program left stale friends on screen.");
    }

    private static async Task OperationResultsAsync()
    {
        var reply = new TaskCompletionSource<AccountResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (friends, sent) = Create(_ => reply.Task);
        friends.Receive(Conversation("a")); friends.Receive(State(Session, null, "a"));
        var operation = friends.Send("a", "今晚一起吗？");
        Check(operation is not null && friends.Snapshot.Busy && sent.Single() is { Operation: AccountProtocol.ChatSend, Id: "a", Text: "今晚一起吗？", ExpectedSession: 7 } request &&
              request.OperationId == operation, "Sending did not carry the text, account session and operation.");
        Check(friends.Send("a", "连点第二次") is null && !friends.UpdatePresence(CloudPresenceSettings.Default) && sent.Count == 1, "A second action started before the first finished.");
        friends.Receive(State(Session, Guid.NewGuid(), "a"));
        Check(friends.Snapshot.Busy, "Somebody else's operation was taken for this one.");
        reply.SetResult(new AccountResponse { Ok = true });
        await Task.Delay(50);
        Check(friends.Snapshot.Busy, "An accepted request was reported as finished.");
        friends.Receive(State(Session, operation, "a"));
        Check(!friends.Snapshot.Busy && friends.Accept("request"), "A finished operation kept the friends page locked.");

        // 账号程序没有接受：界面必须立即解锁，并把没发出去的文字放回输入框。
        var (rejected, _) = Create(_ => Task.FromResult(new AccountResponse { Error = AccountProtocol.ErrorBusy }));
        rejected.Receive(State(Session));
        Check(rejected.Remove("relation"), "The rejected request never started.");
        Check(SpinWait.SpinUntil(() => !rejected.Snapshot.Busy, 2000), "A rejected operation kept the friends page locked.");
    }

    private static async Task ReadMarksAsync()
    {
        var (friends, sent) = Create();
        friends.MarkRead("a", 3);
        Check(sent.IsEmpty, "A read mark was sent before the conversation loaded.");
        friends.Receive(Conversation("a", 3)); friends.Receive(State(Session, null, "a"));
        for (var frame = 0; frame < 100; frame++) friends.MarkRead("a", 3);
        Check(sent.Single() is { Operation: AccountProtocol.ChatRead, Id: "a", Through: 3, ExpectedSession: 7 }, "An open chat sent a read mark every frame.");
        friends.MarkRead("a", 4);
        Check(sent.Count == 2, "A newer message was not marked read.");
        friends.Receive(Conversation("a", 0)); friends.Receive(State(Session, null, "a"));
        friends.MarkRead("a", 9);
        Check(sent.Count == 2 && !friends.Snapshot.HasUnread, "An already-read chat was marked again.");
        friends.Refresh();
        await Task.Yield();
        Check(sent.Last() is { Operation: AccountProtocol.FriendsRefresh, OperationId: null } && !friends.Snapshot.Busy, "A background refresh locked the page.");
    }

    private static void RemarkRules()
    {
        var (friends, sent) = Create();
        friends.Receive(State(Session));
        Check(friends.SetRemark("relation", new string('字', 41), Session, 1) is null && friends.SetRemark("relation", "两行\n备注", Session, 1) is null && sent.IsEmpty,
            "An oversized or multi-line remark was sent.");
        Check(friends.SetRemark("relation", "  固定队奶妈 ☕  ", Session, 4) is not null &&
              sent.Single() is { Operation: AccountProtocol.FriendsRemark, Id: "relation", Text: "固定队奶妈 ☕", Revision: 4 }, "The remark lost its text or revision.");
    }
}
