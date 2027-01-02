using DactAccount.Protocol;

namespace DalamudActCompat.HuntIntel;

// 逐个勾选的目标和设置之间的换算：设置里存的是“关掉了哪些”，这样游戏以后新出的默认就是勾上的。
// 一个都不勾时改成关掉总开关，新出的也不会自己冒出来。
internal interface IHuntTicks
{
    bool IsOn(HuntChoice choice);
    void Set(IReadOnlyCollection<HuntChoice> choices, bool on);
}

internal sealed class HuntMarkTicks(HuntIntelSettings settings, IReadOnlyList<HuntChoice> all) : IHuntTicks
{
    public bool IsOn(HuntChoice choice) => (choice.Kind == HuntKind.Ss ? settings.RankSs : settings.RankS) && !settings.HiddenMarks.Contains(choice.Target);

    public void Set(IReadOnlyCollection<HuntChoice> choices, bool on)
    {
        var ticked = all.Where(choice => choices.Contains(choice) ? on : IsOn(choice)).ToHashSet();
        settings.RankS = Write(HuntKind.S);
        settings.RankSs = Write(HuntKind.Ss);

        bool Write(string kind)
        {
            var marks = all.Where(choice => choice.Kind == kind).ToArray();
            var any = marks.Any(ticked.Contains);
            settings.HiddenMarks.ExceptWith(marks.Select(choice => choice.Target));
            if (any) settings.HiddenMarks.UnionWith(marks.Where(choice => !ticked.Contains(choice)).Select(choice => choice.Target));
            return any;
        }
    }
}

// 岛里按组勾。和上面一样，一组都不勾就关掉整个岛。
internal sealed class HuntIslandTicks(HuntIntelSettings settings, IReadOnlyList<HuntIslandGroup> all)
{
    public bool IsOn(HuntIslandGroup group) => settings.IslandFates.Contains(group.Island) && !settings.HiddenIslandGroups.Contains(group.Id);

    // changed 都在同一个岛里。
    public void Set(IReadOnlyCollection<HuntIslandGroup> changed, bool on)
    {
        var name = changed.First().Island;
        var island = all.Where(group => group.Island == name).ToArray();
        var off = island.Where(group => changed.Contains(group) ? !on : !IsOn(group)).Select(group => group.Id).ToArray();
        var any = off.Length < island.Length;
        settings.ShowFates(name, any);
        settings.HiddenIslandGroups.ExceptWith(island.Select(group => group.Id));
        if (any) settings.HiddenIslandGroups.UnionWith(off);
        // 和上面一样，收藏的一直会显示，取消勾选就是不要了。
        if (!on) settings.FavouriteFates.ExceptWith(changed.SelectMany(group => group.Fates));
    }
}

internal sealed class HuntFateTicks(HuntIntelSettings settings, IReadOnlyList<HuntChoice> all) : IHuntTicks
{
    // 收藏的一直会显示，所以也算勾上。
    public bool IsOn(HuntChoice choice) => settings.FavouriteFates.Contains(choice.Target)
        || ((settings.SpecialFates || settings.AllFates) && !settings.HiddenFates.Contains(choice.Target));

    public void Set(IReadOnlyCollection<HuntChoice> choices, bool on)
        => Write(all.Where(choice => choices.Contains(choice) ? on : IsOn(choice)).ToHashSet());

    // “全部 FATE”也管着特殊的，开关它时已经勾好的不能跟着变。
    // 名单还没来时不知道有哪些特殊的，也就没有要保持的，动了反而会把它们全关掉。
    public void SetAllFates(bool on)
    {
        if (all.Count == 0)
        {
            settings.AllFates = on;
            return;
        }
        var ticked = all.Where(IsOn).ToHashSet();
        settings.AllFates = on;
        Write(ticked);
    }

    private void Write(HashSet<HuntChoice> ticked)
    {
        var off = all.Where(choice => !ticked.Contains(choice)).Select(choice => choice.Target).ToArray();
        settings.SpecialFates = ticked.Count > 0;
        settings.HiddenFates.ExceptWith(all.Select(choice => choice.Target));
        if (settings.SpecialFates || settings.AllFates) settings.HiddenFates.UnionWith(off);
        settings.FavouriteFates.ExceptWith(off);
    }
}
