namespace DalamudActCompat.ActRuntime;

public enum OverlayConnectionMode
{
    Auto,
    OverlayPlugin,
    ActWebSocket,
    Original,
}

public enum OverlayConnectionState
{
    None,
    Detecting,
    Retrying,
    Connected,
    Failed,
}

public sealed class HtmlOverlayWindowSettings
{
    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public bool IsVisible { get; internal set; }

    public bool OpenOnStartup { get; set; }

    public bool HasBeenOpened { get; set; }

    public bool IsClickThrough { get; set; } = true;

    public bool IsLocked { get; set; } = true;

    public bool AutoHideOutOfCombat { get; set; }

    // Seconds the overlay stays up after combat ends before 脱战隐藏 hides it; 0 hides at once.
    public int AutoHideDelaySeconds { get; set; }

    // Manual hiding keeps the page and its subscriptions alive independently of
    // opening/closing, combat suppression and focus suppression.
    public bool IsUserHidden { get; set; }
    public List<HtmlOverlayHotkey> Hotkeys { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public bool IsEditing { get; private set; }

    public float ZoomFactor { get; set; } = 1.0f;

    // Runtime lookup still uses the stable overlay key so renaming a template-backed
    // instance cannot detach it from its source or saved browser profile.
    public string DisplayName { get; set; } = string.Empty;

    public string SourceUrl { get; set; } = string.Empty;

    // A template page keeps the player's own setup (Skyline's colours, Kagerou's columns) in
    // browser storage, and that storage belongs to the site the page was loaded from. So an
    // overlay never changes site once it has been used: overlays saved before this flag
    // existed stay on IINACT's plaintext proxy, and only newly added ones get the overlay's
    // own https site, where it has one that works (SelfHostedActRuntime.CanLoadOfficialPage).
    public bool UseOfficialTemplatePage { get; set; }

    public OverlayConnectionMode ConnectionMode { get; set; } = OverlayConnectionMode.Auto;

    public OverlayConnectionMode? DetectedConnectionMode { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public OverlayConnectionState ConnectionState { get; internal set; }

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public string ConnectionStateDetail { get; internal set; } = string.Empty;

    public int? Left { get; set; }

    public int? Top { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    // Decides, the first time a template overlay is shown, which site it loads from, and
    // returns that choice from then on. "Used" has to be read from the saved state because
    // settings are created on first lookup, so an entry existing says nothing by itself.
    internal bool ClaimTemplatePageSource()
    {
        var used = HasBeenOpened || OpenOnStartup ||
                   Left is not null || Top is not null || Width is not null || Height is not null;
        if (!used)
        {
            UseOfficialTemplatePage = true;
        }

        return UseOfficialTemplatePage;
    }

    public void SetEditing(bool editing)
    {
        IsEditing = editing;
        if (editing) IsUserHidden = false;

        // Editing is temporary: finishing must restore both passive overlay settings
        // so the window cannot keep intercepting game input or resemble an editor.
        IsClickThrough = !editing;
        IsLocked = !editing;
    }

    public void SetClickThrough(bool clickThrough)
    {
        IsClickThrough = clickThrough;
        if (clickThrough)
        {
            // An input-transparent window cannot also expose native edit gestures.
            IsEditing = false;
        }
    }

    public void SetLocked(bool locked)
    {
        IsLocked = locked;
        if (locked)
        {
            // Locking is a user preference, while edit mode is only a temporary tool.
            IsEditing = false;
        }
    }

    public void ResetConnectionDetection()
    {
        DetectedConnectionMode = null;
        ConnectionState = OverlayConnectionState.None;
        ConnectionStateDetail = string.Empty;
    }

    public void ResetRegistration()
    {
        IsVisible = false;
        OpenOnStartup = false;
        HasBeenOpened = false;
        IsEditing = false;
        IsClickThrough = true;
        IsLocked = true;
        AutoHideOutOfCombat = false;
        AutoHideDelaySeconds = 0;
        IsUserHidden = false;
        Hotkeys = [];
        ZoomFactor = 1.0f;
        DisplayName = string.Empty;
        SourceUrl = string.Empty;
        UseOfficialTemplatePage = false;
        ConnectionMode = OverlayConnectionMode.Auto;
        DetectedConnectionMode = null;
        ConnectionState = OverlayConnectionState.None;
        ConnectionStateDetail = string.Empty;
        Left = null;
        Top = null;
        Width = null;
        Height = null;
    }
}
