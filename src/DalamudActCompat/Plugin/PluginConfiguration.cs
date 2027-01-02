using Dalamud.Configuration;
using DalamudActCompat.Infrastructure.Resources;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Audio;
using DalamudActCompat.Meter;
using DalamudActCompat.Compatibility.PluginHost;
using DalamudActCompat.Encounters;
using DalamudActCompat.Fflogs;
using Newtonsoft.Json;
using DalamudActCompat.UI;

namespace DalamudActCompat.Plugin;

public sealed class PluginConfiguration : IPluginConfiguration
{
    private static int CurrentVersion => SettingsUpgrades.Newest;

    public int Version { get; set; } = CurrentVersion;

    public bool EnableParsing { get; set; } = true;

    public bool AutoStartParser { get; set; } = true;

    public bool DebugMode { get; set; }

    public bool EnableFflogsParityRecorder { get; set; }

    public bool AutoCheckBundledPluginUpdates { get; set; } = true;

    public bool AutoCloudSyncEnabled { get; set; } = true;

    public bool SuppressFoxTtsProPrompt { get; set; }

    public int HistoryLimit { get; set; } = 20;

    // The 近期战斗 list reopens on the kind of fights the player last chose to look at.
    public HistoryFilter HistoryFilter { get; set; } = HistoryFilter.All;

    public string LogDirectory { get; set; } = string.Empty;

    // Diagnostic logs and the saved JSON of each fight; empty means the default folder.
    // LogDirectory above is the raw logs for FFLogs and only keeps its old name for old files.
    public string DebugLogDirectory { get; set; } = string.Empty;

    public CoreComponentAnswer CoreComponents { get; set; } = CoreComponentAnswer.NotAsked;

    // Set when an account is registered here, cleared when the tour for new players ends.
    public bool NewcomerTourPending { get; set; }

    public string ActPluginDirectory { get; set; } = string.Empty;

    public string UiLanguage { get; set; } = "zh-CN";

    /// <summary>The size of DACT's own windows, in percent (see UI.InterfaceSize).</summary>
    public int InterfaceSizePercent { get; set; } = UI.InterfaceSize.Default;

    public GameRegionMode GameRegionMode { get; set; } = GameRegionMode.Auto;

    // Auto follows the actual group (solo → Self). "Everyone" lets strangers fighting nearby
    // open and time the encounter, so it is an explicit choice rather than the default.
    public ParserScope ParserScope { get; set; } = ParserScope.Auto;

    // Auto keeps the verified opcode/unscrambler pipeline on supported builds and falls back
    // to opcode-free client hooks on Day-0 patches or hook initialization failures.
    public ParserCaptureMode ParserCaptureMode { get; set; } = ParserCaptureMode.Auto;

    // Tracks the game version for which the Day-0 automatic client-hook fallback notice popup
    // has already been acknowledged, preventing repeated popups until a newer unverified patch.
    public string LastDay0HookNoticeGameVersion { get; set; } = string.Empty;

    // The first-use guide for hunt intel was finished or declined.
    // ResetToDefaults keeps it on purpose: resetting settings is no reason to ask again.
    public bool HuntGuideDone { get; set; }

    public EncounterResetMode EncounterResetMode { get; set; } = EncounterResetMode.DactDefault;
    public int EncounterResetSeconds { get; set; } = 5;

    public bool ShowLauncherButton { get; set; } = true;

    // 开屏动画: when the control center plays its splash. The default is 1.0's behaviour (first open
    // after each game launch), so existing files without the field keep it.
    public SplashAnimationMode SplashAnimation { get; set; } = SplashAnimationMode.FirstOpenPerLaunch;

    // Display preferences belong to this installation, not the cloud presence profile.
    public bool FriendNotificationsEnabled { get; set; } = true;
    public bool FriendNotificationSoundEnabled { get; set; } = true;
    public int FriendNotificationSound { get; set; }
    // Percent of the sound file's own level. 100 is what every install heard before the setting
    // existed, so files without the field keep their loudness.
    public int FriendNotificationSoundVolume { get; set; } = 100;
    public bool FriendNotificationsOnRight { get; set; }
    public int FriendNotificationBackgroundTransparency { get; set; } = 25;

