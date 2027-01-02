namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Each combatant's biggest hit since the current phase began. Every other number of a phase is the
/// difference between two running totals; a maximum cannot be taken apart afterwards, so it is kept
/// here while the hits come in.
/// </summary>
internal sealed class PhaseHighestHits
{
    private readonly Dictionary<string, (string Action, long Amount)> hits = new(StringComparer.OrdinalIgnoreCase);
    private int phase;

    // A new encounter can start in the phase the last one ended in, so the number alone cannot
    // tell that the hits belong to an older pull.
    public void Clear()
    {
        hits.Clear();
        phase = 0;
    }

    // Zero means the phase is not known right now; the hits then still belong to the last one.
    public void Enter(int current)
    {
        if (current <= 0 || current == phase) return;

        // The first hits of a pull can come before the game was asked for the phase. They are
        // part of the phase it then names.
        if (phase != 0) hits.Clear();
        phase = current;
    }

    // The first of equal hits stays, as in the whole fight's highest hit.
    public void Observe(string combatant, string? action, long damage)
    {
        if (damage > hits.GetValueOrDefault(combatant).Amount)
        {
            hits[combatant] = (action ?? string.Empty, damage);
        }
    }

    public (string Action, long Amount) Of(string combatant)
        => hits.TryGetValue(combatant, out var hit) ? hit : (string.Empty, 0);
}
