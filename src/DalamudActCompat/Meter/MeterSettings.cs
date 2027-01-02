namespace DalamudActCompat.Meter;

using System.Numerics;
using Newtonsoft.Json;

public enum MeterSortMode
{
    Dps,
    Hps,
    // Retained so existing JSON values remain readable; normalized to DPS at runtime.
    Damage,
    // Retained so existing JSON values remain readable; normalized to DPS at runtime.
    Deaths,
}

public static class MeterSortModeOptions
{
    public static IReadOnlyList<MeterSortMode> Supported { get; } =
        [MeterSortMode.Dps, MeterSortMode.Hps];

    public static MeterSortMode Normalize(MeterSortMode mode)
        => mode == MeterSortMode.Hps ? MeterSortMode.Hps : MeterSortMode.Dps;
}

public enum DpsMetric
{
    Dps,
    EncDps,
    ExtDps,
    Rdps,
}

public enum PlayerIdentityMode
{
    Original,
    Job,
    Anonymous,
    // Saved as a number, so new modes go last; the settings list has its own order.
    OriginalWithoutWorld,
}

public enum JobDisplayStyle
{
    Abbreviation,
    ChineseAbbreviation,
    MinimalIcon,
    ClassicIcon,
    FlatIcon,
}

public enum MeterDisplayScope
{
    // Zero keeps existing configurations' per-template audience choices.
    MeterSettings = 0,
    ParserScope = 1,
}

public sealed class MeterSettings
{
    private static readonly Vector4 LegacyLocalPlayerColor =
        new(0.25f, 0.42f, 0.55f, 0.45f);

    public static readonly Vector4 DefaultLocalPlayerColor =
        new(0x8B / 255f, 0x57 / 255f, 0x33 / 255f, 0x73 / 255f);

    public bool IsVisible { get; set; } = true;

    public MeterWindowProfile ClassicWindow { get; set; } = new()
    {
        IsEnabled = true,
        BackgroundOpacity = 0.85f,
        ItemWidth = 150,
        Slots = MeterSlotDefaults.CreateClassic(),
    };

    public MeterWindowProfile HorizontalWindow { get; set; } = new()
    {
        BackgroundOpacity = 0,
        Slots = MeterSlotDefaults.CreateHorizontal(),
        ItemWidth = 220,
    };

    public MeterWindowProfile RoleSplitWindow { get; set; } = new()
    {
        BackgroundOpacity = 0.85f,
        Slots = MeterSlotDefaults.CreateRoleSplit(),
        ItemWidth = 250,
    };

    // RoleSplitWindow remains the single template controller for backward-compatible
    // activation. Each physical pane owns a full profile so editing H cannot alter D/T.
    public MeterWindowProfile RoleSplitDamageWindow { get; set; } = CreateRoleSplitPaneProfile();

    public MeterWindowProfile RoleSplitHealerWindow { get; set; } = CreateRoleSplitPaneProfile();

    // Keep the v15 JSON fields as live aliases so downgrades retain both slot lists.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<MeterSlotDefinition> RoleSplitDamageSlots
    {
        get => RoleSplitDamageWindow.Slots;
        set
        {
            RoleSplitDamageWindow ??= CreateRoleSplitPaneProfile();
            RoleSplitDamageWindow.Slots = value ?? [];
        }
    }

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<MeterSlotDefinition> RoleSplitHealerSlots
    {
        get => RoleSplitHealerWindow.Slots;
        set
        {
            RoleSplitHealerWindow ??= CreateRoleSplitPaneProfile();
            RoleSplitHealerWindow.Slots = value ?? [];
        }
    }

    public bool IsLocked { get; set; }

    public bool ClickThroughWhenLocked { get; set; }

    public bool AutoHideOutOfCombat { get; set; }

    // Seconds the meter stays up after combat before 脱战隐藏 hides it; 0 hides at once.
    public int AutoHideDelaySeconds { get; set; }

    public MeterPreset Preset { get; set; } = MeterPreset.CurrentDefault;

