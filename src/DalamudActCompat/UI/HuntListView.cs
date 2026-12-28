using DactAccount.Protocol;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.HuntIntel;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// The current hunt intel: filter, rows and what to say when there are none. Shared by the 狩猎情报
// page and the small window, so an entry reads the same in both.
// openKills is null where there are no kill times to switch to.
internal sealed class HuntListView(HuntIntelFeature hunts, UiText text, Action saveConfiguration, Action openSettings, Action? openKills = null)
{
    private const int All = 0, Marks = 1, Fates = 2, Engagements = 3, Ready = 4;
    // Under what people have really seen, only as many as leave that in view.
    private const int ReadyPreview = 8;
    private static readonly string[] ReadyKinds = [HuntKind.S, HuntKind.A, HuntKind.Fate];
    private int filter;
    // Which kind the 可刷 page is narrowed to, or null for all of them.
    private string? readyKind;
    private HuntItem[] listed = [];
    private HuntCooldown[] ready = [];
    // The account program cuts a very long list, so there can be more than there are rows.
    private IReadOnlyDictionary<string, int> readyTotals = new Dictionary<string, int>();
    private int readyTotal;
    private (HuntCooldowns?, bool, bool, bool, int, long) readySource;

    public int Count => listed.Length;

    // Call once a frame before drawing. The list only arrives from the account program while
    // something on screen asks for it.
    public void Update()
    {
        hunts.KeepListOpen();
        // Targets this game version does not know have no name to show. A FATE hidden a moment ago is
        // still in the view until the account program has answered.
        listed = hunts.Settings.Enabled ? (hunts.View?.Items ?? []).Where(item => hunts.Text.Name(item) is not null && !hunts.IsHidden(item)).ToArray() : [];
        UpdateReady();
        // Its segment is gone then, and with it the way back.
        if (filter == Ready && ready.Length == 0) filter = All;
        if (readyKind is not null && !readyTotals.ContainsKey(readyKind)) readyKind = null;
    }

    // There can be hundreds, and they only change when the account program sends something or the
    // player chooses something else, so they are not sorted out anew for every frame.
    private void UpdateReady()
    {
        var settings = hunts.Settings;
        var cooldowns = settings is { Enabled: true, Receive: true } ? hunts.View?.Cooldowns : null;
        var source = (cooldowns, settings.ReadyMarks, settings.ReadyRankA, settings.ReadyFates, settings.HiddenFates.Count, settings.HiddenFates.Sum(id => (long)id));
        if (source == readySource) return;
        readySource = source;
        ready = (cooldowns?.Items ?? []).Where(IsShown).ToArray();
        readyTotals = ReadyKinds.Select(kind => (kind, Shown: ready.Count(mark => mark.Kind == kind), All: cooldowns?.Totals.GetValueOrDefault(kind) ?? 0))
            .Where(count => count.Shown > 0).ToDictionary(count => count.kind, count => Math.Max(count.Shown, count.All));
        readyTotal = readyTotals.Values.Sum();
    }

    // A choice changed a moment ago is not in the view yet either.
    private bool IsShown(HuntCooldown mark)
    {
        var item = HuntText.AsItem(mark);
        return hunts.Text.Name(item) is not null && !hunts.IsHidden(item) && mark.Kind switch
        {
            HuntKind.A => hunts.Settings.ReadyRankA,
            HuntKind.Fate => hunts.Settings.ReadyFates,
            _ => hunts.Settings.ReadyMarks,
        };
    }

    public (string Label, PillTone Tone) Status()
    {
        if (!hunts.Settings.Enabled) return (text.Get("已关闭", "Off"), PillTone.Off);
        if (hunts.IsUnsupported) return (text.Get("暂未开放", "Not available yet"), PillTone.Off);
        return hunts.View?.Connection switch
        {
            HuntConnection.Connected => (text.Get("已连接", "Connected"), PillTone.Ok),
            HuntConnection.Local => (text.Get("只看本机", "This PC only"), PillTone.Ok),
            HuntConnection.SignedOut => (text.Get("未登录，只看本机", "Signed out, this PC only"), PillTone.Warn),
            HuntConnection.Unsupported => (text.Get("共享暂未开放，只看本机", "Sharing not available yet, this PC only"), PillTone.Off),
            HuntConnection.Retrying => (text.Get("连不上服务器，稍后重试", "Server unreachable, retrying"), PillTone.Warn),
            _ => (text.Get("正在连接", "Connecting"), PillTone.Off),
        };
    }

