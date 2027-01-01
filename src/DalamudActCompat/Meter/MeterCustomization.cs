using System.Numerics;
using Newtonsoft.Json;

namespace DalamudActCompat.Meter;

public enum MeterPreset
{
    CurrentDefault,
    HorizontalTransparent,
    RoleSplit,
    Custom,
}

public enum MeterTemplate
{
    CurrentDefault,
    HorizontalTransparent,
    RoleSplit,
}

public enum MeterSlotMetric
{
    Rank,
    Job,
    PlayerName,
    Dps,
    Rdps,
    Hps,
    DamagePercent,
    TotalDamage,
    TotalHealing,
    HighestDamageAction,
    HighestDamage,
    Deaths,
    CriticalHitPercent,
    DirectHitPercent,
    CriticalDirectHitPercent,
    // Keep new values append-only so numeric metrics in older JSON retain their meaning.
    PlayerIdentity,
    Fflogs,
    EncDps,
    ExtDps,
    TeamDps,
}

public enum MeterWindowKind
{
    Classic,
    Horizontal,
    RoleSplit,
}

public enum MeterCollapseDirection
{
    // Zero preserves the existing top-anchored behavior in older configuration files.
    Upward,
    Downward,
}

public sealed class MeterWindowProfile
{
    public bool IsEnabled { get; set; }

    public bool IsLocked { get; set; }

    public bool ClickThroughWhenLocked { get; set; }

    public bool AutoHideOutOfCombat { get; set; }

    // Seconds the window stays up after combat before 脱战隐藏 hides it; 0 hides at once.
    public int AutoHideDelaySeconds { get; set; }

    public bool ShowHeader { get; set; } = true;

    public MeterCollapseDirection CollapseDirection { get; set; } = MeterCollapseDirection.Upward;

    public float FontScale { get; set; } = 1;

    public float BackgroundOpacity { get; set; } = 0.85f;

    // Missing in older backups. Migration captures the old bar strength once,
    // after legacy background migrations, so later background edits are independent.
    public float? DataBarOpacity { get; set; }

    public Vector3? BackgroundColor { get; set; }

    // The horizontal meter's cards. Null is DACT's own look, also for layouts saved before cards.
    public Vector3? CardColor { get; set; }

    public float? CardOpacity { get; set; }

    // The job bars on those cards; null is the strength they always had. DataBarOpacity cannot
    // serve here: the horizontal meter never read it, and migration left 0 in most saved
    // layouts, so reading it now would make the bars vanish on update.
    public float? CardBarOpacity { get; set; }

    // Null keeps the automatic colour (white, or dark on a bright opaque panel), which is
    // what every layout saved before this option shows.
    public Vector3? TextColor { get; set; }

    // Off unless the player turns it on: an edge around every label changes how a layout
    // looks, so existing meters must not gain one on update.
    public bool TextOutline { get; set; }

    // Null picks black or white for each text by its brightness, as the outline always did.
    // Kept while the outline is off, so turning it on again brings the picked colour back.
    public Vector3? TextOutlineColor { get; set; }

    // A multiple of the usual edge, which itself grows with the text scale.
    public float TextOutlineWidth { get; set; } = MeterBackground.DefaultOutlineWidth;

    public float ItemWidth { get; set; } = 210;

    // No longer read: the horizontal cards always share the window and wrap. Kept so that a
    // configuration shared with 1.0.2.8 or older does not lose the choice there.
    public bool FitItemsToWindow { get; set; }

    public MeterSortMode SortMode { get; set; } = MeterSortMode.Dps;

    public DpsMetric DpsSortMetric { get; set; } = DpsMetric.Dps;

    [JsonIgnore]
    public bool IsEditing { get; set; }

    // Replacing instead of merging is required so an intentionally empty layout stays empty.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<MeterSlotDefinition> Slots { get; set; } = [];