    public string SelectedCustomStyleId { get; set; } = string.Empty;

    public List<MeterCustomStyle> CustomStyles { get; set; } = [];

    public float BackgroundOpacity { get; set; } = 0.85f;

    public float FontScale { get; set; } = 1.0f;

    public int RefreshIntervalMs { get; set; } = 750;

    public DpsMetric DpsMetric { get; set; } = DpsMetric.Rdps;

    public MeterSortMode SortMode { get; set; } = MeterSortMode.Dps;

    public PlayerIdentityMode PlayerIdentityMode { get; set; } = PlayerIdentityMode.Original;

    public string LocalPlayerAlias { get; set; } = "自己";

    public bool ShowHeader { get; set; } = true;

    public bool CompactMode { get; set; }

    public bool ClassicAllianceView { get; set; }

    public MeterDisplayScope DisplayScope { get; set; }

    [JsonIgnore]
    internal bool FollowsParserScope => DisplayScope == MeterDisplayScope.ParserScope;

    public MeterCollapse CollapsedInParserScope { get; set; } = new();

    [JsonIgnore]
    internal bool EffectiveClassicCompact => IsCollapsed(MeterPane.Classic);

    /// <summary>Whether a pane is collapsed under the display scope in use.</summary>
    internal bool IsCollapsed(MeterPane pane) => (FollowsParserScope, pane) switch
    {
        (false, MeterPane.Classic) => CompactMode,
        (false, MeterPane.RoleSplitDamage) => RoleSplitDamageCompact,
        (false, MeterPane.RoleSplitHealer) => RoleSplitHealerCompact,
        (true, MeterPane.Classic) => CollapsedInParserScope.Classic,
        (true, MeterPane.RoleSplitDamage) => CollapsedInParserScope.RoleSplitDamage,
        (true, MeterPane.RoleSplitHealer) => CollapsedInParserScope.RoleSplitHealer,
        _ => throw new ArgumentOutOfRangeException(nameof(pane)),
    };

    internal void SetCollapsed(MeterPane pane, bool collapsed)
    {
        switch (FollowsParserScope, pane)
        {
            case (false, MeterPane.Classic): CompactMode = collapsed; break;
            case (false, MeterPane.RoleSplitDamage): RoleSplitDamageCompact = collapsed; break;
            case (false, MeterPane.RoleSplitHealer): RoleSplitHealerCompact = collapsed; break;
            case (true, MeterPane.Classic): CollapsedInParserScope.Classic = collapsed; break;
            case (true, MeterPane.RoleSplitDamage): CollapsedInParserScope.RoleSplitDamage = collapsed; break;
            case (true, MeterPane.RoleSplitHealer): CollapsedInParserScope.RoleSplitHealer = collapsed; break;
            default: throw new ArgumentOutOfRangeException(nameof(pane));
        }
    }

    public int HorizontalPartyGroup { get; set; }

    public bool RoleSplitDamageCompact { get; set; }

    public bool RoleSplitHealerCompact { get; set; }

    public float ExpandedWindowWidth { get; set; } = 500;

    public float ExpandedWindowHeight { get; set; } = 420;

    public bool ShowJob { get; set; } = true;

    public bool ShowRank { get; set; } = true;

    public bool ShowPlayerName { get; set; } = true;

    public JobDisplayStyle JobDisplayStyle { get; set; } = JobDisplayStyle.Abbreviation;

    public bool ShowFflogs { get; set; } = true;

    public bool ShowDps { get; set; } = true;

    public bool ShowRdps { get; set; }

    public bool ShowEncDps { get; set; }

    public bool ShowExtDps { get; set; }

    public bool ShowDamagePercent { get; set; } = true;

    public bool ShowTotalDamage { get; set; } = true;

    public bool ShowTotalHealing { get; set; }

    public bool ShowHighestDamage { get; set; } = true;

    public bool ShowDeaths { get; set; } = true;

    public bool ShowCriticalHitRate { get; set; } = true;

    public bool ShowDirectHitRate { get; set; }

