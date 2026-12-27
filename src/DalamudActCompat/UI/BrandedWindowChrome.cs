using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

internal static class BrandedWindowChrome
{
    private static Vector4 NavyRaised => DactTheme.Tone(new Vector4(0.070f, 0.095f, 0.125f, 1), DactTheme.Palette.Raised);
    private static Vector4 NavigationHover => DactTheme.Tone(new Vector4(0.16f, 0.31f, 0.40f, 0.24f), DactTheme.Palette.Hover);
    private static Vector4 NavigationSelected => DactTheme.Tone(new Vector4(0.14f, 0.34f, 0.46f, 0.30f), DactTheme.Palette.Hover);
    private static Vector4 NavigationText => DactTheme.Tone(new Vector4(0.74f, 0.79f, 0.84f, 1), DactTheme.Palette.Muted);
    private static Vector4 NavigationAccent => DactTheme.Tone(new Vector4(0.42f, 0.78f, 0.96f, 1), DactTheme.Palette.Accent);
    private static Vector4 GoldCardBorder => DactTheme.Tone(new Vector4(0.78f, 0.66f, 0.36f, 0.82f), DactTheme.Palette.Border);
    private static Vector4 GoldCardBackground => DactTheme.Tone(new Vector4(0.055f, 0.075f, 0.10f, 0.96f), DactTheme.Palette.Raised);
    private static readonly Dictionary<string, float> NavigationIndicatorPositions = new(StringComparer.Ordinal);