    internal bool Normalize(IReadOnlyList<MeterSlotDefinition> defaults)
    {
        var changed = false;
        if (!Enum.IsDefined(CollapseDirection))
        {
            CollapseDirection = MeterCollapseDirection.Upward;
            changed = true;
        }
        if (BackgroundColor is { } color && MeterBackground.Normalize(color) != color)
        {
            BackgroundColor = MeterBackground.Normalize(color);
            changed = true;
        }
        if (CardColor is { } cardColor && MeterBackground.Normalize(cardColor) != cardColor)
        {
            CardColor = MeterBackground.Normalize(cardColor);
            changed = true;
        }
        if (CardOpacity is { } cardOpacity)
        {
            var normalized = ClampFinite(cardOpacity, 0, 1, MeterBackground.DefaultCardOpacity);
            if (CardOpacity != normalized) { CardOpacity = normalized; changed = true; }
        }
        if (CardBarOpacity is { } cardBarOpacity)
        {
            var normalized = ClampFinite(cardBarOpacity, 0, 1, MeterBackground.DefaultCardBarOpacity);
            if (CardBarOpacity != normalized)
            {
                CardBarOpacity = normalized;
                changed = true;
            }
        }
        if (TextColor is { } textColor && MeterBackground.NormalizeText(textColor) != textColor)
        {
            TextColor = MeterBackground.NormalizeText(textColor);
            changed = true;
        }
        if (TextOutlineColor is { } outlineColor && MeterBackground.NormalizeOutline(outlineColor) != outlineColor)
        {
            TextOutlineColor = MeterBackground.NormalizeOutline(outlineColor);
            changed = true;
        }
        var normalizedOutlineWidth = MeterBackground.NormalizeOutlineWidth(TextOutlineWidth);
        if (TextOutlineWidth != normalizedOutlineWidth)
        {
            TextOutlineWidth = normalizedOutlineWidth;
            changed = true;
        }
        var normalizedFontScale = ClampFinite(FontScale, 0.65f, 2, 1);
        var normalizedBackgroundOpacity = ClampFinite(BackgroundOpacity, 0, 1, 0.85f);
        if (DataBarOpacity is { } opacity)
        {
            var normalized = ClampFinite(opacity, 0, 1, MeterBackground.DefaultDataBarOpacity);
            if (DataBarOpacity != normalized) { DataBarOpacity = normalized; changed = true; }
        }
        var normalizedItemWidth = ClampFinite(ItemWidth, 140, 420, 210);
        if (FontScale != normalizedFontScale ||
            BackgroundOpacity != normalizedBackgroundOpacity ||
            ItemWidth != normalizedItemWidth)
        {
            FontScale = normalizedFontScale;
            BackgroundOpacity = normalizedBackgroundOpacity;
            ItemWidth = normalizedItemWidth;
            changed = true;
        }
        var normalizedSortMode = MeterSortModeOptions.Normalize(SortMode);
        if (SortMode != normalizedSortMode)
        {
            SortMode = normalizedSortMode;
            changed = true;
        }
        var normalizedDpsSortMetric = MeterSlotPresentation.NormalizeDpsMetric(DpsSortMetric);
        if (DpsSortMetric != normalizedDpsSortMetric)
        {
            DpsSortMetric = normalizedDpsSortMetric;
            changed = true;
        }

        Slots ??= [];
        changed |= NormalizeSlots(Slots, defaults);

        return changed;
    }

    internal static bool NormalizeSlots(
        List<MeterSlotDefinition> slots,
        IReadOnlyList<MeterSlotDefinition> defaults)
    {
        var changed = false;
        if (slots.Count == 0)
        {
            slots.AddRange(defaults.Select(static slot => slot.Clone()));
            changed = true;
        }

        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMetrics = new HashSet<MeterSlotMetric>();
        var writeIndex = 0;
        for (var readIndex = 0; readIndex < slots.Count; readIndex++)
        {
            var slot = slots[readIndex];
            if (slot is null || !seenMetrics.Add(slot.Metric))
            {
                changed = true;
                continue;
            }

            changed |= slot.Normalize(usedIds);
            if (writeIndex != readIndex)
            {
                slots[writeIndex] = slot;
            }
            writeIndex++;
        }

        if (writeIndex < slots.Count)
        {
            slots.RemoveRange(writeIndex, slots.Count - writeIndex);
        }

        return changed;
    }

    private static float ClampFinite(float value, float minimum, float maximum, float fallback)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

public static class MeterSlotDefaults
{
    public static IReadOnlyList<MeterSlotMetric> EditableMetrics { get; } =
    [
        MeterSlotMetric.Rank,
        MeterSlotMetric.PlayerIdentity,
        MeterSlotMetric.Fflogs,
        MeterSlotMetric.Dps,
        MeterSlotMetric.TeamDps,
        MeterSlotMetric.Rdps,
        MeterSlotMetric.EncDps,
        MeterSlotMetric.ExtDps,
        MeterSlotMetric.Hps,
        MeterSlotMetric.DamagePercent,
        MeterSlotMetric.TotalDamage,
        MeterSlotMetric.TotalHealing,
        MeterSlotMetric.HighestDamageAction,
        MeterSlotMetric.HighestDamage,
        MeterSlotMetric.Deaths,
        MeterSlotMetric.CriticalHitPercent,
        MeterSlotMetric.DirectHitPercent,
        MeterSlotMetric.CriticalDirectHitPercent,
    ];

