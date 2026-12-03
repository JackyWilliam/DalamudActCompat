using System.Collections;
using System.Reflection;

internal static class MatchaFishingSmokeTests
{
    public static void Run(Assembly assembly, string region, MatchaFishingOpcodes opcodes)
    {
        var events = new List<object>();
        Action<object> receive = events.Add;
        var handlerType = assembly.GetType("Cafe.Matcha.Network.Handler.FishingHandler", true)!;
        var handler = handlerType.GetConstructors().Single().Invoke([receive]);
        var monitorType = assembly.GetType("Cafe.Matcha.Network.NetworkMonitor", true)!;
        var monitor = Activator.CreateInstance(monitorType)!;
        var handlers = (IList)monitorType.GetField("handlers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(monitor)!;
        handlers.Clear();
        handlers.Add(handler);
        var packetType = assembly.GetType("Cafe.Matcha.Network.Packet", true)!;
        var senderType = packetType.GetNestedType("PacketSender")!;
        const uint actor = 0x10000001;
        const long start = 1700000000000L;
        object? Field(object value, string name) => value.GetType().GetField(name)!.GetValue(value);
        object[] Fishing() => events.Where(e => e.GetType().Name == "FishingDTO").ToArray();
        object Last() => Fishing().Last();
        void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException($"Matcha {region} fishing: {message}");
        }
        byte[] Bytes(ushort opcode, int length, params (int Offset, uint Value)[] fields)
        {
            var bytes = new byte[length];
            BitConverter.GetBytes(actor).CopyTo(bytes, 4);
            BitConverter.GetBytes(actor).CopyTo(bytes, 8);
            BitConverter.GetBytes(opcode).CopyTo(bytes, 18);
            foreach (var (offset, value) in fields) BitConverter.GetBytes(value).CopyTo(bytes, 32 + offset);
            return bytes;
        }
        void Send(byte[] bytes, long timestamp, bool client = false)
            => monitorType.GetMethod(client ? "HandleMessageSent" : "HandleMessageReceived")!
                .Invoke(monitor, ["offline-fishing", timestamp, bytes]);
        byte[] Transition(uint kind, uint tug = 0, bool extended = false)
            => Bytes(extended ? opcodes.EventPlay4 : opcodes.EventPlay, extended ? 80 : 72,
                (0, actor), (8, 0x00150001), (12, kind), (28, tug));

        // Exercise the original network entry points, including direction and parser timestamps,
        // while replacing only the callback so no telemetry, toast, or game command is sent.
        Send(Bytes(opcodes.ActorControlSelf, 72, (0, 325), (4, 100)), start - 200);
        Send(Bytes(opcodes.StatusEffectList, 416, (20, 0x2fb)), start - 150);
        Send(Bytes(opcodes.ClientTrigger, 44, (0, 0x2bd), (4, 0)), start - 100, client: true);
        Send(Transition(1, extended: true), start);
        Assert((string?)Field(Last(), "Action") == "cast" && (long?)Field(Last(), "CastTime") == start &&
            (uint?)Field(Last(), "BaitId") == 100 && Field(Last(), "Mooch") is false &&
            Field(Last(), "Chum") is true && Field(Last(), "Snagging") is false,
            "cast lost the confirmed command, bait, status snapshot, or network timestamp.");
        var castId = Field(Last(), "CastId");
        var count = events.Count;
        Send(Transition(1, extended: true), start);
        Assert(events.Count == count, "duplicate cast restarted the timer.");
        Send(Bytes(opcodes.SystemLogMessage, 56, (0, 0x00150001), (4, 1110), (12, 42)), start + 1);
        Assert((uint?)Field(Last(), "PlaceId") == 42, "SystemLogMessage did not update the fishing location.");
        Send(Transition(5, 294), start + 5000);
        Assert((string?)Field(Last(), "Action") == "bite" && (int?)Field(Last(), "Tug") == 3 &&
            (long?)Field(Last(), "BiteTime") == start + 5000, "bite lost tug or time.");
        Assert(events.Count(e => e.GetType().Name == "FishBiteDTO") == 1, "legacy FishBite event was lost.");
        Send(Transition(5, 294), start + 5000);
        Assert(events.Count(e => e.GetType().Name == "FishBiteDTO") == 1, "duplicate bite was emitted.");
        Send(Transition(6), start + 6000);
        Send(Transition(2), start + 6200);
        if (opcodes.FishCaught is { } fishCaught)
        {
            Send(Bytes(fishCaught, 48, (0, 12345)), start + 6500);
            Assert((string?)Field(Last(), "Action") == "catch" && (uint?)Field(Last(), "FishId") == 12345 &&
                Equals(Field(Last(), "CastId"), castId) && (long?)Field(Last(), "HookTime") == start + 6000,
                "hook/reel/catch did not retain the cast identity.");

            count = events.Count;
            Send(Bytes(fishCaught, 48, (0, 12345)), start + 6500);
            Send(Transition(4), start + 7000);
        }
        else
        {
            // No verified FishCaught number on this build: the previous build's number is an
            // unrelated packet now and must not be reported as a catch. The cast then ends at
            // "ready" like any cast whose catch packet never arrived.
            count = events.Count;
            Send(Bytes(MatchaFishingOpcodes.StaleFishCaught758, 48, (0, 12345)), start + 6500);
            Assert(events.Count == count, "a stale FishCaught opcode was parsed as a catch.");
            Send(Transition(4), start + 7000);
            Assert((string?)Field(Last(), "Action") == "end" && Equals(Field(Last(), "CastId"), castId),
                "ready did not finish the cast that had no catch packet.");
            count = events.Count;
        }

        Send(Transition(1)[..60], start + 7100);
        Send(Transition(1), start + 7200, client: true);
        Assert(events.Count == count, "duplicate catch, truncated, or wrong-direction packet emitted an event.");

        // Missing client-side information must remain unknown, not be guessed as ordinary bait.
        Send(Bytes(opcodes.ClientTrigger, 44, (0, 0x2bd), (4, 0)), start + 7900);
        Send(Transition(1), start + 8000);
        Assert(Field(Last(), "Mooch") is null && Field(Last(), "BaitId") is null,
            "server-direction ClientTrigger was incorrectly accepted.");
        Send(Bytes(opcodes.SystemLogMessage, 56, (0, 0x00150001), (4, 1121), (12, 777)), start + 8010);
        Assert(Field(Last(), "Mooch") is true && (uint?)Field(Last(), "BaitId") == 777,
            "server-confirmed mooch bait was lost.");
        Send(Transition(4), start + 9000);
        Assert((string?)Field(Last(), "Action") == "end", "ready did not finish the failed cast.");
        Send(Transition(3), start + 9500);
        Assert((string?)Field(Last(), "Action") == "quit", "fishing exit was lost.");
        var reset = Activator.CreateInstance(packetType, Enum.Parse(senderType, "Server"), Bytes(opcodes.InitZone, 168), start + 10000)!;
        Assert(handlerType.GetMethod("Handle")!.Invoke(handler, [reset]) is false &&
            (string?)Field(Last(), "Action") == "reset", "zone reset consumed the normal zone handler.");
        var catchStep = opcodes.FishCaught is null ? "no-catch end" : "catch";
        Console.WriteLine($"Matcha {region}: cast/bite/hook/reel/{catchStep}/end/quit/reset, bait/status/mooch, timestamps, duplicates, and direction passed.");
    }
}

// ClientTrigger is the raw client-direction opcode; Matcha's table stores it with the 0x8000 bit.
// FishCaught is null while a build has no verified number for it.
internal sealed record MatchaFishingOpcodes(
    ushort EventPlay,
    ushort EventPlay4,
    ushort ActorControlSelf,
    ushort StatusEffectList,
    ushort ClientTrigger,
    ushort SystemLogMessage,
    ushort? FishCaught,
    ushort InitZone)
{
    public const ushort StaleFishCaught758 = 0x0127;

    // CN (7.59) and Global (7.58 hotfix) share the 2026.11.25 build; values follow the Host's
    // Matcha table (CN client dump, Yarukon/FFXIVNetworkOpcodes 4a63f09). FishCaught is not in
    // that dump and comes from FFXIVOpcodes' corrected 7.58h list (ae2d245).
    public static MatchaFishingOpcodes Patch758Hotfix { get; } =
        new(0x015C, 0x03B4, 0x034E, 0x0393, 0x0125, 0x02E2, 0x0235, 0x00CA);
}
