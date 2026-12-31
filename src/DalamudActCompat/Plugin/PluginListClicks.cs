namespace DalamudActCompat.Plugin;

// A click on DACT in a plugin that lists other plugins as buttons: opens the main window, or closes
// it when it is open. Such plugins do not say that they were clicked. Umbra only ever asks DACT to
// open. Omni first closes one open window of the plugin, whichever it finds, and asks to open only
// when there was none; as the quick button is always open, that is mostly not the main window. So a
// standing window that somebody else closed is a click too.
internal sealed class PluginListClicks(
    IReadOnlyList<StandingWindows> standing,
    Func<bool> isMainOpen,
    Action openMain,
    Action closeMain)
{
    private bool mainWasOpen;

    public void OnOpenRequested()
    {
        if (isMainOpen()) closeMain();
        else openMain();
    }

    // Goes by what was open in the last frame: a launcher may have closed the main window along
    // with the others, and that must not read as a click on a closed DACT.
    public void BeforeDraw()
    {
        // Count, not Any: every group has to be restored, not only the first that was closed.
        if (standing.Count(windows => windows.Restore()) > 0)
        {
            if (mainWasOpen) closeMain();
            else openMain();
        }
        mainWasOpen = isMainOpen();
    }
}
