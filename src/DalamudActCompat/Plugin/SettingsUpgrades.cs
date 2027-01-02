using DalamudActCompat.ActRuntime;
using DalamudActCompat.Compatibility.PluginHost;
using DalamudActCompat.Infrastructure.Resources;
using DalamudActCompat.Meter;

namespace DalamudActCompat.Plugin;

/// <summary>One change that settings stored by an older DACT go through, once.</summary>
/// <param name="Version">The settings version this step brings them to.</param>
internal sealed record SettingsUpgradeStep(int Version, Action<PluginConfiguration> Apply);

/// <summary>
/// Every change stored settings have gone through, in order. This list is the only place that
/// knows which settings version is the newest: a new change is one more line at its end, and
/// neither the settings class nor a test that names "the newest version" has to follow.
/// The steps used to be one long method inside the settings class.
/// </summary>
internal static class SettingsUpgrades
{
    internal static readonly IReadOnlyList<SettingsUpgradeStep> Steps =
    [
        new(2, static settings => settings.Meter.MigrateLegacyLocalPlayerColor()),
        new(3, static settings =>
        {
            settings.EnableParsing = true;
            settings.AutoStartParser = true;
        }),
        new(4, static settings =>
        {
            if (settings.Meter.DpsMetric == DpsMetric.EncDps)
            {
                settings.Meter.DpsMetric = DpsMetric.Rdps;
            }
        }),
        new(5, MergeCactbotOverlays),
        new(6, MarkUsedCactbotOverlays),
        new(7, static settings =>
        {
            settings.DisabledActPluginIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            settings.DisabledActPluginIds.Add("silverdasher");
        }),
        new(8, static settings =>
        {
            // Existing unknown plugins remain disabled until their full-trust Host consent is explicit.
            settings.TrustedGenericActPluginIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pluginId in settings.ActPluginPermissions.Keys.Where(
                         pluginId => !ActPluginPackageInstaller.IsSpecializedPluginId(pluginId)))
            {
                settings.DisabledActPluginIds.Add(pluginId);
            }
        }),
        // Debug mode historically implied parity capture. Make the expensive
        // research recorder an explicit opt-in without changing other diagnostics.
        new(9, static settings => settings.EnableFflogsParityRecorder = false),
        new(10, static settings =>
        {
            // Existing users keep the classic meter while the new visibility policy starts
            // enabled exactly like a fresh install; simplified mode remains opt-in.
            settings.HideHtmlOverlaysWhenGameUnfocused = true;
            settings.OverlayFusion = new GameUiFusionSettings();
            settings.SimplifiedModeEnabled = false;
        }),
        // Existing installations inherit detection instead of being silently pinned to
        // the CN behavior that older builds happened to expose.
        new(11, static settings => settings.GameRegionMode = GameRegionMode.Auto),
        new(12, static settings =>
        {
            settings.Meter.MigrateIndependentWindows();
            settings.Meter.NormalizeCustomization();
        }),
        new(13, static settings =>
        {
            // Job and name describe one player identity. Keeping them independently
            // configurable created incomplete rows and duplicated editor slots.
            settings.Meter.MigratePlayerIdentitySlots();
            settings.Meter.NormalizeCustomization();
        }),
        new(14, static settings =>
        {
            settings.Meter.NormalizeCustomization();
            settings.Meter.MigrateMeterFeedbackLayout();
            settings.Meter.NormalizeCustomization();
        }),
        new(15, static settings =>
        {
            settings.Meter.MigrateIndependentRoleSplitSlots();
            settings.Meter.NormalizeCustomization();
        }),
        new(16, static settings =>
        {
            settings.Meter.MigrateIndependentRoleSplitWindows();
            settings.Meter.NormalizeCustomization();
        }),
        // Horizontal previously ignored its stored opacity and always drew
        // transparently. Preserve that appearance until the user opts in.
        new(17, static settings => settings.Meter.HorizontalWindow.BackgroundOpacity = 0),
        // People upgrading from 0.4 get the 1.0 tour once; fresh installs start at 18.
        new(18, static settings => settings.ShowNewVersionTour = true),
        new(19, static settings =>
        {
            // "Everyone" was the untouched default until 1.0.0.7, so a stored value says nothing
            // about intent; it moves to Auto once. Only a meter set to follow the parse scope
            // shows that the player wants everyone parsed, and keeps it.
            if (settings.ParserScope == ParserScope.All && settings.Meter.DisplayScope != MeterDisplayScope.ParserScope)
            {
                settings.ParserScope = ParserScope.Auto;
            }
        }),
        new(20, static settings =>
        {
            // A quick button nobody moved leaves the party list (see LauncherPlacement).
            var place = UI.LauncherPlacement.AfterUpdate(new(settings.LauncherPositionX, settings.LauncherPositionY));
            settings.LauncherPositionX = place.X;
            settings.LauncherPositionY = place.Y;
        }),
        // Until 1.0.5.1 the core components came by themselves. Whoever used DACT then goes on
        // getting them with every update; only new installations are asked. An answer is already
        // there when a backup older than the question was restored on this computer.
        new(21, static settings =>
        {
            if (settings.CoreComponents == CoreComponentAnswer.NotAsked) settings.CoreComponents = CoreComponentAnswer.Wanted;
        }),
    ];

    /// <summary>The version new settings start at, and the one every stored file ends at.</summary>
    public static int Newest => Steps[^1].Version;

    /// <summary>Runs the steps the stored settings have not been through. Returns whether any ran.</summary>
    public static bool Run(PluginConfiguration settings) => Run(settings, Steps);

    internal static bool Run(PluginConfiguration settings, IReadOnlyList<SettingsUpgradeStep> steps)
    {
        var ran = false;
        foreach (var step in steps)
        {
            if (settings.Version >= step.Version) continue;
            step.Apply(settings);
            settings.Version = step.Version;
            ran = true;
        }

        return ran;
    }

    private static void MergeCactbotOverlays(PluginConfiguration settings)
    {
        settings.OverlayWindows ??= new Dictionary<string, HtmlOverlayWindowSettings>(
            StringComparer.OrdinalIgnoreCase);
        if (settings.OverlayWindows.Remove(
                SelfHostedActRuntime.CactbotCombinedTemplateName,
                out var combinedTemplateSettings))
        {
            if (!settings.OverlayWindows.TryGetValue(
                    SelfHostedActRuntime.CactbotOverlayName,
                    out var existingCombinedSettings) ||
                combinedTemplateSettings.OpenOnStartup)
            {
                settings.OverlayWindows[SelfHostedActRuntime.CactbotOverlayName] =
                    combinedTemplateSettings;
            }
            else
            {
                existingCombinedSettings.OpenOnStartup |=
                    combinedTemplateSettings.OpenOnStartup;
            }
        }

        var independentRaidbossOpen =
            settings.OverlayWindows.TryGetValue(
                SelfHostedActRuntime.CactbotAlertsOverlayName,
                out var alertsSettings) && alertsSettings.OpenOnStartup ||
            settings.OverlayWindows.TryGetValue(
                SelfHostedActRuntime.CactbotTimelineOverlayName,
                out var timelineSettings) && timelineSettings.OpenOnStartup;
        if (!settings.OverlayWindows.TryGetValue(
                SelfHostedActRuntime.CactbotOverlayName,
                out var combinedSettings))
        {
            combinedSettings = new HtmlOverlayWindowSettings();
            settings.OverlayWindows[SelfHostedActRuntime.CactbotOverlayName] = combinedSettings;
        }

        // The legacy built-in window always opened. Preserve that behavior unless the
        // user had explicitly opened one of the independent Raidboss templates.
        combinedSettings.OpenOnStartup = !independentRaidbossOpen;
        if (SelfHostedActRuntime.IsCactbotOverlayName(settings.SelectedOverlayTemplate))
        {
            settings.SelectedCactbotOverlay =
                SelfHostedActRuntime.NormalizeCactbotOverlayName(settings.SelectedOverlayTemplate);
            settings.SelectedOverlayTemplate = "Kagerou";
        }
    }

    private static void MarkUsedCactbotOverlays(PluginConfiguration settings)
    {
        settings.OverlayWindows ??= new Dictionary<string, HtmlOverlayWindowSettings>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var (name, overlay) in settings.OverlayWindows)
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
            var hasUsageEvidence = overlay.HasBeenOpened ||
                                   overlay.OpenOnStartup ||
                                   !string.IsNullOrWhiteSpace(overlay.SourceUrl) ||
                                   overlay.Left is not null ||
                                   overlay.Top is not null ||
                                   overlay.Width is not null ||
                                   overlay.Height is not null ||
                                   Math.Abs(overlay.ZoomFactor - 1.0f) > 0.0001f ||
                                   !overlay.IsClickThrough ||
                                   !overlay.IsLocked;
            if (isCombined || hasUsageEvidence)
            {
                overlay.HasBeenOpened = true;
            }
        }
    }
}
