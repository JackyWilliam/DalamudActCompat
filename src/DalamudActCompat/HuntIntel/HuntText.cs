using System.Numerics;
using DactAccount.Protocol;
using DalamudActCompat.UI;

namespace DalamudActCompat.HuntIntel;

// 列表、提醒和语音共用的说法。
internal sealed class HuntText(UiText text, IHuntNames names)
{
    public string? Name(HuntItem item) => names.Target(item.Kind, item.Target);

    public string Kind(HuntItem item) => item.Kind switch
    {
        HuntKind.B => text.Get("B 级", "Rank B"),
        HuntKind.A => text.Get("A 级", "Rank A"),
        HuntKind.S => text.Get("S 级", "Rank S"),
        HuntKind.Ss => text.Get("SS 级", "Rank SS"),
        HuntKind.SsMinion => text.Get("SS 先兆", "SS minions"),
        HuntKind.Engagement => text.Get("紧急遭遇战", "Critical engagement"),
        _ => item.Special ? text.Get("特殊 FATE", "Special FATE") : "FATE",
    };

    // 按玩家现在去得多的先后排。
    public static readonly string[] Islands = [HuntIsland.OccultCrescent, HuntIsland.Bozja, HuntIsland.Eureka];

    public string Island(string island) => island switch
    {
        HuntIsland.OccultCrescent => text.Get("新月岛", "Occult Crescent"),
        HuntIsland.Bozja => text.Get("博兹雅", "Bozja"),
        _ => text.Get("优雷卡", "Eureka"),
    };

    private static readonly string[] Layers = ["一层", "二层", "三层", "四层", "五层"];

    // 岛里的一组 FATE。分层的前面会写是哪张地图。
    public string Group(HuntIslandGroup group) => group.Kind switch
    {
        HuntIslandGroupKind.Layer => text.Format($"{(group.Layer <= Layers.Length ? Layers[group.Layer - 1] : $"第 {group.Layer} 层")}", $"Zone {group.Layer}"),
        HuntIslandGroupKind.Treasure => group.Island == HuntIsland.OccultCrescent ? text.Get("魔法罐", "Pot FATEs") : text.Get("幸福兔", "Bunny FATEs"),
        _ => text.Get("其他 FATE", "Other FATEs"),
    };

    // 两个地方的名字不一样，玩家都叫兔子。别的组看名字就懂，是空的。
    public string? Explain(HuntIslandGroup group) => group.Kind == HuntIslandGroupKind.Treasure
        ? text.Get("就是大家说的打兔子，打完会带你找宝箱。", "Afterwards you are led to a hidden treasure coffer.")
        : null;

    // 在看哪些，一个都没选时是空的。
    public string Watching(HuntIntelSettings settings)
    {
        List<string> chosen = [];
        if (settings.RankS) chosen.Add(text.Get("S 级", "Rank S"));
        if (settings.RankSs) chosen.Add(text.Get("SS 级", "Rank SS"));
        if (settings.RankA) chosen.Add(text.Get("A 级", "Rank A"));
        if (settings.RankB) chosen.Add(text.Get("B 级", "Rank B"));
        if (settings.AllFates) chosen.Add(text.Get("全部 FATE", "All FATEs"));
        else
        {
            if (settings.SpecialFates) chosen.Add(text.Get("特殊 FATE", "Special FATEs"));
            if (settings.BonusFates) chosen.Add(text.Get("有额外奖励的普通 FATE", "Other FATEs with a bonus"));
            if (settings.FavouriteFates.Count > 0) chosen.Add(text.Get("收藏的 FATE", "Favourite FATEs"));
        }
        // 不写上“在里面时”，人在外面的玩家会以为坏了。
        var islands = string.Join(text.Get("、", ", "), Islands.Where(island => settings.IslandFates.Contains(island) || settings.IslandEngagements.Contains(island)).Select(Island));
        if (islands.Length > 0) chosen.Add(text.Format($"{islands}（在里面时）", $"{islands} (while inside)"));
        return string.Join(" / ", chosen);
    }

