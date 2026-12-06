using System.Diagnostics;
using System.Text.Json;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Extracts live Cactbot Raidboss alerts and timeline timer-bar state from a headless
/// Cactbot Raidboss WebView2 instance so Dalamud can render them natively in ImGui at 144Hz.
/// </summary>
public static class CactbotNativeBridge
{
    public const string MessagePrefix = "dalamud-act-compat:cactbot-native:";

    public const string BridgeScript =
        """
        (() => {
          const install = () => {
            if (window.__dalamudActCompatCactbotNativeBridgeInstalled)
              return;
            window.__dalamudActCompatCactbotNativeBridgeInstalled = true;

            const prefix = 'dalamud-act-compat:cactbot-native:';
            let lastPayload = '';
            let scheduled = false;
            let nextBarUid = 1;
            const barUids = new WeakMap();
            const getBarUid = (el) => {
              let uid = barUids.get(el);
              if (!uid) {
                uid = nextBarUid++;
                barUids.set(el, uid);
              }
              return uid;
            };

            const collectTexts = (selector) => {
              const holder = document.querySelector(selector);
              if (!holder) return [];
              const results = [];
              for (const child of holder.children) {
                const style = getComputedStyle(child);
                if (style.display === 'none' || style.visibility === 'hidden' || Number(style.opacity) <= 0.01)
                  continue;
                const text = (child.textContent || '').trim();
                if (text) results.push(text);
              }
              if (results.length === 0 && holder.children.length === 0) {
                const direct = (holder.textContent || '').trim();
                if (direct) results.push(direct);
              }
              return results;
            };

            const readNum = (el, prop, attr) => {
              const direct = Number(el[prop]);
              if (Number.isFinite(direct)) return direct;
              const fromAttr = Number(el.getAttribute(attr));
              return Number.isFinite(fromAttr) ? fromAttr : 0;
            };

            const collectTimelines = () => {
              const root = document.getElementById('timeline');
              if (!root) return [];
              const entries = [];
              const bars = root.querySelectorAll('timer-bar');
              let domIndex = 0;
              for (const bar of bars) {
                const idx = domIndex++;
                const style = getComputedStyle(bar);
                if (style.display === 'none' || style.visibility === 'hidden')
                  continue;
                const leftText = (bar.lefttext || bar.getAttribute('lefttext') || '').trim();
                const centerText = (bar.centertext || bar.getAttribute('centertext') || '').trim();
                const rightText = (bar.righttext || bar.getAttribute('righttext') || '').trim();
                const duration = readNum(bar, 'duration', 'duration');
                const value = readNum(bar, 'value', 'value');
                const elapsed = readNum(bar, 'elapsed', 'elapsed');
                const fg = (bar.fg || bar.getAttribute('fg') || '').trim();
                const bg = (bar.bg || bar.getAttribute('bg') || '').trim();
                const styleFill = (bar.stylefill || bar.getAttribute('stylefill') || 'empty').trim();
                const toward = (bar.toward || bar.getAttribute('toward') || 'right').trim();
                const fgNorm = fg.replace(/\s+/g, '').toLowerCase();
                const isSoon = bar.classList.contains('soon') ||
                  (bar.parentElement && bar.parentElement.classList.contains('soon')) ||
                  fgNorm === 'rgb(255,136,136)' ||
                  fgNorm === '#f88' ||
                  fgNorm === '#ff8888';
                const isRemoving = bar.classList.contains('animate-timer-bar-removed') ||
                  Boolean(bar.parentElement && bar.parentElement.classList.contains('animate-timer-bar-removed'));
                if (!leftText && !centerText && !rightText)
                  continue;
                const rawOrder = bar.parentElement && bar.parentElement.style && bar.parentElement.style.order
                  ? Number(bar.parentElement.style.order)
                  : Number(bar.style && bar.style.order);
                const sortOrder = Number.isFinite(rawOrder) ? rawOrder : 0;
                entries.push({
                  sortOrder,
                  domIndex: idx,
                  item: {
                    key: (bar.id || `tb_${getBarUid(bar)}`),
                    leftText,
                    centerText,
                    rightText,
                    duration,
                    remaining: value,
                    elapsed,
                    isSoon: Boolean(isSoon),
                    isRemoving: Boolean(isRemoving),
                    styleFill,
                    toward,
                    fg,
                    bg,
                  },
                });
              }
              entries.sort((a, b) => (a.sortOrder - b.sortOrder) || (a.domIndex - b.domIndex));
              return entries.map((e) => e.item);
            };

            const readMaxTimelineRows = () => {
              const root = document.getElementById('timeline');
              if (!root) return 6;
              const match = /repeat\(\s*(\d+)/i.exec(root.style.gridTemplateRows || '');
              if (match) {
                const parsed = Number(match[1]);
                if (Number.isFinite(parsed) && parsed >= 1 && parsed <= 20)
                  return parsed;
              }
              return 6;
            };

            const publish = (force) => {
              scheduled = false;
              const container = document.getElementById('container');
              const timelineEl = document.getElementById('timeline');
              const alertsDisabled = Boolean(container && container.classList.contains('hide-alerts'));
              const timelineDisabled = Boolean(container && container.classList.contains('hide-timeline'));
              const isTimelineReversed = Boolean(timelineEl && timelineEl.classList.contains('reversed'));
              const maxTimelineRows = readMaxTimelineRows();
              const payload = JSON.stringify({
                alertsDisabled,
                timelineDisabled,
                isTimelineReversed,
                maxTimelineRows,
                alarms: alertsDisabled ? [] : collectTexts('#popup-text-alarm .holder'),
                alerts: alertsDisabled ? [] : collectTexts('#popup-text-alert .holder'),
                infos: alertsDisabled ? [] : collectTexts('#popup-text-info .holder'),
                timelines: timelineDisabled ? [] : collectTimelines(),
              });
              if (!force && payload === lastPayload)
                return;
              lastPayload = payload;
              try {
                window.chrome?.webview?.postMessage(prefix + payload);
              } catch (_) {
              }
            };

            const schedule = () => {
              if (scheduled) return;
              scheduled = true;
              queueMicrotask(() => publish(false));
            };

            const rootTarget = document.body || document.documentElement;
            if (rootTarget) {
              new MutationObserver(schedule).observe(rootTarget, {
                childList: true,
                subtree: true,
                attributes: true,
                characterData: true,
                attributeFilter: ['class', 'style', 'lefttext', 'centertext', 'righttext', 'duration', 'value', 'elapsed', 'fg', 'bg', 'stylefill', 'toward'],
              });
            }

            // Periodic sync keeps remaining seconds tightly calibrated with Cactbot's internal timer
            // and also catches any alert/timeline mutations without requiring constant frame capture.
            setInterval(() => {
              const timeline = document.getElementById('timeline');
              const hasBars = Boolean(timeline && timeline.querySelector('timer-bar'));
              publish(hasBars);
            }, 250);

            publish(true);
          };

          if (document.readyState === 'loading')
            document.addEventListener('DOMContentLoaded', install, { once: true });
          else
            install();
        })();
        """;

