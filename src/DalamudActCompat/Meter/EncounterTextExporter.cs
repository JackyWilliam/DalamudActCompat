using System.Globalization;
using System.Text;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Encounters;
using DalamudActCompat.UI;

namespace DalamudActCompat.Meter;

public enum EncounterExportPreset
{
    PartySummary = 0,
    PartyMultiline = 1,
    SelfOnly = 2,
    HealerSummary = 3,
    Custom = 4,
}

public enum GameChatChannel
{
    Echo = 0,
    Party = 1,
    Alliance = 2,
    FreeCompany = 3,
    Cwls1 = 4,
}

public static class EncounterTextExporter
{
    public const string DefaultCustomTemplate =
        "[{title} ({duration}) {teamMetric}: {teamRate}] {rows}";

    public const string DefaultCustomRowTemplate =
        "{rank}. {job} {name} {rate} ({pct})";

    // FFXIV chat box limit is 500 UTF-8 bytes; stay well below to account for channel prefix & safety margin.
    public const int DefaultChatMaxUtf8Bytes = 420;
    public const int MaximumChatLinesPerExport = 4;

    public static string ChannelPrefix(GameChatChannel channel) => channel switch
    {
        GameChatChannel.Party => "/p",
        GameChatChannel.Alliance => "/a",
        GameChatChannel.FreeCompany => "/fc",
        GameChatChannel.Cwls1 => "/cwls1",
        _ => "/e",
    };