    public string State(HuntItem item) => item.State switch
    {
        HuntState.Ended => text.Get("已结束", "Over"),
        HuntState.Preparing => text.Get("准备中", "Preparing"),
        HuntState.Engaged => item.Kind == HuntKind.Engagement ? text.Get("战斗中", "In battle") : text.Get("进行中", "Under way"),
        // 还没开始时，三种目标的说法不一样。
        _ => item.Kind switch
        {
            HuntKind.Fate => text.Get("未开始", "Not started"),
            HuntKind.Engagement => text.Get("报名中", "Recruiting"),
            // 是从系统消息知道的，有没有人在打并不清楚。
            _ => item.PositionUnknown ? text.Get("已出现", "Appeared") : text.Get("未开打", "Not pulled"),
        },
    };

    // 状态，后面跟着还赶不赶得上要看的数字。没读到的数字不写，免得被当成 0；
    // 去不了的场次写了也没用。
    public string Status(HuntItem item)
    {
        var state = State(item);
        if (item.State == HuntState.Ended || item.Elsewhere) return state;
        if (item.Kind == HuntKind.Fate) return item is { State: HuntState.Engaged, Progress: { } done } ? $"{state} {done}%" : state;
        var figure = item.Kind == HuntKind.Engagement ? Players(item)
            : item is { State: HuntState.Engaged, Health: { } health } ? text.Format($"血量 {health}%", $"HP {health}%") : null;
        return figure is null ? state : state + " · " + figure;
    }

    private string? Players(HuntItem item) => (item.Participants, item.MaxParticipants) switch
    {
        ({ } joined, { } most) => text.Format($"{joined}/{most} 人", $"{joined}/{most} players"),
        ({ } joined, null) => text.Format($"{joined} 人", $"{joined} players"),
        (null, { } most) => text.Format($"上限 {most} 人", $"Up to {most} players"),
        _ => null,
    };

    // 冷却差不多的还没有人看到，借用情报的样子来写名字和地点、打开地图。
    // 怪可能在那张地图的任何地方，FATE 总在同一个地方。
    public static HuntItem AsItem(HuntCooldown ready) => new()
    {
        Kind = ready.Kind, Special = ready.Kind == HuntKind.Fate, Target = ready.Target, World = ready.World, Territory = ready.Territory, Instance = ready.Instance,
        State = HuntState.Up, X = ready.X, Z = ready.Z, PositionUnknown = ready.Kind != HuntKind.Fate,
    };

    // 过了最晚的时间就一定好了。在那之前只能说可能，游戏不告诉别人是哪一刻。
    // A 级到时间就自己出现，不用等谁去凑条件。
    public string Status(HuntCooldown ready, long now) => (ready.Kind == HuntKind.A, ready.Closes - now) switch
    {
        (true, <= 0) => text.Get("应该出现了", "Should be up"),
        (true, var left) => text.Format($"可能出现了，最晚还要 {Duration(left)}", $"May be up, {Duration(left)} at most"),
        (_, <= 0) => text.Get("冷却好了", "Ready to spawn"),
        (_, var left) => text.Format($"可能好了，最晚还要 {Duration(left)}", $"Maybe ready, {Duration(left)} at most"),
    };

    // 有几个人看到。越多越可靠；还没有别人看到时，说的是玩家自己。
    public string Seen(HuntItem item) => item.Reports switch
    {
        0 => text.Get("你看到的", "Seen by you"),
        1 => text.Get("仅 1 人看到", "Only 1 has seen it"),
        _ => text.Format($"{item.Reports} 人看到", $"{item.Reports} have seen it"),
    };

    // 多半是几个小时，精确到分钟没有意义；最后一小时才写分钟。
    public string Duration(long seconds) => seconds switch
    {
        < 3600 => text.Format($"{Math.Max(1, (seconds + 59) / 60)} 分钟", $"{Math.Max(1, (seconds + 59) / 60)} min"),
        < 48 * 3600 => text.Format($"{seconds / 3600} 小时", $"{seconds / 3600} h"),
        _ => text.Format($"{seconds / 86400} 天 {seconds % 86400 / 3600} 小时", $"{seconds / 86400} d {seconds % 86400 / 3600} h"),
    };

    public string World(int id) => names.World(id);
    public string Map(HuntItem item) => names.Territory(item.Territory);

    // 精确到秒，按游戏服务器的时间算：玩家电脑的钟可能不准。没有结束时间，或者已经到了，就不写。
    public string? TimeLeft(HuntItem item, long serverTime)
        => item.State != HuntState.Ended && item.End - serverTime is > 0 and var left ? text.Format($"剩 {left / 60}:{left % 60:00}", $"{left / 60}:{left % 60:00} left") : null;

