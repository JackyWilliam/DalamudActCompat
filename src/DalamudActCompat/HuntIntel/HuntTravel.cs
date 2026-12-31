using DactAccount.Protocol;
using DalamudActCompat.UI;

namespace DalamudActCompat.HuntIntel;

internal enum HuntSay
{
    // 只在聊天栏说一句。
    Quietly,
    // 屏幕边上也要显示：玩家在等，或者不会再动了，只看聊天栏很容易错过，会以为坏了。
    Visibly,
    // 同上，而且再点一次就能接着去。
    CanRetry,
}

// 点一条情报之后自动过去：不在这个服务器就先换过去，再传送到那张地图，骑上坐骑，走过去。寻路、换服务器和副本区由 HuntGuide 里的插件做。
// 只在玩家点了之后才动，随时能停。
internal sealed class HuntTravel(Func<HuntIntelSettings> settings, IHuntTraveller player, Func<HuntGuide> choose, HuntText names, UiText text,
    Action<string, HuntItem, HuntSay> say, Func<long>? clock = null)
{
    // 狩猎怪停在远处：先到的人不该替大家开怪，也不该落在怪的脸上。FATE 要走进圈里。
    private const float MarkRange = 20;
    private const float FateRange = 5;
    // 这么近就直接走过去，上坐骑反而慢。
    private const float WorthMounting = 60;
    private const long TeleportTimeout = 30_000;
    private const long MapTimeout = 300_000;
    private const long MapPatience = 3_000;
    // 只是先算一遍，算不完也能出发。
    private const long WayTimeout = 15_000;
    private const long MountTimeout = 6_000;
    private const long MountInterval = 1_000;
    // 骑上之后要过一会儿才能起飞，太早找路会变成在地上跑。
    private const long MountSettles = 700;
    private const long StopSettles = 1_000;
    // 换服务器可能要排很久的队，载入的时间不算在内。
    private const long WorldTimeout = 900_000;
    private const long InstanceTimeout = 60_000;
    // 刚传送到时，以太之光可能还没出现。
    private const long AetherytePatience = 3_000;
    // Lifestream 做完一步到开始下一步之间会空一下，到了新的服务器也要等游戏缓过来。
    private const long ChangeSettles = 1_500;

    private enum Stage { ChangingWorld, Teleporting, Crossing, ChangingInstance, GettingReady, Moving }

    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    // 出发时选定，走到一半不换。没出发过时用不到。
    private HuntGuide guide = null!;
    private Stage stage;
    private long since;
    // 上次按坐骑的时间，还没按过时是空的。
    private long? lastTry;
    private long steadySince;
    private bool toldAboutMap;
    // 开始找路的时间，还没开始时是空的。
    private long? wayAskedAt;
    private int from;
    // 怎么说过的。只在聊天栏里说过的不算数：点列表的人在等它动，屏幕边上还要再说。
    private HuntSay? explainedNavigation;
    private bool explainedWorldTravel;
    // 正在替我们换服务器或副本区的。没叫过就不能去停它，那可能是玩家自己在用。
    private IHuntChanger? changing;

    // 冷却好了、还没有人看到的：到了地图也没有它在哪里的消息可等。
    private bool isReady;
    // 没有带路的插件也去：能换的服务器、能传送的地图照样去，最后一段玩家自己走。
    private bool evenWithoutNavigation;

    public HuntItem? Target { get; private set; }

    // 现在在做哪一步，显示在「正在前往」下面。已经在路上就看得见自己在动，不用说。
    public string? Step => Target is null ? null : stage switch
    {
        Stage.ChangingWorld => text.Get("正在换服务器", "Changing worlds"),
        Stage.Teleporting => text.Get("正在传送", "Teleporting"),
        Stage.ChangingInstance => text.Get("正在切换副本区", "Changing instances"),
        Stage.GettingReady when IsMapReady => text.Get("准备出发", "Getting ready"),
        Stage.GettingReady when guide.Preparation?.MapProgress is > 0 and <= 1 and var done => text.Format($"正在准备路线 {(int)(done * 100)}%", $"Preparing the route, {(int)(done * 100)}%"),
        Stage.GettingReady => text.Get("正在准备路线", "Preparing the route"),
        _ => null,
    };

    private bool IsMapReady => guide.Preparation?.IsMapReady ?? true;

    // 位置已经在地图上标好了，这里只负责过去。
    public void Go(HuntItem item, bool ready = false, bool evenWithoutNavigation = false)
    {
        Stop();
        isReady = ready;
        this.evenWithoutNavigation = evenWithoutNavigation;
        if (!settings().Travel || item.State == HuntState.Ended) return;
        guide = choose();
        if (guide.Navigator.State != HelperPlugin.On && !evenWithoutNavigation)
        {
            ExplainNavigation(item, HuntSay.Visibly);
            return;
        }
        if (item.Elsewhere)
        {
            say(text.Get("它在另一个场次里，没法直接过去。", "It is in another instance that cannot be reached from here."), item, HuntSay.Visibly);
            return;
        }
        Target = item;
        if (item.World > 0 && item.World != player.World) StartChangingWorld(item);
        else GoToMap(item);
    }

    private void ExplainNavigation(HuntItem item, HuntSay how)
    {
        // 不想装的玩家不用每点一次都看一遍，设置页上一直写着。
        if (explainedNavigation == HuntSay.Visibly || explainedNavigation == how) return;
        explainedNavigation = how;
        say(guide.Navigator.State == HelperPlugin.Off
            ? text.Format($"{guide.Navigator.Name} 已经安装但没有打开，在插件安装器里打开它，点一下情报就能自动寻路过去。", $"{guide.Navigator.Name} is installed but switched off. Enable it in the plugin installer to travel to a report by clicking it.")
            : text.Format($"安装并打开 {guide.Navigator.Name} 后，点一下情报就能自动寻路过去。安装方法在狩猎情报的设置里。", $"With {guide.Navigator.Name} installed and enabled, clicking a report takes you there. The hunt intel settings explain how to install it."), item, how);
    }

    private void StartChangingWorld(HuntItem item)
    {
        var world = names.World(item.World);
        if (guide.Worlds.State != HelperPlugin.On || !guide.Worlds.CanVisit(item.World))
        {
            End(text.Format($"它在{world}服务器，先换到那个服务器，再点一次就会自动过去。", $"It is on {world}. Travel to that world first, then click it again."));
            // 和带路的一样只说一次。
            if (guide.Worlds.State == HelperPlugin.On || explainedWorldTravel) return;
            explainedWorldTravel = true;
            say(text.Format($"安装并打开 {guide.Worlds.Name} 后，会自动换服务器。安装方法在狩猎情报的设置里。", $"With {guide.Worlds.Name} installed and enabled, the world is changed for you. The hunt intel settings explain how to install it."), item, HuntSay.Quietly);
        }
        else if (player.IsInDuty)
        {
            End(text.Format($"它在{world}服务器，现在换不了。离开这里后再点一次。", $"It is on {world}, and you cannot change worlds from here. Click it again once you have left."));
        }
        else if (player.IsInParty)
        {
            SayParty(item);
        }
        else if (guide.Worlds.ChangeWorld(item.World) is { Went: false } refused)
        {
            End(refused.Why is { Length: > 0 } why ? text.Format($"{guide.Worlds.Name}没有换服务器：{why}", $"{guide.Worlds.Name} did not change worlds: {why}")
                : text.Format($"{guide.Worlds.Name} 正在做别的事，等它做完再点一次。", $"{guide.Worlds.Name} is busy with something else. Click it again once it is done."));
        }
        else
        {
            changing = guide.Worlds;
            steadySince = 0;
            Enter(Stage.ChangingWorld);
            // 会先被带到主城的以太之光，不说一声会以为去错了地方。
            say(text.Format($"正在换到{world}服务器，到了就去{names.Map(item)}。", $"Changing to {world} first, then on to {names.Map(item)}."), item, HuntSay.Quietly);
        }
    }

    // Lifestream 默认会替玩家退队，不能因为点了一条情报就把人带出小队。
    private void SayParty(HuntItem item)
    {
        var world = names.World(item.World);
        End(text.Format($"它在{world}服务器。在小队里或正在招募时不能换过去，退出后再点一次。", $"It is on {world}. You cannot change worlds while you are in a party or recruiting. Leave it, then click again."));
    }

    private void GoToMap(HuntItem item)
    {
        if (player.Territory == item.Territory)
        {
            Arrive(item);
            return;
        }
        var map = names.Map(item);
        if (player.IsInDuty)
        {
            End(text.Format($"现在不能传送，离开后再点一次就会去{map}。", $"You cannot teleport from here. Click it again once you have left to go to {map}."));
            return;
        }
        from = player.Territory;
        switch (player.TeleportTo(item.Territory, item.X, item.Z))
        {
            case HuntTeleport.None or HuntTeleport.AlreadyNearby when guide.Crossing is not null && !item.PositionUnknown:
                Cross(guide.Crossing, item);
                break;
            case HuntTeleport.None:
                EndOrWalk(text.Format($"没有能传送到{map}的以太之光，先自己过去，再点一次就会自动寻路。", $"There is no aetheryte you can teleport to in {map}. Go there yourself, then click it again."),
                    text.Format($"没有能传送到{map}的以太之光，要自己过去。", $"There is no aetheryte you can teleport to in {map}. Go there yourself."));
                break;
            case HuntTeleport.AlreadyNearby:
                SayNextMap(map);
                break;
            default:
                Enter(Stage.Teleporting);
                break;
        }
    }

    public void Stop()
    {
        if (Target is null) return;
        Target = null;
        // 传送的读条由玩家自己走一步就能打断，这里只停带路的插件。
        if (stage is Stage.Moving or Stage.Crossing) guide.Navigator.Stop();
        if (wayAskedAt is not null) guide.Preparation?.StopFindingWay();
        wayAskedAt = null;
        if (changing is { IsChanging: true }) changing.Stop();
        changing = null;
    }

    // 每帧调用；没有要去的地方时什么都不做。
    public void Update()
    {
        if (Target is not { } item) return;
        var time = now();
        if (player.IsLoading)
        {
            // 传送、换服务器和换副本区时本来就要载入，多久都等。会换地图的走着走着也会载入，
            // 比如传送到近一点的以太之光。别的时候载入，说明玩家去了别处。
            if (stage is Stage.Teleporting or Stage.Crossing or Stage.ChangingWorld or Stage.ChangingInstance || stage == Stage.Moving && guide.Crossing is not null) (since, steadySince) = (time, 0);
            else Stop();
            return;
        }
        // 到了那张地图以后全靠带路的插件，它没了就停。
        if (!settings().Travel || (guide.Navigator.State != HelperPlugin.On && (!evenWithoutNavigation || stage is Stage.GettingReady or Stage.Moving or Stage.Crossing)))
        {
            Stop();
            return;
        }
        switch (stage)
        {
            case Stage.ChangingWorld:
                ChangeWorld(item, time);
                break;
            case Stage.ChangingInstance:
                ChangeInstance(item, time);
                break;
            case Stage.Teleporting when player.Territory == item.Territory:
                Arrive(item);
                break;
            case Stage.Teleporting when player.Territory != from && guide.Crossing is not null && !item.PositionUnknown:
                Cross(guide.Crossing, item);
                break;
            case Stage.Crossing when player.Territory == item.Territory:
                // 到了那张地图，重新看副本区、停在多远，和平时传送过来一样。
                guide.Navigator.Stop();
                Arrive(item);
                break;
            case Stage.Crossing:
                Follow(item, time);
                break;
            case Stage.Teleporting when player.Territory != from:
                SayNextMap(names.Map(item));
                break;
            case Stage.Teleporting when time - since > TeleportTimeout:
                End(text.Get("没能传送过去，再点一次可以重试。", "The teleport did not go through. Click it again to retry."));
                break;
            case Stage.GettingReady:
                GetReady(item, time);
                break;
            case Stage.Moving:
                Follow(item, time);
                break;
        }
    }

    private void ChangeWorld(HuntItem item, long time)
    {
        // 排队时进了副本，就是不去了。
        if (player.IsInDuty) Stop();
        // Lifestream 排队时会重试，每次都可能替玩家退队。
        else if (player.IsInParty) SayParty(item);
        else if (StillChanging(time, WorldTimeout)) return;
        else if (player.World == item.World && changing is not { IsChanging: true })
        {
            changing = null;
            GoToMap(item);
        }
        else
        {
            var world = names.World(item.World);
            End(text.Format($"没能换到{world}服务器，再点一次可以重试。", $"The change to {world} did not go through. Click it again to retry."));
        }
    }

    private void ChangeInstance(HuntItem item, long time)
    {
        if (changing is null)
        {
            if (guide.Instances.CanChangeInstance)
            {
                changing = guide.Instances;
                steadySince = 0;
                guide.Instances.ChangeInstance(item.Instance);
            }
            else if (time - since > AetherytePatience) SayInstance(item);
        }
        // 满了的副本区进不去，Lifestream 会一直试。
        else if (StillChanging(time, InstanceTimeout)) return;
        else if (player.Instance == item.Instance && changing is not { IsChanging: true })
        {
            changing = null;
            Arrive(item);
        }
        else SayInstance(item);
    }

    private bool StillChanging(long time, long limit)
    {
        if (changing is { IsChanging: true })
        {
            steadySince = 0;
            return time - since <= limit;
        }
        if (steadySince == 0) steadySince = time;
        return time - steadySince < ChangeSettles;
    }

    private void SayInstance(HuntItem item)
        => EndOrWalk(text.Format($"它在副本区 {item.Instance}，到以太之光旁切换过去，再点一次就会自动寻路。", $"It is in instance {item.Instance}. Switch to it at an aetheryte, then click it again."),
            text.Format($"它在副本区 {item.Instance}，到以太之光旁切换过去，剩下的路要自己走。", $"It is in instance {item.Instance}. Switch to it at an aetheryte; the rest of the way is on foot."));

    private void Arrive(HuntItem item)
    {
        // 紧急遭遇战所在的地方没有服务器，也没有能切换的副本区。
        if (item.World > 0 && item.Instance > 0 && player.Instance != item.Instance)
        {
            if (guide.Instances.State == HelperPlugin.On) Enter(Stage.ChangingInstance);
            else SayInstance(item);
            return;
        }
        if (item.PositionUnknown)
        {
            End(!isReady ? text.Get("它就在这张地图上，具体位置还没人看见。列表里有了坐标后，再点一次就会自动过去。",
                    "It is somewhere on this map, but nobody has seen the exact spot yet. Once the list shows coordinates, click it again to go there.")
                : item.Kind == HuntKind.A ? text.Get("就是这张地图。还没有人看到它，要自己找。", "This is the map. Nobody has seen it yet, so it is up to you to find it.")
                : text.Get("就是这张地图。还没有人看到它，出现的条件要自己凑。", "This is the map. Nobody has seen it yet, and what makes it appear is up to you."), HuntSay.Visibly);
            return;
        }
        if (guide.Navigator.State != HelperPlugin.On)
        {
            End(text.Get("就是这张地图。剩下的路要自己走，位置已经标在地图上。", "This is the map. The rest of the way is on foot; the position is flagged on your map."), HuntSay.Visibly);
            ExplainNavigation(item, HuntSay.Quietly);
            return;
        }
        toldAboutMap = false;
        (lastTry, steadySince) = (null, 0);
        Enter(Stage.GettingReady);
    }

    // 等地图、骑坐骑、找路同时做，哪样都不用等别的做完才开始。
    private void GetReady(HuntItem item, long time)
    {
        if (player.DistanceTo(item.X, item.Z) <= Range(item))
        {
            Stop();
            return;
        }
        var canGo = MountUp(item, time);
        if (!IsMapReady)
        {
            if (time - since > MapTimeout)
            {
                End(text.Format($"{guide.Navigator.Name} 还没准备好这张地图，过一会儿再点一次。", $"{guide.Navigator.Name} has not finished preparing this map. Click it again in a while."));
            }
            else if (!toldAboutMap && time - since > MapPatience)
            {
                // 第一次去一张地图时可能要好几分钟，不说一声会以为坏了。
                toldAboutMap = true;
                say(text.Format($"{guide.Navigator.Name} 正在准备这张地图，好了就出发。第一次来会久一点。", $"{guide.Navigator.Name} is preparing this map and you will set off once it is done. The first visit takes longer."), item, HuntSay.Visibly);
            }
            return;
        }
        if (wayAskedAt is null)
        {
            wayAskedAt = time;
            guide.Preparation?.FindWay(item.X, item.Z);
        }
        if (canGo && (guide.Preparation is not { IsFindingWay: true } || time - wayAskedAt > WayTimeout)) Move(item);
    }

    // 返回 true 表示坐骑这边不用再等了。
    private bool MountUp(HuntItem item, long time)
    {
        if (player.IsMounted)
        {
            // 来的时候就骑着，不用等它站稳。
            if (lastTry is null) return true;
            if (steadySince == 0) steadySince = time;
            return time - steadySince >= MountSettles;
        }
        steadySince = 0;
        // 战斗中或没有坐骑时骑不上，走过去也行。
        if (!player.CanMountHere || player.DistanceTo(item.X, item.Z) < WorthMounting || time - since > MountTimeout) return true;
        if (lastTry is null || time - lastTry >= MountInterval)
        {
            lastTry = time;
            player.Mount();
        }
        return false;
    }

    private void Move(HuntItem item)
        => SetOff(guide.Navigator.MoveTo(item.X, item.Z, Range(item)), Stage.Moving);

    // 那张地图没有以太之光，让会换地图的自己走进去。
    private void Cross(IHuntCrossing crossing, HuntItem item)
        => SetOff(crossing.CrossTo(item.Territory, item.X, item.Z), Stage.Crossing);

    private void SetOff(HuntStart start, Stage next)
    {
        if (!start.Went)
        {
            End(start.Why is { Length: > 0 } why ? text.Format($"{guide.Navigator.Name}没有出发：{why}", $"{guide.Navigator.Name} did not set off: {why}")
                : text.Format($"{guide.Navigator.Name} 找不到过去的路，位置已经标在地图上。", $"{guide.Navigator.Name} found no way there. The position is flagged on your map."));
            return;
        }
        Enter(next);
        steadySince = 0;
    }

    private void Follow(HuntItem item, long time)
    {
        if (guide.Navigator.IsMoving)
        {
            steadySince = 0;
            return;
        }
        // 找路和起步之间有一小段既不在找也不在走。
        if (steadySince == 0) steadySince = time;
        if (time - steadySince < StopSettles) return;
        // 目标会走动，差一点也算到了。
        if (player.Territory == item.Territory && player.DistanceTo(item.X, item.Z) <= Range(item) + 15) Stop();
        // 途中进了它走不了的地方，比如排到了副本，就是不去了。
        else if (!guide.Navigator.WorksHere) Stop();
        else End(guide.Navigator.WhyStopped is { } why ? text.Format($"停在半路了（{why}），再点一次可以继续。", $"It stopped on the way ({why}). Click it again to go on.")
            : text.Get("停在半路了，再点一次可以继续。", "It stopped on the way. Click it again to go on."));
    }

    private static float Range(HuntItem item) => item.Kind is HuntKind.Fate or HuntKind.Engagement ? FateRange : MarkRange;

    private void SayNextMap(string map)
        => EndOrWalk(text.Format($"{map}没有以太之光，这里最近。走进{map}后再点一次就会自动寻路。", $"{map} has no aetheryte; this is the closest place. Walk into {map}, then click it again."),
            text.Format($"{map}没有以太之光，这里最近，剩下的路要自己走。", $"{map} has no aetheryte; this is the closest place. The rest of the way is on foot."));

    // 没有带路的插件时，再点一次也不会自动寻路。
    private void EndOrWalk(string message, string walk)
    {
        if (guide.Navigator.State == HelperPlugin.On) End(message);
        else End(walk, HuntSay.Visibly);
    }

    private void Enter(Stage next) => (stage, since) = (next, now());

    private void End(string message, HuntSay how = HuntSay.CanRetry)
    {
        var item = Target!;
        Stop();
        say(message, item, how);
    }
}
