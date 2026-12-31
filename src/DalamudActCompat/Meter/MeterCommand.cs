namespace DalamudActCompat.Meter;

internal enum MeterCommandAction
{
    Show,
    Hide,
    Toggle,
}

// The word after "/actcompat meter". Null without one: the plain command opens the meter and moves
// it to the middle of the screen, which players are told to use when they lost the window.
internal static class MeterCommand
{
    internal static MeterCommandAction? Parse(string arguments) => arguments.Trim().ToLowerInvariant() switch
    {
        "on" => MeterCommandAction.Show,
        "off" => MeterCommandAction.Hide,
        "toggle" => MeterCommandAction.Toggle,
        _ => null,
    };
}