    public bool ShowCriticalDirectHitRate { get; set; } = true;

    // Retained for old configuration JSON. The one-line meter now exposes explicit columns.
    public bool ShowDamage { get; set; } = true;

    public bool ShowHps { get; set; }

    // Retained for old configuration JSON. The one-line meter now exposes explicit columns.
    public bool ShowHealing { get; set; } = true;

    public bool AutoReturnToLiveOnCombat { get; set; } = true;

    public MeterPhaseMode PhaseMode { get; set; } = MeterPhaseMode.Off;

    public string ExportCustomTemplate { get; set; } = EncounterTextExporter.DefaultCustomTemplate;

    public string ExportCustomRowTemplate { get; set; } = EncounterTextExporter.DefaultCustomRowTemplate;

    public Vector4 LocalPlayerColor { get; set; } = DefaultLocalPlayerColor;

    internal bool MigrateLegacyLocalPlayerColor()
    {
        if (Vector4.DistanceSquared(LocalPlayerColor, LegacyLocalPlayerColor) > 0.000001f)
        {
            return false;
        }

        LocalPlayerColor = DefaultLocalPlayerColor;
        return true;
    }

    internal bool NormalizeCustomization()
    {
        var changed = false;
        CollapsedInParserScope ??= new();
        if (!Enum.IsDefined(DisplayScope))
        {
            DisplayScope = MeterDisplayScope.MeterSettings;
            changed = true;
        }
        if (!Enum.IsDefined(PhaseMode))
        {
            PhaseMode = MeterPhaseMode.Off;
            changed = true;
        }
        ClassicWindow ??= new MeterWindowProfile
        {
            IsEnabled = true,
            BackgroundOpacity = 0.85f,
            ItemWidth = 150,
            Slots = MeterSlotDefaults.CreateClassic(),
        };
        HorizontalWindow ??= new MeterWindowProfile
        {
            BackgroundOpacity = 0,
            Slots = MeterSlotDefaults.CreateHorizontal(),
            ItemWidth = 220,
        };
        RoleSplitWindow ??= new MeterWindowProfile
        {
            BackgroundOpacity = 0.85f,
            Slots = MeterSlotDefaults.CreateRoleSplit(),
            ItemWidth = 250,
        };
        RoleSplitDamageWindow ??= CreateRoleSplitPaneProfile();
        RoleSplitHealerWindow ??= CreateRoleSplitPaneProfile();
        changed |= ClassicWindow.Normalize(MeterSlotDefaults.CreateClassic());
        changed |= HorizontalWindow.Normalize(MeterSlotDefaults.CreateHorizontal());
        changed |= RoleSplitWindow.Normalize(MeterSlotDefaults.CreateRoleSplit());
        changed |= RoleSplitDamageWindow.Normalize(MeterSlotDefaults.CreateRoleSplit());
        changed |= RoleSplitHealerWindow.Normalize(MeterSlotDefaults.CreateRoleSplit());
        changed |= NormalizeActiveWindow();
        CustomStyles ??= [];
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var style in CustomStyles)
        {
            changed |= style.Normalize();
            if (!usedIds.Add(style.Id))
            {
                style.Id = Guid.NewGuid().ToString("N");
                usedIds.Add(style.Id);
                changed = true;
            }
        }
        if (ClassicWindow.Slots.All(static slot => slot.Metric != MeterSlotMetric.Fflogs))
        {
            ClassicWindow.Slots.Add(new MeterSlotDefinition(
                MeterSlotMetric.Fflogs,
                0,
                0,
                4,
                2,
                MeterSlotAlignment.Left)
            {
                Visible = ShowFflogs,
            });
            changed = true;
        }
        var normalizedPartyGroup = Math.Clamp(HorizontalPartyGroup, 0, 3);
        if (HorizontalPartyGroup != normalizedPartyGroup)
        {
            HorizontalPartyGroup = normalizedPartyGroup;
            changed = true;
        }

