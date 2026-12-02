using System.Buffers.Binary;
using System.Reflection;
using DalamudActCompat.Plugin;
using DalamudActCompat.Protocol;
using IINACT.Network;
using Machina.FFXIV;
using Machina.FFXIV.Headers.Opcodes;
using Unscrambler;
using Unscrambler.Constants;
using Unscrambler.Unscramble;
using Unscrambler.Unscramble.Versions;

internal static class Patch758HotfixSmokeTests
{
    // Global 7.58 hotfix, CN 7.59 and KR all shipped as the same 2026.11.25 build.
    private const string Version = "2026.11.25.0000.0000";
    private const int TableSize = 215 * sizeof(int);

    public static void Run()
    {
        // Unscrambler.XIV 7.58.1 (perchbirdd/unscrambler cf00f70, Constants758h1). The key-table
        // RVA and size are also what a reporting Global client discovered at runtime
        // (0x2323F80, 0x35C bytes) while DACT 1.0.1.3 still rejected the build.
        const uint globalKeyTableOffset = 0x2323F80;
        // The CN executable has not been measured for this build. CN therefore keeps scanning
        // its own table, and this stand-in only has to survive the runtime path unchanged.
        const uint chineseKeyTableStandIn = 0x2320000;

        var expected = new Dictionary<string, int>
        {
            ["PlayerSpawn"] = 0xD1, ["NpcSpawn"] = 0x12C, ["NpcSpawn2"] = 0x19F,
            ["ActionEffect01"] = 0x34A, ["ActionEffect08"] = 0x368,
            ["ActionEffect16"] = 0x2BC, ["ActionEffect24"] = 0x78, ["ActionEffect32"] = 0x69,
            ["StatusEffectList"] = 0x393, ["StatusEffectList3"] = 0x271,
            ["Examine"] = 0x8A, ["UpdateGearset"] = 0x36B, ["UpdateParty"] = 0x1EF,
            ["ActorControl"] = 0x175, ["ActorCast"] = 0x324,
            ["UnknownEffect01"] = 0x12D, ["UnknownEffect16"] = 0x16A,
            ["ActionEffect02"] = 0xE0, ["ActionEffect04"] = 0x1AF,
        };
        var bundled = VersionConstants.ForGameVersion(Version);
        Require(bundled.OpcodeKeyTableSize == TableSize && bundled.OpcodeKeyTableOffset == globalKeyTableOffset &&
                bundled.InitZoneOpcode == 0xCA && bundled.UnknownObfuscationInitOpcode == 0x1B9 &&
                bundled.ObfuscationEnabledMode == 2 &&
                expected.Count == bundled.ObfuscatedOpcodes.Count &&
                expected.All(pair => bundled.ObfuscatedOpcodes[pair.Key] == pair.Value),
            "Unscrambler 7.58h profile differs from the published constants.");
        var globalDecoder = UnscramblerFactory.ForGameVersion(Version);
        Require(globalDecoder is Unscrambler73,
            "The official 7.58h factory cannot initialize its embedded resources.");

        var hookType = typeof(ZoneDownHookManager);
        var bundledPolicy = hookType.GetMethod("CanUseBundledVersionConstants", BindingFlags.NonPublic | BindingFlags.Static)!;
        var regionalPolicy = hookType.GetMethod("CanUseChineseRuntimeVersionConstants", BindingFlags.NonPublic | BindingFlags.Static)!;
        var regionalFactory = hookType.GetMethod("GetChineseRuntimeVersionConstant", BindingFlags.NonPublic | BindingFlags.Static)!;
        Require(bundledPolicy.Invoke(null, [GameRegion.Global, Version]) is true &&
                bundledPolicy.Invoke(null, [GameRegion.Chinese, Version]) is false &&
                regionalPolicy.Invoke(null, [GameRegion.Chinese, Version, TableSize]) is true &&
                regionalPolicy.Invoke(null, [GameRegion.Global, Version, TableSize]) is false,
            "2026.11.25 fell back to the warned path or reused Global memory addresses on CN.");
        // 34 entries is the 7.58 table: a stale layout must not pass as the verified hotfix.
        foreach (var size in new[] { TableSize - 4, TableSize + 4, 34 * 4, 233 * 4 })
            Require(regionalPolicy.Invoke(null, [GameRegion.Chinese, Version, size]) is false,
                "CN 2026.11.25 accepted a mismatched key table, including the 7.58 size.");

        var regional = (VersionConstants)regionalFactory.Invoke(null, [Version, chineseKeyTableStandIn, TableSize])!;
        var chineseDecoder = new Unscrambler73();
        chineseDecoder.Initialize(regional);
        Require(regional.OpcodeKeyTableOffset == chineseKeyTableStandIn && regional.OpcodeKeyTableSize == TableSize &&
                regional.TableOffsets.Length == 0 && regional.MidTableOffset == 0 && regional.DayTableOffset == 0 &&
                expected.Count == regional.ObfuscatedOpcodes.Count &&
                expected.All(pair => regional.ObfuscatedOpcodes[pair.Key] == pair.Value),
            "CN 2026.11.25 runtime constants lost opcodes or reused Global lookup tables.");

        var previousRegion = OpcodeManager.Instance.GameRegion;
        try
        {
            // Machina parses the restored packets with its own table, so every packet both sides
            // know must carry the same opcode in each region DACT ships for.
            var machinaNames = new Dictionary<string, string>
            {
                ["PlayerSpawn"] = "PlayerSpawn", ["NpcSpawn"] = "NpcSpawn", ["NpcSpawn2"] = "NpcSpawn2",
                ["ActionEffect01"] = "Ability1", ["ActionEffect08"] = "Ability8",
                ["ActionEffect16"] = "Ability16", ["ActionEffect24"] = "Ability24", ["ActionEffect32"] = "Ability32",
                ["StatusEffectList"] = "StatusEffectList", ["StatusEffectList3"] = "StatusEffectList3",
                ["ActorControl"] = "ActorControl", ["ActorCast"] = "ActorCast",
            };
            foreach (var region in new[] { GameRegion.Chinese, GameRegion.Global, GameRegion.Korean })
            {
                OpcodeManager.Instance.SetRegion(region);
                var machina = OpcodeManager.Instance.CurrentOpcodes;
                Require(machinaNames.All(pair => machina[pair.Value] == expected[pair.Key]),
                    $"{region} Machina opcodes disagree with Unscrambler 7.58h.");
            }

            ValidateInternationalPath(bundledPolicy);
        }
        finally
        {
            OpcodeManager.Instance.SetRegion(previousRegion);
        }

        ValidateSyntheticDecode("Global", globalDecoder);
        ValidateSyntheticDecode("CN", chineseDecoder);
        Console.WriteLine("2026.11.25 (Global 7.58h / CN 7.59): official Unscrambler 7.58.1 profile, CN runtime key table, Machina alignment and synthetic ActorCast/ActionEffect decoding passed.");
    }

