using System.Numerics;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.UI.Kit;
using DalamudActCompat.UI.Tour;

namespace DalamudActCompat.UI;

// The two tours of the control centre: 新版导览 (features.js tour) for people who knew DACT before
// 1.0, and 新人指引 for an account that was just registered. Both only list their steps here.
public sealed partial class ControlCenterWindow
{
    private GuidedTour? tour;
    private TourCard? tourCard;
    private (Vector2 Min, Vector2 Max)? homeParserSpot;

    // Set by the plugin: whether a window that has to be answered first is in the way.
    internal Func<bool> TourMayStart { get; set; } = static () => true;

    /// <summary>
    /// A tour is running or about to, and other first-use guides wait for it. Not while this window
    /// is closed: only here can the tour be finished, and some players hardly ever open it.
    /// </summary>
    internal bool TourComesFirst => IsShown && (tour is not null || configuration.NewcomerTourPending);

    public void StartTour()
    {
        selectedPage = Page.Overview;
        tour = new GuidedTour(text.Get("1.0 新版导览", "What's new in 1.0"), NewVersionSteps, () =>
        {
            if (!configuration.ShowNewVersionTour) return;
            configuration.ShowNewVersionTour = false;
            saveConfiguration();
        });
    }

    public void StartNewcomerTour()
    {
        tour = new GuidedTour(text.Get("新人指引", "First steps"), NewcomerSteps, () =>
        {
            selectedPage = Page.Overview;
            if (!configuration.NewcomerTourPending) return;
            configuration.NewcomerTourPending = false;
            saveConfiguration();
        });
    }

    private void DrawTour(CloudClientSnapshot snapshot)
    {
        if (tour is null && snapshot.CanUseDact && !SplashActive) StartWaitingTour(snapshot);
        if (tour is null || SplashActive) return;
        // Stands aside for a search, whose results hang where the card would be, and for a window that
        // has to be answered.
        if (headerSearchActive || !TourMayStart()) return;
        (tourCard ??= new TourCard(text)).Draw(tour);
        if (tour.IsOver) tour = null;
    }

    private void StartWaitingTour(CloudClientSnapshot snapshot)
    {
        // The recovery key is shown once, right after registering. It has to be saved before
        // anything leads away from it.
        if (configuration.NewcomerTourPending)
        {
            if (string.IsNullOrWhiteSpace(snapshot.RecoveryKeyToSave) && TourMayStart()) StartNewcomerTour();
        }
        else if (configuration.ShowNewVersionTour) StartTour();
    }

    private (Vector2 Min, Vector2 Max)? NavigationSpot(Page page) => navigationSpots.TryGetValue(page, out var spot) ? spot : null;

    private List<TourStep> NewVersionSteps()
    {
        return
        [
            Step(text.Get("左侧导航", "Navigation on the left"),
                text.Get("所有功能都在左边：主页、战斗统计、战斗记录、悬浮窗、扩展、好友和 AI 助手；账号与云同步、设置在分隔线下面。",
                    "Every page lives on the left: home, meter, history, overlays, extensions, friends and AI; account and settings sit below the divider."),
                () => navigationAreaSpot.Max.X > navigationAreaSpot.Min.X ? navigationAreaSpot : null),
            Step(text.Get("全局搜索", "Search everything"),
                !configuration.SearchHotkeyActive()
                    ? text.Get("点这里直接在下方搜索：设置项、页面和帮助一起搜；回车直接跳过去，开关可以直接切换。",
                        "Click here to search right below it: settings, pages and help together; Enter jumps there and switches toggle in place.")
                    : text.Format($"点这里直接在下方搜索；在游戏里随时按 {ShortcutLabel} 也能弹出搜索框。设置项、页面和帮助一起搜，回车直接跳过去，开关可以直接切换。",
                        $"Click here to search right below it, or press {ShortcutLabel} anywhere in the game for the search box. Settings, pages and help are searched together; Enter jumps there and switches toggle in place."),
                () => searchSpot),
            Step(text.Get("好友搬到了侧栏", "Friends moved to the sidebar"),
                text.Get("以前在顶栏右上角，现在和其他页面放在一起；有未读消息时右边会显示数字。",
                    "It used to sit in the top-right corner; now it is a page like the others, with the unread count beside it."),
                () => NavigationSpot(Page.Friends)),
            Step(text.Get("战斗记录变成了页面", "Encounter history is a page now"),
                text.Get("原来的独立窗口搬进了控制中心，还多了「开荒进度」：每次打到哪里、最常见的团灭点都会记下来。",
                    "The old window moved in here and gained Progression: how far each pull got and where the party usually wipes."),
                () => NavigationSpot(Page.History)),
            Step(text.Get("直接反馈问题", "Report problems directly"),
                text.Get("遇到问题点这里，开发者会在 好友 ·「官方通知」里回复你。", "Run into a problem? Send it from here; the developer replies in Friends · DACT announcements."),
                () => feedbackSpot),
            Step(text.Get("设置更好找了", "Settings, tidied up"),
                text.Get("外观与皮肤、场景方案在设置里；来信提醒移到了好友，AI 设置在 AI 助手下。",
                    "Appearance and scene presets live in Settings; message alerts moved to Friends and AI settings to the AI assistant."),
                () => NavigationSpot(Page.Diagnostics)),
            Step(text.Get("AI 助手", "AI assistant"),
                text.Get("可以帮你排查问题、复盘战斗、回答使用问题。默认关闭，需要你自己的 API Key，Key 只存在本机。",
                    "It can troubleshoot, review your fights and answer questions. It is off by default and uses your own API key, kept on this PC only."),
                () => NavigationSpot(Page.Ai)),
        ];

        // No friends while signed out, for example.
        static TourStep Step(string title, string body, Func<(Vector2 Min, Vector2 Max)?> target) => new(title, body, target, SkipIfMissing: true);
    }

