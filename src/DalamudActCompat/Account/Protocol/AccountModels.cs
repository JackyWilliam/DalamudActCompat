// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Raynor
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this
// file, to deal in it without restriction, including without limitation the rights to use,
// copy, modify, merge, publish, distribute, sublicense, and/or sell copies of it, and to
// permit persons to whom it is furnished to do so, subject to the following conditions:
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of this file. THIS FILE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY
// KIND, EXPRESS OR IMPLIED. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
// ANY CLAIM, DAMAGES OR OTHER LIABILITY ARISING FROM THE USE OF THIS FILE.

using System.Text.Json.Serialization;

namespace DactAccount.Protocol;

// 账号程序交给界面显示的内容。类型名和字段沿用插件原来的写法，界面代码只需换引用。
// 这里不能出现登录令牌、服务器地址和加密格式。
public sealed record CloudApiUser(string Id, string Username, bool IsAdmin = false, int SponsorTier = 0);

public sealed record CloudBackupVersion(
    string Id,
    DateTimeOffset CreatedAt,
    long SizeBytes,
    string Sha256,
    string? ContentId = null,
    // Game region the version was uploaded from; null for versions stored before the server recorded it.
    string? GameRegion = null);

public sealed record CloudInvitation(
    string Id,
    string CodeHint,
    string Name,
    string? InviteeContact,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? UsedAt);

public sealed record CloudInvitationSummary(
    int Quota,
    int Used,
    int Remaining,
    IReadOnlyList<CloudInvitation> Invitations,
    bool IsAdmin = false,
    string? AdminGrantId = null,
    bool AdminNoticePending = false,
    int? QuotaUsed = null,
    CloudSponsorStatus? Sponsor = null)
{
    [JsonIgnore] public CloudAdministratorStatus Administrator => new(IsAdmin, AdminGrantId, AdminNoticePending);
    [JsonIgnore] public bool CanGenerate => IsAdmin || Remaining > 0;
}

public sealed record CloudAdministratorStatus(
    bool IsAdmin = false,
    string? AdminGrantId = null,
    bool AdminNoticePending = false);

public sealed record CloudSponsorStatus(int Tier = 0, string? SponsorGrantId = null, bool SponsorNoticePending = false);

public sealed record CloudRecoveryStatus(bool Available = false, bool Protected = false, bool DiscordBound = false,
    int BindingLimit = 3, int BoundAccounts = 0, bool DiscordAvailable = false);

public sealed record CloudDiscordLinkCode(string Code, DateTimeOffset ExpiresAt);

// A device the account is signed in on, as the device-limit prompt shows it. Id is an opaque
// handle the server derives from its device record; Name is that PC's computer name (null
// for devices signed in by builds that did not report one).
public sealed record CloudSignedInDevice(string Id, string? Name, DateTimeOffset SignedInAt, DateTimeOffset? FirstSeenAt);

public sealed record CloudDeviceLimit(int Limit, IReadOnlyList<CloudSignedInDevice> Devices);

public sealed record CloudBanNotice(
    string Code,
    string BanType,
    DateTimeOffset BannedAt,
    DateTimeOffset? BanExpiresAt,
    string? BanReason);

// 恢复预览由插件自己生成（要和本机配置比较），所以不在这里。
public sealed record CloudClientSnapshot(
    bool IsSignedIn,
    bool IsBusy,
    string? Username,
    DateTimeOffset? SessionExpiresAt,
    IReadOnlyList<CloudBackupVersion> Backups,
    string StatusMessage,
    bool StatusIsError,
    string? RecoveryKeyToSave,
    string? LastRollbackPath,
    CloudInvitationSummary? Invitations = null,
    string? InvitationKeyToShare = null,
    CloudBanNotice? ActiveBan = null,
    bool HasSavedRecoveryKey = false,
    CloudAdministratorStatus? Administrator = null,
    CloudSponsorStatus? Sponsor = null,
    CloudRecoveryStatus? Recovery = null,
    CloudDiscordLinkCode? DiscordLinkCode = null,
    string? RecoveryStatusError = null,
    string? SkinAccountId = null,
    bool UltimateSkinsUnlocked = false,
    bool UltimateSkinsConfirmed = false,
    bool UltimateSkinSyncPending = false,
    string? SkinSyncError = null,
    // Set when sign-in was refused because the account is on its device limit; the login
    // page then asks which devices to sign out.
    CloudDeviceLimit? DeviceLimit = null,
    // 账号 ID：从 1 开始的数字，按注册先后分配，永远不变。旧服务器不返回，为空时界面不显示 ID 和改名。
    string? AccountNumber = null,
    // 下次可以改用户名的时间；为空表示现在就能改。
    DateTimeOffset? UsernameChangeAvailableAt = null,
    // 账号得到过的皮肤，不含绝境战和赞助的。为空表示还没查到，或者服务器还没有这个功能。
    IReadOnlyList<string>? OwnedSkins = null)
{
    // A remembered login proves identity, not Discord ownership. Only a status
    // returned for this session may release the runtime and its functional UI.
    [JsonIgnore] public bool CanUseDact => IsSignedIn && ActiveBan is null && Recovery?.DiscordBound == true;

    public static CloudClientSnapshot SignedOut(string message = "请登录或注册账号。")
        => new(
            false,
            false,
            null,
            null,
            Array.Empty<CloudBackupVersion>(),
            message,
            false,
            null,
            null);
}

