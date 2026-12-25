using System.Collections.Immutable;

namespace DalamudActCompat.Infrastructure.Cloud;

// 好友和聊天界面要显示的内容。Busy 表示用户点下的操作还没有结果。
internal sealed record FriendsChatSnapshot(
    CloudFriendsSession Session, string State, string Status, bool Busy, CloudFriendList? Friends,
    CloudFriendLookup? Lookup, ImmutableDictionary<string, FriendConversationView> Conversations)
{
    public bool InitialSyncComplete { get; init; }
    public long NotificationBaseline { get; init; }
    public ImmutableDictionary<string, string> Remarks { get; init; } = ImmutableDictionary<string, string>.Empty;
    public Guid? LastSavedRemark { get; init; }
    public string RemarkStatus { get; init; } = "";
    public string FriendDisplayName(string? id, string username)
        => FriendRemark.Display(id is null ? null : Remarks.GetValueOrDefault(id), username);
    public static FriendsChatSnapshot Empty(CloudFriendsSession session) => new(session,
        session.IsSignedIn ? "loading" : "signed-out", session.IsSignedIn ? "正在连接好友服务…" : "登录后可使用好友功能。",
        false, null, null, ImmutableDictionary<string, FriendConversationView>.Empty);
    public bool HasUnreadMessages => Conversations.Values.Any(c => c.Unread);
    public bool HasIncomingRequests => Friends?.Requests.Any(r => r.Direction == "incoming") == true;
    public bool HasUnread => HasUnreadMessages || HasIncomingRequests;
    public long LatestUnreadId => Conversations.Values.Where(c => c.Unread)
        .SelectMany(c => c.Chat.History.Concat(c.Chat.Pending)).Where(m => m.RecipientId == Friends?.User?.Id).Select(m => m.Id).DefaultIfEmpty().Max();
}
