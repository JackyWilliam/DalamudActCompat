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

namespace DactAccount.Protocol;

// 狩猎情报。插件交出游戏里读到的原始内容和玩家的设置，账号程序返回要显示的列表和提醒。
// 编号都是游戏表里的行号，名称由插件按游戏语言显示。这里不能出现角色名、角色编号和玩家自己的位置。
public static class HuntKind
{
    public const string B = "b";
    public const string A = "a";
    public const string S = "s";
    public const string Ss = "ss";
    public const string SsMinion = "ssMinion";
    public const string Fate = "fate";
    public const string Engagement = "engagement";
}

public static class HuntState
{
    public const string Up = "up";
    // 只有紧急遭遇战有：报名已经截止，还没开打。
    public const string Preparing = "preparing";
    public const string Engaged = "engaged";
    public const string Ended = "ended";
}

public static class HuntArea
{
    public const string World = "world";
    public const string DataCenter = "dataCenter";
    public const string Chosen = "chosen";
}

// 要专门进去的地方。里面的目标只有人在里面才去得了。
public static class HuntIsland
{
    public const string Eureka = "eureka";
    public const string Bozja = "bozja";
    public const string OccultCrescent = "occultCrescent";
}

// 和服务器的连接情况。
public static class HuntConnection
{
    // 共享和接收都没打开。
    public const string Local = "local";
    public const string SignedOut = "signedOut";
    public const string Unsupported = "unsupported";
    public const string Connecting = "connecting";
    public const string Connected = "connected";
    public const string Retrying = "retrying";
}

// 每次都带全部内容。内容没变时只偶尔重发一次，表示游戏还在运行。
public sealed class HuntInput
{
    // 为空表示玩家关掉了这个功能。
    public HuntSettings? Settings { get; init; }

    // 为空表示不在地图里，例如正在读条。
    public HuntScene? Scene { get; init; }

    // 列表页开着时才需要返回列表。
    public bool ShowList { get; init; }

    // 玩家正在看哪个服务器的上次击杀时间，0 表示没在看。
    public int KillsWorld { get; init; }

    // 这次启动游戏后不是第一次打开，或者账号程序重新启动过。
    public bool Resumed { get; init; }

    // 账号程序回复 hunt-sheets-required 后才带。
    public HuntSheets? Sheets { get; init; }
}

public sealed record HuntSettings
{
    public bool Share { get; init; }
    public bool Receive { get; init; }
    public bool RankB { get; init; }
    public bool RankA { get; init; }
    public bool RankS { get; init; }
    public bool RankSs { get; init; }
    public bool Engagements { get; init; }
    public bool SpecialFates { get; init; }
    public bool AllFates { get; init; }
    public IReadOnlyList<int> Fates { get; init; } = [];
    // FATEs the player never wants to see, whatever is chosen above. Fates wins over it.
    public IReadOnlyList<int> HiddenFates { get; init; } = [];
    // 单独关掉的 S 级和 SS 级，NotoriousMonster 的行号。
    public IReadOnlyList<int> HiddenMarks { get; init; } = [];
    // 正好有额外奖励的普通 FATE。为空表示插件还没有这个开关，跟着 SpecialFates。
    public bool? BonusFates { get; init; }
    // HuntIsland 里的值：人在那里的地图上时，要不要显示和提醒那里的 FATE 和紧急遭遇战；人在外面一律不显示。
    // 为空表示插件还没有这些开关，照原来的规则。
    public IReadOnlyList<string>? IslandFates { get; init; }
    public IReadOnlyList<string>? IslandEngagements { get; init; }
    public string Area { get; init; } = HuntArea.DataCenter;
    public IReadOnlyList<int> Worlds { get; init; } = [];
    public IReadOnlyList<int> HiddenExpansions { get; init; } = [];
    public IReadOnlyList<int> HiddenTerritories { get; init; } = [];
    public bool Popup { get; init; }
    public bool Chat { get; init; }
    public bool Voice { get; init; }
    public bool Changes { get; init; }
    public bool InDuty { get; init; }

    // 列出哪些种类冷却差不多了的：HuntKind 里的 S、A、Fate。要打开接收才有，和上面看不看这一类无关。
    public IReadOnlyList<string> Cooldowns { get; init; } = [];
    // 刚到时间时说一声。A 级太多，只列出。
    public bool CooldownAlerts { get; init; }
}

public sealed record HuntScene
{
    // 正在运行的客户端属于哪个区服，认不出时为空。和玩家手动选的区服无关。
    public string? Region { get; init; }

