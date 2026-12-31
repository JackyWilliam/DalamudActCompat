using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 设置 / 外观与皮肤 (tools/ui-redesign/screens.js skinManager): skins in groups of small cards on
// the left, the previewed skin with 返回 and 应用 side by side under it on the right.
internal sealed class SkinSettingsPanel
{
    // Design pixels. Three columns make the design's 372 px list; the gutter holds its scrollbar.
    private const float TileWidth = 116, TileGap = 8, Gutter = 8, ColumnGap = 14, DetailMinimum = 240;

    private bool revealPreview;

    public bool IsOpen { get; private set; }
    internal string PreviewSkinId { get; private set; } = SkinCatalog.Default;

    public void Open(UiSkinSettings settings, CloudClientSnapshot account)
    {
        // Browsing is transient: leaving must not apply a highlighted skin.
        PreviewSkinId = ActiveSkin(settings, account);
        IsOpen = true;
        revealPreview = true;
    }
    public void Close() => IsOpen = false;

    private static bool SignedIn(CloudClientSnapshot account) => account.IsSignedIn && account.ActiveBan is null;
    private static string ActiveSkin(UiSkinSettings settings, CloudClientSnapshot account)
        => SkinCatalog.Resolve(settings, SignedIn(account), account.Sponsor?.Tier ?? 0);
    private static bool Available(SkinDefinition skin, UiSkinSettings settings, CloudClientSnapshot account)
        => SkinCatalog.IsAvailable(skin.Id, settings, SignedIn(account), account.Sponsor?.Tier ?? 0);
    private static bool Discovered(SkinDefinition skin, UiSkinSettings settings)
        => !skin.EasterEgg || settings.UnlockedEasterEggs.Contains(skin.Id);
    private static string Name(SkinDefinition skin, UiSkinSettings settings, UiText text)
        => Discovered(skin, settings) ? text.Get(skin.ChineseName, skin.EnglishName) : text.Get("神秘配色", "Mystery palette");

    // 1.0 外观与皮肤 card: preview, current skin, short hint, 管理皮肤.
    public void DrawCard(UiSkinSettings settings, CloudClientSnapshot account, UiText text)
    {
        var s = DactUi.S;
        DactUi.BeginCard("settings-appearance", text.Get("外观与皮肤", "Appearance & skins"));
        var current = SkinCatalog.All.First(skin => skin.Id == ActiveSkin(settings, account));
        var start = ImGui.GetCursorScreenPos();
        SkinThumbnail.Draw(ImGui.GetWindowDrawList(), current.Id, start, new Vector2(118, 74) * s);
        ImGui.SetCursorScreenPos(start + new Vector2(132 * s, 0));
        ImGui.BeginGroup();
        using (DactUi.Gap(6))
        {
            DactUi.Text(text.Format($"当前：{current.ChineseName}", $"Current: {text.Get(current.ChineseName, current.EnglishName)}"));
            DactUi.Wrapped(text.Get("预览皮肤、查看权益与探索配色。", "Preview skins, benefits and discoveries."), DactUi.HintColor,
                DactFonts.Small, ImGui.GetContentRegionAvail().X);
            if (DactUi.Button(text.Get("管理皮肤", "Manage skins") + "##manage-skins", icon: "palette")) Open(settings, account);
        }
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(new Vector2(start.X, Math.Max(ImGui.GetItemRectMax().Y, start.Y + 74 * s) + 12 * s));
        DactUi.EndCard();
    }

