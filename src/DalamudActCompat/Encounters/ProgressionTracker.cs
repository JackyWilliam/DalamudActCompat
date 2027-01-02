using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.DutyState;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.Encounters;

// Samples a duty pull for 战斗记录 · 开荒进度. ACT encounters only carry totals, so the game is
// read directly while the party fights inside a duty:
// - phase: FFLogs' phase where FflogsPhases knows the fight, otherwise the main boss (the
//   targetable enemy with the largest max HP) changing (MainBossPhases);
// - how far: that boss's HP at the last sample before the pull ended;
// - wipe cause: the boss's most recent cast when the first party member fell;
// - clear or wipe: Dalamud's duty events, which ACT does not report.
internal sealed class ProgressionTracker : IDisposable
{
    private const double SampleSeconds = .25;
    // A cast older than this when someone dies is unlikely to be what killed them.
    private const double CastRelevanceSeconds = 12;

    private readonly IFramework framework;
    private readonly IDutyState dutyState;
    private readonly ICondition condition;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly IPartyList partyList;
    private readonly IDataManager data;
    private readonly ProgressionStore store;
    private readonly IReadOnlySet<uint> highEndTerritories;
    private readonly Func<uint?, string, string> localizeZone;
    private readonly IPluginLog log;

    private bool inPull;
    private DateTimeOffset pullStart;
    private uint territory;
    private string dutyName = string.Empty;
    private readonly MainBossPhases mainBossPhases = new();
    // Name ids of the enemies targetable in the current sample; kept to avoid allocating one per sample.
    private readonly HashSet<uint> present = [];
    // FFLogs' phase, for the fights FflogsPhases knows.
    private int fflogsPhase;
    // The same for other threads: the parser asks for it while it publishes a fight.
    private int currentPhase;
    // The least HP the current FFLogs phase's bosses have shown (see FflogsPhases.Next).
    private double fflogsLowestHp;
    private double bossHp = 1;
    private string? lastCast;
    private DateTimeOffset lastCastAt;
    private double? firstDeath;
    private string? wipeCast;
    private DateTimeOffset nextSample;
    private DateTimeOffset outOfCombatSince;

    public ProgressionTracker(
        IFramework framework,
        IDutyState dutyState,
        ICondition condition,
        IClientState clientState,
        IObjectTable objectTable,
        IPartyList partyList,
        IDataManager data,
        ProgressionStore store,
        IReadOnlySet<uint> highEndTerritories,
        Func<uint?, string, string> localizeZone,
        IPluginLog log)
    {
        this.framework = framework;
        this.dutyState = dutyState;
        this.condition = condition;
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.partyList = partyList;
        this.data = data;
        this.store = store;
        this.highEndTerritories = highEndTerritories;
        this.localizeZone = localizeZone;
        this.log = log;
        framework.Update += OnUpdate;
        dutyState.DutyWiped += OnWiped;
        dutyState.DutyCompleted += OnCompleted;
    }