        if (Preset == MeterPreset.Custom &&
            !CustomStyles.Any(style => string.Equals(
                style.Id,
                SelectedCustomStyleId,
                StringComparison.OrdinalIgnoreCase)))
        {
            Preset = MeterPreset.CurrentDefault;
            SelectedCustomStyleId = string.Empty;
            changed = true;
        }

        return changed;
    }

    [JsonIgnore]
    public MeterWindowKind ActiveWindowKind
        => HorizontalWindow.IsEnabled
            ? MeterWindowKind.Horizontal
            : RoleSplitWindow.IsEnabled
                ? MeterWindowKind.RoleSplit
                : MeterWindowKind.Classic;

    [JsonIgnore]
    public MeterWindowProfile ActiveWindowProfile
        => ActiveWindowKind switch
        {
            MeterWindowKind.Horizontal => HorizontalWindow,
            MeterWindowKind.RoleSplit => RoleSplitDamageWindow,
            _ => ClassicWindow,
        };

    public void ActivateWindow(MeterWindowKind kind)
    {
        ClassicWindow.IsEnabled = kind == MeterWindowKind.Classic;
        HorizontalWindow.IsEnabled = kind == MeterWindowKind.Horizontal;
        RoleSplitWindow.IsEnabled = kind == MeterWindowKind.RoleSplit;
        RoleSplitDamageWindow.IsEnabled = RoleSplitWindow.IsEnabled;
        RoleSplitHealerWindow.IsEnabled = RoleSplitWindow.IsEnabled;
        // The legacy meter service reads this shared value. Synchronizing it only when
        // a template becomes active preserves each template's independent ranking mode.
        SortMode = kind switch
        {
            MeterWindowKind.Horizontal => HorizontalWindow.SortMode,
            MeterWindowKind.RoleSplit => RoleSplitDamageWindow.SortMode,
            _ => ClassicWindow.SortMode,
        };
    }

    internal bool MigrateIndependentDataBarOpacity()
    {
        var changed = false;
        foreach (var profile in new[] { ClassicWindow, HorizontalWindow, RoleSplitWindow, RoleSplitDamageWindow, RoleSplitHealerWindow })
        {
            if (profile.DataBarOpacity is not null) continue;
            profile.DataBarOpacity = MeterBackground.LegacyDataBarOpacity * MeterWindow.NormalizeBackgroundOpacity(profile.BackgroundOpacity);
            changed = true;
        }
        return changed;
    }

    internal bool MigratePlayerIdentitySlots()
    {
        var changed = MergePlayerIdentity(ClassicWindow.Slots);
        if (Math.Abs(ClassicWindow.ItemWidth - 210) < 0.001f)
        {
            // v12 never exposed classic item width; adopt the compact tile default.
            ClassicWindow.ItemWidth = 150;
            changed = true;
        }
        changed |= MergePlayerIdentity(HorizontalWindow.Slots);
        changed |= MergePlayerIdentity(RoleSplitWindow.Slots);
        changed |= MergePlayerIdentity(RoleSplitDamageWindow.Slots);
        changed |= MergePlayerIdentity(RoleSplitHealerWindow.Slots);
        foreach (var style in CustomStyles)
        {
            changed |= MergePlayerIdentity(style.Slots);
        }
        var identityVisible = ClassicWindow.Slots.Any(static slot =>
            slot.Visible && slot.Metric == MeterSlotMetric.PlayerIdentity);
        if (ShowJob != identityVisible || ShowPlayerName != identityVisible)
        {
            ShowJob = identityVisible;
            ShowPlayerName = identityVisible;
            changed = true;
        }
        changed |= NormalizeActiveWindow();
        return changed;
    }

    internal bool MigrateMeterFeedbackLayout()
    {
        // v13 exposed one legacy opacity only on the classic editor. Copying it to
        // both opaque templates preserves the exact look while making their controls independent.
        ClassicWindow.BackgroundOpacity = BackgroundOpacity;
        RoleSplitWindow.BackgroundOpacity = BackgroundOpacity;
        EnsureIndependentRateSlots(ClassicWindow);
        EnsureIndependentRateSlots(HorizontalWindow);
        EnsureIndependentRateSlots(RoleSplitWindow);
        return true;

        static void EnsureIndependentRateSlots(MeterWindowProfile profile)
        {
            foreach (var metric in new[] { MeterSlotMetric.EncDps, MeterSlotMetric.ExtDps })
            {
                if (profile.Slots.All(slot => slot.Metric != metric))
                {
                    profile.Slots.Add(new MeterSlotDefinition(
                        metric,
                        0,
                        0,
                        4,
                        2,
                        MeterSlotAlignment.Right)
                    {
                        Visible = false,
                    });
                }
            }
        }
    }

    internal bool MigrateIndependentRoleSplitSlots()
    {
        // v14 stored one mutable list for both panes. Clone twice so upgrades preserve
        // every user-selected metric and order without leaving shared object identities.
        RoleSplitDamageSlots = RoleSplitWindow.Slots
            .Select(static slot => slot.Clone())
            .ToList();
        RoleSplitHealerSlots = RoleSplitWindow.Slots
            .Select(static slot => slot.Clone())
            .ToList();
        return true;
    }

    internal bool MigrateIndependentRoleSplitWindows()
    {
        // v15 split only the slot lists. Copy the shared appearance once so every
        // existing visual choice survives while future edits remain pane-local.
        CopyRoleSplitAppearance(RoleSplitWindow, RoleSplitDamageWindow);
        CopyRoleSplitAppearance(RoleSplitWindow, RoleSplitHealerWindow);
        return true;
    }

    internal void SynchronizeLegacyRoleSplitWindow()
    {
        // Older builds understand only RoleSplitWindow. Mirror D/T as the safest
        // downgrade fallback without coupling the live D/T and H profiles again.
        var enabled = RoleSplitWindow.IsEnabled;
        CopyRoleSplitAppearance(RoleSplitDamageWindow, RoleSplitWindow);
        RoleSplitWindow.IsEnabled = enabled;
        RoleSplitWindow.Slots = RoleSplitDamageWindow.Slots
            .Select(static slot => slot.Clone())
            .ToList();
    }

    internal bool MigrateIndependentWindows()
    {
        ClassicWindow.IsEnabled = Preset == MeterPreset.CurrentDefault;
        HorizontalWindow.IsEnabled = Preset is MeterPreset.HorizontalTransparent or MeterPreset.Custom;
        RoleSplitWindow.IsEnabled = Preset == MeterPreset.RoleSplit;

        if (Preset == MeterPreset.Custom && GetSelectedCustomStyle() is { } customStyle)
        {
            // Preserve the user's chosen metrics, but intentionally discard coordinates:
            // the new editor auto-arranges stable slots and cannot create overlaps.
            HorizontalWindow.Slots = customStyle.Slots
                .Select(static slot => slot.Clone())
                .ToList();
        }

        MigrateProfile(ClassicWindow);
        MigrateProfile(HorizontalWindow);
        MigrateProfile(RoleSplitWindow);
        if (ShowDps && DpsMetric == DpsMetric.Rdps)
        {
            // The former single DPS column displayed the configured rate. Preserve
            // that visible value while allowing DPS and rDPS to coexist from now on.
            ShowDps = false;
            ShowRdps = true;
            foreach (var slot in ClassicWindow.Slots)
            {
                if (slot.Metric == MeterSlotMetric.Dps)
                {
                    slot.Visible = false;
                }
                else if (slot.Metric == MeterSlotMetric.Rdps)
                {
                    slot.Visible = true;
                }
            }
        }
        return true;

        void MigrateProfile(MeterWindowProfile profile)
        {
            // The old single window owned these settings. Copying them to every new
            // window avoids an unexpected unlock or auto-hide change after migration.
            profile.IsLocked = IsLocked;
            profile.ClickThroughWhenLocked = ClickThroughWhenLocked;
            profile.AutoHideOutOfCombat = AutoHideOutOfCombat;
            profile.AutoHideDelaySeconds = AutoHideDelaySeconds;
            profile.ShowHeader = ShowHeader;
            profile.FontScale = FontScale;
            profile.SortMode = MeterSortModeOptions.Normalize(SortMode);
        }
    }

    public MeterCustomStyle? GetSelectedCustomStyle()
        => Preset == MeterPreset.Custom
            ? CustomStyles.FirstOrDefault(style => string.Equals(
                style.Id,
                SelectedCustomStyleId,
                StringComparison.OrdinalIgnoreCase))
            : null;

    private bool NormalizeActiveWindow()
    {
        var changed = false;
        if (RoleSplitDamageWindow.IsEnabled != RoleSplitWindow.IsEnabled ||
            RoleSplitHealerWindow.IsEnabled != RoleSplitWindow.IsEnabled)
        {
            // The two panes are one template even though their visual profiles differ.
            RoleSplitDamageWindow.IsEnabled = RoleSplitWindow.IsEnabled;
            RoleSplitHealerWindow.IsEnabled = RoleSplitWindow.IsEnabled;
            changed = true;
        }

        var enabledCount = Convert.ToInt32(ClassicWindow.IsEnabled) +
                           Convert.ToInt32(HorizontalWindow.IsEnabled) +
                           Convert.ToInt32(RoleSplitWindow.IsEnabled);
        if (enabledCount == 1)
        {
            return changed;
        }

        var selected = ClassicWindow.IsEnabled
            ? MeterWindowKind.Classic
            : HorizontalWindow.IsEnabled
                ? MeterWindowKind.Horizontal
                : RoleSplitWindow.IsEnabled
                    ? MeterWindowKind.RoleSplit
                    : MeterWindowKind.Classic;
        ActivateWindow(selected);
        return true;
    }

    private static MeterWindowProfile CreateRoleSplitPaneProfile()
        => new()
        {
            BackgroundOpacity = 0.85f,
            Slots = MeterSlotDefaults.CreateRoleSplit(),
            ItemWidth = 250,
        };

    private static void CopyRoleSplitAppearance(
        MeterWindowProfile source,
        MeterWindowProfile destination)
    {
        destination.IsEnabled = source.IsEnabled;
        destination.IsLocked = source.IsLocked;
        destination.ClickThroughWhenLocked = source.ClickThroughWhenLocked;
        destination.AutoHideOutOfCombat = source.AutoHideOutOfCombat;
        destination.AutoHideDelaySeconds = source.AutoHideDelaySeconds;
        destination.ShowHeader = source.ShowHeader;
        destination.CollapseDirection = source.CollapseDirection;
        destination.FontScale = source.FontScale;
        destination.BackgroundOpacity = source.BackgroundOpacity;
        destination.DataBarOpacity = source.DataBarOpacity;
        destination.BackgroundColor = source.BackgroundColor;
        destination.TextColor = source.TextColor;
        destination.TextOutline = source.TextOutline;
        destination.TextOutlineColor = source.TextOutlineColor;
        destination.TextOutlineWidth = source.TextOutlineWidth;
        destination.ItemWidth = source.ItemWidth;
        destination.SortMode = source.SortMode;
        destination.DpsSortMetric = source.DpsSortMetric;
    }

    private static bool MergePlayerIdentity(List<MeterSlotDefinition> slots)
    {
        var identitySlots = slots.Where(static slot =>
            slot.Metric is MeterSlotMetric.PlayerIdentity or
                MeterSlotMetric.Job or
                MeterSlotMetric.PlayerName).ToArray();
        if (identitySlots.Length == 0)
        {
            return false;
        }

        var target = identitySlots[0];
        var changed = target.Metric != MeterSlotMetric.PlayerIdentity || identitySlots.Length > 1;
        target.Metric = MeterSlotMetric.PlayerIdentity;
        target.Visible = identitySlots.Any(static slot => slot.Visible);
        foreach (var duplicate in identitySlots.Skip(1))
        {
            slots.Remove(duplicate);
        }
        return changed;
    }
}