    // 所在的服务器，不是角色的原服务器。
    public int World { get; init; }
    public int DataCenter { get; init; }
    public IReadOnlyList<int> DataCenterWorlds { get; init; } = [];
    public int Territory { get; init; }
    public int Instance { get; init; }

    // 每次重新载入地图后加一。
    public int Visit { get; init; }
    public bool Pvp { get; init; }
    public bool Duty { get; init; }
    public IReadOnlyList<HuntNpc> Npcs { get; init; } = [];
    public IReadOnlyList<HuntFate> Fates { get; init; } = [];
    public IReadOnlyList<HuntEvent> Events { get; init; } = [];

    // HuntView.WatchPoints 里，玩家现在靠近的是哪几个。不说玩家自己在哪。周围人太多、远处的怪可能没载入时为空。
    public IReadOnlyList<HuntPoint> Near { get; init; } = [];

    // 这次进入地图后，HuntView.WatchMessages 里的系统消息出现过哪些，按先后排列。
    public IReadOnlyList<HuntMessage> Messages { get; init; } = [];
}

// Id 是 LogMessage 表的行号。At 是 Unix 毫秒，后一条一定比前一条大。
public sealed record HuntMessage(int Id, long At);

// 地图上的一个位置，单位米。
public sealed record HuntPoint(int X, int Z);

// 坐标是对象自己的，单位米，取整。Health 是剩余血量百分比，还没读到时为空。
public sealed record HuntNpc(int Base, int? Health, bool Dead, bool InCombat, int X, int Z);

// State、Progress 和 Participants 是游戏里的原值；Start 是 Unix 秒，Duration 是秒。
public sealed record HuntFate(int Id, int State, bool Bonus, long Start, int Duration, int X, int Z, int Progress);
public sealed record HuntEvent(int Id, int State, long Start, int X, int Z, int Participants);

// 账号程序读不到游戏文件，由插件把表里的原值交给它。
public sealed class HuntSheets
{
    public IReadOnlyList<HuntMonsterRow> Monsters { get; init; } = [];
    public IReadOnlyList<HuntTerritoryRow> Territories { get; init; } = [];
    public IReadOnlyList<HuntFateRow> Fates { get; init; } = [];
    public IReadOnlyList<HuntEventRow> Events { get; init; } = [];
}

public sealed record HuntMonsterRow(int Id, int Base, int Rank);
public sealed record HuntTerritoryRow(int Id, int Expansion, int Use, bool Pvp, int Duty, IReadOnlyList<int> Monsters);
// Flags 是表里连续几个是非列，依次为第 0、1、2……位。Territory 是它出现的地图，0 表示不知道；Level 是适合的最低等级。
public sealed record HuntFateRow(int Id, int Flags, int Territory = 0, int Level = 0);
public sealed record HuntEventRow(int Id, int MaxParticipants);

public sealed class HuntView
{
    public string Connection { get; init; } = HuntConnection.Local;

    // 当前地图里要留意的 BNpcBase 编号。HuntScene.Npcs 只需要这些。
    public IReadOnlyList<int> Watch { get; init; } = [];

    // 当前地图是否需要 HuntScene.Events。
    public bool WatchEvents { get; init; }

    // 当前地图里要留意的位置，水平距离在 WatchWithin 米以内就写进 HuntScene.Near。
    public IReadOnlyList<HuntPoint> WatchPoints { get; init; } = [];
    public int WatchWithin { get; init; }

    // 要留意的系统消息。和地图无关：刚进地图那一刻的消息也不能漏。
    public IReadOnlyList<int> WatchMessages { get; init; } = [];

    // 已经排好顺序。ShowList 为 false 时为空。
    public IReadOnlyList<HuntItem>? Items { get; init; }

    // 设置里可以隐藏的地图。ShowList 为 false 时为空。
    public IReadOnlyList<int>? Territories { get; init; }

    // 设置里可以逐个勾选的 S 级、SS 级和特殊 FATE。ShowList 为 false 时为空。
    public IReadOnlyList<HuntChoice>? Choices { get; init; }

    // HuntInput.KillsWorld 为 0 时为空。
    public HuntKills? Kills { get; init; }

    // ShowList 为 false 或 HuntSettings.Cooldowns 没选时为空。
    public HuntCooldowns? Cooldowns { get; init; }

    // 最近的几条提醒，插件记住显示过的最大编号，只显示更新的。
    public IReadOnlyList<HuntAlert> Alerts { get; init; } = [];
}