    public string Place(HuntItem item)
    {
        var place = names.Territory(item.Territory);
        if (item.Instance > 0) place = text.Format($"{place} 副本区 {item.Instance}", $"{place} instance {item.Instance}");
        return item.World > 0 ? names.World(item.World) + " · " + place : place;
    }

    public Vector2 Coordinates(HuntItem item) => names.Coordinates(item.Territory, item.X, item.Z);

    public string CoordinateLabel(HuntItem item)
    {
        var at = Coordinates(item);
        return FormattableString.Invariant($"({at.X:0.0}, {at.Y:0.0})");
    }

    // 地点和坐标写在一起。系统消息只说在哪张地图。
    public string Where(HuntItem item) => item.PositionUnknown ? Place(item) + " · " + text.Get("位置未知", "exact spot unknown") : Place(item) + " " + CoordinateLabel(item);

    // 返回 null 表示游戏里没有这个东西，不提醒。
    public string? Title(HuntAlert alert)
    {
        if (alert.Cooldown is { } ready)
        {
            var item = AsItem(ready);
            if (Name(item) is not { } mark) return null;
            return alert.Count > 1 ? text.Format($"{alert.Count} 个目标可以去刷了", $"{alert.Count} targets are ready to spawn")
                : text.Format($"{Kind(item)} {mark} 可以去刷了", $"{Kind(item)} {mark} is ready to spawn");
        }
        if (alert.Item is not { } seen) return text.Format($"有 {alert.Count} 条新情报", $"{alert.Count} new reports");
        if (Name(seen) is not { } name) return null;
        if (!alert.IsChange) return Kind(seen) + " " + name;
        return seen.State switch
        {
            HuntState.Ended => text.Format($"{name} 已被讨伐", $"{name} was slain"),
            HuntState.Up => text.Format($"找到 {name} 了", $"{name} was found"),
            _ => text.Format($"{name} 开打了", $"{name} is under attack"),
        };
    }

    public string? Detail(HuntAlert alert) => alert switch
    {
        { Item: { } item } => CountsSeen(alert) ? Where(item) + " · " + Seen(item) : Where(item),
        { Cooldown: { } ready, Count: 1 } => Place(AsItem(ready)),
        { Cooldown: { } ready } => text.Format($"其中有 {Name(AsItem(ready))}，{Place(AsItem(ready))}", $"Among them {Name(AsItem(ready))}, {Place(AsItem(ready))}"),
        _ => null,
    };

    // 自己看到的不用数；开打和被讨伐说的是后来的事，那时已经知道它是真的。
    private static bool CountsSeen(HuntAlert alert) => alert is { IsChange: false, Item.Reports: > 0 };

    // 聊天栏里的一句。有坐标的后面会跟着地图链接；没有的，地点要写在文字里。
    public string? Line(HuntAlert alert) => Title(alert) is not { } title ? null
        : alert is { Cooldown: null, Item: not { PositionUnknown: true } } ? CountsSeen(alert) ? text.Format($"{title}（{Seen(alert.Item!)}）", $"{title} ({Seen(alert.Item!)})") : title : text.Format($"{title}：{Detail(alert)}", $"{title}: {Detail(alert)}");