    public static bool IsAllowedChatCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            return false;
        }

        // Echo only: it is visible to the player alone. Posting party members' numbers to
        // party, alliance or FC chat is what Square Enix acts against, so DACT never sends it;
        // players who want to share can copy the text and decide themselves.
        return command.StartsWith("/e ", StringComparison.OrdinalIgnoreCase);
    }

    public static string Format(
        Encounter encounter,
        MeterSettings settings,
        UiText text,
        Func<uint?, string, string>? localizeZoneName = null,
        EncounterExportPreset preset = EncounterExportPreset.PartySummary,
        string? customTemplate = null,
        string? customRowTemplate = null,
        int maxPlayers = 8)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(text);

        var target = ResolveLeafEncounter(encounter);
        var useHealing = preset == EncounterExportPreset.HealerSummary ||
                         (preset != EncounterExportPreset.SelfOnly &&
                          MeterSortModeOptions.Normalize(settings.SortMode) == MeterSortMode.Hps);
        var sortMode = useHealing ? MeterSortMode.Hps : MeterSortMode.Dps;
        var durationSeconds = useHealing
            ? Math.Max(1.0, target.Duration.TotalSeconds)
            : Math.Max(1.0, target.EffectiveDuration.TotalSeconds);
        var ordered = EncounterWindow.OrderCombatantsForDisplay(target, durationSeconds, sortMode, settings.DpsMetric);
        if (preset == EncounterExportPreset.HealerSummary)
        {
            var healers = ordered.Where(static c => JobRoleClassifier.IsHealer(c.Job) || c.TotalHealing > 0).ToArray();
            if (healers.Length > 0)
            {
                ordered = healers;
            }
        }

        // Pasted into a chat there is no button beside it that says these are one phase's numbers.
        var phase = target.ShownPhase > 0 ? $"P{target.ShownPhase} · " : string.Empty;
        var title = phase + SanitizeInline(ResolveTitle(target, localizeZoneName, text));
        var zone = SanitizeInline(localizeZoneName?.Invoke(target.TerritoryId, target.ZoneName) ?? target.ZoneName);
        var duration = FormatDuration(useHealing ? target.Duration : target.EffectiveDuration);
        var metricLabel = useHealing ? "HPS" : FormatDpsMetricLabel(settings.DpsMetric);
        var teamRate = useHealing
            ? target.TotalHealing / durationSeconds
            : target.TotalDamage / durationSeconds;
        var totalAmount = Math.Max(1L, useHealing ? target.TotalHealing : target.TotalDamage);

        if (preset == EncounterExportPreset.SelfOnly)
        {
            var self = ordered.FirstOrDefault(static c => c.IsLocalPlayer) ?? ordered.FirstOrDefault();
            if (self is null)
            {
                return $"[{title} ({duration})] {text.Get("暂无玩家数据", "No player data")}";
            }

            var selfHps = MeterSortModeOptions.Normalize(settings.SortMode) == MeterSortMode.Hps;
            var selfSeconds = selfHps ? Math.Max(1.0, target.Duration.TotalSeconds) : Math.Max(1.0, target.EffectiveDuration.TotalSeconds);
            var selfRate = EncounterWindow.ResolveRate(self, selfSeconds, settings.SortMode, settings.DpsMetric);
            var selfTotal = Math.Max(1L, selfHps ? target.TotalHealing : target.TotalDamage);
            var selfShare = (selfHps ? self.TotalHealing : self.TotalDamage) * 100.0 / selfTotal;
            var selfName = FormatPlayerLabel(self, target.Combatants, settings, text);
            var selfMetric = selfHps ? "HPS" : FormatDpsMetricLabel(settings.DpsMetric);
            var sb = new StringBuilder();
            sb.Append('[').Append(title).Append(" (").Append(duration).Append(")] ")
              .Append(selfName).Append(": ")
              .Append(selfMetric).Append(' ').Append(FormatRate(selfRate))
              .Append(" (").Append(selfShare.ToString("0.0", CultureInfo.InvariantCulture)).Append("%)");
            if (selfHps && self.TotalHealing > 0)
            {
                sb.Append(" · ").Append(text.Get("过量", "OH")).Append(' ')
                  .Append(self.OverhealPercent.ToString("0.0", CultureInfo.InvariantCulture)).Append('%');
            }
            else if (self.DamageHits > 0)
            {
                var crit = Math.Clamp(self.CriticalHits, 0, self.DamageHits) * 100.0 / self.DamageHits;
                var dh = Math.Clamp(self.DirectHits, 0, self.DamageHits) * 100.0 / self.DamageHits;
                sb.Append(" · ").Append(text.Get("暴击", "Crit")).Append(' ').Append(crit.ToString("0.0", CultureInfo.InvariantCulture)).Append('%')
                  .Append(" · ").Append(text.Get("直击", "DH")).Append(' ').Append(dh.ToString("0.0", CultureInfo.InvariantCulture)).Append('%');
            }

            sb.Append(" · ").Append(text.Get("死亡", "KO")).Append(' ').Append(self.Deaths);
            return sb.ToString();
        }

        var limited = maxPlayers > 0 ? ordered.Take(maxPlayers).ToArray() : ordered.ToArray();

        if (preset == EncounterExportPreset.Custom)
        {
            var outer = string.IsNullOrWhiteSpace(customTemplate) ? DefaultCustomTemplate : customTemplate;
            var rowTpl = string.IsNullOrWhiteSpace(customRowTemplate) ? DefaultCustomRowTemplate : customRowTemplate;
            var renderedRows = new List<string>(limited.Length);
            var rank = 0;
            foreach (var c in limited)
            {
                var isLb = MeterService.IsLimitBreak(c);
                var rankLabel = isLb ? "LB" : (++rank).ToString(CultureInfo.InvariantCulture);
                var rate = EncounterWindow.ResolveRate(c, durationSeconds, sortMode, settings.DpsMetric);
                var share = (useHealing ? c.TotalHealing : c.TotalDamage) * 100.0 / totalAmount;
                renderedRows.Add(RenderRowTemplate(rowTpl, target, c, rankLabel, rate, share, durationSeconds, settings, text));
            }

            return outer
                .Replace("{title}", title, StringComparison.OrdinalIgnoreCase)
                .Replace("{zone}", zone, StringComparison.OrdinalIgnoreCase)
                .Replace("{duration}", duration, StringComparison.OrdinalIgnoreCase)
                .Replace("{teamMetric}", $"Team {metricLabel}", StringComparison.OrdinalIgnoreCase)
                .Replace("{teamRate}", FormatCompact(teamRate), StringComparison.OrdinalIgnoreCase)
                .Replace("{teamDps}", FormatCompact(target.TotalDamage / Math.Max(1.0, target.EffectiveDuration.TotalSeconds)), StringComparison.OrdinalIgnoreCase)
                .Replace("{teamHps}", FormatCompact(target.TotalHealing / Math.Max(1.0, target.Duration.TotalSeconds)), StringComparison.OrdinalIgnoreCase)
                .Replace("{totalDamage}", FormatCompact(target.TotalDamage), StringComparison.OrdinalIgnoreCase)
                .Replace("{totalHealing}", FormatCompact(target.TotalHealing), StringComparison.OrdinalIgnoreCase)
                .Replace("{deaths}", target.TotalDeaths.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                .Replace("{rows}", string.Join(" | ", renderedRows), StringComparison.OrdinalIgnoreCase);
        }

        if (preset == EncounterExportPreset.PartyMultiline)
        {
            var sb = new StringBuilder();
            sb.Append('[').Append(title).Append(" (").Append(duration).Append(") ")
              .Append(text.Get("总", "Team ")).Append(metricLabel).Append(": ").Append(FormatCompact(teamRate))
              .Append(" · ").Append(text.Get("死亡", "KO")).Append(": ").Append(target.TotalDeaths).AppendLine("]");
            var rank = 0;
            foreach (var c in limited)
            {
                var isLb = MeterService.IsLimitBreak(c);
                var rankLabel = isLb ? "LB" : (++rank).ToString(CultureInfo.InvariantCulture);
                var rate = EncounterWindow.ResolveRate(c, durationSeconds, sortMode, settings.DpsMetric);
                var share = (useHealing ? c.TotalHealing : c.TotalDamage) * 100.0 / totalAmount;
                var name = FormatPlayerLabel(c, target.Combatants, settings, text);
                sb.Append(rankLabel).Append(". ").Append(name)
                  .Append("  ").Append(FormatRate(rate))
                  .Append(" (").Append(share.ToString("0.0", CultureInfo.InvariantCulture)).Append("%)");
                if (useHealing)
                {
                    if (c.TotalHealing > 0)
                    {
                        sb.Append("  ").Append(text.Get("过量", "OH")).Append(' ')
                          .Append(c.OverhealPercent.ToString("0.0", CultureInfo.InvariantCulture)).Append('%');
                    }
                }
                else if (c.DamageHits > 0)
                {
                    var crit = Math.Clamp(c.CriticalHits, 0, c.DamageHits) * 100.0 / c.DamageHits;
                    var dh = Math.Clamp(c.DirectHits, 0, c.DamageHits) * 100.0 / c.DamageHits;
                    var cdh = Math.Clamp(c.CriticalDirectHits, 0, c.DamageHits) * 100.0 / c.DamageHits;
                    sb.Append("  C/D/CD ")
                      .Append(crit.ToString("0", CultureInfo.InvariantCulture)).Append('/')
                      .Append(dh.ToString("0", CultureInfo.InvariantCulture)).Append('/')
                      .Append(cdh.ToString("0", CultureInfo.InvariantCulture)).Append('%');
                }
                if (c.Deaths > 0)
                {
                    sb.Append("  ").Append(text.Get("死", "KO")).Append(c.Deaths);
                }
                sb.AppendLine();
            }

            return sb.ToString().TrimEnd();
        }

        // PartySummary or HealerSummary: compact single-line format ideal for quick paste & chat.
        var segments = new List<string>(limited.Length);
        var summaryRank = 0;
        foreach (var c in limited)
        {
            var isLb = MeterService.IsLimitBreak(c);
            var rankLabel = isLb ? "LB" : (++summaryRank).ToString(CultureInfo.InvariantCulture);
            var rate = EncounterWindow.ResolveRate(c, durationSeconds, sortMode, settings.DpsMetric);
            var share = (useHealing ? c.TotalHealing : c.TotalDamage) * 100.0 / totalAmount;
            var name = FormatPlayerLabel(c, target.Combatants, settings, text);
            var part = $"{rankLabel}. {name} {FormatCompact(rate)} ({share:0.0}%)";
            if (preset == EncounterExportPreset.HealerSummary && c.TotalHealing > 0)
            {
                part += $" {text.Get("过量", "OH")}{c.OverhealPercent:0}%";
            }
            else if (c.Deaths > 0)
            {
                part += $" {text.Get("死", "KO")}{c.Deaths}";
            }

            segments.Add(part);
        }

        var header = $"[{title} ({duration}) {metricLabel}: {FormatCompact(teamRate)}]";
        return segments.Count == 0 ? header : $"{header} {string.Join(" | ", segments)}";
    }

    public static IReadOnlyList<string> BuildChatCommands(
        Encounter encounter,
        MeterSettings settings,
        UiText text,
        GameChatChannel channel,
        Func<uint?, string, string>? localizeZoneName = null,
        EncounterExportPreset preset = EncounterExportPreset.PartySummary,
        string? customTemplate = null,
        string? customRowTemplate = null,
        int maxPlayers = 8,
        int maxUtf8Bytes = DefaultChatMaxUtf8Bytes)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(text);

        var prefix = ChannelPrefix(channel) + " ";
        var safeBudget = Math.Clamp(maxUtf8Bytes, 120, 460);
        var payloadBudget = safeBudget - Encoding.UTF8.GetByteCount(prefix);

        // For chat sending, multiline uses compact per-player chunks so it fits neatly in 1-3 chat messages.
        var chatPreset = preset == EncounterExportPreset.PartyMultiline ? EncounterExportPreset.PartySummary : preset;
        var formatted = Format(encounter, settings, text, localizeZoneName, chatPreset, customTemplate, customRowTemplate, maxPlayers);
        var sanitized = SanitizeInline(formatted);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return [];
        }

        if (Encoding.UTF8.GetByteCount(sanitized) <= payloadBudget)
        {
            return [prefix + sanitized];
        }

        // Split cleanly on " | " boundaries first so we never cut a player entry in half.
        var tokens = sanitized.Split(" | ", StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>(MaximumChatLinesPerExport);
        var current = new StringBuilder();

        void Flush()
        {
            if (current.Length == 0) return;
            if (lines.Count < MaximumChatLinesPerExport)
            {
                lines.Add(prefix + current);
            }
            current.Clear();
        }

        foreach (var rawToken in tokens)
        {
            var token = TruncateUtf8(rawToken, payloadBudget);
            if (current.Length == 0)
            {
                current.Append(token);
                continue;
            }

            var candidate = current + " | " + token;
            if (Encoding.UTF8.GetByteCount(candidate) <= payloadBudget)
            {
                current.Append(" | ").Append(token);
            }
            else
            {
                Flush();
                if (lines.Count >= MaximumChatLinesPerExport)
                {
                    break;
                }
                current.Append(token);
            }
        }

        Flush();
        return lines;
    }

    private static string RenderRowTemplate(
        string rowTemplate,
        Encounter encounter,
        Combatant combatant,
        string rankLabel,
        double rate,
        double share,
        double durationSeconds,
        MeterSettings settings,
        UiText text)
    {
        var isLb = MeterService.IsLimitBreak(combatant);
        var job = isLb ? "LB" : JobDisplayFormatter.FormatText(combatant.Job, settings.JobDisplayStyle);
        var name = isLb
            ? MeterWindow.LimitBreakDisplayName
            : SanitizeInline(PlayerIdentityFormatter.Format(combatant, encounter.Combatants, settings, text));
        var damageSeconds = Math.Max(1.0, encounter.EffectiveDuration.TotalSeconds);
        var dps = combatant.Dps > 0 ? combatant.Dps : combatant.TotalDamage / damageSeconds;
        var rdps = combatant.Rdps > 0 ? combatant.Rdps : dps;
        var hps = combatant.TotalHealing / Math.Max(1.0, encounter.Duration.TotalSeconds);
        var crit = combatant.DamageHits > 0 ? Math.Clamp(combatant.CriticalHits, 0, combatant.DamageHits) * 100.0 / combatant.DamageHits : 0;
        var dh = combatant.DamageHits > 0 ? Math.Clamp(combatant.DirectHits, 0, combatant.DamageHits) * 100.0 / combatant.DamageHits : 0;
        var cdh = combatant.DamageHits > 0 ? Math.Clamp(combatant.CriticalDirectHits, 0, combatant.DamageHits) * 100.0 / combatant.DamageHits : 0;

        return rowTemplate
            .Replace("{rank}", rankLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{job}", job, StringComparison.OrdinalIgnoreCase)
            .Replace("{name}", name, StringComparison.OrdinalIgnoreCase)
            .Replace("{rate}", FormatCompact(rate), StringComparison.OrdinalIgnoreCase)
            .Replace("{dps}", FormatCompact(dps), StringComparison.OrdinalIgnoreCase)
            .Replace("{rdps}", FormatCompact(rdps), StringComparison.OrdinalIgnoreCase)
            .Replace("{hps}", FormatCompact(hps), StringComparison.OrdinalIgnoreCase)
            .Replace("{pct}", $"{share:0.0}%", StringComparison.OrdinalIgnoreCase)
            .Replace("{damage}", FormatCompact(combatant.TotalDamage), StringComparison.OrdinalIgnoreCase)
            .Replace("{healing}", FormatCompact(combatant.TotalHealing), StringComparison.OrdinalIgnoreCase)
            .Replace("{crit}", $"{crit:0.0}%", StringComparison.OrdinalIgnoreCase)
            .Replace("{dh}", $"{dh:0.0}%", StringComparison.OrdinalIgnoreCase)
            .Replace("{cdh}", $"{cdh:0.0}%", StringComparison.OrdinalIgnoreCase)
            .Replace("{overheal}", $"{combatant.OverhealPercent:0.0}%", StringComparison.OrdinalIgnoreCase)
            .Replace("{ko}", combatant.Deaths.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatPlayerLabel(
        Combatant combatant,
        IReadOnlyList<Combatant> allCombatants,
        MeterSettings settings,
        UiText text)
    {
        if (MeterService.IsLimitBreak(combatant))
        {
            return "LB";
        }

        var job = JobDisplayFormatter.FormatText(combatant.Job, settings.JobDisplayStyle);
        var displayName = SanitizeInline(PlayerIdentityFormatter.Format(combatant, allCombatants, settings, text));
        if (settings.PlayerIdentityMode == PlayerIdentityMode.Job || string.IsNullOrWhiteSpace(job))
        {
            return displayName;
        }

        return $"{job} {displayName}";
    }

    private static Encounter ResolveLeafEncounter(Encounter encounter)
        => encounter.SegmentRecords.Count > 0 ? encounter.SegmentRecords[^1] : encounter;

    private static string ResolveTitle(
        Encounter encounter,
        Func<uint?, string, string>? localizeZoneName,
        UiText text)
    {
        if (string.IsNullOrWhiteSpace(encounter.EnemyName) ||
            string.Equals(encounter.EnemyName, "Encounter", StringComparison.OrdinalIgnoreCase))
        {
            var zone = localizeZoneName?.Invoke(encounter.TerritoryId, encounter.ZoneName) ?? encounter.ZoneName;
            return string.IsNullOrWhiteSpace(zone) ? text.Get("当前战斗", "Encounter") : zone;
        }

        if (string.Equals(encounter.EnemyName, encounter.ZoneName, StringComparison.OrdinalIgnoreCase))
        {
            return localizeZoneName?.Invoke(encounter.TerritoryId, encounter.EnemyName) ?? encounter.EnemyName;
        }

        return encounter.EnemyName;
    }

    private static string FormatDpsMetricLabel(DpsMetric metric) => metric switch
    {
        DpsMetric.Rdps => "rDPS",
        DpsMetric.EncDps => "eDPS",
        DpsMetric.ExtDps => "ExtDPS",
        _ => "DPS",
    };

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
        return $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";
    }

    private static string FormatCompact(double value) => value switch
    {
        >= 1_000_000 => $"{value / 1_000_000:0.00}M",
        >= 10_000 => $"{value / 1_000:0.0}k",
        _ => value.ToString("N0", CultureInfo.InvariantCulture),
    };

    private static string FormatRate(double value)
        => value.ToString("N0", CultureInfo.InvariantCulture);

    internal static string SanitizeInline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        var lastSpace = false;
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
            {
                if (!lastSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
                continue;
            }

            sb.Append(ch);
            lastSpace = false;
        }

        return sb.ToString().Trim();
    }

    private static string TruncateUtf8(string value, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= maxBytes)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        var bytes = 0;
        var ellipsisBytes = Encoding.UTF8.GetByteCount("…");
        var budget = Math.Max(0, maxBytes - ellipsisBytes);
        foreach (var rune in value.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (bytes + runeBytes > budget)
            {
                break;
            }

            sb.Append(rune);
            bytes += runeBytes;
        }

        sb.Append('…');
        return sb.ToString();
    }
}
