using DactAccount.Protocol;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;
using Dalamud.Bindings.ImGui;

namespace DalamudActCompat.UI;

// Which hunt marks and FATEs to show, picked one by one: two trees side by side, split by expansion.
// What there is to pick comes with the list, so it follows the game without a list kept here.
internal sealed class HuntTargetTrees(HuntIntelFeature hunts, UiText text, bool startsOpen)
{
    private const int OtherExpansion = -1;
    private readonly CheckTree<HuntChoice> marks = new();
    private readonly CheckTree<HuntChoice> fates = new();
    private (IReadOnlyList<HuntChoice>? From, string Language) built;
    private CheckNode<HuntChoice>? markRoot;
    private CheckNode<HuntChoice>? fateRoot;

    private HuntIntelSettings Settings => hunts.Settings;

    public bool Draw()
    {
        Build();
        var changed = false;
        if (!DactUi.BeginGrid("hunts-trees")) return false;
        using (DactUi.Gap(3))
        {
            changed |= markRoot is null
                ? One(text.Get("S 级", "Rank S"), Settings.RankS, value => Settings.RankS = value) | One(text.Get("SS 级", "Rank SS"), Settings.RankSs, value => Settings.RankSs = value, beside: true)
                : Tree(marks, markRoot, new HuntMarkTicks(Settings, markRoot.Values));
            changed |= One(text.Get("A 级", "Rank A"), Settings.RankA, value => Settings.RankA = value);
            changed |= One(text.Get("B 级", "Rank B"), Settings.RankB, value => Settings.RankB = value);
        }
        DactUi.NextColumn();
        using (DactUi.Gap(3))
        {
            var ticks = new HuntFateTicks(Settings, fateRoot?.Values ?? []);
            changed |= fateRoot is null
                ? One(text.Get("特殊 FATE", "Special FATEs"), Settings.SpecialFates, value => Settings.SpecialFates = value)
                : Tree(fates, fateRoot, ticks);
            changed |= One(text.Get("有额外奖励的普通 FATE", "Other FATEs with a bonus"), Settings.BonusFates, value => Settings.BonusFates = value);
            changed |= One(text.Get("其他普通 FATE", "All other FATEs"), Settings.AllFates, ticks.SetAllFates);
        }
        DactUi.EndGrid();
        return changed;
    }

    private bool Tree(CheckTree<HuntChoice> tree, CheckNode<HuntChoice> root, IHuntTicks ticks) => tree.Draw(root, ticks.IsOn, ticks.Set, startsOpen);

    // In line with the boxes of the tree above it. Until there is a tree, ranks S and SS share the line
    // its first box will take: nothing below may move once the list arrives.
    private static bool One(string label, bool value, Action<bool> set, bool beside = false)
    {
        if (beside) ImGui.SameLine(0, 16 * DactUi.S);
        else ImGui.Indent(20 * DactUi.S);
        var changed = DactUi.Checkbox(label + "##hunts-one", ref value);
        if (!beside) ImGui.Unindent(20 * DactUi.S);
        if (changed) set(value);
        return changed;
    }

    private void Build()
    {
        var choices = hunts.Choices;
        if (ReferenceEquals(built.From, choices) && built.Language == text.Language) return;
        built = (choices, text.Language);
        markRoot = Root("marks", text.Get("S 级和 SS 级", "Ranks S and SS"), choices?.Where(choice => choice.Kind is HuntKind.S or HuntKind.Ss));
        fateRoot = Root("fates", text.Get("特殊 FATE", "Special FATEs"), choices?.Where(choice => choice.Kind == HuntKind.Fate));
    }

    private CheckNode<HuntChoice>? Root(string id, string name, IEnumerable<HuntChoice>? choices)
    {
        // A target this version of the game has no name for cannot be offered.
        var known = choices?.Where(choice => hunts.Names.Target(choice.Kind, choice.Target) is not null).ToArray() ?? [];
        if (known.Length == 0) return null;
        return new(id, name, string.Empty, known, known.GroupBy(choice => choice.Expansion)
            .OrderBy(group => group.Key == OtherExpansion).ThenBy(group => group.Key).Select(group => Expansion(id, group)).ToArray());
    }

    private CheckNode<HuntChoice> Expansion(string parent, IGrouping<int, HuntChoice> choices)
    {
        var id = $"{parent}-{choices.Key}";
        // Expansions count from 0 in the game's table, and the first one is 2.0.
        var name = choices.Key == OtherExpansion ? text.Get("其他（活动、低等级）", "Other (events, low level)") : $"{choices.Key + 2}.0 {hunts.Names.Expansion(choices.Key)}";
        // Targets that share a name are one entry: the player means all of them.
        return new(id, name, string.Empty, choices.ToArray(), choices.OrderBy(choice => choice.Kind == HuntKind.Ss)
            .GroupBy(choice => hunts.Names.Target(choice.Kind, choice.Target)!)
            .Select(same => new CheckNode<HuntChoice>($"{id}-{same.Key}", same.Key, Place(same), same.ToArray(), [])).ToArray());
    }

    private string Place(IEnumerable<HuntChoice> choices)
    {
        if (choices.First().Kind == HuntKind.Ss) return text.Get("SS 级", "Rank SS");
        var maps = choices.Select(choice => choice.Territory).Where(map => map > 0).Distinct().ToArray();
        return maps.Length switch
        {
            0 => string.Empty,
            1 => hunts.Names.Territory(maps[0]),
            _ => text.Format($"{maps.Length} 张地图", $"{maps.Length} maps"),
        };
    }
}