    // Stays away while there is nothing to filter. A width of 0 makes the segments as wide as their labels.
    public void DrawFilter(float width = 0)
    {
        if (listed.Length == 0 && ready.Length == 0) return;
        string[] labels =
        [
            Label(text.Get("全部", "All"), All), Label(text.Get("狩猎怪", "Marks"), Marks),
            Label("FATE", Fates), Label(text.Get("遭遇战", "Engagements"), Engagements),
            // Only while there are any: the small window has no room to spare.
            .. ready.Length > 0 ? new[] { $"{text.Get("可刷", "To spawn")} {readyTotal}" } : [],
        ];
        DactUi.Segmented("##hunts-filter", labels, ref filter, width);

        string Label(string name, int kind) => listed.Count(item => Matches(item, kind)) is > 0 and var count ? $"{name} {count}" : name;
    }

    public void DrawRows()
    {
        // Only what this list really shows: an alert the filter hides still has to reach the player.
        hunts.DismissAlerts(item => item is null
            ? filter == All && listed.Length > 0
            : listed.Any(entry => entry.Id == item.Id && Matches(entry, filter)));
        if (filter == Ready)
        {
            DrawReadyFilter();
            DrawReady(readyKind is null ? ready : ready.Where(mark => mark.Kind == readyKind).ToArray(), readyKind is null ? readyTotal : readyTotals[readyKind]);
            return;
        }
        // The segments sort by what a target is, so the ones to spawn belong in theirs too.
        var below = filter == All ? ready : ready.Where(mark => Matches(mark.Kind, filter)).ToArray();
        DrawSeen(below.Length > 0);
        if (below.Length == 0)
        {
            DrawAbsent();
            return;
        }
        ImGui.Dummy(new(0, 4 * DactUi.S));
        DactUi.Text(text.Get("可以去刷的", "Targets to spawn"), bold: true);
        if (filter != All || below.Length <= ReadyPreview)
        {
            DrawReady(below, readyTotals.Where(count => Matches(count.Key, filter)).Sum(count => count.Value));
            return;
        }
        DrawReady(below[..ReadyPreview], ReadyPreview);
        if (DactUi.Button(text.Format($"看全部 {readyTotal} 个", $"See all {readyTotal}") + "###hunts-ready-all")) (filter, readyKind) = (Ready, null);
    }

    // Only the kinds there are, and nothing to choose from when that is one.
    private void DrawReadyFilter()
    {
        if (readyTotals.Count < 2) return;
        string?[] kinds = [null, .. ReadyKinds.Where(readyTotals.ContainsKey)];
        var chosen = Array.IndexOf(kinds, readyKind);
        var labels = kinds.Select(kind => kind switch
        {
            null => text.Get("全部", "All"),
            HuntKind.S => text.Get("S 级", "Rank S"),
            HuntKind.A => text.Get("A 级", "Rank A"),
            _ => "FATE",
        } + $" {(kind is null ? readyTotal : readyTotals[kind])}").ToArray();
        if (DactUi.Segmented("##hunts-ready-kind", labels, ref chosen)) readyKind = kinds[chosen];
    }

    // Worked out from kill times, which must never be mistaken for somebody having seen the target.
    private void DrawReady(HuntCooldown[] shown, int total)
    {
        DactUi.Hint((hunts.View?.Cooldowns?.Source == HuntKillSource.Bear
            ? text.Get("按熊站的上次击杀时间算的，还没有人看到。", "Worked out from Bear Tracker's kill times. Nobody has seen them yet.")
            : text.Get("按 DACT 玩家报的上次击杀时间算的，还没有人看到。", "Worked out from kill times DACT players reported. Nobody has seen them yet.")) + "\n" + WhatItTakes(shown));
        DrawAbsent();
        var now = hunts.ServerTime;
        HuntRow.List(shown, mark =>
        {
            var item = HuntText.AsItem(mark);
            var clicked = HuntRow.Begin($"##hunt-ready-{mark.Kind}-{mark.World}-{mark.Target}-{mark.Instance}");
            HuntRow.Paint(hunts.Text.Kind(item), mark.Kind == HuntKind.S, hunts.Text.Name(item)!, Place(item), hunts.Text.Status(mark, now), now < mark.Closes,
                mark.Killed == 0 ? text.Get("维护后没有击杀记录", "No kill recorded since maintenance")
                    : text.Format($"上次击杀 {hunts.Text.Duration(now - mark.Killed)}前", $"Last killed {hunts.Text.Duration(now - mark.Killed)} ago"), Actions(item));
            if (clicked) hunts.Open(mark);
            OfferToHide(item);
        });
        if (total > shown.Length) DactUi.Hint(text.Format($"太多了，还有 {total - shown.Length} 个没有列出来。", $"There are too many: {total - shown.Length} more are not listed."));
    }

