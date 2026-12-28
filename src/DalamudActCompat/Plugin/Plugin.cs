using Dalamud.Game.Command;
using DalamudActCompat.Ai;
using DalamudActCompat.Audio;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Textures;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudActCompat.Core.Interfaces;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Compatibility.PluginHost;
using DalamudActCompat.Compatibility.Cactbot;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Core.State;
using DalamudActCompat.Encounters;
using DalamudActCompat.Fflogs;
using DalamudActCompat.Fflogs.Upload;
using DalamudActCompat.Infrastructure;
using DalamudActCompat.Infrastructure.Diagnostics;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Infrastructure.Ipc;
using DalamudActCompat.Infrastructure.Logging;
using DalamudActCompat.Infrastructure.Processes;
using DalamudActCompat.Infrastructure.Resources;
using DalamudActCompat.Infrastructure.Storage;
using DalamudActCompat.Meter;
using DalamudActCompat.Overlay;
using DalamudActCompat.Parser;
using DalamudActCompat.Quality;
using DalamudActCompat.Protocol;
using DalamudActCompat.UI;
using System.Threading.Channels;
using System.Numerics;
using NativeGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using NativeFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace DalamudActCompat.Plugin;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/actcompat";
    private const uint MatchaWorldChangedIconId = 61835;
    private const uint MatchaDutyEnteredIconId = 61832;
    private static readonly TimeSpan CloudAutoSyncRetryDelay = TimeSpan.FromMinutes(10);

    internal static bool IsDutyPartyWiped(
        bool boundByDuty,
        bool localPlayerUnconscious,
        bool anyPartyMemberAlive)
        => boundByDuty && localPlayerUnconscious && !anyPartyMemberAlive;

    private readonly PluginServices services;
    private readonly string clientLanguageName;
    private readonly byte? nativeClientLanguageCode;
    private readonly WindowSystem windowSystem = new("DalamudActCompat");
    // Meters own their colors/opacity. Keep their old ID namespace so separating
    // them from the management skin does not reset saved positions or sizes.
    private readonly WindowSystem meterWindowSystem = new("DalamudActCompat");
    private readonly PluginConfiguration configuration;
    private readonly PluginPaths paths;
    private readonly PluginLogger logger;
    private readonly LiquidGlassRenderer liquidGlass;
    private readonly Func<bool> almondPluginRunning;
    private readonly Func<bool> eorzeaUiRunning;
    private readonly ISharedImmediateTexture[] keepAliveTextures;
    private readonly ResourcePackManager resourcePackManager;
    private readonly UiText text;
    private readonly EncounterStateStore stateStore;
    private readonly IParserEngine parserEngine;
    private readonly IinactAdapter parserAdapter;
    private readonly SelfHostedActRuntime actRuntime;
    private readonly EncounterService encounterService;
    private readonly ProgressionStore progressionStore;
    private readonly ProgressionTracker progressionTracker;
    private readonly ScenePresetController scenePresets;
    private bool scenePresetFailureLogged;
    private readonly PluginLifecycle lifecycle;
    private readonly MeterService meterService;
    private readonly GameChatExportSender chatExportSender;
    private readonly LogReplayController logReplayController;
    private readonly MeterWindow meterWindow;
    private readonly HorizontalMeterWindow horizontalMeterWindow;
    private readonly RoleSplitMeterWindow roleSplitDamageWindow;
    private readonly RoleSplitMeterWindow roleSplitHealerWindow;
    private readonly MeterStyleEditorWindow meterStyleEditorWindow;
    private readonly CombatDetailWindow combatDetailWindow;
    private readonly SimplifiedHomeWindow simplifiedHomeWindow;
    private readonly FflogsEstimateService fflogsEstimateService;
    private readonly FflogsUploadService fflogsUploadService;
    private readonly ZoneNameLocalizer zoneNameLocalizer;
    private readonly EncounterModeStateProvider encounterModeStateProvider;
    private readonly ControlCenterWindow settingsWindow;
    private readonly HelpWindow helpWindow;
    private readonly SearchWindow searchWindow;
    private readonly SearchIpc searchIpc;
    private readonly CalloutIpc calloutIpc;
    private readonly FeedbackWindow feedbackWindow;
    private readonly SearchHotkey searchHotkey;
    private readonly StatusWindow statusWindow;
    private readonly HostMemoryProtectionNotices memoryProtectionNotices = new();
    private readonly LauncherWindow launcherWindow;
    private readonly CoreResourceDownloadWindow coreResourceDownloadWindow;
    private readonly ThirdPartyPluginNoticeWindow thirdPartyPluginNoticeWindow;
    private readonly CloudBanNoticeWindow cloudBanNoticeWindow;
    private readonly Day0HookNoticeWindow day0HookNoticeWindow;
    private readonly ProjectAnnouncementWindow projectAnnouncementWindow;
    private volatile string? shownDay0NoticeGameVersion;
    private readonly CloudRoleNotice cloudAdministratorNotice;
    private readonly CloudRoleNotice cloudSponsorNotice;
    private readonly FactoryResetService factoryResetService;
    private readonly FactoryResetOperationCoordinator factoryResetOperations;
    private readonly AccountClient accountClient;
    private readonly AccountBackups accountBackups;
    private readonly FriendsUiManager friendsUi;
    private readonly DalamudActCompat.HuntIntel.HuntIntelFeature huntIntel;
    private readonly DalamudActCompat.HuntIntel.HuntGameMessages huntMessages;
    private readonly HuntIntelWindow huntIntelWindow;
    private readonly HuntGuideWindow huntGuideWindow;
    private bool huntGuideAsked;
    private readonly FriendsNotificationSound friendsNotificationSound;
    private readonly NativeAudioManager nativeAudioManager;
    private readonly FriendDutySnapshotProvider friendDutyProvider;
    private long nextFriendDutyCheck;
    private readonly CloudOperationGuard cloudOperationGuard = new();
    private readonly ActPluginPackageInstaller packageInstaller;
    private readonly BundledActPluginManager bundledPluginManager;
    private readonly BundledActPluginUpdateChecker bundledPluginUpdateChecker;
    private readonly CactbotPackageInstaller cactbotInstaller;
    // DACT's own picker for files and folders (Dalamud's kept its own look in every skin).
    private DactFilePicker filePicker = null!;
    private readonly CancellationTokenSource bundledUpdateCancellation = new();
    private readonly SemaphoreSlim bundledUpdateCheckLock = new(1, 1);
    private readonly CancellationTokenSource cactbotOperationCancellation = new();
    private readonly CancellationTokenSource cloudOperationCancellation = new();
    private const long FflogsUploadStartupWaitMs = 5 * 60_000;
    private readonly CancellationTokenSource fflogsUploadStartupCancellation = new();
    private readonly object cactbotTaskLock = new();
    private readonly object cactbotStatusLock = new();
    private readonly SemaphoreSlim cactbotFileOperationGate = new(1, 1);
    private readonly HashSet<Task> cactbotTasks = [];
    private readonly ActHostSupervisor hostSupervisor;
    private readonly ActHostSupervisor matchaHostSupervisor;
    private readonly ActHostSupervisor genericHostSupervisor;
    private readonly ISharedImmediateTexture matchaWorldChangedIcon;
    private readonly ISharedImmediateTexture matchaDutyEnteredIcon;
    private readonly SemaphoreSlim hostTopologyLock = new(1, 1);
    private string hostTopologyOwner = "none";
    private readonly object permissionSnapshotLock = new();
    private readonly object pluginInstallStatusLock = new();
    private string? activeHostPermissionFingerprint;
    private string? activeMatchaPermissionFingerprint;
    private string? activeGenericPermissionFingerprint;
    private ThirdPartyPluginInstallStatus pluginInstallStatus = new(
        ThirdPartyPluginInstallState.Idle);
    private int silverDasherEventsEnabled;
    private int matchaEventsEnabled;
    private readonly PictoActOverlayService pictoActOverlay;
    private readonly InGameOverlayRenderer inGameOverlayRenderer;
    private GameUiFusionDecision lastFusionDecision = GameUiFusionDecision.Visible;
    private readonly HtmlOverlayHotkeyService overlayHotkeys;
    private readonly OverlayHotkeyEditor overlayHotkeyEditor;
    private readonly TriggernometryNativeBridgeService triggernometryNativeBridge;
    private readonly IObjectTable objectTable;
    private readonly IPartyList partyList;
    private readonly IPlayerState playerState;
    private readonly IGameGui gameGui;
    private readonly UltimateClearState ultimateClearState;
    private readonly Channel<HostCommandInvocation> hostCommandQueue =
        Channel.CreateBounded<HostCommandInvocation>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });
    private readonly CancellationTokenSource hostCommandCancellation = new();
    private readonly Task hostCommandWorker;
    private readonly CancellationTokenSource independentHostStartupCancellation = new();
    private Task independentHostStartupTask = Task.CompletedTask;
    private Task bundledActPluginInitializationTask = Task.CompletedTask;
    private bool bundledActResourcesAvailableAtStartup;
    private bool hostResourcesAvailableAtStartup;
    private readonly object resourcePackOperationLock = new();
    private CancellationTokenSource? bundledActResourceAttemptCancellation;
    private CancellationTokenSource? hostResourceAttemptCancellation;
    private ResourcePackOperationStatus bundledActResourceStatus =
        ResourcePackOperationStatus.Unavailable();
    private ResourcePackOperationStatus hostResourceStatus =
        ResourcePackOperationStatus.Unavailable();
    private readonly object backgroundOperationLock = new();
    private readonly List<Task> backgroundOperations = [];
    private bool backgroundOperationShutdownStarted;
    private DateTimeOffset nextHostEntitySnapshotAt;
    private DateTimeOffset nextHostEntityDeltaAt;
    private readonly HostEntityEpochClock hostEntityEpochClock = new();
    private DateTimeOffset nextHostEntitySnapshotFailureLogAt;
    private HostFfxivEntitySnapshot? hostEntitySnapshotBaseline;
    private Dictionary<uint, HostFfxivCombatant>? hostEntityBaselineById;
    private readonly Dictionary<uint, int> hostEntityPartyTypesBuffer = new(24);
    private readonly HashSet<uint> hostEntitySeenIdsBuffer = new(256);
    private IReadOnlyList<ActPlayerIdentity> playerIdentitySnapshot = [];
    private IReadOnlyList<ActPlayerIdentity> observedPlayerIdentitySnapshot = [];
    // Environment.TickCount64 until which replay-blocked Host commands are refused.
    private long replayHostGuardUntil;
    private ActPlayerPose? localPlayerPoseSnapshot;
    private HostPostNamazuHeading? pendingPostNamazuHeading;
    private CactbotOperationStatus cactbotOperationStatus = new(CactbotOperationState.Idle);
    private Task? cactbotShutdownTask;
    private bool cactbotShutdownStarted;
    private int cactbotCancellationDisposed;
    private DateTimeOffset nextForegroundCheckAt;
    private bool htmlOverlaySuppressionApplied;
    private SimplifiedWindowSnapshot? simplifiedWindowSnapshot;
    private readonly object cloudBanLock = new();
    private CloudBanNotice? enforcedCloudBan;
    private Task cloudBanEnforcementTask = Task.CompletedTask;
    private TaskCompletionSource<bool>? cloudBanParserStopCompletion;
    private int cloudBanParserStopPending;
    private int cloudAccessBlocked;
    private int cloudBanLifted;
    private int pluginInitialized;
    private int pluginDisposing;
    private readonly object cloudRuntimeCancellationLock = new();
    private readonly SemaphoreSlim cloudRuntimeTransitionGate = new(1, 1);
    private CancellationTokenSource? cloudRuntimeCancellation;
    // Cached authentication is restored asynchronously. Treat the initial signed-out
    // snapshot as already observed so normal game startup does not look like a logout.
    private int observedCloudAuthenticationState;
    private readonly DiscordBindingNotifications discordBindingNotifications = new();
    private readonly RememberedUsername rememberedUsername;
    private IActiveNotification? discordBindingNotification;
    private int cloudRuntimeAuthorized;
    private bool cloudRuntimeInitialized;
    private Task cloudRuntimeTransitionTask = Task.CompletedTask;
    private int bundledAutoUpdateCheckStarted;
    private long cloudAutoSyncDueUtcTicks;
    private int cloudAutoSyncRunning;
    private int cloudStartupSyncRequested;
    private int combatLogDirectoryChangeInProgress;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IPluginLog log,
        IClientState clientState,
        IPlayerState playerState,
        IDataManager dataManager,
        IChatGui chatGui,
        IFramework framework,
        ICondition condition,
        IGameInteropProvider gameInteropProvider,
        ISigScanner sigScanner,
        IGameGui gameGui,
        INotificationManager notificationManager,
        IPartyList partyList,
        IObjectTable objectTable,
        ITextureProvider textureProvider,
        IDutyState dutyState,
        IFateTable fateTable,
        IAetheryteList aetheryteList)
    {
        this.objectTable = objectTable;
        this.partyList = partyList;
        this.playerState = playerState;
        this.gameGui = gameGui;
        services = new PluginServices(
            pluginInterface,
            commandManager,
            log,
            clientState,
            dataManager,
            chatGui,
            framework,
            condition,
            gameInteropProvider,
            notificationManager);
        // Client language is fixed for this plugin lifetime. Capturing the primitive name
        // keeps parser/FFLogs worker callbacks from reading a Dalamud service off-thread.
        clientLanguageName = dataManager.Language.ToString();
        nativeClientLanguageCode = ReadNativeClientLanguageCode(log);
        pictoActOverlay = new PictoActOverlayService(
            gameGui,
            sigScanner,
            gameInteropProvider,
            log,
            objectTable);
        triggernometryNativeBridge = new TriggernometryNativeBridgeService(
            sigScanner,
            gameInteropProvider,
            objectTable,
            log);
        var localDeathWhilePartyContinues = () =>
            condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Unconscious] &&
            condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty] &&
            partyList.Count > 1 &&
            partyList.Any(member => member.CurrentHP > 0);
        var dutyPartyWiped = () =>
            condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty] &&
            condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Unconscious] &&
            IsDutyPartyWiped(
                boundByDuty: true,
                localPlayerUnconscious: true,
                anyPartyMemberAlive: partyList.Any(static member => member.CurrentHP > 0));
        encounterModeStateProvider = new EncounterModeStateProvider(
            dataManager,
            clientState,
            condition,
            dutyPartyWiped,
            log);
        configuration = pluginInterface.GetPluginConfig() as PluginConfiguration ?? new PluginConfiguration();
        var configurationChanged = configuration.ApplyMigrations();
        configuration.Meter.SortMode = MeterSortModeOptions.Normalize(
            configuration.Meter.SortMode);
        logger = new PluginLogger(log);
        paths = new PluginPaths(pluginInterface, configuration.ActPluginDirectory);
        paths.EnsureCreated();
        // Cloud versions are filed per game region. Until the native client code has been read
        // (and unless the player chose a region by hand) the region counts as unknown, so an
        // early request can never file a CN client's version under the international region.
        CloudBackupRegions.Provider = () =>
        {
            var selection = ResolveGameRegionSelection();
            if (!selection.IsManualOverride && !selection.HasDetectedRegion) return null;
            return CloudBackupRegions.Code(selection.EffectiveRegion);
        };
        // Sign-in, friends and cloud backup live in a separate program (docs/account-program.md).
        // It starts at the end of this constructor, once everything that listens to it exists.
        var accountPackageDirectory = Path.Combine(
            pluginInterface.AssemblyLocation.Directory?.FullName ?? AppContext.BaseDirectory, "account");
        var pluginSignature = AccountPackage.ReadPluginSignature(accountPackageDirectory);
        accountClient = new AccountClient(
            () => AccountPackage.Read(accountPackageDirectory).Install(AccountPackage.DefaultInstallRoot),
            () => new AccountHello(AccountHello.CurrentPluginVersion, CloudBackupRegions.Current,
                paths.ConfigDirectory, paths.CloudRollbackDirectory,
                pluginInterface.AssemblyLocation.FullName, pluginSignature),
            logger);
        rememberedUsername = new RememberedUsername(Path.Combine(paths.ConfigDirectory, RememberedUsername.FileName),
            error => logger.Warning($"The remembered username could not be read or saved. {error.Message}"));
        accountBackups = new AccountBackups(accountClient, new PortableConfigurationBackupService(), paths.ConfigDirectory);
        var configuredLogDirectory = string.IsNullOrWhiteSpace(configuration.LogDirectory)
            ? paths.CombatLogDirectory
            : configuration.LogDirectory;
        try
        {
            configuredLogDirectory = NormalizeCombatLogDirectory(configuredLogDirectory);
        }
        catch (Exception ex) when (IsCombatLogDirectoryException(ex))
        {
            logger.Warning(
                $"Configured FFLogs upload log directory is invalid; using the default directory. {ex.Message}");
            configuredLogDirectory = paths.CombatLogDirectory;
        }
        if (!string.Equals(configuration.LogDirectory, configuredLogDirectory, StringComparison.Ordinal))
        {
            configuration.LogDirectory = configuredLogDirectory;
            configurationChanged = true;
        }
        if (configurationChanged)
        {
            pluginInterface.SavePluginConfig(configuration);
        }

        var pluginAssemblyDirectory = pluginInterface.AssemblyLocation.Directory!.FullName;
        resourcePackManager = new ResourcePackManager(
            pluginAssemblyDirectory,
            paths.ResourcePackCacheDirectory,
            logger);
        var hasBundledActPluginResources = resourcePackManager.TryResolveAvailableDirectory(
            "act-plugins",
            BundledActPluginManager.DirectoryName,
            out var bundledActPluginDirectory);
        // The Host must match this plugin exactly; an older version's Host pack is never used
        // (see ResourcePackManager.ResolveDirectoryAsync). Without one the download starts and
        // a failure opens the core-resource dialog instead of running a mismatched Host.
        var hasPackagedHostResources = resourcePackManager.TryResolveAvailableDirectory(
            "host",
            "host",
            out var packagedHostDirectory,
            allowPreviousVersion: false);
        hostResourcesAvailableAtStartup = hasPackagedHostResources;
        bundledActResourceStatus = hasBundledActPluginResources
            ? ResourcePackOperationStatus.Ready()
            : ResourcePackOperationStatus.Downloading();
        hostResourceStatus = hasPackagedHostResources
            ? ResourcePackOperationStatus.Ready()
            : ResourcePackOperationStatus.Downloading();

        packageInstaller = new ActPluginPackageInstaller(paths);
        bundledPluginManager = new BundledActPluginManager(
            typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "unknown",
            packageInstaller,
            configuration);
        if (hasBundledActPluginResources)
        {
            try
            {
                bundledPluginManager.LoadBundle(bundledActPluginDirectory);
            }
            catch (Exception ex)
            {
                // A broken optional bundle must not turn a usable parser/UI into a failed plugin load.
                logger.Error(ex, "Cached bundled ACT plugin resources are invalid; extensions remain unavailable while the pack is repaired in the background.");
                hasBundledActPluginResources = false;
            }
        }
        bundledActResourcesAvailableAtStartup = hasBundledActPluginResources;
        bundledPluginUpdateChecker = new BundledActPluginUpdateChecker(
            paths.BundledPluginUpdateCacheDirectory,
            describeFailure: DescribeUpdateSourceFailure);
        stateStore = new EncounterStateStore();
        var disabledUntrustedPlugin = false;
        foreach (var installed in packageInstaller.Discover(configuration.DisabledActPluginIds))
        {
            if (ActPluginPackageInstaller.RequiresManualAuthorization(installed.Manifest) &&
                !configuration.TrustedGenericActPluginIds.Contains(installed.Manifest.Id))
            {
                disabledUntrustedPlugin |= configuration.DisabledActPluginIds.Add(
                    installed.Manifest.Id);
            }
        }
        if (disabledUntrustedPlugin)
        {
            // Old arbitrary manifests predate full-trust consent and must re-enter through the new review card.
            pluginInterface.SavePluginConfig(configuration);
        }

        var hostIpcClient = new HostIpcClient(
            stateStore,
            logger,
            BuildHostPermissionSnapshot,
            GetHostGameContext);
        hostSupervisor = new ActHostSupervisor(
            paths.HostDirectory,
            paths.ActPluginDirectory,
            paths.ConfigDirectory,
            hostIpcClient,
            logger,
            () => Volatile.Read(ref silverDasherEventsEnabled) == 1,
            enableMemoryProtection: true,
            packagedHostDirectory: hasPackagedHostResources ? packagedHostDirectory : null,
            pluginDirectoryProvider: () => paths.ActPluginDirectory,
            entityEpochClock: hostEntityEpochClock,
            sharedAssemblyDirectory: pluginAssemblyDirectory);
        // AI 助手 requests leave from a separate Host process so accelerators that capture the
        // game process (NetEase UU) do not tunnel them into an unsupported region.
        AiClient.Relay = new AiRelay(hostSupervisor.PrepareExecutable, logger);
        hostSupervisor.CommandRequested += OnHostCommandRequested;
        hostSupervisor.PostNamazuHeadingRequested += OnPostNamazuHeadingRequested;
        hostSupervisor.SilverDasherNotificationRequested += OnSilverDasherNotificationRequested;
        var matchaIpcClient = new HostIpcClient(
            stateStore,
            logger,
            BuildMatchaHostPermissionSnapshot,
            GetHostGameContext);
        matchaHostSupervisor = new ActHostSupervisor(
            paths.HostDirectory,
            paths.ActPluginDirectory,
            paths.ConfigDirectory,
            matchaIpcClient,
            logger,
            matchaEventsEnabled: () => Volatile.Read(ref matchaEventsEnabled) == 1,
            packagedHostDirectory: hasPackagedHostResources ? packagedHostDirectory : null,
            pluginDirectoryProvider: () => paths.ActPluginDirectory,
            sharedAssemblyDirectory: pluginAssemblyDirectory);
        matchaHostSupervisor.MatchaNotificationRequested += OnMatchaNotificationRequested;
        matchaHostSupervisor.MatchaLogLineRequested += OnMatchaLogLineRequested;
        matchaHostSupervisor.MatchaTtsRequested += OnMatchaTtsRequested;
        var genericIpcClient = new HostIpcClient(
            stateStore,
            logger,
            BuildGenericHostPermissionSnapshot,
            GetHostGameContext,
            ResolveActiveCombatLogDirectory,
            expectedTtsSource: "generic");
        genericHostSupervisor = new ActHostSupervisor(
            paths.HostDirectory,
            paths.ActPluginDirectory,
            paths.ConfigDirectory,
            genericIpcClient,
            logger,
            packagedHostDirectory: hasPackagedHostResources ? packagedHostDirectory : null,
            pluginDirectoryProvider: () => paths.ActPluginDirectory,
            sharedAssemblyDirectory: pluginAssemblyDirectory);
        genericHostSupervisor.MatchaTtsRequested += OnGenericTtsRequested;
        hostCommandWorker = Task.Run(
            () => RunHostCommandBrokerAsync(hostCommandCancellation.Token),
            CancellationToken.None);
        var jsonStore = new JsonFileStore();
        var repository = new EncounterRepository(jsonStore, paths);
        encounterService = new EncounterService(
            repository,
            stateStore,
            configuration,
            logger,
            paths,
            ResolveCombatLogDirectory);
        zoneNameLocalizer = new ZoneNameLocalizer(dataManager, log);
        // 战斗记录 · 开荒进度 keeps its own file; a failed load just starts an empty progression.
        var bossNames = dataManager.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>();
        var highEndTerritories = HighEndDuties.Territories(dataManager.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>());
        progressionStore = new ProgressionStore(jsonStore, paths.ProgressionFile,
            pull => FflogsPhases.Restore(pull, id => bossNames.GetRowOrDefault(id)?.Singular.ExtractText()),
            pull => highEndTerritories.Contains(pull.TerritoryId));
        _ = progressionStore.LoadAsync(CancellationToken.None).ContinueWith(
            task => log.Warning(task.Exception!, "Progression history could not be loaded."),
            TaskContinuationOptions.OnlyOnFaulted);
        progressionTracker = new ProgressionTracker(
            framework, dutyState, condition, clientState, objectTable, partyList, dataManager,
            progressionStore, highEndTerritories, zoneNameLocalizer.Localize, log);
        fflogsEstimateService = new FflogsEstimateService(
            () => configuration.Fflogs,
            paths.FflogsCacheFile,
            logger,
            () => ResolveGameRegionSelection().EffectiveRegion == HostGameRegion.Chinese);
        fflogsUploadService = new FflogsUploadService(
            logger,
            hostSupervisor.PrepareExecutable,
            paths.FflogsUploadCredentialFile,
            paths.FflogsParserCacheDirectory,
            (cancellationToken, reportPercent) =>
                FflogsUploadEngineFiles.ResolveAsync(resourcePackManager, cancellationToken, reportPercent),
            getCaptureStatus: () => actRuntime?.CaptureStatus ?? ParserCaptureStatus.Inactive());
        actRuntime = new SelfHostedActRuntime(
            pluginInterface,
            log,
            dataManager,
            () => ResolveGameRegionSelection().EffectiveRegion == HostGameRegion.Chinese,
            // ACT publishes encounters from worker threads, so resolve the local name from the
            // immutable identity snapshot instead of reading IPlayerState in that callback.
            () => Volatile.Read(ref playerIdentitySnapshot)
                .FirstOrDefault(static identity => identity.IsLocalPlayer)?.Name ?? string.Empty,
            () => Volatile.Read(ref playerIdentitySnapshot),
            () => Volatile.Read(ref localPlayerPoseSnapshot),
            chatGui,
            framework,
            condition,
            encounterModeStateProvider.Read,
            gameInteropProvider,
            sigScanner,
            notificationManager,
            name => objectTable
                .FirstOrDefault(gameObject =>
                    gameObject.EntityId != 0 &&
                    string.Equals(
                        gameObject.Name.TextValue,
                        name,
                        StringComparison.OrdinalIgnoreCase))
                ?.EntityId,
            localDeathWhilePartyContinues,
            configuration.GetOverlayWindowSettings,
            configuration.GetOverlayWindowSettingsSnapshot,
            () => _ = framework.RunOnFrameworkThread(SaveConfiguration),
            () => configuration.DebugMode,
            () => configuration.EnableFflogsParityRecorder,
            configuration.IsActCapabilityAllowed,
            () => configuration.ParserScope,
            () => Volatile.Read(ref observedPlayerIdentitySnapshot),
            () => new(configuration.EncounterResetMode, configuration.EncounterResetSeconds),
            zoneNameLocalizer.LocalizeAsAct,
            () => configuration.ParserCaptureMode,
            () => configuration.OverlayFusion);
        nativeAudioManager = new NativeAudioManager(
            () => configuration.Audio,
            new EdgeTtsDalamudClient(pluginInterface, commandManager),
            (speechText, source, speedPercent) => hostSupervisor.RequestTts(speechText, source, speedPercent),
            IsFoxTtsAvailableInSharedHost,
            Path.Combine(paths.ConfigDirectory, "AudioCache", "EdgeTTS"),
            logger,
            () => configuration.UiLanguage);
        actRuntime.ConfigureExternalPluginBridges(
            text => nativeAudioManager.Speak(text, "game-side-act"),
            (action, payload) => hostSupervisor.InvokePluginAction(
                "postnamazu",
                "overlay",
                new Dictionary<string, string>
                {
                    ["command"] = action,
                    ["payload"] = payload,
                }),
            (file, volume) => nativeAudioManager.PlaySoundFile(file, volume, "game-side-act"));
        actRuntime.RawLogLineReceived += OnRawLogLineForHost;
        actRuntime.ReplayLogLineForHost += OnReplayLogLineForHost;
        actRuntime.ZoneChanged += OnZoneChangedForHost;
        actRuntime.NetworkReceived += OnNetworkReceivedForHost;
        actRuntime.NetworkSent += OnNetworkSentForMatchaHost;
        actRuntime.PluginCombatStateChanged += OnEncounterChangedForHost;
        actRuntime.CaptureStatusChanged += OnParserCaptureStatusChanged;
        framework.Update += OnFrameworkUpdateForHost;
        parserAdapter = new IinactAdapter(
            actRuntime,
            logger,
            stateStore,
            encounterService,
            ResolveCombatLogDirectory,
            framework,
            encounterModeStateProvider.Read,
            // Every start and restart goes through this one question, so nothing brings the parser
            // back behind the player's back: not a log folder change, a plugin update or a restore.
            () => configuration.EnableParsing && configuration.EmbeddedPlugins.FfxivActPluginEnabled,
            () => configuration.EmbeddedPlugins.OverlayPluginEnabled,
            fflogsEstimateService.CaptureAvailableEstimates,
            () => new(configuration.EncounterResetMode, configuration.EncounterResetSeconds));
        parserEngine = new ParserEngine(parserAdapter);
        meterService = new MeterService(stateStore, () => configuration.Meter, () => configuration.ParserScope);
        chatExportSender = new GameChatExportSender(framework, logger);
        logReplayController = new LogReplayController(
            actRuntime.DispatchReplayLogLine,
            snapshot => meterService.PinExternalEncounter(ActEncounterMapper.Map(snapshot), isReplay: true),
            meterService.ClearReplayEncounter,
            id => dataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(id)?.Name.ToString(),
            actRuntime.RestoreLiveOverlayState);

        text = new UiText(configuration);
        DactTheme.GameAssets = new GameSkinAssets(textureProvider, dataManager);
        DactTheme.UltimateAssets = new UltimateSkinAssets(icon =>
            textureProvider.GetFromGameIcon(new GameIconLookup(icon)).TryGetWrap(out var wrap, out _) ? wrap : null);
        ultimateClearState = new UltimateClearState(clientState, playerState);
        SkinCatalog.UltimateUnlocked = () => accountClient.Snapshot is { IsSignedIn: true, ActiveBan: null, UltimateSkinsUnlocked: true };
        liquidGlass = new LiquidGlassRenderer(error => logger.Error(error, "Liquid glass rendering failed; using the fallback surface."));
        DactTheme.GlassRenderer = liquidGlass;
        DactTheme.PlayerStyle = Dalamud.Interface.Style.StyleModel.GetConfiguredStyle;
        almondPluginRunning = new RunningPluginWatch(services.PluginInterface, AlmondPluginDetector.IsAlmond).Running;
        eorzeaUiRunning = new RunningPluginWatch(services.PluginInterface, plugin => plugin.InternalName == "EorzeaUi").Running;
        inGameOverlayRenderer = new InGameOverlayRenderer(textureProvider, text, SaveConfiguration, log);
        GameUiFusionPolicy.SyncDalamudUiHideFlags(pluginInterface.UiBuilder, configuration.OverlayFusion);
        var assetDirectory = Path.Combine(
            pluginInterface.AssemblyLocation.Directory!.FullName,
            "Assets");
        var logoTexture = textureProvider.GetFromFile(
            Path.Combine(assetDirectory, "dact-logo.png"));
        var administratorIcon = textureProvider.GetFromFile(Path.Combine(assetDirectory, "Icons", "Player26_Icon.png"));
        var sponsorIcon = textureProvider.GetFromFile(Path.Combine(assetDirectory, "Icons", "SponsorCrown.png"));
        keepAliveTextures = [logoTexture, administratorIcon, sponsorIcon];
        var knitTexture = textureProvider.GetFromFile(Path.Combine(assetDirectory, "knit-skin.png"));
        KnitSkin.Source = () => knitTexture.GetWrapOrDefault();
        var vaporLogoTexture = textureProvider.GetFromFile(Path.Combine(assetDirectory, "vapor-logo.png"));
        VaporMacSkin.LogoSource = () => vaporLogoTexture.GetWrapOrDefault();
        var jobIcons = new JobIconTextureSet(
            textureProvider,
            Path.Combine(assetDirectory, "JobIcons"));
        var combatQualitySnapshot = CombatQualitySnapshot.Load(
            Path.Combine(assetDirectory, "Quality", "combat-quality.json"),
            logger);
        var runningStatusIcon = textureProvider.GetFromFile(
            Path.Combine(assetDirectory, "StatusIcons", "CombatRunning.png"));
        var transitionStatusIcon = textureProvider.GetFromFile(
            Path.Combine(assetDirectory, "StatusIcons", "CombatTransition.png"));
        var endedStatusIcon = textureProvider.GetFromFile(
            Path.Combine(assetDirectory, "StatusIcons", "CombatEnded.png"));
        // These game icon IDs are the canonical source of the two user-selected images,
        // avoiding duplicate extracted assets while retaining Dalamud's texture lifecycle.
        matchaWorldChangedIcon = textureProvider.GetFromGameIcon(
            new GameIconLookup(MatchaWorldChangedIconId));
        matchaDutyEnteredIcon = textureProvider.GetFromGameIcon(
            new GameIconLookup(MatchaDutyEnteredIconId));
        combatDetailWindow = new CombatDetailWindow(
            meterService,
            configuration,
            text,
            logoTexture,
            zoneNameLocalizer.Localize,
            SaveConfiguration,
            SendEncounterSummaryToChat)
        {
            JobIcons = jobIcons,
        };
        meterWindow = new MeterWindow(
            meterService,
            fflogsEstimateService,
            configuration,
            text,
            jobIcons,
            runningStatusIcon,
            transitionStatusIcon,
            endedStatusIcon,
            zoneNameLocalizer.Localize,
            SaveConfiguration,
            (combatantId, tab) => combatDetailWindow.OpenForCombatant(combatantId, tab),
            SendEncounterSummaryToChat,
            () => settingsWindow?.OpenHistory(0));
        meterWindow.IsOpen = configuration.Meter.IsVisible;
        horizontalMeterWindow = new HorizontalMeterWindow(
            meterService,
            configuration,
            text,
            jobIcons,
            SaveConfiguration,
            (combatantId, tab) => combatDetailWindow.OpenForCombatant(combatantId, tab),
            zoneNameLocalizer.Localize,
            SendEncounterSummaryToChat,
            () => settingsWindow?.OpenHistory(0))
        {
            IsOpen = configuration.Meter.IsVisible,
        };
        roleSplitDamageWindow = new RoleSplitMeterWindow(
            meterService,
            configuration,
            text,
            meterWindow,
            SaveConfiguration,
            RoleSplitGroup.DamageTank,
            zoneNameLocalizer.Localize,
            SendEncounterSummaryToChat,
            () => settingsWindow?.OpenHistory(0))
        {
            IsOpen = configuration.Meter.IsVisible,
        };
        roleSplitHealerWindow = new RoleSplitMeterWindow(
            meterService,
            configuration,
            text,
            meterWindow,
            SaveConfiguration,
            RoleSplitGroup.Healer,
            zoneNameLocalizer.Localize,
            SendEncounterSummaryToChat,
            () => settingsWindow?.OpenHistory(0))
        {
            IsOpen = configuration.Meter.IsVisible,
        };
        meterStyleEditorWindow = new MeterStyleEditorWindow(
            configuration,
            logoTexture,
            meterWindow,
            horizontalMeterWindow,
            roleSplitDamageWindow,
            roleSplitHealerWindow,
            text,
            SaveConfiguration);
        factoryResetService = new FactoryResetService(
            parserEngine,
            paths,
            configuration,
            logger,
            SaveConfigurationForFactoryReset);
        factoryResetOperations = new FactoryResetOperationCoordinator(FactoryResetCoreAsync);
        cactbotInstaller = new CactbotPackageInstaller(
            paths,
            logger,
            warning => TryRunCactbotCompletion(
                CancellationToken.None,
                () => logger.Warning(warning)));
        thirdPartyPluginNoticeWindow = new ThirdPartyPluginNoticeWindow(
            bundledPluginManager.GetDisclosures,
            bundledPluginManager.GetPendingDisclosures,
            InstallBundledPluginsAsync,
            ShouldPromptForBundledPluginPermissions,
            ConfigureBundledPluginPermissions,
            ShouldOfferFoxTtsPro,
            CompleteBundledPluginSetup,
            logger,
            text,
            logoTexture);
        overlayHotkeys = new HtmlOverlayHotkeyService();
        overlayHotkeyEditor = new OverlayHotkeyEditor(overlayHotkeys);
        overlayHotkeys.Configure(configuration.OverlayWindows);
        statusWindow = new StatusWindow(
            parserEngine,
            text,
            logoTexture,
            () => hostSupervisor.Snapshot,
            () => matchaHostSupervisor.Snapshot,
            () => genericHostSupervisor.Snapshot,
            RestartHostFromUi,
            StopHostFromUi,
            hostSupervisor.IgnoreMemoryProtectionForCurrentSession,
            RestartMatchaHostFromUi,
            StopMatchaHostFromUi,
            RestartGenericHostFromUi,
            StopGenericHostFromUi);
        statusWindow.GetParserCaptureStatus = () => actRuntime.CaptureStatus;
        hostSupervisor.MemoryProtectionChanged += OnHostMemoryProtectionChanged;
        helpWindow = new HelpWindow(
            text,
            logoTexture,
            Path.Combine(assetDirectory, "Help"),
            path => textureProvider.GetFromFile(path),
            logger,
            () => OpenStatusWindow("help"),
            OpenLogDirectory,
            thirdPartyPluginNoticeWindow.OpenManualDisclosure);
        settingsWindow = new ControlCenterWindow(
            configuration,
            parserEngine,
            logger,
            text,
            fflogsEstimateService,
            fflogsUploadService,
            combatQualitySnapshot,
            () => stateStore.GetSnapshot().Current,
            logoTexture,
            () => helpWindow.IsOpen = true,
            SaveConfiguration,
            ApplyHistoryLimit,
            () => ApplyActPermissionChanges(),
            ResolveGameRegionSelection,
            SetGameRegionMode,
            SetSimplifiedMode,
            SetHideHtmlOverlaysWhenUnfocused,
            SetMeterVisible,
            OpenMeter,
            meterStyleEditorWindow.Open,
            () => statusWindow.IsOpen,
            value =>
            {
                if (value) OpenStatusWindow("control center");
                else statusWindow.IsOpen = false;
            },
            SelectPluginPackage,
            GetPluginInstallStatus,
            ApprovePendingGenericPlugin,
            DenyPendingGenericPlugin,
            RequestGenericPluginAuthorization,
            UninstallGenericActPlugin,
            DismissPluginInstallFailure,
            OpenPluginDirectory,
            thirdPartyPluginNoticeWindow.OpenManualDisclosure,
            () => StartBundledPluginUpdateCheck(openWindow: true),
            OpenLogDirectory,
            OpenCombatLogDirectory,
            ResolveCombatLogDirectory,
            SelectCombatLogDirectory,
            ResetCombatLogDirectory,
            ExportDiagnosticReport,
            () => packageInstaller.Discover(configuration.DisabledActPluginIds),
            OpenActPluginConfiguration,
            GetCompatibilityExtensionResourceStatus,
            StartCompatibilityExtensionResourceDownload,
            CancelCompatibilityExtensionResourceDownload,
            () => cactbotInstaller.IsInstalled,
            GetCactbotOperationStatus,
            SelectCactbotPackage,
            OpenCactbotOverlay,
            OpenCactbotSettings,
            () => actRuntime.OverlayTemplates,
            OpenHtmlOverlay,
            CloseHtmlOverlay,
            DeleteHtmlOverlay,
            StartFactoryReset,
            parserEngine.ResetCurrentEncounter,
            name => _ = actRuntime.ApplyOverlayWindowSettings(name),
            new CloudUiBridge(
                () => cloudOperationGuard.GetUiSnapshot(accountClient.Snapshot),
                request => StartAccountRequest(new AccountRequest
                {
                    Operation = AccountProtocol.Register,
                    Username = request.Username,
                    Password = request.Password,
                    ActivationKey = request.ActivationKey,
                    RememberLogin = request.RememberLogin,
                }),
                request => StartAccountRequest(new AccountRequest
                {
                    Operation = AccountProtocol.Login,
                    Username = request.Username,
                    Password = request.Password,
                    RecoveryKey = request.RecoveryKey,
                    RememberLogin = request.RememberLogin,
                }),
                request => StartAccountRequest(AccountPasswordChange.Request(request)),
                () => StartAccountRequest(new AccountRequest { Operation = AccountProtocol.Logout }),
                () =>
                {
                    accountBackups.ForgetPreview();
                    StartAccountRequest(new AccountRequest { Operation = AccountProtocol.RefreshBackups });
                },
                inviteeContact => StartAccountRequest(new AccountRequest
                    { Operation = AccountProtocol.CreateInvitation, Text = inviteeContact }),
                StartCloudUpload,
                backupId => StartCloudOperation(token => accountBackups.PreviewAsync(backupId, token)),
                StartCloudRestore,
                StartCloudRollback,
                () => StartAccountRequest(new AccountRequest { Operation = AccountProtocol.CreateDiscordCode }),
                accountClient.HasRecoveryKeyFor,
                () => StartAccountRequest(new AccountRequest { Operation = AccountProtocol.RefreshRecovery }),
                (deviceIds, all) => StartAccountRequest(new AccountRequest
                    { Operation = AccountProtocol.ResolveDeviceLimit, DeviceIds = deviceIds, SignOutAll = all }),
                accountClient.CancelDeviceLimit,
                () => accountBackups.RestorePreview,
                () => accountClient.Problem is not null,
                accountClient.Retry,
                request => RunAccountForm(token => accountClient.SendAsync(new AccountRequest
                    { Operation = AccountProtocol.ChangeUsername, Username = request.Username, Password = request.Password }, token)),
                rememberedUsername,
                request => RunAccountForm(token => AccountPasswordChange.RunAsync(request, next => accountClient.SendAsync(next, token)))));
        friendsNotificationSound = new FriendsNotificationSound(
            pluginAssemblyDirectory,
            message => logger.Warning(message),
            nativeAudioManager.GetFriendNotificationDeviceId);
        settingsWindow.AudioManager = nativeAudioManager;
        settingsWindow.PlayAudioTestSound = () =>
        {
            var soundIndex = Math.Clamp(configuration.FriendNotificationSound, 0, 3);
            var soundPath = Path.Combine(
                pluginAssemblyDirectory,
                "Assets",
                "Sounds",
                $"friend-message-{soundIndex + 1}.mp3");
            return nativeAudioManager.PlaySoundFile(soundPath, 100, "ui-test");
        };
        friendsUi = new FriendsUiManager(accountClient.Friends, settingsWindow.OpenFriends, configuration,
            playNotificationSound: () => friendsNotificationSound.Play(configuration.FriendNotificationSound, configuration.FriendNotificationSoundVolume),
            stopNotificationSound: friendsNotificationSound.Stop,
            administratorIcon: administratorIcon, sponsorIcon: sponsorIcon);
        settingsWindow.PreviewFriendNotificationSound = sound => friendsNotificationSound.Play(sound, configuration.FriendNotificationSoundVolume, replace: true);
        friendDutyProvider = new FriendDutySnapshotProvider(dataManager, log);
        settingsWindow.Friends = friendsUi;
        var huntLinks = new DalamudActCompat.HuntIntel.HuntGameLinks(gameGui, chatGui, dataManager);
        huntIntel = new DalamudActCompat.HuntIntel.HuntIntelFeature(configuration, text,
            new DalamudActCompat.HuntIntel.HuntGameReader(clientState, playerState, objectTable, fateTable, condition, dataManager,
                () => CloudBackupRegions.Code(ResolveGameRegionSelection().ClientRegion), logger.Warning),
            new DalamudActCompat.HuntIntel.HuntNames(dataManager), accountClient.SendAsync, () => accountClient.ProgramRuns,
            huntLinks.OpenMap, huntLinks.Print, (speech, speed) => nativeAudioManager.Speak(speech, speedPercent: speed), logger.Warning,
            new DalamudActCompat.HuntIntel.HuntTravelGame(services.PluginInterface, clientState, playerState, objectTable, condition, partyList, aetheryteList, dataManager, logger.Warning),
            CreateHuntOutside());
        huntMessages = new DalamudActCompat.HuntIntel.HuntGameMessages(chatGui, huntIntel.Hear, logger.Warning);
        settingsWindow.Hunts = huntIntel;
        huntIntelWindow = new HuntIntelWindow(huntIntel, text, logoTexture, SaveConfiguration, settingsWindow.OpenHunts);
        settingsWindow.StartHuntGuide = () =>
        {
            huntGuideAsked = true;
            huntGuideWindow.Restart();
        };
        settingsWindow.OpenHuntWindow = huntIntel.OpenList = () => huntIntelWindow.IsOpen = true;
        accountClient.HuntsReceived += huntIntel.Receive;
        settingsWindow.GetOverlayWebSocket = () => actRuntime.OverlayWebSocketEndpoint;
        settingsWindow.ApplyOverlayWebSocket = async (address, port) =>
        {
            // Covers the socket switch plus the parser restart that follows it.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await parserAdapter.SetOverlayWebSocketEndpointAsync(address, port, timeout.Token).ConfigureAwait(false);
        };
        settingsWindow.Paths = paths;
        settingsWindow.GetParserCaptureStatus = () => actRuntime.CaptureStatus;
        settingsWindow.SetParserCaptureMode = SetParserCaptureMode;
        settingsWindow.ApplyOverlayFusion = ApplyOverlayFusionSettings;
        settingsWindow.GetOverlayFusionStatus = FormatOverlayFusionStatus;
        settingsWindow.EncounterHistory = stateStore;
        settingsWindow.JobIcons = jobIcons;
        settingsWindow.LogoLayers = textureProvider.GetFromFile(Path.Combine(assetDirectory, "dact-logo-layers.png"));
        settingsWindow.LocalizeZone = zoneNameLocalizer.Localize;
        settingsWindow.Progression = progressionStore;
        scenePresets = new ScenePresetController(configuration, clientState, condition, dataManager,
            highEndTerritories, SetMeterVisible, OpenHtmlOverlay, CloseHtmlOverlay, SaveConfiguration);
        settingsWindow.ScenePresets = scenePresets;
        settingsWindow.SubmitFeedback = accountClient.SubmitFeedbackAsync;
        settingsWindow.ListFeedback = accountClient.ListFeedbackAsync;
        // Always answered (empty when cancelled): the feedback dialog waits for it to come back.
        settingsWindow.PickScreenshots = done => filePicker.OpenFile("screenshots",
            text.Get("选择截图", "Choose screenshots"), [".png", ".jpg", ".jpeg"],
            (success, paths) => done(success ? paths : []), 3);
        settingsWindow.OpenHelpTopic = helpWindow.OpenTopic;
        settingsWindow.HelpOutline = helpWindow.Outline;
        // 全局搜索: the shortcut opens the standalone box. The layout editor's header offers the
        // control center's feedback and help (no search there, by the user's decision).
        searchHotkey = new SearchHotkey(configuration);
        searchWindow = new SearchWindow(settingsWindow);
        settingsWindow.SearchShortcut = searchHotkey;
        settingsWindow.OpenSearchWindow = () => { if (!searchWindow.IsOpen) searchWindow.ToggleSearch(); };
        feedbackWindow = new FeedbackWindow(settingsWindow);
        settingsWindow.ShowFeedbackWindow = feedbackWindow.Present;
        settingsWindow.IsFeedbackWindowOpen = () => feedbackWindow.IsOpen;
        // The form has its own window now, so the layout editor no longer opens the control center for it.
        meterStyleEditorWindow.OpenFeedback = () => settingsWindow.OpenFeedback();
        meterStyleEditorWindow.OpenHelp = () => helpWindow.OpenTopic("CombatMeter");
        meterStyleEditorWindow.OpenFflogsSettings = settingsWindow.ShowFflogsPage;
        var aiKeys = new DalamudActCompat.Ai.AiKeyStore(paths.AiKeyDirectory, paths.AiKeyFile);
        try
        {
            aiKeys.AdoptLegacy(configuration.Ai.Provider);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The old file stays where it is; the player can paste the key again.
            logger.Warning($"Could not move the AI key to its provider file: {exception.GetType().Name}");
        }
        settingsWindow.AiKeys = aiKeys;
        // AI 复盘 judges casts against the player's own client data (recasts differ by patch and region).
        settingsWindow.ActionInfo = id => dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id) is { } action
            ? new DalamudActCompat.Ai.AiActionInfo(action.Name.ToString(), action.CooldownGroup == 58 || action.AdditionalCooldownGroup == 58,
                action.Recast100ms / 10f, action.MaxCharges)
            : null;
        settingsWindow.StatusName = id => dataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(id)?.Name.ToString();
        settingsWindow.ActiveCombatLogDirectory = ResolveActiveCombatLogDirectory;
        settingsWindow.LogReplay = logReplayController;
        settingsWindow.PickActLogFile = done => filePicker.OpenFile(
            "import-act-log",
            text.Get("选择 ACT 日志文件 (.log)", "Select ACT log file (.log)"),
            [".log"],
            (success, selectedPaths) => done(success ? selectedPaths.FirstOrDefault() : null),
            1,
            ResolveActiveCombatLogDirectory());
        settingsWindow.ImportEncounterToHistory = encounter => encounterService.QueueFinishedEncounter(encounter);
        settingsWindow.ShowEncounterInMeter = encounter =>
        {
            meterService.PinExternalEncounter(encounter, isReplay: false);
            // Preserve the user's saved meter position; OpenMeter() recenters for explicit window recovery.
            if (!configuration.Meter.IsVisible)
            {
                SetMeterVisible(true);
            }
        };
        settingsWindow.SendEncounterToChat = SendEncounterSummaryToChat;
        settingsWindow.BuildDiagnosticReport = BuildDiagnosticReport;
        // Read on the draw thread when a request is prepared; null before a character is loaded.
        settingsWindow.LocalIdentity = () => playerState.IsLoaded && !string.IsNullOrWhiteSpace(playerState.CharacterName)
            ? (playerState.CharacterName, playerState.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty)
            : null;
        settingsWindow.RestartHost = host =>
        {
            switch (host)
            {
                case "matcha": RestartMatchaHostFromUi(); break;
                case "generic": RestartGenericHostFromUi(); break;
                default: RestartHostFromUi(); break;
            }
        };
        framework.Update += OnFrameworkUpdateForScenes;
        framework.Update += OnFrameworkUpdateForHunts;
        // 扩展 rows show each extension's run state from whichever Host runs it.
        settingsWindow.HostSnapshots = () => [hostSupervisor.Snapshot, matchaHostSupervisor.Snapshot, genericHostSupervisor.Snapshot];
        coreResourceDownloadWindow = new CoreResourceDownloadWindow(
            text,
            GetHostResourceStatus,
            StartHostResourceDownload,
            CancelHostResourceDownload);
        cloudBanNoticeWindow = new CloudBanNoticeWindow(text, logoTexture,
            () => accountClient.Snapshot, accountClient.RecheckBan);
        day0HookNoticeWindow = new Day0HookNoticeWindow(
            text,
            logoTexture,
            AcknowledgeDay0FallbackNotice);
        projectAnnouncementWindow = new ProjectAnnouncementWindow(
            text,
            configuration.AcknowledgedAnnouncementId,
            CanShowNotice,
            id =>
            {
                configuration.AcknowledgedAnnouncementId = id;
                SaveConfiguration();
            });
        huntGuideWindow = new HuntGuideWindow(huntIntel, text, () => huntGuideAsked || !configuration.HuntGuideDone,
            () =>
            {
                huntGuideAsked = false;
                configuration.HuntGuideDone = true;
                SaveConfiguration();
            },
            // On its own it waits: one question at a time, and the worlds to choose from are only known
            // in the game. Whoever asks for it gets it right away.
            () => huntGuideAsked || CanShowNotice() && !projectAnnouncementWindow.IsOpen && services.ClientState.IsLoggedIn, SaveConfiguration)
        {
            IsOpen = true,
        };
        cloudAdministratorNotice = new CloudRoleNotice(text, administratorIcon, (username, grantId) =>
            StartAccountRequest(new AccountRequest
                { Operation = AccountProtocol.AcknowledgeAdministrator, Username = username, Id = grantId }));
        cloudSponsorNotice = new CloudRoleNotice(text, sponsorIcon, (username, grantId) =>
            StartAccountRequest(new AccountRequest
                { Operation = AccountProtocol.AcknowledgeSponsor, Username = username, Id = grantId }), kind: CloudRoleNoticeKind.Sponsor);
        launcherWindow = new LauncherWindow(
            configuration,
            logoTexture,
            text,
            settingsWindow.ToggleAnimated,
            ToggleMeter,
            SaveConfiguration)
        {
            IsOpen = true,
        };
        simplifiedHomeWindow = new SimplifiedHomeWindow(
            configuration,
            logoTexture,
            text,
            SetMeterVisible,
            () => SetSimplifiedMode(false));
        meterWindowSystem.AddWindow(meterWindow);
        meterWindowSystem.AddWindow(horizontalMeterWindow);
        meterWindowSystem.AddWindow(roleSplitDamageWindow);
        meterWindowSystem.AddWindow(roleSplitHealerWindow);
        windowSystem.AddWindow(meterStyleEditorWindow);
        windowSystem.AddWindow(combatDetailWindow);
        windowSystem.AddWindow(huntIntelWindow);
        windowSystem.AddWindow(simplifiedHomeWindow);
        settingsWindow.HotkeyEditor = overlayHotkeyEditor;
        windowSystem.AddWindow(settingsWindow);
        windowSystem.AddWindow(helpWindow);
        windowSystem.AddWindow(statusWindow);
        windowSystem.AddWindow(thirdPartyPluginNoticeWindow);
        windowSystem.AddWindow(coreResourceDownloadWindow);
        windowSystem.AddWindow(cloudBanNoticeWindow);
        windowSystem.AddWindow(day0HookNoticeWindow);
        windowSystem.AddWindow(projectAnnouncementWindow);
        windowSystem.AddWindow(huntGuideWindow);
        windowSystem.AddWindow(launcherWindow);
        windowSystem.AddWindow(searchWindow);
        windowSystem.AddWindow(feedbackWindow);
        filePicker = new DactFilePicker(text, logoTexture);
        windowSystem.AddWindow(filePicker);
        // Authentication gates functional windows; account state changes only notify.
        // The user owns opening the control centre, including its sign-in/binding page.
        RestrictWindowsToAuthenticationGate();

        DalamudActCompat.UI.Kit.DactFonts.Initialize(pluginInterface.UiBuilder);
        pluginInterface.UiBuilder.Draw += Draw;
        // Tracked like every other background task, so unload joins it instead of racing it.
        StartBackgroundOperation(StartFflogsUploadStartupAsync);
        pluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;
        pluginInterface.UiBuilder.OpenMainUi += OpenMainUi;
        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Control Center. Args: on, off, meter, detail, simple [on|off], cactbot, overlay [template], history, logs, status, sample, clear, host, stop, install <dll-or-zip>, factory-reset.",
        });
        searchIpc = new SearchIpc(pluginInterface, settingsWindow, IsDactAccessAllowed);
        calloutIpc = new CalloutIpc(pluginInterface, nativeAudioManager, IsDactAccessAllowed, logger);

        lifecycle = new PluginLifecycle(
            parserEngine,
            encounterService,
            paths,
            configuration,
            logger,
            canStartParser: IsDactAccessAllowed);
        accountClient.BanReceived += OnCloudBanReceived;
        accountClient.BanLifted += OnCloudBanLifted;
        // Framework updates were subscribed before parser consumers to preserve frame
        // ordering. They may run during construction, so expose UI state only now.
        Volatile.Write(ref pluginInitialized, 1);
        StartInitialResourcePreparation();
        StartBackgroundOperation(RemoveOldVersionCachesAsync);
        // A ban saved on this computer arrives in the program's first state, as BanReceived;
        // until then the account counts as signed out, so nothing it gates can start.
        accountClient.Start();
        StartBackgroundOperation(() =>
        {
            AccountBackups.RemoveLeftovers();
            return Task.CompletedTask;
        });
    }

    public string Name => "DACT";

    public void Dispose()
    {
        Interlocked.Exchange(ref pluginDisposing, 1);
        AbandonPendingCloudBanParserStop();
        bundledUpdateCancellation.Cancel();
        cloudOperationCancellation.Cancel();
        BeginCactbotShutdown();
        BeginBackgroundOperationShutdown();
        fflogsEstimateService.BeginShutdown();
        factoryResetOperations.BeginShutdown();
        lifecycle.BeginShutdown();
        CancelCloudRuntimeSession();
        independentHostStartupCancellation.Cancel();
        bundledPluginUpdateChecker.Dispose();
        settingsWindow.CancelLogImport();
        logReplayController.Dispose();
        chatExportSender.Dispose();
        nativeAudioManager.Dispose();
        // An in-flight AI request then fails as cancelled instead of outliving this load context.
        var aiRelay = AiClient.Relay;
        AiClient.Relay = null;
        aiRelay?.Dispose();

        // CanUnloadAsync invokes Dispose away from the framework thread. Marshal only the
        // short Dalamud/UI detach phase back before awaiting background component shutdown.
        try
        {
            services.Framework
                .RunOnFrameworkThread(DetachDalamudResources)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            // Critical parser/Host cleanup must still run if Dalamud is already tearing
            // down its framework services during game exit.
            logger.Error(ex, "Dalamud UI/event detach failed during shutdown.");
        }

        // Returning early would let Dalamud tear down the load context around live hooks/tasks.
        DisposeComponentsAsync().GetAwaiter().GetResult();
    }

    private void DetachDalamudResources()
    {
        DactTheme.GlassRenderer = null;
        DactTheme.PlayerStyle = null;
        liquidGlass.Dispose();
        DactTheme.GameAssets = null;
        DactTheme.UltimateAssets = null;
        KnitSkin.Source = null;
        VaporMacSkin.LogoSource = null;
        SkinCatalog.UltimateUnlocked = () => false;
        services.CommandManager.RemoveHandler(CommandName);
        searchIpc.Dispose();
        calloutIpc.Dispose();
        services.PluginInterface.UiBuilder.Draw -= Draw;
        DalamudActCompat.UI.Kit.DactFonts.Dispose();
        services.PluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        services.PluginInterface.UiBuilder.OpenMainUi -= OpenMainUi;
        accountClient.BanReceived -= OnCloudBanReceived;
        accountClient.BanLifted -= OnCloudBanLifted;
        triggernometryNativeBridge.Dispose();
        inGameOverlayRenderer.Dispose();
        pictoActOverlay.Dispose();
        overlayHotkeys.Dispose();
        settingsWindow.Detach();
        progressionTracker.Dispose();
        services.Framework.Update -= OnFrameworkUpdateForScenes;
        services.Framework.Update -= OnFrameworkUpdateForHunts;
        accountClient.HuntsReceived -= huntIntel.Receive;
        statusWindow.Detach();
        windowSystem.RemoveAllWindows();
        meterWindowSystem.RemoveAllWindows();
        actRuntime.RawLogLineReceived -= OnRawLogLineForHost;
        actRuntime.ReplayLogLineForHost -= OnReplayLogLineForHost;
        actRuntime.ZoneChanged -= OnZoneChangedForHost;
        actRuntime.NetworkReceived -= OnNetworkReceivedForHost;
        actRuntime.NetworkSent -= OnNetworkSentForMatchaHost;
        actRuntime.PluginCombatStateChanged -= OnEncounterChangedForHost;
        actRuntime.CaptureStatusChanged -= OnParserCaptureStatusChanged;
        services.Framework.Update -= OnFrameworkUpdateForHost;
        hostSupervisor.CommandRequested -= OnHostCommandRequested;
        hostSupervisor.PostNamazuHeadingRequested -= OnPostNamazuHeadingRequested;
        hostSupervisor.SilverDasherNotificationRequested -= OnSilverDasherNotificationRequested;
        hostSupervisor.MemoryProtectionChanged -= OnHostMemoryProtectionChanged;
        matchaHostSupervisor.MatchaNotificationRequested -= OnMatchaNotificationRequested;
        matchaHostSupervisor.MatchaLogLineRequested -= OnMatchaLogLineRequested;
        matchaHostSupervisor.MatchaTtsRequested -= OnMatchaTtsRequested;
        genericHostSupervisor.MatchaTtsRequested -= OnGenericTtsRequested;
    }

    private void Draw()
    {
        ReleaseStuckKeys();
        overlayHotkeyEditor.BeginFrame();
        try { DrawCore(); }
        finally
        {
            overlayHotkeyEditor.EndFrame();
        }
    }

    // Dalamud hands non-modifier keys (and their key-ups) to ImGui only while a text field is
    // typing. Enter and Esc end the typing on their key-down, so their key-up never arrives and
    // ImGui keeps them "held": its key repeat then fired Enter again and again (the chat field
    // re-submitted and re-focused itself, flickering the friends composer; a search opened later
    // could jump at once). The OS knows they are up; tell ImGui.
    private static void ReleaseStuckKeys()
    {
        var io = ImGui.GetIO();
        foreach (var (key, virtualKey) in StuckKeyCandidates)
            if (ImGui.IsKeyDown(key) && !SearchHotkey.IsKeyDown(virtualKey))
                io.AddKeyEvent(key, false);
    }

    private static readonly (ImGuiKey Key, int VirtualKey)[] StuckKeyCandidates =
        [(ImGuiKey.Enter, 0x0D), (ImGuiKey.KeypadEnter, 0x0D), (ImGuiKey.Escape, 0x1B)];

    private void DrawCore()
    {
        var appearanceAccount = accountClient.Snapshot;
        DactTheme.SetCurrent(configuration.Appearance, appearanceAccount.IsSignedIn && appearanceAccount.ActiveBan is null, appearanceAccount.Sponsor?.Tier ?? 0);
        liquidGlass.BeginFrame(services.PluginInterface.UiBuilder.DeviceHandle, DactTheme.Palette.Glass || DactTheme.Palette.Rain || settingsWindow.NeedsGlassPreview);
        // Dalamud releases a shared texture ~2 s after its last use. Touch the ones DACT's windows
        // open with every frame, so a window opened later never shows a frame without its logo,
        // badges or skin artwork before they reload (the flash when opening the control center).
        foreach (var texture in keepAliveTextures) texture.GetWrapOrEmpty();
        if (settingsWindow.NeedsSplashLogoPreload) settingsWindow.LogoLayers?.GetWrapOrEmpty();
        if (DactTheme.Palette.Light) DactTheme.GameAssets?.KeepAlive();
        if (DactTheme.Palette.Ultimate is { } plate) DactTheme.UltimateAssets?.Icon(plate.BackingIcon);
        if (DactTheme.Palette.Knit) KnitSkin.KeepAlive();
        KnitSkin.Paused = services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        if (DactTheme.Palette.Vapor) VaporMacSkin.KeepAlive();
        VaporMacSkin.Paused = services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        var noticeAccount = appearanceAccount.CanUseDact ? appearanceAccount : CloudClientSnapshot.SignedOut();
        cloudAdministratorNotice.Update(noticeAccount);
        // Serialize the two celebrations so their windows and confirmation buttons
        // never overlap. The queued animation starts only when it becomes visible.
        cloudSponsorNotice.Update(cloudAdministratorNotice.IsOpen ? CloudClientSnapshot.SignedOut() : noticeAccount);
        triggernometryNativeBridge.Update(DateTimeOffset.UtcNow);
        if (Volatile.Read(ref cloudAccessBlocked) != 0)
        {
            using var blockedAppearanceFrame = DactTheme.PushFrame();
            windowSystem.Draw();
            return;
        }
        if (!accountClient.Snapshot.CanUseDact)
        {
            // Authentication can be revoked by a network callback between Framework frames.
            // Close every functional window before this same UI frame is rendered.
            RestrictWindowsToAuthenticationGate();
            using var signedOutAppearanceFrame = DactTheme.PushFrame();
            windowSystem.Draw();
            // What the player's own game shows is announced without an account too.
            DrawHuntAlerts();
            return;
        }
        if (SkinCatalog.ClaimSeasonal(configuration.Appearance, DateTime.Now) is { } gift) settingsWindow.ReceiveSkin(gift);
        if (SkinCatalog.ClaimAlmond(configuration.Appearance, almondPluginRunning) is { } almondGift) settingsWindow.ReceiveSkin(almondGift);
        var fusionSettings = configuration.OverlayFusion ??= new GameUiFusionSettings();
        GameUiFusionPolicy.SyncDalamudUiHideFlags(services.PluginInterface.UiBuilder, fusionSettings);
        var fusionContext = GameUiFusionPolicy.Capture(
            services.Condition,
            services.ClientState,
            gameGui,
            services.PluginInterface.UiBuilder);
        var fusionDecision = GameUiFusionPolicy.Evaluate(fusionSettings, fusionContext);
        lastFusionDecision = fusionDecision;

        if (!configuration.SimplifiedModeEnabled)
        {
            pictoActOverlay.Draw();
            inGameOverlayRenderer.Draw(
                actRuntime.GetActiveNativeOverlays(),
                fusionSettings,
                fusionDecision.SuppressOverlays);
        }
        // The full-screen shield prevents clicks leaking into the game while a legacy WinForms
        // HTML overlay is being positioned, but native ImGui overlays handle input directly.
        var hasVisibleManagementWindow = settingsWindow.IsOpen ||
                                         statusWindow.IsOpen ||
                                         helpWindow.IsOpen ||
                                         launcherWindow.IsOpen ||
                                         thirdPartyPluginNoticeWindow.IsOpen ||
                                         coreResourceDownloadWindow.IsOpen ||
                                         cloudBanNoticeWindow.IsOpen ||
                                         day0HookNoticeWindow.IsOpen ||
                                         projectAnnouncementWindow.IsVisible ||
                                         huntGuideWindow.IsVisible ||
                                         cloudAdministratorNotice.IsOpen ||
                                         cloudSponsorNotice.IsOpen ||
                                         simplifiedHomeWindow.IsOpen ||
                                         meterStyleEditorWindow.IsOpen || huntIntelWindow.IsOpen || friendsUi.AnyOpen;
        OverlayEditShield.Draw(
            actRuntime.HasVisibleLegacyEditingOverlay,
            hasVisibleManagementWindow);
        // Never wrap live meters in the skin scope: inherited ChildBg and popup
        // colors otherwise replace translucent meter backgrounds with the skin.
        if (!fusionDecision.SuppressMeter)
        {
            meterWindowSystem.Draw();
        }
        // The search shortcut works with DACT closed too, so it is polled here, not in a window.
        configuration.SearchHotkeyYielded = eorzeaUiRunning();
        if (searchHotkey.Poll(SearchHotkey.GameTextInputActive)) searchWindow.ToggleSearch();
        using var appearanceFrame = DactTheme.PushFrame();
        windowSystem.Draw();
        friendsUi.Draw(settingsWindow.IsOpen, services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]);
        cloudAdministratorNotice.Draw(accountClient.Snapshot);
        if (!cloudAdministratorNotice.IsOpen) cloudSponsorNotice.Draw(accountClient.Snapshot);
        DrawHuntAlerts();
    }

    // On the other side of the screen from the friends' message bubbles, so the two never overlap.
    private void DrawHuntAlerts()
        => huntIntel.Draw(services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat], !configuration.FriendNotificationsOnRight);

    private DalamudActCompat.HuntIntel.HuntOutside CreateHuntOutside()
    {
        var windows = new DalamudActCompat.Host.WindowsNotificationCenter(
            exception => logger.Warning("A Windows notification could not be shown: " + exception.Message), namesProcess: false);
        // The Chinese Dalamud keeps repositories on a tab of its own that others lack. The same name
        // has a different number there, so it is looked up while running instead of compiled in.
        var underPlugins = Enum.TryParse<SettingsOpenKind>("Plugin", out var repositories);
        if (!underPlugins) Enum.TryParse("Experimental", out repositories);
        return new(GameForegroundDetector.IsCurrentProcessForeground,
            // Showing one takes Windows a few milliseconds, which a frame of the game does not have.
            (title, detail) => Task.Run(() => windows.TryShow(title, detail ?? string.Empty)),
            ReadServerTime,
            underPlugins,
            () => services.PluginInterface.OpenDalamudSettingsTo(repositories),
            (plugin, installed) => services.PluginInterface.OpenPluginInstallerTo(
                installed ? PluginInstallerOpenKind.InstalledPlugins : PluginInstallerOpenKind.AllPlugins, plugin),
            OpenOtherPlugin,
            () => nativeAudioManager.EffectiveBackend switch
            {
                ResolvedTtsBackend.ExternalFoxTts => DalamudActCompat.HuntIntel.HuntVoice.FoxTts,
                ResolvedTtsBackend.EdgeTtsDalamud when !configuration.Audio.EdgeTtsOverrideOptions => DalamudActCompat.HuntIntel.HuntVoice.EdgePlugin,
                _ => DalamudActCompat.HuntIntel.HuntVoice.Other,
            });
    }

    private void OpenOtherPlugin(string name)
    {
        try
        {
            var plugin = services.PluginInterface.InstalledPlugins.FirstOrDefault(plugin => plugin.InternalName == name && plugin.IsLoaded);
            if (plugin is { HasConfigUi: true }) plugin.OpenConfigUi();
            else if (plugin is { HasMainUi: true }) plugin.OpenMainUi();
            // A fork that works the same goes by another name, but the installer still leads to it.
            else services.PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, name);
        }
        catch (Exception exception)
        {
            // This runs the other plugin's own code, whose failure must not break our window.
            logger.Warning($"The window of {name} could not be opened: {exception.Message}");
        }
    }

    // Countdowns are shown to the second, and the player's own clock may be minutes off.
    private static long ReadServerTime()
    {
        try
        {
            return FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
        }
        catch (Exception)
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    // A banned account stops every DACT feature, this one included.
    private void OnFrameworkUpdateForHunts(IFramework _)
    {
        if (Volatile.Read(ref cloudAccessBlocked) == 0) huntIntel.Update();
    }

    private bool IsDactAccessAllowed()
        => Volatile.Read(ref cloudAccessBlocked) == 0 &&
           Volatile.Read(ref cloudRuntimeAuthorized) != 0 && accountClient.Snapshot.CanUseDact;

    private void SynchronizeCloudAuthenticationState()
    {
        var account = accountClient.Snapshot;
        rememberedUsername.Update(account);
        ShowDiscordBindingNotification(account);
        var authenticated = account.CanUseDact && Volatile.Read(ref cloudAccessBlocked) == 0;
        var nextState = authenticated ? 1 : 0;
        if (Interlocked.Exchange(ref observedCloudAuthenticationState, nextState) == nextState)
        {
            return;
        }

        Volatile.Write(ref cloudRuntimeAuthorized, nextState);
        if (authenticated)
        {
            ScheduleCloudStartupSync(DateTimeOffset.UtcNow);
            RestoreWindowsAfterAuthenticationGate();
        }
        else
        {
            CancelCloudRuntimeSession();
            RestrictWindowsToAuthenticationGate();
        }
        cloudRuntimeTransitionTask =
            StartBackgroundOperation(ReconcileCloudRuntimeAsync) ?? Task.CompletedTask;
    }

    private void ShowDiscordBindingNotification(CloudClientSnapshot account)
    {
        if (discordBindingNotifications.Update(account) is not { } notice) return;
        var content = notice switch
        {
            DiscordBindingNotice.Verifying => text.Get(
                "正在验证 Discord 绑定状态，请稍候。",
                "Verifying your Discord link. Please wait."),
            DiscordBindingNotice.Verified => text.Get(
                "Discord 绑定验证成功。",
                "Discord link verification succeeded."),
            // These notices appear in game, where only CommandName is registered; /dact is
            // the Discord bot's command and does nothing when typed into game chat.
            DiscordBindingNotice.Unbound => text.Get(
                "Discord 绑定验证未通过：账号尚未绑定。请使用 /actcompat 打开账号页面完成绑定。",
                "Discord link verification failed: this account is not linked. Use /actcompat to open the account page and link Discord."),
            _ => text.Get(
                "Discord 绑定验证失败：暂时无法获取有效的服务器状态，将自动重试。可使用 /actcompat 查看详情。",
                "Discord link verification failed: a valid server status is temporarily unavailable. DACT will retry. Use /actcompat for details."),
        };
        try
        {
            // Replace the progress notice with its result; contradictory states
            // must not linger side by side while their default durations expire.
            discordBindingNotification?.DismissNow();
            discordBindingNotification = services.NotificationManager.AddNotification(new()
            {
                Title = text.Get("DACT · Discord 绑定验证", "DACT · Discord link verification"),
                Content = content,
                Type = notice switch
                {
                    DiscordBindingNotice.Verified => NotificationType.Success,
                    DiscordBindingNotice.Verifying => NotificationType.Info,
                    _ => NotificationType.Warning,
                },
            });
        }
        catch (Exception ex)
        {
            // Notification delivery must not interrupt authorization reconciliation.
            logger.Error(ex, "Could not display Discord binding verification feedback.");
        }
    }

    private async Task ReconcileCloudRuntimeAsync()
    {
        await cloudRuntimeTransitionGate.WaitAsync(independentHostStartupCancellation.Token)
            .ConfigureAwait(false);
        try
        {
            if (!IsDactAccessAllowed())
            {
                await StopDactComponentsAsync("Cloud authentication gate").ConfigureAwait(false);
                return;
            }

            await StartAuthenticatedDactRuntimeAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (independentHostStartupCancellation.IsCancellationRequested)
        {
            // Plugin shutdown owns the final component stop and disposal sequence.
        }
        finally
        {
            cloudRuntimeTransitionGate.Release();
        }
    }

    private async Task StartAuthenticatedDactRuntimeAsync()
    {
        var sessionToken = BeginCloudRuntimeSession();
        var firstStart = !cloudRuntimeInitialized;
        if (firstStart)
        {
            cloudRuntimeInitialized = true;
            lifecycle.Start();
            StartBundledCactbotInitialization();
        }

        await lifecycle.WaitForStartupAsync(sessionToken).ConfigureAwait(false);
        if (!firstStart && configuration.EnableParsing && configuration.AutoStartParser)
        {
            await parserEngine.StartAsync(sessionToken).ConfigureAwait(false);
        }
        await Task.WhenAll(
                bundledActPluginInitializationTask.WaitAsync(sessionToken),
                independentHostStartupTask.WaitAsync(sessionToken))
            .ConfigureAwait(false);
        if (GetHostResourceStatus().State == ResourcePackOperationState.Ready)
        {
            await StartIndependentHostAsync(sessionToken).ConfigureAwait(false);
        }
    }

    private void StartInitialResourcePreparation()
    {
        // Resource acquisition is intentionally outside the account gate. These tasks only
        // prepare verified files; authenticated runtime startup is owned separately above.
        var bundledAttempt = CancellationTokenSource.CreateLinkedTokenSource(
            bundledUpdateCancellation.Token);
        bundledActResourceAttemptCancellation = bundledAttempt;
        bundledActPluginInitializationTask = Task.Run(
            () => InitializeBundledActPluginResourcesAsync(
                bundledActResourcesAvailableAtStartup,
                bundledAttempt,
                bundledAttempt.Token),
            CancellationToken.None);

        var hostAttempt = CancellationTokenSource.CreateLinkedTokenSource(
            independentHostStartupCancellation.Token);
        hostResourceAttemptCancellation = hostAttempt;
        independentHostStartupTask = Task.Run(
            () => InitializeHostResourcesAsync(
                hostResourcesAvailableAtStartup,
                hostAttempt,
                hostAttempt.Token),
            CancellationToken.None);
    }

    private async Task RemoveOldVersionCachesAsync()
    {
        // These decide which packs this version runs on and record it in state.json. Both handle
        // their own failures and stop on unload.
        await Task.WhenAll(bundledActPluginInitializationTask, independentHostStartupTask)
            .ConfigureAwait(false);
        var cancellationToken = bundledUpdateCancellation.Token;
        CompatibilityHostAssets.RemoveOldVersions(paths.HostDirectory, logger, cancellationToken);
        resourcePackManager.RemoveOldVersions(cancellationToken);
    }

    private CancellationToken BeginCloudRuntimeSession()
    {
        lock (cloudRuntimeCancellationLock)
        {
            cloudRuntimeCancellation?.Dispose();
            cloudRuntimeCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                independentHostStartupCancellation.Token);
            return cloudRuntimeCancellation.Token;
        }
    }

    private void CancelCloudRuntimeSession()
    {
        lock (cloudRuntimeCancellationLock)
        {
            cloudRuntimeCancellation?.Cancel();
        }
    }

    private async Task EnterHostTopologyAsync(string operation, CancellationToken cancellationToken = default)
    {
        await hostTopologyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        // Only the current holder writes this, so a long-waiting stop can name the operation.
        Volatile.Write(ref hostTopologyOwner, $"{operation} (since {DateTimeOffset.Now:HH:mm:ss})");
    }

    // Host starts outside the sign-in path hold the topology lock for up to one deadline per
    // role. Sign-out must cancel them, or the sign-out stop has to wait behind them.
    private CancellationToken CurrentCloudRuntimeToken()
    {
        lock (cloudRuntimeCancellationLock)
        {
            return cloudRuntimeCancellation?.Token ?? new CancellationToken(canceled: true);
        }
    }

    private void RestrictWindowsToAuthenticationGate()
    {
        friendsUi.Hide();
        triggernometryNativeBridge.Clear();
        pictoActOverlay.Clear();
        meterWindow.IsOpen = false;
        horizontalMeterWindow.IsOpen = false;
        roleSplitDamageWindow.IsOpen = false;
        roleSplitHealerWindow.IsOpen = false;
        statusWindow.IsOpen = false;
        // Help stays open: it is static guidance, and the sign-in page's help button opens it
        // before the account is ready.
        launcherWindow.IsOpen = false;
        thirdPartyPluginNoticeWindow.IsOpen = false;
        day0HookNoticeWindow.CloseWithoutAcknowledging();
        meterStyleEditorWindow.IsOpen = false;
        combatDetailWindow.IsOpen = false;
        huntIntelWindow.IsOpen = false;
        simplifiedHomeWindow.IsOpen = false;
        searchWindow.IsOpen = false;
        feedbackWindow.IsOpen = false;
    }

    private void RestoreWindowsAfterAuthenticationGate()
    {
        fflogsEstimateService.NotifyTerritoryChanged(
            services.ClientState.TerritoryType,
            zoneNameLocalizer.Localize(services.ClientState.TerritoryType, string.Empty));
        meterWindow.IsOpen = configuration.Meter.IsVisible;
        horizontalMeterWindow.IsOpen = configuration.Meter.IsVisible;
        roleSplitDamageWindow.IsOpen = configuration.Meter.IsVisible;
        roleSplitHealerWindow.IsOpen = configuration.Meter.IsVisible;
        launcherWindow.IsOpen = true;
        thirdPartyPluginNoticeWindow.OpenRequiredAfterPluginUpdateWhenPending();
        TryStartAutomaticBundledPluginUpdateCheck();
        if (configuration.SimplifiedModeEnabled)
        {
            ApplySimplifiedWindowVisibility(openHome: false);
        }
        UpdateHtmlOverlaySuppression(DateTimeOffset.UtcNow, force: true);
    }

    private void TryStartAutomaticBundledPluginUpdateCheck()
    {
        if (configuration.AutoCheckBundledPluginUpdates &&
            GetBundledActResourceStatus().State == ResourcePackOperationState.Ready &&
            Interlocked.Exchange(ref bundledAutoUpdateCheckStarted, 1) == 0)
        {
            StartBundledPluginUpdateCheck(openWindow: false);
        }
    }

    private void OnCloudBanReceived(CloudBanNotice notice)
    {
        lock (cloudBanLock)
        {
            enforcedCloudBan = notice;
            Volatile.Write(ref cloudBanLifted, 0);
            if (Interlocked.Exchange(ref cloudAccessBlocked, 1) == 0)
            {
                // Every startup/restart source is made permanently inert for this plugin
                // lifetime before the asynchronous process stops begin.
                Volatile.Write(ref cloudRuntimeAuthorized, 0);
                Volatile.Write(ref observedCloudAuthenticationState, 0);
                CancelCloudRuntimeSession();
                bundledUpdateCancellation.Cancel();
                cloudOperationCancellation.Cancel();
                independentHostStartupCancellation.Cancel();
                BeginCactbotShutdown();
                BeginBackgroundOperationShutdown();
                fflogsEstimateService.BeginShutdown();
                factoryResetOperations.BeginShutdown();
                lifecycle.BeginShutdown();
                hostCommandCancellation.Cancel();
                Volatile.Write(ref silverDasherEventsEnabled, 0);
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                cloudBanEnforcementTask = Task.Run(StopDactForCloudBanAsync, CancellationToken.None);
            }
        }

        _ = services.Framework.RunOnFrameworkThread(() =>
        {
            triggernometryNativeBridge.Clear();
            pictoActOverlay.Clear();
            meterWindow.IsOpen = false;
            horizontalMeterWindow.IsOpen = false;
            roleSplitDamageWindow.IsOpen = false;
            roleSplitHealerWindow.IsOpen = false;
            settingsWindow.IsOpen = false;
            statusWindow.IsOpen = false;
            helpWindow.IsOpen = false;
            launcherWindow.IsOpen = false;
            thirdPartyPluginNoticeWindow.IsOpen = false;
            meterStyleEditorWindow.IsOpen = false;
            simplifiedHomeWindow.IsOpen = false;
            coreResourceDownloadWindow.IsOpen = false;
            cloudBanNoticeWindow.Show(notice, lifted: false);
            services.NotificationManager.AddNotification(new()
            {
                Title = string.Equals(notice.BanType, "device", StringComparison.Ordinal)
                    ? text.Get("DACT 账号与关联机器已禁用", "DACT account and linked devices disabled")
                    : text.Get("DACT 已被禁用", "DACT disabled"),
                Content = BuildCloudBanSummary(notice, text),
                Type = NotificationType.Error,
            });
        });
    }

    private void OnCloudBanLifted(CloudBanNotice? liftedNotice)
    {
        CloudBanNotice? notice = liftedNotice;
        var requiresRestart = Volatile.Read(ref cloudAccessBlocked) != 0;
        lock (cloudBanLock)
        {
            notice ??= enforcedCloudBan;
            if (Interlocked.Exchange(ref cloudBanLifted, 1) != 0)
            {
                return;
            }
        }

        _ = services.Framework.RunOnFrameworkThread(() =>
        {
            cloudBanNoticeWindow.Show(
                notice,
                lifted: true,
                requiresRestart: requiresRestart);
            services.NotificationManager.AddNotification(new()
            {
                Title = text.Get("DACT 封禁已解除", "DACT restriction lifted"),
                Content = requiresRestart
                    ? text.Get("请重启游戏或重载 DACT，然后重新登录以恢复功能。", "Restart the game or reload DACT, then sign in again to restore access.")
                    : text.Get("服务器已确认解封，本次登录已经生效。", "The server confirmed the restriction was lifted. This sign-in is active."),
            });
        });
    }

    private async Task StopDactForCloudBanAsync()
    {
        var initialParserStop = RequestCloudBanParserStopAsync();
        await StopDactHostsAsync("Cloud ban").ConfigureAwait(false);
        await initialParserStop.ConfigureAwait(false);

        try
        {
            // Cancellation is cooperative. Join every known startup and mutation owner,
            // then stop once more so a task already past its cancellation check cannot
            // resurrect a parser or Host after the first enforcement pass.
            await Task.WhenAll(
                    ShutdownBackgroundOperationsAsync(),
                    ShutdownCactbotOperationsAsync(),
                    factoryResetOperations.WaitForCompletionAsync(),
                    lifecycle.WaitForStartupAsync(CancellationToken.None),
                    bundledActPluginInitializationTask,
                    independentHostStartupTask)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex.GetBaseException(), "Cloud ban could not join every in-flight DACT operation cleanly.");
        }

        await RequestCloudBanParserStopAsync().ConfigureAwait(false);
        await StopDactHostsAsync("Cloud ban").ConfigureAwait(false);
    }

    private async Task StopDactComponentsAsync(string reason)
    {
        Volatile.Write(ref silverDasherEventsEnabled, 0);
        Volatile.Write(ref matchaEventsEnabled, 0);
        actRuntime.SetNetworkSentCaptureEnabled(false);
        await StopDactComponentAsync(reason, "parser", parserEngine.StopAsync)
            .ConfigureAwait(false);

        await StopDactHostsAsync(reason, stopParserUnderLock: true).ConfigureAwait(false);
    }

    private async Task StopDactHostsAsync(string reason, bool stopParserUnderLock = false)
    {
        var lockAcquired = false;
        try
        {
            // Final stops must not be skipped because another topology operation is slow.
            // Holders only have cooperative deadlines, which a synchronous parser stop or file
            // call can outlast, so keep ownership of the stop and name the holder meanwhile.
            while (!await hostTopologyLock.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false))
            {
                logger.Warning(
                    $"{reason} is still waiting for '{Volatile.Read(ref hostTopologyOwner)}'; " +
                    "ACT services will be stopped once it finishes.");
            }
            lockAcquired = true;
            Volatile.Write(ref hostTopologyOwner, $"{reason} stop (since {DateTimeOffset.Now:HH:mm:ss})");
            await StopDactComponentAsync(reason, "generic Host", genericHostSupervisor.StopAsync)
                .ConfigureAwait(false);
            await StopDactComponentAsync(reason, "Matcha Host", matchaHostSupervisor.StopAsync)
                .ConfigureAwait(false);
            await StopDactComponentAsync(reason, "shared Host", hostSupervisor.StopAsync)
                .ConfigureAwait(false);
            if (stopParserUnderLock)
            {
                // A maintenance operation that held this lock may have resumed the parser
                // after the early stop above. Under the lock no resumer is still running.
                await StopDactComponentAsync(reason, "parser", parserEngine.StopAsync)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"{reason} could not acquire the ACT Host topology lock.");
        }
        finally
        {
            if (lockAcquired)
            {
                hostTopologyLock.Release();
            }
        }
    }

    private Task RequestCloudBanParserStopAsync()
    {
        lock (cloudBanLock)
        {
            if (Volatile.Read(ref pluginDisposing) != 0)
            {
                return Task.CompletedTask;
            }

            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            cloudBanParserStopCompletion = completion;
            Volatile.Write(ref cloudBanParserStopPending, 1);
            return completion.Task;
        }
    }

    private void TryStopParserForCloudBanOnFrameworkThread()
    {
        if (Volatile.Read(ref cloudBanParserStopPending) == 0)
        {
            return;
        }

        TaskCompletionSource<bool>? completion;
        lock (cloudBanLock)
        {
            completion = cloudBanParserStopCompletion;
        }
        if (completion is null)
        {
            return;
        }

        try
        {
            if (!parserAdapter.TryStopForAccessRevocation())
            {
                return;
            }

            Interlocked.Exchange(ref cloudBanParserStopPending, 0);
            completion.TrySetResult(true);
            logger.Information("Cloud ban stopped the in-process parser on the framework thread.");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref cloudBanParserStopPending, 0);
            completion.TrySetResult(false);
            logger.Error(ex, "Cloud ban could not stop the in-process parser safely.");
        }
    }

    private void AbandonPendingCloudBanParserStop()
    {
        TaskCompletionSource<bool>? completion;
        lock (cloudBanLock)
        {
            Interlocked.Exchange(ref cloudBanParserStopPending, 0);
            completion = cloudBanParserStopCompletion;
            cloudBanParserStopCompletion = null;
        }

        // Normal plugin disposal already owns parser teardown. Releasing this waiter avoids
        // deadlocking unload while the framework update callback is being detached.
        completion?.TrySetResult(false);
    }

    private async Task StopDactComponentAsync(
        string reason,
        string component,
        Func<CancellationToken, Task> stop)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await stop(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Continue through every component so one broken extension cannot keep the
            // parser or another managed Host alive after access has been revoked.
            logger.Error(ex, $"{reason} could not stop {component} cleanly.");
        }
    }

    private static string BuildCloudBanSummary(CloudBanNotice notice, UiText text)
        => string.IsNullOrWhiteSpace(notice.BanReason)
            ? text.Format($"封禁时间：{notice.BannedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}", $"Banned at: {notice.BannedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}")
            : text.Format($"封禁时间：{notice.BannedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}；原因：{notice.BanReason}", $"Banned at: {notice.BannedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}; reason: {notice.BanReason}");

    private void OpenConfigUi()
    {
        if (Volatile.Read(ref cloudAccessBlocked) != 0)
        {
            cloudBanNoticeWindow.Show(enforcedCloudBan, Volatile.Read(ref cloudBanLifted) != 0, requiresRestart: true);
            return;
        }
        if (!accountClient.Snapshot.CanUseDact)
        {
            settingsWindow.LocateAnimated();
            return;
        }
        if (GetHostResourceStatus().State == ResourcePackOperationState.Unavailable)
        {
            coreResourceDownloadWindow.Open();
        }

        if (configuration.SimplifiedModeEnabled)
        {
            simplifiedHomeWindow.LocateOnNextDraw();
            return;
        }

        settingsWindow.LocateAnimated();
    }

    private void OpenMainUi()
        => OpenConfigUi();

    private void OpenMeter()
    {
        switch (configuration.Meter.ActiveWindowKind)
        {
            case MeterWindowKind.Horizontal:
                horizontalMeterWindow.LocateOnNextDraw();
                break;
            case MeterWindowKind.RoleSplit:
                roleSplitDamageWindow.LocateOnNextDraw();
                roleSplitHealerWindow.LocateOnNextDraw();
                break;
            default:
                meterWindow.LocateOnNextDraw();
                break;
        }
        SetMeterVisible(true);
    }

    private void ToggleMeter()
    {
        var visible = !configuration.Meter.IsVisible;
        // The launcher shortcut is a visibility toggle, so reopening must preserve ImGui's
        // saved position; recentering is reserved for the explicit window-recovery entry point.
        SetMeterVisible(visible);
    }

    // 场景方案 is a convenience: a failure is logged once and never disturbs the frame.
    private void OnFrameworkUpdateForScenes(IFramework _)
    {
        try { scenePresets.Update(); }
        catch (Exception ex)
        {
            if (scenePresetFailureLogged) return;
            scenePresetFailureLogged = true;
            services.Log.Warning(ex, "Scene presets could not be applied.");
        }
    }

    private void SetMeterVisible(bool visible)
    {
        configuration.Meter.IsVisible = visible;
        meterWindow.IsOpen = visible;
        horizontalMeterWindow.IsOpen = visible;
        roleSplitDamageWindow.IsOpen = visible;
        roleSplitHealerWindow.IsOpen = visible;
        SaveConfiguration();
    }

    private void SetHideHtmlOverlaysWhenUnfocused(bool enabled)
    {
        configuration.HideHtmlOverlaysWhenGameUnfocused = enabled;
        UpdateHtmlOverlaySuppression(DateTimeOffset.UtcNow, force: true);
        SaveConfiguration();
    }

    private void SetSimplifiedMode(bool enabled)
    {
        if (configuration.SimplifiedModeEnabled == enabled)
        {
            return;
        }

        configuration.SimplifiedModeEnabled = enabled;
        if (enabled)
        {
            ApplySimplifiedWindowVisibility();
            triggernometryNativeBridge.Clear();
            pictoActOverlay.Clear();
            Volatile.Write(ref silverDasherEventsEnabled, 0);
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            StartBackgroundOperation(StopAllManagedHostsForSimplifiedModeAsync);
        }
        else
        {
            RestoreWindowsAfterSimplifiedMode();
            StartBackgroundOperation(() => StartIndependentHostAsync(CurrentCloudRuntimeToken()));
        }

        UpdateHtmlOverlaySuppression(DateTimeOffset.UtcNow, force: true);
        SaveConfiguration();
    }

    private void ApplySimplifiedWindowVisibility(bool openHome = true)
    {
        simplifiedWindowSnapshot ??= new SimplifiedWindowSnapshot(
            settingsWindow.IsOpen,
            statusWindow.IsOpen,
            helpWindow.IsOpen,
            launcherWindow.IsOpen,
            thirdPartyPluginNoticeWindow.IsOpen,
            meterStyleEditorWindow.IsOpen);
        settingsWindow.IsOpen = false;
        statusWindow.IsOpen = false;
        helpWindow.IsOpen = false;
        launcherWindow.IsOpen = false;
        thirdPartyPluginNoticeWindow.IsOpen = false;
        day0HookNoticeWindow.CloseWithoutAcknowledging();
        meterStyleEditorWindow.IsOpen = false;
        huntIntelWindow.IsOpen = false;
        // Restoring account access should not open the simplified home either.
        // Explicitly entering simplified mode still opens it via the default above.
        simplifiedHomeWindow.IsOpen = openHome;
        meterWindow.IsOpen = configuration.Meter.IsVisible;
        horizontalMeterWindow.IsOpen = configuration.Meter.IsVisible;
        roleSplitDamageWindow.IsOpen = configuration.Meter.IsVisible;
        roleSplitHealerWindow.IsOpen = configuration.Meter.IsVisible;
    }

    private void RestoreWindowsAfterSimplifiedMode()
    {
        simplifiedHomeWindow.IsOpen = false;
        if (simplifiedWindowSnapshot is not { } snapshot)
        {
            launcherWindow.IsOpen = true;
            return;
        }

        settingsWindow.IsOpen = snapshot.Settings;
        if (snapshot.Status) OpenStatusWindow("leaving simplified mode");
        else statusWindow.IsOpen = false;
        helpWindow.IsOpen = snapshot.Help;
        launcherWindow.IsOpen = snapshot.Launcher;
        thirdPartyPluginNoticeWindow.IsOpen = snapshot.ThirdPartyNotice;
        meterStyleEditorWindow.IsOpen = snapshot.MeterStyleEditor;
        simplifiedWindowSnapshot = null;
    }

    private async Task StopAllManagedHostsForSimplifiedModeAsync()
    {
        await EnterHostTopologyAsync("simplified mode stop").ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await genericHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
            await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
            await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
            logger.Information("Simplified mode stopped every DACT-managed ACT plugin host.");
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Simplified mode could not stop every managed ACT plugin host cleanly.");
        }
        finally
        {
            hostTopologyLock.Release();
        }
    }

    private void OnCommand(string command, string arguments)
    {
        if (Volatile.Read(ref cloudAccessBlocked) != 0)
        {
            cloudBanNoticeWindow.Show(enforcedCloudBan, Volatile.Read(ref cloudBanLifted) != 0, requiresRestart: true);
            logger.Warning("DACT command ignored because cloud access is banned.");
            return;
        }
        if (!accountClient.Snapshot.CanUseDact)
        {
            settingsWindow.LocateAnimated();
            logger.Warning("DACT command ignored until cloud authentication succeeds.");
            return;
        }
        var trimmedArguments = arguments.Trim();
        var separator = trimmedArguments.IndexOf(' ');
        var verb = (separator < 0 ? trimmedArguments : trimmedArguments[..separator]).ToLowerInvariant();
        var remainder = separator < 0 ? string.Empty : trimmedArguments[(separator + 1)..].Trim();
        if (configuration.SimplifiedModeEnabled &&
            verb is not ("" or "on" or "simple" or "meter" or "clear"))
        {
            // Simplified mode is an operational boundary, not only a visual filter. Keeping
            // non-meter commands inert prevents hidden tools from changing their desired state
            // and unexpectedly reopening when the mode is disabled.
            logger.Warning("Only meter, clear, and simple commands are available in simplified mode.");
            return;
        }
        switch (verb)
        {
            case "on":
                OpenConfigUi();
                break;
            case "":
                if (configuration.SimplifiedModeEnabled)
                {
                    simplifiedHomeWindow.LocateOnNextDraw();
                }
                else
                {
                    settingsWindow.ToggleAnimated();
                }
                break;
            case "off":
                settingsWindow.HideAnimated();
                break;
            // 1.0: the history window became the 战斗记录 page of the control centre.
            case "history":
                settingsWindow.OpenHistory(0);
                break;
            case "detail":
                combatDetailWindow.OpenForCombatant(null);
                break;
            case "logs":
                settingsWindow.OpenHistory(2);
                break;
            case "replay":
            case "import":
                settingsWindow.OpenHistory(3);
                break;
            case "export":
                HandleExportCommand(remainder);
                break;
            case "status":
                OpenStatusWindow("command status");
                break;
            case "hunt":
                huntIntelWindow.ToggleAnimated();
                break;
            case "audio":
                settingsWindow.OpenAudioSettings();
                break;
            case "tts":
                if (string.IsNullOrWhiteSpace(remainder))
                {
                    settingsWindow.OpenAudioSettings();
                }
                else if (string.Equals(remainder, "stop", StringComparison.OrdinalIgnoreCase))
                {
                    nativeAudioManager.StopAll();
                }
                else
                {
                    nativeAudioManager.Speak(remainder, "command");
                }
                break;
            case "cactbot":
                OpenCactbotOverlay();
                break;
            case "overlay":
                OpenHtmlOverlay(string.IsNullOrWhiteSpace(remainder)
                    ? configuration.SelectedOverlayTemplate
                    : remainder);
                break;
            case "sample":
                LoadSampleEncounter();
                if (!configuration.Meter.IsVisible)
                {
                    SetMeterVisible(true);
                }
                break;
            case "host":
                if (configuration.SimplifiedModeEnabled)
                {
                    logger.Warning("ACT plugin hosts stay stopped while simplified mode is enabled.");
                    break;
                }
                StartBackgroundOperation(async () =>
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                        if (!IsDactAccessAllowed())
                        {
                            return;
                        }
                        await hostSupervisor.StartAsync(timeout.Token).ConfigureAwait(false);
                        if (!IsDactAccessAllowed())
                        {
                            return;
                        }
                        await parserEngine.RestartAsync(timeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Host bridge command failed.");
                    }
                });
                OpenStatusWindow("command host");
                break;
            case "stop":
                StartBackgroundOperation(async () =>
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                        await parserEngine.StopAsync(timeout.Token).ConfigureAwait(false);
                        await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Host bridge stop command failed.");
                    }
                });
                break;
            case "clear":
                parserEngine.ResetCurrentEncounter();
                break;
            case "factory-reset":
                settingsWindow.LocateAnimated();
                break;
            case "install":
                InstallActPlugin(remainder);
                break;
            case "meter":
                OpenMeter();
                break;
            case "simple":
                SetSimplifiedMode(remainder.ToLowerInvariant() switch
                {
                    "on" => true,
                    "off" => false,
                    _ => !configuration.SimplifiedModeEnabled,
                });
                break;
            default:
                // Unknown macros should show the authoritative command list instead of
                // silently acting as `on`; this also makes the removed `settings` alias inert.
                helpWindow.OpenCommands();
                break;
        }
    }

    private void LoadSampleEncounter()
    {
        meterService.SelectLiveEncounter();
        stateStore.UpdateCurrent(SampleEncounterFactory.Create(DateTimeOffset.UtcNow));
        logger.Information("Loaded sample encounter snapshot.");
    }

    private void SaveConfiguration()
        => _ = TrySaveConfiguration();

    private bool TrySaveConfiguration()
    {
        try
        {
            services.PluginInterface.SavePluginConfig(configuration);
            overlayHotkeys?.Configure(configuration.OverlayWindows);
            return true;
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref pluginDisposing) == 0)
            {
                accountClient.ReportFailure(new IOException(
                    $"无法保存当前 DACT 主配置；自动云同步已暂停。请修复写盘问题后重新保存：{ex.GetBaseException().Message}"));
            }
            logger.Error(ex, "Failed to save plugin configuration.");
            return false;
        }
    }

    private bool ApplyHistoryLimit(int requestedLimit)
    {
        var normalizedLimit = Math.Clamp(requestedLimit, 1, 200);
        if (normalizedLimit == configuration.HistoryLimit)
        {
            return true;
        }

        var previousLimit = configuration.HistoryLimit;
        configuration.HistoryLimit = normalizedLimit;
        if (!TrySaveConfiguration())
        {
            configuration.HistoryLimit = previousLimit;
            return false;
        }

        encounterService.QueueRetentionCleanup();
        logger.Information(
            $"Retention limit changed from {previousLimit} to {normalizedLimit}; " +
            "encounter history, encounter snapshots, and Network logs will each keep that many files.");
        return true;
    }

    private ResourcePackOperationStatus GetBundledActResourceStatus()
        => Volatile.Read(ref bundledActResourceStatus);

    private ResourcePackOperationStatus GetHostResourceStatus()
        => Volatile.Read(ref hostResourceStatus);

    private ResourcePackOperationStatus GetCompatibilityExtensionResourceStatus()
    {
        var bundled = GetBundledActResourceStatus();
        return bundled.State == ResourcePackOperationState.Ready
            ? GetHostResourceStatus()
            : bundled;
    }

    private void StartCompatibilityExtensionResourceDownload()
    {
        if (GetBundledActResourceStatus().State != ResourcePackOperationState.Ready)
        {
            StartBundledActResourceDownload();
            return;
        }

        coreResourceDownloadWindow.Open();
    }

    private void CancelCompatibilityExtensionResourceDownload()
    {
        if (GetBundledActResourceStatus().State == ResourcePackOperationState.Downloading)
        {
            CancelBundledActResourceDownload();
        }
        else
        {
            CancelHostResourceDownload();
        }
    }

    private void StartBundledActResourceDownload()
    {
        CancellationTokenSource attempt;
        lock (resourcePackOperationLock)
        {
            if (bundledActResourceStatus.State == ResourcePackOperationState.Downloading)
            {
                return;
            }

            attempt = CancellationTokenSource.CreateLinkedTokenSource(
                bundledUpdateCancellation.Token);
            bundledActResourceAttemptCancellation = attempt;
            Volatile.Write(
                ref bundledActResourceStatus,
                ResourcePackOperationStatus.Downloading());
        }

        StartBackgroundOperation(() => InitializeBundledActPluginResourcesAsync(
            cachedResourcesAvailable: false,
            attempt,
            attempt.Token));
    }

    private void CancelBundledActResourceDownload()
    {
        lock (resourcePackOperationLock)
        {
            bundledActResourceAttemptCancellation?.Cancel();
        }
    }

    private void StartHostResourceDownload()
    {
        CancellationTokenSource attempt;
        lock (resourcePackOperationLock)
        {
            if (hostResourceStatus.State == ResourcePackOperationState.Downloading)
            {
                return;
            }

            attempt = CancellationTokenSource.CreateLinkedTokenSource(
                independentHostStartupCancellation.Token);
            hostResourceAttemptCancellation = attempt;
            Volatile.Write(ref hostResourceStatus, ResourcePackOperationStatus.Downloading());
        }

        StartBackgroundOperation(async () =>
        {
            await InitializeHostResourcesAsync(
                    cachedResourcesAvailable: false,
                    attempt,
                    attempt.Token)
                .ConfigureAwait(false);
            // A retry after the startup check found no Host: start the extensions now instead of
            // waiting for the next game start. Before sign-in the runtime startup does this once
            // it sees the Host ready. A failed Host download no longer falls back to an older Host,
            // so this retry is the way back for players whose first download failed.
            if (GetHostResourceStatus().State == ResourcePackOperationState.Ready && cloudRuntimeInitialized)
            {
                await StartIndependentHostAsync(CurrentCloudRuntimeToken()).ConfigureAwait(false);
            }
        });
    }

    private void CancelHostResourceDownload()
    {
        lock (resourcePackOperationLock)
        {
            hostResourceAttemptCancellation?.Cancel();
        }
    }

    private async Task InitializeBundledActPluginResourcesAsync(
        bool cachedResourcesAvailable,
        CancellationTokenSource attempt,
        CancellationToken cancellationToken)
    {
        var progress = cachedResourcesAvailable
            ? null
            : new Progress<ResourcePackDownloadProgress>(value =>
                UpdateBundledActResourceProgress(attempt, value.Percent));
        try
        {
            var directory = await ResolveResourcePackWithTimeoutAsync(
                    "act-plugins",
                    BundledActPluginManager.DirectoryName,
                    cancellationToken,
                    progress)
                .ConfigureAwait(false);
            bundledPluginManager.LoadBundle(directory);
            UpdateBundledActResourceStatus(attempt, ResourcePackOperationStatus.Ready());
            logger.Information(
                $"Bundled ACT plugin resource pack is available under {directory}.");
            await services.Framework.RunOnFrameworkThread(
                    () =>
                    {
                        if (IsDactAccessAllowed())
                        {
                            thirdPartyPluginNoticeWindow.OpenRequiredAfterPluginUpdateWhenPending();
                        }
                    })
                .ConfigureAwait(false);
            if (IsDactAccessAllowed())
            {
                TryStartAutomaticBundledPluginUpdateCheck();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!bundledUpdateCancellation.IsCancellationRequested && !cachedResourcesAvailable)
            {
                UpdateBundledActResourceStatus(
                    attempt,
                    ResourcePackOperationStatus.Unavailable());
            }
        }
        catch (Exception ex)
        {
            if (!cachedResourcesAvailable)
            {
                UpdateBundledActResourceStatus(
                    attempt,
                    ResourcePackOperationStatus.Unavailable(ex.GetBaseException().Message));
            }
            logger.Warning(
                "Bundled ACT plugin resources are unavailable; DACT remains loaded and " +
                $"only bundled extensions are disabled: {ex.GetBaseException().Message}");
            await TryNotifyResourcePackFailureAsync(
                    text.Get("ACT 扩展资源下载失败；DACT 基础解析和界面仍可使用，可稍后重启重试。", "ACT extension resources could not be downloaded. DACT parsing and UI remain available; restart later to retry."),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CompleteResourcePackAttempt(attempt, bundled: true);
        }
    }

    private async Task InitializeHostResourcesAsync(
        bool cachedResourcesAvailable,
        CancellationTokenSource attempt,
        CancellationToken cancellationToken)
    {
        try
        {
            var progress = cachedResourcesAvailable
                ? null
                : new Progress<ResourcePackDownloadProgress>(value =>
                    UpdateHostResourceProgress(attempt, value.Percent));
            var directory = await ResolveResourcePackWithTimeoutAsync(
                    "host",
                    "host",
                    cancellationToken,
                    progress,
                    allowPreviousVersion: false)
                .ConfigureAwait(false);
            hostSupervisor.SetPackagedHostDirectory(directory);
            matchaHostSupervisor.SetPackagedHostDirectory(directory);
            genericHostSupervisor.SetPackagedHostDirectory(directory);
            UpdateHostResourceStatus(attempt, ResourcePackOperationStatus.Ready());
            await services.Framework.RunOnFrameworkThread(
                    () => coreResourceDownloadWindow.IsOpen = false)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!independentHostStartupCancellation.IsCancellationRequested &&
                !cachedResourcesAvailable)
            {
                UpdateHostResourceStatus(attempt, ResourcePackOperationStatus.Unavailable());
            }
        }
        catch (Exception ex)
        {
            if (!cachedResourcesAvailable)
            {
                UpdateHostResourceStatus(
                    attempt,
                    ResourcePackOperationStatus.Unavailable(ex.GetBaseException().Message));
                await TryOpenCoreResourceDownloadWindowAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            logger.Warning(
                "Compatibility Host resources are unavailable; DACT remains loaded and " +
                $"traditional ACT extensions stay disabled: {ex.GetBaseException().Message}");
            await TryNotifyResourcePackFailureAsync(
                    text.Get("兼容 Host 资源下载失败；DACT 基础解析和界面仍可使用，传统 ACT 扩展暂不可用。", "Compatibility Host resources could not be downloaded. DACT parsing and UI remain available; traditional ACT extensions are unavailable."),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CompleteResourcePackAttempt(attempt, bundled: false);
        }
    }

    private async Task<string> ResolveResourcePackWithTimeoutAsync(
        string packId,
        string localDirectoryName,
        CancellationToken cancellationToken,
        IProgress<ResourcePackDownloadProgress>? progress = null,
        bool allowPreviousVersion = true)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            return await resourcePackManager.ResolveDirectoryAsync(
                    packId,
                    localDirectoryName,
                    timeout.Token,
                    progress,
                    allowPreviousVersion)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            timeout.IsCancellationRequested &&
            !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Resource pack '{packId}' did not become available within three minutes.");
        }
    }

    private void UpdateBundledActResourceProgress(
        CancellationTokenSource attempt,
        int percent)
    {
        lock (resourcePackOperationLock)
        {
            if (!ReferenceEquals(bundledActResourceAttemptCancellation, attempt) ||
                bundledActResourceStatus.State != ResourcePackOperationState.Downloading)
            {
                return;
            }

            Volatile.Write(
                ref bundledActResourceStatus,
                ResourcePackOperationStatus.Downloading(percent));
        }
    }

    private void UpdateHostResourceProgress(CancellationTokenSource attempt, int percent)
    {
        lock (resourcePackOperationLock)
        {
            if (!ReferenceEquals(hostResourceAttemptCancellation, attempt) ||
                hostResourceStatus.State != ResourcePackOperationState.Downloading)
            {
                return;
            }

            Volatile.Write(ref hostResourceStatus, ResourcePackOperationStatus.Downloading(percent));
        }
    }

    private void UpdateBundledActResourceStatus(
        CancellationTokenSource attempt,
        ResourcePackOperationStatus status)
    {
        lock (resourcePackOperationLock)
        {
            if (ReferenceEquals(bundledActResourceAttemptCancellation, attempt))
            {
                Volatile.Write(ref bundledActResourceStatus, status);
            }
        }
    }

    private void UpdateHostResourceStatus(
        CancellationTokenSource attempt,
        ResourcePackOperationStatus status)
    {
        lock (resourcePackOperationLock)
        {
            if (ReferenceEquals(hostResourceAttemptCancellation, attempt))
            {
                Volatile.Write(ref hostResourceStatus, status);
            }
        }
    }

    private void CompleteResourcePackAttempt(CancellationTokenSource attempt, bool bundled)
    {
        lock (resourcePackOperationLock)
        {
            if (bundled && ReferenceEquals(bundledActResourceAttemptCancellation, attempt))
            {
                bundledActResourceAttemptCancellation = null;
            }
            else if (!bundled && ReferenceEquals(hostResourceAttemptCancellation, attempt))
            {
                hostResourceAttemptCancellation = null;
            }
        }
        attempt.Dispose();
    }

    private async Task TryOpenCoreResourceDownloadWindowAsync(
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await services.Framework.RunOnFrameworkThread(coreResourceDownloadWindow.Open)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.Warning($"Could not open the core-resource recovery dialog: {ex.Message}");
        }
    }

    private async Task TryNotifyResourcePackFailureAsync(
        string content,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await services.Framework.RunOnFrameworkThread(() =>
                services.NotificationManager.AddNotification(new Notification
                {
                    Title = text.Get("ACT 兼容资源不可用", "ACT compatibility resources unavailable"),
                    Content = content,
                    Type = NotificationType.Warning,
                })).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Notification failure is diagnostic-only and must not turn degradation into a crash.
            logger.Warning($"Could not show the resource-pack failure notification: {ex.Message}");
        }
    }

    private void StartBundledCactbotInitialization()
    {
        _ = StartCactbotOperation(
            EnsureBundledCactbotAsync);
    }

    private async Task EnsureBundledCactbotAsync(CancellationToken cancellationToken)
    {
        TrySetCactbotOperationStatus(CactbotOperationState.Checking);
        var gateAcquired = false;
        try
        {
            await cactbotFileOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;
            var bundledCactbotDirectory = await resourcePackManager.ResolveDirectoryAsync(
                    "cactbot",
                    BundledCactbotManager.DirectoryName,
                    cancellationToken)
                .ConfigureAwait(false);
            var bundledCactbotManager = new BundledCactbotManager(
                bundledCactbotDirectory,
                cactbotInstaller,
                directoryIsBundleRoot: true);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var installed = await bundledCactbotManager
                .EnsureCurrentAsync(
                    timeout.Token,
                    () => TrySetCactbotOperationStatus(CactbotOperationState.Installing))
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TrySetCactbotOperationStatus(CactbotOperationState.Ready))
            {
                return;
            }
            if (installed)
            {
                TryRunCactbotCompletion(
                    cancellationToken,
                    () => logger.Information(
                        $"Installed bundled Cactbot {bundledCactbotManager.BundledVersion} into this user's plugin configuration."));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!CactbotOperationLifecycle.CanPublishCompletion(
                    IsCactbotShutdownStarted(),
                    cancellationToken))
            {
                return;
            }
            TryRunCactbotCompletion(
                cancellationToken,
                () =>
                {
                    SetCactbotOperationStatus(CactbotOperationState.Error, ex.Message);
                    logger.Error(ex, "Bundled Cactbot installation failed.");
                });
        }
        finally
        {
            if (gateAcquired)
            {
                cactbotFileOperationGate.Release();
            }
        }
    }

    private void SaveConfigurationForFactoryReset()
    {
        if (factoryResetOperations.IsShutdownStarted)
        {
            throw new OperationCanceledException(
                "Plugin shutdown started before the factory-reset configuration save.",
                factoryResetOperations.ShutdownToken);
        }

        services.PluginInterface.SavePluginConfig(configuration);
    }

    private Task? StartCactbotOperation(Func<CancellationToken, Task> operation)
    {
        Task task;
        lock (cactbotTaskLock)
        {
            if (cactbotShutdownStarted)
            {
                return null;
            }

            task = Task.Run(
                () => operation(cactbotOperationCancellation.Token),
                CancellationToken.None);
            cactbotTasks.Add(task);
        }

        _ = task.ContinueWith(
            completedTask =>
            {
                var failure = completedTask.Exception?.GetBaseException();
                if (failure is not null)
                {
                    TryRunCactbotCompletion(
                        CancellationToken.None,
                        () => logger.Error(
                            failure,
                            "Cactbot background operation failed outside its worker error boundary."));
                }

                lock (cactbotTaskLock)
                {
                    cactbotTasks.Remove(completedTask);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task;
    }

    private CactbotOperationStatus GetCactbotOperationStatus()
    {
        lock (cactbotStatusLock)
        {
            return cactbotOperationStatus;
        }
    }

    private void SetCactbotOperationStatus(CactbotOperationState state, string? errorMessage = null)
    {
        lock (cactbotStatusLock)
        {
            cactbotOperationStatus = new CactbotOperationStatus(state, errorMessage);
        }
    }

    private bool TrySetCactbotOperationStatus(
        CactbotOperationState state,
        string? errorMessage = null)
        => TryRunCactbotCompletion(
            CancellationToken.None,
            () => SetCactbotOperationStatus(state, errorMessage));

    private bool TryRunCactbotCompletion(
        CancellationToken cancellationToken,
        Action action)
    {
        lock (cactbotTaskLock)
        {
            if (!CactbotOperationLifecycle.CanPublishCompletion(
                    cactbotShutdownStarted,
                    cancellationToken))
            {
                return false;
            }

            action();
            return true;
        }
    }

    private Task PublishCactbotInstalledNotificationAsync(CancellationToken cancellationToken)
    {
        lock (cactbotTaskLock)
        {
            return CactbotOperationLifecycle.PublishIfActiveAsync(
                cactbotShutdownStarted,
                cancellationToken,
                () => services.Framework.RunOnFrameworkThread(() =>
                {
                    TryRunCactbotCompletion(
                        cancellationToken,
                        () => services.NotificationManager.AddNotification(new()
                        {
                            Title = text.Get("ACT 兼容", "ACT Compat"),
                            Content = text.Get("Cactbot 资源已安装。重启解析器以加载 OverlayPlugin 事件源。", "Cactbot resources installed. Restart the parser to load the OverlayPlugin event source."),
                        }));
                }));
        }
    }

    private bool IsCactbotShutdownStarted()
    {
        lock (cactbotTaskLock)
        {
            return cactbotShutdownStarted;
        }
    }

    private void BeginCactbotShutdown()
    {
        var shouldCancel = false;
        lock (cactbotTaskLock)
        {
            if (!cactbotShutdownStarted)
            {
                cactbotShutdownStarted = true;
                shouldCancel = true;
            }
        }

        if (shouldCancel)
        {
            cactbotOperationCancellation.Cancel();
        }
    }

    private Task? StartBackgroundOperation(Func<Task> operation, Action? onCompleted = null)
    {
        lock (backgroundOperationLock)
        {
            if (backgroundOperationShutdownStarted)
            {
                return null;
            }

            // Prune completed tasks synchronously under the lock so long sessions do not retain
            // finished state machines/closures, without creating detached continuations that could
            // race ALC teardown.
            backgroundOperations.RemoveAll(static existing => existing.IsCompleted);
            var task = Task.Run(async () =>
            {
                try
                {
                    // A queued task may not begin executing until after a live ban has closed
                    // the public UI; re-check at execution time as well as at registration time.
                    if (Volatile.Read(ref cloudAccessBlocked) != 0)
                    {
                        return;
                    }
                    await operation().ConfigureAwait(false);
                }
                finally
                {
                    // Release admission inside the tracked task, including skipped work;
                    // no detached continuation may survive the plugin's unload join.
                    onCompleted?.Invoke();
                }
            }, CancellationToken.None);
            backgroundOperations.Add(task);
            return task;
        }
    }

    private void BeginBackgroundOperationShutdown()
    {
        lock (backgroundOperationLock)
        {
            backgroundOperationShutdownStarted = true;
        }

        // The automatic FFLogs sign-in may be waiting for the Host package; unload joins every
        // background task and must not wait with it.
        fflogsUploadStartupCancellation.Cancel();
    }

    private async Task ShutdownBackgroundOperationsAsync()
    {
        Task[] tasks;
        lock (backgroundOperationLock)
        {
            backgroundOperationShutdownStarted = true;
            tasks = backgroundOperations.ToArray();
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex.GetBaseException(), "A tracked plugin operation failed during shutdown.");
        }
    }

    private Task ShutdownCactbotOperationsAsync()
    {
        BeginCactbotShutdown();
        lock (cactbotTaskLock)
        {
            cactbotShutdownTask ??= ShutdownCactbotOperationsCoreAsync(cactbotTasks.ToArray());
            return cactbotShutdownTask;
        }
    }

    private async Task ShutdownCactbotOperationsCoreAsync(Task[] tasks)
    {
        try
        {
            // Cancellation is cooperative, so unloading must join every tracked operation.
            // Abandoning one here would keep plugin code alive after its ALC is released.
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Cactbot background shutdown failed.");
        }

        DisposeCactbotCancellation();
    }

    private void DisposeCactbotCancellation()
    {
        if (Interlocked.Exchange(ref cactbotCancellationDisposed, 1) == 0)
        {
            cactbotOperationCancellation.Dispose();
        }
    }

    private Task<string> StartFactoryReset()
        => factoryResetOperations.Start();

    private bool StartCloudOperation(Func<CancellationToken, Task> operation)
    {
        return cloudOperationGuard.TryStart(StartBackgroundOperation, async () =>
        {
            try
            {
                await operation(cloudOperationCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cloudOperationCancellation.IsCancellationRequested)
            {
                // Plugin unload cancels the request before stopping the account program.
            }
            catch (Exception ex)
            {
                accountClient.ReportFailure(ex);
                logger.Error(ex, "Cloud account operation failed.");
            }
        });
    }

    private void StartAccountRequest(AccountRequest request)
        => StartCloudOperation(token => accountClient.SendAsync(request, token));

    // 表单要等这一次的结果。状态栏里的消息是所有云操作共用的，分不清是谁失败了。
    private Task<string?> RunAccountForm(Func<CancellationToken, Task<AccountResponse>> send)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = StartCloudOperation(async token =>
        {
            try
            {
                var response = await send(token).ConfigureAwait(false);
                result.TrySetResult(response.Ok ? null : response.Message ?? string.Empty);
            }
            finally
            {
                // 被封禁或卸载打断时没有结果；这些情况有自己的界面。
                result.TrySetResult(string.Empty);
            }
        });
        if (!started) result.TrySetResult("另一个操作还没结束，请稍后再试。");
        return result.Task;
    }

    private void StartCloudUpload()
        => StartCloudOperation(token => RunCloudFileOperationAsync(
            async operationToken =>
            {
                var uploaded = await accountBackups.UploadAsync(automatic: false, operationToken).ConfigureAwait(false);
                if (uploaded)
                {
                    Interlocked.Exchange(ref cloudAutoSyncDueUtcTicks, 0);
                }
                return uploaded;
            },
            keepStoppedAfterSuccess: false,
            token));

    private void ScheduleCloudStartupSync(DateTimeOffset now)
    {
        if (Volatile.Read(ref pluginDisposing) != 0 ||
            Interlocked.Exchange(ref cloudStartupSyncRequested, 1) != 0)
        {
            return;
        }

        // One content-deduplicated check per game process captures the previous session's
        // final files without delaying shutdown or reacting to every file-system event.
        Interlocked.Exchange(
            ref cloudAutoSyncDueUtcTicks,
            now.UtcDateTime.Ticks);
    }

    private void TryStartCloudAutoSync(DateTimeOffset now)
    {
        if (!configuration.AutoCloudSyncEnabled)
        {
            return;
        }

        var nowTicks = now.UtcDateTime.Ticks;
        var dueTicks = Volatile.Read(ref cloudAutoSyncDueUtcTicks);
        if (dueTicks == 0 || dueTicks > nowTicks)
        {
            return;
        }
        if (cloudOperationGuard.IsBusy || accountClient.Snapshot.IsBusy ||
            services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] ||
            !cloudRuntimeTransitionTask.IsCompletedSuccessfully ||
            Interlocked.CompareExchange(ref cloudAutoSyncRunning, 1, 0) != 0)
        {
            return;
        }

        // Refuse to upload an older on-disk main configuration. A failed save is surfaced
        // in the cloud page and retried later, while DACT keeps its current runtime state.
        if (!TrySaveConfiguration())
        {
            Interlocked.Exchange(
                ref cloudAutoSyncDueUtcTicks,
                now.Add(CloudAutoSyncRetryDelay).UtcDateTime.Ticks);
            Interlocked.Exchange(ref cloudAutoSyncRunning, 0);
            return;
        }
        Interlocked.Exchange(ref cloudAutoSyncDueUtcTicks, 0);
        // The startup check is content-deduplicated. A manual upload remains available when
        // the user needs a fresh snapshot during the same game session.
        if (!StartCloudOperation(async token =>
        {
            try
            {
                await accountBackups.UploadAsync(automatic: true, token).ConfigureAwait(false);
                if (accountClient.Snapshot is { IsSignedIn: true, StatusIsError: true })
                {
                    Interlocked.Exchange(
                        ref cloudAutoSyncDueUtcTicks,
                        DateTimeOffset.UtcNow.Add(CloudAutoSyncRetryDelay).UtcDateTime.Ticks);
                }
            }
            finally
            {
                Interlocked.Exchange(ref cloudAutoSyncRunning, 0);
            }
        }))
        {
            // A manual click can win admission after the earlier check. Preserve
            // this one-shot request instead of leaving auto-sync permanently busy.
            Interlocked.CompareExchange(ref cloudAutoSyncDueUtcTicks, dueTicks, 0);
            Interlocked.Exchange(ref cloudAutoSyncRunning, 0);
        }
    }

    private void StartCloudRestore(string backupId)
        => StartCloudOperation(token => RunCloudFileOperationAsync(
            operationToken => accountBackups.RestoreAsync(backupId, operationToken),
            keepStoppedAfterSuccess: true,
            token));

    private void StartCloudRollback()
        => StartCloudOperation(token => RunCloudFileOperationAsync(
            accountBackups.RollbackAsync,
            keepStoppedAfterSuccess: true,
            token));

    private async Task RunCloudFileOperationAsync(
        Func<CancellationToken, Task<bool>> operation,
        bool keepStoppedAfterSuccess,
        CancellationToken shutdownToken)
    {
        if (!IsDactAccessAllowed())
        {
            throw new InvalidOperationException("请先登录 DACT 账号。");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        await cloudRuntimeTransitionTask.WaitAsync(timeout.Token).ConfigureAwait(false);
        // Captured after the sign-in transition has created its session: restarting the
        // components this operation stops belongs to that session only.
        var sessionToken = CurrentCloudRuntimeToken();
        // Finish all one-shot startup writers before taking the file-operation locks;
        // otherwise an early restore could be overwritten after this method releases them.
        await lifecycle.WaitForStartupAsync(timeout.Token).ConfigureAwait(false);
        await bundledActPluginInitializationTask.WaitAsync(timeout.Token).ConfigureAwait(false);
        await independentHostStartupTask.WaitAsync(timeout.Token).ConfigureAwait(false);
        var cactbotGateAcquired = false;
        var hostTopologyAcquired = false;
        try
        {
            await cactbotFileOperationGate.WaitAsync(timeout.Token).ConfigureAwait(false);
            cactbotGateAcquired = true;
            await EnterHostTopologyAsync("cloud file operation", timeout.Token).ConfigureAwait(false);
            hostTopologyAcquired = true;
            var parserWasRunning = parserEngine.Status.State == ParserState.Running;
            var sharedWasRunning = hostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var matchaWasRunning = matchaHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var genericWasRunning = genericHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var completed = false;
            var runtimeQuiesceStarted = false;
            var runtimeRecoveryAttempted = false;
            try
            {
                // A consistent account snapshot requires every parser and ACT extension writer
                // to release its files before export or transactional replacement starts.
                if (!TrySaveConfiguration())
                {
                    throw new IOException("无法保存当前 DACT 主配置，云端操作已取消。");
                }
                runtimeQuiesceStarted = true;
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                if (matchaWasRunning)
                {
                    await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (genericWasRunning)
                {
                    await genericHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (sharedWasRunning)
                {
                    await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (parserWasRunning)
                {
                    await parserEngine.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (!TrySaveConfiguration())
                {
                    throw new IOException("停止运行组件后仍无法保存 DACT 主配置，云端操作已取消。");
                }

                completed = await operation(timeout.Token).ConfigureAwait(false);
                if (keepStoppedAfterSuccess && completed)
                {
                    try
                    {
                        ApplyRestoredConfigurationToMemory();
                    }
                    catch (Exception applyFailure)
                    {
                        // Plugin unload always saves the live configuration object. If the
                        // restored JSON cannot replace that object, roll the files back now
                        // so unload cannot overwrite a partially accepted cloud restore.
                        using var rollbackTimeout =
                            CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
                        rollbackTimeout.CancelAfter(TimeSpan.FromMinutes(1));
                        var rolledBack = await accountBackups.RollbackAsync(rollbackTimeout.Token)
                            .ConfigureAwait(false);
                        if (!rolledBack)
                        {
                            throw new AggregateException(
                                "Cloud files were restored but could not be loaded or rolled back.",
                                applyFailure);
                        }
                        ApplyRestoredConfigurationToMemory();
                        completed = false;
                        throw new InvalidDataException(
                            "Restored configuration could not be loaded; the original files were recovered.",
                            applyFailure);
                    }
                }
                if (!keepStoppedAfterSuccess || !completed)
                {
                    runtimeRecoveryAttempted = true;
                    await RestoreCloudOperationRuntimeWithFreshDeadlineAsync(
                            parserWasRunning,
                            sharedWasRunning,
                            matchaWasRunning,
                            genericWasRunning,
                            shutdownToken,
                            sessionToken)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception operationFailure)
            {
                if (!completed &&
                    runtimeQuiesceStarted &&
                    !runtimeRecoveryAttempted &&
                    !shutdownToken.IsCancellationRequested)
                {
                    try
                    {
                        await RestoreCloudOperationRuntimeWithFreshDeadlineAsync(
                                parserWasRunning,
                                sharedWasRunning,
                                matchaWasRunning,
                                genericWasRunning,
                                shutdownToken,
                                sessionToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception recoveryFailure)
                    {
                        throw new AggregateException(
                            "Cloud file operation failed and the previous runtime could not be restored.",
                            operationFailure,
                            recoveryFailure);
                    }
                }
                throw;
            }
        }
        finally
        {
            if (hostTopologyAcquired)
            {
                hostTopologyLock.Release();
            }
            if (cactbotGateAcquired)
            {
                cactbotFileOperationGate.Release();
            }
        }
    }

    private async Task RestoreCloudOperationRuntimeWithFreshDeadlineAsync(
        bool parserWasRunning,
        bool sharedWasRunning,
        bool matchaWasRunning,
        bool genericWasRunning,
        CancellationToken shutdownToken,
        CancellationToken sessionToken)
    {
        var failures = new List<Exception>();
        if (sharedWasRunning)
        {
            await RestoreAsync(async token =>
            {
                await hostSupervisor.StartAsync(token).ConfigureAwait(false);
                await hostSupervisor.WaitForPluginStartupAsync(token).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        if (parserWasRunning)
        {
            await RestoreAsync(token => parserEngine.StartAsync(token)).ConfigureAwait(false);
        }
        if (matchaWasRunning && hostSupervisor.Snapshot.State == HostSupervisorState.Running)
        {
            await RestoreAsync(token => StartMatchaAfterSharedHostAsync(token, throwOnFailure: true))
                .ConfigureAwait(false);
        }
        if (genericWasRunning)
        {
            await RestoreAsync(token => StartGenericHostAsync(token)).ConfigureAwait(false);
        }

        if (failures.Count == 1)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }
        if (failures.Count > 1)
        {
            throw new AggregateException(
                "Several runtime components could not be restored after the cloud operation.",
                failures);
        }

        // File/network work owns its own deadline, and so does every component here: one
        // Host failing or using its whole window must not leave the parser or another Host
        // stopped, because nothing restarts a maintenance-stopped Host automatically.
        async Task RestoreAsync(Func<CancellationToken, Task> restore)
        {
            if (!IsDactAccessAllowed() || sessionToken.IsCancellationRequested)
            {
                // A ban or sign-out can arrive while a cloud snapshot owns the topology lock.
                // Its finally path must never restart components after enforcement began, and
                // a quick re-sign-in must not inherit this old session's restart.
                return;
            }

            using var recoveryTimeout =
                CancellationTokenSource.CreateLinkedTokenSource(shutdownToken, sessionToken);
            recoveryTimeout.CancelAfter(TimeSpan.FromMinutes(1));
            try
            {
                await restore(recoveryTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
            {
                // Sign-out owns the final stop; an interrupted restart is not a failure.
            }
            catch (Exception ex)
            {
                failures.Add(ex);
            }
        }
    }

    private void ApplyRestoredConfigurationToMemory()
    {
        var configurationRoot = Path.GetDirectoryName(paths.ConfigDirectory)
                                ?? throw new InvalidOperationException(
                                    "DACT configuration directory has no parent directory.");
        var configurationPath = Path.Combine(configurationRoot, "DalamudActCompat.json");
        var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<PluginConfiguration>(
                           File.ReadAllText(configurationPath))
                       ?? throw new InvalidDataException(
                           "Restored DACT configuration JSON is empty.");
        restored.ApplyMigrations();
        configuration.RestoreFrom(restored);
        actRuntime?.ApplyGameUiFusionSettings();
    }

    private async Task<string> FactoryResetCoreAsync(CancellationToken shutdownToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        // Rollback of the reset's own files always runs; restarting the parser or Hosts
        // afterwards is only allowed for the sign-in session that requested the reset.
        using var runtimeResume = CancellationTokenSource.CreateLinkedTokenSource(
            shutdownToken,
            CurrentCloudRuntimeToken());
        var fileGateAcquired = false;
        var topologyAcquired = false;
        try
        {
            // Each lock is released only if it was acquired: a deadline that expires while
            // waiting for the topology lock must not leak the file-operation gate.
            await cactbotFileOperationGate.WaitAsync(timeout.Token).ConfigureAwait(false);
            fileGateAcquired = true;
            await EnterHostTopologyAsync("factory reset", timeout.Token).ConfigureAwait(false);
            topologyAcquired = true;
            var hostWasRunning = hostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var matchaWasRunning =
                matchaHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var genericWasRunning =
                genericHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            try
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                if (matchaWasRunning)
                {
                    await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (genericWasRunning)
                {
                    await genericHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                if (hostWasRunning)
                {
                    await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }

                return await factoryResetService
                    .ResetAsync(timeout.Token, runtimeResume.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception resetFailure)
            {
                var restoreFailures = new List<Exception>();
                using var restore = CancellationTokenSource.CreateLinkedTokenSource(
                    timeout.Token,
                    runtimeResume.Token);
                if (hostWasRunning && !runtimeResume.IsCancellationRequested &&
                    IsDactAccessAllowed())
                {
                    try
                    {
                        await hostSupervisor.StartAsync(restore.Token).ConfigureAwait(false);
                        await hostSupervisor.WaitForPluginStartupAsync(restore.Token)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        restoreFailures.Add(ex);
                    }
                }
                if (matchaWasRunning &&
                    hostSupervisor.Snapshot.State == HostSupervisorState.Running &&
                    !runtimeResume.IsCancellationRequested &&
                    IsDactAccessAllowed())
                {
                    try
                    {
                        await StartMatchaAfterSharedHostAsync(
                                restore.Token,
                                throwOnFailure: true)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        restoreFailures.Add(ex);
                    }
                }
                if (genericWasRunning && !runtimeResume.IsCancellationRequested)
                {
                    try
                    {
                        await StartGenericHostAsync(restore.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        restoreFailures.Add(ex);
                    }
                }

                if (restoreFailures.Count > 0)
                {
                    throw new AggregateException(
                        "Factory reset failed and one or more Host processes could not be restored.",
                        [resetFailure, .. restoreFailures]);
                }

                throw;
            }
        }
        finally
        {
            if (topologyAcquired)
            {
                hostTopologyLock.Release();
            }
            if (fileGateAcquired)
            {
                cactbotFileOperationGate.Release();
            }
        }
    }

    private void InstallActPlugin(string packagePath)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            logger.Warning("Usage: /actcompat install <path-to-plugin.dll-or-zip>");
            return;
        }

        var normalizedPackagePath = packagePath.Trim('"');
        SetPluginInstallStatus(new ThirdPartyPluginInstallStatus(
            ThirdPartyPluginInstallState.Preflighting,
            Path.GetFileNameWithoutExtension(normalizedPackagePath),
            Detail: "正在进行安全静态预检；此阶段不会执行 DLL。"));
        StartBackgroundOperation(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var installed = await packageInstaller.InstallAsync(
                    normalizedPackagePath,
                    timeout.Token, userInitiated: true).ConfigureAwait(false);
                // A changed DLL needs fresh consent even when an older version was trusted.
                configuration.DisabledActPluginIds.Add(installed.Manifest.Id);
                configuration.TrustedGenericActPluginIds.Remove(installed.Manifest.Id);
                configuration.ActPluginPermissions.Remove(installed.Manifest.Id);
                SaveConfiguration();
                SetPluginInstallStatus(CreatePermissionPrompt(installed));
                ApplyActPermissionChanges();
                logger.Information(
                    $"Static preflight completed for manually imported ACT plugin {installed.Manifest.Name} {installed.Manifest.Version}; waiting for user permission.");
            }
            catch (Exception ex)
            {
                SetPluginInstallStatus(new ThirdPartyPluginInstallStatus(
                    ThirdPartyPluginInstallState.Failed,
                    Path.GetFileNameWithoutExtension(normalizedPackagePath),
                    Detail: ex.GetBaseException().Message,
                    Diagnostic: ex.ToString()));
                logger.Error(ex, "ACT plugin package installation failed.");
            }
        });
    }

    private ThirdPartyPluginInstallStatus GetPluginInstallStatus()
    {
        lock (pluginInstallStatusLock)
        {
            return pluginInstallStatus;
        }
    }

    private void SetPluginInstallStatus(ThirdPartyPluginInstallStatus status)
    {
        lock (pluginInstallStatusLock)
        {
            pluginInstallStatus = status;
        }

        QueuePluginInstallFeedback(status);
    }

    private void DismissPluginInstallFailure()
    {
        lock (pluginInstallStatusLock)
        {
            if (pluginInstallStatus.State == ThirdPartyPluginInstallState.Failed)
            {
                // Dismissing removes only transient UI feedback; installed files and the
                // package selected by the user are outside this in-memory status object.
                pluginInstallStatus = new ThirdPartyPluginInstallStatus(
                    ThirdPartyPluginInstallState.Idle);
            }
        }
    }

    private void QueuePluginInstallFeedback(ThirdPartyPluginInstallStatus status)
    {
        var content = status.State switch
        {
            ThirdPartyPluginInstallState.AwaitingPermission =>
                text.Format($"{status.DisplayName} 预检完成，请查看权限并决定是否启用。", $"{status.DisplayName} passed preflight. Review permissions and decide whether to enable it."),
            ThirdPartyPluginInstallState.Ready =>
                text.Format($"{status.DisplayName} 已通过运行时预检并启用。", $"{status.DisplayName} passed runtime preflight and is enabled."),
            ThirdPartyPluginInstallState.Removed =>
                text.Format($"{status.DisplayName} 已删除，原文件保存在备份目录。", $"{status.DisplayName} removed. Original files are saved in the backup directory."),
            ThirdPartyPluginInstallState.Failed =>
                text.Format($"{status.DisplayName} 操作失败：{status.Detail}", $"{status.DisplayName} operation failed: {status.Detail}"),
            _ => null,
        };
        if (content is null)
        {
            return;
        }

        try
        {
            _ = services.Framework.RunOnFrameworkThread(() =>
            {
                if (status.State is ThirdPartyPluginInstallState.AwaitingPermission or
                    ThirdPartyPluginInstallState.Failed)
                {
                    // Authorization and import failures both require a user decision, so place
                    // their modal in front instead of leaving feedback below a scrollable page.
                    settingsWindow.ShowExtensionsPage();
                }

                services.NotificationManager.AddNotification(new Notification
                {
                    Title = text.Get("第三方 ACT 插件", "Third-party ACT plugin"),
                    Content = content,
                    Type = status.State == ThirdPartyPluginInstallState.Failed
                        ? NotificationType.Error
                        : NotificationType.Info,
                });
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Could not display third-party ACT plugin install feedback.");
        }
    }

    private static ThirdPartyPluginInstallStatus CreatePermissionPrompt(
        InstalledActPlugin installed)
        => new(
            ThirdPartyPluginInstallState.AwaitingPermission,
            installed.Manifest.Name,
            installed.Manifest.Id,
            installed.Manifest.Version,
            ActPluginPackageInstaller.GetRequestedCapabilities(installed.Manifest)
                .Concat(BundledActPluginCapabilities.FullPermissionConfirmation
                    .Append((PluginId: SilverDasherCompatibility.PluginId, Capabilities: BundledActPluginCapabilities.SilverDasher))
                    .FirstOrDefault(entry => entry.PluginId.Equals(installed.Manifest.Id, StringComparison.OrdinalIgnoreCase))
                    .Capabilities ?? [])
                .Distinct().ToArray(),
            "静态预检已通过。允许后，该 DLL 将在对应的兼容 Host 中运行。");

    private void RequestGenericPluginAuthorization(string pluginId)
    {
        var installed = packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .FirstOrDefault(plugin => string.Equals(
                plugin.Manifest.Id,
                pluginId,
                StringComparison.OrdinalIgnoreCase));
        if (installed is null || !ActPluginPackageInstaller.IsUserManaged(installed.Manifest))
        {
            return;
        }

        SetPluginInstallStatus(CreatePermissionPrompt(installed));
    }

    private void DenyPendingGenericPlugin()
    {
        var pending = GetPluginInstallStatus();
        if (pending.State != ThirdPartyPluginInstallState.AwaitingPermission ||
            string.IsNullOrWhiteSpace(pending.PluginId))
        {
            return;
        }

        configuration.DisabledActPluginIds.Add(pending.PluginId);
        configuration.TrustedGenericActPluginIds.Remove(pending.PluginId);
        configuration.ActPluginPermissions.Remove(pending.PluginId);
        SaveConfiguration();
        SetPluginInstallStatus(pending with
        {
            State = ThirdPartyPluginInstallState.Denied,
            Detail = "已安装但未授权，因此保持禁用；可稍后在扩展列表中重新授权。",
        });
        ApplyActPermissionChanges();
    }

    private void ApprovePendingGenericPlugin()
    {
        var pending = GetPluginInstallStatus();
        if (pending.State != ThirdPartyPluginInstallState.AwaitingPermission ||
            string.IsNullOrWhiteSpace(pending.PluginId))
        {
            return;
        }

        SetPluginInstallStatus(pending with
        {
            State = ThirdPartyPluginInstallState.StartingHost,
            Detail = "权限已确认，正在启动对应 Host 并执行运行时加载检查。",
        });
        StartBackgroundOperation(async () =>
        {
            try
            {
                // Consent applies to this preflight's exact capability list, not grants
                // retained from an older DLL or manifest with the same plugin id.
                configuration.ActPluginPermissions.Remove(pending.PluginId);
                foreach (var capability in pending.Capabilities)
                {
                    configuration.SetActCapability(pending.PluginId, capability, true);
                }

                configuration.TrustedGenericActPluginIds.Add(pending.PluginId);
                configuration.DisabledActPluginIds.Remove(pending.PluginId);
                SaveConfiguration();

                await EnterHostTopologyAsync("plugin approval preflight").ConfigureAwait(false);
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    await StopPluginHostForPackageChangeAsync(pending.PluginId, timeout.Token).ConfigureAwait(false);
                    await StartPluginHostAfterPackageChangeAsync(pending.PluginId, userRequested: true, timeout.Token).ConfigureAwait(false);
                    if (!IsDactAccessAllowed())
                    {
                        return;
                    }
                    var target = GetInstalledPluginHost(pending.PluginId);
                    await target.WaitForPluginStartupAsync(timeout.Token)
                        .ConfigureAwait(false);
                    var initStage = await target.WaitForPluginStageAsync(
                            pending.PluginId,
                            "InitPlugin",
                            timeout.Token)
                        .ConfigureAwait(false);
                    if (!string.Equals(
                            initStage.State,
                            "success",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            initStage.Detail ?? "Host 未报告插件初始化成功。");
                    }
                }
                finally
                {
                    hostTopologyLock.Release();
                }

                SetPluginInstallStatus(pending with
                {
                    State = ThirdPartyPluginInstallState.Ready,
                    Detail = "运行时预检通过，插件已在对应 Host 中启用。",
                });
            }
            catch (Exception ex)
            {
                configuration.DisabledActPluginIds.Add(pending.PluginId);
                SaveConfiguration();
                var cleanupDetail = string.Empty;
                try
                {
                    await EnterHostTopologyAsync("plugin preflight cleanup").ConfigureAwait(false);
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                        // A failed InitPlugin can leave handlers behind, so only a fresh
                        // process may continue serving the other trusted generic plugins.
                        await StopPluginHostForPackageChangeAsync(pending.PluginId, timeout.Token).ConfigureAwait(false);
                        await StartPluginHostAfterPackageChangeAsync(pending.PluginId, userRequested: false, timeout.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        hostTopologyLock.Release();
                    }
                }
                catch (Exception cleanupFailure)
                {
                    cleanupDetail = $"；通用 Host 清理也失败：{cleanupFailure.GetBaseException().Message}";
                    logger.Error(
                        cleanupFailure,
                        "Generic ACT Host cleanup failed after a plugin preflight error.");
                }

                SetPluginInstallStatus(pending with
                {
                    State = ThirdPartyPluginInstallState.Failed,
                    Detail = $"运行时预检失败，插件已重新禁用：{ex.GetBaseException().Message}{cleanupDetail}",
                    Diagnostic = ex.ToString(),
                });
                logger.Error(ex, $"Generic ACT plugin runtime preflight failed: {pending.PluginId}.");
            }
        });
    }

    private void UninstallGenericActPlugin(string pluginId)
    {
        var installed = packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .FirstOrDefault(plugin => string.Equals(
                plugin.Manifest.Id,
                pluginId,
                StringComparison.OrdinalIgnoreCase));
        if (installed is null || !ActPluginPackageInstaller.IsUserManaged(installed.Manifest))
        {
            return;
        }

        SetPluginInstallStatus(new ThirdPartyPluginInstallStatus(
            ThirdPartyPluginInstallState.Removing,
            installed.Manifest.Name,
            installed.Manifest.Id,
            installed.Manifest.Version,
            Detail: "正在安全停止对应 Host 并删除插件。"));
        StartBackgroundOperation(async () =>
        {
            try
            {
                string? backupDirectory;
                await EnterHostTopologyAsync("plugin uninstall").ConfigureAwait(false);
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await StopPluginHostForPackageChangeAsync(pluginId, timeout.Token).ConfigureAwait(false);
                    try
                    {
                        backupDirectory = await packageInstaller.UninstallAsync(
                                installed.Manifest.Id,
                                timeout.Token)
                            .ConfigureAwait(false);
                        configuration.DisabledActPluginIds.Remove(installed.Manifest.Id);
                        configuration.TrustedGenericActPluginIds.Remove(installed.Manifest.Id);
                        configuration.ActPluginPermissions.Remove(installed.Manifest.Id);
                        SaveConfiguration();
                    }
                    finally
                    {
                        await StartPluginHostAfterPackageChangeAsync(pluginId, userRequested: false, timeout.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    hostTopologyLock.Release();
                }

                SetPluginInstallStatus(new ThirdPartyPluginInstallStatus(
                    ThirdPartyPluginInstallState.Removed,
                    installed.Manifest.Name,
                    installed.Manifest.Id,
                    installed.Manifest.Version,
                    Detail: backupDirectory is null
                        ? "插件目录已不存在，相关授权记录已清理。"
                        : "插件已从扩展列表移除，原文件保存在插件备份目录。"));
                logger.Information(
                    $"Uninstalled generic ACT plugin {installed.Manifest.Id}; backup={backupDirectory ?? "none"}.");
            }
            catch (Exception ex)
            {
                SetPluginInstallStatus(new ThirdPartyPluginInstallStatus(
                    ThirdPartyPluginInstallState.Failed,
                    installed.Manifest.Name,
                    installed.Manifest.Id,
                    installed.Manifest.Version,
                    Detail: $"删除失败：{ex.GetBaseException().Message}",
                    Diagnostic: ex.ToString()));
                logger.Error(ex, $"Could not uninstall generic ACT plugin {installed.Manifest.Id}.");
            }
        });
    }

    private bool HasManualPluginConsent(InstalledActPlugin plugin)
        => !ActPluginPackageInstaller.RequiresManualAuthorization(plugin.Manifest) ||
           configuration.TrustedGenericActPluginIds.Contains(plugin.Manifest.Id);

    private ActHostSupervisor GetInstalledPluginHost(string pluginId)
        => pluginId.Equals("matcha", StringComparison.OrdinalIgnoreCase) ? matchaHostSupervisor
            : ActPluginPackageInstaller.IsSpecializedPluginId(pluginId) ? hostSupervisor : genericHostSupervisor;

    private async Task StopPluginHostForPackageChangeAsync(string pluginId, CancellationToken cancellationToken)
    {
        var target = GetInstalledPluginHost(pluginId);
        // A shared-host restart also invalidates Matcha's dependency on that host.
        if (target == hostSupervisor || target == matchaHostSupervisor)
        {
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            if (matchaHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
                await matchaHostSupervisor.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        if (target.Snapshot.State != HostSupervisorState.Stopped)
            await target.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    // Only consenting to a plugin is an explicit start. Removing one, or cleaning up after a
    // failed preflight, restores the previous topology and must keep a user's Host pause.
    private async Task StartPluginHostAfterPackageChangeAsync(
        string pluginId,
        bool userRequested,
        CancellationToken cancellationToken)
    {
        if (!IsDactAccessAllowed()) return;
        var target = GetInstalledPluginHost(pluginId);
        if (target == genericHostSupervisor)
            await StartGenericHostAsync(cancellationToken, userRequested).ConfigureAwait(false);
        else
        {
            if (target == hostSupervisor)
            {
                if (userRequested)
                    await hostSupervisor.StartAsync(cancellationToken).ConfigureAwait(false);
                else if (!await hostSupervisor.StartAutomaticallyAsync(cancellationToken).ConfigureAwait(false))
                    return;
                await hostSupervisor.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
            }
            if (hostSupervisor.Snapshot.State == HostSupervisorState.Running)
                await StartMatchaAfterSharedHostAsync(cancellationToken, throwOnFailure: true,
                    userRequested: userRequested && target == matchaHostSupervisor).ConfigureAwait(false);
        }
    }

    private async Task<BundledPluginInstallOutcome> InstallBundledPluginsAsync(
        IReadOnlyList<BundledActPluginDescriptor> plugins)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            bundledUpdateCancellation.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        // Installing completes regardless of sign-out; resuming the parser and Hosts belongs
        // to the session that paused them and ends with it.
        var sessionToken = CurrentCloudRuntimeToken();
        await EnterHostTopologyAsync("bundled plugin install", timeout.Token).ConfigureAwait(false);
        try
        {
            using var resume = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, sessionToken);
            var hostWasRunning = hostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var parserWasRunning = parserEngine.Status.State == ParserState.Running;
            var matchaWasRunning =
                matchaHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var installCommitted = false;
            Exception? runtimeRecoveryFailure = null;
            try
            {
                if (matchaWasRunning)
                {
                    Volatile.Write(ref matchaEventsEnabled, 0);
                    actRuntime.SetNetworkSentCaptureEnabled(false);
                    await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }

                await BundledPluginInstallCoordinator.ExecuteAsync(
                        hostWasRunning,
                        parserWasRunning,
                        hostSupervisor.StopAsync,
                        parserEngine.StopAsync,
                        async cancellationToken =>
                        {
                            await bundledPluginManager
                                .InstallAndAcknowledgeAsync(plugins, cancellationToken)
                                .ConfigureAwait(false);
                            SaveConfiguration();
                            // The packages and disclosure keys are durable at this point. A later
                            // Host fault is a runtime recovery problem, not an installation rollback.
                            installCommitted = true;
                        },
                        hostSupervisor.StartAsync,
                        parserEngine.StartAsync,
                        () => !bundledUpdateCancellation.IsCancellationRequested &&
                              !sessionToken.IsCancellationRequested &&
                              IsDactAccessAllowed(),
                        timeout.Token,
                        TimeSpan.FromSeconds(20),
                        sessionToken)
                    .ConfigureAwait(false);
            }
            catch (Exception recoveryFailure) when (installCommitted)
            {
                runtimeRecoveryFailure = recoveryFailure;
            }
            catch (Exception installFailure)
            {
                try
                {
                    if (matchaWasRunning &&
                        !sessionToken.IsCancellationRequested &&
                        hostSupervisor.Snapshot.State == HostSupervisorState.Running)
                    {
                        await hostSupervisor.WaitForPluginStartupAsync(resume.Token)
                            .ConfigureAwait(false);
                        await StartMatchaAfterSharedHostAsync(
                                resume.Token,
                                throwOnFailure: true)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception restoreFailure)
                {
                    throw new AggregateException(
                        "Bundled plugin installation failed and the Matcha Host could not be restored.",
                        installFailure,
                        restoreFailure);
                }

                throw;
            }

            if (runtimeRecoveryFailure is null &&
                hostWasRunning &&
                !sessionToken.IsCancellationRequested &&
                hostSupervisor.Snapshot.State == HostSupervisorState.Running)
            {
                try
                {
                    await hostSupervisor.WaitForPluginStartupAsync(resume.Token).ConfigureAwait(false);
                    await StartMatchaAfterSharedHostAsync(resume.Token).ConfigureAwait(false);
                }
                catch (Exception recoveryFailure)
                {
                    runtimeRecoveryFailure = recoveryFailure;
                }
            }

            if (runtimeRecoveryFailure is not null)
            {
                logger.Warning(
                    $"Bundled ACT plugins were installed and acknowledged, but runtime recovery is pending: {runtimeRecoveryFailure.GetBaseException().Message}");
                TryNotifyBundledPluginInstall(
                    text.Get("第三方 DLL 和来源声明已保存；兼容 Host 未完全恢复，将由监督器继续重试。", "Third-party DLLs and source notices saved. The compatibility Host has not fully recovered; the supervisor will retry."));
                return BundledPluginInstallOutcome.RuntimeRecoveryPending(runtimeRecoveryFailure);
            }

            TryNotifyBundledPluginInstall(
                text.Get("第三方 DLL 已按告知版本安装/更新；作者、版本和来源告知已记录。", "Third-party DLLs installed or updated to the disclosed versions; author, version, and source notices recorded."));
            return BundledPluginInstallOutcome.Ready;
        }
        finally
        {
            hostTopologyLock.Release();
        }
    }

    private void TryNotifyBundledPluginInstall(string content)
    {
        try
        {
            services.NotificationManager.AddNotification(new()
            {
                Title = text.Get("ACT 兼容", "ACT Compat"),
                Content = content,
            });
        }
        catch (Exception ex)
        {
            // Notification delivery must not reinterpret a durable installation as failed.
            logger.Warning($"Could not show the bundled ACT plugin completion notification: {ex.Message}");
        }
    }

    private void StartBundledPluginUpdateCheck(bool openWindow)
    {
        StartBackgroundOperation(async () =>
        {
            var cancellationToken = bundledUpdateCancellation.Token;
            if (openWindow)
            {
                await services.Framework
                    .RunOnFrameworkThread(
                        () =>
                        {
                            thirdPartyPluginNoticeWindow.BeginUpdateCheck(userInitiated: true);
                            services.NotificationManager.AddNotification(new()
                            {
                                Title = text.Get("扩展更新", "Extension updates"),
                                Content = text.Get(
                                    "正在检查三项已注册在线来源的 DLL。",
                                    "Checking the three DLLs with registered online sources."),
                            });
                        })
                    .ConfigureAwait(false);
            }

            if (!await bundledUpdateCheckLock
                    .WaitAsync(0)
                    .ConfigureAwait(false))
            {
                if (openWindow)
                {
                    await services.Framework
                        .RunOnFrameworkThread(
                            () => services.NotificationManager.AddNotification(new()
                            {
                                Title = text.Get("扩展更新", "Extension updates"),
                                Content = text.Get(
                                    "更新检查已经在进行中。",
                                    "An update check is already in progress."),
                            }))
                        .ConfigureAwait(false);
                }
                return;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!openWindow)
                {
                    await services.Framework
                        .RunOnFrameworkThread(
                            () => thirdPartyPluginNoticeWindow.BeginUpdateCheck(userInitiated: false))
                        .ConfigureAwait(false);
                }
                var check = await bundledPluginUpdateChecker
                    .CheckAsync(
                        bundledPluginManager.Plugins,
                        cancellationToken)
                    .ConfigureAwait(false);
                bundledPluginManager.ApplyOnlineUpdates(
                    check.Updates);
                var pendingDisclosures = bundledPluginManager
                    .GetPendingDisclosures()
                    .ToArray();
                var pendingOnline = pendingDisclosures
                    .Where(plugin => plugin.IsOnlineUpdate)
                    .ToArray();
                var message = BuildBundledPluginUpdateMessage(
                    check,
                    pendingOnline.Length, text);
                await services.Framework
                    .RunOnFrameworkThread(
                        () =>
                        {
                            thirdPartyPluginNoticeWindow.CompleteUpdateCheck(
                                message,
                                ThirdPartyPluginNoticeWindow.ShouldOpenUpdateResult(
                                    pendingDisclosures.Length,
                                    failed: false,
                                    userInitiated: openWindow),
                                userInitiated: openWindow);
                            if (openWindow)
                            {
                                services.NotificationManager.AddNotification(new()
                                {
                                    Title = text.Get("扩展更新", "Extension updates"),
                                    Content = message,
                                });
                            }
                        })
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Plugin shutdown cancels the online check.
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                // Disposing the HTTP client can surface a non-cancellation exception.
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Bundled ACT plugin online update check failed.");
                await services.Framework
                    .RunOnFrameworkThread(
                        () =>
                        {
                            var message = text.Format($"DLL 在线更新检查失败；仍可使用安装包内版本：{ex.GetBaseException().Message}", $"Online DLL update check failed; bundled versions remain available: {ex.GetBaseException().Message}");
                            var pendingCount = bundledPluginManager
                                .GetPendingDisclosures()
                                .Count;
                            thirdPartyPluginNoticeWindow.CompleteUpdateCheck(
                                message,
                                ThirdPartyPluginNoticeWindow.ShouldOpenUpdateResult(
                                    pendingCount,
                                    failed: true,
                                    userInitiated: openWindow),
                                userInitiated: openWindow);
                            if (openWindow)
                            {
                                services.NotificationManager.AddNotification(new()
                                {
                                    Title = text.Get("扩展更新失败", "Extension update check failed"),
                                    Content = message,
                                });
                            }
                        })
                    .ConfigureAwait(false);
            }
            finally
            {
                bundledUpdateCheckLock.Release();
            }
        });
    }

    // 三方扩展 showed the raw "A task was canceled." for a slow 123pan download (user report);
    // name the cause in the player's language instead.
    private string DescribeUpdateSourceFailure(Exception ex) => ex switch
    {
        TaskCanceledException or TimeoutException => text.Get(
            "连接更新源超时，请稍后重试。", "Timed out reaching the update source. Try again later."),
        HttpRequestException { StatusCode: { } status } => text.Format(
            $"更新源返回 HTTP {(int)status}。", $"The update source returned HTTP {(int)status}."),
        HttpRequestException => text.Get(
            "无法连接更新源（网络或 DNS 不可用）。", "Couldn't reach the update source (network or DNS unavailable)."),
        _ => ex.GetBaseException().Message,
    };

    private static string BuildBundledPluginUpdateMessage(
        BundledActPluginUpdateCheckResult check,
        int pendingOnlineCount, UiText text)
    {
        var summary = pendingOnlineCount > 0
            ? text.Format($"发现 {pendingOnlineCount} 项作者上游 DLL 更新；确认前这些 DLL 不会重新加载。", $"Found {pendingOnlineCount} upstream DLL updates. These DLLs will not reload until acknowledged.")
            : text.Get("DLL 作者上游检查完成，当前没有新的在线更新。", "Upstream DLL check complete. No new online updates are available.");
        if (check.Failures.Count == 0)
        {
            return summary;
        }

        return text.Format($"{summary} {check.Failures.Count} 项来源检查失败：{string.Join("；", check.Failures)}",
            $"{summary} {check.Failures.Count} source checks failed: {string.Join("; ", check.Failures)}");
    }

    private void SelectPluginPackage()
    {
        if (!Directory.Exists(paths.ActPluginDirectory))
        {
            ChoosePluginDirectory(SelectPluginPackage);
            return;
        }

        filePicker.OpenFile("act-plugin",
            text.Get("选择 ACT 扩展 DLL 或 ZIP", "Select ACT plugin DLL or ZIP"),
            [".dll", ".zip"],
            (success, selectedPaths) =>
            {
                if (success && selectedPaths.FirstOrDefault() is { } selectedPath && !string.IsNullOrWhiteSpace(selectedPath))
                {
                    InstallActPlugin(selectedPath);
                }
            });
    }

    private void SelectCactbotPackage()
    {
        filePicker.OpenFile("cactbot",
            text.Get("选择 OverlayPlugin/cactbot 官方 Release ZIP", "Select an official OverlayPlugin/cactbot release ZIP"),
            [".zip"],
            async (success, selectedPaths) =>
            {
                if (!success || selectedPaths.FirstOrDefault() is not { } selectedPath || string.IsNullOrWhiteSpace(selectedPath))
                {
                    return;
                }

                var operation = StartCactbotOperation(
                    cancellationToken => InstallSelectedCactbotAsync(selectedPath, cancellationToken));
                if (operation is not null)
                {
                    await operation.ConfigureAwait(false);
                }
            });
    }

    private async Task InstallSelectedCactbotAsync(
        string selectedPath,
        CancellationToken cancellationToken)
    {
        TrySetCactbotOperationStatus(CactbotOperationState.Installing);
        var gateAcquired = false;
        try
        {
            await cactbotFileOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            await cactbotInstaller.InstallAsync(selectedPath, timeout.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TrySetCactbotOperationStatus(CactbotOperationState.Ready))
            {
                return;
            }

            await PublishCactbotInstalledNotificationAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!CactbotOperationLifecycle.CanPublishCompletion(
                    IsCactbotShutdownStarted(),
                    cancellationToken))
            {
                return;
            }
            TryRunCactbotCompletion(
                cancellationToken,
                () =>
                {
                    SetCactbotOperationStatus(CactbotOperationState.Error, ex.Message);
                    logger.Error(ex, "Cactbot installation failed.");
                });
        }
        finally
        {
            if (gateAcquired)
            {
                cactbotFileOperationGate.Release();
            }
        }
    }

    private void OpenPluginDirectory()
    {
        if (!Directory.Exists(paths.ActPluginDirectory))
        {
            ChoosePluginDirectory(OpenPluginDirectory);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(paths.ActPluginDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Failed to open the ACT plugin directory.");
        }
    }

    private void OpenLogDirectory()
    {
        try
        {
            Directory.CreateDirectory(paths.LogDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(paths.LogDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Failed to open the log directory.");
        }
    }

    private string OpenCombatLogDirectory()
    {
        var directory = ResolveActiveCombatLogDirectory();
        Directory.CreateDirectory(directory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory)
        {
            UseShellExecute = true,
        });
        logger.Information($"Opened FFLogs log directory '{directory}' (saved directory: '{ResolveCombatLogDirectory()}').");
        return directory;
    }

    private string ResolveActiveCombatLogDirectory()
        => parserEngine.ActiveLogDirectory ?? ResolveCombatLogDirectory();

    private string ResolveCombatLogDirectory()
        => string.IsNullOrWhiteSpace(configuration.LogDirectory)
            ? paths.CombatLogDirectory
            : configuration.LogDirectory;

    private void SelectCombatLogDirectory(Action<bool, string> reportResult)
    {
        filePicker.OpenFolder("combat-log",
            text.Get("选择 FFLogs 上传日志目录", "Choose FFLogs upload log directory"),
            (success, directory) =>
            {
                if (success && !string.IsNullOrWhiteSpace(directory))
                {
                    ApplyCombatLogDirectory(directory, reportResult);
                }
            });
    }

    private void ResetCombatLogDirectory(Action<bool, string> reportResult)
        => ApplyCombatLogDirectory(paths.CombatLogDirectory, reportResult);

    private void ApplyCombatLogDirectory(string requestedDirectory, Action<bool, string> reportResult)
    {
        // Keep ownership through restart completion so older requests cannot report over a newer selection.
        if (Interlocked.CompareExchange(ref combatLogDirectoryChangeInProgress, 1, 0) != 0)
        {
            reportResult(false, text.Get("日志目录正在切换，请稍后重试。", "The log directory is changing; please try again shortly."));
            return;
        }
        var handedOff = false;
        try
        {
            handedOff = ApplyCombatLogDirectoryCore(requestedDirectory, reportResult);
        }
        finally
        {
            if (!handedOff) Interlocked.Exchange(ref combatLogDirectoryChangeInProgress, 0);
        }
    }

    private bool ApplyCombatLogDirectoryCore(string requestedDirectory, Action<bool, string> reportResult)
    {
        if (!TryPrepareCombatLogDirectory(requestedDirectory, out var normalizedDirectory, out var error))
        {
            reportResult(
                false,
                $"{text.Get("目录不可用：", "Directory unavailable: ")}{error}");
            return false;
        }

        var previousDirectory = ResolveCombatLogDirectory();
        var pathChanged = !string.Equals(
            previousDirectory,
            normalizedDirectory,
            StringComparison.OrdinalIgnoreCase);
        var parserWasFaulted = parserEngine.Status.State == ParserState.Faulted;
        var activeDirectory = parserEngine.ActiveLogDirectory;
        var activeDirectoryDiffers = activeDirectory is not null &&
            !string.Equals(activeDirectory, normalizedDirectory, StringComparison.OrdinalIgnoreCase);
        if (!pathChanged && !parserWasFaulted && !activeDirectoryDiffers)
        {
            reportResult(true, text.Get("当前已经使用这个目录。", "This directory is already in use."));
            return false;
        }

        if (pathChanged)
        {
            configuration.LogDirectory = normalizedDirectory;
            if (!TrySaveConfiguration())
            {
                configuration.LogDirectory = previousDirectory;
                reportResult(
                    false,
                    text.Get("保存目录失败，仍使用原目录。", "Could not save the directory; the previous directory is still in use."));
                return false;
            }

            // Existing logs belong to the user and may still be needed for an upload, so a
            // directory switch changes only future writes and never migrates or removes files.
            logger.Information(
                $"FFLogs upload log directory changed from '{previousDirectory}' to '{normalizedDirectory}'. " +
                "Existing log files were left in place.");
        }

        var parserWasActive = parserEngine.Status.State is
            ParserState.Running or
            ParserState.Initializing or
            ParserState.Faulted;
        if (!parserWasActive)
        {
            reportResult(
                true,
                text.Get(
                    "目录已保存，将在下次启动解析器时生效。",
                    "Directory saved; it will take effect the next time the parser starts."));
            return false;
        }

        reportResult(
            true,
            text.Get("目录已保存，正在重启解析器。", "Directory saved; restarting the parser."));
        var restartEntered = false;
        var operation = StartBackgroundOperation(async () =>
        {
            restartEntered = true;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                if (!IsDactAccessAllowed())
                {
                    reportResult(false, text.Get(
                        "目录已保存，但当前无权启动解析器；尚未切换写入目录。",
                        "Directory saved, but parser access is unavailable; the active writer has not switched."));
                    return;
                }
                await parserEngine.RestartAsync(timeout.Token).ConfigureAwait(false);
                var status = parserEngine.Status;
                reportResult(
                    status.State == ParserState.Running,
                    status.State == ParserState.Running
                        ? text.Get("目录已更改，解析器已重启。", "Directory changed and the parser restarted.")
                        : text.Get(
                            "目录已保存，但解析器没有恢复；请查看上方状态。",
                            "Directory saved, but the parser did not recover; check the status above."));
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Parser restart after changing the FFLogs upload log directory failed.");
                reportResult(
                    false,
                    text.Get(
                        "目录已保存，但解析器重启失败；可重新选择同一目录重试。打开日志仍以实际写入目录为准。",
                        "Directory saved, but restart failed; select the same directory to retry. Open logs uses the active writer directory."));
            }
        }, onCompleted: () =>
        {
            try
            {
                if (!restartEntered)
                    reportResult(false, text.Get("目录已保存，但解析器重启被取消。", "Directory saved, but parser restart was cancelled."));
            }
            finally { Interlocked.Exchange(ref combatLogDirectoryChangeInProgress, 0); }
        });
        if (operation is null)
        {
            reportResult(false, text.Get("目录已保存，但插件正在退出，未重启解析器。", "Directory saved, but the plugin is shutting down; parser restart was not started."));
            return false;
        }
        // The tracked task owns admission until success, failure, or a skipped restart.
        return true;
    }

    private static bool TryPrepareCombatLogDirectory(
        string directory,
        out string normalizedDirectory,
        out string error)
    {
        normalizedDirectory = string.Empty;
        error = string.Empty;
        try
        {
            normalizedDirectory = NormalizeCombatLogDirectory(directory);
            Directory.CreateDirectory(normalizedDirectory);
            var probePath = Path.Combine(
                normalizedDirectory,
                $".dact-write-probe-{Guid.NewGuid():N}.tmp");
            // Creating a delete-on-close probe verifies the exact permission needed by ACT
            // without risking an existing user file or leaving test data in the log folder.
            using var probe = new FileStream(
                probePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            probe.WriteByte(0);
            return true;
        }
        catch (Exception ex) when (IsCombatLogDirectoryException(ex))
        {
            error = ex.Message;
            return false;
        }
    }

    private static string NormalizeCombatLogDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory.Trim()));
    }

    private static bool IsCombatLogDirectoryException(Exception exception)
        => exception is ArgumentException or
            NotSupportedException or
            IOException or
            UnauthorizedAccessException or
            System.Security.SecurityException;

    private DiagnosticReportExport ExportDiagnosticReport()
    {
        var report = BuildDiagnosticReport();
        return new DiagnosticReportExport(
            report,
            DiagnosticReportFile.Write(paths.LogDirectory, report, DateTimeOffset.Now));
    }

    private string BuildDiagnosticReport()
    {
        IReadOnlyList<InstalledActPlugin> installedPlugins;
        string? discoveryError = null;
        try
        {
            installedPlugins = packageInstaller.Discover(configuration.DisabledActPluginIds);
        }
        catch (Exception ex)
        {
            installedPlugins = [];
            discoveryError = ex.GetType().Name;
        }

        return DiagnosticReportBuilder.Build(
            paths,
            new DiagnosticReportSnapshot(
                typeof(Plugin).Assembly.GetName().Version?.ToString(4) ?? "unknown",
                typeof(IDalamudPluginInterface).Assembly.GetName().Version?.ToString() ?? "unknown",
                parserEngine.Status,
                hostSupervisor.Snapshot,
                configuration.EnableParsing,
                configuration.DebugMode,
                configuration.Fflogs.Enabled,
                configuration.Meter.SortMode,
                configuration.Meter.CompactMode,
                installedPlugins,
                discoveryError,
                actRuntime.CaptureStatus,
                BuildOverlayFusionDiagnosticSummary(),
                BuildAudioRoutingDiagnosticSummary()));
    }

    private void ConfigureBundledPluginPermissions(bool enableFullFunctionality)
    {
        foreach (var (pluginId, capabilities) in BundledActPluginCapabilities.FullPermissionConfirmation)
        {
            foreach (var capability in capabilities)
            {
                configuration.SetActCapability(
                    pluginId,
                    capability,
                    ShouldEnableBundledCapability(enableFullFunctionality, capability));
            }
        }
        SaveConfiguration();
        logger.Information(enableFullFunctionality
            ? "All declared capabilities were enabled for bundled ACT plugins, including Matcha, by user choice."
            : "Bundled ACT plugin permissions were reset to safe defaults by user choice.");
    }

    private bool ShouldPromptForBundledPluginPermissions()
        => BundledActPluginCapabilities.FullPermissionConfirmation.Any(entry =>
            entry.Capabilities.Any(capability =>
                !configuration.HasExplicitActCapabilityDecision(
                    entry.PluginId,
                    capability)));

    internal static bool ShouldEnableBundledCapability(
        bool enableFullFunctionality,
        ActCapability capability)
        => enableFullFunctionality ||
           PluginConfiguration.IsActCapabilityAllowedByDefault(capability);

    private bool ShouldOfferFoxTtsPro()
    {
        if (configuration.SuppressFoxTtsProPrompt)
        {
            return false;
        }

        try
        {
            return ShouldOfferFoxTtsPro(
                suppressPrompt: false,
                isPro: FoxTtsConfigurationDefaults.IsPro(paths.ConfigDirectory));
        }
        catch (Exception ex)
        {
            logger.Warning(
                $"Failed to inspect the FoxTTS engine selection; offering Cafe TTS Pro: {ex.GetBaseException().Message}");
            return true;
        }
    }

    internal static bool ShouldOfferFoxTtsPro(bool suppressPrompt, bool isPro)
        => !suppressPrompt && !isPro;

    private void CompleteBundledPluginSetup(FoxTtsProChoice choice)
    {
        if (choice == FoxTtsProChoice.NeverRemind)
        {
            configuration.SuppressFoxTtsProPrompt = true;
            SaveConfiguration();
            logger.Information("Future FoxTTS Cafe TTS Pro prompts were disabled by user choice.");
        }

        ApplyActPermissionChanges(choice == FoxTtsProChoice.EnablePro);
    }

    private void OpenActPluginConfiguration(string pluginId)
    {
        var target = string.Equals(pluginId, "matcha", StringComparison.OrdinalIgnoreCase)
            ? matchaHostSupervisor
            : ActPluginPackageInstaller.IsSpecializedPluginId(pluginId)
                ? hostSupervisor
                : genericHostSupervisor;
        if (target.OpenPluginUi(pluginId))
        {
            return;
        }

        logger.Warning($"ACT plugin '{pluginId}' is not running in its assigned Host.");
        services.NotificationManager.AddNotification(new()
        {
            Title = text.Get("ACT 兼容", "ACT Compat"),
            Content = text.Format($"扩展 {pluginId} 未在分配的 Host 中成功加载，请重启对应 Host 并查看状态日志。", $"Extension {pluginId} failed to load in its assigned Host. Restart that Host and check its status logs."),
        });
    }

    private void OpenCactbotOverlay()
        => _ = OpenHtmlOverlay(configuration.SelectedCactbotOverlay);

    private void OpenCactbotSettings()
    {
        if (!actRuntime.ShowCactbotSettings())
        {
            logger.Warning(
                "Cactbot settings are not available. Install Cactbot, enable OverlayPlugin, and restart the parser.");
        }
    }

    private bool OpenHtmlOverlay(string name)
    {
        name = SelfHostedActRuntime.NormalizeCactbotOverlayName(name);
        try
        {
            if (actRuntime.ShowHtmlOverlay(name))
            {
                var settings = configuration.RegisterOverlayWindow(name);
                settings.OpenOnStartup = true;
                // Explicit Open must recover a window hidden by a shortcut. Parser
                // startup uses the runtime directly and preserves the saved preference.
                settings.IsUserHidden = false;
                actRuntime.ApplyOverlayWindowSettings(name);
                var template = actRuntime.OverlayTemplates.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
                if (template?.IsCactbot == true)
                {
                    configuration.SelectedCactbotOverlay = name;
                }
                else if (template is not null)
                {
                    configuration.SelectedOverlayTemplate = name;
                }
                SaveConfiguration();
                return true;
            }

            logger.Warning(
                $"HTML overlay '{name}' is unavailable. Enable OverlayPlugin, restart the parser, and select a listed template or saved custom URL.");
            return false;
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"HTML overlay '{name}' could not be opened.");
            return false;
        }
    }

    private void CloseHtmlOverlay(string name)
    {
        name = SelfHostedActRuntime.NormalizeCactbotOverlayName(name);
        if (!actRuntime.HideHtmlOverlay(name))
        {
            logger.Warning($"HTML overlay '{name}' is not available to close.");
            return;
        }

        configuration.GetOverlayWindowSettings(name).OpenOnStartup = false;
        SaveConfiguration();
    }

    private void HandleOverlayHotkey(string name, OverlayHotkeyAction action)
    {
        if (!IsDactAccessAllowed() || !configuration.OverlayWindows.TryGetValue(name, out var settings)) return;
        if (action == OverlayHotkeyAction.ToggleOpen)
        {
            if (settings.IsVisible) CloseHtmlOverlay(name);
            else OpenHtmlOverlay(name);
            return;
        }
        switch (action)
        {
            case OverlayHotkeyAction.ToggleVisibility: settings.IsUserHidden = !settings.IsUserHidden; break;
            case OverlayHotkeyAction.ToggleClickThrough: settings.SetClickThrough(!settings.IsClickThrough); break;
            case OverlayHotkeyAction.ToggleLock: settings.SetLocked(!settings.IsLocked); break;
            default: return;
        }
        actRuntime.ApplyOverlayWindowSettings(name);
        SaveConfiguration();
    }

    private void DeleteHtmlOverlay(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (SelfHostedActRuntime.IsCactbotOverlayName(name))
        {
            if (!actRuntime.ResetCactbotOverlayWindow(name))
            {
                logger.Warning($"Cactbot overlay '{name}' could not be reset.");
                return;
            }

            SaveConfiguration();
            logger.Information(
                $"Removed Cactbot overlay '{name}' from the opened list and reset its saved layout.");
            return;
        }

        _ = actRuntime.DeleteHtmlOverlay(name);
        configuration.OverlayWindows?.Remove(name);
        SaveConfiguration();
        logger.Information($"Deleted HTML overlay '{name}' and its saved window layout.");
    }

    private void ChoosePluginDirectory(Action continueWith)
    {
        filePicker.OpenFolder("act-plugin-folder",
            text.Get("选择创建 ACT 扩展文件夹的位置", "Choose where the ACT plugin folder should be created"),
            (success, directory) =>
            {
                if (!success || string.IsNullOrWhiteSpace(directory))
                {
                    return;
                }

                paths.SetActPluginDirectory(directory);
                configuration.ActPluginDirectory = paths.ActPluginDirectory;
                SaveConfiguration();
                Directory.CreateDirectory(paths.ActPluginDirectory);
                continueWith();
            });
    }

    private async Task StartIndependentHostAsync(CancellationToken cancellationToken)
    {
        if (configuration.SimplifiedModeEnabled || !IsDactAccessAllowed())
        {
            logger.Information("ACT plugin Host startup skipped because DACT is not allowed to start services.");
            return;
        }

        var lockAcquired = false;
        try
        {
            await EnterHostTopologyAsync("Host startup", cancellationToken).ConfigureAwait(false);
            lockAcquired = true;
            if (configuration.SimplifiedModeEnabled || !IsDactAccessAllowed())
            {
                return;
            }
            await HostStartupSequence.StartAsync(
                async token =>
                {
                    if (!await hostSupervisor.StartAutomaticallyAsync(token).ConfigureAwait(false)) return false;
                    await hostSupervisor.WaitForPluginStartupAsync(token).ConfigureAwait(false);
                    return true;
                },
                token => StartMatchaAfterSharedHostAsync(token, throwOnFailure: true),
                token => StartGenericHostAsync(token),
                (role, ex) => logger.Error(ex, $"ACT Host '{role}' startup failed; other independent roles may continue."),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.Information("Independent ACT Host startup was cancelled by plugin shutdown or sign-out.");
        }
        catch (Exception ex)
        {
            logger.Error(
                ex,
                "Independent ACT Host did not start. In-process parsing and overlays remain available, " +
                "but traditional ACT plugins stay unloaded because hard crash isolation is not active.");
        }
        finally
        {
            if (lockAcquired)
            {
                hostTopologyLock.Release();
            }
        }
    }

    private async Task StartMatchaAfterSharedHostAsync(
        CancellationToken cancellationToken,
        bool throwOnFailure = false,
        bool userRequested = false)
    {
        if (!IsDactAccessAllowed())
        {
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            return;
        }
        if (!IsMatchaConfiguredToRun())
        {
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            if (matchaHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
            {
                await matchaHostSupervisor.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            return;
        }

        try
        {
            Volatile.Write(ref matchaEventsEnabled, 1);
            actRuntime.SetNetworkSentCaptureEnabled(true);
            if (!IsDactAccessAllowed())
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                return;
            }
            if (userRequested)
                await matchaHostSupervisor.StartAsync(cancellationToken).ConfigureAwait(false);
            else if (!await matchaHostSupervisor.StartAutomaticallyAsync(cancellationToken).ConfigureAwait(false))
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                return;
            }
            await matchaHostSupervisor.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
            logger.Information(
                "Matcha dedicated Host started after the shared ACT Host completed plugin initialization.");
        }
        catch (Exception ex)
        {
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            logger.Error(
                ex,
                "Matcha dedicated Host did not start. The shared ACT Host and all existing extensions remain untouched.");
            if (throwOnFailure)
            {
                throw;
            }
        }
    }

    private async Task StartGenericHostAsync(CancellationToken cancellationToken, bool userRequested = false)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        if (!IsGenericHostConfiguredToRun())
        {
            if (genericHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
            {
                await genericHostSupervisor.StopAsync(cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (userRequested)
            await genericHostSupervisor.StartAsync(cancellationToken).ConfigureAwait(false);
        else if (!await genericHostSupervisor.StartAutomaticallyAsync(cancellationToken).ConfigureAwait(false))
            return;
        await genericHostSupervisor.WaitForPluginStartupAsync(cancellationToken).ConfigureAwait(false);
        logger.Information(
            "Generic ACT Host is running for user-installed non-specialized plugins.");
    }

    private void RestartHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("shared Host UI restart").ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                if (!IsDactAccessAllowed())
                {
                    return;
                }
                await hostSupervisor.StartAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "ACT Host UI restart failed.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void RestartMatchaHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("Matcha Host UI restart").ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                if (!IsDactAccessAllowed())
                {
                    return;
                }
                if (hostSupervisor.Snapshot.State != HostSupervisorState.Running)
                {
                    logger.Warning(
                        "Matcha Host was not restarted because the shared ACT Host is not running.");
                    return;
                }

                await hostSupervisor.WaitForPluginStartupAsync(timeout.Token).ConfigureAwait(false);
                await StartMatchaAfterSharedHostAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                logger.Error(ex, "Matcha Host UI restart failed; the shared ACT Host was not restarted.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void RestartGenericHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("generic Host UI restart").ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                if (genericHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
                {
                    await genericHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                }

                await StartGenericHostAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Generic ACT Host UI restart failed.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void ApplyActPermissionChanges(bool switchFoxTtsToPro = false)
    {
        StartBackgroundOperation(async () =>
        {
            // The refresh runs up to one deadline per Host while holding the topology lock.
            // Bind it to the sign-in session that requested it, so sign-out ends it at once
            // instead of making the sign-out stop wait behind several deadlines.
            var sessionToken = CurrentCloudRuntimeToken();
            await EnterHostTopologyAsync("permission refresh").ConfigureAwait(false);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                if (switchFoxTtsToPro)
                {
                    await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                    try
                    {
                        FoxTtsConfigurationDefaults.SetPro(paths.ConfigDirectory);
                    }
                    finally
                    {
                        if (IsDactAccessAllowed())
                        {
                            await hostSupervisor.StartAsync(timeout.Token).ConfigureAwait(false);
                        }
                    }

                    logger.Information(
                        "ACT Host stopped before FoxTTS was switched to Cafe TTS Pro, then started again.");
                    await services.Framework.RunOnFrameworkThread(() =>
                        services.NotificationManager.AddNotification(new()
                        {
                            Title = text.Get("ACT 兼容", "ACT Compat"),
                            Content = text.Get("FoxTTS 已切换为 Cafe TTS Pro，兼容 Host 已重新启动。", "FoxTTS switched to Cafe TTS Pro and the compatibility Host restarted."),
                        })).ConfigureAwait(false);
                    return;
                }

                var desiredHost = CreateHostPermissionSnapshot();
                var desiredMatcha = CreateMatchaHostPermissionSnapshot();
                var desiredGeneric = CreateGenericHostPermissionSnapshot();
                string? activeHost;
                string? activeMatcha;
                string? activeGeneric;
                lock (permissionSnapshotLock)
                {
                    activeHost = activeHostPermissionFingerprint;
                    activeMatcha = activeMatchaPermissionFingerprint;
                    activeGeneric = activeGenericPermissionFingerprint;
                }

                var genericChanged = !string.Equals(
                    activeGeneric,
                    BuildPermissionFingerprint(desiredGeneric),
                    StringComparison.Ordinal);
                var matchaChanged = !string.Equals(
                    activeMatcha,
                    BuildPermissionFingerprint(desiredMatcha),
                    StringComparison.Ordinal);
                var matchaConfigured = IsMatchaConfiguredToRun();
                // A running Host keeps the capability snapshot it started with. Stop Matcha
                // before any shared-Host dependency check, so a revocation always takes effect.
                if (!matchaConfigured ||
                    (matchaChanged && matchaHostSupervisor.Snapshot.State == HostSupervisorState.Running))
                {
                    Volatile.Write(ref matchaEventsEnabled, 0);
                    actRuntime.SetNetworkSentCaptureEnabled(false);
                    try
                    {
                        if (matchaHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
                        {
                            await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                        }
                        if (!matchaConfigured)
                        {
                            logger.Information(
                                "Matcha was disabled without restarting the shared ACT Host.");
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Matcha Host could not be stopped for its permission refresh.");
                    }
                }

                // Each role gets its own deadline and error boundary, as at startup: a failed
                // or slow shared restart must not leave generic grants unapplied.
                await HostStartupSequence.StartAsync(
                        async token =>
                        {
                            if (IsDactAccessAllowed() &&
                                !string.Equals(
                                    activeHost,
                                    BuildPermissionFingerprint(desiredHost),
                                    StringComparison.Ordinal) &&
                                await hostSupervisor.RestartAsync(token).ConfigureAwait(false))
                            {
                                logger.Information("Shared ACT Host restarted after its configuration changed.");
                            }

                            if (hostSupervisor.Snapshot.State == HostSupervisorState.Running)
                            {
                                return true;
                            }

                            if (matchaConfigured &&
                                matchaHostSupervisor.Snapshot.State != HostSupervisorState.Running)
                            {
                                logger.Warning(
                                    "Matcha configuration was saved, but its Host remains stopped because the shared ACT Host is not running.");
                            }
                            return false;
                        },
                        async token =>
                        {
                            if (!matchaConfigured)
                            {
                                return;
                            }

                            await hostSupervisor.WaitForPluginStartupAsync(token).ConfigureAwait(false);
                            if (matchaHostSupervisor.Snapshot.State != HostSupervisorState.Running)
                            {
                                await StartMatchaAfterSharedHostAsync(token).ConfigureAwait(false);
                            }
                        },
                        async token =>
                        {
                            if (!IsGenericHostConfiguredToRun())
                            {
                                if (genericHostSupervisor.Snapshot.State != HostSupervisorState.Stopped)
                                {
                                    await genericHostSupervisor.StopAsync(token).ConfigureAwait(false);
                                }
                            }
                            else if (genericHostSupervisor.Snapshot.State == HostSupervisorState.Running &&
                                     genericChanged)
                            {
                                await genericHostSupervisor.StopAsync(token).ConfigureAwait(false);
                                await StartGenericHostAsync(token).ConfigureAwait(false);
                            }
                            else if (genericHostSupervisor.Snapshot.State != HostSupervisorState.Running)
                            {
                                await StartGenericHostAsync(token).ConfigureAwait(false);
                            }
                        },
                        (role, ex) => logger.Error(
                            ex,
                            $"ACT Host '{role}' permission refresh failed; the other Hosts were refreshed independently."),
                        sessionToken,
                        TimeSpan.FromSeconds(20))
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
            {
                // Sign-out or unload owns the final stop of every Host once this lock is free.
                logger.Information("ACT Host permission refresh was cancelled by sign-out or plugin shutdown.");
            }
            catch (Exception ex)
            {
                logger.Error(
                    ex,
                    switchFoxTtsToPro
                        ? "Failed to switch FoxTTS to Cafe TTS Pro and restart the ACT Host."
                        : "ACT Host permission refresh failed.");
                if (switchFoxTtsToPro)
                {
                    await services.Framework.RunOnFrameworkThread(() =>
                        services.NotificationManager.AddNotification(new()
                        {
                            Title = text.Get("ACT 兼容", "ACT Compat"),
                            Content = text.Format($"FoxTTS 切换 Cafe TTS Pro 失败：{ex.GetBaseException().Message}", $"FoxTTS could not switch to Cafe TTS Pro: {ex.GetBaseException().Message}"),
                        })).ConfigureAwait(false);
                }
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void StopHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("shared Host UI stop").ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await hostSupervisor.StopAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "ACT Host UI stop failed.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void StopMatchaHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("Matcha Host UI stop").ConfigureAwait(false);
            try
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await matchaHostSupervisor.StopAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Matcha Host UI stop failed.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private void StopGenericHostFromUi()
    {
        StartBackgroundOperation(async () =>
        {
            await EnterHostTopologyAsync("generic Host UI stop").ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await genericHostSupervisor.StopAsync(timeout.Token, userRequested: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Generic ACT Host UI stop failed.");
            }
            finally
            {
                hostTopologyLock.Release();
            }
        });
    }

    private HostPermissionSnapshot BuildHostPermissionSnapshot()
    {
        var snapshot = CreateHostPermissionSnapshot();
        Volatile.Write(
            ref silverDasherEventsEnabled,
            snapshot.AllowedPluginIds.Contains(
                "silverdasher",
                StringComparer.OrdinalIgnoreCase) ? 1 : 0);
        lock (permissionSnapshotLock)
        {
            activeHostPermissionFingerprint = BuildPermissionFingerprint(snapshot);
        }
        return snapshot;
    }

    private HostPermissionSnapshot CreateHostPermissionSnapshot()
    {
        var capabilities = Enum.GetValues<ActCapability>();
        string[] pluginIds = ["triggernometry", "postnamazu", "silverdasher", "simulant"];
        var allowedPluginIds = packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .Where(plugin =>
                plugin.Enabled &&
                bundledPluginManager.IsAllowedToLoad(plugin) &&
                HasManualPluginConsent(plugin) &&
                ActPluginPackageInstaller.IsSpecializedPluginId(plugin.Manifest.Id) &&
                !string.Equals(plugin.Manifest.Id, "matcha", StringComparison.OrdinalIgnoreCase))
            .Select(plugin => plugin.Manifest.Id)
            .ToArray();
        var allowed = pluginIds.ToDictionary(
            pluginId => pluginId,
            pluginId => (IReadOnlyList<string>)capabilities
                .Where(capability =>
                    configuration.IsActCapabilityAllowed(pluginId, capability))
                .Select(capability => capability.ToString())
                .ToArray(),
            StringComparer.OrdinalIgnoreCase);
        return new HostPermissionSnapshot(
            allowed,
            allowedPluginIds);
    }

    private HostPermissionSnapshot BuildMatchaHostPermissionSnapshot()
    {
        var snapshot = CreateMatchaHostPermissionSnapshot();
        Volatile.Write(
            ref matchaEventsEnabled,
            snapshot.AllowedPluginIds.Contains(
                "matcha",
                StringComparer.OrdinalIgnoreCase) ? 1 : 0);
        lock (permissionSnapshotLock)
        {
            activeMatchaPermissionFingerprint = BuildPermissionFingerprint(snapshot);
        }
        return snapshot;
    }

    private HostPermissionSnapshot CreateMatchaHostPermissionSnapshot()
    {
        var allowedPluginIds = packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .Where(plugin =>
                plugin.Enabled &&
                bundledPluginManager.IsAllowedToLoad(plugin) &&
                HasManualPluginConsent(plugin) &&
                string.Equals(plugin.Manifest.Id, "matcha", StringComparison.OrdinalIgnoreCase))
            .Select(plugin => plugin.Manifest.Id)
            .ToArray();
        var allowed = new Dictionary<string, IReadOnlyList<string>>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["matcha"] = Enum.GetValues<ActCapability>()
                .Where(capability =>
                    configuration.IsActCapabilityAllowed("matcha", capability))
                .Select(capability => capability.ToString())
                .ToArray(),
        };
        return new HostPermissionSnapshot(allowed, allowedPluginIds);
    }

    private HostPermissionSnapshot BuildGenericHostPermissionSnapshot()
    {
        var snapshot = CreateGenericHostPermissionSnapshot();
        lock (permissionSnapshotLock)
        {
            activeGenericPermissionFingerprint = BuildPermissionFingerprint(snapshot);
        }

        return snapshot;
    }

    private HostPermissionSnapshot CreateGenericHostPermissionSnapshot()
    {
        var plugins = packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .Where(plugin =>
                plugin.Enabled &&
                bundledPluginManager.IsAllowedToLoad(plugin) &&
                !ActPluginPackageInstaller.IsSpecializedPluginId(plugin.Manifest.Id) &&
                configuration.TrustedGenericActPluginIds.Contains(plugin.Manifest.Id))
            .ToArray();
        var allowed = plugins.ToDictionary(
            plugin => plugin.Manifest.Id,
            plugin => (IReadOnlyList<string>)ActPluginPackageInstaller
                .GetRequestedCapabilities(plugin.Manifest)
                .Where(capability => configuration.IsActCapabilityAllowed(
                    plugin.Manifest.Id,
                    capability))
                .Select(static capability => capability.ToString())
                .ToArray(),
            StringComparer.OrdinalIgnoreCase);
        return new HostPermissionSnapshot(
            allowed,
            plugins.Select(plugin => plugin.Manifest.Id).ToArray());
    }

    private static string BuildPermissionFingerprint(HostPermissionSnapshot snapshot)
    {
        var plugins = string.Join(",", snapshot.AllowedPluginIds
            .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase));
        var capabilities = string.Join(
            ";",
            snapshot.AllowedCapabilities
                .OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair =>
                    $"{pair.Key}:{string.Join(',', pair.Value.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase))}"));
        return $"{plugins}|{capabilities}";
    }

    private bool IsMatchaConfiguredToRun()
        => packageInstaller
            .Discover(configuration.DisabledActPluginIds)
            .Any(plugin =>
                plugin.Enabled &&
                bundledPluginManager.IsAllowedToLoad(plugin) &&
                string.Equals(plugin.Manifest.Id, "matcha", StringComparison.OrdinalIgnoreCase));

    private bool IsGenericHostConfiguredToRun()
        => CreateGenericHostPermissionSnapshot().AllowedPluginIds.Count > 0;

    private async Task DisposeComponentsAsync()
    {
        hostCommandQueue.Writer.TryComplete();
        await hostCommandCancellation.CancelAsync().ConfigureAwait(false);
        try
        {
            await hostCommandWorker.ConfigureAwait(false);
            hostCommandCancellation.Dispose();
        }
        catch (Exception ex)
        {
            hostCommandCancellation.Dispose();
            logger.Error(ex, "ACT Host command broker failed during shutdown.");
        }

        Task banTask;
        lock (cloudBanLock)
        {
            banTask = cloudBanEnforcementTask;
        }
        await banTask.ConfigureAwait(false);
        await ShutdownBackgroundOperationsAsync().ConfigureAwait(false);
        friendsUi.Dispose();
        huntMessages.Dispose();
        huntIntel.Dispose();
        friendsNotificationSound.Dispose();
        await accountClient.StopAsync().ConfigureAwait(false);
        // The provider captures this plugin instance; drop it so an unloaded plugin is not
        // kept alive, and a reload starts from "region unknown" again.
        CloudBackupRegions.Provider = null;
        cloudOperationCancellation.Dispose();

        // A reset owns configuration files until its rollback/commit finishes. Waiting here
        // keeps those operations inside the plugin lifetime instead of abandoning them.
        await factoryResetOperations.WaitForCompletionAsync().ConfigureAwait(false);
        SaveConfiguration();
        await DisposeRemainingComponentsAsync().ConfigureAwait(false);
    }

    // The one automatic FFLogs sign-in after load, for players who turned it on.
    private async Task StartFflogsUploadStartupAsync()
    {
        var cancellationToken = fflogsUploadStartupCancellation.Token;
        try
        {
            var settings = configuration.Fflogs;
            if (!settings.UploadAutoLogin || string.IsNullOrWhiteSpace(settings.UploadEmail))
            {
                return;
            }

            var password = fflogsUploadService.LoadSavedPassword();
            if (string.IsNullOrEmpty(password))
            {
                return;
            }

            // Right after an update the Host package can still be downloading, and the account
            // check settles a moment after load. Wait for both instead of failing the only
            // attempt; a password never leaves the PC for an account that may not use DACT.
            var deadline = Environment.TickCount64 + FflogsUploadStartupWaitMs;
            while (!IsDactAccessAllowed() || !IsHostResourceReady())
            {
                if (Environment.TickCount64 > deadline)
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }

            var chinese = ResolveGameRegionSelection().EffectiveRegion == HostGameRegion.Chinese;
            await fflogsUploadService.LoginAsync(settings.UploadEmail, password, chinese, cancellationToken)
                .ConfigureAwait(false);
            if (settings.UploadAutoStartLive)
            {
                var captureStatus = actRuntime.CaptureStatus;
                if (captureStatus is { ActiveBackend: not ParserCaptureBackend.Inactive, IsRankingSafe: false })
                {
                    logger.Information(
                        $"Skipping FFLogs automatic live upload because capture backend '{captureStatus.ActiveBackend}' " +
                        $"for game version {captureStatus.GameVersion} is not using a verified opcode profile.");
                    return;
                }

                await fflogsUploadService.StartLiveAsync(
                        ResolveActiveCombatLogDirectory(),
                        settings.CreateUploadOptions(chinese),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.Warning($"FFLogs upload auto-start failed: {ex.Message}");
        }
    }

    private void OnParserCaptureStatusChanged(ParserCaptureStatus status)
    {
        if (status is { ActiveBackend: not ParserCaptureBackend.Inactive, IsRankingSafe: false })
        {
            if (fflogsUploadService.IsLiveLogging)
            {
                logger.Warning(
                    $"Stopping active FFLogs live upload because parser switched to non-opcode capture backend '{status.ActiveBackend}'.");
                StartBackgroundOperation(StopLiveUploadForNonOpcodeCaptureAsync);
            }

            if (Day0ParserPolicy.ShouldShowDay0FallbackNotice(
                    status,
                    configuration.LastDay0HookNoticeGameVersion,
                    shownDay0NoticeGameVersion))
            {
                _ = services.Framework.RunOnFrameworkThread(() => ShowDay0FallbackNoticeOnFrameworkThread(status));
            }
        }
    }

    private async Task StopLiveUploadForNonOpcodeCaptureAsync()
    {
        try
        {
            await fflogsUploadService.StopLiveAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Warning($"Failed to stop FFLogs live upload after switching to non-opcode capture: {ex.Message}");
        }
    }

    private void ShowDay0FallbackNoticeOnFrameworkThread(ParserCaptureStatus status)
    {
        if (Volatile.Read(ref pluginDisposing) != 0 || !IsDactAccessAllowed())
        {
            return;
        }

        if (!Day0ParserPolicy.ShouldShowDay0FallbackNotice(
                status,
                configuration.LastDay0HookNoticeGameVersion,
                shownDay0NoticeGameVersion))
        {
            return;
        }

        shownDay0NoticeGameVersion = status.GameVersion;
        day0HookNoticeWindow.Show(status);
    }

    // These can wait: never over a fight or a duty, and never on top of a window that has to be
    // answered before DACT works.
    private bool CanShowNotice()
        => IsDactAccessAllowed() &&
           !thirdPartyPluginNoticeWindow.IsOpen &&
           !coreResourceDownloadWindow.IsOpen &&
           !day0HookNoticeWindow.IsOpen &&
           !services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] &&
           !services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty];

    private void AcknowledgeDay0FallbackNotice(string gameVersion)
    {
        var normalized = gameVersion.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        shownDay0NoticeGameVersion = normalized;
        if (string.Equals(configuration.LastDay0HookNoticeGameVersion, normalized, StringComparison.Ordinal))
        {
            return;
        }

        configuration.LastDay0HookNoticeGameVersion = normalized;
        SaveConfiguration();
    }

    private bool IsHostResourceReady()
    {
        lock (resourcePackOperationLock)
        {
            return hostResourceStatus.State == ResourcePackOperationState.Ready;
        }
    }

    private async Task DisposeRemainingComponentsAsync()
    {
        await ShutdownCactbotOperationsAsync().ConfigureAwait(false);
        await bundledActPluginInitializationTask.ConfigureAwait(false);
        await independentHostStartupTask.ConfigureAwait(false);
        independentHostStartupCancellation.Dispose();
        await EnterHostTopologyAsync("plugin unload").ConfigureAwait(false);
        try
        {
            await lifecycle.DisposeAsync().ConfigureAwait(false);
            await parserEngine.DisposeAsync().ConfigureAwait(false);
            await encounterService.DisposeAsync().ConfigureAwait(false);
            await fflogsEstimateService.DisposeAsync().ConfigureAwait(false);
            fflogsUploadService.Dispose();
            Volatile.Write(ref matchaEventsEnabled, 0);
            actRuntime.SetNetworkSentCaptureEnabled(false);
            await matchaHostSupervisor.DisposeAsync().ConfigureAwait(false);
            await genericHostSupervisor.DisposeAsync().ConfigureAwait(false);
            await hostSupervisor.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            resourcePackManager.Dispose();
            hostTopologyLock.Release();
            lock (cloudRuntimeCancellationLock)
            {
                cloudRuntimeCancellation?.Dispose();
                cloudRuntimeCancellation = null;
            }
            cloudRuntimeTransitionGate.Dispose();
        }
    }

    private void OnReplayLogLineForHost(
        DateTimeOffset timestamp,
        string rawLine,
        string actLine)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }

        // Triggers fire on these lines with their delays, so the broker keeps refusing actions
        // others can see for a while after the last replayed line (see HandleHostCommandAsync).
        Volatile.Write(ref replayHostGuardUntil, Environment.TickCount64 + 30_000);
        hostSupervisor.PublishLog(timestamp, rawLine, actLine, isImport: false);
        genericHostSupervisor.PublishLog(timestamp, rawLine, actLine, isImport: false);
    }

    // Host commands that reach other players or press keys in the game. While a replay feeds
    // the Hosts, triggers reacting to an old fight must not run them in the real one; local
    // speech and drawings stay allowed so the replay can still be checked.
    private static bool IsReplayBlockedHostCommand(string command)
        => command is "postnamazu.chat" or "postnamazu.mark" or "postnamazu.place" or
            "postnamazu.preset" or "postnamazu.sendkey";

    private void SendEncounterSummaryToChat(
        Encounter encounter,
        GameChatChannel channel,
        EncounterExportPreset preset)
    {
        var commands = EncounterTextExporter.BuildChatCommands(
            encounter,
            configuration.Meter,
            text,
            channel,
            zoneNameLocalizer.Localize,
            preset,
            configuration.Meter.ExportCustomTemplate,
            configuration.Meter.ExportCustomRowTemplate);
        if (commands.Count > 0)
        {
            _ = chatExportSender.SendCommandsAsync(commands);
        }
    }

    private void HandleExportCommand(string target)
    {
        var encounter = meterService.DisplayEncounter;
        if (encounter is null)
        {
            logger.Warning("No encounter data available to export.");
            return;
        }

        var arg = target.Trim().ToLowerInvariant();
        switch (arg)
        {
            case "e":
            case "echo":
                SendEncounterSummaryToChat(encounter, GameChatChannel.Echo, EncounterExportPreset.PartySummary);
                break;
            case "p":
            case "party":
            case "a":
            case "alliance":
            case "fc":
                // Only Echo is sent (see EncounterTextExporter.IsAllowedChatCommand); say so in
                // the player's own echo instead of silently doing nothing.
                services.ChatGui.Print(text.Get(
                    "DACT 不会把战斗数据发到小队、团队或部队频道。可以用 /dact export e 发到默语，或在统计窗口的导出菜单里复制文字。",
                    "DACT does not post combat numbers to party, alliance or FC chat. Use /dact export e for Echo, or copy the text from the meter's export menu."));
                break;
            case "self":
                ImGui.SetClipboardText(EncounterTextExporter.Format(
                    encounter,
                    configuration.Meter,
                    text,
                    zoneNameLocalizer.Localize,
                    EncounterExportPreset.SelfOnly));
                break;
            case "full":
            case "multiline":
                ImGui.SetClipboardText(EncounterTextExporter.Format(
                    encounter,
                    configuration.Meter,
                    text,
                    zoneNameLocalizer.Localize,
                    EncounterExportPreset.PartyMultiline));
                break;
            default:
                ImGui.SetClipboardText(EncounterTextExporter.Format(
                    encounter,
                    configuration.Meter,
                    text,
                    zoneNameLocalizer.Localize,
                    EncounterExportPreset.PartySummary,
                    configuration.Meter.ExportCustomTemplate,
                    configuration.Meter.ExportCustomRowTemplate));
                break;
        }
    }

    private void OnRawLogLineForHost(
        DateTimeOffset timestamp,
        string rawLine,
        string actLine,
        bool isImport)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        if (!isImport)
        {
            fflogsEstimateService.ObserveLogLine(actLine);
        }
        hostSupervisor.PublishLog(timestamp, rawLine, actLine, isImport);
        genericHostSupervisor.PublishLog(timestamp, rawLine, actLine, isImport);
    }

    private void OnZoneChangedForHost(uint territoryId, string zoneName)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        // Trigger repositories are territory-scoped; delayed or indefinite PictoACT VFX from
        // the old territory can never be valid after a zone transition.
        triggernometryNativeBridge.Clear();
        pictoActOverlay.Clear();
        var localizedZoneName = zoneNameLocalizer.Localize(territoryId, zoneName);
        fflogsEstimateService.NotifyTerritoryChanged(
            territoryId,
            localizedZoneName);
        // ACT exposes the client-language zone name. Trigger packs commonly compare _zone
        // with that localized value, even when the network parser reports an English name.
        hostSupervisor.PublishZone(territoryId, localizedZoneName);
        genericHostSupervisor.PublishZone(territoryId, localizedZoneName);
    }

    private void OnNetworkReceivedForHost(string connection, long epoch, byte[] message)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        _ = hostSupervisor.PublishSilverDasherNetwork(connection, epoch, message);
        if (Volatile.Read(ref matchaEventsEnabled) == 1)
        {
            _ = matchaHostSupervisor.PublishMatchaNetworkReceived(
                connection,
                epoch,
                message);
        }
    }

    private void OnNetworkSentForMatchaHost(string connection, long epoch, byte[] message)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        if (Volatile.Read(ref matchaEventsEnabled) == 1)
        {
            _ = matchaHostSupervisor.PublishMatchaNetworkSent(connection, epoch, message);
        }
    }

    private void OnMatchaLogLineRequested(object? sender, HostMatchaLogLine logLine)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        try
        {
            _ = services.Framework.RunOnFrameworkThread(() =>
            {
                if (!IsDactAccessAllowed())
                {
                    return;
                }
                if (!actRuntime.InjectExternalPluginLogLine(logLine.Line))
                {
                    logger.Warning(
                        "Matcha produced a malformed overlay log line, or the game-side ACT parser was stopped.");
                }
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Could not relay a Matcha log line to OverlayPlugin.");
        }
    }

    private bool IsFoxTtsAvailableInSharedHost()
    {
        if (!hostSupervisor.IsRunning ||
            configuration.DisabledActPluginIds.Contains("act.foxtts"))
        {
            return false;
        }

        var stages = hostSupervisor.Snapshot.PluginStages;
        var hasFoxFailure = stages.Any(static stage =>
            string.Equals(stage.PluginId, "act.foxtts", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(stage.State, "Failed", StringComparison.OrdinalIgnoreCase));
        return !hasFoxFailure;
    }

    private string BuildAudioRoutingDiagnosticSummary()
    {
        var telemetry = nativeAudioManager.GetTelemetry();
        return $"configured={telemetry.ConfiguredBackend}; effective={telemetry.EffectiveBackendName}; " +
               $"edgeTts=(installed={telemetry.EdgeTtsStatus.IsInstalled},loaded={telemetry.EdgeTtsStatus.IsLoaded},ipc={telemetry.EdgeTtsStatus.IsIpcReady}); " +
               $"foxTtsAvailable={telemetry.FoxTtsAvailable}; device={telemetry.SelectedDeviceName}; " +
               $"fallbackDevice={telemetry.UsingFallbackDevice}; queue={telemetry.PendingQueueCount}; " +
               $"lastEngine={telemetry.LastEngineUsed ?? "none"}; lastError={telemetry.LastError ?? "none"}";
    }

    private void OnMatchaTtsRequested(object? sender, HostTtsRequest request)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        if (!nativeAudioManager.Speak(request.Text, "matcha"))
        {
            logger.Warning(
                "Matcha TTS request could not be handled by any configured audio/TTS backend.");
        }
    }

    private void OnGenericTtsRequested(object? sender, HostTtsRequest request)
    {
        // Permission changes restart the full-trust Host. Reject queued speech from
        // the old session immediately while that restart is still in progress.
        if (!IsDactAccessAllowed() || request.Source != "generic" ||
            !CreateGenericHostPermissionSnapshot().AllowedCapabilities.Values.Any(
                allowed => allowed.Contains(nameof(ActCapability.TextToSpeech))))
        {
            return;
        }
        if (!nativeAudioManager.Speak(request.Text, request.Source))
        {
            logger.Warning(
                "A generic ACT plugin requested TTS, but no configured audio/TTS backend handled it.");
        }
    }

    private void OnMatchaNotificationRequested(
        object? sender,
        HostMatchaNotification notification)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        try
        {
            _ = services.Framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    if (!IsDactAccessAllowed())
                    {
                        return;
                    }
                    var gameNotification = new Notification
                    {
                        Title = "抹茶 / Cafe.Matcha",
                        Content = notification.Message,
                    };
                    gameNotification.IconTexture = notification.Kind switch
                    {
                        HostMatchaNotificationKind.WorldChanged => matchaWorldChangedIcon,
                        HostMatchaNotificationKind.DutyEntered => matchaDutyEnteredIcon,
                        _ => null,
                    };
                    services.NotificationManager.AddNotification(gameNotification);
                }
                catch (Exception exception)
                {
                    logger.Error(
                        exception,
                        "Could not display the Matcha fallback notification.");
                }
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Could not display the Matcha fallback notification.");
        }
    }

    private void OnEncounterChangedForHost(bool finished)
    {
        if (!finished)
        {
            logReplayController.NotifyLiveCombatStarted();
        }
        if (!IsDactAccessAllowed())
        {
            return;
        }
        hostSupervisor.PublishEncounter(finished);
        genericHostSupervisor.PublishEncounter(finished);
    }

    private void OnFrameworkUpdateForHost(IFramework _)
    {
        if (Volatile.Read(ref pluginInitialized) == 0)
        {
            // The subscription order is intentional, but a construction-time frame must
            // not touch windows that have not yet been assigned.
            return;
        }

        SynchronizeCloudAuthenticationState();
        var skinAccount = accountClient.Snapshot;
        if (skinAccount is { CanUseDact: true, UltimateSkinsUnlocked: false, SkinAccountId: { } skinAccountId } &&
            ultimateClearState.CompletedDuty() is > 0 and var completedUltimate)
            accountClient.ObserveUltimateClear(skinAccountId, completedUltimate);
        if (Environment.TickCount64 >= nextFriendDutyCheck)
        {
            nextFriendDutyCheck = Environment.TickCount64 + 500;
            if (accountClient.DutySharing)
                accountClient.ShareDuty(friendDutyProvider.Read(services.ClientState, services.Condition));
        }
        TryStopParserForCloudBanOnFrameworkThread();
        overlayHotkeys.DispatchPending(HandleOverlayHotkey);
        if (!IsDactAccessAllowed())
        {
            return;
        }
        // This handler is registered before both parser consumers, so they observe one
        // coherent mode snapshot for the entire Framework frame.
        encounterModeStateProvider.Update();
        var now = DateTimeOffset.UtcNow;
        TryStartCloudAutoSync(now);
        UpdateHtmlOverlaySuppression(now);
        ApplyPendingPostNamazuHeading(now);
        // The shared Host carries timing-sensitive legacy actions, so ordinary pressure waits
        // for combat to end instead of interrupting Triggernometry or PostNamazu mid-pull.
        hostSupervisor.SetMemoryProtectionCombatState(
            services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]);
        try
        {
            var localPlayer = objectTable.LocalPlayer;
            if (localPlayer is null || localPlayer.EntityId == 0)
            {
                if (Volatile.Read(ref localPlayerPoseSnapshot) is not null)
                {
                    Volatile.Write(ref localPlayerPoseSnapshot, null);
                }
            }
            else
            {
                var pos = localPlayer.Position;
                var rot = localPlayer.Rotation;
                var prev = Volatile.Read(ref localPlayerPoseSnapshot);
                if (prev is null ||
                    prev.EntityId != localPlayer.EntityId ||
                    prev.PositionX != pos.X ||
                    prev.PositionY != pos.Z ||
                    prev.PositionZ != pos.Y ||
                    prev.Rotation != rot)
                {
                    Volatile.Write(
                        ref localPlayerPoseSnapshot,
                        ActPlayerPose.FromDalamud(localPlayer.EntityId, pos.X, pos.Y, pos.Z, rot));
                }
            }
        }
        catch (Exception ex)
        {
            Volatile.Write(ref localPlayerPoseSnapshot, null);
            if (now >= nextHostEntitySnapshotFailureLogAt)
            {
                nextHostEntitySnapshotFailureLogAt = now.AddSeconds(10);
                logger.Error(ex, "Game-side local player pose snapshot failed.");
            }
        }

        var fullSnapshotDue = hostEntitySnapshotBaseline is null || now >= nextHostEntitySnapshotAt;
        if (!fullSnapshotDue && now < nextHostEntityDeltaAt)
        {
            return;
        }
        // The 30 ms captures exist only to keep the Hosts' entities fresh. Without a running
        // Host, reading the whole object table that often is pure cost on the frame thread;
        // the 500 ms capture below still refreshes the identities the parser uses.
        if (!fullSnapshotDue &&
            !hostSupervisor.IsRunning &&
            !genericHostSupervisor.IsRunning &&
            !(Volatile.Read(ref matchaEventsEnabled) == 1 && matchaHostSupervisor.IsRunning))
        {
            return;
        }

        nextHostEntityDeltaAt = now.AddMilliseconds(30);
        if (fullSnapshotDue)
        {
            nextHostEntitySnapshotAt = now.AddMilliseconds(500);
        }

        try
        {
            // Reserved before the object table is read; see HostEntityEpochClock.
            var epoch = hostEntityEpochClock.BeginCapture();
            var baseline = hostEntitySnapshotBaseline;
            var baselineById = hostEntityBaselineById;
            if (!fullSnapshotDue && baseline is not null && baselineById is not null)
            {
                var directDelta = FfxivEntitySnapshotBuilder.TryBuildDeltaDirect(
                    objectTable,
                    partyList,
                    services.ClientState,
                    playerState,
                    now,
                    baseline,
                    baselineById,
                    epoch,
                    hostEntityPartyTypesBuffer,
                    hostEntitySeenIdsBuffer);
                if (directDelta is not null)
                {
                    // An unchanged table is normally not worth a message, but a forwarded log line may
                    // be waiting in the Host for exactly this capture.
                    if (directDelta.Upserts.Count == 0 && directDelta.RemovedIds.Count == 0 &&
                        !hostEntityEpochClock.IsCaptureAwaited)
                    {
                        return;
                    }

                    hostEntityEpochClock.MarkPublished(epoch);
                    System.Text.Json.JsonElement? serializedDelta = null;
                    System.Text.Json.JsonElement SerializedDelta()
                        => serializedDelta ??= System.Text.Json.JsonSerializer.SerializeToElement(directDelta);
                    hostSupervisor.PublishFfxivEntityDelta(SerializedDelta);
                    genericHostSupervisor.PublishFfxivEntityDelta(SerializedDelta);
                    if (Volatile.Read(ref matchaEventsEnabled) == 1)
                    {
                        matchaHostSupervisor.PublishFfxivEntityDelta(SerializedDelta);
                    }
                    return;
                }

                // Territory or local player changed; promote to a full snapshot immediately.
                fullSnapshotDue = true;
                nextHostEntitySnapshotAt = now.AddMilliseconds(500);
            }

            var snapshot = FfxivEntitySnapshotBuilder.Build(
                objectTable,
                partyList,
                services.ClientState,
                playerState,
                now,
                out var nextBaselineById) with { Epoch = epoch };

            // Parser/overlay startup can run on a worker thread, while Dalamud's object table
            // is framework-thread-only. The full fallback also refreshes identity consumers.
            var identities = BuildPlayerIdentities(
                playerState,
                partyList,
                objectTable,
                services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Unconscious]);
            Volatile.Write(ref playerIdentitySnapshot, identities);
            Volatile.Write(ref observedPlayerIdentitySnapshot, BuildObservedPlayerIdentities(objectTable));
            hostEntitySnapshotBaseline = snapshot;
            hostEntityBaselineById = nextBaselineById;
            // Serialized on first use and shared: this is the frame thread, and three
            // Hosts used to cost three serializations of every actor in the zone.
            System.Text.Json.JsonElement? serializedSnapshot = null;
            System.Text.Json.JsonElement SerializedSnapshot()
                => serializedSnapshot ??= System.Text.Json.JsonSerializer.SerializeToElement(snapshot);
            hostSupervisor.PublishFfxivEntities(SerializedSnapshot);
            genericHostSupervisor.PublishFfxivEntities(SerializedSnapshot);
            if (Volatile.Read(ref matchaEventsEnabled) == 1)
            {
                matchaHostSupervisor.PublishFfxivEntities(SerializedSnapshot);
            }

            hostEntityEpochClock.MarkPublished(epoch);
        }
        catch (Exception ex)
        {
            if (now >= nextHostEntitySnapshotFailureLogAt)
            {
                nextHostEntitySnapshotFailureLogAt = now.AddSeconds(10);
                logger.Error(ex, "Game-side FFXIV entity snapshot failed.");
            }
        }
    }

    // Players reported this window coming up by itself and nothing recorded what had opened it.
    // Every way in goes through here, so the next diagnostic report names the source.
    private void OpenStatusWindow(string source)
    {
        if (!statusWindow.IsOpen) logger.Information($"Runtime status window opened from: {source}.");
        statusWindow.IsOpen = true;
    }

    private void OnHostMemoryProtectionChanged(
        object? sender,
        HostMemoryProtectionEventArgs args)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        if (args.Snapshot.State is HostMemoryProtectionState.Normal or
            HostMemoryProtectionState.Disabled)
        {
            return;
        }

        try
        {
            _ = services.Framework.RunOnFrameworkThread(() =>
            {
                if (!IsDactAccessAllowed())
                {
                    return;
                }
                var snapshot = args.Snapshot;
                var inCombat = services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
                if (!memoryProtectionNotices.ShouldShow(snapshot.State, inCombat, DateTimeOffset.UtcNow))
                {
                    return;
                }

                logger.Warning(
                    $"Shared ACT Host memory protection: state={snapshot.State}; " +
                    $"private={snapshot.PrivateBytes / (1024d * 1024d):0} MiB; " +
                    $"available={snapshot.AvailablePhysicalMemoryBytes / (1024d * 1024d):0} MiB; " +
                    $"breaches={snapshot.BreachCount}; combat={inCombat}.");
                var content = snapshot.State switch
                {
                    HostMemoryProtectionState.Monitoring =>
                        text.Format($"共享 ACT Host 私有内存已到 {snapshot.PrivateBytes / (1024d * 1024d * 1024d):0.00} GiB，正在确认是否持续增长；不会立即结束进程。", $"Shared ACT Host private memory reached {snapshot.PrivateBytes / (1024d * 1024d * 1024d):0.00} GiB. Monitoring sustained growth; the process will not be stopped immediately."),
                    HostMemoryProtectionState.DeferredForCombat =>
                        text.Get("共享 ACT Host 已持续超过 3 GiB。当前仍在战斗，自动回收会等到脱战。", "Shared ACT Host memory remained above 3 GiB. Automatic recovery will wait for combat to end."),
                    HostMemoryProtectionState.EmergencyCountdown =>
                        text.Get("共享 ACT Host 内存已进入紧急区间，10 秒后将尝试平滑重启；点这条提示可打开运行状态，选择本次忽略。", "Shared ACT Host memory reached an emergency level. A graceful restart will be attempted in 10 seconds; click this notice to open the runtime status and ignore it for this session."),
                    HostMemoryProtectionState.Recycling =>
                        text.Get("正在平滑重启共享 ACT Host。Triggernometry、鲶鱼精邮差与 FoxTTS 会短暂停止，未执行的延时动作或发送队列可能丢失。", "The shared ACT Host is restarting gracefully. Triggernometry, PostNamazu, and FoxTTS will pause briefly; pending delayed actions or send queues may be lost."),
                    HostMemoryProtectionState.Ignored =>
                        text.Get("本次 Host 会话已忽略自动内存回收；请留意系统剩余内存，手动重启 Host 后保护会恢复。", "Automatic memory recovery is ignored for this Host session. Watch available system memory; protection resumes after a manual Host restart."),
                    HostMemoryProtectionState.CircuitOpen =>
                        text.Get("十分钟内已自动恢复两次，本次已停止共享 ACT Host 且不再自动重启。请查看状态与日志后手动启动。", "Two automatic recoveries occurred within ten minutes. The shared ACT Host has stopped and will not restart automatically. Review the status and logs before starting it manually."),
                    _ => snapshot.Detail,
                };
                var toast = new Notification
                {
                    Title = text.Get("共享 ACT Host 内存保护", "Shared ACT Host memory protection"),
                    Content = content,
                    Type = snapshot.State == HostMemoryProtectionState.CircuitOpen
                        ? NotificationType.Error
                        : NotificationType.Warning,
                };
                // Stay for the whole countdown, or until dismissed once the Host is stopped for good:
                // the window no longer opens to say so.
                if (snapshot.State == HostMemoryProtectionState.EmergencyCountdown)
                    toast.InitialDuration = HostMemoryProtectionPolicy.EmergencyCountdown;
                else if (snapshot.State == HostMemoryProtectionState.CircuitOpen)
                    toast.InitialDuration = TimeSpan.MaxValue;
                // The status window covers the fight, so only the player's own click opens it.
                services.NotificationManager.AddNotification(toast).Click += _ =>
                {
                    if (IsDactAccessAllowed()) OpenStatusWindow("memory protection notice");
                };
            });
        }
        catch (Exception exception)
        {
            // A UI notification failure must not interfere with the protection state machine.
            logger.Error(exception, "Could not display the shared Host memory protection status.");
        }
    }

    private void OnPostNamazuHeadingRequested(
        object? sender,
        HostPostNamazuHeading heading)
    {
        if (IsDactAccessAllowed())
        {
            Interlocked.Exchange(ref pendingPostNamazuHeading, heading);
        }
    }

    private unsafe void ApplyPendingPostNamazuHeading(DateTimeOffset now)
    {
        var heading = Interlocked.Exchange(ref pendingPostNamazuHeading, null);
        if (heading is null ||
            now - heading.Timestamp > TimeSpan.FromSeconds(1) ||
            !float.IsFinite(heading.Heading) ||
            !configuration.IsActCapabilityAllowed(
                "postnamazu",
                ActCapability.NativeGameMemory))
        {
            return;
        }

        var localPlayer = objectTable.LocalPlayer;
        if (localPlayer is null ||
            localPlayer.Address == 0 ||
            localPlayer.Address != (nint)heading.Address)
        {
            return;
        }

        // The isolated Host supplies the address for legacy callback compatibility, but only the
        // live local-player pointer is writable. This prevents the bridge from becoming a general
        // cross-process memory-write primitive while preserving U6b's short heading updates.
        ((NativeGameObject*)localPlayer.Address)->Rotation =
            MathF.IEEERemainder(heading.Heading, MathF.Tau);
    }

    private void OnHostCommandRequested(object? sender, HostCommandInvocation invocation)
    {
        if (!IsDactAccessAllowed())
        {
            hostSupervisor.ReplyCommand(
                invocation.CorrelationId,
                false,
                "banned",
                "DACT access is banned.");
            return;
        }
        if (configuration.SimplifiedModeEnabled)
        {
            hostSupervisor.ReplyCommand(
                invocation.CorrelationId,
                false,
                "disabled",
                "ACT plugin commands are disabled in simplified mode.");
            return;
        }

        if (hostCommandQueue.Writer.TryWrite(invocation))
        {
            return;
        }

        logger.Warning(
            $"ACT Host command broker queue is full; rejecting " +
            $"plugin={invocation.Request.PluginId} action={invocation.Request.Command}.");
        hostSupervisor.ReplyCommand(
            invocation.CorrelationId,
            false,
            "busy",
            "The bounded game-side command broker queue is full.");
    }

    private void OnSilverDasherNotificationRequested(
        object? sender,
        HostSilverDasherNotification notification)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        try
        {
            _ = services.Framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    if (!IsDactAccessAllowed())
                    {
                        return;
                    }
                    services.NotificationManager.AddNotification(new Notification
                    {
                        Title = "银山雀儿 / SilverDasher",
                        Content = string.IsNullOrWhiteSpace(notification.Detail)
                            ? notification.Message
                            : $"{notification.Message}\n{notification.Detail}",
                        Type = NotificationType.Info,
                    });
                }
                catch (Exception exception)
                {
                    logger.Error(
                        exception,
                        "Could not display the SilverDasher game-side notification.");
                }
            });
        }
        catch (Exception exception)
        {
            logger.Error(exception, "Could not display the SilverDasher game-side notification.");
        }
    }

    private async Task RunHostCommandBrokerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var invocation in hostCommandQueue.Reader.ReadAllAsync(cancellationToken)
                               .ConfigureAwait(false))
            {
                await HandleHostCommandAsync(invocation, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task HandleHostCommandAsync(
        HostCommandInvocation invocation,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!IsDactAccessAllowed())
            {
                hostSupervisor.ReplyCommand(
                    invocation.CorrelationId,
                    false,
                    "banned",
                    "DACT access is banned.");
                return;
            }
            if (Environment.TickCount64 < Volatile.Read(ref replayHostGuardUntil) &&
                IsReplayBlockedHostCommand(invocation.Request.Command))
            {
                logger.Warning(
                    $"ACT Host command broker refused plugin={invocation.Request.PluginId} " +
                    $"action={invocation.Request.Command} during offline log replay.");
                hostSupervisor.ReplyCommand(
                    invocation.CorrelationId,
                    false,
                    "replay",
                    "Blocked while an offline log replay feeds the ACT Host.");
                return;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            string? resultDetail = null;
            switch (invocation.Request.Command)
            {
                case "tts":
                    var ttsPluginId = invocation.Request.PluginId;
                    var isAllowedTtsPlugin =
                        string.Equals(ttsPluginId, "triggernometry", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ttsPluginId, "silverdasher", StringComparison.OrdinalIgnoreCase);
                    if (!isAllowedTtsPlugin)
                    {
                        throw new UnauthorizedAccessException(
                            "Only Triggernometry or SilverDasher may request the TTS broker capability.");
                    }

                    if (!configuration.IsActCapabilityAllowed(
                            ttsPluginId,
                            ActCapability.TextToSpeech))
                    {
                        throw new UnauthorizedAccessException(
                            $"{ttsPluginId} TTS capability is denied.");
                    }

                    if (!invocation.Request.Arguments.TryGetValue("text", out var speech) ||
                        speech.Length is 0 or > 2000)
                    {
                        throw new InvalidDataException("TTS payload is invalid.");
                    }

                    if (nativeAudioManager.TryHandleTriggernometryTts(speech, ttsPluginId.ToLowerInvariant()))
                    {
                        resultDetail = HostMessageTypes.TtsHandledByGameDetail;
                    }
                    break;
                case "triggernometry.overlay":
                    if (!string.Equals(
                            invocation.Request.PluginId,
                            "triggernometry",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new UnauthorizedAccessException(
                            "Only Triggernometry may request the OverlayPlugin handler broker.");
                    }

                    if (!configuration.IsActCapabilityAllowed(
                            "triggernometry",
                            ActCapability.HighRiskScript))
                    {
                        throw new UnauthorizedAccessException(
                            "Triggernometry OverlayPlugin handler capability is denied.");
                    }

                    if (!invocation.Request.Arguments.TryGetValue("payload", out var overlayPayload))
                    {
                        throw new InvalidDataException(
                            "Triggernometry OverlayPlugin payload is missing.");
                    }

                    resultDetail = await actRuntime
                        .CallOverlayHandlerAsync(overlayPayload, timeout.Token)
                        .ConfigureAwait(false);
                    break;
                case "postnamazu.chat":
                    if (!string.Equals(
                            invocation.Request.PluginId,
                            "postnamazu",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new UnauthorizedAccessException(
                            "Only PostNamazu may request the game-command broker capability.");
                    }

                    if (!configuration.IsActCapabilityAllowed(
                            "postnamazu",
                            ActCapability.GameCommand))
                    {
                        throw new UnauthorizedAccessException(
                            "PostNamazu game-command capability is denied.");
                    }

                    if (!invocation.Request.Arguments.TryGetValue("text", out var command))
                    {
                        throw new InvalidDataException("PostNamazu command payload is missing.");
                    }

                    ValidatePostNamazuCommand(command);
                    await NativePostNamazuBridge
                        .SendCommandAsync(command, timeout.Token)
                        .ConfigureAwait(false);
                    break;
                case "postnamazu.mark":
                case "postnamazu.place":
                case "postnamazu.pictoact":
                case "postnamazu.hint":
                case "postnamazu.warn":
                case "postnamazu.lockon":
                case "postnamazu.preset":
                case "postnamazu.sendkey":
                    if (!string.Equals(
                            invocation.Request.PluginId,
                            "postnamazu",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new UnauthorizedAccessException(
                            "Only PostNamazu may request the marking broker capability.");
                    }

                    if (!configuration.IsActCapabilityAllowed(
                            "postnamazu",
                            ActCapability.GameCommand))
                    {
                        throw new UnauthorizedAccessException(
                            "PostNamazu game-command capability is denied.");
                    }

                    if (!invocation.Request.Arguments.TryGetValue("payload", out var payload))
                    {
                        throw new InvalidDataException("PostNamazu semantic payload is missing.");
                    }

                    if (invocation.Request.Command == "postnamazu.mark")
                    {
                        await NativePostNamazuBridge
                            .SendMarkAsync(payload, timeout.Token)
                            .ConfigureAwait(false);
                    }
                    else if (invocation.Request.Command == "postnamazu.place")
                    {
                        await NativePostNamazuBridge
                            .SendWaymarksAsync(payload, timeout.Token)
                            .ConfigureAwait(false);
                    }
                    else if (invocation.Request.Command == "postnamazu.pictoact")
                    {
                        if (!configuration.IsActCapabilityAllowed(
                                "postnamazu",
                                ActCapability.NativeGameMemory))
                        {
                            throw new UnauthorizedAccessException(
                                "PostNamazu native game-memory capability is denied.");
                        }

                        // The Host broker runs in the background, while PictoACT parsing may
                        // resolve game objects and native VFX creation always touches game state.
                        await services.Framework
                            .RunOnFrameworkThread(() =>
                            {
                                // A timed-out callback can remain queued for a later frame;
                                // reject it before it can touch an overlay being disposed.
                                timeout.Token.ThrowIfCancellationRequested();
                                pictoActOverlay.Apply(payload);
                            })
                            .WaitAsync(timeout.Token)
                            .ConfigureAwait(false);
                    }
                    else if (invocation.Request.Command is
                             "postnamazu.hint" or
                             "postnamazu.warn" or
                             "postnamazu.lockon")
                    {
                        if (!configuration.IsActCapabilityAllowed(
                                "postnamazu",
                                ActCapability.NativeGameMemory))
                        {
                            throw new UnauthorizedAccessException(
                                "PostNamazu native game-memory capability is denied.");
                        }

                        await services.Framework
                            .RunOnFrameworkThread(() =>
                            {
                                // A request may time out while waiting for the next game frame.
                                // Never execute its native pointer after the Host has abandoned it.
                                timeout.Token.ThrowIfCancellationRequested();
                                if (invocation.Request.Command == "postnamazu.lockon")
                                {
                                    triggernometryNativeBridge.CreateLockOn(payload);
                                }
                                else
                                {
                                    triggernometryNativeBridge.ShowGimmickHint(
                                        payload,
                                        invocation.Request.Command == "postnamazu.hint");
                                }
                            })
                            .WaitAsync(timeout.Token)
                            .ConfigureAwait(false);
                    }
                    else if (invocation.Request.Command == "postnamazu.preset")
                    {
                        await NativePostNamazuBridge
                            .SendPresetAsync(payload, timeout.Token)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await NativePostNamazuBridge
                            .SendKeyAsync(payload, timeout.Token)
                            .ConfigureAwait(false);
                    }

                    break;
                default:
                    throw new UnauthorizedAccessException(
                        $"Unknown Host command '{invocation.Request.Command}' is denied.");
            }

            logger.Information(
                $"ACT Host command broker allowed plugin={invocation.Request.PluginId} " +
                $"action={invocation.Request.Command}.");

            hostSupervisor.ReplyCommand(
                invocation.CorrelationId,
                true,
                "completed",
                resultDetail);
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"ACT Host command '{invocation.Request.Command}' was rejected.");
            hostSupervisor.ReplyCommand(
                invocation.CorrelationId,
                false,
                "denied",
                ex.Message);
        }
    }

    private static void ValidatePostNamazuCommand(string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (!command.StartsWith('/'))
        {
            throw new InvalidDataException(
                "PostNamazu commands must begin with '/'.");
        }
    }

    private static IReadOnlyList<ActPlayerIdentity> BuildPlayerIdentities(
        IPlayerState playerState,
        IPartyList partyList,
        IObjectTable objectTable,
        bool localPlayerDead)
    {
        var identities = new Dictionary<string, ActPlayerIdentity>(StringComparer.OrdinalIgnoreCase);
        var rotations = new Dictionary<uint, float>();
        foreach (var gameObject in objectTable)
        {
            if (gameObject.EntityId != 0)
            {
                rotations[gameObject.EntityId] = gameObject.Rotation;
            }
        }

        var localGameObject = objectTable.LocalPlayer;
        if (playerState.IsLoaded && !string.IsNullOrWhiteSpace(playerState.CharacterName))
        {
            var localPosition = ActCoordinateMapper.FromDalamud(
                localGameObject?.Position.X ?? 0,
                localGameObject?.Position.Y ?? 0,
                localGameObject?.Position.Z ?? 0);
            var identity = new ActPlayerIdentity(
                playerState.CharacterName,
                playerState.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty,
                playerState.ClassJob.ValueNullable?.Abbreviation.ToString() ?? string.Empty,
                true,
                localPlayerDead)
            {
                EntityId = playerState.EntityId,
                ContentId = playerState.ContentId,
                WorldId = playerState.HomeWorld.RowId,
                JobId = unchecked((byte)playerState.ClassJob.RowId),
                Level = unchecked((byte)playerState.EffectiveLevel),
                CurrentHp = localPlayerDead ? 0u : 1u,
                MaxHp = 1,
                PositionX = localPosition.X,
                PositionY = localPosition.Y,
                PositionZ = localPosition.Z,
                Rotation = localGameObject?.Rotation ?? 0,
            };
            identities[identity.DisplayName] = identity;
        }

        foreach (var (member, partyGroup) in PartyRosterReader.Read(partyList))
        {
            var name = member.Name.TextValue;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var position = ActCoordinateMapper.FromDalamud(
                member.Position.X,
                member.Position.Y,
                member.Position.Z);
            var identity = new ActPlayerIdentity(
                name,
                member.World.ValueNullable?.Name.ToString() ?? string.Empty,
                member.ClassJob.ValueNullable?.Abbreviation.ToString() ?? string.Empty,
                (member.ContentId != 0 && member.ContentId == playerState.ContentId) ||
                (member.EntityId != 0 && member.EntityId == playerState.EntityId),
                member.MaxHP > 0 && member.CurrentHP == 0)
            {
                EntityId = member.EntityId,
                ContentId = member.ContentId,
                WorldId = member.World.RowId,
                JobId = unchecked((byte)member.ClassJob.RowId),
                Level = member.Level,
                CurrentHp = member.CurrentHP,
                MaxHp = member.MaxHP,
                CurrentMp = member.CurrentMP,
                MaxMp = member.MaxMP,
                TerritoryId = unchecked((ushort)member.Territory.RowId),
                PositionX = position.X,
                PositionY = position.Y,
                PositionZ = position.Z,
                Rotation = rotations.GetValueOrDefault(member.EntityId),
                PartyGroup = partyGroup,
            };
            identities[identity.DisplayName] = identity;
        }

        return identities.Values.ToArray();
    }

    internal static IReadOnlyList<ActPlayerIdentity> BuildObservedPlayerIdentities(IObjectTable objectTable)
        // This runs on the framework thread. Keep nearby players separate from the
        // roster so they cannot make Auto think the player has joined a party.
        => objectTable.OfType<Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter>()
            .Where(player => player.EntityId is not (0 or 0xE0000000) && !string.IsNullOrWhiteSpace(player.Name.TextValue))
            .Select(player => new ActPlayerIdentity(player.Name.TextValue,
                player.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty,
                player.ClassJob.ValueNullable?.Abbreviation.ToString() ?? string.Empty,
                player.EntityId == objectTable.LocalPlayer?.EntityId, player.CurrentHp == 0)
            {
                EntityId = player.EntityId,
                WorldId = player.HomeWorld.RowId,
                JobId = unchecked((byte)player.ClassJob.RowId),
            }).ToArray();

    private GameRegionSelection ResolveGameRegionSelection()
        => GameRegionResolver.Resolve(
            configuration.GameRegionMode,
            clientLanguageName,
            nativeClientLanguageCode);

    private HostGameContext GetHostGameContext()
        => ResolveGameRegionSelection().ToHostContext();

    private void SetGameRegionMode(GameRegionMode mode)
    {
        if (configuration.GameRegionMode == mode)
        {
            return;
        }

        configuration.GameRegionMode = mode;
        SaveConfiguration();
        var selection = ResolveGameRegionSelection();
        logger.Information(
            $"Game region mode changed: mode={selection.Mode}, detected={selection.DetectedRegion}, " +
            $"effective={selection.EffectiveRegion}, nativeLanguageCode={selection.NativeClientLanguageCode?.ToString() ?? "unknown"}, " +
            $"language={selection.ClientLanguage}.");
        StartBackgroundOperation(() => ApplyGameRegionChangeAsync(selection));
    }

    private void SetParserCaptureMode(ParserCaptureMode mode)
    {
        var normalized = Day0ParserPolicy.Normalize(mode);
        if (configuration.ParserCaptureMode == normalized)
        {
            return;
        }

        configuration.ParserCaptureMode = normalized;
        SaveConfiguration();
        logger.Information($"Parser capture mode changed to {normalized}; restarting parser if running.");
        StartBackgroundOperation(async () =>
        {
            if (parserEngine.Status.State == ParserState.Running)
            {
                await parserEngine.RestartAsync(CancellationToken.None).ConfigureAwait(false);
            }
        });
    }

    private string FormatOverlayFusionStatus()
    {
        var fusion = configuration.OverlayFusion ??= new GameUiFusionSettings();
        if (fusion.RenderMode != OverlayRenderMode.NativeInGame)
        {
            return string.Empty;
        }

        var active = inGameOverlayRenderer.ActiveNativeWindowCount;
        if (lastFusionDecision.Reason == GameUiFusionReason.None)
        {
            return text.Format(
                $"已融合 {active} 个窗口",
                $"{active} native window(s)");
        }

        var reason = GameUiFusionPolicy.DescribeReason(lastFusionDecision.Reason, text);
        return text.Format(
            $"已融合 {active} 个窗口 · {reason}",
            $"{active} native window(s) · {reason}");
    }

    private string BuildOverlayFusionDiagnosticSummary()
    {
        var fusion = configuration.OverlayFusion ??= new GameUiFusionSettings();
        return $"mode={fusion.RenderMode}; nativeCactbot={fusion.NativeCactbotRaidboss}; " +
               $"fps={fusion.OffscreenOverlayTargetFps}; activeNativeWindows={inGameOverlayRenderer.ActiveNativeWindowCount}; " +
               $"activeTextures={inGameOverlayRenderer.ActiveTextureCount}; fusionReason={lastFusionDecision.Reason}";
    }

    private void ApplyOverlayFusionSettings(bool requiresOverlayRestart)
    {
        var fusion = configuration.OverlayFusion ??= new GameUiFusionSettings();
        fusion.Normalize();
        GameUiFusionPolicy.SyncDalamudUiHideFlags(services.PluginInterface.UiBuilder, fusion);
        actRuntime.ApplyGameUiFusionSettings();
        UpdateHtmlOverlaySuppression(DateTimeOffset.UtcNow, force: true);
        SaveConfiguration();

        if (!requiresOverlayRestart)
        {
            return;
        }

        logger.Information($"Overlay render mode changed to {fusion.RenderMode}; restarting overlay runtime if running.");
        var previouslyVisibleOverlays = configuration.OverlayWindows
            .Where(static pair => pair.Value.IsVisible)
            .Select(static pair => pair.Key)
            .ToArray();
        StartBackgroundOperation(async () =>
        {
            if (parserEngine.Status.State == ParserState.Running)
            {
                await parserEngine.RestartAsync(CancellationToken.None).ConfigureAwait(false);
                if (previouslyVisibleOverlays.Length > 0 && Volatile.Read(ref pluginDisposing) == 0)
                {
                    await services.Framework.RunOnFrameworkThread(() =>
                    {
                        foreach (var overlayName in previouslyVisibleOverlays)
                        {
                            if (!configuration.GetOverlayWindowSettings(overlayName).IsVisible)
                            {
                                actRuntime.ShowHtmlOverlay(overlayName);
                            }
                        }
                    }).ConfigureAwait(false);
                }
            }
        });
    }

    private async Task ApplyGameRegionChangeAsync(GameRegionSelection requestedSelection)
    {
        if (!IsDactAccessAllowed())
        {
            return;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var parserWasActive = parserEngine.Status.State is
            ParserState.Running or
            ParserState.Initializing or
            ParserState.Faulted;
        if (parserWasActive)
        {
            if (!IsDactAccessAllowed())
            {
                return;
            }
            await parserEngine.RestartAsync(timeout.Token).ConfigureAwait(false);
        }

        await EnterHostTopologyAsync("game region switch", timeout.Token).ConfigureAwait(false);
        try
        {
            if (!IsDactAccessAllowed())
            {
                return;
            }
            var sharedWasRunning = hostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var matchaWasRunning = matchaHostSupervisor.Snapshot.State == HostSupervisorState.Running;
            var genericWasRunning = genericHostSupervisor.Snapshot.State == HostSupervisorState.Running;

            // Host startup consumes region context during its handshake, so each active process
            // must reconnect; changing the in-memory repository under loaded ACT plugins is unsafe.
            if (genericWasRunning)
            {
                await genericHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
            }
            if (matchaWasRunning)
            {
                Volatile.Write(ref matchaEventsEnabled, 0);
                actRuntime.SetNetworkSentCaptureEnabled(false);
                await matchaHostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
            }
            if (sharedWasRunning)
            {
                await hostSupervisor.StopAsync(timeout.Token).ConfigureAwait(false);
                if (!IsDactAccessAllowed())
                {
                    return;
                }
                await hostSupervisor.StartAsync(timeout.Token).ConfigureAwait(false);
                await hostSupervisor.WaitForPluginStartupAsync(timeout.Token).ConfigureAwait(false);
            }
            if (matchaWasRunning && sharedWasRunning)
            {
                await StartMatchaAfterSharedHostAsync(timeout.Token, throwOnFailure: true)
                    .ConfigureAwait(false);
            }
            if (genericWasRunning)
            {
                await StartGenericHostAsync(timeout.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            hostTopologyLock.Release();
        }

        var appliedSelection = ResolveGameRegionSelection();
        await services.Framework.RunOnFrameworkThread(() =>
            services.NotificationManager.AddNotification(new()
            {
                Title = text.Get("游戏区域已切换", "Game region changed"),
                Content = text.Format(
                    $"已切换为 {FormatGameRegion(appliedSelection.EffectiveRegion)}；解析器和正在运行的扩展 Host 已刷新。",
                    $"Switched to {FormatGameRegion(appliedSelection.EffectiveRegion)}; the parser and active extension Hosts were refreshed."),
            })).ConfigureAwait(false);

        if (requestedSelection.Mode != configuration.GameRegionMode)
        {
            logger.Information(
                "A newer game-region selection superseded this refresh; the latest selection will own the final restart.");
        }
    }

    private string FormatGameRegion(HostGameRegion region)
        => region == HostGameRegion.Chinese
            ? text.Get("国服", "China")
            : text.Get("国际服", "Global");

    private static unsafe byte? ReadNativeClientLanguageCode(IPluginLog log)
    {
        try
        {
            var framework = NativeFramework.Instance();
            return framework == null ? null : framework->ClientLanguage;
        }
        catch (Exception exception)
        {
            // A missing native address must not prevent startup; Auto visibly falls back
            // to Global and the manual selector remains available.
            log.Warning(exception, "The native FFXIV client region could not be read.");
            return null;
        }
    }

    private void UpdateHtmlOverlaySuppression(DateTimeOffset now, bool force = false)
    {
        if (!force && now < nextForegroundCheckAt)
        {
            return;
        }

        nextForegroundCheckAt = now.AddMilliseconds(100);
        var fusion = configuration.OverlayFusion ??= new GameUiFusionSettings();
        GameUiFusionPolicy.SyncDalamudUiHideFlags(services.PluginInterface.UiBuilder, fusion);
        // Evaluate GameUiFusionPolicy on Framework.Update as well as DrawCore so cutscene /
        // GPose / ScrollLock suppression still updates when Dalamud skips Draw().
        var fusionContext = GameUiFusionPolicy.Capture(
            services.Condition,
            services.ClientState,
            gameGui,
            services.PluginInterface.UiBuilder);
        var fusionDecision = GameUiFusionPolicy.Evaluate(fusion, fusionContext);
        lastFusionDecision = fusionDecision;
        // Native in-game overlays render inside the game framebuffer and never float over
        // other desktop apps, so OS foreground focus suppression only applies to legacy WinForms.
        var focusSuppressed = fusion.RenderMode == OverlayRenderMode.LegacyWinForms &&
                              configuration.HideHtmlOverlaysWhenGameUnfocused &&
                              !GameForegroundDetector.IsCurrentProcessForeground();
        var shouldSuppress = configuration.SimplifiedModeEnabled ||
                             focusSuppressed ||
                             fusionDecision.SuppressOverlays;
        if (!force && shouldSuppress == htmlOverlaySuppressionApplied)
        {
            return;
        }

        htmlOverlaySuppressionApplied = shouldSuppress;
        actRuntime.SetHtmlOverlaysSuppressed(shouldSuppress);
    }

    private sealed record SimplifiedWindowSnapshot(
        bool Settings,
        bool Status,
        bool Help,
        bool Launcher,
        bool ThirdPartyNotice,
        bool MeterStyleEditor);
}
