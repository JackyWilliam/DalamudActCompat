namespace DalamudActCompat.UI;

public sealed partial class HelpWindow
{
    private void DrawHuntIntel()
    {
        DrawPageHeader(
            text.Get("狩猎情报", "Hunt intel"),
            text.Get("和其他玩家共享狩猎怪、FATE 和紧急遭遇战的位置。默认打开，随时可以关掉。", "Share where hunt marks, FATEs and critical engagements are. On by default; you can switch it off at any time."));
        DrawCard("help-hunts-start", text.Get("怎么用", "How to use it"), () => Steps(
            text.Get("点侧栏「狩猎情报」，就能看到你和别人找到的目标，可以按狩猎怪、FATE 和紧急遭遇战筛选。",
                "Click Hunt intel in the sidebar to see the list of what you and others have found. You can filter it by marks, FATEs and engagements."),
            text.Get("不想用，就在这一页最上面关掉「启用狩猎情报」。只是不想上传，就关掉旁边的「共享我看到的」，照样能看到别人共享的。",
                "If you do not want it, switch off Enable hunt intel at the top of that page. To stop uploading only, switch off Share what I see beside it; you still see what others share."),
            text.Get("跑图时点右上角的弹出按钮，或输入 /actcompat hunt，用小窗看列表，不用一直开着 DACT。",
                "While travelling, use the pop-out button at the top right or /actcompat hunt to keep the list in a small window without leaving DACT open."),
            text.Get("在「设置」里选看哪些目标和服务器、怎么提醒，改了马上生效。想一步一步选，点「带我设置一遍」。",
                "Under Settings, choose the targets and worlds to show and how you are alerted. Changes apply at once. To go through it step by step, click Walk me through it.")));
        DrawCard("help-hunts-list", text.Get("看懂列表", "Reading the list"), () => Bullets(
            text.Get("点一条情报，会打开游戏地图并标出位置。标好后在聊天里输入 <flag>，就能把位置发给别人。",
                "Click an entry to open the game map with a flag on it. Type <flag> in chat afterwards to send the position to others."),
            text.Get("不想看哪个 FATE，就在列表里右键点它，以后不再显示，也不提醒。想看了，到「设置 → 看哪些」里重新勾上；那里没有的，在下面的「更多筛选」里。",
                "Right-click a FATE you never do and it is no longer listed or alerted. To see it again, check it under Settings, What to show, or under More filters there if it is not listed."),
            text.Get("S 级、SS 级和特殊 FATE 可以按版本勾，展开后也能逐个勾。新月岛、博兹雅和优雷卡里的，你人在里面时才显示和提醒：博兹雅的 FATE 可以一层一层勾，优雷卡可以只看幸福兔，新月岛可以只看魔法罐。",
                "Ranks S and SS and special FATEs can be picked by expansion, or one by one once unfolded. What is inside the Occult Crescent, Bozja and Eureka only shows and alerts while you are there: in Bozja you can pick FATEs zone by zone, and in the other two only those that lead to treasure."),
            text.Get("进行中的会写上血量、FATE 进度或紧急遭遇战的人数。别人报来的会晚一点，看旁边写的是多久以前。",
                "Targets under way also show their health, a FATE's progress or the number of players in an engagement. What others report arrives a little later; go by the time shown beside it."),
            text.Get("列出来的不会因为你换地图、换服务器或者换大区就没了，前提是「服务器」里仍然选着那边：FATE 留到结束，怪留到有人说它死了，没有消息时最多一小时。旁边写着多久以前有人看到，越久越可能已经没了，超过 10 分钟的不会再提醒。",
                "Listed targets do not go away because you change map, world or data center, as long as that world is still chosen under Worlds: a FATE stays until it ends, a mark until somebody says it was killed, or for an hour at most without news. The time beside it says when somebody last saw it; the longer ago, the more likely it is gone, and after 10 minutes there is no alert for it any more."),
            text.Get("地图上刷出 S 级、SS 级或者 SS 先兆时，游戏会给整张地图的人发系统消息。那张地图上只要有一个人打开了共享，大家就能马上收到。这时可能还没人看见它在哪，会写着「位置未知」，有人看见后会补上坐标。",
                "When a rank S mark, a rank SS mark or its minions appear, the game tells everybody on that map. One player there who shares is enough for everyone to hear of it at once. Nobody may have seen where it is by then, so it says exact spot unknown until somebody has."),
            text.Get("每条右下角写着有几个人看到。「仅 1 人看到」的还没有别人确认，可能有误；人越多越可靠。",
                "How many players have seen a target is at the bottom right of its entry. With only one nobody else has confirmed it and it may be wrong; the more, the more reliable."),
            text.Get("「可以去刷的」是按上次击杀时间算的：冷却差不多了，但还没有人看到。S 级出现的条件要自己凑；A 级和特殊 FATE 会自己出现，有的 FATE 要先做完前面的。写着「可能」的，最晚到旁边写的时间一定好。点一下就打开那张地图；装了 vnavmesh 的话会传送过去。",
                "Targets to spawn are worked out from their last kills: the respawn time has come, but nobody has seen them. What makes a rank S appear is up to you; rank A marks and special FATEs come by themselves, some FATEs only after the ones before them. One marked May be or Maybe is certain after the time beside it. Click one to open its map, and with vnavmesh to teleport there."),
            text.Get("特殊 FATE 和 A 级到了时间，但刚有 DACT 玩家去看过、没看到，就先不列，约 10 分钟后再列。FATE 只要人在那张地图上就看得到；A 级要走近才看得到，得把它会出现的地方都走过才算。S 级没人看到很正常，不会这样撤下。",
                "A special FATE or rank A mark whose time has come is left out for about 10 minutes when a DACT player just looked for it and it was not there. For a FATE being on its map is enough; a rank A only shows up close, so it takes somebody passing every place where it can appear. Rank S marks are never left out: nobody seeing one is normal."),
            text.Get("要列出哪几类，在「设置 → 看哪些」里选；要不要提醒，在「怎么提醒」里改。A 级太多，只列出，不提醒。",
                "Choose which kinds to list under Settings, What to show, and whether to be alerted under How to alert you. There are too many rank A marks for alerts, so they are only listed."),
            text.Get("「其他场次」表示目标在另一个场次里，你不一定进得去。",
                "Another instance means the target is in a different instance that you may not be able to enter.")));
        DrawCard("help-hunts-travel", text.Get("自动寻路过去", "Travelling there"), () => Bullets(
            text.Get("安装并打开 vnavmesh 后，点一条情报就会自动过去：在别的地图就先传送（照常花金币），再骑上坐骑出发。安装方法写在「设置」里。",
                "With vnavmesh installed and enabled, clicking an entry takes you there: it teleports first if the target is on another map, at the usual cost, then mounts up and sets off. How to install it is written under Settings."),
            text.Get("目标在别的服务器或别的副本区时，再安装并打开 Lifestream，就会先自动换过去；在小队里或正在招募时不会换服务器。没有 Lifestream 就要自己换，之后再点一次。",
                "If the target is on another world or in another instance, Lifestream, once installed and enabled as well, changes there first, though never to another world while you are in a party or recruiting. Without it, change there yourself and click the entry again."),
            text.Get("聊天栏提醒的最后有「点我过去」，点了就换服务器、传送、走过去。没有 vnavmesh 也能用，只是最后一段要自己走。要先在「设置 → 怎么提醒」里勾上聊天栏。",
                "Alerts in chat end in [Go there]: click it to change worlds, teleport and walk there. It also works without vnavmesh, except that you walk the last stretch yourself. First check Chat line under Settings, How to alert you."),
            text.Get("想停下，点屏幕边上的「正在前往」，战斗中也点得到；或者在聊天里输入 /vnav stop。想自己一走就停，到 vnavmesh 的设置里打开玩家移动时停下的选项。已经排上队换服务器的，停下后游戏还是会换过去。",
                "To stop, click On the way at the screen edge, also in combat, or type /vnav stop in chat. To stop as soon as you move yourself, switch on that option in vnavmesh's own settings. If the game has already queued you for another world, it still takes you there."),
            text.Get("第一次去一张地图，vnavmesh 要先准备路线，可能要等半分钟到几分钟，屏幕边上会写着准备到几成；以后再去就快了。只知道在哪张地图、不知道具体位置的，到了地图就停下，并写明原因。",
                "On your first visit to a map, vnavmesh has to prepare the route, which can take from half a minute to several minutes; the screen edge shows how far it is. Later visits are quick. When only the map is known and not the exact spot, it stops at the map and says why."),
            text.Get("在「设置 → 点一条情报后」里可以换成探路者带路（Beta）。它自己会换服务器，也会走进没有以太之光的地图；想停下，点「正在前往」或输入 /findaway stop。Beta 就是还在测试，可能走错、卡住或停在半路，不好用就换回 vnavmesh。",
                "Under Settings, When you click a report, you can let Pathfinder lead the way instead (Beta). It changes worlds by itself and also walks into maps without an aetheryte. To stop, click On the way or type /findaway stop. Beta means it is still being tested: it may take a wrong turn, get stuck or stop on the way. If it does, switch back to vnavmesh."),
            text.Get("狩猎怪会停在 20 米外，不会替你开怪。不想自动移动，就在同一个地方关掉。",
                "It stops 20 yalms from a mark and never attacks for you. If you do not want to be moved, switch it off in the same place.")));
        DrawCard("help-hunts-kills", text.Get("上次击杀", "Last kills"), () => Bullets(
            text.Get("列出狩猎怪和特殊 FATE 上次是什么时候被打掉的，可以切换到同一大区的其他服务器。",
                "Lists when hunt marks and special FATEs were last killed. You can switch to the other worlds of your data center."),
            text.Get("时间从哪里来会写在这一页上。没人看到的击杀不会有记录，超过 30 天的多半是漏记了。",
                "The page says where the times come from. A kill nobody saw is not recorded, so one older than 30 days was most likely missed.")));
        DrawCard("help-hunts-privacy", text.Get("会上传什么", "What is uploaded"), () => Paragraph(text.Get(
            "「共享我看到的」默认打开，打开时会上传：目标是什么、所在的服务器和地图、坐标、状态（含血量、进度和参加人数）和时间；还有你所在的地图上，哪个到了时间的特殊 FATE 现在没有。不上传角色名、你自己的位置、聊天和队友，也不会告诉别人是谁报的。PvP 里不读取也不提醒。",
            "While Share what I see is on, as it is by default: the target, its world, map, coordinates, state (with its health, progress or number of players) and time, and which special FATE that is due is not on the map you are on. Your character name, your own position, chat and party are never uploaded, and nobody is told who reported it. In PvP nothing is read and there are no alerts.")));
    }
}
