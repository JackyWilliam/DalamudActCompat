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

using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DactAccount.Protocol;

// 普通请求每次用一条单独的管道连接：发一帧，收一帧，关闭连接就是取消。这和 DACT 已有的
// FFLogs 上传进程做法相同。唯一的例外是 watch：发一帧后一直接收 AccountUpdate。
public static class AccountProtocol
{
    public const int Version = 2;

    // 命令行对其他程序可见，所以只放这两项，其余内容在 hello 里传。hello 之后要在一分钟内
    // 建立 watch 并保持；没有 watch 时账号程序认为插件已经不在，会自己退出。
    public const string PipeArgument = "--pipe";
    public const string ParentArgument = "--parent";

    // 仅供测试：本机假服务器。只有测试版账号程序认识它，发布版会当成错误参数，直接退出。
    public const string LoopbackSiteArgument = "--loopback-site";

    // 上限只用来挡住损坏的长度前缀。请求要装得下三张 2 MB 截图的反馈。
    public const int MaximumRequestBytes = 12 * 1024 * 1024;
    public const int MaximumReplyBytes = 4 * 1024 * 1024;

    // 没有变化时也按这个间隔发空帧，插件据此判断程序是否卡死。
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);

    // 区服识别出来后再发一次 hello 即可更新；目录不能中途更换。
    public const string Hello = "hello";
    public const string Watch = "watch";
    public const string Probe = "probe";
    public const string Shutdown = "shutdown";

    public const string Register = "register";
    public const string Login = "login";
    public const string ResolveDeviceLimit = "resolve-device-limit";
    public const string CancelDeviceLimit = "cancel-device-limit";
    public const string ResetPassword = "reset-password";

    // Username 是新用户名，Password 是当前密码。
    public const string ChangeUsername = "change-username";
    public const string Logout = "logout";
    public const string RecheckBan = "recheck-ban";
    public const string CreateDiscordCode = "create-discord-code";
    public const string RefreshRecovery = "refresh-recovery";
    public const string AcknowledgeAdministrator = "acknowledge-administrator";
    public const string AcknowledgeSponsor = "acknowledge-sponsor";
    public const string CreateInvitation = "create-invitation";
    public const string UltimateClear = "ultimate-clear";

    // Id 是插件看到的 SkinAccountId，Skins 是这台电脑上有、账号上还没有的皮肤。
    public const string ReportSkins = "report-skins";
    public const string SubmitFeedback = "submit-feedback";
    public const string ListFeedback = "list-feedback";
    // Id names the feedback. The answer carries the whole list again.
    public const string WithdrawFeedback = "withdraw-feedback";

    // 狩猎情报：回复只表示收到，结果从 AccountUpdate.Hunts 返回。不需要登录。
    public const string Hunts = "hunts";

    // 打包和恢复配置由插件做，账号程序只接触打包好的文件。恢复一份备份的顺序是：
    // download-backup → 插件校验 → protect-rollback（写好加密的回滚文件）→ 插件覆盖配置 → report-status。
    public const string RefreshBackups = "refresh-backups";
    public const string Upload = "upload";
    public const string DownloadBackup = "download-backup";
    public const string OpenRollback = "open-rollback";
    public const string ProtectRollback = "protect-rollback";
    public const string ReportStatus = "report-status";

    public const string FriendsRefresh = "friends-refresh";
    public const string FriendsLookup = "friends-lookup";
    public const string FriendsRequest = "friends-request";
    public const string FriendsAccept = "friends-accept";
    public const string FriendsDecline = "friends-decline";
    public const string FriendsRemove = "friends-remove";
    public const string FriendsRemark = "friends-remark";
    public const string FriendsPresence = "friends-presence";
    public const string FriendsDuty = "friends-duty";
    public const string ChatSend = "chat-send";
    public const string ChatRetry = "chat-retry";
    public const string ChatDiscard = "chat-discard";
    public const string ChatRead = "chat-read";

    public const string ErrorProtocolVersion = "protocol-version";
    public const string ErrorHelloRequired = "hello-required";
    public const string ErrorInvalidRequest = "invalid-request";
    public const string ErrorUnreachable = "server-unreachable";

    // 另一个操作还没结束，这次什么都没做。
    public const string ErrorBusy = "busy";

    // 请求对应的登录已经退出或换了账号，这次什么都没做。
    public const string ErrorSessionChanged = "session-changed";
    public const string ErrorCanceled = "canceled";
    public const string ErrorFailed = "failed";

    // 反馈：服务器拒绝了，Message 是服务器写给用户看的说明；其他失败用 failed，Message 是技术原因。
    public const string ErrorRefused = "refused";

    // hello：插件不是官方发布的，重试没有意义。
    public const string ErrorUnofficialPlugin = "unofficial-plugin";

    // 服务器还没有这个功能。
    public const string ErrorUnsupported = "unsupported";

    // hunts：账号程序还没有游戏表的内容，带上 HuntInput.Sheets 再发一次。
    public const string ErrorHuntSheetsRequired = "hunt-sheets-required";

    public static async Task WriteAsync<T>(Stream stream, T message, JsonTypeInfo<T> type, int maximumBytes, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, type);
        if (payload.Length > maximumBytes)
        {
            throw new InvalidDataException($"Account frame is {payload.Length} bytes; maximum is {maximumBytes}.");
        }

        var frame = new byte[sizeof(int) + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, sizeof(int));
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    // 对方没发数据就关闭时返回 null。
    public static async Task<T?> ReadAsync<T>(Stream stream, JsonTypeInfo<T> type, int maximumBytes, CancellationToken cancellationToken)
        where T : class
    {
        var prefix = new byte[sizeof(int)];
        var read = await stream.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < prefix.Length) throw new EndOfStreamException("Account pipe closed inside a frame header.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length <= 0 || length > maximumBytes) throw new InvalidDataException($"Account frame length {length} is invalid.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(payload, type);
    }
}

