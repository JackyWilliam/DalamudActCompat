using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.UI;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.Overlay;

/// <summary>
/// Faithful 144Hz native ImGui renderer matching original Cactbot Raidboss (raidboss.css):
/// crisp 1px black-bordered #88f/#f88 timer bars on #000 tracks, floating #f30/#fb0/#2b2
/// outlined callout text with classic zoom-in-out emphasis, and smooth timer-bar-removed transitions.
/// </summary>
internal sealed class NativeCactbotOverlayRenderer
{
    private const float EditHeaderHeight = 26f;
    private const float BarEnterDuration = 0.16f;
    private const float BarExitDuration = 0.42f;
    private const float AlertZoomDuration = 0.30f;
    private const float AlertFadeInDuration = 0.08f;
    private const float AlertExitDuration = 0.16f;
    private const int MaximumVisibleTimelines = 10;

    // Classic Cactbot Raidboss palette with subtle translucency and tuned text contrast.
    private static readonly Vector4 TrackBackground = new(0.000f, 0.000f, 0.000f, 0.64f);  // translucent #000
    private static readonly Vector4 TrackBorder = new(0.000f, 0.000f, 0.000f, 0.78f);      // crisp 1px dark rim
    private static readonly Vector4 BarFillNormal = new(0.420f, 0.440f, 0.940f, 0.80f);    // translucent classic #88f tuned for white text contrast
    private static readonly Vector4 BarFillSoon = new(0.880f, 0.360f, 0.360f, 0.84f);      // translucent classic #f88 tuned for white text contrast

    private static readonly Vector4 BarTextColor = new(1.000f, 1.000f, 1.000f, 1.00f);     // #fff
    private static readonly Vector4 TextOutlineColor = new(0.000f, 0.000f, 0.000f, 0.94f); // crisp 1px cardinal outline
    private static readonly Vector4 TextCornerColor = new(0.000f, 0.000f, 0.000f, 0.58f);  // crisp 1px diagonal fill

    private static readonly Vector4 AlarmTextColor = new(1.000f, 0.200f, 0.000f, 1.00f);   // #f30
    private static readonly Vector4 AlertTextColor = new(1.000f, 0.733f, 0.000f, 1.00f);   // #fb0
    private static readonly Vector4 InfoTextColor = new(0.133f, 0.733f, 0.133f, 1.00f);    // #2b2

    private readonly UiText text;
    private readonly Action saveConfiguration;
    private readonly Dictionary<string, AnimatedTimelineSlot> timelineAnimations =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimatedAlertSlot> alertAnimations =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<HtmlOverlayWindowSettings> dirtyBounds = [];

    public NativeCactbotOverlayRenderer(UiText text, Action saveConfiguration)
    {
        this.text = text;
        this.saveConfiguration = saveConfiguration;
    }

    public void Draw(IOffscreenOverlayHost host, HtmlOverlayWindowSettings settings)
    {
        var now = ImGui.GetTime();
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0.001f, 0.1f);