    public static bool Draw(
        WindowDragController drag,
        ISharedImmediateTexture logoTexture,
        string sectionLabel,
        string centerLabel,
        Vector4 centerColor,
        string versionLabel,
        string id,
        bool showCloseButton = true,
        Action? helpAction = null,
        string? helpTooltip = null,
        Action? statusAction = null,
        string? statusLabel = null,
        Vector4? statusColor = null,
        string? statusTooltip = null,
        Action? friendsAction = null,
        int onlineFriends = 0,
        bool friendsUnread = false,
        Action? logoAction = null,
        Action? versionAction = null,
        UiText? text = null,
        bool? centerRunning = null)
    {
        DactTheme.DrawGameWindow();
        const float height = 40;
        const float actionButtonSize = 28;
        const float helpCloseGap = 3;
        const float horizontalPadding = 8;
        const float logoSize = 28;
        var start = ImGui.GetCursorPos();
        var screenStart = ImGui.GetCursorScreenPos();
        var availableWidth = ImGui.GetContentRegionAvail().X;
        // Keep the entire action group inside the curved glass rim; moving only
        // the close glyph would overlap Help and leave its hit target at the edge.
        var actionRight = availableWidth - (DactTheme.Palette.Glass ? 10 * Math.Max(.75f, ImGui.GetFontSize() / 17f) : 0);
        var screenEnd = screenStart + new Vector2(availableWidth, height);
        var drawList = ImGui.GetWindowDrawList();
        var ultimate = DactTheme.Palette.Ultimate;
        var chromeScale = Math.Max(.75f, ImGui.GetFontSize() / 17f);
        if (DactTheme.Palette.Glass)
            DactTheme.DrawGlassSurface(drawList, screenStart, screenEnd, 12, NavyRaised);
        else if (ultimate is not null)
        {
            // The plate's title strip runs to the window edges, so paint over the
            // window padding and redraw the rim the fill covered.
            var windowMin = ImGui.GetWindowPos();
            var windowMax = windowMin + ImGui.GetWindowSize();
            var rounding = ImGui.GetStyle().WindowRounding;
            drawList.PushClipRect(windowMin, windowMax, false);
            UltimateSkins.DrawTitle(drawList, windowMin, new(windowMax.X, screenEnd.Y), rounding, ultimate);
            UltimateSkins.DrawBand(drawList, new(windowMin.X, screenEnd.Y), new(windowMax.X, screenEnd.Y + 6), ultimate, chromeScale);
            drawList.AddRect(windowMin, windowMax, ImGui.GetColorU32(ultimate.Frame), rounding);
            drawList.PopClipRect();
        }
        else if (DactTheme.Palette.Knit)
        {
            // Edge to edge like the plate's strip, over the window padding.
            var windowMin = ImGui.GetWindowPos();
            var windowRight = windowMin.X + ImGui.GetWindowSize().X;
            drawList.PushClipRect(windowMin, new Vector2(windowRight, screenEnd.Y + 6 * chromeScale), false);
            KnitSkin.DrawTitle(drawList, windowMin, new Vector2(windowRight, screenEnd.Y));
            KnitSkin.DrawCable(drawList, windowMin.X, windowRight, screenEnd.Y, chromeScale);
            drawList.PopClipRect();
        }
        else if (DactTheme.Palette.Vapor)
        {
            var windowMin = ImGui.GetWindowPos();
            VaporMacSkin.DrawTitleBar(drawList, windowMin, ImGui.GetWindowSize().X, screenEnd.Y - windowMin.Y, chromeScale);
        }
        else if (!DactTheme.Palette.Light) drawList.AddRectFilled(
            screenStart,
            screenEnd,
            ImGui.GetColorU32(NavyRaised),
            9,
            ImDrawFlags.RoundCornersTop);

        var logoTop = screenStart.Y + ((height - logoSize) * 0.5f);
        // Ultimate skins mount their emblem on the window corner; the logo moves aside for it.
        var logoLeft = screenStart.X + horizontalPadding + (ultimate is null ? 0 : 12 * chromeScale);
        if (ultimate is not null)
        {
            var viewport = ImGui.GetWindowViewport();
            drawList.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
            UltimateSkins.DrawEmblem(drawList, new(ImGui.GetWindowPos().X + 1, logoTop + logoSize * .5f), 30 * chromeScale, ultimate);
            drawList.PopClipRect();
        }
        var textTop = screenStart.Y + ((height - ImGui.GetTextLineHeight()) * 0.5f);
        const string title = "DACT";
        var titleLeft = logoLeft + logoSize + 9;
        var sectionLeft = titleLeft + ImGui.CalcTextSize(title).X + 9;

        var helpWidth = helpAction is null ? 0 : actionButtonSize;
        var friendsWidth = friendsAction is null ? 0 : ImGui.CalcTextSize(Math.Max(0, onlineFriends).ToString()).X + 34;
        var friendsGap = friendsWidth > 0 ? 5 : 0;
        var statusWidth = statusAction is null || string.IsNullOrWhiteSpace(statusLabel)
            ? 0
            : ImGui.CalcTextSize(statusLabel).X + 18;
        const float statusHelpGap = 5;
        var statusTrailingGap = statusWidth > 0 && (helpWidth > 0 || showCloseButton)
            ? statusHelpGap
            : 0;
        // Measure the optional status pill as part of the trailing controls so the
        // version label and draggable region can never cover an interactive button.
        var trailingWidth = (showCloseButton ? actionButtonSize : 0) +
                            helpWidth +
                            (showCloseButton && helpAction is not null ? helpCloseGap : 0) +
                            statusWidth +
                            statusTrailingGap + friendsWidth + friendsGap;
        var versionSize = ImGui.CalcTextSize(versionLabel);
        // Ultimate skins replace the leading dot with their running-state gauge.
        var gauge = ultimate is not null && centerRunning is not null;
        if (gauge) centerLabel = centerLabel.TrimStart('●', ' ');
        var gaugeWidth = gauge ? UltimateSkins.StatusGaugeWidth(ultimate!, chromeScale) + 7 * chromeScale : 0;
        var centerSize = ImGui.CalcTextSize(centerLabel) + new Vector2(gaugeWidth, 0);
        var centerLeft = screenStart.X + ((availableWidth - centerSize.X) * 0.5f);
        var versionLeft = screenStart.X + actionRight - trailingWidth - versionSize.X - 12;
        // Translated window names at large font sizes reach the version label on
        // narrow windows; shorten the name rather than drawing the two over each other.
        var section = FriendsMessagePreview.Ellipsize(sectionLabel, Math.Max(0, versionLeft - 12 - sectionLeft), value => ImGui.CalcTextSize(value).X);
        // 千禧粉梦's title stripes run behind the text, so each label gets a plain plate to be read on.
        void Plate(float left, float right) => VaporMacSkin.DrawTitlePlate(drawList, new Vector2(left - 6 * chromeScale, screenStart.Y + 6 * chromeScale),
            new Vector2(right + 6 * chromeScale, screenStart.Y + height - 6 * chromeScale), chromeScale);
        if (DactTheme.Palette.Vapor) Plate(logoLeft, sectionLeft + ImGui.CalcTextSize(section).X);
        // Clip the texture itself so its square corners do not remain visible
        // over the rounded title chrome; the discovery hit target stays unchanged.
        if (DactTheme.Palette.Vapor)
            VaporMacSkin.DrawLogo(drawList, new Vector2(logoLeft, logoTop), logoSize);
        else
            drawList.AddImageRounded(
                logoTexture.GetWrapOrEmpty().Handle,
                new Vector2(logoLeft, logoTop),
                new Vector2(logoLeft + logoSize, logoTop + logoSize),
                Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One), 6);
        drawList.AddText(
            new Vector2(titleLeft, textTop),
            ImGui.GetColorU32(DactTheme.Palette.Text),
            title);
        drawList.AddText(
            new Vector2(sectionLeft, textTop),
            ImGui.GetColorU32(DactTheme.Tone(new Vector4(0.68f, 0.72f, 0.77f, 1), DactTheme.Palette.Muted)),
            section);
        // On narrow/scaled windows preserve clickable controls and omit the optional
        // middle status instead of drawing it over the version or friend button.
        if (centerLeft > titleLeft + ImGui.CalcTextSize(title).X + ImGui.CalcTextSize(sectionLabel).X + 24 &&
            centerLeft + centerSize.X < versionLeft - 8)
        {
            var labelLeft = centerLeft;
            if (gauge)
                labelLeft += UltimateSkins.DrawStatusGauge(drawList, new(centerLeft, screenStart.Y), height, centerRunning == true, ultimate!, chromeScale, ImGui.GetTime()) + 7 * chromeScale;
            if (DactTheme.Palette.Vapor) Plate(centerLeft, centerLeft + centerSize.X);
            drawList.AddText(new Vector2(labelLeft, textTop), ImGui.GetColorU32(gauge ? DactTheme.Palette.Text : DactTheme.Foreground(centerColor)), centerLabel);
        }
        drawList.AddText(
            new Vector2(
                versionLeft,
                textTop),
            ImGui.GetColorU32(DactTheme.Tone(new Vector4(0.62f, 0.66f, 0.71f, 1), DactTheme.Palette.Muted)),
            versionLabel);