// 用 class 而不是 record：record 自动生成的 ToString 会打印全部字段，这里有密码。
public sealed class AccountRequest
{
    public string Operation { get; init; } = string.Empty;

    // hello
    public int ProtocolVersion { get; init; }

    // 服务器后台显示的是插件版本，所以由插件传入，不能用账号程序自己的版本。
    public string? PluginVersion { get; init; }
    public string? GameRegion { get; init; }
    public string? GameVersion { get; init; }
    public string? ConfigDirectory { get; init; }
    public string? RollbackDirectory { get; init; }

    // 插件主程序的完整路径和发布时的签名（Base64）。发布版账号程序只接受官方签过名的插件。
    public string? PluginFile { get; init; }
    public string? PluginSignature { get; init; }

    // 登录、注册、重置密码、改用户名、封禁复查
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string? ActivationKey { get; init; }
    public string? RecoveryKey { get; init; }
    public string? ResetCode { get; init; }

    // 重置密码：true 用原恢复密钥，false 用机器人或管理员给的重置码。
    public bool UseRecoveryKey { get; init; }
    public bool RememberLogin { get; init; }
    public IReadOnlyList<string>? DeviceIds { get; init; }
    public bool SignOutAll { get; init; }

    // 操作对象：备份、通知、好友关系、好友申请或会话的编号，按操作而定。
    public string? Id { get; init; }

    // 消息正文、备注、要查找的用户名、受邀好友的联系方式、report-status 的提示文字，
    // 或 protect-rollback 的文件名标签（小写字母和连字符）。
    public string? Text { get; init; }
    public bool IsError { get; init; }

    // 插件看到的登录会话（AccountState.Session.Generation），好友、聊天、upload 和 protect-rollback 必须带上。
    // 界面总比账号程序慢一点，不核对就可能把给甲账号的操作做到刚切换来的乙账号上。
    public long? ExpectedSession { get; init; }

    // 上传：插件打包好的明文配置，以及它的内容指纹。ExpectedSession 要在打包之前取：打包期间
    // 如果换了账号，这份配置就不能再传。账号程序加密后就会删掉这个文件，不等上传结束。
    public string? SourcePath { get; init; }
    public string? ContentFingerprint { get; init; }
    public bool IsDefaultConfiguration { get; init; }
    public bool SkipIfUnchanged { get; init; }

    // 下载和打开回滚：解密后的配置写到这里，由插件用完删除。
    public string? DestinationPath { get; init; }

    // 会改变好友或聊天内容的操作都要带，由插件每次新生成，据此在 FriendsState 里认出结果。
    public Guid? OperationId { get; init; }