        var isEditing = settings.IsEditing;
        var isLocked = settings.IsLocked && !isEditing;
        var isInteractiveLayout = isEditing || !isLocked;
        var isClickThrough = settings.IsClickThrough && !isEditing;
        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X <= 1f || viewport.Size.Y <= 1f)
        {
            return;
        }

        var bodyFontPx = MathF.Max(1f, ImGui.GetFontSize());
        var uiScale = MathF.Max(
            MathF.Max(0.85f, bodyFontPx / 17f),
            (float)OffscreenHtmlOverlayHost.ResolveProcessDpiScale());
        var scale = uiScale * Math.Clamp(settings.ZoomFactor, 0.65f, 2.0f);

        var maxWinWidth = Math.Max(80, (int)MathF.Floor(viewport.Size.X));
        var maxWinHeight = Math.Max(60, (int)MathF.Floor(viewport.Size.Y));
        var minWinWidth = Math.Min(100, maxWinWidth);
        var minWinHeight = Math.Min(80, maxWinHeight);
        var defaultWidth = (int)MathF.Round(Math.Max(820, host.DefaultSize.Width) * uiScale);
        var defaultHeight = (int)MathF.Round(Math.Max(340, host.DefaultSize.Height) * uiScale);
        var width = Math.Clamp(settings.Width ?? defaultWidth, minWinWidth, maxWinWidth);
        var height = Math.Clamp(settings.Height ?? defaultHeight, minWinHeight, maxWinHeight);
        var maxPosX = viewport.Pos.X + MathF.Max(0f, viewport.Size.X - 80f);
        var maxPosY = viewport.Pos.Y + MathF.Max(0f, viewport.Size.Y - 60f);
        var posX = settings.Left.HasValue
            ? Math.Clamp((float)settings.Left.Value, viewport.Pos.X, maxPosX)
            : viewport.Pos.X + ((viewport.Size.X - width) * 0.5f);
        var posY = settings.Top.HasValue
            ? Math.Clamp((float)settings.Top.Value, viewport.Pos.Y, maxPosY)
            : viewport.Pos.Y + (viewport.Size.Y * 0.14f);

        var flags = ImGuiWindowFlags.NoTitleBar |
                    ImGuiWindowFlags.NoCollapse |
                    ImGuiWindowFlags.NoScrollbar |
                    ImGuiWindowFlags.NoScrollWithMouse |
                    ImGuiWindowFlags.NoSavedSettings |
                    ImGuiWindowFlags.NoFocusOnAppearing |
                    ImGuiWindowFlags.NoNav;

        if (!isInteractiveLayout)
        {
            flags |= ImGuiWindowFlags.NoBackground;
        }

        if (isLocked)
        {
            flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        }

        if (isClickThrough)
        {
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBringToFrontOnFocus;
        }
        else if (!isInteractiveLayout)
        {
            // The timeline and alerts are only read. Locked in place, nothing here answers a click,
            // so the mouse stays with the game (反馈 037c7f73, 2026-12-30).
            flags |= ImGuiWindowFlags.NoMouseInputs;
        }

        ImGui.SetNextWindowPos(new Vector2(posX, posY), isInteractiveLayout ? ImGuiCond.Appearing : ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, height), isInteractiveLayout ? ImGuiCond.Appearing : ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(
            new Vector2(minWinWidth, minWinHeight),
            new Vector2(maxWinWidth, maxWinHeight));

        if (isInteractiveLayout)
        {
            // Classic Cactbot .resize-handle tint: rgba(0, 0, 150, 0.2)
            ImGui.SetNextWindowBgAlpha(0.20f);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.00f, 0.00f, 0.59f, 0.22f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.533f, 0.533f, 1.00f, 0.72f));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(4f * uiScale, 4f * uiScale));
        }
        else
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        }

        var overlayKey = host.OverlayTitle;
        var windowId = $"##DactNativeCactbot_{overlayKey}";
        var opened = ImGui.Begin(windowId, flags);
        try
        {
            if (!opened)
            {
                return;
            }

            var windowOrigin = ImGui.GetCursorScreenPos();
            var windowAvail = ImGui.GetContentRegionAvail();
            var headerOffsetY = 0f;

            if (isInteractiveLayout)
            {
                var currentPos = ImGui.GetWindowPos();
                var currentSize = ImGui.GetWindowSize();
                var nextLeft = (int)MathF.Round(currentPos.X);
                var nextTop = (int)MathF.Round(currentPos.Y);
                var nextWidth = Math.Max(minWinWidth, (int)MathF.Round(currentSize.X));
                var nextHeight = Math.Max(minWinHeight, (int)MathF.Round(currentSize.Y));
                if (settings.Left != nextLeft ||
                    settings.Top != nextTop ||
                    settings.Width != nextWidth ||
                    settings.Height != nextHeight)
                {
                    settings.Left = nextLeft;
                    settings.Top = nextTop;
                    settings.Width = nextWidth;
                    settings.Height = nextHeight;
                    dirtyBounds.Add(settings);
                }

                if (dirtyBounds.Contains(settings) && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    dirtyBounds.Remove(settings);
                    saveConfiguration();
                }

                headerOffsetY = DrawEditBar(host, settings, overlayKey, windowOrigin, windowAvail.X, uiScale);
            }
            else if (dirtyBounds.Remove(settings))
            {
                saveConfiguration();
            }

            var contentOrigin = new Vector2(windowOrigin.X, windowOrigin.Y + headerOffsetY);
            var contentSize = new Vector2(
                MathF.Max(0f, windowAvail.X),
                MathF.Max(0f, windowAvail.Y - headerOffsetY));
            if (contentSize.X < 64f || contentSize.Y < 48f)
            {
                return;
            }

            var draw = ImGui.GetWindowDrawList();
            var snapshot = host.LatestCactbotSnapshot;
            var hasLiveData = snapshot.Alarms.Count > 0 ||
                              snapshot.Alerts.Count > 0 ||
                              snapshot.Infos.Count > 0 ||
                              snapshot.Timelines.Count > 0;

            var showTimeline = !snapshot.TimelineDisabled;
            var showAlerts = !snapshot.AlertsDisabled;

            if (!isInteractiveLayout)
            {
                PruneOverlayAnimations("__preview__");
            }

            if (hasLiveData)
            {
                DrawLiveContent(draw, overlayKey, snapshot, contentOrigin, contentSize, showTimeline, showAlerts, scale, bodyFontPx, now, dt);
            }
            else if (isInteractiveLayout)
            {
                DrawEditPreview(draw, contentOrigin, contentSize, showTimeline, showAlerts, scale, bodyFontPx, now, dt);
            }
            else if (HasActiveExitAnimations(overlayKey))
            {
                if (!showTimeline && !showAlerts)
                {
                    PruneOverlayAnimations(overlayKey);
                }
                else
                {
                    DrawLiveContent(draw, overlayKey, snapshot, contentOrigin, contentSize, showTimeline, showAlerts, scale, bodyFontPx, now, dt);
                }
            }
        }
        finally
        {
            ImGui.End();
            if (isInteractiveLayout)
            {
                ImGui.PopStyleColor(2);
            }

            ImGui.PopStyleVar(3);
        }
    }

    private float DrawEditBar(
        IOffscreenOverlayHost host,
        HtmlOverlayWindowSettings settings,
        string overlayKey,
        Vector2 min,
        float availWidth,
        float uiScale)
    {
        var barHeight = MathF.Round(EditHeaderHeight * uiScale);
        var draw = ImGui.GetWindowDrawList();
        var clampedWidth = MathF.Max(1f, availWidth);
        var max = new Vector2(min.X + clampedWidth, min.Y + barHeight);
        draw.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.06f, 0.09f, 0.88f)));
        draw.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.533f, 0.533f, 1.00f, 0.55f)), 0f, ImDrawFlags.None, 1f);

        var btnHeight = MathF.Round(21f * uiScale);
        var btnY = min.Y + (barHeight - btnHeight) * 0.5f;
        var spacing = 4f * uiScale;

        var zoomLabel = $"{Math.Round(settings.ZoomFactor * 100):0}%";
        var lockLabel = settings.IsEditing
            ? text.Get("完成", "Done")
            : (settings.IsLocked ? text.Get("解锁", "Unlock") : text.Get("锁定", "Lock"));
        var clickLabel = settings.IsClickThrough
            ? text.Get("穿透:开", "Pass:On")
            : text.Get("穿透:关", "Pass:Off");

        var smallBtnW = MathF.Round(22f * uiScale);
        var zoomW = ImGui.CalcTextSize(zoomLabel).X + 12f * uiScale;
        var lockW = ImGui.CalcTextSize(lockLabel).X + 14f * uiScale;
        var clickW = ImGui.CalcTextSize(clickLabel).X + 14f * uiScale;
        var totalButtonsW = smallBtnW + zoomW + smallBtnW + lockW + clickW + (spacing * 5f);

        var rightX = max.X - totalButtonsW - 8f * uiScale;
        var showAllButtons = rightX > min.X + 80f * uiScale;
        var showLockOnly = !showAllButtons && clampedWidth >= lockW + 16f;
        var lockOnlyX = max.X - lockW - 8f;
        var titleMaxX = showAllButtons
            ? rightX - 6f * uiScale
            : (showLockOnly ? lockOnlyX - 6f : max.X - 10f);
        if (titleMaxX > min.X + 18f)
        {
            draw.PushClipRect(min + new Vector2(8f, 0f), new Vector2(titleMaxX, max.Y), true);
            try
            {
                draw.AddText(
                    new Vector2(min.X + 10f, min.Y + (barHeight - ImGui.GetTextLineHeight()) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.97f, 1.00f, 1f)),
                    $"{host.OverlayTitle}  [Cactbot Native]");
            }
            finally
            {
                draw.PopClipRect();
            }
        }

        if (showAllButtons)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, btnHeight * 0.5f);
            try
            {
                ImGui.SetCursorScreenPos(new Vector2(rightX, btnY));
                if (ImGui.Button($"-##cactbot_zm_{overlayKey}", new Vector2(smallBtnW, btnHeight)))
                {
                    settings.ZoomFactor = MathF.Round(Math.Clamp(settings.ZoomFactor - 0.1f, 0.5f, 2.0f), 2);
                    host.ApplySettings();
                    saveConfiguration();
                }

                ImGui.SameLine(0, spacing);
                if (ImGui.Button($"{zoomLabel}##cactbot_zr_{overlayKey}", new Vector2(zoomW, btnHeight)))
                {
                    settings.ZoomFactor = 1.0f;
                    host.ApplySettings();
                    saveConfiguration();
                }

                ImGui.SameLine(0, spacing);
                if (ImGui.Button($"+##cactbot_zp_{overlayKey}", new Vector2(smallBtnW, btnHeight)))
                {
                    settings.ZoomFactor = MathF.Round(Math.Clamp(settings.ZoomFactor + 0.1f, 0.5f, 2.0f), 2);
                    host.ApplySettings();
                    saveConfiguration();
                }

                ImGui.SameLine(0, spacing);
                if (ImGui.Button($"{lockLabel}##cactbot_lock_{overlayKey}", new Vector2(lockW, btnHeight)))
                {
                    if (settings.IsEditing)
                    {
                        settings.SetEditing(false);
                    }
                    else
                    {
                        settings.SetLocked(!settings.IsLocked);
                    }

                    dirtyBounds.Remove(settings);
                    saveConfiguration();
                    host.ApplySettings();
                }

                ImGui.SameLine(0, spacing);
                if (ImGui.Button($"{clickLabel}##cactbot_click_{overlayKey}", new Vector2(clickW, btnHeight)))
                {
                    settings.SetClickThrough(!settings.IsClickThrough);
                    saveConfiguration();
                    host.ApplySettings();
                }
            }
            finally
            {
                ImGui.PopStyleVar();
            }
        }
        else if (showLockOnly)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, btnHeight * 0.5f);
            try
            {
                ImGui.SetCursorScreenPos(new Vector2(lockOnlyX, btnY));
                if (ImGui.Button($"{lockLabel}##cactbot_lock_{overlayKey}", new Vector2(lockW, btnHeight)))
                {
                    if (settings.IsEditing)
                    {
                        settings.SetEditing(false);
                    }
                    else
                    {
                        settings.SetLocked(!settings.IsLocked);
                    }

                    dirtyBounds.Remove(settings);
                    saveConfiguration();
                    host.ApplySettings();
                }
            }
            finally
            {
                ImGui.PopStyleVar();
            }
        }

        return barHeight + (6f * uiScale);
    }

    private void DrawLiveContent(
        ImDrawListPtr draw,
        string overlayKey,
        NativeCactbotSnapshot snapshot,
        Vector2 origin,
        Vector2 size,
        bool showTimeline,
        bool showAlerts,
        float scale,
        float bodyFontPx,
        double now,
        float dt)
    {
        var nowTs = Stopwatch.GetTimestamp();
        var (timelineOrigin, timelineArea, alertOrigin, alertArea) = ComputeAdaptiveLayout(
            origin,
            size,
            showTimeline,
            showAlerts,
            scale);

        if (showTimeline && timelineArea.X > 40f && timelineArea.Y > 20f)
        {
            DrawAnimatedTimelines(
                draw,
                overlayKey,
                timelineOrigin,
                timelineArea,
                snapshot.Timelines,
                snapshot.IsTimelineReversed,
                snapshot.MaxTimelineRows,
                nowTs,
                scale,
                bodyFontPx,
                now,
                dt);
        }

        if (showAlerts && alertArea.X > 40f && alertArea.Y > 20f)
        {
            DrawAnimatedAlerts(
                draw,
                overlayKey,
                snapshot,
                alertOrigin,
                alertArea,
                scale,
                bodyFontPx,
                now);
        }
    }

    /// <summary>
    /// Preserves original Cactbot's top-left timeline column + centered alerts:
    /// side-by-side on wide windows and full-width stacked on compact/square windows so alerts never clip.
    /// </summary>
    internal static (Vector2 TimelineOrigin, Vector2 TimelineArea, Vector2 AlertOrigin, Vector2 AlertArea) ComputeAdaptiveLayout(
        Vector2 origin,
        Vector2 size,
        bool showTimeline,
        bool showAlerts,
        float scale)
    {
        if (size.X <= 0f || size.Y <= 0f)
        {
            return (Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero);
        }

        if (showTimeline && !showAlerts)
        {
            return (origin, size, Vector2.Zero, Vector2.Zero);
        }

        if (!showTimeline && showAlerts)
        {
            return (Vector2.Zero, Vector2.Zero, origin, size);
        }

        if (!showTimeline && !showAlerts)
        {
            return (Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero);
        }

        var gap = 16f * scale;
        var maxTimelineW = MathF.Max(1f, MathF.Min(320f * scale, size.X));
        var minTimelineW = MathF.Min(212f * scale, maxTimelineW);
        var classicTimelineW = Math.Clamp(272f * scale, minTimelineW, maxTimelineW);
        var wideEnoughForSideBySide = size.X >= classicTimelineW + gap + (300f * scale);
        if (wideEnoughForSideBySide)
        {
            var alertWidth = MathF.Max(140f, size.X - classicTimelineW - gap);
            return (
                origin,
                new Vector2(classicTimelineW, size.Y),
                new Vector2(origin.X + classicTimelineW + gap, origin.Y),
                new Vector2(alertWidth, size.Y));
        }

        // Compact/square window: top-left timeline + full-width centered callouts below.
        var desiredTimelineH = (6 * (21f * scale)) + (5 * (3.0f * scale)) + (4f * scale);
        var maxTimelineH = MathF.Max(1f, size.Y * 0.52f);
        var minTimelineH = MathF.Min(80f * scale, maxTimelineH);
        var timelineHeight = Math.Clamp(desiredTimelineH, minTimelineH, maxTimelineH);
        var compactGap = MathF.Min(gap, MathF.Max(0f, size.Y - timelineHeight));
        var alertBandHeight = MathF.Max(0f, size.Y - timelineHeight - compactGap);
        var timelineWidthCompact = MathF.Min(size.X, MathF.Max(classicTimelineW, size.X * 0.76f));
        return (
            origin,
            new Vector2(timelineWidthCompact, timelineHeight),
            new Vector2(origin.X, origin.Y + timelineHeight + compactGap),
            new Vector2(size.X, alertBandHeight));
    }

    private void DrawEditPreview(
        ImDrawListPtr draw,
        Vector2 origin,
        Vector2 size,
        bool showTimeline,
        bool showAlerts,
        float scale,
        float bodyFontPx,
        double now,
        float dt)
    {
        var nowTs = Stopwatch.GetTimestamp();
        const double stepDuration = 3.6;
        var step = (long)Math.Floor(now / stepDuration);
        var phase = now - (step * stepDuration);
        var names = new (string Zh, string En, double Duration)[]
        {
            ("核爆", "Flare", 12.0),
            ("分摊激光", "Stack Laser", 16.0),
            ("全屏魔法伤害", "Raidwide", 20.0),
            ("机制转换", "Phase Shift", 24.0),
            ("死刑", "Tankbuster", 28.0),
            ("击退", "Knockback", 22.0),
        };

        var previewTimelines = new NativeCactbotTimelineItem[5];
        for (var i = 0; i < previewTimelines.Length; i++)
        {
            var seq = step + i;
            var template = names[(int)(((seq % names.Length) + names.Length) % names.Length)];
            var remaining = Math.Max(0.0, ((i + 1) * stepDuration) - phase);
            var duration = Math.Max(template.Duration, remaining + 2.0);
            var elapsed = Math.Max(0.0, duration - remaining);
            previewTimelines[i] = new NativeCactbotTimelineItem(
                $"preview-{seq}",
                text.Get(template.Zh, template.En),
                "",
                "remain",
                duration,
                remaining,
                elapsed,
                false,
                false,
                "fill",
                "",
                "black",
                nowTs);
        }

        var alertPhase = now % 6.0;
        var previewInfoAlerts = alertPhase < 4.4
            ? new NativeCactbotAlertItem[] { new(NativeCactbotAlertLevel.Info, text.Get("木人处集合分摊", "Stack at Marker"), nowTs) }
            : [];

        var previewSnapshot = new NativeCactbotSnapshot(
            false,
            false,
            [new NativeCactbotAlertItem(NativeCactbotAlertLevel.Alarm, text.Get("远离 Boss", "Get Out"), nowTs)],
            [new NativeCactbotAlertItem(NativeCactbotAlertLevel.Alert, text.Get("开启团减", "Mitigate"), nowTs)],
            previewInfoAlerts,
            previewTimelines,
            nowTs,
            0);

        DrawLiveContent(draw, "__preview__", previewSnapshot, origin, size, showTimeline, showAlerts, scale, bodyFontPx, now, dt);
    }

    private void DrawAnimatedTimelines(
        ImDrawListPtr draw,
        string overlayKey,
        Vector2 origin,
        Vector2 area,
        IReadOnlyList<NativeCactbotTimelineItem> items,
        bool isReversed,
        int configuredMaxRows,
        long nowTimestamp,
        float scale,
        float bodyFontPx,
        double now,
        float dt)
    {
        var desiredFontSize = Math.Clamp(15.0f * scale, 13.0f, 34f);
        using var fontScope = DactFonts.PushBestForPixels(desiredFontSize, bodyFontPx);
        var font = ImGui.GetFont();
        // Snap strictly to the pushed atlas font's baked pixel size for 1:1 razor-sharp glyphs (zero bilinear blur).
        var nativeFontSize = MathF.Max(1f, ImGui.GetFontSize());
        var verticalPad = MathF.Round(Math.Clamp(nativeFontSize * 0.16f, 3f, 6f));
        var barHeight = MathF.Round(nativeFontSize + verticalPad);
        var spacing = MathF.Max(2f, MathF.Round(nativeFontSize * 0.12f));
        var stepY = barHeight + spacing;
        var rowLimit = Math.Clamp(configuredMaxRows > 0 ? configuredMaxRows : 6, 1, MaximumVisibleTimelines);
        var maxRows = Math.Min(rowLimit, Math.Max(1, (int)MathF.Floor((area.Y + spacing) / stepY)));

        var visibleItems = new List<NativeCactbotTimelineItem>(maxRows);
        for (var i = 0; i < items.Count && visibleItems.Count < maxRows; i++)
        {
            if (!items[i].IsRemoving)
            {
                visibleItems.Add(items[i]);
            }
        }

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var totalHeight = visibleItems.Count > 0 ? (visibleItems.Count * barHeight) + ((visibleItems.Count - 1) * spacing) : 0f;
        var baseTopY = isReversed ? origin.Y + MathF.Max(0f, area.Y - totalHeight) : origin.Y;

        for (var i = 0; i < visibleItems.Count; i++)
        {
            var item = visibleItems[i];
            var slotKey = $"{overlayKey}|tb|{item.Key}";
            if (!seenKeys.Add(slotKey))
            {
                slotKey = $"{slotKey}#{i}";
                seenKeys.Add(slotKey);
            }

            var targetY = baseTopY + (i * stepY);
            if (!timelineAnimations.TryGetValue(slotKey, out var slot))
            {
                var initialRem = CactbotNativeBridge.ComputeInterpolatedRemainingSeconds(item, nowTimestamp);
                var initialProgress = CactbotNativeBridge.ComputeProgressFraction(item, initialRem);
                slot = new AnimatedTimelineSlot
                {
                    Key = slotKey,
                    OverlayKey = overlayKey,
                    CurrentY = targetY,
                    EnteredAt = now,
                    SoonBlend = ComputeUrgencyBlend(initialRem, item.IsSoon),
                    LastRemaining = initialRem,
                    LastProgress = initialProgress,
                };
                timelineAnimations[slotKey] = slot;
            }

            slot.Item = item;
            slot.TargetY = targetY;
            slot.ExitingAt = null;
        }

        List<string>? toRemove = null;
        var smoothRate = 1f - MathF.Exp(-dt * 16.0f);
        var activeSlots = new List<AnimatedTimelineSlot>(timelineAnimations.Count);

        foreach (var (key, slot) in timelineAnimations)
        {
            if (!string.Equals(slot.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seenKeys.Contains(key))
            {
                slot.ExitingAt ??= now;
            }

            if (slot.ExitingAt is { } exitedAt)
            {
                var exitProgress = Math.Clamp((float)((now - exitedAt) / BarExitDuration), 0f, 1f);
                if (exitProgress >= 1f)
                {
                    (toRemove ??= []).Add(key);
                    continue;
                }

                // Authentic Cactbot @keyframes timer-bar-removed: fade out 0-50%, collapse height 50-100%.
                // Freeze final fill/color so the bar never jumps color at 0.0s.
                var fadeT = Math.Clamp(exitProgress / 0.50f, 0f, 1f);
                var collapseT = Math.Clamp((exitProgress - 0.50f) / 0.50f, 0f, 1f);
                slot.Alpha = 1f - EaseOutCubic(fadeT);
                slot.HeightScale = 1f - EaseInOutCubic(collapseT);
                slot.OffsetY = 0f;
            }
            else
            {
                var enterT = Math.Clamp((float)((now - slot.EnteredAt) / BarEnterDuration), 0f, 1f);
                slot.Alpha = EaseOutCubic(enterT);
                slot.HeightScale = 1f;
                slot.OffsetY = 0f;

                if (slot.Item is { } item)
                {
                    var rem = CactbotNativeBridge.ComputeInterpolatedRemainingSeconds(item, nowTimestamp);
                    slot.LastRemaining = rem;
                    slot.LastProgress = CactbotNativeBridge.ComputeProgressFraction(item, rem);
                    var soonTarget = ComputeUrgencyBlend(rem, item.IsSoon);
                    slot.SoonBlend += (soonTarget - slot.SoonBlend) * Math.Clamp(dt * 4.5f, 0f, 1f);
                }
            }

            slot.CurrentY += (slot.TargetY - slot.CurrentY) * smoothRate;
            if (MathF.Abs(slot.TargetY - slot.CurrentY) < 0.25f)
            {
                slot.CurrentY = slot.TargetY;
            }

            activeSlots.Add(slot);
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                timelineAnimations.Remove(key);
            }
        }

        activeSlots.Sort(static (a, b) => a.CurrentY.CompareTo(b.CurrentY));
        if (activeSlots.Count == 0)
        {
            return;
        }

        foreach (var slot in activeSlots)
        {
            if (slot.Item is null || slot.Alpha <= 0.01f || slot.HeightScale <= 0.05f)
            {
                continue;
            }

            DrawClassicTimerBar(
                draw,
                font,
                slot.Item,
                origin.X,
                slot.CurrentY + slot.OffsetY,
                area.X,
                barHeight * slot.HeightScale,
                nativeFontSize,
                slot.Alpha,
                slot.SoonBlend,
                slot.LastRemaining,
                slot.LastProgress,
                scale);
        }
    }

    private static void DrawClassicTimerBar(
        ImDrawListPtr draw,
        ImFontPtr font,
        NativeCactbotTimelineItem item,
        float x,
        float y,
        float width,
        float height,
        float fontSize,
        float alpha,
        float soonBlend,
        double remaining,
        float progress,
        float scale)
    {
        var clampedProgress = Math.Clamp(progress, 0f, 1f);
        var clampedHeight = MathF.Max(6f, MathF.Round(height));
        var radius = MathF.Round(Math.Clamp(clampedHeight * 0.24f, 3f, 8f));
        var min = new Vector2(MathF.Floor(x), MathF.Floor(y));
        var max = new Vector2(MathF.Floor(x + width), min.Y + clampedHeight);
        var barWidth = MathF.Max(1f, max.X - min.X);

        // 1. Translucent rounded classic track background.
        var bgColor = IsCustomNonDefaultTrackColor(item.BackgroundColor, out var customBg)
            ? new Vector4(customBg.X, customBg.Y, customBg.Z, Math.Clamp(customBg.W * 0.64f, 0.30f, 0.76f))
            : TrackBackground;
        draw.AddRectFilled(min, max, ColorU32(bgColor, alpha), radius);

        // 2. Translucent rounded progress fill (#88f -> #f88 or custom fg), clipped cleanly inside the rounded track.
        var borderPx = 1f;
        var innerMin = new Vector2(min.X + borderPx, min.Y + borderPx);
        var innerMax = new Vector2(max.X - borderPx, max.Y - borderPx);
        var innerWidth = MathF.Max(0f, innerMax.X - innerMin.X);
        var innerRadius = MathF.Max(1f, radius - borderPx);
        var fillWidth = MathF.Round(innerWidth * clampedProgress);
        if (fillWidth >= 1f && innerMax.Y > innerMin.Y)
        {
            var fillColor = ResolveTimelineFillColor(item.ForegroundColor, soonBlend);
            var towardLeft = string.Equals(item.Toward, "left", StringComparison.OrdinalIgnoreCase);
            var clipMinX = towardLeft ? innerMax.X - fillWidth : innerMin.X;
            var clipMaxX = towardLeft ? innerMax.X : innerMin.X + fillWidth;

            draw.PushClipRect(
                new Vector2(clipMinX, innerMin.Y),
                new Vector2(clipMaxX, innerMax.Y),
                true);
            try
            {
                draw.AddRectFilled(innerMin, innerMax, ColorU32(fillColor, alpha), innerRadius);
            }
            finally
            {
                draw.PopClipRect();
            }
        }

        // 3. Clean 1px rounded dark border.
        draw.AddRect(min, max, ColorU32(TrackBorder, alpha), radius, ImDrawFlags.None, borderPx);

        // 4. Pixel-snapped 1:1 native atlas text with tight crisp 1px drop shadow (no blurry double outline).
        var leftText = CactbotNativeBridge.FormatTimerText(item.LeftText, remaining, item.DurationSeconds, progress);
        var centerText = CactbotNativeBridge.FormatTimerText(item.CenterText, remaining, item.DurationSeconds, progress);
        var rightText = CactbotNativeBridge.FormatTimerText(item.RightText, remaining, item.DurationSeconds, progress);
        if (string.IsNullOrEmpty(rightText) && item.DurationSeconds > 0.01)
        {
            rightText = remaining > 0.05
                ? remaining.ToString("0.0", CultureInfo.InvariantCulture)
                : "0.0";
        }

        var padX = MathF.Round(Math.Clamp(fontSize * 0.36f, 6f, 12f));
        var textColorU32 = ColorU32(BarTextColor, alpha);

        var rightWidth = 0f;
        if (!string.IsNullOrEmpty(rightText))
        {
            var rightSize = MeasureText(fontSize, rightText);
            rightWidth = rightSize.X;
            var rightPos = new Vector2(
                MathF.Floor(max.X - padX - rightSize.X),
                MathF.Floor(min.Y + ((clampedHeight - rightSize.Y) * 0.5f)));
            DrawCrispBarText(draw, font, fontSize, rightPos, textColorU32, rightText, alpha);
        }

        if (!string.IsNullOrEmpty(leftText))
        {
            var maxLeftWidth = MathF.Max(16f, barWidth - (padX * 2f) - rightWidth - (6f * scale));
            var trimmedLeft = TruncateText(leftText, fontSize, maxLeftWidth);
            var leftSize = MeasureText(fontSize, trimmedLeft);
            var leftPos = new Vector2(
                MathF.Floor(min.X + padX),
                MathF.Floor(min.Y + ((clampedHeight - leftSize.Y) * 0.5f)));
            DrawCrispBarText(draw, font, fontSize, leftPos, textColorU32, trimmedLeft, alpha);
        }

        if (!string.IsNullOrEmpty(centerText))
        {
            var maxCenterWidth = MathF.Max(16f, barWidth - (padX * 2f));
            var trimmedCenter = TruncateText(centerText, fontSize, maxCenterWidth);
            var centerSize = MeasureText(fontSize, trimmedCenter);
            var centerPos = new Vector2(
                MathF.Floor(min.X + ((barWidth - centerSize.X) * 0.5f)),
                MathF.Floor(min.Y + ((clampedHeight - centerSize.Y) * 0.5f)));
            DrawCrispBarText(draw, font, fontSize, centerPos, textColorU32, trimmedCenter, alpha);
        }
    }

    private void DrawAnimatedAlerts(
        ImDrawListPtr draw,
        string overlayKey,
        NativeCactbotSnapshot snapshot,
        Vector2 origin,
        Vector2 area,
        float scale,
        float bodyFontPx,
        double now)
    {
        var liveAlerts = new List<(NativeCactbotAlertLevel Level, string Text)>(4);

        foreach (var item in snapshot.Alarms)
        {
            liveAlerts.Add((NativeCactbotAlertLevel.Alarm, item.Text));
        }

        foreach (var item in snapshot.Alerts)
        {
            liveAlerts.Add((NativeCactbotAlertLevel.Alert, item.Text));
        }

        foreach (var item in snapshot.Infos)
        {
            liveAlerts.Add((NativeCactbotAlertLevel.Info, item.Text));
        }

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < liveAlerts.Count; i++)
        {
            var (level, message) = liveAlerts[i];
            var slotKey = $"{overlayKey}|al|{level}|{message}";
            if (!seenKeys.Add(slotKey))
            {
                slotKey = $"{slotKey}#{i}";
                seenKeys.Add(slotKey);
            }

            if (!alertAnimations.TryGetValue(slotKey, out var slot))
            {
                slot = new AnimatedAlertSlot
                {
                    Key = slotKey,
                    OverlayKey = overlayKey,
                    Level = level,
                    Text = message,
                    EnteredAt = now,
                };
                alertAnimations[slotKey] = slot;
            }

            slot.Level = level;
            slot.Text = message;
            slot.ExitingAt = null;
        }

        List<string>? toRemove = null;
        var visibleSlots = new List<AnimatedAlertSlot>(alertAnimations.Count);

        foreach (var (key, slot) in alertAnimations)
        {
            if (!string.Equals(slot.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seenKeys.Contains(key))
            {
                slot.ExitingAt ??= now;
            }

            if (slot.ExitingAt is { } exitedAt)
            {
                var exitT = Math.Clamp((float)((now - exitedAt) / AlertExitDuration), 0f, 1f);
                if (exitT >= 1f)
                {
                    (toRemove ??= []).Add(key);
                    continue;
                }

                var eased = EaseOutCubic(exitT);
                slot.Alpha = 1f - eased;
                slot.ZoomFactor = 1f;
                slot.OffsetY = 0f;
            }
            else
            {
                // Classic Cactbot .animate-text (@keyframes zoom-in-out 0.3s: 1 -> 1.25 -> 1).
                var age = (float)(now - slot.EnteredAt);
                var fadeT = Math.Clamp(age / AlertFadeInDuration, 0f, 1f);
                var zoomT = Math.Clamp(age / AlertZoomDuration, 0f, 1f);
                var zoomWave = MathF.Sin(zoomT * MathF.PI);

                slot.Alpha = EaseOutCubic(fadeT);
                slot.ZoomFactor = 1f + (0.24f * zoomWave);
                slot.OffsetY = 0f;
            }

            visibleSlots.Add(slot);
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                alertAnimations.Remove(key);
            }
        }

        if (visibleSlots.Count == 0)
        {
            return;
        }

        visibleSlots.Sort(static (a, b) =>
        {
            var levelCmp = b.Level.CompareTo(a.Level);
            return levelCmp != 0 ? levelCmp : a.EnteredAt.CompareTo(b.EnteredAt);
        });

        var maxTextWidth = MathF.Max(24f, area.X - (12f * scale));
        var blockGap = 6f * scale;
        var lineSpacing = 2.0f * scale;

        var layouts = new List<AlertLayout>(visibleSlots.Count);
        var totalHeight = 0f;

        for (var i = 0; i < visibleSlots.Count; i++)
        {
            var slot = visibleSlots[i];
            // Original Cactbot proportions: alarm 230%, alert 170%, info 140%.
            var baseFontSize = slot.Level switch
            {
                NativeCactbotAlertLevel.Alarm => Math.Clamp(38.0f * scale, 24f, 84f),
                NativeCactbotAlertLevel.Alert => Math.Clamp(29.0f * scale, 20f, 66f),
                _ => Math.Clamp(24.0f * scale, 17f, 54f),
            };

            using var measureFontScope = DactFonts.PushBestForPixels(baseFontSize, bodyFontPx);
            var snappedSize = MathF.Max(1f, ImGui.GetFontSize());
            var (fittedFont, lines) = WrapAndFitText(slot.Text, snappedSize, maxTextWidth, maxLines: 2);
            var lineHeight = MeasureText(fittedFont, "Ag中").Y * 0.96f;
            var blockHeight = (lines.Count * lineHeight) + (Math.Max(0, lines.Count - 1) * lineSpacing);

            layouts.Add(new AlertLayout(slot, fittedFont, lines, lineHeight, blockHeight));
            totalHeight += blockHeight;
            if (i > 0)
            {
                totalHeight += blockGap;
            }
        }

        var verticalScale = totalHeight > area.Y && totalHeight > 1f
            ? Math.Clamp(area.Y / totalHeight, 0.58f, 1f)
            : 1f;

        var scaledTotalHeight = totalHeight * verticalScale;
        var cursorY = origin.Y + MathF.Max(0f, (area.Y - scaledTotalHeight) * 0.20f);
        var clipMin = origin - new Vector2(8f * scale, 8f * scale);
        var clipMax = origin + area + new Vector2(8f * scale, 8f * scale);
        draw.PushClipRect(clipMin, clipMax, true);

        try
        {
            for (var i = 0; i < layouts.Count; i++)
            {
                var layout = layouts[i];
                var slot = layout.Slot;
                var textColor = slot.Level switch
                {
                    NativeCactbotAlertLevel.Alarm => AlarmTextColor,
                    NativeCactbotAlertLevel.Alert => AlertTextColor,
                    _ => InfoTextColor,
                };

                var baseSize = MathF.Max(14f, layout.FontSize * verticalScale);
                var drawFontSize = baseSize * slot.ZoomFactor;

                using var drawFontScope = DactFonts.PushBestForPixels(drawFontSize, bodyFontPx);
                var font = ImGui.GetFont();
                var nativeBakedSize = MathF.Max(1f, ImGui.GetFontSize());
                // When settled at 1.0x zoom and within 12% of the baked atlas size, snap 1:1 for razor-sharp glyphs.
                if (MathF.Abs(slot.ZoomFactor - 1f) < 0.005f &&
                    MathF.Abs(drawFontSize - nativeBakedSize) <= nativeBakedSize * 0.12f)
                {
                    drawFontSize = nativeBakedSize;
                }

                var widestLine = 0f;
                for (var l = 0; l < layout.Lines.Count; l++)
                {
                    widestLine = MathF.Max(widestLine, MeasureText(drawFontSize, layout.Lines[l]).X);
                }

                if (widestLine > maxTextWidth && widestLine > 1f)
                {
                    drawFontSize *= maxTextWidth / widestLine;
                }

                var lineHeight = layout.LineHeight * verticalScale;
                var scaledLineSpacing = lineSpacing * verticalScale;
                var blockHeight = layout.BlockHeight * verticalScale;
                var textColorU32 = ColorU32(textColor, slot.Alpha);
                var lineY = cursorY + slot.OffsetY;

                for (var l = 0; l < layout.Lines.Count; l++)
                {
                    var line = layout.Lines[l];
                    var measured = MeasureText(drawFontSize, line);
                    var lineX = origin.X + ((area.X - measured.X) * 0.5f);
                    var centeredY = lineY + ((lineHeight - measured.Y) * 0.5f);
                    DrawCrispAlertText(
                        draw,
                        font,
                        drawFontSize,
                        new Vector2(MathF.Floor(lineX), MathF.Floor(centeredY)),
                        textColorU32,
                        line,
                        slot.Alpha);
                    lineY += lineHeight + scaledLineSpacing;
                }

                cursorY += blockHeight + (blockGap * verticalScale);
            }
        }
        finally
        {
            draw.PopClipRect();
        }
    }

    /// <summary>
    /// Monotonically smooth urgency curve from 8.0s down to 1.8s (clamped to 1.0 at 0.0s),
    /// ensuring the progress bar never abruptly flips color mid-countdown or snaps back at completion.
    /// </summary>
    internal static float ComputeUrgencyBlend(double remainingSeconds, bool isSoon)
    {
        if (remainingSeconds <= 1.8)
        {
            return 1f;
        }

        if (remainingSeconds < 8.0)
        {
            var t = Math.Clamp((float)((8.0 - remainingSeconds) / 6.2), 0f, 1f);
            return t * t * (3f - (2f * t));
        }

        return isSoon ? 1f : 0f;
    }

    private static Vector4 ResolveTimelineFillColor(string? foregroundCss, float soonBlend)
    {
        var classicDefault = Vector4.Lerp(BarFillNormal, BarFillSoon, Math.Clamp(soonBlend, 0f, 1f));
        if (!TryParseCssColor(foregroundCss, out var parsed))
        {
            return classicDefault;
        }

        // Preserve original Cactbot's #88f/#f88 smooth transition while respecting custom trigger colors.
        if (IsCloseColor(parsed, 136f / 255f, 136f / 255f, 1f) ||
            IsCloseColor(parsed, 1f, 136f / 255f, 136f / 255f))
        {
            return classicDefault;
        }

        return new Vector4(parsed.X, parsed.Y, parsed.Z, Math.Clamp(parsed.W * 0.80f, 0.35f, 0.86f));
    }

    private static bool IsCustomNonDefaultTrackColor(string? backgroundCss, out Vector4 parsed)
    {
        if (!TryParseCssColor(backgroundCss, out parsed))
        {
            return false;
        }

        // Default Cactbot bg is "black" (#000000); use our refined translucent slate track for it.
        return !(parsed.X < 0.04f && parsed.Y < 0.04f && parsed.Z < 0.04f);
    }

    private static bool IsCloseColor(Vector4 c, float r, float g, float b)
        => MathF.Abs(c.X - r) < 0.03f && MathF.Abs(c.Y - g) < 0.03f && MathF.Abs(c.Z - b) < 0.03f;

    private bool HasActiveExitAnimations(string overlayKey)
    {
        foreach (var slot in timelineAnimations.Values)
        {
            if (string.Equals(slot.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var slot in alertAnimations.Values)
        {
            if (string.Equals(slot.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void PruneOverlayAnimations(string overlayKey)
    {
        List<string>? timelineToRemove = null;
        foreach (var pair in timelineAnimations)
        {
            if (string.Equals(pair.Value.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                (timelineToRemove ??= []).Add(pair.Key);
            }
        }

        if (timelineToRemove is not null)
        {
            foreach (var key in timelineToRemove)
            {
                timelineAnimations.Remove(key);
            }
        }

        List<string>? alertToRemove = null;
        foreach (var pair in alertAnimations)
        {
            if (string.Equals(pair.Value.OverlayKey, overlayKey, StringComparison.OrdinalIgnoreCase))
            {
                (alertToRemove ??= []).Add(pair.Key);
            }
        }

        if (alertToRemove is not null)
        {
            foreach (var key in alertToRemove)
            {
                alertAnimations.Remove(key);
            }
        }
    }

    internal static bool TryParseCssHexColor(string? cssColor, out Vector4 color)
        => TryParseCssColor(cssColor, out color);

    internal static bool TryParseCssColor(string? cssColor, out Vector4 color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(cssColor))
        {
            return false;
        }

        var trimmed = cssColor.Trim().ToLowerInvariant();
        if (trimmed[0] == '#')
        {
            var hex = trimmed[1..];
            if (hex.Length == 3 &&
                TryHexNibble(hex[0], out var r3) &&
                TryHexNibble(hex[1], out var g3) &&
                TryHexNibble(hex[2], out var b3))
            {
                color = new Vector4(r3 / 15f, g3 / 15f, b3 / 15f, 1f);
                return true;
            }

            if (hex.Length == 6 &&
                byte.TryParse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r6) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g6) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b6))
            {
                color = new Vector4(r6 / 255f, g6 / 255f, b6 / 255f, 1f);
                return true;
            }

            if (hex.Length == 8 &&
                byte.TryParse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r8) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g8) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b8) &&
                byte.TryParse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a8))
            {
                color = new Vector4(r8 / 255f, g8 / 255f, b8 / 255f, a8 / 255f);
                return true;
            }

            return false;
        }

        if ((trimmed.StartsWith("rgb(", StringComparison.Ordinal) || trimmed.StartsWith("rgba(", StringComparison.Ordinal)) &&
            trimmed.EndsWith(')'))
        {
            var innerStart = trimmed.IndexOf('(') + 1;
            var parts = trimmed[innerStart..^1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if ((parts.Length == 3 || parts.Length == 4) &&
                float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var g) &&
                float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            {
                var a = 1f;
                if (parts.Length == 4 &&
                    float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedA))
                {
                    a = Math.Clamp(parsedA, 0f, 1f);
                }

                color = new Vector4(Math.Clamp(r / 255f, 0f, 1f), Math.Clamp(g / 255f, 0f, 1f), Math.Clamp(b / 255f, 0f, 1f), a);
                return true;
            }

            return false;
        }

        switch (trimmed)
        {
            case "black":
                color = new Vector4(0f, 0f, 0f, 1f);
                return true;
            case "white":
                color = new Vector4(1f, 1f, 1f, 1f);
                return true;
            case "red":
                color = new Vector4(1f, 0f, 0f, 1f);
                return true;
            case "green":
                color = new Vector4(0f, 0.502f, 0f, 1f);
                return true;
            case "blue":
                color = new Vector4(0f, 0f, 1f, 1f);
                return true;
            case "yellow":
                color = new Vector4(1f, 1f, 0f, 1f);
                return true;
            case "orange":
                color = new Vector4(1f, 0.647f, 0f, 1f);
                return true;
            case "purple":
                color = new Vector4(0.502f, 0f, 0.502f, 1f);
                return true;
            case "transparent":
                color = new Vector4(0f, 0f, 0f, 0f);
                return true;
            default:
                return false;
        }
    }

    private static bool TryHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = 10 + (c - 'a');
            return true;
        }

        value = 0;
        return false;
    }

    private static (float FontSize, List<string> Lines) WrapAndFitText(
        string message,
        float preferredFontSize,
        float maxWidth,
        int maxLines)
    {
        var baseFontSize = MathF.Max(1f, ImGui.GetFontSize());
        var (lines, fontSize) = WrapAndFitText(
            message,
            desiredFontSize: preferredFontSize,
            minimumFontSize: 14f,
            maxWidth: maxWidth,
            measureAtUnitFontSize: s => ImGui.CalcTextSize(s).X / baseFontSize,
            maxLines: maxLines);
        return (fontSize, [.. lines]);
    }

    internal static (string[] Lines, float FontSize) WrapAndFitText(
        string message,
        float desiredFontSize,
        float minimumFontSize,
        float maxWidth,
        Func<string, float> measureAtUnitFontSize,
        int maxLines = 2)
    {
        if (string.IsNullOrEmpty(message))
        {
            return ([""], desiredFontSize);
        }

        float Measure(string s, float size) => measureAtUnitFontSize(s) * size;

        var singleWidth = Measure(message, desiredFontSize);
        if (singleWidth <= maxWidth)
        {
            return ([message], desiredFontSize);
        }

        if (singleWidth <= maxWidth * 1.24f)
        {
            var shrunk = MathF.Max(minimumFontSize, desiredFontSize * (maxWidth / singleWidth));
            return ([message], shrunk);
        }

        var fontSize = desiredFontSize;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var lines = SplitIntoLines(message, fontSize, maxWidth, maxLines, Measure);
            var fitsAll = true;
            for (var i = 0; i < lines.Count; i++)
            {
                if (Measure(lines[i], fontSize) > maxWidth + 1f)
                {
                    fitsAll = false;
                    break;
                }
            }

            if (fitsAll)
            {
                return (lines.ToArray(), fontSize);
            }

            fontSize = MathF.Max(minimumFontSize, fontSize * 0.85f);
        }

        var finalLines = SplitIntoLines(message, fontSize, maxWidth, maxLines, Measure);
        return (finalLines.ToArray(), fontSize);
    }

    private static List<string> SplitIntoLines(
        string text,
        float fontSize,
        float maxWidth,
        int maxLines,
        Func<string, float, float> measure)
    {
        var lines = new List<string>(maxLines);
        var remaining = text.Trim();

        while (remaining.Length > 0 && lines.Count < maxLines)
        {
            if (lines.Count == maxLines - 1 || measure(remaining, fontSize) <= maxWidth)
            {
                lines.Add(remaining);
                break;
            }

            var low = 1;
            var high = remaining.Length;
            var bestFit = 1;
            while (low <= high)
            {
                var mid = (low + high) / 2;
                if (measure(remaining[..mid], fontSize) <= maxWidth)
                {
                    bestFit = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            var breakIndex = bestFit;
            var lastSpace = remaining.LastIndexOf(' ', Math.Min(bestFit, remaining.Length - 1));
            if (lastSpace > bestFit / 2)
            {
                breakIndex = lastSpace;
            }

            lines.Add(remaining[..breakIndex].TrimEnd());
            remaining = remaining[breakIndex..].TrimStart();
        }

        if (lines.Count == 0)
        {
            lines.Add(text);
        }

        return lines;
    }

    /// <summary>
    /// Strict 1px pixel-aligned 8-way black outline matching classic Cactbot .text readability
    /// without widening into blurry 2px+ ghosting on CJK strokes.
    /// </summary>
    private static void DrawCrispBarText(
        ImDrawListPtr draw,
        ImFontPtr font,
        float fontSize,
        Vector2 pos,
        uint color,
        string content,
        float alpha)
    {
        var corner = ColorU32(TextCornerColor, alpha);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y - 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y - 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y + 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y + 1f), corner, content);

        var outline = ColorU32(TextOutlineColor, alpha);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X, pos.Y - 1f), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X, pos.Y + 1f), outline, content);

        draw.AddText(font, fontSize, pos, color, content);
    }

    /// <summary>
    /// Tight 1px integer-snapped 8-way outline + subtle grounding shadow for floating alert text.
    /// </summary>
    private static void DrawCrispAlertText(
        ImDrawListPtr draw,
        ImFontPtr font,
        float fontSize,
        Vector2 pos,
        uint color,
        string content,
        float alpha)
    {
        var corner = ColorU32(TextCornerColor, alpha);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y - 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y - 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y + 1f), corner, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y + 1f), corner, content);

        var outline = ColorU32(TextOutlineColor, alpha);
        draw.AddText(font, fontSize, new Vector2(pos.X - 1f, pos.Y), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X + 1f, pos.Y), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X, pos.Y - 1f), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X, pos.Y + 1f), outline, content);
        draw.AddText(font, fontSize, new Vector2(pos.X, pos.Y + 2f), ColorU32(new Vector4(0f, 0f, 0f, 0.55f), alpha), content);

        draw.AddText(font, fontSize, pos, color, content);
    }

    private static Vector2 MeasureText(float fontSize, string text)
    {
        var baseFontSize = MathF.Max(1f, ImGui.GetFontSize());
        return ImGui.CalcTextSize(text) * (fontSize / baseFontSize);
    }

    private static string TruncateText(string value, float fontSize, float maxWidth)
    {
        if (string.IsNullOrEmpty(value) || MeasureText(fontSize, value).X <= maxWidth)
        {
            return value;
        }

        const string ellipsis = "...";
        var ellipsisWidth = MeasureText(fontSize, ellipsis).X;
        if (ellipsisWidth >= maxWidth)
        {
            return string.Empty;
        }

        var low = 0;
        var high = value.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            var candidate = value[..mid];
            if (MeasureText(fontSize, candidate).X + ellipsisWidth <= maxWidth)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return low > 0 ? value[..low] + ellipsis : string.Empty;
    }

    private static float EaseOutCubic(float t)
    {
        var inv = 1f - Math.Clamp(t, 0f, 1f);
        return 1f - (inv * inv * inv);
    }

    private static float EaseInOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t < 0.5f ? 4f * t * t * t : 1f - (MathF.Pow((-2f * t) + 2f, 3f) * 0.5f);
    }

    private static uint ColorU32(Vector4 color, float alphaMultiplier)
        => ImGui.ColorConvertFloat4ToU32(new Vector4(
            color.X,
            color.Y,
            color.Z,
            Math.Clamp(color.W * alphaMultiplier, 0f, 1f)));

    private sealed class AnimatedTimelineSlot
    {
        public required string Key { get; init; }
        public required string OverlayKey { get; init; }
        public NativeCactbotTimelineItem? Item { get; set; }
        public float CurrentY { get; set; }
        public float TargetY { get; set; }
        public float OffsetY { get; set; }
        public float Alpha { get; set; } = 1f;
        public float HeightScale { get; set; } = 1f;
        public float SoonBlend { get; set; }
        public double LastRemaining { get; set; }
        public float LastProgress { get; set; }
        public double EnteredAt { get; set; }
        public double? ExitingAt { get; set; }
    }

    private sealed class AnimatedAlertSlot
    {
        public required string Key { get; init; }
        public required string OverlayKey { get; init; }
        public NativeCactbotAlertLevel Level { get; set; }
        public required string Text { get; set; }
        public float Alpha { get; set; } = 1f;
        public float ZoomFactor { get; set; } = 1f;
        public float OffsetY { get; set; }
        public double EnteredAt { get; set; }
        public double? ExitingAt { get; set; }
    }

    private readonly record struct AlertLayout(
        AnimatedAlertSlot Slot,
        float FontSize,
        List<string> Lines,
        float LineHeight,
        float BlockHeight);
}