    /// <summary>
    /// FFLogs' number of the phase being fought right now, or 0 outside a pull and in fights
    /// <see cref="FflogsPhases"/> has no table for.
    /// </summary>
    public int CurrentPhase => Volatile.Read(ref currentPhase);

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        dutyState.DutyWiped -= OnWiped;
        dutyState.DutyCompleted -= OnCompleted;
    }

    private void OnUpdate(IFramework _)
    {
        TrackPull();
        PublishPhase();
    }

    private void PublishPhase()
        => Volatile.Write(ref currentPhase, inPull && FflogsPhases.Covers(territory) ? fflogsPhase : 0);

    private void TrackPull()
    {
        try
        {
            if (!condition[ConditionFlag.BoundByDuty])
            {
                inPull = false;
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var inCombat = condition[ConditionFlag.InCombat];
            if (!inPull)
            {
                // Normal duties are cleared, not progressed; their pulls only bury the ones that matter.
                if (inCombat && highEndTerritories.Contains(clientState.TerritoryType)) StartPull(now);
                return;
            }

            // Duty events end a pull. Losing combat for a while without one (leaving the duty,
            // a reset outside the duty director) drops the pull instead of guessing its result.
            if (!inCombat)
            {
                if (outOfCombatSince == default) outOfCombatSince = now;
                else if ((now - outOfCombatSince).TotalSeconds > 30) inPull = false;
                return;
            }
            outOfCombatSince = default;

            if (now < nextSample) return;
            nextSample = now.AddSeconds(SampleSeconds);
            Sample(now);
        }
        catch (Exception error)
        {
            // Progression is a side feature; a read failure must never disturb the game frame.
            inPull = false;
            log.Debug(error, "Progression sampling stopped for this pull.");
        }
    }

    private unsafe void StartPull(DateTimeOffset now)
    {
        inPull = true;
        pullStart = now;
        territory = clientState.TerritoryType;
        mainBossPhases.Reset(now);
        fflogsPhase = 1;
        fflogsLowestHp = 1;
        bossHp = 1;
        lastCast = null;
        firstDeath = null;
        wipeCast = null;
        nextSample = now;
        outOfCombatSince = default;
        var game = GameMain.Instance();
        var conditionId = game == null ? 0u : game->CurrentContentFinderConditionId;
        dutyName = conditionId > 0 && data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(conditionId) is { } row &&
                   row.Name.ToString() is { Length: > 0 } name
            ? name
            : localizeZone(territory, string.Empty);
    }

    private void Sample(DateTimeOffset now)
    {
        IBattleNpc? boss = null;
        var phased = FflogsPhases.Covers(territory);
        present.Clear();
        foreach (var gameObject in objectTable)
        {
            // Combatant covers every battle NPC; the hostile flag keeps escorted or allied NPCs out.
            if (gameObject is not IBattleNpc npc || npc.BattleNpcKind != BattleNpcSubKind.Combatant ||
                (npc.StatusFlags & StatusFlags.Hostile) == 0 ||
                !npc.IsTargetable || npc.MaxHp == 0 || npc.CurrentHp == 0) continue;
            if (boss is null || npc.MaxHp > boss.MaxHp) boss = npc;
            present.Add(npc.NameId);
            // Every targetable enemy counts, not just the biggest: a returning boss can share the
            // arena with one that has more HP (Futures Rewritten P4).
            if (phased)
                fflogsPhase = FflogsPhases.Next(territory, fflogsPhase, npc.NameId, (double)npc.CurrentHp / npc.MaxHp, ref fflogsLowestHp);
        }

        if (boss is not null)
        {
            if (mainBossPhases.See(now, boss.NameId, boss.Name.TextValue, present))
                bossHp = (double)boss.CurrentHp / boss.MaxHp;
            if (boss.IsCasting && boss.CastActionId != 0 &&
                data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(boss.CastActionId) is { } action &&
                action.Name.ToString() is { Length: > 0 } castName)
            {
                lastCast = castName;
                lastCastAt = now;
            }
        }

        if (firstDeath is null && AnyPartyMemberDown())
        {
            firstDeath = (now - pullStart).TotalSeconds;
            wipeCast = lastCast is not null && (now - lastCastAt).TotalSeconds <= CastRelevanceSeconds ? lastCast : null;
        }
    }

    private bool AnyPartyMemberDown()
    {
        if (partyList.Length == 0)
            return objectTable.LocalPlayer is { } self && self.CurrentHp == 0;
        foreach (var member in partyList)
        {
            // Members in another zone report 0 HP as well; only those in this territory count.
            if (member.Territory.RowId == territory && member.CurrentHP == 0) return true;
        }
        return false;
    }

    private void OnWiped(IDutyStateEventArgs args) => Finish(cleared: false);

    private void OnCompleted(IDutyStateEventArgs args) => Finish(cleared: true);

    private void Finish(bool cleared)
    {
        if (!inPull) return;
        inPull = false;
        // At once, not with the next frame: the next pull must not start in this one's last phase.
        PublishPhase();
        // Trash pulls and duties without a boss would only add noise to the chart.
        if (mainBossPhases.Bosses.Count == 0) return;
        store.Add(new ProgressionPull(
            territory,
            dutyName,
            pullStart,
            DateTimeOffset.UtcNow,
            cleared,
            mainBossPhases.Bosses.ToArray(),
            cleared ? 0 : bossHp,
            cleared ? null : wipeCast,
            firstDeath,
            FflogsPhases.Covers(territory) ? fflogsPhase : 0));
    }
}