    // chat-retry：界面上看到的那条未确认消息的编号。已经换成别的消息时不会误发。
    public Guid? PendingOperation { get; init; }
    public string? QuickMessageId { get; init; }
    public long? Through { get; init; }
    public long? Revision { get; init; }
    public CloudPresenceSettings? Presence { get; init; }
    public CloudDutyActivity? Duty { get; init; }
    public uint? InstanceContentId { get; init; }
    public IReadOnlyList<string>? Skins { get; init; }
    public CloudFeedbackRequest? Feedback { get; init; }
    public HuntInput? Hunts { get; init; }
}

public sealed class AccountResponse
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public int ProtocolVersion { get; set; }
    public string? ProgramVersion { get; set; }

    // 操作结束时的账号状态。没有它，插件收到“成功”时 watch 那边可能还停在旧状态。
    public AccountState? State { get; init; }

    public long? ElapsedMilliseconds { get; init; }

    // 上传：false 表示内容没变或是默认配置，没有真的上传。
    public bool? Uploaded { get; init; }

    // protect-rollback 写好的加密文件。
    public string? RollbackPath { get; init; }
    public CloudFeedbackReceipt? FeedbackReceipt { get; init; }
    public IReadOnlyList<CloudFeedbackItem>? FeedbackItems { get; init; }
}

// watch 连接上的一帧。所有字段都为空就是心跳。
public sealed class AccountUpdate
{
    // 不为空表示这次 watch 被拒绝，目前只有还没握手一种情况。
    public string? Error { get; init; }

    public AccountState? Account { get; init; }

    // 会话先逐个发送，再发 Friends 表示这一批发完了。插件收到 Friends 才整体替换显示内容，
    // 否则“历史已加载完”可能早于历史本身到达，旧消息会被当成新消息弹出来。
    public FriendConversationView? Conversation { get; init; }
    public FriendsState? Friends { get; init; }

    // 有变化时发送完整内容。插件用过 hunts 之后才会有。
    public HuntView? Hunts { get; init; }
}

public sealed class AccountState
{
    // 只增不减，程序重启后也比之前的大。watch 和各请求的回复会乱序到达，插件只采用编号更大的。
    public long Revision { get; init; }
    public required CloudClientSnapshot Account { get; init; }
    public CloudFriendsSession Session { get; init; }
    public CloudBanNotice? ActiveBan { get; init; }

    // 本次启动以来每确认一次解封加一，程序重启后从 0 重新开始。服务器可能报告本机从没见过的封禁已解除，此时 LiftedBan 为空。
    public int BanLiftCount { get; init; }
    public CloudBanNotice? LiftedBan { get; init; }

    // 哪些用户名在本机存有恢复密钥，重置密码页据此决定要不要求填写。
    public IReadOnlyList<string> RecoveryKeyAccounts { get; init; } = [];

    // 用户允许向好友显示副本时才为 true；为 false 时插件不要读取和发送副本。
    // SharedDuty 是账号程序手上的值，和游戏里不一致就重发，不需要记“发过没有”。
    public bool DutySharing { get; init; }
    public CloudDutyActivity? SharedDuty { get; init; }
}

public sealed class FriendsState
{
    public CloudFriendsSession Session { get; init; }
    public string State { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public bool Busy { get; init; }
    public CloudFriendList? Friends { get; init; }
    public CloudFriendLookup? Lookup { get; init; }

    // 现存的全部会话；不在其中的，插件应当移除。
    public IReadOnlyList<string> ConversationIds { get; init; } = [];
    public bool InitialSyncComplete { get; init; }
    public long NotificationBaseline { get; init; }
    public IReadOnlyDictionary<string, string> Remarks { get; init; } = new Dictionary<string, string>();
    public Guid? LastSavedRemark { get; init; }

    // 最近做完的一次好友或聊天操作（AccountRequest.OperationId），不论成败。请求的回复只表示
    // 已经开始做；看到自己的编号出现在这里才算有结果，成败再看其他内容。不要用 Busy 判断：
    // 很快做完的操作不会让 Busy 出现变化。
    public Guid? LastFinishedOperation { get; init; }
    public string RemarkStatus { get; init; } = string.Empty;
}

// NativeAOT 不能在运行时反射类型，读写代码要在编译时生成。
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(AccountRequest))]
[JsonSerializable(typeof(AccountResponse))]
[JsonSerializable(typeof(AccountUpdate))]
public sealed partial class AccountProtocolJson : JsonSerializerContext;
