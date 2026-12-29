using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.Fflogs;

/// <summary>
/// Reports whether the current run is one FFLogs ranks (see RankedRunPolicy), each time that
/// changes. It reads the game, so it runs on the game's own thread; the estimate itself is worked
/// out on other threads and must not touch the game.
/// </summary>
internal sealed class DutyLevelWatcher : IDisposable
{
    private readonly IFramework framework;
    private readonly IPlayerState player;
    private readonly IDataManager data;
    private readonly Action<bool> report;
    private uint dutyId;
    private int dutyLevel;
    private bool? reported;

    public DutyLevelWatcher(IFramework framework, IPlayerState player, IDataManager data, Action<bool> report)
    {
        this.framework = framework;
        this.player = player;
        this.data = data;
        this.report = report;
        framework.Update += OnFrameworkUpdate;
    }

    public void Dispose() => framework.Update -= OnFrameworkUpdate;

    private unsafe void OnFrameworkUpdate(IFramework _)
    {
        // Between areas the character is not there to ask; what was said last stands until then.
        if (!player.IsLoaded) return;
        var game = GameMain.Instance();
        var currentDuty = game == null ? 0u : game->CurrentContentFinderConditionId;
        if (currentDuty != dutyId)
        {
            // Looked up once per duty, not once per frame.
            dutyId = currentDuty;
            dutyLevel = currentDuty == 0 ? 0 : data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(currentDuty)?.ClassJobLevelSync ?? 0;
        }

        // Synced down, the game gives the level it synced to beside the character's own.
        var level = player.IsLevelSynced ? player.EffectiveLevel : player.Level;
        var ranked = RankedRunPolicy.IsRanked(level, dutyLevel);
        if (reported == ranked) return;
        reported = ranked;
        report(ranked);
    }
}
