namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Recognises the waymark a trigger pack places by itself to tell a party member
/// "I use these triggers too".
/// </summary>
/// <remarks>
/// The AdvWm script in the common Triggernometry packs asks and answers with one public waymark:
/// both horizontal coordinates end in .x1, and the decimals of the height carry its flags.
/// </remarks>
internal static class TriggerUserReply
{
    private const int AskerFlag = 8;
    private const int HighestFlags = 15;

    public static bool Matches(PostNamazuWaymarkAction request)
    {
        if (request.LocalOnly ||
            request.Operation != PostNamazuWaymarkOperation.Apply ||
            request.Updates is not [{ Active: true } waymark])
        {
            return false;
        }

        var position = waymark.Position;
        if (!IsSigned(position.X) || !IsSigned(position.Z))
        {
            return false;
        }

        var flags = Hundredths(position.Y - MathF.Floor(position.Y)) - 1;

        // A question the player asked themselves is not a reply, so it still goes out.
        return flags is >= 0 and <= HighestFlags && (flags & AskerFlag) == 0;
    }

    private static bool IsSigned(float coordinate) => Math.Abs(Hundredths(coordinate)) % 10 == 1;

    private static int Hundredths(float value) => (int)MathF.Round(value * 100);
}