    // Fewer than a moment ago, and somebody may be looking for one of these. Not in the list of
    // everything, which has other things to say.
    private void DrawAbsent()
    {
        if (filter == All || hunts.View?.Cooldowns is not { } cooldowns) return;
        var absent = cooldowns.Absent.Where(count => filter == Ready ? readyKind is null || count.Key == readyKind : Matches(count.Key, filter)).Sum(count => count.Value);
        if (absent > 0) DactUi.Hint(text.Format($"另有 {absent} 个先不列：刚有 DACT 玩家去看过，没看到。", $"{absent} more are left out for now: a DACT player just looked for them and they were not there."));
    }

    private string WhatItTakes(HuntCooldown[] shown)
    {
        var (s, a, fate) = (shown.Any(mark => mark.Kind == HuntKind.S), shown.Any(mark => mark.Kind == HuntKind.A), shown.Any(mark => mark.Kind == HuntKind.Fate));
        if (s && !a && !fate) return text.Get("出现的条件要自己凑。", "What makes them appear is up to you.");
        if (a && !s && !fate) return text.Get("到时间会自己出现。", "They appear by themselves when the time comes.");
        if (s && !fate) return text.Get("S 级出现的条件要自己凑，A 级到时间会自己出现。", "What makes a rank S appear is up to you. Rank A marks come by themselves.");
        if (fate && !s && !a) return text.Get("到时间会自己开始，有的要先做完前面的 FATE。", "They start by themselves when the time comes, some only after the FATEs before them.");
        return text.Get("S 级的条件要自己凑；A 级和 FATE 会自己出现，有的 FATE 要先做完前面的。", "What makes a rank S appear is up to you. Rank A marks and FATEs come by themselves, some FATEs only after the ones before them.");
    }

    private void DrawSeen(bool readyBelow)
    {
        var shown = filter == All ? listed : listed.Where(item => Matches(item, filter)).ToArray();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var serverTime = hunts.ServerTime;
        HuntRow.List(shown, item => DrawRow(item, now, serverTime));
        if (shown.Length > 0) return;
        // Not an empty page, so it needs no explanation and no way out.
        if (readyBelow)
        {
            DactUi.Hint(text.Get("现在没有人报出现的目标。", "Nobody is reporting a target right now."));
            return;
        }
        if (listed.Length > 0 || ready.Length > 0)
        {
            DactUi.Hint(text.Get("这一类现在没有情报。", "Nothing of this kind right now."));
            return;
        }
        if (hunts.IsUnsupported)
        {
            DactUi.Hint(text.Get("这个功能暂未开放，开放后会自动可用。", "This feature is not available yet. It will start working on its own once it is."));
            return;
        }
        if (hunts.Settings.Receive || hunts.View?.Connection == HuntConnection.Unsupported)
        {
            DrawNothing();
            return;
        }
        // The usual reason for an empty list, so the way out of it is right here.
        DactUi.Hint(text.Get("你附近没有目标。接收别人共享的，就能看到更远的。", "No targets near you. Receive what others share to see further."));
        if (!DactUi.Button(text.Get("接收别人共享的", "Receive what others share") + "##hunts-receive")) return;
        hunts.Settings.Receive = true;
        saveConfiguration();
    }