// 反馈: the header's feedback dialog sends these; replies arrive as the 官方通知 conversation.
public static class CloudFeedbackKind
{
    public const string Bug = "bug";
    public const string Idea = "idea";
    public const string Other = "other";
}

public sealed record CloudFeedbackImage(string Name, string ContentType, string Data);

public sealed record CloudFeedbackRequest(
    string Kind,
    string Text,
    string? Diagnostics,
    string? Conversation,
    IReadOnlyList<CloudFeedbackImage> Images);

public sealed record CloudFeedbackReceipt(string Id, string Status, DateTimeOffset CreatedAt);

// status: open (已收到), replied (已回复) or closed (已关闭). WithdrawnAt is set when the player took it
// back themselves; the status is then closed.
public sealed record CloudFeedbackItem(string Id, string Kind, string Text, string Status, DateTimeOffset CreatedAt, DateTimeOffset? RepliedAt,
    DateTimeOffset? WithdrawnAt = null);

// Generation changes on every sign-in, sign-out and account switch. It is not a credential.
public readonly record struct CloudFriendsSession(long Generation, bool IsSignedIn, string? Username);

public static class CloudChatPolicy
{
    public const string Notice = "请勿利用本功能从事洗钱、刷单、诈骗等违规违法活动。涉嫌违规的消息将由管理员核查处理。";
    public const string InviteNext = "invite_next";
    public const string WhenFinished = "when_finished";
}

public sealed record CloudFriendRelation(
    string Id, string State, string Direction, CloudApiUser User,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? ConversationId,
    bool Online = false, string Status = "offline", string StatusText = "", CloudDutyActivity? Duty = null, CloudFriendRemark? Remark = null);

public sealed record CloudFriendRemark(string Text, long Revision);

public sealed record CloudFriendList(
    IReadOnlyList<CloudFriendRelation> Friends, int OnlineCount,
    IReadOnlyList<CloudFriendRelation> Requests, string PolicyNotice, CloudApiUser? User = null, CloudPresenceSettings? PresenceSettings = null);

public sealed record CloudPresenceSettings(string Status, string Text, bool ShareDuty, long Revision)
{
    public static CloudPresenceSettings Default { get; } = new("online", "", false, 0);
}

public sealed record CloudDutyActivity(uint Id, string Name);

public sealed record CloudFriendLookup(CloudApiUser? User, string Relationship);

public sealed record CloudChatSender(string Kind, string? UserId, string Name, bool IsAdmin = false, int SponsorTier = 0)
{
    // Only the authenticated server assigns this discriminator; names are not identity.
    [JsonIgnore] public bool IsOfficial => Kind == "official";
}

public sealed record CloudChatMessage(
    long Id, string ConversationId, CloudChatSender Sender, string RecipientId,
    long ClientSequence, Guid OperationId, string Text, string? QuickMessageId,
    string State, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);

public sealed record CloudChatConversation(
    string Id, string Kind, long Revision, CloudApiUser Peer,
    int HistoryCount, int PendingCount, long LatestMessageId,
    IReadOnlyList<CloudChatMessage> History, IReadOnlyList<CloudChatMessage> Pending,
    long? NextSendSequence, string PolicyNotice, IReadOnlyList<long>? RetiredIds = null, long? ReadThrough = null);

// Keep this immutable object for retries after an unknown network outcome. Never
// allocate a new sequence/operation automatically: the original may have committed.
public sealed record CloudChatSendRequest(
    long Sequence, Guid OperationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuickMessageId = null);

public sealed record FriendConversationView(CloudChatConversation Chat, CloudChatSendRequest? PendingSend, string SendStatus, bool Unread,
    Guid? LastPreparedOperation = null)
{
    public int UnreadCount { get; init; }
}