    public static List<MeterSlotDefinition> CreateClassic()
        =>
        [
            Create(MeterSlotMetric.Rank, visible: false),
            Create(MeterSlotMetric.PlayerIdentity),
            Create(MeterSlotMetric.Fflogs, visible: false),
            Create(MeterSlotMetric.Dps),
            Create(MeterSlotMetric.Rdps),
            Create(MeterSlotMetric.EncDps, visible: false),
            Create(MeterSlotMetric.ExtDps, visible: false),
            Create(MeterSlotMetric.Hps, visible: false),
            Create(MeterSlotMetric.DamagePercent, visible: false),
            Create(MeterSlotMetric.TotalDamage),
            Create(MeterSlotMetric.HighestDamageAction),
            Create(MeterSlotMetric.Deaths, visible: false),
            Create(MeterSlotMetric.CriticalHitPercent, visible: false),
            Create(MeterSlotMetric.DirectHitPercent, visible: false),
            Create(MeterSlotMetric.CriticalDirectHitPercent, visible: false),
            Create(MeterSlotMetric.TotalHealing, visible: false),
            Create(MeterSlotMetric.HighestDamage, visible: false),
        ];

    public static List<MeterSlotDefinition> CreateHorizontal()
        =>
        [
            Create(MeterSlotMetric.PlayerIdentity),
            Create(MeterSlotMetric.Dps),
            Create(MeterSlotMetric.Rdps),
            Create(MeterSlotMetric.EncDps, visible: false),
            Create(MeterSlotMetric.ExtDps, visible: false),
            Create(MeterSlotMetric.Hps, visible: false),
            Create(MeterSlotMetric.DamagePercent),
            Create(MeterSlotMetric.TotalDamage),
            Create(MeterSlotMetric.TotalHealing, visible: false),
            Create(MeterSlotMetric.HighestDamageAction),
        ];

    public static List<MeterSlotDefinition> CreateRoleSplit()
        =>
        [
            Create(MeterSlotMetric.PlayerIdentity),
            Create(MeterSlotMetric.Dps),
            Create(MeterSlotMetric.Rdps),
            Create(MeterSlotMetric.EncDps, visible: false),
            Create(MeterSlotMetric.ExtDps, visible: false),
            Create(MeterSlotMetric.Hps),
            Create(MeterSlotMetric.DamagePercent),
            Create(MeterSlotMetric.TotalDamage),
            Create(MeterSlotMetric.TotalHealing),
            Create(MeterSlotMetric.HighestDamageAction, visible: false),
        ];

    private static MeterSlotDefinition Create(MeterSlotMetric metric, bool visible = true)
        => new(metric, 0, 0, 4, 2, MeterSlotAlignment.Left)
        {
            Visible = visible,
        };
}

public enum MeterSlotAlignment
{
    Left,
    Center,
    Right,
}

public sealed class MeterCustomStyle
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "自定义横版";

    public MeterTemplate BaseTemplate { get; set; } = MeterTemplate.HorizontalTransparent;

    public float BackgroundOpacity { get; set; }

    public float CardOpacity { get; set; } = 0.36f;

    public float FontScale { get; set; } = 1;

    public float CardSpacing { get; set; } = 6;

    public float CardRounding { get; set; } = 3;

    public Vector4 TextColor { get; set; } = Vector4.One;

    // Json.NET otherwise appends saved slots to these constructor defaults on every load.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<MeterSlotDefinition> Slots { get; set; } = CreateHorizontalSlots();

    public MeterCustomStyle Clone(string name)
    {
        var clone = new MeterCustomStyle
        {
            Name = name,
            BaseTemplate = BaseTemplate,
            BackgroundOpacity = BackgroundOpacity,
            CardOpacity = CardOpacity,
            FontScale = FontScale,
            CardSpacing = CardSpacing,
            CardRounding = CardRounding,
            TextColor = TextColor,
            Slots = (Slots ?? []).Select(static slot => slot.Clone()).ToList(),
        };
        clone.Normalize();
        return clone;
    }