    // On by default: trigger packs have always answered a party member's /e ?user.
    public bool AnswerTriggerUserQueries { get; set; } = true;

    public bool HideHtmlOverlaysWhenGameUnfocused { get; set; } = true;

    public GameUiFusionSettings OverlayFusion { get; set; } = new();

    public bool SimplifiedModeEnabled { get; set; }

    public int LauncherButtonSize { get; set; } = UI.LauncherPlacement.DefaultSize;

    public float LauncherPositionX { get; set; } = UI.LauncherPlacement.Default.X;

    public float LauncherPositionY { get; set; } = UI.LauncherPlacement.Default.Y;

    public string SelectedOverlayTemplate { get; set; } = "Kagerou";

    public string SelectedCactbotOverlay { get; set; } =
        SelfHostedActRuntime.CactbotOverlayName;

    public Dictionary<string, HtmlOverlayWindowSettings> OverlayWindows { get; set; } =
        CreateDefaultOverlayWindows();

    public MeterSettings Meter { get; set; } = new();

    // 新版导览: set once when an existing installation upgrades to 1.0, cleared when the tour ends.
    public bool ShowNewVersionTour { get; set; }

    // 全局搜索 shortcut: works anywhere in the game, even with DACT closed, and opens only the search
    // box. A virtual-key code plus modifiers, default Ctrl+Shift+K (user choice). The switch turns
    // it off and keeps the chord for when it is switched back on; Key 0 also counts as off.
    public bool SearchHotkeyEnabled { get; set; } = true;
    public int SearchHotkeyKey { get; set; } = 0x4B;
    public OverlayHotkeyModifiers SearchHotkeyModifiers { get; set; } = OverlayHotkeyModifiers.Control | OverlayHotkeyModifiers.Shift;

    // Set while the EorzeaUi plugin runs: its own quick search covers DACT as well, so two search
    // boxes would compete. Internal, so it is not written to the configuration file and the
    // player's own choice comes back unchanged once that plugin is gone.
    internal bool SearchHotkeyYielded { get; set; }

    // A method, not a property, so it is not written to the configuration file.
    public bool SearchHotkeyActive() => SearchHotkeyEnabled && SearchHotkeyKey != 0 && !SearchHotkeyYielded;

    // 场景方案: per content type meter/overlay presets; off until the player enables it.
    public ScenePresetSettings Scenes { get; set; } = new();

    // AI 助手: off by default. The API key never lives here (see AiKeyStore), so it stays out of
    // the configuration file and cloud sync.
    public DalamudActCompat.Ai.AiSettings Ai { get; set; } = new();

    // 狩猎情报: on by default; the whole feature, sharing and receiving each have their own switch.
    public DalamudActCompat.HuntIntel.HuntIntelSettings HuntIntel { get; set; } = new();

    // Native audio / TTS management and independent WASAPI device routing (EdgeTTS.Dalamud compatible).
    public AudioSettings Audio { get; set; } = new();

    public UiSkinSettings Appearance { get; set; } = new();

    public FflogsSettings Fflogs { get; set; } = new();

    public EmbeddedPluginSettings EmbeddedPlugins { get; set; } = new();

    // Json.NET otherwise reuses this default set, so a saved [] cannot preserve
    // the user's explicit choice to enable SilverDasher across a cold start.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public HashSet<string> DisabledActPluginIds { get; set; } =
        CreateDefaultDisabledActPluginIds();

