using Lumina.Excel.Sheets;

namespace DalamudActCompat.Encounters;

// The duties 战斗记录 · 开荒进度 records and 场景方案 treats as 高难副本: savage, ultimate, extreme
// and the like. The game's own HighEndDuty mark covers only ultimates and the current tier, so an
// extreme or an older savage has to be told by where the duty finder lists it.
internal static class HighEndDuties
{
    // ContentUICategory: 讨伐歼灭战：高难度 and 大型任务：零式, one of each per expansion. A new
    // expansion adds two rows; until they are listed here only its marked duties count.
    private static readonly uint[] Categories = [12, 13, 17, 19, 20, 22, 33, 35, 39, 41, 47, 49];

    // TerritoryIntendedUse of 零式女王古殿, 异闻 and 零式异闻 dungeons, which have no category.
    private static readonly uint[] IntendedUses = [53, 57, 58];

    // 卓异的悲寂深想战: nothing in the data but its id tells it from the normal version.
    private const uint FinalVerseQuantum = 1063;

    internal static bool IsHighEnd(uint duty, bool marked, uint category, uint intendedUse)
        => marked || duty == FinalVerseQuantum || Categories.Contains(category) || IntendedUses.Contains(intendedUse);

    // By territory, because that is all a saved pull carries.
    public static HashSet<uint> Territories(IEnumerable<ContentFinderCondition> duties) => duties
        .Where(duty => duty.TerritoryType.RowId > 0 && IsHighEnd(duty.RowId, duty.HighEndDuty, duty.ContentUICategory.RowId,
            duty.TerritoryType.ValueNullable?.TerritoryIntendedUse.RowId ?? 0))
        .Select(duty => duty.TerritoryType.RowId)
        .ToHashSet();
}
