using DalamudActCompat.Core.Models;

namespace DalamudActCompat.Parser;

internal sealed class DutyEncounterFolderAccumulator
{
    internal const int DetailedPullLimit = 5;
    private readonly List<Encounter> pulls = [];
    private Guid folderId;
    private DateTimeOffset? startTime;
    private uint? territoryId;
    private string zoneName = string.Empty;

    public bool HasData => pulls.Count > 0;

    public Encounter Add(Encounter completedPull)
    {
        ArgumentNullException.ThrowIfNull(completedPull);
        if (folderId == Guid.Empty)
        {
            folderId = Guid.NewGuid();
            startTime = completedPull.StartTime;
        }
        else if (completedPull.StartTime < startTime)
        {
            startTime = completedPull.StartTime;
        }

        if (!string.IsNullOrWhiteSpace(completedPull.ZoneName))
        {
            zoneName = completedPull.ZoneName;
        }
        if (completedPull.TerritoryId is > 0)
        {
            territoryId = completedPull.TerritoryId;
        }

        // A child is a complete attempt, not the ACT fragments used to assemble it.
        // Keeping it as a leaf makes the history hierarchy match the player's mental model.
        var leaf = completedPull with
        {
            EndTime = completedPull.EndTime ?? DateTimeOffset.UtcNow,
            FflogsRankingEncounter = null,
            SegmentRecords = [],
            // A pull that never left its first phase says the same twice, and on a progression
            // night those are most of the pulls in the file.
            Phases = completedPull.Phases.Count > 1 ? completedPull.Phases : [],
        };
        var existingIndex = pulls.FindIndex(item => item.Id == leaf.Id);
        if (existingIndex >= 0)
        {
            pulls[existingIndex] = leaf;
        }
        else
        {
            pulls.Add(leaf);
        }

        // A pull's skill breakdown and death recap run to hundreds of rows (three times that
        // in 24-player content), and the folder is rewritten to the history file after every
        // pull. A long progression night would grow it to tens of MB, so only the most
        // recent pulls keep their details; older ones keep their totals, which the history
        // view already shows as "summary only".
        for (var index = 0; index < pulls.Count - DetailedPullLimit; index++)
        {
            if (pulls[index].ActionSummaries.Count > 0 || pulls[index].DeathEvents.Count > 0)
            {
                pulls[index] = pulls[index] with { ActionSummaries = [], DeathEvents = [] };
            }
        }

        return Build();
    }

    public Encounter? Complete()
    {
        if (!HasData)
        {
            Reset();
            return null;
        }

        var completed = Build();
        Reset();
        return completed;
    }

    public void Reset()
    {
        pulls.Clear();
        folderId = Guid.Empty;
        startTime = null;
        territoryId = null;
        zoneName = string.Empty;
    }

    private Encounter Build()
    {
        var records = pulls.ToArray();
        var folderStart = startTime ?? records[0].StartTime;
        var folderEnd = records
            .Select(static pull => pull.EndTime ?? pull.StartTime)
            .Max();
        var displayName = string.IsNullOrWhiteSpace(zoneName)
            ? records[^1].EnemyName
            : zoneName;
        return new Encounter(
            folderId,
            folderStart,
            folderEnd,
            zoneName,
            displayName,
            Array.Empty<Combatant>(),
            Array.Empty<DamageEvent>(),
            Array.Empty<HealEvent>(),
            Array.Empty<DeathEvent>(),
            Array.Empty<ActionSummary>(),
            Array.Empty<JobSummary>())
        {
            TerritoryId = territoryId,
            SegmentRecords = records,
            CombatDuration = TimeSpan.FromTicks(
                records.Sum(static pull => pull.EffectiveDuration.Ticks)),
        };
    }
}
