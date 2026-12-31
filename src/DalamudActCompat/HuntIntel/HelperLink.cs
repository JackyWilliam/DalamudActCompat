using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using DalamudActCompat.Infrastructure;

namespace DalamudActCompat.HuntIntel;

// 别的插件随时可能被关掉或更新，游戏刚更新时地址也可能对不上。那时当作办不到，不能影响别的功能。
// 带路用到的几个类共用一个，日志里只写第一次出的错。
internal sealed class SafeCalls(Action<string> warn)
{
    private bool failed;

    public bool Ask(Func<bool> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            if (!failed) warn("Hunt travel failed: " + exception);
            failed = true;
            return false;
        }
    }

    public void Do(Action action) => Ask(() => { action(); return true; });
}

// 一个要玩家自己装的插件，现在装没装、开没开。
internal sealed class HelperLink(IDalamudPluginInterface pluginInterface, SafeCalls calls, string plugin, ICallGateSubscriber entry)
{
    private const long CheckInterval = 1_000;
    private (HelperPlugin State, long CheckedAt) known = (HelperPlugin.Missing, long.MinValue / 2);

    // 设置页每帧都会问，而插件列表每次都是新建的。
    public HelperPlugin State
    {
        get
        {
            var time = Environment.TickCount64;
            if (time - known.CheckedAt < CheckInterval) return known.State;
            // 能调用就算打开了，不看名字：有几个改版用同样的接口。
            known = (entry.HasFunction ? HelperPlugin.On
                : calls.Ask(() => pluginInterface.InstalledPlugins.Any(installed => OtherPlugins.Is(installed, plugin))) ? HelperPlugin.Off : HelperPlugin.Missing, time);
            return known.State;
        }
    }
}
