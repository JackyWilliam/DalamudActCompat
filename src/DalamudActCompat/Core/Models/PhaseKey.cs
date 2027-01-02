namespace DalamudActCompat.Core.Models;

/// <summary>How a phase's rows find their combatant again: both sides have to ask the same way.</summary>
internal static class PhaseKey
{
    public static string Of(Combatant combatant)
        => string.IsNullOrWhiteSpace(combatant.Id) ? combatant.Name : combatant.Id;
}
