using System.Reflection;

namespace DalamudActCompat.Host;

/// <summary>
/// Lets ACT.FoxTTS speak one line faster or slower. FoxTTS has a single speed for everything it says,
/// so the line borrows it: every voice reads it while it takes the line, and it is put back right after.
/// Callouts come first. One that arrives meanwhile puts the speed back before it is spoken.
/// </summary>
internal sealed class FoxTtsSpeed(object plugin)
{
    // Engine -> where FoxTTS keeps its speed. Google's voice has none, and unknown engines are left alone.
    internal static readonly IReadOnlyDictionary<string, (string Settings, string Member, Func<int, int, int> Scale)> Engines =
        new Dictionary<string, (string, string, Func<int, int, int>)>(StringComparer.Ordinal)
        {
            ["ttsEngineCafe"] = ("CafeTtsSettings", "Rate", Rate),
            ["ttsEngineCafePro"] = ("CafeProTtsSettings", "Speed", Percent),
            ["ttsEngineBaidu"] = ("BaiduTtsSettings", "Speed", (speed, percent) => Steps(speed, percent, 0, 5, 9)),
            ["ttsEngineYoudao"] = ("YoudaoTtsSettings", "Speed", (speed, percent) => Steps(speed, percent, 1, 10, 20)),
            ["ttsEngineXfyun"] = ("XfyunTtsSettings", "Speed", (speed, percent) => Steps(speed, percent, 0, 5, 10)),
            ["ttsEngineAliyun"] = ("AliyunTtsSettings", "Speed", Aliyun),
            ["ttsEngineAzure"] = ("AzureTtsSettings", "Speed", Percent),
            ["ttsEngineSAPI5"] = ("SApi5Settings", "Rate", Rate),
            ["ttsEngineEdge"] = ("EdgeTtsSettings", "Speed", Percent),
            ["ttsEngineBaipiao"] = ("BaipiaoSettings", "Speed", (speed, percent) => Steps(speed, percent, 1, 4, 7)),
        };

    private readonly object gate = new();
    private Loan? current;
    private bool closed;

    public void Speak(Action speak, int percent)
    {
        Loan? loan;
        lock (gate)
        {
            Return(current);
            loan = percent == 100 || closed ? null : Borrow(percent);
            current = loan;
        }

        try
        {
            speak();
        }
        finally
        {
            lock (gate) Return(loan);
        }
    }

    /// <summary>Before FoxTTS saves its settings: a borrowed speed must never end up in the player's file.</summary>
    public void Close()
    {
        lock (gate)
        {
            closed = true;
            Return(current);
        }
    }

    private Loan? Borrow(int percent)
    {
        var settings = Read(plugin, "Settings");
        if (settings is null || Read(settings, "TTSEngine") is not string engine || !Engines.TryGetValue(engine, out var known)) return null;
        if (Read(settings, known.Settings) is not { } voice || Member(voice, known.Member) is not { } member || member.Get() is not int own) return null;
        var scaled = known.Scale(own, percent);
        if (scaled == own) return null;
        member.Set(scaled);
        return new(member, own, scaled);
    }

    private void Return(Loan? loan)
    {
        if (loan is null || !ReferenceEquals(current, loan)) return;
        current = null;
        // The player may have moved FoxTTS's own slider meanwhile, and that counts.
        if (loan.Member.Get() is int now && now == loan.Scaled) loan.Member.Set(loan.Own);
    }

    private static object? Read(object from, string name) => Member(from, name)?.Get();

    // The settings are fields in one class and properties in another.
    private static Accessor? Member(object from, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
        if (from.GetType().GetField(name, flags) is { } field) return new(() => field.GetValue(from), value => field.SetValue(from, value));
        return from.GetType().GetProperty(name, flags) is { } property ? new(() => property.GetValue(from), value => property.SetValue(from, value)) : null;
    }

    private static int Percent(int speed, int percent) => Math.Clamp((int)Math.Round(speed * percent / 100.0), 10, 300);

    // Windows voices speak three times as fast at +10 and a third as fast at -10.
    private static int Rate(int rate, int percent) => Math.Clamp((int)Math.Round(rate + 10 * Math.Log(percent / 100.0, 3)), -10, 10);

    // A few steps around a normal speed, about twice as fast at the top and half as fast at the bottom.
    // Moves by at least one step, or a small change would do nothing.
    private static int Steps(int speed, int percent, int slowest, int normal, int fastest)
    {
        var steps = Math.Log2(percent / 100.0) * (percent > 100 ? fastest - normal : normal - slowest);
        return Math.Clamp(speed + (percent > 100 ? Math.Max(1, (int)Math.Round(steps)) : Math.Min(-1, (int)Math.Round(steps))), slowest, fastest);
    }

    // Aliyun's scale: 0 is normal, 500 twice and -500 half as fast, by one over the speed in between.
    private static int Aliyun(int speed, int percent)
    {
        var times = (speed >= 0 ? 1 / (1 - speed * .001) : 1 / (1 - speed * .002)) * percent / 100.0;
        return Math.Clamp((int)Math.Round((1 - 1 / times) / (times >= 1 ? .001 : .002)), -500, 500);
    }

    private sealed record Accessor(Func<object?> Get, Action<object?> Set);
    private sealed record Loan(Accessor Member, int Own, int Scaled);
}