// Expansion 是 ExVersion 的行号，-1 表示活动和低等级的，不归进哪个版本；Territory 为 0 表示不知道在哪张地图。
public sealed record HuntChoice(string Kind, int Target, int Expansion, int Territory);

public sealed record HuntItem
{
    public string Id { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;

    // 狩猎怪是 NotoriousMonster 的行号，FATE 是 Fate 的，紧急遭遇战是 DynamicEvent 的。
    public int Target { get; init; }

    // 整个大区共用的地图没有服务器，这时 World 为 0。
    public int World { get; init; }
    public int DataCenter { get; init; }
    public int Territory { get; init; }
    public int Instance { get; init; }
    public int X { get; init; }
    public int Z { get; init; }

    // 只知道它在这张地图上，还没有人看见在哪。这时 X 和 Z 没有意义，State 也只说明它出现了。
    public bool PositionUnknown { get; init; }
    public bool Special { get; init; }

    // 以下四个为空表示不知道，或者这一种没有。
    // 狩猎怪的剩余血量百分比，1 到 100。
    public int? Health { get; init; }

    // FATE 的完成进度百分比，0 到 100。
    public int? Progress { get; init; }

    // 紧急遭遇战的参加人数和人数上限，两个可能只知道一个。
    public int? Participants { get; init; }
    public int? MaxParticipants { get; init; }

    // Unix 秒，0 表示不知道。
    public long End { get; init; }
    public long Seen { get; init; }

    // 有几个人报过；0 表示只有自己看见。
    public int Reports { get; init; }

    // 同一张地图的另一个场次，现在去不了。
    public bool Elsewhere { get; init; }
}

// 上次击杀时间的来源。
public static class HuntKillSource
{
    // DACT 玩家自己报的。
    public const string Dact = "dact";
}

// 一个服务器里，每只怪和特殊 FATE 上次被击杀的时间。
public sealed class HuntKills
{
    public int World { get; init; }

    // 为空表示还没收到，空字符串表示服务器没有提供。
    public string? Source { get; init; }

    // 已经排好顺序。
    public IReadOnlyList<HuntKill> Items { get; init; } = [];
}

// Territory 为 0 表示来源没说是哪张地图；At 是 Unix 秒；Reports 是有几个人报过，0 表示来源没说。
public sealed record HuntKill(string Kind, int Target, int Territory, int Instance, long At, int Reports);

// 冷却差不多、可以去刷的。是按上次击杀时间算的，没有人看到它；S 级出现的条件还要玩家去凑，A 级会自己出现。
public sealed class HuntCooldowns
{
    // HuntKillSource 里的一个。为空表示还没收到，空字符串表示服务器没有提供。
    public string? Source { get; init; }

    // 每一类一共有几个，没有的不写。Items 太长时每一类只有前面的一部分。
    public IReadOnlyDictionary<string, int> Totals { get; init; } = new Dictionary<string, int>();

    // 已经排好顺序。
    public IReadOnlyList<HuntCooldown> Items { get; init; } = [];

    // 时间到了却没列出来的，每一类有几个，没有的不写：刚有人去看过，没看到。过一会儿会再列。
    public IReadOnlyDictionary<string, int> Absent { get; init; } = new Dictionary<string, int>();
}

// 冷却在 Opens 和 Closes 之间的某一刻好，过了 Closes 就一定好了。Killed 是从哪次击杀算起的，
// 0 表示从维护算起。都是 Unix 秒。FATE 总在同一个地方出现，X 和 Z 就是那里；怪不知道在哪，都是 0。
public sealed record HuntCooldown(string Kind, int Target, int World, int Territory, int Instance, long Opens, long Closes, long Killed, int X = 0, int Z = 0);

public sealed record HuntAlert
{
    public long Id { get; init; }

    // 为空表示一次来了好几条，只说数量和其中最要紧的 First。
    public HuntItem? Item { get; init; }
    public int Count { get; init; }
    public HuntItem? First { get; init; }

    // 不为空表示说的是冷却：有 Count 个可以去刷了，这是其中最要紧的一个。这时 Item 和 First 为空。
    public HuntCooldown? Cooldown { get; init; }

    // 之前提醒过，这次是状态变了。State 还是 up 时，变的是位置：之前不知道在哪，现在有人看见了。
    public bool IsChange { get; init; }
    public bool Popup { get; init; }
    public bool Chat { get; init; }
    public bool Voice { get; init; }
}