    // In the order a new player needs things: is it running, where are my numbers, what helps in a
    // duty, and where to go when something is unclear.
    private List<TourStep> NewcomerSteps()
    {
        return
        [
            OnPage(Page.Overview, text.Get("欢迎使用 DACT", "Welcome to DACT"),
                text.Get("花一分钟带你走一遍，知道东西在哪、怎么用就行。随时可以跳过，也能回上一步。",
                    "This takes a minute and shows you where things are and how to use them. You can skip it or go back at any time.")),
            OnPage(Page.Overview, text.Get("先看它有没有在运行", "First, see whether it is running"),
                text.Get("「解析器」写着「运行中」，DACT 就在记录战斗了，平时不用管它。",
                    "When Parser says Running, DACT is recording your fights. You do not have to do anything else."),
                () => homeParserSpot),
            OnCard(Page.Overview, "home-quick-actions", text.Get("看自己的数据", "See your numbers"),
                text.Get("统计窗口在这里开关，右键屏幕上的 ACT 按钮也行。打开后去打几下木人，里面就会有你的数据。",
                    "Show or hide the meter here, or right-click the ACT button on your screen. Then hit a striking dummy a few times and your numbers appear.")),
            OnCard(Page.Meter, "meter-template", text.Get("挑一个喜欢的样子", "Pick the look you like"),
                text.Get("三种榜单点一下就换。颜色、字号和显示哪些数据，在「自定义布局」里改。窗口找不到了，就点右上角的「定位到战斗统计」。",
                    "Click one of the three layouts to switch. Customize layout changes colors, text size and which numbers are shown. If you cannot find the window, use Open Combat Meter window at the top right.")),
            OnCard(Page.Overlays, "overlay-list", text.Get("副本里的提醒", "Callouts in duties"),
                text.Get("Cactbot 会在副本里告诉你接下来要做什么。在这里选「文字提醒」和「时间轴」，各点一次打开就行；想听播报，一定要打开「文字提醒」。",
                    "Cactbot tells you what comes next in a duty. Pick Raidboss alerts and Raidboss timeline here and open each of them once. To hear callouts, Raidboss alerts has to be open.")),
            OnCard(Page.Extensions, "ext-compat", text.Get("触发器、鲶鱼精邮差这些扩展", "Extensions such as Triggernometry"),
                text.Get("用得到再打开，用不到就不用管。核心组件选了「暂不下载」的，以后也是在这里下。",
                    "Switch on the ones you need and leave the rest. If you chose not to download the core components, you can get them here later.")),
            OnCard(Page.Fflogs, "fflogs-upload", text.Get("把战斗传到 FFLogs", "Upload fights to FFLogs"),
                text.Get("在这里登录 FFLogs，打完就能上传，也能边打边传。不传也不影响别的功能。",
                    "Sign in to FFLogs here to upload a fight afterwards or while you play. Everything else works without it.")),
            OnPage(Page.History, text.Get("打过的都在这里", "Everything you fought is here"),
                text.Get("每一场的数据、死亡回放和开荒进度，都能回来看。",
                    "Come back for the numbers of every fight, death recaps and your progression."),
                () => NavigationSpot(Page.History)),
            // Not held on the page: trying the search out leads to another one.
            new(text.Get("找不到设置就搜", "Search for any setting"),
                text.Get("点这里，输入想找的东西，回车就直接跳过去。",
                    "Click here, type what you are looking for and press Enter to go straight there."),
                () => searchSpot, Enter: () => selectedPage = Page.Overview),
            OnPage(Page.Overview, text.Get("有问题点这里", "Something wrong? Click here"),
                text.Get("会直接发给开发者，回复在 好友 ·「官方通知」里看。旁边的 ? 是使用帮助。",
                    "It goes straight to the developer, and the reply arrives in Friends · DACT announcements. The ? beside it opens the help."),
                () => feedbackSpot),
            OnPage(Page.Overview, text.Get("走完了", "That is all"),
                text.Get("去打几下木人试试吧。想再看一遍，点右上角的 ?，在「快速上手」里点「带我走一遍」。",
                    "Go and hit a striking dummy. To see this again, open ? at the top right and choose Show me around under Getting started.")),
        ];

        TourStep OnPage(Page page, string title, string body, Func<(Vector2 Min, Vector2 Max)?>? target = null)
            => new(title, body, target, Hold: () => selectedPage = page);

        // The card can be further down the page, so getting there scrolls to it.
        TourStep OnCard(Page page, string card, string title, string body)
            => new(title, body, () => DactUi.CardSpot(card), Enter: () => DactUi.HighlightCard(card), Hold: () => selectedPage = page);
    }
}