    // An empty list looks broken, and so does an alert that never comes. Usually the targets that are
    // around are simply not among the chosen ones, so those are named with the way to change them.
    private void DrawNothing()
    {
        var settings = hunts.Settings;
        List<string> chosen = [];
        if (settings.RankS) chosen.Add(text.Get("S 级", "Rank S"));
        if (settings.RankSs) chosen.Add(text.Get("SS 级", "Rank SS"));
        if (settings.RankA) chosen.Add(text.Get("A 级", "Rank A"));
        if (settings.RankB) chosen.Add(text.Get("B 级", "Rank B"));
        if (settings.AllFates) chosen.Add(text.Get("全部 FATE", "All FATEs"));
        else if (settings.SpecialFates) chosen.Add(text.Get("有特殊奖励的 FATE", "FATEs with special rewards"));
        if (!settings.AllFates && settings.FavouriteFates.Count > 0) chosen.Add(text.Get("收藏的 FATE", "Favourite FATEs"));
        if (settings.Engagements) chosen.Add(text.Get("紧急遭遇战", "Critical engagements"));
        var names = string.Join(" / ", chosen);
        DactUi.Hint(chosen.Count == 0
            ? text.Get("还没勾选要看的目标，所以没有情报，也不会提醒。", "No targets are chosen, so there is nothing to show and nothing to alert you about.")
            : text.Format($"现在没有情报。你在看：{names}。其他目标不会列出，也不会提醒。",
                $"Nothing to show right now. You are watching: {names}. Other targets are neither listed nor alerted."));
        if (DactUi.Button(text.Get("改看哪些目标", "Change the targets") + "##hunts-change")) openSettings();
        if (openKills is null) return;
        ImGui.SameLine(0, 8 * DactUi.S);
        if (DactUi.Button(text.Get("看上次击杀时间", "See the last kills") + "##hunts-see-kills")) openKills();
    }

    private static bool Matches(HuntItem item, int filter) => Matches(item.Kind, filter);
    private static bool Matches(string kind, int filter) => filter switch
    {
        Marks => kind is not (HuntKind.Fate or HuntKind.Engagement),
        Fates => kind == HuntKind.Fate,
        Engagements => kind == HuntKind.Engagement,
        _ => true,
    };

    private void DrawRow(HuntItem item, long now, long serverTime)
    {
        var clicked = HuntRow.Begin("##hunt-" + item.Id);
        var state = hunts.Text.Status(item);
        if (item.Elsewhere) state = text.Get("其他场次", "Another instance") + " · " + state;
        else if (hunts.Text.TimeLeft(item, serverTime) is { } left) state += " · " + left;
        HuntRow.Paint(hunts.Text.Kind(item), item.Kind is HuntKind.S or HuntKind.Ss, hunts.Text.Name(item)!,
            item.PositionUnknown ? hunts.Text.Where(item) : Place(item), state, item.State == HuntState.Ended, hunts.Text.Seen(item) + " · " + Age(item, now), Actions(item), sourceMatters: true);
        if (clicked) hunts.Open(item);
        OfferToHide(item);
    }

    private string Place(HuntItem item) => item.PositionUnknown ? hunts.Text.Place(item) : hunts.Text.CoordinateLabel(item) + " " + hunts.Text.Place(item);

    // For the row drawn last.
    private void OfferToHide(HuntItem item)
    {
        if (item.Kind != HuntKind.Fate || !ImGui.IsItemClicked(ImGuiMouseButton.Right)) return;
        hunts.HideFate(item);
        saveConfiguration();
    }

    private string Actions(HuntItem item)
    {
        // Not known where: there is a map to open and to go to, but no flag to set.
        if (item.PositionUnknown)
            return hunts.Travels ? text.Get("点击打开地图，并传送到那张地图", "Click to open the map and teleport there") : text.Get("点击打开地图", "Click to open the map");
        var click = hunts.Travels ? text.Get("点击在地图上标出，并自动寻路过去", "Click to flag it on the map and travel there") : text.Get("点击在地图上标出", "Click to flag it on the map");
        return item.Kind != HuntKind.Fate ? click
            : click + "\n" + text.Get("右键：不再显示这个 FATE，想看时在设置的「更多筛选」里取消", "Right-click to stop showing this FATE. Bring it back in the settings under More filters");
    }

    private string Age(HuntItem item, long now)
    {
        var minutes = Math.Max(0, now - item.Seen) / 60;
        return minutes == 0 ? text.Get("刚刚", "Just now") : text.Format($"{minutes} 分钟前", $"{minutes} min ago");
    }
}
