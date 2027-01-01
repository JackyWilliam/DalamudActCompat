namespace DalamudActCompat.ActRuntime;

// Counts deaths from what the game shows about each player: alive one moment, down the next.
//
// Counts belong to an encounter, but who is down does not. Dying drops the player out of combat,
// OverlayPlugin ends the encounter five seconds later, and the party's next hit opens another one
// while the player still lies there. Starting over with both counted that one death twice, and a
// duty adds its encounters up: Frontline showed every death doubled (feedback cbbe91fc).
internal sealed class ObservedDeathCounter
{
    private readonly Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);

    // Players whose current death is already counted. They leave when they are seen alive.
    private readonly HashSet<string> counted = new(StringComparer.OrdinalIgnoreCase);

    private (IReadOnlyList<ActPlayerIdentity>? Players, ParserScope Scope, bool Counting) lastSeen;
    private uint territory;

    public int Of(string name) => counts.GetValueOrDefault(name);

    public void BeginEncounter()
    {
        counts.Clear();
        // The same roster has to be read again: somebody in it may have died before this
        // encounter began and is not counted yet.
        lastSeen = default;
    }

    public void Reset()
    {
        BeginEncounter();
        counted.Clear();
        territory = 0;
    }

    // Returns the players whose death is new. Outside an encounter nothing is counted, but
    // getting up is still noticed, so that the next death is a new one.
    public IReadOnlyList<ActPlayerIdentity> Observe(
        IReadOnlyList<ActPlayerIdentity> players,
        ParserScope scope,
        uint territoryId,
        bool counting)
    {
        if (territoryId != territory)
        {
            // Nobody stays down across a change of zone, and players left behind would
            // otherwise be remembered forever.
            territory = territoryId;
            counted.Clear();
        }
        else if (ReferenceEquals(players, lastSeen.Players) && scope == lastSeen.Scope && counting == lastSeen.Counting)
        {
            // Called every frame, while the roster only changes now and then.
            return [];
        }
        lastSeen = (players, scope, counting);

        List<ActPlayerIdentity>? died = null;
        foreach (var player in players)
        {
            if (!player.IsDead)
            {
                counted.Remove(player.DisplayName);
                continue;
            }
            if (!counting || !ParserScopePolicy.Includes(scope, player, players)) continue;
            if (!counted.Add(player.DisplayName)) continue;

            counts[player.DisplayName] = Of(player.DisplayName) + 1;
            (died ??= []).Add(player);
        }
        return died is null ? [] : died;
    }
}