    // 语音单独组句，不照搬屏幕上的写法：“·”和括号念不出来，标点决定在哪里停顿。
    // 每一段都能单独成立，翻译时不用管前后语序。now 是 Unix 秒。
    public string? Speech(HuntAlert alert, long? now = null)
    {
        if (alert.Cooldown is { } ready)
        {
            if (Spoken(AsItem(ready)) is not { } mark) return null;
            return alert.Count > 1
                ? Sentence(text.Format($"有 {alert.Count} 个目标可以去刷了", $"{alert.Count} targets are ready to spawn"),
                    text.Format($"其中有{mark}", $"among them {mark}"), SpokenPlace(AsItem(ready)))
                : Sentence(text.Format($"{mark}可以去刷了", $"{mark} is ready to spawn"), SpokenPlace(AsItem(ready)));
        }
        if (alert.Item is not { } item)
        {
            return Sentence(text.Format($"有 {alert.Count} 条新情报", $"{alert.Count} new reports"),
                alert.First is { } first && Spoken(first) is { } name ? text.Format($"最要紧的是{name}", $"above all {name}") : null,
                alert.First is { } where && Name(where) is not null ? SpokenPlace(where) : null);
        }
        if (Spoken(item) is not { } target) return null;
        // 已经提醒过一次，坐标不用再念；上次还不知道在哪的除外。
        if (alert.IsChange)
        {
            return item.State switch
            {
                HuntState.Ended => Sentence(SpokenPlace(item), text.Format($"{target}已经被讨伐了", $"{target} has been slain")),
                HuntState.Up => Sentence(text.Format($"找到{target}了", $"{target} has been found"), SpokenPlace(item), SpokenSpot(item)),
                _ => Sentence(SpokenPlace(item), text.Format($"{target}开打了", $"{target} is under attack"), SpokenHealth(item)),
            };
        }
        return Sentence([
            IsMark(item) ? text.Format($"{target}出现了", $"{target} has appeared") : target,
            SpokenPlace(item),
            SpokenSpot(item),
            .. SpokenState(item, now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            // 只有一个人看到时不说，听起来像是催人别去。
            item.Reports > 1 ? text.Format($"已经有 {item.Reports} 人看到", $"seen by {item.Reports} players") : null,
        ]);
    }

    private string Sentence(params ReadOnlySpan<string?> parts)
    {
        var said = new List<string>();
        foreach (var part in parts) if (part is not null) said.Add(part);
        return string.Join(text.Get("，", ", "), said) + text.Get("。", ".");
    }

    private static bool IsMark(HuntItem item) => item.Kind is not (HuntKind.Fate or HuntKind.Engagement);

    // FATE 和遭遇战的名字本身像一句话，和类别之间要停一下。名字里的破折号有的语音会念出来。
    private string? Spoken(HuntItem item) => Name(item)?.Replace("——", "，").Replace("…", "") is not { } name ? null
        : IsMark(item) ? text.Format($"{Kind(item)}{name}", $"{Kind(item)} {name}") : text.Format($"{Kind(item)}：{name}", $"{Kind(item)}: {name}");

    private string SpokenPlace(HuntItem item)
    {
        var map = names.Territory(item.Territory);
        // 玩家平时说几线，“副本区”是界面上的写法。
        if (item.Instance > 0) map = text.Format($"{map} {item.Instance} 线", $"{map} instance {item.Instance}");
        return item.World > 0 ? text.Format($"在{names.World(item.World)}服务器的{map}", $"on {names.World(item.World)} in {map}") : text.Format($"在{map}", $"in {map}");
    }

    private string SpokenSpot(HuntItem item)
    {
        if (item.PositionUnknown) return text.Get("具体位置还没人看见", "nobody has seen the exact spot yet");
        var at = Coordinates(item);
        return text.Format($"坐标 {at.X:0}，{at.Y:0}", $"at {at.X:0}, {at.Y:0}");
    }

    private string? SpokenHealth(HuntItem item) => item.Health is { } health ? text.Format($"还剩 {health}% 的血", $"{health}% health left") : null;

    // 没读到的数字不念。
    private IEnumerable<string?> SpokenState(HuntItem item, long now)
    {
        if (IsMark(item))
        {
            if (item.PositionUnknown) return [];
            if (item.State != HuntState.Engaged) return [text.Get("还没开打", "not pulled yet")];
            return [text.Get("已经开打", "already under attack"), SpokenHealth(item)];
        }
        if (item.Kind == HuntKind.Engagement)
        {
            return item.State switch
            {
                HuntState.Preparing => [text.Get("报名已经截止，马上开打", "registration has closed and it is about to start")],
                HuntState.Engaged => [text.Get("已经开打", "already under attack")],
                _ => [text.Get("正在报名", "registration is open"), item.Participants is > 0 and var joined ? text.Format($"已有 {joined} 人", $"{joined} players so far") : null],
            };
        }
        if (item.State != HuntState.Engaged) return [text.Get("还没开始", "not started yet")];
        var minutes = (item.End - now + 59) / 60;
        return [item.Progress is { } done ? text.Format($"进度 {done}%", $"{done}% done") : null,
            item.End > now ? text.Format($"还剩 {minutes} 分钟", $"{minutes} minutes left") : null];
    }
}