    private static void ValidateInternationalPath(MethodInfo bundledPolicy)
    {
        // Translated clients (for example ChineseSimplified text on a Global install) must still
        // pick the Global profile; only the CN client may take the runtime key-table path.
        foreach (var languageName in new[] { "Japanese", "English", "German", "French", "ChineseSimplified" })
        {
            var language = Enum.TryParse<Dalamud.Game.ClientLanguage>(languageName, out var parsed)
                ? parsed : Dalamud.Game.ClientLanguage.English;
            for (byte nativeCode = 0; nativeCode < 4; nativeCode++)
            {
                var selection = GameRegionResolver.Resolve(GameRegionMode.Auto, languageName, nativeCode);
                IINACT.FfxivActPluginWrapper.ConfigureRegion(language,
                    selection.EffectiveRegion == HostGameRegion.Chinese);
                Require(OpcodeManager.Instance.GameRegion == GameRegion.Global &&
                        bundledPolicy.Invoke(null, [OpcodeManager.Instance.GameRegion, Version]) is true,
                    "An international client, including translated clients, missed the Global 7.58h profile.");
            }
        }
    }

    private static void ValidateSyntheticDecode(string label, IUnscrambler unscrambler)
    {
        var keys = new byte[] { 7, 11, 19 };
        var table = Enumerable.Range(0, TableSize / sizeof(int))
            .Select(index => 0x1234 + index * 17)
            .ToArray();
        // Same encoding as the 7.58 regression, with this build's ActorCast/ActionEffect01
        // numbers and the 215-entry table: compare whole packets so opcode selection, table
        // indexing and collateral writes are all covered.
        foreach (var actionId in new uint[] { 0x1E, 0x2B, 0xE36, 0x3F18, 0x123456 })
        foreach (var (opcode, fieldOffset) in new[] { ((ushort)0x324, 20), ((ushort)0x34A, 24) })
        {
            var expectedPacket = Enumerable.Repeat((byte)0xA5, 128).ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(expectedPacket.AsSpan(2), opcode);
            BinaryPrimitives.WriteUInt32LittleEndian(expectedPacket.AsSpan(fieldOffset), actionId);
            var isEffect = opcode == 0x34A;
            if (isEffect)
                for (var index = 0; index < 8; index++)
                    BinaryPrimitives.WriteUInt16LittleEndian(expectedPacket.AsSpan(64 + index * 8), (ushort)(1234 + index * 2395));

            var encoded = (byte[])expectedPacket.Clone();
            var baseKey = keys[opcode % 3];
            var opcodeKey = table[(opcode + baseKey) % table.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(encoded.AsSpan(fieldOffset), actionId + baseKey);
            if (isEffect)
                for (var index = 0; index < 8; index++)
                {
                    var field = encoded.AsSpan(64 + index * 8);
                    BinaryPrimitives.WriteUInt16LittleEndian(field,
                        (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(field) ^ (ushort)(baseKey + opcodeKey)));
                }
            unscrambler.Unscramble(encoded, keys[0], keys[1], keys[2], table);
            Require(encoded.AsSpan().SequenceEqual(expectedPacket),
                $"{label} 2026.11.25 opcode {opcode:X} did not restore action {actionId:X}/damage fields exactly.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
