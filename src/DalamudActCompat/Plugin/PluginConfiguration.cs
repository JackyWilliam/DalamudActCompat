using Dalamud.Configuration;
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
    private const int CurrentVersion = 19;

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

    public string ActPluginDirectory { get; set; } = string.Empty;

    public string UiLanguage { get; set; } = "zh-CN";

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

    // The project announcement this player already confirmed.
    // ResetToDefaults keeps it on purpose: resetting settings is no reason to repeat a message.
    public string AcknowledgedAnnouncementId { get; set; } = string.Empty;

    // The first-use guide for hunt intel was finished or declined. Kept by ResetToDefaults as well.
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

    public bool HideHtmlOverlaysWhenGameUnfocused { get; set; } = true;

    public GameUiFusionSettings OverlayFusion { get; set; } = new();

    public bool SimplifiedModeEnabled { get; set; }

    public int LauncherButtonSize { get; set; } = 80;

    public float LauncherPositionX { get; set; } = 80;

    public float LauncherPositionY { get; set; } = 160;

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
        if (Version < 2)
        {
            changed |= Meter.MigrateLegacyLocalPlayerColor();
            Version = 2;
            changed = true;
        }
        if (Version < 3)
        {
            EnableParsing = true;
            AutoStartParser = true;
            Version = 3;
            changed = true;
        }
        if (Version < 4)
        {
            if (Meter.DpsMetric == DpsMetric.EncDps)
            {
                Meter.DpsMetric = DpsMetric.Rdps;
            }
            Version = 4;
            changed = true;
        }
        if (Version < 5)
        {
            OverlayWindows ??= new Dictionary<string, HtmlOverlayWindowSettings>(
                StringComparer.OrdinalIgnoreCase);
            if (OverlayWindows.Remove(
                    SelfHostedActRuntime.CactbotCombinedTemplateName,
                    out var combinedTemplateSettings))
            {
                if (!OverlayWindows.TryGetValue(
                        SelfHostedActRuntime.CactbotOverlayName,
                        out var existingCombinedSettings) ||
                    combinedTemplateSettings.OpenOnStartup)
                {
                    OverlayWindows[SelfHostedActRuntime.CactbotOverlayName] =
                        combinedTemplateSettings;
                }
                else
                {
                    existingCombinedSettings.OpenOnStartup |=
                        combinedTemplateSettings.OpenOnStartup;
                }
            }

            var independentRaidbossOpen =
                OverlayWindows.TryGetValue(
                    SelfHostedActRuntime.CactbotAlertsOverlayName,
                    out var alertsSettings) && alertsSettings.OpenOnStartup ||
                OverlayWindows.TryGetValue(
                    SelfHostedActRuntime.CactbotTimelineOverlayName,
                    out var timelineSettings) && timelineSettings.OpenOnStartup;
            if (!OverlayWindows.TryGetValue(
                    SelfHostedActRuntime.CactbotOverlayName,
                    out var combinedSettings))
            {
                combinedSettings = new HtmlOverlayWindowSettings();
                OverlayWindows[SelfHostedActRuntime.CactbotOverlayName] = combinedSettings;
            }

            // The legacy built-in window always opened. Preserve that behavior unless the
            // user had explicitly opened one of the independent Raidboss templates.
            combinedSettings.OpenOnStartup = !independentRaidbossOpen;
            if (SelfHostedActRuntime.IsCactbotOverlayName(SelectedOverlayTemplate))
            {
                SelectedCactbotOverlay =
                    SelfHostedActRuntime.NormalizeCactbotOverlayName(SelectedOverlayTemplate);
                SelectedOverlayTemplate = "Kagerou";
            }

            Version = 5;
            changed = true;
        }
        if (Version < 6)
        {
            OverlayWindows ??= new Dictionary<string, HtmlOverlayWindowSettings>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var (name, settings) in OverlayWindows)
            {
                if (!SelfHostedActRuntime.IsCactbotOverlayName(name))
                {
                    continue;
                }

                var normalizedName = SelfHostedActRuntime.NormalizeCactbotOverlayName(name);
                var isCombined = string.Equals(
                    normalizedName,
                    SelfHostedActRuntime.CactbotOverlayName,
                    StringComparison.OrdinalIgnoreCase);
                var hasUsageEvidence = settings.HasBeenOpened ||
                                       settings.OpenOnStartup ||
                                       !string.IsNullOrWhiteSpace(settings.SourceUrl) ||
                                       settings.Left is not null ||
                                       settings.Top is not null ||
                                       settings.Width is not null ||
                                       settings.Height is not null ||
                                       Math.Abs(settings.ZoomFactor - 1.0f) > 0.0001f ||
                                       !settings.IsClickThrough ||
                                       !settings.IsLocked;
                if (isCombined || hasUsageEvidence)
                {
                    settings.HasBeenOpened = true;
                }
            }

            Version = 6;
            changed = true;
        }
        if (Version < 7)
        {
            DisabledActPluginIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DisabledActPluginIds.Add("silverdasher");
            Version = 7;
            changed = true;
        }
        if (Version < 8)
        {
            // Existing unknown plugins remain disabled until their full-trust Host consent is explicit.
            TrustedGenericActPluginIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pluginId in ActPluginPermissions.Keys.Where(
                         pluginId => !ActPluginPackageInstaller.IsSpecializedPluginId(pluginId)))
            {
                DisabledActPluginIds.Add(pluginId);
            }

            Version = 8;
            changed = true;
        }
        if (Version < 9)
        {
            // Debug mode historically implied parity capture. Make the expensive
            // research recorder an explicit opt-in without changing other diagnostics.
            EnableFflogsParityRecorder = false;
            Version = 9;
            changed = true;
        }
        if (Version < 10)
        {
            // Existing users keep the classic meter while the new visibility policy starts
            // enabled exactly like a fresh install; simplified mode remains opt-in.
            HideHtmlOverlaysWhenGameUnfocused = true;
            OverlayFusion = new GameUiFusionSettings();
            SimplifiedModeEnabled = false;
            Version = 10;
            changed = true;
        }
        if (Version < 11)
        {
            // Existing installations inherit detection instead of being silently pinned to
            // the CN behavior that older builds happened to expose.
            GameRegionMode = GameRegionMode.Auto;
            Version = 11;
            changed = true;
        }
        if (Version < 12)
        {
            changed |= Meter.MigrateIndependentWindows();
            changed |= Meter.NormalizeCustomization();
            Version = 12;
            changed = true;
        }
        if (Version < 13)
        {
            // Job and name describe one player identity. Keeping them independently
            // configurable created incomplete rows and duplicated editor slots.
            changed |= Meter.MigratePlayerIdentitySlots();
            changed |= Meter.NormalizeCustomization();
            Version = 13;
            changed = true;
        }
        if (Version < 14)
        {
            changed |= Meter.NormalizeCustomization();
            changed |= Meter.MigrateMeterFeedbackLayout();
            changed |= Meter.NormalizeCustomization();
            Version = 14;
            changed = true;
        }
        if (Version < 15)
        {
            changed |= Meter.MigrateIndependentRoleSplitSlots();
            changed |= Meter.NormalizeCustomization();
            Version = 15;
            changed = true;
        }
        if (Version < 16)
        {
            changed |= Meter.MigrateIndependentRoleSplitWindows();
            changed |= Meter.NormalizeCustomization();
            Version = 16;
            changed = true;
        }

        if (Version < 17)
        {
            // Horizontal previously ignored its stored opacity and always drew
            // transparently. Preserve that appearance until the user opts in.
            Meter.HorizontalWindow.BackgroundOpacity = 0;
            Version = 17;
            changed = true;
        }

        if (Version < 18)
        {
            // People upgrading from 0.4 get the 1.0 tour once; fresh installs start at 18.
            ShowNewVersionTour = true;
            Version = 18;
            changed = true;
        }

        if (Version < 19)
        {
            // "Everyone" was the untouched default until 1.0.0.7, so a stored value says nothing
            // about intent; it moves to Auto once. Only a meter set to follow the parse scope
            // shows that the player wants everyone parsed, and keeps it.
            if (ParserScope == ParserScope.All && Meter.DisplayScope != MeterDisplayScope.ParserScope)
            {
                ParserScope = ParserScope.Auto;
            }
            Version = 19;
            changed = true;
        }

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
        ActPluginDirectory = string.Empty;
        UiLanguage = "zh-CN";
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
        LauncherButtonSize = 80;
        LauncherPositionX = 80;
        LauncherPositionY = 160;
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
        ActPluginDirectory = snapshot.ActPluginDirectory;
        UiLanguage = snapshot.UiLanguage;
        GameRegionMode = snapshot.GameRegionMode;
        ParserScope = snapshot.ParserScope;
        ParserCaptureMode = Day0ParserPolicy.Normalize(snapshot.ParserCaptureMode);
        LastDay0HookNoticeGameVersion = snapshot.LastDay0HookNoticeGameVersion ?? string.Empty;
        // Restoring a backup made before the player confirmed it must not show the message again.
        if (!string.IsNullOrEmpty(snapshot.AcknowledgedAnnouncementId))
            AcknowledgedAnnouncementId = snapshot.AcknowledgedAnnouncementId;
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