    // True when a skin was applied and the settings need saving.
    public bool Draw(UiSkinSettings settings, CloudClientSnapshot account, UiText text, Action refresh,
        Action discoverPalette, Action discoverGlass, Action discoverObsidian)
    {
        if (!IsOpen) return false;
        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) &&
            !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel) &&
            !ImGui.GetIO().WantTextInput && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            Close();
            return false;
        }

        var s = DactUi.S;
        DrawHeader(text, discoverPalette, discoverGlass, discoverObsidian);
        // The page itself does not scroll: the list and the description do, so 返回 and 应用 stay
        // reachable when the window is small or the font is large.
        var area = ImGui.GetContentRegionAvail();
        var columns = area.X >= (ListWidth(3) + ColumnGap + DetailMinimum) * s ? 3
            : area.X >= (ListWidth(2) + ColumnGap + DetailMinimum) * s ? 2 : 0;
        if (columns > 0)
        {
            DrawCatalogue(settings, account, text, columns, area.Y);
            ImGui.SameLine(0, ColumnGap * s);
        }
        else DrawPicker(settings, account, text);
        return DrawDetail(settings, account, text, refresh, compact: columns == 0);
    }

    private static float ListWidth(int columns) => columns * TileWidth + (columns - 1) * TileGap + Gutter;

    // DactUi.PageHeader's layout, with the title and both halves of the description as separate
    // click targets: each hides one of the discoverable palettes.
    private void DrawHeader(UiText text, Action discoverPalette, Action discoverGlass, Action discoverObsidian)
    {
        var s = DactUi.S;
        var start = ImGui.GetCursorPos();
        var textWidth = ImGui.GetContentRegionAvail().X;
        var title = text.Get("外观与皮肤", "Appearance & skins");
        using (DactFonts.Push(DactFonts.Title)) title = DactUi.Fit(title, textWidth);
        var breadcrumb = text.Get("设置 / 外观与皮肤", "Settings / Appearance & skins");
        var hint = text.Get("点击卡片预览，应用后自动保存。", "Select a card to preview. Applying saves your choice.");
        using (DactUi.Gap(2))
        {
            if (TextTarget(title, DactTheme.Palette.Text, DactFonts.Title, 24 * s)) discoverPalette();
            if (TextTarget(breadcrumb, DactUi.HintColor, DactFonts.Small, 16 * s)) discoverGlass();
            const string separator = " · ";
            if (DactUi.TextWidth(breadcrumb + separator + hint, DactFonts.Small) <= textWidth)
            {
                ImGui.SameLine(0, 0);
                if (TextTarget(separator + hint, DactUi.HintColor, DactFonts.Small, 16 * s)) discoverObsidian();
            }
            else
            {
                IReadOnlyList<string> lines;
                using (DactFonts.Push(DactFonts.Small)) lines = DactUi.WrapLines(hint, textWidth);
                using (DactUi.Gap(0))
                    foreach (var line in lines)
                        if (TextTarget(line, DactUi.HintColor, DactFonts.Small, 16 * s)) discoverObsidian();
            }
        }
        var bottom = ImGui.GetItemRectMax().Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY();
        ImGui.SetCursorPos(new Vector2(start.X, bottom + 14 * s));
    }

    private static bool TextTarget(string value, Vector4 color, int size, float height)
    {
        var min = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(DactUi.TextWidth(value, size), height));
        DactUi.DrawText(ImGui.GetWindowDrawList(), min, height, value, color, size);
        return ImGui.IsItemClicked();
    }

    private void DrawCatalogue(UiSkinSettings settings, CloudClientSnapshot account, UiText text, int columns, float height)
    {
        var s = DactUi.S;
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 5 * s);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        if (ImGui.BeginChild("skin-catalogue", new Vector2(ListWidth(columns) * s, height), false))
        {
            if (DactTheme.Palette.Knit) KnitSkin.DrawScrollbar();
            else if (DactTheme.Palette.Vapor) VaporMacSkin.DrawScrollbar();
            var active = ActiveSkin(settings, account);
            var origin = ImGui.GetCursorPos();
            var tile = new Vector2(TileWidth * s, TileHeight * s);
            var y = origin.Y;
            foreach (var (label, skins) in Groups(settings, text))
            {
                if (y > origin.Y) y += ColumnGap * s;
                ImGui.SetCursorPos(new Vector2(origin.X, y));
                TextTarget(label, DactTheme.Palette.Muted, DactFonts.Small, 16 * s);
                y += (16 + TileGap) * s;
                for (var i = 0; i < skins.Length; i++)
                {
                    ImGui.SetCursorPos(new Vector2(origin.X + i % columns * (TileWidth + TileGap) * s, y + i / columns * (TileHeight + TileGap) * s));
                    DrawTile(skins[i], settings, account, text, tile, active);
                }
                var rows = (skins.Length + columns - 1) / columns;
                y += (rows * (TileHeight + TileGap) - TileGap) * s;
            }
            revealPreview = false;
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    // Padding 6, thumbnail, name (16) and status (14) with 3 px between them.
    private const float TilePadding = 6, ThumbnailWidth = TileWidth - TilePadding * 2,
        TileHeight = TilePadding * 2 + ThumbnailWidth / SkinThumbnail.Aspect + 3 + 16 + 3 + 14;

    // 节日限定 appears with the first gift; without one there is nothing to see or to wait for.
    internal static IEnumerable<(string Label, SkinDefinition[] Skins)> Groups(UiSkinSettings settings, UiText text) =>
        new (string Label, SkinDefinition[] Skins)[]
    {
        (text.Get("基础", "Basics"), SkinCatalog.All.Where(skin => !skin.EasterEgg && !skin.Ultimate && !skin.Seasonal && !skin.Almond).ToArray()),
        (text.Get("节日限定", "Seasonal"), SkinCatalog.All.Where(skin => skin.Seasonal && SkinCatalog.IsListed(skin, settings)).ToArray()),
        (text.Get("联动", "Collaborations"), SkinCatalog.All.Where(skin => skin.Almond).ToArray()),
        (text.Get("探索配色", "Discoveries"), SkinCatalog.All.Where(skin => skin.EasterEgg).ToArray()),
        (text.Get("绝境战", "Ultimates"), SkinCatalog.All.Where(skin => skin.Ultimate).ToArray()),
    }.Where(group => group.Skins.Length > 0);

    private void DrawTile(SkinDefinition skin, UiSkinSettings settings, CloudClientSnapshot account, UiText text, Vector2 size, string active)
    {
        var s = DactUi.S;
        ImGui.PushID(skin.Id);
        if (ImGui.InvisibleButton("skin-card", size)) PreviewSkinId = skin.Id;
        var id = ImGuiP.GetItemID();
        ImGui.PopID();
        var selected = PreviewSkinId == skin.Id;
        // Opening on a skin further down the list shows its card, not just its preview.
        if (selected && revealPreview) ImGui.SetScrollHereY();
        if (!ImGui.IsItemVisible()) return;
        var min = ImGui.GetItemRectMin();
        var hovered = ImGui.IsItemHovered();
        var palette = DactTheme.Palette;
        var draw = ImGui.GetWindowDrawList();
        var fill = DactMotion.Color(id, selected || hovered ? palette.Hover : palette.Raised, DactMotion.Fast);
        if (palette.Knit) KnitSkin.DrawPatchShadow(draw, min, min + size, s);
        else if (palette.Vapor) VaporMacSkin.DrawCardShadow(draw, min, min + size, s);
        if (palette.Vapor)
        {
            VaporMacSkin.DrawBevelRect(draw, min, min + size, raised: true, fillColor: selected ? VaporMacSkin.HeroCardBg : fill, rounding: 2 * s, outerOutline: true, scale: s);
            if (selected)
            {
                draw.AddRectFilledMultiColor(min + new Vector2(MathF.Max(1, MathF.Floor(s))),
                    new Vector2(min.X + size.X - MathF.Max(1, MathF.Floor(s)), min.Y + MathF.Max(2, 2.5f * s)),
                    DactUi.U32(VaporMacSkin.TitleGradLeft), DactUi.U32(VaporMacSkin.TitleGradRight),
                    DactUi.U32(VaporMacSkin.TitleGradRight), DactUi.U32(VaporMacSkin.TitleGradLeft));
                draw.AddRect(min + new Vector2(.5f), min + size - new Vector2(.5f), DactUi.U32(VaporMacSkin.BreathingNeon(0f, 1.8f)), 2 * s,
                    ImDrawFlags.None, Math.Max(1, s) * 1.5f);
            }
            else if (hovered)
                VaporMacSkin.DrawHoverShimmer(draw, min + new Vector2(1), min + size - new Vector2(1), 0.7f, false, s);
        }
        else
        {
            draw.AddRectFilled(min, min + size, DactUi.U32(fill), 8 * s);
            // Drawn inside the tile, so the list's edge never cuts the outline of the outer cards.
            if (palette.Knit) KnitSkin.DrawStitches(draw, min, min + size, s, selected);
            else draw.AddRect(min + new Vector2(.5f), min + size - new Vector2(.5f), DactUi.U32(selected ? palette.Accent : DactUi.CardBorder), 8 * s,
                ImDrawFlags.None, Math.Max(1, s) * (selected ? 1.5f : 1));
        }
        DactUi.FocusRing(min + new Vector2(2 * s), min + size - new Vector2(2 * s), 6);

        var at = min + new Vector2(TilePadding * s);
        var thumbnail = new Vector2(ThumbnailWidth, ThumbnailWidth / SkinThumbnail.Aspect) * s;
        SkinThumbnail.Draw(draw, Discovered(skin, settings) ? skin.Id : null, at, thumbnail);
        var name = Name(skin, settings, text);
        var status = active == skin.Id ? text.Get("● 正在使用", "● In use")
            : Available(skin, settings, account) ? text.Get("已解锁", "Unlocked")
            : skin.Ultimate ? text.Get("通关任意绝境战解锁", "Clear any ultimate to unlock")
            : skin.Almond ? text.Get("启用杏仁系插件", "Almond plugin")
            : skin.EasterEgg ? text.Get("等待发现", "Undiscovered") : text.Format($"赞助 {skin.SponsorTier} 级解锁", $"Sponsor tier {skin.SponsorTier}");
        string shownName, shownStatus;
        using (DactFonts.Push(DactFonts.Small)) shownName = DactUi.Fit(name, thumbnail.X);
        using (DactFonts.Push(DactFonts.Tiny)) shownStatus = DactUi.Fit(status, thumbnail.X);
        at.Y += thumbnail.Y + 3 * s;
        DactUi.DrawText(draw, at, 16 * s, shownName, palette.Text, DactFonts.Small);
        DactUi.DrawText(draw, at + new Vector2(0, 19 * s), 14 * s, shownStatus, active == skin.Id ? palette.Accent : palette.Muted, DactFonts.Tiny);
        if (hovered && (shownName != name || shownStatus != status)) DactUi.Tooltip(name + "\n" + status);
    }

    // Narrow windows and large fonts have no room for the cards beside a preview.
    private void DrawPicker(UiSkinSettings settings, CloudClientSnapshot account, UiText text)
    {
        var top = ImGui.GetCursorPosY();
        var skins = SkinCatalog.All.Where(skin => SkinCatalog.IsListed(skin, settings)).ToArray();
        var labels = skins.Select(skin => Name(skin, settings, text) +
            (Available(skin, settings, account) ? "" : text.Get(" · 未解锁", " · Locked"))).ToArray();
        var index = skins.TakeWhile(skin => skin.Id != PreviewSkinId).Count();
        if (DactUi.Select("compact-skin-picker", labels, ref index)) PreviewSkinId = skins[index].Id;
        ImGui.SetCursorPosY(top + 40 * DactUi.S);
    }

    private bool DrawDetail(UiSkinSettings settings, CloudClientSnapshot account, UiText text, Action refresh, bool compact)
    {
        var s = DactUi.S;
        var skin = SkinCatalog.All.First(item => item.Id == PreviewSkinId);
        var active = ActiveSkin(settings, account) == skin.Id;
        var available = Available(skin, settings, account);
        var discovered = Discovered(skin, settings);
        var applied = false;
        var padding = compact ? 10 : 14;
        if (DactUi.BeginPanel("skin-detail", new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetContentRegionAvail().Y), padding, compact ? 8 : 12,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            var gap = ImGui.GetStyle().ItemSpacing.Y;
            var left = ImGui.GetCursorPosX();
            var inner = ImGui.GetContentRegionAvail();
            var bottom = ImGui.GetCursorPosY() + inner.Y;
            // The picker above already names the skin in a narrow window.
            if (!compact)
                DactUi.CardTitleRow(Name(skin, settings, text), () => DactUi.Pill(
                    active ? text.Get("正在使用", "In use") : available ? text.Get("已解锁", "Unlocked")
                        : discovered ? text.Get("未解锁", "Not unlocked") : text.Get("等待发现", "Undiscovered"),
                    available ? PillTone.Ok : PillTone.Off));

            var footer = !discovered ? text.Get("继续探索客户端，揭晓这款配色。", "Explore the client to reveal this palette.")
                : !available ? text.Get("此皮肤尚未解锁，可以预览。", "Locked skins can be previewed.")
                : active ? text.Get("当前外观已保存。", "Your current look is saved.")
                : text.Get("当前仅预览；点击应用后保存。", "Preview only. Apply to save.");
            var apply = text.Get("应用皮肤", "Apply skin");
            var inUse = text.Get("正在使用", "In use");
            // One width for both captions, so the button does not jump while browsing.
            var applyWidth = Math.Max(DactUi.ButtonWidth(apply, ButtonKind.Primary), DactUi.ButtonWidth(inUse, ButtonKind.Primary));
            // 返回 and 应用 sit side by side: users look for both in the same place. The gap stays
            // constant and 返回 is the one shortened when a long translation leaves no room.
            var back = text.Get("返回设置", "Back to settings");
            var backWidth = Math.Min(DactUi.ButtonWidth(back), inner.X - applyWidth - 8 * s);
            back = DactUi.Fit(back, backWidth - 28 * s);
            var actionsWidth = backWidth + 8 * s + applyWidth;
            // Too little room beside the buttons would break the hint into a column of single words.
            var hintAbove = inner.X - actionsWidth - 12 * s < 130 * s;
            var footerWidth = hintAbove ? inner.X : inner.X - actionsWidth - 12 * s;
            int footerLines;
            using (DactFonts.Push(DactFonts.Small)) footerLines = DactUi.WrapLines(footer, footerWidth).Count;
            var footerText = footerLines * 16 * s;
            var footerHeight = hintAbove ? footerText + 6 * s + 30 * s : Math.Max(30 * s, footerText);
            var footerTop = bottom - footerHeight - gap - Math.Max(1, s);

            // Its scrollbar appears in the card's padding, so it never changes the text's width.
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 5 * s);
            if (ImGui.BeginChild("skin-detail-body", new Vector2(inner.X + (padding - 4) * s, Math.Max(1, footerTop - gap - ImGui.GetCursorPosY())), false))
                DrawDescription(skin, settings, account, text, refresh, inner.X, compact);
            ImGui.EndChild();
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();

            ImGui.SetCursorPos(new Vector2(left, footerTop));
            DactUi.Divider();
            var row = bottom - footerHeight;
            ImGui.SetCursorPos(new Vector2(left, hintAbove ? row : row + (footerHeight - footerText) * .5f));
            DactUi.Wrapped(footer, DactUi.HintColor, DactFonts.Small, footerWidth);
            var buttons = hintAbove ? bottom - 30 * s : row + (footerHeight - 30 * s) * .5f;
            ImGui.SetCursorPos(new Vector2(left + inner.X - actionsWidth, buttons));
            if (DactUi.Button(back + "##skin-back", width: backWidth)) Close();
            ImGui.SetCursorPos(new Vector2(left + inner.X - applyWidth, buttons));
            if (DactUi.Button((active ? inUse : apply) + "##skin-apply", ButtonKind.Primary, width: applyWidth, disabled: !available || active))
            {
                settings.SelectedSkin = skin.Id;
                applied = true;
            }
        }
        DactUi.EndPanel();
        // Nameplate skins mark a titled card on its left rim, as DactUi.EndCard does.
        if (!compact && DactTheme.Palette.Ultimate is { } plate)
            UltimateSkins.DrawCardMark(ImGui.GetWindowDrawList(), ImGui.GetItemRectMin() + new Vector2(0, (padding + 11) * s), s, plate);
        if (!compact) DactTheme.Palette.Decor?.CardMark?.Draw(ImGui.GetWindowDrawList(), ImGui.GetItemRectMin() + new Vector2(0, (padding + 11) * s), s);
        return applied;
    }

    private static void DrawDescription(SkinDefinition skin, UiSkinSettings settings, CloudClientSnapshot account, UiText text, Action refresh,
        float width, bool compact)
    {
        var s = DactUi.S;
        // Beside the text in a narrow window; otherwise above it, leaving a low window room for the text.
        var preview = compact ? 150 * s
            : Math.Min(Math.Min(width, 520 * s), Math.Max(110 * s, ImGui.GetWindowHeight() * .62f) * SkinThumbnail.Aspect);
        var size = new Vector2(preview, preview / SkinThumbnail.Aspect);
        SkinThumbnail.Draw(ImGui.GetWindowDrawList(), Discovered(skin, settings) ? skin.Id : null, ImGui.GetCursorScreenPos(), size);
        ImGui.Dummy(size);
        if (compact)
        {
            ImGui.SameLine(0, 12 * s);
            width -= preview + 12 * s;
        }
        ImGui.BeginGroup();
        void Hint(string value) => DactUi.Wrapped(value, DactUi.HintColor, DactFonts.Small, width);
        void Unlock(bool unlocked, string value) => DactUi.Wrapped(value, unlocked ? DactTheme.Palette.Accent : DactTheme.Palette.Text, DactFonts.Small, width);
        Hint(Describe(skin, Discovered(skin, settings), text));
        var available = Available(skin, settings, account);
        if (skin.SponsorTier > 0)
        {
            Unlock(available, available
                ? text.Get("当前账号已永久解锁。", "Permanently unlocked for this account.")
                : text.Format($"需要赞助 {skin.SponsorTier} 级。赞助后联系管理员核对账号并开通等级。", $"Requires sponsor tier {skin.SponsorTier}. Contact the administrator after sponsoring to activate your account benefit."));
            if (DactUi.Button(text.Get("刷新权益", "Refresh benefits") + "##skin-refresh", icon: "refresh", disabled: account.IsBusy || !SignedIn(account))) refresh();
        }
        if (skin.Seasonal) Unlock(true, SeasonalSkinTexts.Owned(skin, text));
        if (skin.Almond)
            Unlock(available, available
                ? text.Get("已永久解锁。", "Permanently unlocked.")
                : text.Get("安装并启用任意一款杏仁系插件（AlmondPlugins），登录 DACT 后自动永久解锁。", "Install and enable any plugin from AlmondPlugins. It then unlocks for good while you are signed in to DACT."));
        if (skin.Ultimate)
        {
            Unlock(available, available
                ? text.Get("当前账号已永久解锁。", "Permanently unlocked for this account.")
                : text.Get("登录已通关任意绝境战的角色，即可为当前账号永久解锁全部六款。", "Log in with a character who has cleared any ultimate to permanently unlock all six for this account."));
            if (account.UltimateSkinSyncPending)
                Hint(text.Get("已在本机解锁，正在同步到账号；完成后其他设备也可使用。", "Unlocked on this device. Syncing to your account for use on other devices."));
            if (account.SkinSyncError is not null)
                Hint(text.Get("解锁记录暂未完成同步，将自动重试。", "The unlock has not finished syncing. It will retry automatically."));
        }
        if (ActiveSkin(settings, account) != settings.SelectedSkin)
            Hint(text.Get("原选皮肤暂未获当前账号授权，现使用默认外观。", "Your saved skin is unavailable to this account; the default is active."));
        ImGui.EndGroup();
    }

    private static string Describe(SkinDefinition skin, bool discovered, UiText text) => skin switch
    {
        _ when !discovered => text.Get("继续探索客户端，发现属于你的隐藏配色。", "Keep exploring the client to discover this hidden palette."),
        { Id: SkinCatalog.RainyWindow } => text.Get("灰蓝雨窗，朦胧景色映在水珠里，偶有雨滴沿着玻璃滑落。", "A blue-gray window with a misty view, refracting droplets and slow trails down the glass."),
        { Id: SkinCatalog.LiquidGlass } => text.Get("偏白的半透玻璃与墨色文字，圆润边缘折射流光。", "Milky translucent glass, dark lettering and luminous refractive edges."),
        { Id: SkinCatalog.Obsidian } => text.Get("纯黑底色与灰白细节，让内容安静而清晰。", "Pure black surfaces with quiet, clear grayscale details."),
        { Id: SkinCatalog.StarlightKnit } => text.Get("一件还挂在棒针上的毛衣。侧栏一针一针织满，窗外垂着线团，雪慢慢往下落。灯串亮着，解析器就在运行。",
            "A sweater still on its needle. The sidebar knits itself stitch by stitch, a ball of yarn hangs outside and snow drifts down. While the lights glow, the parser is running."),
        { Id: SkinCatalog.MidnightFireworks } => text.Get("零点的烟花跨着窗口顶边炸开，再落进底下的水面。侧栏的流光一直在走，灯亮着，解析器就在运行。",
            "Midnight fireworks burst across the top of the window and fall into the water below. A light keeps running along the sidebar, and while the lamp glows the parser is running."),
        { Id: SkinCatalog.VaporMac } => text.Get("千禧年 Mac OS 9 铂金浅紫 × 蒸汽波粉青梦核。重绘全套 40 枚复古像素图标与像素徽标，附带落日透视网格、星芒粒子、斜向流光与点击波纹特效。",
            "Y2K Mac OS 9 Platinum lavender meets vaporwave pink & cyan. Redrawn 40 pixel-art icons and pixel logo with pastel horizon grid, starlight sparkles, prism shimmers and click ripples."),
        { Ultimate: true } => text.Get("取自这一绝境战的冒险者铭牌：配色、徽记与按钮，控制中心背后显示铭牌背景。",
            "Drawn from this ultimate's adventurer plate: colors, emblem and buttons, with the plate's backdrop behind the Control Center."),
        { SponsorTier: > 0 } => text.Get("浅色面板，沿用游戏原版标签、按钮和图标。", "Light panels with original game tabs, buttons and icons."),
        { EasterEgg: true } => text.Get("探索所得的配色，保留熟悉的 DACT 布局。", "A discovered palette for the familiar DACT layout."),
        _ => text.Get("熟悉的深色界面，所有用户均可使用。", "The familiar dark interface, available to everyone."),
    };
}
