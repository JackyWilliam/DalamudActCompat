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
