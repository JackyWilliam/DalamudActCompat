using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudActCompat.Account;
using DalamudActCompat.Infrastructure.Cloud;
using DalamudActCompat.Infrastructure.Storage;
using DalamudActCompat.UI;

internal static partial class FriendsUiSmokeTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static async Task Until(Func<bool> check, string label)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!check())
        {
            try { await Task.Delay(10, timeout.Token); }
            catch (OperationCanceledException) { throw new Exception("Friends UI timed out: " + label); }
        }
    }
    public static async Task RunAsync()
    {
        await AccountFriendsSmokeTests.RunAsync();
        DutyDetection();
        MessagePreviews();
        NotificationModel();
        NotificationAssetsAndPreferences();
        Layout();
        Console.WriteLine("Friends UI: message previews, notifications, duty detection and layout passed.");
    }
    private static void Layout()
    {
        foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
        foreach (var surface in new[] { new Vector2(800, 600), new Vector2(1920, 1080), new Vector2(3840, 2160) })
        foreach (var anchor in new[] { new Vector2(50, 40), surface - new Vector2(650, 460), new Vector2(-50, -40) })
        {
            var (position, size) = FriendsWindowLayout.Drawer(anchor, new(640, 500), Vector2.Zero, surface, scale);
            Check(position.X >= 8 && position.Y >= 8 && position.X + size.X <= surface.X - 8 && position.Y + size.Y <= surface.Y - 8,
                "Drawer escaped the viewport at scaling/edge.");
        }
    }
    private static void DutyDetection()
    {
        var first = new CloudDutyActivity(1, "普通难度"); var second = new CloudDutyActivity(2, "零式难度");
        var duties = new Dictionary<uint, (uint Territory, CloudDutyActivity Duty)> { [1] = (50, first), [2] = (50, second) };
        Check(FriendDutySnapshotProvider.Resolve(true, true, false, 50, 2, duties) == second, "Same-territory duty variant was guessed.");
        foreach (var state in new[] { (false, true, false, 50u, 2u), (true, false, false, 50u, 2u), (true, true, true, 50u, 2u),
            (true, true, false, 51u, 2u), (true, true, false, 50u, 0u) })
            Check(FriendDutySnapshotProvider.Resolve(state.Item1, state.Item2, state.Item3, state.Item4, state.Item5, duties) is null,
                "Logout/loading/field/unknown content exposed a duty.");
    }
    // The same local fixtures as RunNativeAsync, for the offline UI baseline's 好友 page:
    // a busy sponsor friend in a duty, an away friend, an offline one, the official notices,
    // and one incoming plus one outgoing request. Nothing reaches the live service.
    internal static async Task<FriendsUiManager> CreateVisualSampleAsync(Action openMain)
    {
        var api = new FakeAccountFriends(administrator: false, sponsorTier: 10) { VisualData = true, Self = new("native-self", "Raynor", false, 1) };
        api.Profile = new CloudPresenceSettings("busy", "今晚刷坐骑", true, 1);
        api.AddIncoming(3, history: true);
        var texts = new[] { "今晚一起刷坐骑吗？我已经准备好了。", "好啊，等我打完这把。", "你什么时候结束？" };
        api.Chat = api.Chat with { History = api.Chat.History.Take(3).Select((m, i) => i == 1
            ? m with { Sender = new("user", api.Self.Id, api.Self.Username), RecipientId = api.Peer.Id, Text = texts[i] }
            : i == 2 ? m with { Text = "", QuickMessageId = CloudChatPolicy.WhenFinished } : m with { Text = texts[i] }).ToArray(), LatestMessageId = 3 };
        api.Requests.Add(new(Guid.NewGuid().ToString(), "pending", "incoming", new("request-in", "风之旅人", false, 3), default, default, null));
        api.Requests.Add(new(Guid.NewGuid().ToString(), "pending", "outgoing", new("request-out", "白魔小葵"), default, default, null));
        var awayId = Guid.NewGuid().ToString(); var officialId = Guid.NewGuid().ToString();
        var own = new CloudChatMessage(4, awayId, new("user", api.Self.Id, api.Self.Username), "away", 1, Guid.NewGuid(),
            "好，等你回来再一起打。", null, "history", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var official = own with { Id = 5, ConversationId = officialId, Sender = new("official", null, "DACT 官方"), RecipientId = api.Self.Id,
            Text = "欢迎使用好友功能，祝你冒险愉快！" };
        api.AdditionalChats.Add(new(awayId, "friend", 1, new("away", "远方的旅行者"), 1, 0, 4, [own], [], 2, CloudChatPolicy.Notice));
        api.AdditionalChats.Add(new(officialId, "official", 1, new("official", "DACT 官方"), 1, 0, 5, [official], [], null, CloudChatPolicy.Notice));
        var controller = api.Connect();
        var ui = new FriendsUiManager(controller, openMain, administratorIcon: new AdministratorSmokeTests.PreviewIcon(),
            sponsorIcon: new AdministratorSmokeTests.PreviewIcon(1000));
        await Until(() => controller.Snapshot.Conversations.Count == 3 && controller.Snapshot.Friends?.PresenceSettings is not null, "visual sample");
        return ui;
    }

    public static async Task RunNativeAsync(bool runNotifications = true)
    {
        var api = new FakeAccountFriends(administrator: true, sponsorTier: 10) { VisualData = true, Self = new("native-self", "Raynor", true, 1) };
        // Local fixtures expose both directions and official/empty rows without
        // creating users or delivering test messages to the live service.
        api.AddIncoming(5, history: true);
        api.Chat = api.Chat with { History = api.Chat.History.Take(3).Select(m => m with { Text = "今晚一起刷坐骑吗？我已经准备好了。" }).ToArray(), LatestMessageId = 3 };
        api.Requests.Add(new(Guid.NewGuid().ToString(), "pending", "incoming", new("request-in", "想组队的旅人", true, 2), default, default, null));
        api.Requests.Add(new(Guid.NewGuid().ToString(), "pending", "outgoing", new("request-out", "已邀请的旅人"), default, default, null));
        var awayId = Guid.NewGuid().ToString(); var officialId = Guid.NewGuid().ToString();
        var own = new CloudChatMessage(4, awayId, new("user", api.Self.Id, api.Self.Username), "away", 1, Guid.NewGuid(),
            "好，等你回来再一起打。", null, "history", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var official = own with { Id = 5, ConversationId = officialId, Sender = new("official", null, "DACT 官方"), RecipientId = api.Self.Id,
            Text = "欢迎使用好友功能，祝你冒险愉快！" };
        api.AdditionalChats.Add(new(awayId, "friend", 1, new("away", "远方的旅行者"), 1, 0, 4, [own], [], 2, CloudChatPolicy.Notice));
        api.AdditionalChats.Add(new(officialId, "official", 1, new("official", "DACT 官方"), 1, 0, 5, [official], [], null, CloudChatPolicy.Notice));
        var controller = api.Connect();
        using var ui = new FriendsUiManager(controller, () => { }, administratorIcon: new AdministratorSmokeTests.PreviewIcon(),
            sponsorIcon: new AdministratorSmokeTests.PreviewIcon(1000));
        await Until(() => controller.Snapshot.Conversations.Count == 3, "native model");
        NativeFrames(api, controller, ui, runNotifications);
        Console.WriteLine("Friends UI: real cimgui draw, viewport/scaling, explicit chat focus and combat notification focus passed (outside the game).");
    }
    private static void MessagePreviews()
    {
        var api = new FakeAccountFriends();
        Check(FriendsMessagePreview.LastMessage(api.Chat, api.Self.Id) == "", "Empty chat created a synthetic message preview.");
        CloudChatMessage Message(long id, bool own, string text, string state = "history") => new(id, api.Id,
            new("user", own ? api.Self.Id : api.Peer.Id, own ? api.Self.Username : api.Peer.Username), own ? api.Peer.Id : api.Self.Id,
            id, Guid.NewGuid(), text, null, state, DateTimeOffset.Now.AddSeconds(-id), null);
        var chat = api.Chat with { History = [Message(9, false, "对方最后回复"), Message(2, false, "最早未读")], Pending = [Message(10, true, "我发的\n最后一条\t 消息", "pending")] };
        Check(FriendsMessagePreview.LastMessage(chat, api.Self.Id) == "我：我发的 最后一条 消息", "Preview did not select the last message across both sides/history/pending.");
        chat = chat with { History = chat.History.Append(chat.Pending[0] with { State = "history" }).ToArray(), Pending = [] };
        Check(FriendsMessagePreview.LastMessage(chat, api.Self.Id) == "我：我发的 最后一条 消息", "Delivery promotion changed the last message preview.");
        chat = chat with { History = chat.History.Append(Message(11, false, "新回复")).ToArray() };
        Check(FriendsMessagePreview.LastMessage(chat, api.Self.Id) == "新回复", "Last incoming reply was lost after own send.");
        float Width(string text) => System.Globalization.StringInfo.ParseCombiningCharacters(text).Length;
        Check(FriendsMessagePreview.Ellipsize("🙂👨‍👩‍👧‍👦你好世界", 4, Width) == "🙂👨‍👩‍👧‍👦你…", "Ellipsis split a text element or exceeded the row.");
        Check(FriendsMessagePreview.Ellipsize("短消息", 8, Width) == "短消息", "Short messages gained an unnecessary ellipsis.");
    }
    private static unsafe void NativeFrames(FakeAccountFriends api, AccountFriends controller, FriendsUiManager ui, bool runNotifications)
    {
        var library = Environment.GetEnvironmentVariable("DACT_TEST_CIMGUI") ?? throw new Exception("Set DACT_TEST_CIMGUI to the installed cimgui.dll.");
        // Dalamud's generated binding resolves beside the test assembly. The skin tests that run
        // first in this process may have loaded that copy already; it is then locked but in place.
        var beside = Path.Combine(AppContext.BaseDirectory, "cimgui.dll");
        try { File.Copy(library, beside, overwrite: true); }
        catch (IOException) when (File.Exists(beside)) { }
        NativeLibrary.Load(library);
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO(); io.IniFilename = null; io.LogFilename = null;
            io.DisplaySize = new(1920, 1080); io.DeltaTime = 1f / 60;
            // The common Chinese preset omits some product words and U+25CF.
            // Include the real font's CJK/punctuation/symbol ranges for evidence.
            ushort* ranges = stackalloc ushort[] { 0x20, 0x024f, 0x2000, 0x30ff, 0x31f0, 0x31ff, 0x4e00, 0x9fff, 0xff00, 0xffef, 0 };
            io.Fonts.AddFontFromFileTTF(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc"), 17, default, ranges);
            Check(io.Fonts.Build(), "Native test font atlas failed.");
            var raster = new NativeUiRasterizer(io.Fonts);
            SkinSmokeTests.LoadGameTextures(raster);
            AdministratorSmokeTests.LoadIcon(raster);
            AdministratorSmokeTests.LoadIcon(raster, "SponsorCrown.png", 1000);
            var output = Environment.GetEnvironmentVariable("DACT_NATIVE_UI_OUTPUT");
            var anchor = new Vector2(60, 120); var mainSize = new Vector2(920, 720);
            var liveConfiguration = (DalamudActCompat.Plugin.PluginConfiguration)typeof(FriendsUiManager)
                .GetField("configuration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui)!;
            var nativeText = new UiText(liveConfiguration);
            var drag = new WindowDragController(); var texture = new EmptyTexture();
            void Frame(bool focusGame = false)
            {
                ImGui.NewFrame();
                using var appearance = DactTheme.PushFrame();
                ImGui.SetNextWindowPos(new(10, 10)); ImGui.SetNextWindowSize(new(500, 80));
                if (focusGame) ImGui.SetNextWindowFocus();
                ImGui.Begin("isolated-game-input"); ImGui.TextUnformatted("game controls"); ImGui.End();
                ImGui.SetNextWindowPos(anchor); ImGui.SetNextWindowSize(mainSize);
                ImGui.PushStyleColor(ImGuiCol.WindowBg, ControlCenterWindow.Navy);
                ImGui.Begin("isolated-dact-header", DactTheme.WindowFlags(ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDecoration));
                ui.SetAnchor(ImGui.GetWindowPos(), ImGui.GetWindowSize(), 1, ImGuiP.GetCurrentWindow().ID);
                BrandedWindowChrome.Draw(drag, texture, nativeText.Get("主页", "Home"), nativeText.Get("运行中", "Running"), Vector4.One, "0.4.5.2", "friend-native",
                    helpAction: () => { }, statusAction: () => { }, statusLabel: nativeText.Get("● 云同步", "● Cloud sync"), friendsAction: () => ui.ToggleDrawer(),
                    onlineFriends: controller.Snapshot.Friends?.OnlineCount ?? 0, friendsUnread: controller.Snapshot.HasUnreadMessages, text: nativeText);
                ImGui.SetCursorPos(new(28, 110)); DactTheme.TextColored(new Vector4(.42f, .78f, .96f, 1), nativeText.Get("DACT · 原生界面验证", "DACT · Native UI preview"));
                ImGui.SetCursorPos(new(28, 146)); ImGui.TextWrapped(nativeText.Get("主窗口占位内容；右侧好友抽屉、图标和聊天使用实际插件代码绘制。", "Preview with synthetic accounts. The friend drawer, icons and chat use the actual plugin UI."));
                ImGui.End(); ImGui.PopStyleColor();
                ui.Draw(true, true); ImGui.Render();
                Check(ImGui.GetDrawData().TotalVtxCount > 0, "Native UI emitted no draw data.");
            }
            string Focus() => Marshal.PtrToStringUTF8((nint)context.NavWindow.Name) ?? "";
            float DrawerWidth()
            {
                for (var i = 0; i < context.Windows.Size; i++)
                {
                    var w = context.Windows[i];
                    if (Marshal.PtrToStringUTF8((nint)w.Name) == "##DACTFriendsDrawer" && w.Active) return w.Size.X;
                }
                return 0;
            }
            Frame(true); ui.ToggleDrawer(); Frame(); Frame();
            var openingWidth = DrawerWidth();
            Check(openingWidth > 0 && openingWidth < 352, "Opening skipped the intermediate slide.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-opening.png"));
            for (var i = 0; i < 10; i++) Frame();
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-expanded.png"));
            if (output is not null && DactTheme.GameAssets is not null)
            {
                // Capture the real friend drawer with synthetic users; no live
                // account, messages or game input participate in this preview.
                DactTheme.SetCurrent(new() { SelectedSkin = SkinCatalog.Eorzea }, true, 3);
                io.DisplaySize = new(1440, 920);
                Frame(); Frame();
                raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-eorzea.png"));
                var lightLayout = FriendsWindowLayout.Drawer(anchor, mainSize, Vector2.Zero, io.DisplaySize, 1);
                var presenceButton = lightLayout.Position + new Vector2(40, 74);
                io.AddMousePosEvent(presenceButton.X, presenceButton.Y); Frame();
                io.AddMouseButtonEvent(0, true); Frame(); io.AddMouseButtonEvent(0, false); Frame(); Frame();
                Check(context.OpenPopupStack.Size > 0, "Light presence menu did not open.");
                raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-presence-metal.png"));
                io.AddKeyEvent(ImGuiKey.Escape, true); Frame(); io.AddKeyEvent(ImGuiKey.Escape, false); Frame();
                DactTheme.SetCurrent(new(), false, 0);
                io.DisplaySize = new(1920, 1080);
                Frame(true); Frame();
            }
            Check(Focus() == "isolated-game-input", "Opening a no-focus drawer stole game focus.");
            void Click(Vector2 point)
            {
                io.AddMousePosEvent(point.X, point.Y); Frame();
                io.AddMouseButtonEvent(0, true); Frame(); io.AddMouseButtonEvent(0, false); Frame(); Frame();
            }
            Check(controller.Snapshot.Conversations[api.Id].UnreadCount == 3 && controller.Snapshot.Conversations[api.AdditionalChats[0].Id].UnreadCount == 0 &&
                controller.Snapshot.Conversations[api.AdditionalChats[1].Id].UnreadCount == 1, "Native friend/own/official fixture counts are wrong.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-unread-indicators.png"));
            Click(anchor + new Vector2(mainSize.X + 166, 209));
            Check(controller.Snapshot.HasIncomingRequests, "Opening the request tab silently processed its pending request.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-unread-requests.png"));
            Click(anchor + new Vector2(mainSize.X + 40, 290));
            Check(SpinWait.SpinUntil(() => !controller.Snapshot.HasIncomingRequests && !controller.Snapshot.Busy,
                TimeSpan.FromSeconds(3)), "Accepting the actual request did not clear its notification.");
            Frame();
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-unread-request-handled.png"));
            Click(anchor + new Vector2(mainSize.X + 60, 209));
            // Exercise the real hit targets in this off-screen cimgui context.
            // No clicks or keystrokes are sent to Windows or the user's game.
            Click(anchor + new Vector2(mainSize.X + 40, 122));
            Check(context.OpenPopupStack.Size > 0, "Status circle/name did not open the settings popup.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-status-popup.png"));
            var popup = context.NavWindow;
            Check((popup.Flags & ImGuiWindowFlags.Popup) != 0, "Explicit status edit did not focus its popup.");
            Console.WriteLine($"Native status popup: size={popup.Size}, content={popup.ContentSize}, scrollbars={popup.ScrollbarX}/{popup.ScrollbarY}.");
            Check(!popup.ScrollbarX && !popup.ScrollbarY, "Normal status popup has an unnecessary scrollbar.");
            Click(popup.Pos + new Vector2(45, 112));
            Click(popup.Pos + new Vector2(60, 188));
            io.AddInputCharacters("今晚刷坐骑"); Frame();
            Click(popup.Pos + new Vector2(40, 219));
            Check(SpinWait.SpinUntil(() => controller.Snapshot.Friends?.PresenceSettings is { Status: "busy", Text: "今晚刷坐骑" } && !controller.Snapshot.Busy,
                TimeSpan.FromSeconds(3)), "Popup preset/text/save did not reach the account model.");
            Frame();
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-status-popup-saved.png"));
            io.AddKeyEvent(ImGuiKey.Escape, true); Frame(); io.AddKeyEvent(ImGuiKey.Escape, false); Frame();
            Check(context.OpenPopupStack.Size == 0, "Status popup did not close with Escape.");
            // Use the actual context menu and keyboard input against synthetic
            // accounts; this never sends input or messages to the running game.
            void OpenRemark()
            {
                io.AddMousePosEvent(1040, 450); Frame();
                io.AddMouseButtonEvent(1, true); Frame(); io.AddMouseButtonEvent(1, false); Frame(); Frame();
                Check(context.OpenPopupStack.Size > 0, "Friend context menu did not open.");
                Click(context.NavWindow.Pos + new Vector2(45, 15)); Frame(); Frame();
                if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-remark-open.png"));
                Check(context.OpenPopupStack.Size == 1 &&
                    (string?)typeof(FriendsUiManager).GetField("remarkRelationId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui) == "native-friend",
                    "Remark context action did not open its editor.");
            }
            void Key(ImGuiKey key)
            { io.AddKeyEvent(key, true); Frame(); io.AddKeyEvent(key, false); Frame(); Frame(); }
            OpenRemark();
            io.AddInputCharacters("固定队奶妈"); Frame(); Frame();
            var remarkWindow = context.NavWindow;
            Check(!remarkWindow.ScrollbarX && !remarkWindow.ScrollbarY, "Remark editor has unnecessary scrollbars.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-remark-editor.png"));
            Key(ImGuiKey.Enter);
            Check(SpinWait.SpinUntil(() => !controller.Snapshot.Busy && controller.Snapshot.Remarks.GetValueOrDefault(api.Peer.Id) == "固定队奶妈",
                TimeSpan.FromSeconds(3)), "Native Enter did not save the private cloud remark.");
            Frame(); Frame();
            Check(context.OpenPopupStack.Size == 0, "Successful remark save did not close the editor.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-remark-saved.png"));
            OpenRemark();
            io.AddInputCharacters("取消的草稿"); Frame();
            Key(ImGuiKey.Escape);
            Check(controller.Snapshot.Remarks[api.Peer.Id] == "固定队奶妈", "Cancel wrote the edited draft.");
            OpenRemark();
            remarkWindow = context.NavWindow;
            Console.WriteLine($"Native remark popup: position={remarkWindow.Pos}, size={remarkWindow.Size}, content={remarkWindow.ContentSize}.");
            Click(remarkWindow.Pos + new Vector2(130, remarkWindow.Size.Y - 28));
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-remark-clear-click.png"));
            Check(SpinWait.SpinUntil(() => !controller.Snapshot.Busy && !controller.Snapshot.Remarks.ContainsKey(api.Peer.Id),
                TimeSpan.FromSeconds(3)), "Native clear button failed to remove the cloud remark.");
            Frame(); Frame();
            Check(context.OpenPopupStack.Size == 0, "Successful clear did not close the editor.");
            io.FontGlobalScale = 1.5f; io.DisplaySize = new(1440, 920);
            // Reopen at the edge with a long draft to check the real editor's
            // scaled layout independently from the friend row's changed position.
            typeof(FriendsUiManager).GetField("remarkRelationId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, "native-friend");
            typeof(FriendsUiManager).GetField("remarkDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, new string('长', 40));
            typeof(FriendsUiManager).GetField("openRemarkEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, true);
            Frame(); Frame(); Frame();
            remarkWindow = context.NavWindow;
            Check(!remarkWindow.ScrollbarX && remarkWindow.Pos.X >= 0 && remarkWindow.Pos.Y >= 0 &&
                remarkWindow.Pos.X + remarkWindow.Size.X <= io.DisplaySize.X && remarkWindow.Pos.Y + remarkWindow.Size.Y <= io.DisplaySize.Y,
                "Scaled remark editor escaped its viewport or horizontally overflowed.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-remark-scale150.png"));
            Key(ImGuiKey.Escape); Key(ImGuiKey.Escape);
            io.FontGlobalScale = 1; io.DisplaySize = new(1920, 1080); Frame(); Frame();
            Console.WriteLine("Native friend remarks: real context menu, Chinese input, Enter save, cancel and clear passed.");
            var fullLayout = FriendsWindowLayout.Drawer(anchor, mainSize, Vector2.Zero, io.DisplaySize, 1);
            Click(fullLayout.Position + new Vector2(fullLayout.Size.X - 12, fullLayout.Size.Y / 2));
            var previousWidth = DrawerWidth();
            for (var i = 0; i < 4; i++) { Frame(); Check(DrawerWidth() < previousWidth, "Closing slide was not continuous."); previousWidth = DrawerWidth(); }
            Check(ui.AnyOpen, "Collapse skipped the closing animation.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-closing.png"));
            for (var i = 0; i < 12; i++) Frame();
            Check(!ui.AnyOpen, "Vertically centered collapse icon did not close the drawer.");
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-closed.png"));
            ui.ToggleDrawer(); for (var i = 0; i < 12; i++) Frame();
            if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-expanded.png"));
            // 1.0: a notification's 「全部展开」 floats the chat in its own focused window (the drawer's
            // OpenChat shows the conversation on the 好友 page instead).
            typeof(FriendsUiManager).GetMethod("OpenChatWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(ui, [api.Id, new Vector2(1500, 400), new Vector2(1840, 520), true]);
            Frame(); Frame(); Check(Focus().Contains("DACTFriendChat"), "Explicit chat opening did not focus the chat.");
            Frame(true);
            api.AddIncoming(1, history: true); controller.Refresh();
            Check(SpinWait.SpinUntil(() => controller.Snapshot.Conversations[api.Id].Chat.LatestMessageId == api.Chat.LatestMessageId,
                TimeSpan.FromSeconds(3)), "Native notification never reached model.");
            Frame(); Check(Focus() == "isolated-game-input", "Combat arrival stole game input focus.");
            foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
            foreach (var surface in new[] { new Vector2(800, 600), new Vector2(1920, 1080) })
            {
                io.FontGlobalScale = scale; io.DisplaySize = surface;
                anchor = surface - new Vector2(660, 560); mainSize = new(640, 550);
                for (var i = 0; i < 12; i++) Frame();
                var drawerFound = false;
                for (var i = 0; i < context.Windows.Size; i++)
                {
                    var window = context.Windows[i]; var name = Marshal.PtrToStringUTF8((nint)window.Name) ?? "";
                    // Inactive tabs retain the geometry from the previous viewport.
                    if (!window.Active) continue;
                    if (!name.Contains("##DACTFriendsDrawer") && !name.Contains("###DACTFriendChat-")) continue;
                    if (name == "##DACTFriendsDrawer") drawerFound = true;
                    Check(window.Pos.X >= 0 && window.Pos.Y >= 0 && window.Pos.X + window.Size.X <= surface.X && window.Pos.Y + window.Size.Y <= surface.Y,
                        "Native friend window escaped viewport: " + name);
                }
                Check(drawerFound, "Native drawer disappeared during scale/viewport checks.");
                if (output is not null && scale == 1 && surface.X == 800)
                    raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-drawer-edge-with-chat.png"));
            }
            ui.Hide(); ui.ToggleDrawer();
            foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
            {
                io.FontGlobalScale = scale; io.DisplaySize = new(800, 600);
                anchor = new(140, 40); mainSize = new(640, 550);
                for (var i = 0; i < 12; i++) Frame();
                var layout = FriendsWindowLayout.Drawer(anchor, mainSize, Vector2.Zero, io.DisplaySize, scale);
                Click(layout.Position + new Vector2(40 * scale, 54 * scale + 20));
                Check(context.OpenPopupStack.Size > 0, "Status target was unreachable at scale " + scale);
                var window = context.NavWindow;
                Check(window.Pos.X >= 0 && window.Pos.Y >= 0 && window.Pos.X + window.Size.X <= io.DisplaySize.X && window.Pos.Y + window.Size.Y <= io.DisplaySize.Y,
                    "Status popup escaped the narrow viewport at scale " + scale);
                if (output is not null && scale == 2) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-status-popup-scale2.png"));
                if (scale == 2)
                {
                    Check(controller.UpdatePresence(api.Profile with { Text = new string('长', 80) }), "Overflow fixture did not enqueue.");
                    Check(SpinWait.SpinUntil(() => !controller.Snapshot.Busy && controller.Snapshot.Friends?.PresenceSettings?.Text.Length == 80,
                        TimeSpan.FromSeconds(3)), "Overflow fixture did not reach the account model.");
                    for (var i = 0; i < 5; i++) Frame();
                    Check(window.ScrollbarY && window.ScrollMax.Y > 0, "Real overflow lost its scrollbar at large text/small viewport.");
                    Check(window.Pos.Y >= 8 && window.Pos.Y + window.Size.Y <= io.DisplaySize.Y - 8,
                        "Saving longer text grew the open popup beyond the viewport.");
                    io.AddMousePosEvent(window.Pos.X + 60, window.Pos.Y + 60); Frame();
                    io.AddMouseWheelEvent(0, -20); for (var i = 0; i < 5; i++) Frame();
                    Check(window.Scroll.Y > 0, "Real overflowing status content cannot be scrolled.");
                    if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-status-popup-overflow.png"));
                }
                io.AddKeyEvent(ImGuiKey.Escape, true); Frame(); io.AddKeyEvent(ImGuiKey.Escape, false); Frame();
            }
            // Change the live config on the existing views, keeping their Chinese
            // account names, notes and message bodies to catch accidental translation.
            liveConfiguration.Appearance.SelectedSkin = SkinCatalog.RainyWindow;
            liveConfiguration.Appearance.UnlockedEasterEggs.Add(SkinCatalog.RainyWindow);
            DactTheme.SetCurrent(liveConfiguration.Appearance, false, 0);
            foreach (var language in UiLanguages.All)
            foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
            {
                liveConfiguration.UiLanguage = language.Id;
                ui.Hide(); ui.ToggleDrawer(); io.FontGlobalScale = scale; io.DisplaySize = new(1120, 840);
                anchor = new(30, 40); mainSize = new(650, 760);
                for (var i = 0; i < 12; i++) Frame();
                if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-{language.Id}-{scale * 100:0}.png"));
                var layout = FriendsWindowLayout.Drawer(anchor, mainSize, Vector2.Zero, io.DisplaySize, scale);
                Click(layout.Position + new Vector2(40 * scale, 54 * scale + 20)); Frame(); Frame();
                var englishPopup = context.NavWindow;
                Check((englishPopup.Flags & ImGuiWindowFlags.Popup) != 0 && !englishPopup.ScrollbarX && englishPopup.Pos.X >= 0 &&
                    englishPopup.Pos.X + englishPopup.Size.X <= io.DisplaySize.X && englishPopup.Pos.Y + englishPopup.Size.Y <= io.DisplaySize.Y,
                    "Localized status popup overflowed or became unreachable.");
                if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-status-{language.Id}-{scale * 100:0}.png"));
                io.AddKeyEvent(ImGuiKey.Escape, true); Frame(); io.AddKeyEvent(ImGuiKey.Escape, false); Frame();
                typeof(FriendsUiManager).GetField("remarkRelationId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, "native-friend");
                typeof(FriendsUiManager).GetField("remarkDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, "English note");
                typeof(FriendsUiManager).GetField("openRemarkEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ui, true);
                Frame(); Frame(); Frame();
                englishPopup = context.NavWindow;
                Check((englishPopup.Flags & ImGuiWindowFlags.Popup) != 0 && englishPopup.ScrollMax.X == 0 &&
                    englishPopup.Pos.X + englishPopup.Size.X <= io.DisplaySize.X && englishPopup.Pos.Y + englishPopup.Size.Y <= io.DisplaySize.Y,
                    "Localized note editor overflowed its viewport.");
                if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-note-{language.Id}-{scale * 100:0}.png"));
                Key(ImGuiKey.Escape); Key(ImGuiKey.Escape);
                if (scale == 1)
                {
                    typeof(FriendsUiManager).GetMethod("OpenChatWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(ui, [api.Id, new Vector2(1500, 400), new Vector2(1840, 520), true]);
                    Frame(); Frame();
                    if (output is not null) raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-chat-{language.Id}.png"));
                }
            }
            liveConfiguration.UiLanguage = "zh-CN";
            // Drive the real wheel with overflowing content. Header geometry and
            // per-tab scroll state must survive reaching both ends of the list.
            ui.Hide(); ui.ToggleDrawer();
            var sectionField = typeof(FriendsUiManager).GetField("friendSection", BindingFlags.Instance | BindingFlags.NonPublic)!;
            ImGuiWindowPtr DrawerChild(string part)
            {
                for (var i = 0; i < context.Windows.Size; i++)
                {
                    var window = context.Windows[i];
                    var name = Marshal.PtrToStringUTF8((nint)window.Name) ?? "";
                    if (window.Active && name.Contains(part, StringComparison.Ordinal)) return window;
                }
                throw new Exception("Missing active drawer child: " + part);
            }
            // Ultimate drawers add a crown above the header; the list must still own all scrolling.
            SkinCatalog.UltimateUnlocked = () => true;
            foreach (var skin in new[] { SkinCatalog.Default, SkinCatalog.Eorzea, SkinCatalog.LiquidGlass }.Concat(SkinCatalog.All.Where(s => s.Ultimate).Select(s => s.Id)))
            foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
            {
                liveConfiguration.Appearance.SelectedSkin = skin;
                liveConfiguration.Appearance.UnlockedEasterEggs.Add(SkinCatalog.LiquidGlass);
                DactTheme.SetCurrent(liveConfiguration.Appearance, true, 3);
                io.FontGlobalScale = scale; io.DisplaySize = new(1440, 920);
                anchor = new(30, 40); mainSize = new(650, Math.Min(740, 450 * scale));
                sectionField.SetValue(ui, 0);
                for (var i = 0; i < 12; i++) Frame();
                var body = DrawerChild("friend-section-scroll");
                var shell = body.ParentWindow;
                var bodyPosition = body.Pos;
                Check(body.ScrollbarY && body.ScrollMax.Y > 0 && !body.ScrollbarX && !shell.ScrollbarY && shell.Scroll.Y == 0,
                    $"Drawer scrolling was not confined to the list: {skin}/{scale}.");
                Check(body.Pos.Y > shell.Pos.Y + 100 * scale, "Scrollbar still extends through the friend header.");
                io.AddMousePosEvent(body.Pos.X + 35 * scale, body.Pos.Y + 15); Frame();
                io.AddMouseWheelEvent(0, -100); for (var i = 0; i < 6; i++) Frame();
                Check(body.Scroll.Y == body.ScrollMax.Y && shell.Scroll.Y == 0 && body.Pos == bodyPosition,
                    "Wheel at the list bottom moved its fixed header or could not reach the end.");
                var scroll = body.Scroll.Y;
                if (output is not null && scale == 1)
                    raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-list-scroll-{skin}-bottom.png"));
                sectionField.SetValue(ui, 2); Frame(); Frame();
                var add = DrawerChild("friend-section-scroll");
                Check(add.ID != body.ID && add.Scroll.Y == 0, "Add tab inherited the friends' scroll offset.");
                sectionField.SetValue(ui, 0); Frame(); Frame();
                Check(body.Scroll.Y == scroll, "Returning to friends lost its scroll position.");
                io.AddMousePosEvent(body.Pos.X + 35 * scale, body.Pos.Y + 15); Frame();
                io.AddMouseWheelEvent(0, 100); for (var i = 0; i < 6; i++) Frame();
                Check(body.Scroll.Y == 0 && shell.Scroll.Y == 0 && body.Pos == bodyPosition,
                    "Wheel at the list top moved its fixed header or could not return to the first friend.");
                if (output is not null && scale == 1)
                    raster.Save(ImGui.GetDrawData(), Path.Combine(output, $"friends-list-scroll-{skin}-top.png"));
            }
            SkinCatalog.UltimateUnlocked = () => false;
            Console.WriteLine("Friend drawer scroll: fixed header, wheel limits and independent tabs passed for nine skins at 75/100/150/200% fonts.");
            DactTheme.SetCurrent(new(), false, 0);
            if (runNotifications)
            {
                BubbleBounds(raster, output);
                ui.Hide(); ChatScrollFrames(raster, output); NotificationFrames(api, controller, raster, output);
            }
        }
        finally { DactTheme.GameAssets = null; SkinCatalog.UltimateUnlocked = () => false; DactTheme.SetCurrent(new(), false, 0); ImGui.DestroyContext(context); }
    }
    private static void BubbleBounds(NativeUiRasterizer raster, string? output)
    {
        var method = typeof(FriendsUiManager).GetMethod("DrawBubble", BindingFlags.NonPublic | BindingFlags.Static)!;
        var io = ImGui.GetIO(); io.DisplaySize = new(1440, 1500);
        foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
        {
            io.FontGlobalScale = scale;
            ImGui.NewFrame(); ImGui.SetNextWindowPos(new(30, 30)); ImGui.SetNextWindowSize(new(680, 1400));
            ImGui.Begin("原生聊天气泡内边距验证", ImGuiWindowFlags.NoSavedSettings);
            foreach (var kind in new[] { "peer", "own", "official" })
            {
                var message = new CloudChatMessage(1, "native", new(kind == "official" ? "official" : "user", "user", "旅行者 · 多行消息"), "peer", 1, Guid.NewGuid(),
                    "今晚刷坐骑，这是一条会自动换行的中文消息，用于验证每一行文字与气泡左右边缘都有足够距离。\nSecond line with a long unbroken URL: https://example.test/abcdefghijklmnopqrstuvwxyz0123456789abcdefghijklmnopqrstuvwxyz0123456789", null, "history", DateTimeOffset.Now, null);
                var list = ImGui.GetWindowDrawList(); var before = list.VtxBuffer.Size;
                method.Invoke(null, [message, kind == "own", null, null, null, null]);
                var after = list.VtxBuffer.Size;
                var textColors = new[] { ImGui.GetColorU32(Vector4.One), ImGui.GetColorU32(new Vector4(.42f, .78f, .96f, 1)), ImGui.GetColorU32(new Vector4(.62f, .69f, .75f, 1)) };
                // Actual emitted ink vertices must remain inside the emitted bubble
                // geometry. This catches cursor/word-wrap regressions, not only a constant.
                var background = ImGui.GetColorU32(kind == "own" ? new Vector4(.09f, .23f, .31f, 1) : new Vector4(.09f, .115f, .15f, 1));
                var left = float.MaxValue; var right = float.MinValue;
                for (var i = before; i < after; i++)
                    if (list.VtxBuffer[i].Col == background) { left = Math.Min(left, list.VtxBuffer[i].Pos.X); right = Math.Max(right, list.VtxBuffer[i].Pos.X); }
                var count = 0;
                for (var i = before; i < after; i++)
                {
                    var v = list.VtxBuffer[i]; if (!textColors.Contains(v.Col)) continue; count++;
                    Check(v.Pos.X >= left + 3 && v.Pos.X <= right - 3, $"{kind} text exceeded 3px padding at scale {scale}: {v.Pos.X} in {left}..{right}");
                }
                Check(count > 0, "Bubble padding test saw no actual text vertices.");
            }
            ImGui.End(); ImGui.Render();
            if (output is not null && scale == 1) raster.Save(ImGui.GetDrawData(), Path.Combine(output, "friends-bubble-padding.png"));
        }
    }
    private sealed class EmptyTexture : ISharedImmediateTexture, IDalamudTextureWrap
    {
        public ImTextureID Handle => default;
        public int Width => 1;
        public int Height => 1;
        public Vector2 Size => Vector2.One;
        public IDalamudTextureWrap GetWrapOrEmpty() => this;
        public IDalamudTextureWrap GetWrapOrDefault(IDalamudTextureWrap? fallback = null) => this;
        public bool TryGetWrap([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IDalamudTextureWrap? wrap, out Exception? exception) { wrap = this; exception = null; return true; }
        public Task<IDalamudTextureWrap> RentAsync(CancellationToken ct = default) => Task.FromResult<IDalamudTextureWrap>(this);
        public IDalamudTextureWrap CreateWrapSharingLowLevelResource() => this;
        public void Dispose() { }
    }
}