        // Give discoveries their own hit targets so a logo click never starts
        // dragging the window. Other windows keep the existing full-width handle.
        var dragLeft = logoAction is null ? 0 : horizontalPadding + logoSize + 5;
        var dragRight = versionAction is null ? actionRight - trailingWidth : versionLeft - screenStart.X - 4;
        ImGui.SetCursorPos(start + new Vector2(dragLeft, 0));
        ImGui.InvisibleButton(
            $"branded-window-drag-handle##{id}",
            new Vector2(Math.Max(1, dragRight - dragLeft), height));
        drag.HandleItem();
        if (logoAction is not null)
        {
            ImGui.SetCursorScreenPos(new Vector2(logoLeft, logoTop));
            if (ImGui.InvisibleButton($"logo-discovery##{id}", new Vector2(logoSize))) logoAction();
        }
        if (versionAction is not null)
        {
            ImGui.SetCursorScreenPos(new Vector2(versionLeft, screenStart.Y));
            if (ImGui.InvisibleButton($"version-discovery##{id}", new Vector2(versionSize.X, height))) versionAction();
        }

        var closeRequested = false;
        var actionButtonOffsetY = (height - actionButtonSize) * 0.5f;
        if (statusWidth > 0 && statusAction is not null)
        {
            ImGui.SetCursorPos(new Vector2(
                start.X + actionRight -
                (showCloseButton ? actionButtonSize : 0) -
                helpWidth -
                (showCloseButton && helpWidth > 0 ? helpCloseGap : 0) -
                statusTrailingGap -
                friendsWidth - friendsGap -
                statusWidth,
                start.Y + actionButtonOffsetY));
            DactTheme.PushStyleColor(ImGuiCol.Button, new Vector4(0.055f, 0.12f, 0.16f, 0.88f));
            DactTheme.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.12f, 0.29f, 0.38f, 0.96f));
            DactTheme.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.16f, 0.39f, 0.50f, 1));
            DactTheme.PushStyleColor(ImGuiCol.Text, statusColor ?? NavigationText);
            DactTheme.PlainButtonDepth++;
            try
            {
                if (DactTheme.Button(
                        $"{statusLabel}##status-{id}",
                        new Vector2(statusWidth, actionButtonSize)))
                {
                    statusAction();
                }
            }
            finally { DactTheme.PlainButtonDepth--; }
            ImGui.PopStyleColor(4);
            if (!string.IsNullOrWhiteSpace(statusTooltip) && ImGui.IsItemHovered())
            {
                DactUi.Tooltip(statusTooltip);
            }
        }
        if (friendsAction is not null)
        {
            ImGui.SetCursorPos(new Vector2(start.X + actionRight -
                (showCloseButton ? actionButtonSize : 0) - helpWidth -
                (showCloseButton && helpWidth > 0 ? helpCloseGap : 0) - friendsWidth - statusTrailingGap,
                start.Y + actionButtonOffsetY));
            var buttonStart = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"friends-{id}", new Vector2(friendsWidth, actionButtonSize))) friendsAction();
            drawList.AddRectFilled(buttonStart, buttonStart + new Vector2(friendsWidth, actionButtonSize),
                ImGui.GetColorU32(ImGui.IsItemHovered() ? NavigationHover : DactTheme.Tone(new Vector4(0.055f, 0.12f, 0.16f, 0.88f), DactTheme.Palette.Raised)), 5);
            FriendsGlyph.Draw(drawList, buttonStart + new Vector2(4, 3), 21, ImGui.GetColorU32(NavigationAccent));
            drawList.AddText(buttonStart + new Vector2(28, (actionButtonSize - ImGui.GetTextLineHeight()) / 2),
                ImGui.GetColorU32(DactTheme.Palette.Text), Math.Max(0, onlineFriends).ToString());
            if (friendsUnread) drawList.AddCircleFilled(buttonStart + new Vector2(friendsWidth - 2, 3), 3.5f, ImGui.GetColorU32(new Vector4(1, .3f, .3f, 1)));
            if (ImGui.IsItemHovered()) DactUi.Tooltip(text?.Format(
                $"好友 · {Math.Max(0, onlineFriends)} 人在线{(friendsUnread ? " · 有未读消息" : "")}",
                $"Friends · {Math.Max(0, onlineFriends)} online{(friendsUnread ? text.Get(" · 有未读消息", " · Unread messages") : "")}")
                ?? $"好友 · {Math.Max(0, onlineFriends)} 人在线");
        }
        if (helpAction is not null)
        {
            ImGui.SetCursorPos(new Vector2(
                start.X + actionRight -
                (showCloseButton ? actionButtonSize + helpCloseGap : 0) -
                helpWidth,
                start.Y + actionButtonOffsetY));
            DactTheme.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            DactTheme.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.14f, 0.34f, 0.46f, 0.82f));
            DactTheme.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.18f, 0.45f, 0.60f, 1));
            if (DactTheme.IconButton($"help-{id}", GameSkinIcon.Help, "help", new Vector2(actionButtonSize, actionButtonSize)))
            {
                helpAction();
            }
            ImGui.PopStyleColor(3);
            if (!string.IsNullOrWhiteSpace(helpTooltip) && ImGui.IsItemHovered())
            {
                DactUi.Tooltip(helpTooltip);
            }
        }
        if (showCloseButton)
        {
            ImGui.SetCursorPos(new Vector2(
                start.X + actionRight - actionButtonSize,
                start.Y + actionButtonOffsetY));
            DactTheme.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            DactTheme.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.56f, 0.16f, 0.16f, 0.88f));
            DactTheme.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.72f, 0.20f, 0.20f, 1));
            closeRequested = DactTheme.IconButton(
                $"close-{id}", GameSkinIcon.Close, "close",
                new Vector2(actionButtonSize, actionButtonSize));
            if (ImGui.IsItemHovered()) DactUi.Tooltip(text?.Get("关闭窗口", "Close window") ?? "关闭窗口 / Close window");
            ImGui.PopStyleColor(3);
        }
        ImGui.SetCursorPos(new Vector2(start.X, start.Y + height + 6));
        return closeRequested;
    }

    // The skin's title strip behind a 1.0 header that runs to the window edges (主窗口). The other
    // windows follow 运行状态: a plain header on the window itself.
    internal static void DrawHeaderBackdrop(ImDrawListPtr draw, Vector2 windowMin, float width, float height, float s)
    {
        var ultimate = DactTheme.Palette.Ultimate;
        if (ultimate is not null)
        {
            // The nameplate's title strip and band run edge to edge under the header.
            var windowMax = windowMin + ImGui.GetWindowSize();
            var rounding = ImGui.GetStyle().WindowRounding;
            draw.PushClipRect(windowMin, windowMax, false);
            UltimateSkins.DrawTitle(draw, windowMin, new Vector2(windowMax.X, windowMin.Y + height), rounding, ultimate);
            UltimateSkins.DrawBand(draw, new Vector2(windowMin.X, windowMin.Y + height), new Vector2(windowMax.X, windowMin.Y + height + 6 * s), ultimate, s);
            draw.AddRect(windowMin, windowMax, ImGui.GetColorU32(ultimate.Frame), rounding);
            draw.PopClipRect();
        }
        else if (DactTheme.Palette.Knit)
        {
            var titleEnd = new Vector2(windowMin.X + width, windowMin.Y + height);
            draw.PushClipRect(windowMin, titleEnd + new Vector2(0, 6 * s), false);
            KnitSkin.DrawTitle(draw, windowMin, titleEnd);
            KnitSkin.DrawCable(draw, windowMin.X, titleEnd.X, titleEnd.Y, s);
            draw.PopClipRect();
        }
        else if (DactTheme.Palette.Vapor)
            VaporMacSkin.DrawTitleBar(draw, windowMin, width, height, s);
        else if (DactTheme.Palette.Glass)
            DactTheme.DrawGlassSurface(draw, windowMin + new Vector2(6 * s), new Vector2(windowMin.X + width - 6 * s, windowMin.Y + height - 4 * s), 12 * s, DactTheme.Palette.Raised);
    }

    public static int DrawNavigationRail(
        string id,
        IReadOnlyList<string> labels,
        int selectedIndex,
        float height = 38,
        int notificationIndex = -1)
    {
        if (labels.Count == 0)
        {
            return selectedIndex;
        }

        selectedIndex = Math.Clamp(selectedIndex, 0, labels.Count - 1);
        var localStart = ImGui.GetCursorPos();
        var screenStart = ImGui.GetCursorScreenPos();
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X);
        var segmentWidth = width / labels.Count;
        var screenEnd = screenStart + new Vector2(width, height);
        var drawList = ImGui.GetWindowDrawList();
        var ultimate = DactTheme.Palette.Ultimate;
        var railScale = Math.Max(.75f, ImGui.GetFontSize() / 17f);

        if (ultimate is not null)
        {
            drawList.AddRectFilled(screenStart, screenEnd, ImGui.GetColorU32(ultimate.Groove), 6);
            drawList.AddRect(screenStart, screenEnd, ImGui.GetColorU32(ultimate.Line), 6);
        }
        else if (DactTheme.Palette.Glass)
            DactTheme.DrawGlassSurface(drawList, screenStart, screenEnd, height * .5f, DactTheme.Palette.Raised);
        else if (!DactTheme.Palette.Light) drawList.AddRectFilled(
            screenStart,
            screenEnd,
            ImGui.GetColorU32(DactTheme.Palette.Knit ? KnitSkin.Well : NavyRaised),
            7);

        if (!NavigationIndicatorPositions.TryGetValue(id, out var indicatorPosition))
        {
            indicatorPosition = selectedIndex;
        }

        indicatorPosition = AdvanceNavigationIndicator(
            indicatorPosition,
            selectedIndex,
            ImGui.GetIO().DeltaTime);
        NavigationIndicatorPositions[id] = indicatorPosition;

        var indicatorMin = new Vector2(screenStart.X + (segmentWidth * indicatorPosition), screenStart.Y);
        var indicatorMax = indicatorMin + new Vector2(segmentWidth, height);
        // Ultimate tabs each carry their own mark instead of one sliding indicator.
        if (ultimate is null && DactTheme.Palette.Glass)
            DactTheme.DrawGlassSurface(drawList, indicatorMin + new Vector2(2, 1), indicatorMax - new Vector2(2, 1), height * .5f,
                DactTheme.Palette.Raised, true);
        else if (DactTheme.Palette.Knit)
            KnitSkin.DrawSegments(drawList, ImGui.GetID(id), screenStart, screenEnd - screenStart, 2,
                labels.Select((_, index) => segmentWidth * index + 2).ToArray(), labels.Select(_ => segmentWidth - 4).ToArray(), selectedIndex, railScale);
        else if (DactTheme.Palette.Vapor)
            VaporMacSkin.DrawSegmented(drawList, ImGui.GetID(id), screenStart, screenEnd - screenStart,
                labels.Select((_, index) => segmentWidth * index + 2).ToArray(), labels.Select(_ => segmentWidth - 4).ToArray(), selectedIndex, railScale);
        else if (ultimate is null && !DactTheme.Palette.Light) drawList.AddRectFilled(
            indicatorMin,
            indicatorMax,
            ImGui.GetColorU32(NavigationSelected),
            6);
        if (ultimate is null && !DactTheme.Palette.Light && !DactTheme.Palette.Glass && !DactTheme.Palette.Knit && !DactTheme.Palette.Vapor) drawList.AddRectFilled(
            new Vector2(indicatorMin.X + 8, indicatorMax.Y - 2),
            new Vector2(indicatorMax.X - 8, indicatorMax.Y),
            ImGui.GetColorU32(NavigationAccent),
            1);

        var clickedIndex = selectedIndex;
        for (var index = 0; index < labels.Count; index++)
        {
            var itemMin = new Vector2(screenStart.X + (segmentWidth * index), screenStart.Y);
            ImGui.SetCursorScreenPos(itemMin);
            ImGui.InvisibleButton($"navigation-segment-{index}##{id}", new Vector2(segmentWidth, height));
            var texturedTab = false;
            if (DactTheme.Palette.Light)
            {
                // Preserve a generous hit area while matching the game's compact
                // tab proportions; this also scales with the user's text size.
                var tabHeight = Math.Min(height - 6, ImGui.GetTextLineHeight() + 9);
                var tabTop = (height - tabHeight) * .5f;
                texturedTab = DactTheme.DrawGameTab(drawList, itemMin + new Vector2(1, tabTop),
                    itemMin + new Vector2(segmentWidth - 2, tabTop + tabHeight), index == selectedIndex, ImGui.IsItemHovered());
            }
            else if (ultimate is not null)
            {
                if (index == selectedIndex)
                    drawList.AddRectFilledMultiColor(itemMin + new Vector2(2, 2), itemMin + new Vector2(segmentWidth - 2, height - 2),
                        ImGui.GetColorU32(DactTheme.Palette.Gold with { W = .09f }), ImGui.GetColorU32(DactTheme.Palette.Gold with { W = .09f }),
                        ImGui.GetColorU32(DactTheme.Palette.Gold with { W = 0 }), ImGui.GetColorU32(DactTheme.Palette.Gold with { W = 0 }));
            }
            else if (ImGui.IsItemHovered() && !(DactTheme.Palette.Knit && index == selectedIndex))
            {
                drawList.AddRectFilled(
                    itemMin,
                    itemMin + new Vector2(segmentWidth, height),
                    ImGui.GetColorU32(NavigationHover),
                    6);
            }

            if (ImGui.IsItemClicked())
            {
                clickedIndex = index;
            }

            // Translations and larger fonts can exceed an equal-width tab. Keep
            // its click target and full tooltip while clipping at grapheme edges.
            var caption = FriendsMessagePreview.Ellipsize(labels[index], Math.Max(0, segmentWidth - 16), value => ImGui.CalcTextSize(value).X);
            if (caption != labels[index] && ImGui.IsItemHovered()) DactUi.Tooltip(labels[index]);
            var labelSize = ImGui.CalcTextSize(caption);
            var labelPosition = texturedTab
                ? DactTheme.CenteredTextPosition(caption, itemMin, itemMin + new Vector2(segmentWidth, height - 2))
                : new Vector2(
                    itemMin.X + ((segmentWidth - labelSize.X) * 0.5f),
                    itemMin.Y + ((height - labelSize.Y) * 0.5f));
            if (ultimate is not null)
            {
                // Label and mark are centred together; small rails tighten the gap first.
                var markHeight = UltimateSkins.TabMarkHeight(railScale);
                var gap = Math.Clamp(height - labelSize.Y - markHeight - 4, 1, 6 * railScale);
                var top = itemMin.Y + (height - labelSize.Y - gap - markHeight) * .5f;
                labelPosition.Y = top;
                UltimateSkins.DrawTabMark(drawList, new(itemMin.X + segmentWidth * .5f, top + labelSize.Y + gap + markHeight * .5f),
                    index == selectedIndex, ImGui.IsItemHovered(), ultimate, railScale);
            }
            drawList.AddText(
                labelPosition,
                ImGui.GetColorU32(texturedTab
                    ? Vector4.One
                    : ultimate is not null
                        ? index == selectedIndex || ImGui.IsItemHovered() ? DactTheme.Palette.Text : DactTheme.Palette.Muted
                        : index == selectedIndex ? DactTheme.Palette.Knit ? DactTheme.Palette.Text : DactTheme.Foreground(NavigationAccent) : NavigationText),
                caption);
            if (index == notificationIndex)
            {
                var scale = Math.Max(.75f, ImGui.GetFontSize() / 17f);
                drawList.AddCircleFilled(itemMin + new Vector2(segmentWidth - 6 * scale, 6 * scale), 3 * scale,
                    ImGui.GetColorU32(new Vector4(1, .3f, .3f, 1)));
            }
        }

        ImGui.SetCursorPos(new Vector2(localStart.X, localStart.Y + height));
        return clickedIndex;
    }

    internal static float AdvanceNavigationIndicator(float current, float target, float deltaTime)
    {
        if (deltaTime <= 0 || Math.Abs(target - current) < 0.001f)
        {
            return target;
        }

        const float response = 18;
        var progress = 1 - MathF.Exp(-response * deltaTime);
        var next = current + ((target - current) * progress);
        return Math.Abs(target - next) < 0.001f ? target : next;
    }

    public static bool BeginGoldCard(
        string id,
        float height,
        bool allowScrolling = true)
    {
        var glass = DactTheme.Palette.Glass;
        var parentDraw = ImGui.GetWindowDrawList();
        var parentClipMin = parentDraw.GetClipRectMin();
        var parentClipMax = parentDraw.GetClipRectMax();
        var ultimate = DactTheme.Palette.Ultimate;
        if (ultimate is not null)
        {
            // Cards are slightly lighter than the page so they read as panels on the plate.
            ImGui.PushStyleColor(ImGuiCol.ChildBg, ultimate.Panel);
            ImGui.PushStyleColor(ImGuiCol.Border, ultimate.Frame with { W = .62f });
        }
        else
        {
            DactTheme.PushStyleColor(ImGuiCol.ChildBg, GoldCardBackground);
            DactTheme.PushStyleColor(ImGuiCol.Border, GoldCardBorder);
        }
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, ultimate is null ? 8 : 6);
        var flags = allowScrolling
            ? ImGuiWindowFlags.None
            : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        // Glass owns the card's fill and rim. A native child background/border
        // underneath would be sampled again and turn it into a white box.
        if (glass) flags |= ImGuiWindowFlags.NoBackground;
        var visible = ImGui.BeginChild(id, new Vector2(-1, height), true, flags);
        if (visible && glass)
        {
            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            // BeginChild clips content inside the border. Paint the complete
            // rounded rim within the parent's clip, then restore content clipping.
            draw.PushClipRect(Vector2.Max(min, parentClipMin), Vector2.Min(max, parentClipMax), false);
            DactTheme.DrawGlassSurface(draw, min, max, 8, DactTheme.Palette.Raised);
            draw.PopClipRect();
        }
        if (visible && DactTheme.Palette.Knit)
        {
            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            draw.PushClipRect(Vector2.Max(min, parentClipMin), Vector2.Min(max, parentClipMax), false);
            KnitSkin.DrawStitches(draw, min, max, Math.Max(.75f, ImGui.GetFontSize() / 17f));
            draw.PopClipRect();
        }
        if (visible && DactTheme.Palette.Vapor)
        {
            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            draw.PushClipRect(Vector2.Max(min, parentClipMin), Vector2.Min(max, parentClipMax), false);
            VaporMacSkin.DrawCardOverlay(draw, min, max, titled: true, Math.Max(.75f, ImGui.GetFontSize() / 17f));
            draw.PopClipRect();
        }
        if (visible && ultimate is not null)
        {
            // The mark sits on the left rim at the title line, outside the child's own clip.
            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            draw.PushClipRect(parentClipMin, parentClipMax, false);
            UltimateSkins.DrawCardMark(draw, new(min.X + .5f, min.Y + ImGui.GetStyle().WindowPadding.Y + ImGui.GetTextLineHeight() * .5f),
                Math.Max(.75f, ImGui.GetFontSize() / 17f), ultimate);
            draw.PopClipRect();
        }
        return visible;
    }

    public static void EndGoldCard()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(2);
    }
}