    internal bool Normalize()
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = "自定义横版";
            changed = true;
        }

        BackgroundOpacity = ClampFinite(BackgroundOpacity, 0, 1, 0);
        CardOpacity = ClampFinite(CardOpacity, 0, 1, 0.36f);
        FontScale = ClampFinite(FontScale, 0.65f, 2, 1);
        CardSpacing = ClampFinite(CardSpacing, 0, 24, 6);
        CardRounding = ClampFinite(CardRounding, 0, 18, 3);
        Slots ??= [];
        if (BaseTemplate == MeterTemplate.HorizontalTransparent && Slots.Count == 0)
        {
            Slots = CreateHorizontalSlots();
            changed = true;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in Slots)
        {
            changed |= slot.Normalize(ids);
        }

        return changed;
    }

    public static List<MeterSlotDefinition> CreateHorizontalSlots()
        =>
        [
            new(MeterSlotMetric.Rank, 0, 0, 2, 2, MeterSlotAlignment.Left),
            new(MeterSlotMetric.PlayerIdentity, 2, 0, 13, 4, MeterSlotAlignment.Left),
            new(MeterSlotMetric.Dps, 15, 0, 9, 2, MeterSlotAlignment.Right),
            new(MeterSlotMetric.DamagePercent, 5, 2, 5, 2, MeterSlotAlignment.Left),
            new(MeterSlotMetric.TotalDamage, 10, 2, 7, 2, MeterSlotAlignment.Right),
            new(MeterSlotMetric.HighestDamage, 17, 2, 7, 2, MeterSlotAlignment.Right),
            new(MeterSlotMetric.HighestDamageAction, 5, 4, 19, 2, MeterSlotAlignment.Left),
        ];

    private static float ClampFinite(float value, float minimum, float maximum, float fallback)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

public sealed class MeterSlotDefinition
{
    public MeterSlotDefinition()
    {
    }

    public MeterSlotDefinition(
        MeterSlotMetric metric,
        int column,
        int row,
        int columnSpan,
        int rowSpan,
        MeterSlotAlignment alignment)
    {
        Metric = metric;
        Column = column;
        Row = row;
        ColumnSpan = columnSpan;
        RowSpan = rowSpan;
        Alignment = alignment;
    }

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public MeterSlotMetric Metric { get; set; }

    public int Column { get; set; }

    public int Row { get; set; }

    public int ColumnSpan { get; set; } = 4;

    public int RowSpan { get; set; } = 2;

    public MeterSlotAlignment Alignment { get; set; }

    public bool Visible { get; set; } = true;

    // Keep old layouts compact by default; each slot owns its format so D/T,
    // healing and other templates can be customized independently.
    public bool UseCompactHighestDamage { get; set; } = true;

    public MeterSlotDefinition Clone()
        => new(Metric, Column, Row, ColumnSpan, RowSpan, Alignment)
        {
            Visible = Visible,
            UseCompactHighestDamage = UseCompactHighestDamage,
        };

    internal bool Normalize(HashSet<string> usedIds)
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(Id) || !usedIds.Add(Id))
        {
            Id = Guid.NewGuid().ToString("N");
            usedIds.Add(Id);
            changed = true;
        }

        var normalizedColumn = Math.Clamp(Column, 0, 23);
        var normalizedRow = Math.Clamp(Row, 0, 5);
        var normalizedColumnSpan = Math.Clamp(ColumnSpan, 1, 24 - normalizedColumn);
        var normalizedRowSpan = Math.Clamp(RowSpan, 1, 6 - normalizedRow);
        changed |= normalizedColumn != Column ||
                   normalizedRow != Row ||
                   normalizedColumnSpan != ColumnSpan ||
                   normalizedRowSpan != RowSpan;
        Column = normalizedColumn;
        Row = normalizedRow;
        ColumnSpan = normalizedColumnSpan;
        RowSpan = normalizedRowSpan;
        return changed;
    }
}

internal static class JobRoleClassifier
{
    private static readonly HashSet<string> Healers = new(StringComparer.OrdinalIgnoreCase)
    {
        "CNJ", "WHM", "SCH", "AST", "SGE",
    };

    public static bool IsHealer(string job)
        => Healers.Contains(JobDisplayFormatter.NormalizeJobCode(job));
}
