namespace DalamudActCompat.Fflogs;

/// <summary>
/// FFLogs ranks a run at the duty's own level. With an unrestricted party in an older duty
/// everybody is far above it and past the top of the ranking, so every estimate came out as 100.
/// Such a run gets no estimate.
/// </summary>
internal static class RankedRunPolicy
{
    // A level that is not known yet, right after a zone change, hides nothing.
    public static bool IsRanked(int playerLevel, int dutyLevel)
        => playerLevel <= 0 || dutyLevel <= 0 || playerLevel <= dutyLevel;
}