    public HashSet<string> TrustedGenericActPluginIds { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> BundledPluginDisclosureKeys { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, BundledActPluginUpdateRecord> BundledPluginUpdateRecords { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Dictionary<ActCapability, bool>> ActPluginPermissions { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public bool ApplyMigrations()
    {
        var changed = false;
        var reset = new EncounterResetOptions(EncounterResetMode, EncounterResetSeconds).Normalize();
        if (reset.Mode != EncounterResetMode || reset.Seconds != EncounterResetSeconds)
        {
            EncounterResetMode = reset.Mode;
            EncounterResetSeconds = reset.Seconds;
            changed = true;
        }
        // A hand-edited or damaged file must not leave the windows unusably small or large.
        if (UI.InterfaceSize.Normalize(InterfaceSizePercent) is var interfaceSize && interfaceSize != InterfaceSizePercent)
        {
            InterfaceSizePercent = interfaceSize;
            changed = true;
        }
        if (!Enum.IsDefined(ParserScope))
        {
            ParserScope = ParserScope.Auto;
            changed = true;
        }
        if (!Enum.IsDefined(ParserCaptureMode))
        {
            ParserCaptureMode = ParserCaptureMode.Auto;
            changed = true;
        }
        if (LastDay0HookNoticeGameVersion is null)
        {
            LastDay0HookNoticeGameVersion = string.Empty;
            changed = true;
        }
        if (OverlayFusion is null)
        {
            OverlayFusion = new();
            changed = true;
        }
        changed |= OverlayFusion.Normalize();
        if (Appearance is null)
        {
            Appearance = new();
            changed = true;
        }
        if (Audio is null)
        {
            Audio = new AudioSettings();
            changed = true;
        }
        changed |= Audio.Normalize();
        HuntIntel ??= new DalamudActCompat.HuntIntel.HuntIntelSettings();
        HuntIntel.Normalize();
        changed |= Appearance.Normalize();
        DisabledActPluginIds = new HashSet<string>(
            DisabledActPluginIds ?? [],
            StringComparer.OrdinalIgnoreCase);
        TrustedGenericActPluginIds = new HashSet<string>(
            TrustedGenericActPluginIds ?? [],
            StringComparer.OrdinalIgnoreCase);
        ActPluginPermissions ??=
            new Dictionary<string, Dictionary<ActCapability, bool>>(
                StringComparer.OrdinalIgnoreCase);
        if (Meter is null)
        {
            Meter = new MeterSettings();
            changed = true;
        }
        changed |= Meter.NormalizeCustomization();
        // What stored settings of an older DACT still have to go through (see SettingsUpgrades).
        changed |= SettingsUpgrades.Run(this);
        changed |= Meter.MigrateIndependentDataBarOpacity();
        return changed;
    }

    public void ResetToDefaults(string defaultLogDirectory)
    {
        Version = CurrentVersion;
        EnableParsing = true;
        AutoStartParser = true;
        DebugMode = false;
        EnableFflogsParityRecorder = false;
        AutoCheckBundledPluginUpdates = true;
        AutoCloudSyncEnabled = true;
        SuppressFoxTtsProPrompt = false;
        HistoryLimit = 20;
        HistoryFilter = HistoryFilter.All;
        LogDirectory = defaultLogDirectory;
        DebugLogDirectory = string.Empty;
        CoreComponents = CoreComponentAnswer.NotAsked;
        NewcomerTourPending = false;
        ActPluginDirectory = string.Empty;
        UiLanguage = "zh-CN";
        InterfaceSizePercent = UI.InterfaceSize.Default;
        GameRegionMode = GameRegionMode.Auto;
        ParserScope = ParserScope.Auto;
        ParserCaptureMode = ParserCaptureMode.Auto;
        LastDay0HookNoticeGameVersion = string.Empty;
        EncounterResetMode = EncounterResetMode.DactDefault;
        EncounterResetSeconds = 5;
        ShowLauncherButton = true;
        SplashAnimation = SplashAnimationMode.FirstOpenPerLaunch;
        HideHtmlOverlaysWhenGameUnfocused = true;
        OverlayFusion = new GameUiFusionSettings();
        Audio = new AudioSettings();
        HuntIntel = new DalamudActCompat.HuntIntel.HuntIntelSettings();
        SimplifiedModeEnabled = false;
        LauncherButtonSize = UI.LauncherPlacement.DefaultSize;
        LauncherPositionX = UI.LauncherPlacement.Default.X;
        LauncherPositionY = UI.LauncherPlacement.Default.Y;
        SelectedOverlayTemplate = "Kagerou";
        SelectedCactbotOverlay = SelfHostedActRuntime.CactbotOverlayName;
        OverlayWindows = CreateDefaultOverlayWindows();
        Meter = new MeterSettings();
        var appearance = new UiSkinSettings();
        SkinCatalog.KeepGranted(Appearance, appearance);
        Appearance = appearance;
        Fflogs = new FflogsSettings();
        EmbeddedPlugins = new EmbeddedPluginSettings();
        DisabledActPluginIds = CreateDefaultDisabledActPluginIds();
        TrustedGenericActPluginIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        BundledPluginDisclosureKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        BundledPluginUpdateRecords =
            new Dictionary<string, BundledActPluginUpdateRecord>(StringComparer.OrdinalIgnoreCase);
        ActPluginPermissions =
            new Dictionary<string, Dictionary<ActCapability, bool>>(StringComparer.OrdinalIgnoreCase);
    }

    internal PluginConfiguration CreateSnapshot()
        => JsonConvert.DeserializeObject<PluginConfiguration>(
               JsonConvert.SerializeObject(this))
           ?? throw new InvalidOperationException("Plugin configuration snapshot could not be created.");

    internal void RestoreFrom(PluginConfiguration snapshot)
    {
        Version = snapshot.Version;
        EnableParsing = snapshot.EnableParsing;
        AutoStartParser = snapshot.AutoStartParser;
        DebugMode = snapshot.DebugMode;
        EnableFflogsParityRecorder = snapshot.EnableFflogsParityRecorder;
        AutoCheckBundledPluginUpdates = snapshot.AutoCheckBundledPluginUpdates;
        AutoCloudSyncEnabled = snapshot.AutoCloudSyncEnabled;
        SuppressFoxTtsProPrompt = snapshot.SuppressFoxTtsProPrompt;
        HistoryLimit = snapshot.HistoryLimit;
        HistoryFilter = snapshot.HistoryFilter;
        LogDirectory = snapshot.LogDirectory;
        DebugLogDirectory = snapshot.DebugLogDirectory ?? string.Empty;
        CoreComponents = snapshot.CoreComponents;
        NewcomerTourPending = snapshot.NewcomerTourPending;
        ActPluginDirectory = snapshot.ActPluginDirectory;
        UiLanguage = snapshot.UiLanguage;
        InterfaceSizePercent = snapshot.InterfaceSizePercent;
        GameRegionMode = snapshot.GameRegionMode;
        ParserScope = snapshot.ParserScope;
        ParserCaptureMode = Day0ParserPolicy.Normalize(snapshot.ParserCaptureMode);
        LastDay0HookNoticeGameVersion = snapshot.LastDay0HookNoticeGameVersion ?? string.Empty;
        // Restoring a backup made before the guide was answered must not show it again.
        HuntGuideDone |= snapshot.HuntGuideDone;
        EncounterResetMode = snapshot.EncounterResetMode;
        EncounterResetSeconds = snapshot.EncounterResetSeconds;
        ShowLauncherButton = snapshot.ShowLauncherButton;
        SplashAnimation = snapshot.SplashAnimation;
        HideHtmlOverlaysWhenGameUnfocused = snapshot.HideHtmlOverlaysWhenGameUnfocused;
        OverlayFusion = (snapshot.OverlayFusion ?? new GameUiFusionSettings()).Clone();
        OverlayFusion.Normalize();
        Audio = (snapshot.Audio ?? new AudioSettings()).Clone();
        Audio.Normalize();
        // A backup from before this feature says nothing about it. Falling back to the defaults would
        // switch sharing on again for a player who has switched it off.
        if (snapshot.HuntIntel is not null) HuntIntel = snapshot.HuntIntel.Clone();
        SimplifiedModeEnabled = snapshot.SimplifiedModeEnabled;
        LauncherButtonSize = snapshot.LauncherButtonSize;
        LauncherPositionX = snapshot.LauncherPositionX;
        LauncherPositionY = snapshot.LauncherPositionY;
        SelectedOverlayTemplate = snapshot.SelectedOverlayTemplate;
        SelectedCactbotOverlay = snapshot.SelectedCactbotOverlay;
        OverlayWindows = snapshot.OverlayWindows;
        Meter = snapshot.Meter;
        // Cloud restore replaces the file before updating the running configuration.
        // Keep discoveries in memory too, or the next save erases the restored unlocks.
        SkinCatalog.KeepGranted(Appearance, snapshot.Appearance);
        Appearance = snapshot.Appearance;
        Fflogs = snapshot.Fflogs;
        EmbeddedPlugins = snapshot.EmbeddedPlugins;
        DisabledActPluginIds = snapshot.DisabledActPluginIds;
        TrustedGenericActPluginIds = snapshot.TrustedGenericActPluginIds;
        BundledPluginDisclosureKeys = snapshot.BundledPluginDisclosureKeys;
        BundledPluginUpdateRecords = snapshot.BundledPluginUpdateRecords;
        ActPluginPermissions = snapshot.ActPluginPermissions;
    }

    public bool IsActCapabilityAllowed(string pluginId, ActCapability capability)
    {
        var permissionSnapshot = ActPluginPermissions;
        if (permissionSnapshot is not null &&
            permissionSnapshot.TryGetValue(pluginId, out var pluginPermissions) &&
            pluginPermissions.TryGetValue(capability, out var explicitDecision))
        {
            return explicitDecision;
        }

        return IsActCapabilityAllowedByDefault(capability);
    }

    public bool HasExplicitActCapabilityDecision(
        string pluginId,
        ActCapability capability)
        => ActPluginPermissions is not null &&
           ActPluginPermissions.TryGetValue(pluginId, out var pluginPermissions) &&
           pluginPermissions.ContainsKey(capability);

    internal static bool IsActCapabilityAllowedByDefault(ActCapability capability)
        => capability is
            ActCapability.ReadCombatLogs or
            ActCapability.ReadLocalConfiguration or
            ActCapability.TextToSpeech or
            ActCapability.Clipboard;

    public void SetActCapability(string pluginId, ActCapability capability, bool allowed)
    {
        var updated = (ActPluginPermissions ?? [])
            .ToDictionary(
                pair => pair.Key,
                pair => new Dictionary<ActCapability, bool>(pair.Value),
                StringComparer.OrdinalIgnoreCase);
        if (!updated.TryGetValue(pluginId, out var pluginPermissions))
        {
            pluginPermissions = new Dictionary<ActCapability, bool>();
            updated[pluginId] = pluginPermissions;
        }

        pluginPermissions[capability] = allowed;
        ActPluginPermissions = updated;
    }

    public HtmlOverlayWindowSettings GetOverlayWindowSettings(string name)
    {
        OverlayWindows ??= new Dictionary<string, HtmlOverlayWindowSettings>(
            StringComparer.OrdinalIgnoreCase);
        if (!OverlayWindows.TryGetValue(name, out var settings))
        {
            settings = new HtmlOverlayWindowSettings();
            OverlayWindows[name] = settings;
        }

        return settings;
    }

    public HtmlOverlayWindowSettings RegisterOverlayWindow(string name)
    {
        var settings = GetOverlayWindowSettings(name);
        settings.HasBeenOpened = true;
        return settings;
    }

    public IReadOnlyDictionary<string, HtmlOverlayWindowSettings> GetOverlayWindowSettingsSnapshot()
        => new Dictionary<string, HtmlOverlayWindowSettings>(
            OverlayWindows ?? new Dictionary<string, HtmlOverlayWindowSettings>(
                StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, HtmlOverlayWindowSettings> CreateDefaultOverlayWindows()
        => new(StringComparer.OrdinalIgnoreCase)
        {
            [SelfHostedActRuntime.CactbotOverlayName] = new HtmlOverlayWindowSettings
            {
                OpenOnStartup = true,
                HasBeenOpened = true,
            },
        };

    private static HashSet<string> CreateDefaultDisabledActPluginIds()
        => new(StringComparer.OrdinalIgnoreCase)
        {
            "silverdasher",
        };
}