    public static NativeCactbotSnapshot ParseSnapshot(string json, long timestamp, long version)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return NativeCactbotSnapshot.Empty;
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var alertsDisabled = root.TryGetProperty("alertsDisabled", out var ad) && ad.GetBoolean();
        var timelineDisabled = root.TryGetProperty("timelineDisabled", out var td) && td.GetBoolean();
        var isTimelineReversed = root.TryGetProperty("isTimelineReversed", out var rev) && rev.GetBoolean();
        var maxTimelineRows = root.TryGetProperty("maxTimelineRows", out var maxRowsEl) && maxRowsEl.TryGetInt32(out var parsedMaxRows)
            ? Math.Clamp(parsedMaxRows, 1, 20)
            : 6;

        var alarms = ReadAlerts(root, "alarms", NativeCactbotAlertLevel.Alarm, timestamp);
        var alerts = ReadAlerts(root, "alerts", NativeCactbotAlertLevel.Alert, timestamp);
        var infos = ReadAlerts(root, "infos", NativeCactbotAlertLevel.Info, timestamp);
        var timelines = ReadTimelines(root, "timelines", timestamp);

        return new NativeCactbotSnapshot(
            alertsDisabled,
            timelineDisabled,
            alarms,
            alerts,
            infos,
            timelines,
            timestamp,
            version,
            isTimelineReversed,
            maxTimelineRows);
    }

    public static double ComputeInterpolatedRemainingSeconds(NativeCactbotTimelineItem item, long nowTimestamp)
    {
        if (item.SyncedTimestamp <= 0 || nowTimestamp <= item.SyncedTimestamp)
        {
            return Math.Max(0, item.RemainingSeconds);
        }

        var deltaSeconds = (double)(nowTimestamp - item.SyncedTimestamp) / Stopwatch.Frequency;
        return Math.Max(0, item.RemainingSeconds - deltaSeconds);
    }

    public static float ComputeProgressFraction(NativeCactbotTimelineItem item, double remainingSeconds)
    {
        if (item.DurationSeconds <= 0.001)
        {
            return 0f;
        }

        var remainingFraction = (float)Math.Clamp(remainingSeconds / item.DurationSeconds, 0.0, 1.0);
        return string.Equals(item.StyleFill, "fill", StringComparison.OrdinalIgnoreCase)
            ? 1f - remainingFraction
            : remainingFraction;
    }

    /// <summary>
    /// Expands Cactbot TimerBar dynamic text tokens ("remain", "elapsed", "duration", "percent")
    /// identically to cactbot's TimerBar.draw(), returning literal text unchanged.
    /// </summary>
    public static string FormatTimerText(
        string? template,
        double remainingSeconds,
        double durationSeconds,
        float progressFraction)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        var trimmed = template.Trim();
        if (string.Equals(trimmed, "remain", StringComparison.OrdinalIgnoreCase))
        {
            return remainingSeconds > 0.05
                ? remainingSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                : "0.0";
        }

        if (string.Equals(trimmed, "elapsed", StringComparison.OrdinalIgnoreCase))
        {
            var elapsed = Math.Max(0, durationSeconds - remainingSeconds);
            return elapsed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        if (string.Equals(trimmed, "duration", StringComparison.OrdinalIgnoreCase))
        {
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{Math.Max(0, remainingSeconds):0.0} / {Math.Max(0, durationSeconds):0.#}");
        }

        if (string.Equals(trimmed, "percent", StringComparison.OrdinalIgnoreCase))
        {
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{Math.Clamp(progressFraction * 100f, 0f, 100f):0.0}%");
        }

        return trimmed;
    }

    private static IReadOnlyList<NativeCactbotAlertItem> ReadAlerts(
        JsonElement root,
        string propertyName,
        NativeCactbotAlertLevel level,
        long timestamp)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<NativeCactbotAlertItem>();
        foreach (var entry in array.EnumerateArray())
        {
            var value = entry.GetString()?.Trim();
            if (!string.IsNullOrEmpty(value))
            {
                list.Add(new NativeCactbotAlertItem(level, value, timestamp));
            }
        }

        return list;
    }

    private static IReadOnlyList<NativeCactbotTimelineItem> ReadTimelines(
        JsonElement root,
        string propertyName,
        long timestamp)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<NativeCactbotTimelineItem>();
        foreach (var entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var key = ReadString(entry, "key");
            var leftText = ReadString(entry, "leftText");
            var centerText = ReadString(entry, "centerText");
            var rightText = ReadString(entry, "rightText");
            var duration = ReadDouble(entry, "duration");
            var remaining = ReadDouble(entry, "remaining");
            var elapsed = ReadDouble(entry, "elapsed");
            var isSoon = entry.TryGetProperty("isSoon", out var soon) && soon.GetBoolean();
            var isRemoving = entry.TryGetProperty("isRemoving", out var rem) && rem.GetBoolean();
            var styleFill = ReadString(entry, "styleFill");
            var toward = ReadString(entry, "toward");
            var fg = ReadString(entry, "fg");
            var bg = ReadString(entry, "bg");

            if (remaining <= 0 && duration > 0 && elapsed > 0 && elapsed < duration)
            {
                remaining = duration - elapsed;
            }

            list.Add(new NativeCactbotTimelineItem(
                key,
                leftText,
                centerText,
                rightText,
                Math.Max(0, duration),
                Math.Max(0, remaining),
                Math.Max(0, elapsed),
                isSoon,
                isRemoving,
                string.IsNullOrEmpty(styleFill) ? "empty" : styleFill,
                fg,
                bg,
                timestamp,
                string.IsNullOrEmpty(toward) ? "right" : toward));
        }

        return list;
    }

    private static string ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    private static double ReadDouble(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number
           && prop.TryGetDouble(out var value) && double.IsFinite(value)
            ? value
            : 0;
}
