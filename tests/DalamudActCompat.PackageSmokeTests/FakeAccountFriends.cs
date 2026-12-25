using System.Collections.Concurrent;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;

// 模拟账号程序的好友部分：收到界面的请求就改自己的数据，再像真程序一样推送会话和好友帧。
// 只到管道消息这一层，没有服务器。
internal sealed class FakeAccountFriends
{
    private readonly Lock sync = new();
    private readonly Dictionary<string, long> readThrough = new();
    private AccountFriends? friends;
    private CloudChatSendRequest? unconfirmed;
    private string sendStatus = "";
    private Guid? lastPrepared, lastFinished, lastSavedRemark;
    private long nextMessage;
    private long? notificationBaseline;

    public CloudApiUser Self = new(Guid.NewGuid().ToString(), "isolated_a");
    public readonly CloudApiUser Peer;
    public readonly string Id = Guid.NewGuid().ToString();
    public CloudFriendsSession FriendsSession { get; } = new(1, true, "isolated_a");
    public CloudChatConversation Chat;
    public readonly List<CloudChatConversation> AdditionalChats = [];
    public readonly List<CloudFriendRelation> Requests = [];
    public readonly ConcurrentQueue<CloudChatSendRequest> Attempts = new();
    public CloudPresenceSettings Profile = CloudPresenceSettings.Default;
    public CloudFriendRemark Remark = new("", 0);
    public bool FailSend, VisualData;

    public FakeAccountFriends(bool administrator = false, int sponsorTier = 0)
    {
        Peer = new(Guid.NewGuid().ToString(), "isolated_b", administrator, sponsorTier);
        Chat = new(Id, "friend", 0, Peer, 0, 0, 0, [], [], 1, CloudChatPolicy.Notice);
    }

    public AccountFriends Connect()
    {
        var connected = friends = new AccountFriends(HandleAsync);
        connected.SetSession(FriendsSession);
        lock (sync) Publish();
        return connected;
    }

    public void AddIncoming(int count, bool history = false)
    {
        var messages = Enumerable.Range(0, count).Select(_ => new CloudChatMessage(++nextMessage, Id,
            new("user", Peer.Id, Peer.Username, Peer.IsAdmin, Peer.SponsorTier), Self.Id, nextMessage, Guid.NewGuid(),
            "incoming " + nextMessage, null, history ? "history" : "pending", DateTimeOffset.UtcNow, null)).ToArray();
        Chat = Chat with
        {
            Revision = Chat.Revision + 1,
            History = history ? Chat.History.Concat(messages).ToArray() : Chat.History,
            Pending = history ? Chat.Pending : messages,
            LatestMessageId = nextMessage,
        };
    }

    // 真程序在另一个进程里，结果总是晚一点才到；同步返回会测不出界面的等待状态。
    private Task<AccountResponse> HandleAsync(AccountRequest request) => Task.Run(() =>
    {
        lock (sync)
        {
            switch (request.Operation)
            {
                case AccountProtocol.FriendsRefresh: break;
                case AccountProtocol.FriendsAccept: Requests.RemoveAll(relation => relation.Id == request.Id); break;
                case AccountProtocol.FriendsPresence: Profile = request.Presence! with { Revision = Profile.Revision + 1 }; break;
                case AccountProtocol.FriendsRemark:
                    Remark = new(request.Text!, Remark.Revision + 1);
                    lastSavedRemark = request.OperationId;
                    break;
                case AccountProtocol.ChatRead: readThrough[request.Id!] = request.Through!.Value; break;
                case AccountProtocol.ChatSend:
                    unconfirmed = new(Chat.NextSendSequence!.Value, request.OperationId!.Value,
                        request.QuickMessageId is null ? request.Text : null, request.QuickMessageId);
                    lastPrepared = request.OperationId;
                    Attempt();
                    break;
                case AccountProtocol.ChatRetry when unconfirmed is not null: Attempt(); break;
                default: return new AccountResponse { Error = AccountProtocol.ErrorUnsupported };
            }
            lastFinished = request.OperationId ?? lastFinished;
            Publish();
            return new AccountResponse { Ok = true };
        }
    });

    private void Attempt()
    {
        var message = unconfirmed!;
        Attempts.Enqueue(message);
        if (FailSend)
        {
            sendStatus = "发送结果尚未确认，请重试原消息。";
            return;
        }
        var row = new CloudChatMessage(++nextMessage, Id, new("user", Self.Id, Self.Username), Peer.Id, message.Sequence, message.OperationId,
            message.Text ?? "quick", message.QuickMessageId, "history", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        Chat = Chat with
        {
            Revision = Chat.Revision + 1,
            History = Chat.History.Append(row).TakeLast(20).ToArray(),
            NextSendSequence = message.Sequence + 1,
        };
        unconfirmed = null;
        sendStatus = "已发送";
    }

    private void Publish()
    {
        var chats = AdditionalChats.Prepend(Chat).ToArray();
        notificationBaseline ??= chats.Max(chat => chat.LatestMessageId);
        foreach (var chat in chats)
        {
            var unread = chat.History.Concat(chat.Pending).Where(message => message.RecipientId == Self.Id && message.Id > readThrough.GetValueOrDefault(chat.Id))
                .Select(message => message.Id).Distinct().Count();
            var main = chat.Id == Id;
            friends!.Receive(new FriendConversationView(chat, main ? unconfirmed : null, main ? sendStatus : "", unread > 0, main ? lastPrepared : null)
            { UnreadCount = unread });
        }
        CloudFriendRelation[] relations = VisualData ?
        [
            new("native-friend", "accepted", "", Peer, default, default, Id, true, "busy", "今晚刷坐骑", new(123, "阿卡狄亚零式登天斗技场 重量级3"), Remark),
            new("native-away", "accepted", "", new("away", "远方的旅行者"), default, default, AdditionalChats.FirstOrDefault(chat => chat.Peer.Id == "away")?.Id, true, "away", "晚点回来"),
            new("native-offline", "accepted", "", new("offline", "星光下的猫"), default, default, null),
        ] : [];
        friends!.Receive(new FriendsState
        {
            Session = FriendsSession,
            State = "ready",
            Status = "好友服务已连接。",
            Friends = new CloudFriendList(relations, VisualData ? 2 : 0, Requests.ToArray(), CloudChatPolicy.Notice, Self, Profile),
            ConversationIds = chats.Select(chat => chat.Id).ToArray(),
            InitialSyncComplete = true,
            NotificationBaseline = notificationBaseline.Value,
            Remarks = Remark.Text.Length == 0 ? new Dictionary<string, string>() : new Dictionary<string, string> { [Peer.Id] = Remark.Text },
            LastSavedRemark = lastSavedRemark,
            LastFinishedOperation = lastFinished,
        });
    }
}
