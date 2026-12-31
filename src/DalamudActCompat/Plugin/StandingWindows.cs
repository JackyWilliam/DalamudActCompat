using Dalamud.Interface.Windowing;

namespace DalamudActCompat.Plugin;

// Windows that stay on screen while the player does something else: the combat meter and the quick
// button. A click on DACT in a plugin list such as Omni's closes one of a plugin's open windows, so
// the meter went away and it took several clicks to get to the control center. Only DACT decides
// when these are open.
internal sealed class StandingWindows(params Window[] windows)
{
    private bool open;

    public bool IsOpen
    {
        get => open;
        set
        {
            open = value;
            foreach (var window in windows) window.IsOpen = value;
        }
    }

    // Opens again what somebody else closed, and says whether there was anything. Called before
    // the windows are drawn, so for them the closing never happened.
    public bool Restore()
    {
        if (!open || windows.All(window => window.IsOpen)) return false;
        IsOpen = true;
        return true;
    }
}
