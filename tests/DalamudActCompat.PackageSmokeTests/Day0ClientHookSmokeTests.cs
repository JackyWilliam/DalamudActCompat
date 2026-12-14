using System.Globalization;
using System.Numerics;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Plugin;
using DalamudActCompat.Protocol;
using FFXIV_ACT_Plugin.Logfile;
using Machina.FFXIV;

internal static class Day0ClientHookSmokeTests
{
    public static void Run()
    {
        VerifyPolicySelection();
        VerifyConfigurationLifecycle();
        VerifyActionEffectSynthesis();
        VerifyAxisMappingTimestampAndDutyDurationFallback();
        VerifyActorCastAndControlSynthesis();
        VerifyStatusTrackingAndDeduplication();
        VerifyMapEffectSynthesis();
        VerifyNonOpcodeLogMarkerAndNoticePolicy();
        Console.WriteLine("Day-0 opcode-free client hook parser policy, synthesis, deduplication, FFLogs upload guard, and notice dedup checks passed.");
    }

    private static void VerifyPolicySelection()
    {
        const string verifiedBuild = "2026.11.25.0000.0000";
        const string futureDay0Build = "2026.12.25.0000.0000";

        Require(
            Day0ParserPolicy.IsOpcodeProfileVerified(GameRegion.Global, verifiedBuild),
            "Global 2026.11.25 should be recognized as opcode-verified.");
        Require(
            Day0ParserPolicy.IsOpcodeProfileVerified(GameRegion.Chinese, verifiedBuild),
            "Chinese 2026.11.25 should be recognized as opcode-verified.");
        Require(
            !Day0ParserPolicy.IsOpcodeProfileVerified(GameRegion.Global, futureDay0Build),
            "Unknown future Global build must not be marked opcode-verified.");
        Require(
            !Day0ParserPolicy.IsOpcodeProfileVerified(GameRegion.Chinese, futureDay0Build),
            "Unknown future Chinese build must not be marked opcode-verified.");

        var autoVerified = Day0ParserPolicy.ResolveBackend(ParserCaptureMode.Auto, opcodeProfileVerified: true);
        Require(
            !autoVerified.UseClientHooks && autoVerified.Backend == ParserCaptureBackend.OpcodePacket,
            "Auto mode on verified builds must stay on OpcodePacket with zero impact.");

        var autoDay0 = Day0ParserPolicy.ResolveBackend(ParserCaptureMode.Auto, opcodeProfileVerified: false);
        Require(
            autoDay0.UseClientHooks && autoDay0.Backend == ParserCaptureBackend.ClientHookAutoFallback,
            "Auto mode on unverified Day-0 builds must switch to ClientHookAutoFallback.");

        var forcedHook = Day0ParserPolicy.ResolveBackend(ParserCaptureMode.ClientHook, opcodeProfileVerified: true);
        Require(
            forcedHook.UseClientHooks && forcedHook.Backend == ParserCaptureBackend.ClientHookForced,
            "ClientHook mode must force ClientHookForced even on verified builds.");

        var forcedOpcode = Day0ParserPolicy.ResolveBackend(ParserCaptureMode.OpcodePacket, opcodeProfileVerified: false);
        Require(
            !forcedOpcode.UseClientHooks && forcedOpcode.Backend == ParserCaptureBackend.OpcodePacket,
            "OpcodePacket mode must stay on OpcodePacket even on unverified builds.");
    }

    private static void VerifyConfigurationLifecycle()
    {
        var config = new PluginConfiguration();
        Require(
            config.ParserCaptureMode == ParserCaptureMode.Auto,
            "Default ParserCaptureMode must be Auto.");

        config.ParserCaptureMode = (ParserCaptureMode)999;
        Require(
            config.ApplyMigrations() && config.ParserCaptureMode == ParserCaptureMode.Auto,
            "ApplyMigrations must normalize invalid ParserCaptureMode values to Auto.");

        config.ParserCaptureMode = ParserCaptureMode.ClientHook;
        config.LastDay0HookNoticeGameVersion = "2026.12.25.0000.0000";
        var snapshot = config.CreateSnapshot();
        config.ResetToDefaults("logs");
        Require(
            config.ParserCaptureMode == ParserCaptureMode.Auto &&
            string.IsNullOrEmpty(config.LastDay0HookNoticeGameVersion),
            "ResetToDefaults must restore ParserCaptureMode and LastDay0HookNoticeGameVersion.");

        config.RestoreFrom(snapshot);
        Require(
            config.ParserCaptureMode == ParserCaptureMode.ClientHook &&
            config.LastDay0HookNoticeGameVersion == "2026.12.25.0000.0000",
            "RestoreFrom must preserve ParserCaptureMode and LastDay0HookNoticeGameVersion.");
    }

    private static void VerifyActionEffectSynthesis()
    {
        Require(
            ClientHookLogSynthesizer.ResolveSkillId(1, 0x100, 0x200) == 0x200,
            "Standard action should prefer SpellId.");
        Require(
            ClientHookLogSynthesizer.ResolveSkillId(1, 0x100, 0) == 0x100,
            "Standard action with zero SpellId should fall back to ActionId.");
        Require(
            ClientHookLogSynthesizer.ResolveSkillId(2, 0x1234, 0x99) == 33_554_432u + 0x1234,
            "Item action type (2) must apply 0x02000000 prefix.");
        Require(
            ClientHookLogSynthesizer.ResolveSkillId(13, 0x56, 0x99) == 218_103_808u + 0x56,
            "Mount/event action type (13) must apply 0x0D000000 prefix.");

        var synthesizer = CreateSynthesizer();
        var now = new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Local);
        var entries = new List<ClientHookLogEntry>();

        // Encode a 100,000 critical direct hit (base=34464 = 0x86A0, flags1=1, flags2=0x40 => 34464 + 65536 = 100000).
        // Low 32 bits: type=3 (damage), param0=0x60 (crit 0x20 | direct hit 0x40) => 0x00006003.
        // High 32 bits (in LogFormat, shifted >> 32): baseAmount<<16 | flags2<<8 | flags1 => 0x86A04001.
        const ulong critDirectHit100k = (0x86A04001uL << 32) | 0x00006003uL;
        var singleTarget = new ClientHookActionEffectPayload(
            CasterEntityId: 0x10000001u,
            ActionId: 7500u,
            SpellId: 7500,
            ActionType: 1,
            GlobalSequence: 0x1234u,
            AnimationLock: 0.6f,
            RotationInt: 0x4000,
            TargetIds: [0x40000002u],
            Effects: [critDirectHit100k, 0, 0, 0, 0, 0, 0, 0]);

        synthesizer.SynthesizeActionEffect(now, in singleTarget, entries);
        Require(entries.Count == 1, "Single target ActionEffect must emit exactly 1 line.");
        Require(entries[0].MessageType == LogMessageType.ActionEffect, "Single target must emit line type 21.");

        var fullLine = $"21|{now:O}|{entries[0].Payload}|0000000000000000";
        Require(
            NetworkDamageFallbackParser.TryParse(fullLine, out var parsed) &&
            parsed.SourceId == 0x10000001u &&
            parsed.SourceName == "Warrior" &&
            parsed.TargetName == "Boss" &&
            parsed.ActionName == "Fell Cleave" &&
            parsed.Damage == 100_000L &&
            parsed.IsCritical &&
            parsed.IsDirectHit,
            $"Synthesized ActionEffect line failed roundtrip parse: {fullLine}");

        // Multi-target AoE must emit line type 22 with target indices 0/2 and 1/2.
        entries.Clear();
        var aoe = new ClientHookActionEffectPayload(
            CasterEntityId: 0x10000001u,
            ActionId: 7500u,
            SpellId: 7500,
            ActionType: 1,
            GlobalSequence: 0x1235u,
            AnimationLock: 0.6f,
            RotationInt: 0x4000,
            TargetIds: [0x40000002u, 0x40000003u],
            Effects:
            [
                critDirectHit100k, 0, 0, 0, 0, 0, 0, 0,
                critDirectHit100k, 0, 0, 0, 0, 0, 0, 0,
            ]);
        synthesizer.SynthesizeActionEffect(now, in aoe, entries);
        Require(
            entries.Count == 2 &&
            entries.All(static entry => entry.MessageType == LogMessageType.AOEActionEffect),
            "Multi-target AoE ActionEffect must emit two line type 22 entries.");

        // Zero-target ActionEffect must still emit a single line type 21 with E0000000 target.
        entries.Clear();
        var zeroTarget = singleTarget with { TargetIds = [], Effects = [] };
        synthesizer.SynthesizeActionEffect(now, in zeroTarget, entries);
        Require(
            entries.Count == 1 &&
            entries[0].MessageType == LogMessageType.ActionEffect &&
            entries[0].Payload.Contains("E0000000", StringComparison.OrdinalIgnoreCase),
            "Zero-target ActionEffect must emit one line 21 targeting E0000000.");
    }

    private static void VerifyAxisMappingTimestampAndDutyDurationFallback()
    {
        // FFXIV world coordinates (X, Y=height, Z=north-south) must map to ACT (PosX=X, PosY=Z, PosZ=Y).
        var (posX, posY, posZ) = ClientHookParserManager.MapWorldPositionToAct(new Vector3(-754.92f, 120.24f, -664.19f));
        Require(
            MathF.Abs(posX - (-754.92f)) < 0.001f &&
            MathF.Abs(posY - (-664.19f)) < 0.001f &&
            MathF.Abs(posZ - 120.24f) < 0.001f,
            $"World-to-ACT coordinate axis mapping failed: ({posX}, {posY}, {posZ}).");

        // Sub-millisecond ticks must truncate cleanly to match GameServerTime millisecond formatting.
        var rawTime = new DateTime(2026, 12, 6, 2, 43, 4, 548, DateTimeKind.Local).AddTicks(7457);
        var truncated = ClientHookParserManager.TruncateToMilliseconds(rawTime);
        Require(
            truncated.Ticks % TimeSpan.TicksPerMillisecond == 0 &&
            truncated.Millisecond == 548 &&
            truncated.Kind == DateTimeKind.Local,
            $"Millisecond timestamp truncation failed: {truncated:O}.");

        // Duty mode without line 37 must confirm damage directly when ClientHook is active,
        // while normal OpcodePacket duties stay strictly on EffectResult confirmation.
        Require(
            !Day0ParserPolicy.ShouldConfirmActionDamageDirectly(EncounterMode.DutyAttempt, isClientHookActive: false) &&
            Day0ParserPolicy.ShouldConfirmActionDamageDirectly(EncounterMode.DutyAttempt, isClientHookActive: true) &&
            Day0ParserPolicy.ShouldUseEffectResultConfirmedDamage(EncounterMode.DutyAttempt, isClientHookActive: false) &&
            !Day0ParserPolicy.ShouldUseEffectResultConfirmedDamage(EncounterMode.DutyAttempt, isClientHookActive: true),
            "Duty EffectResult fallback policy mismatch.");

        // Verify EncounterDurationTracker advances normally over 30s without line 37 under ClientHook mode.
        var identities = new[]
        {
            new ActPlayerIdentity("Warrior", "World", "MNK", IsLocalPlayer: true, IsDead: false)
            {
                EntityId = 0x10000001u,
            },
        };
        var tracker = new EncounterDurationTracker();
        var t0 = new DateTimeOffset(2026, 12, 6, 2, 50, 0, TimeSpan.FromHours(8));
        tracker.StartEncounter(
            t0,
            identities,
            confirmActionDamage: Day0ParserPolicy.ShouldConfirmActionDamageDirectly(
                EncounterMode.DutyAttempt,
                isClientHookActive: true));

        var synthesizer = CreateSynthesizer();
        var entries = new List<ClientHookLogEntry>();
        const ulong hit50k = (0xC3500000uL << 32) | 0x00000003uL;
        synthesizer.SynthesizeActionEffect(
            t0.LocalDateTime,
            new ClientHookActionEffectPayload(0x10000001u, 7500u, 7500, 1, 1u, 0.6f, 0, [0x40000002u], [hit50k, 0, 0, 0, 0, 0, 0, 0]),
            entries);
        tracker.ObserveRawLine(t0, $"21|{t0:O}|{entries[0].Payload}|0000000000000000", identities);

        entries.Clear();
        var t30 = t0.AddSeconds(30);
        synthesizer.SynthesizeActionEffect(
            t30.LocalDateTime,
            new ClientHookActionEffectPayload(0x10000001u, 7500u, 7500, 1, 2u, 0.6f, 0, [0x40000002u], [hit50k, 0, 0, 0, 0, 0, 0, 0]),
            entries);
        tracker.ObserveRawLine(t30, $"21|{t30:O}|{entries[0].Payload}|0000000000000000", identities);

        var duration = tracker.ResolveDamageMetricDurationSeconds(t30, useObservedDamageEnd: true);
        Require(
            Math.Abs(duration - 30.0) < 0.05,
            $"ClientHook duty duration should advance to 30s without line 37, got {duration:0.00}s.");
    }

    private static void VerifyActorCastAndControlSynthesis()
    {
        var synthesizer = CreateSynthesizer();
        var now = new DateTime(2026, 12, 6, 2, 1, 0, DateTimeKind.Local);
        var entries = new List<ClientHookLogEntry>();

        // SpellId (offset 0, Machina ActionID) must take precedence over ActionId (offset 4, SheetID).
        var cast = new ClientHookActorCastPayload(0x40000002u, 0x10000001u, 9999u, 7500, 2.750f);
        synthesizer.SynthesizeActorCast(now, in cast, entries);
        Require(
            entries.Count == 1 &&
            entries[0].MessageType == LogMessageType.StartsCasting &&
            entries[0].Payload.Contains("Boss", StringComparison.Ordinal) &&
            entries[0].Payload.Contains("Fell Cleave", StringComparison.Ordinal) &&
            entries[0].Payload.Contains("2.750", StringComparison.Ordinal),
            "ActorCast synthesis failed or preferred SheetID over SpellId.");

        // DoT tick (1541) must roundtrip through NetworkDamageFallbackParser.
        entries.Clear();
        var dot = new ClientHookActorControlPayload(
            EntityId: 0x40000002u,
            Category: ClientHookLogSynthesizer.CategoryDoT,
            Arg1: 1201u,
            Arg2: 0x2000u,
            Arg3: 0x10000001u,
            Arg4: 5u,
            Arg5: 0u,
            Arg6: 0u,
            TargetId: 0u);
        synthesizer.SynthesizeActorControl(now, in dot, entries);
        Require(entries.Count == 1 && entries[0].MessageType == LogMessageType.DoTHoT, "DoT category must emit line 24.");
        var dotLine = $"24|{now:O}|{entries[0].Payload}|0000000000000000";
        Require(
            NetworkDamageFallbackParser.TryParse(dotLine, out var parsedDot) &&
            parsedDot.SourceId == 0x10000001u &&
            parsedDot.Damage == 0x2000L,
            $"Synthesized DoT line failed roundtrip parse: {dotLine}");

        // Cancel, Death, TargetIcon, Tether, NameToggle, Director, LimitBreak, SignMarker.
        entries.Clear();
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x40000002u, ClientHookLogSynthesizer.CategoryCancelAbility, 0, 0, 7500u, 1u, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x10000001u, ClientHookLogSynthesizer.CategoryDeath, 0x40000002u, 0, 0, 0, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x10000001u, ClientHookLogSynthesizer.CategoryTargetIcon, 0x00A1u, 0, 0, 0, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x10000001u, ClientHookLogSynthesizer.CategoryTether, 0x11u, 0x22u, 0x40000002u, 0x33u, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x40000002u, ClientHookLogSynthesizer.CategorySetTargetable, 0u, 0, 0, 0, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x10000001u, ClientHookLogSynthesizer.CategoryDirectorUpdate, 0x800375A0u, 0x40000001u, 0, 0, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0x10000001u, ClientHookLogSynthesizer.CategoryLimitBreak, 3u, 10000u, 0, 0, 0, 0, 0), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0, ClientHookLogSynthesizer.CategorySetTargetSign, 1u, 0x10000001u, 0, 0, 0, 0, 0x40000002u), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0, ClientHookLogSynthesizer.CategorySetTargetSign, 1u, 0x10000001u, 0, 0, 0, 0, 0x40000003u), entries);
        synthesizer.SynthesizeActorControl(now, new ClientHookActorControlPayload(0, ClientHookLogSynthesizer.CategorySetTargetSign, 1u, 0x10000001u, 0, 0, 0, 0, 0u), entries);

        var expectedTypes = new[]
        {
            LogMessageType.CancelAction,
            LogMessageType.Death,
            LogMessageType.TargetIcon,
            LogMessageType.Tether,
            LogMessageType.NameToggle,
            LogMessageType.Director,
            LogMessageType.LimitBreak,
            LogMessageType.SignMarker,
            LogMessageType.SignMarker,
            LogMessageType.SignMarker,
            LogMessageType.SignMarker,
        };
        Require(
            entries.Select(static e => e.MessageType).SequenceEqual(expectedTypes),
            "ActorControl categories did not map to the expected ACT log line types.");
        Require(entries[0].Payload.EndsWith("|Interrupted", StringComparison.Ordinal), "Cancel arg4=1 must emit Interrupted.");
        Require(entries[7].Payload.StartsWith("Add|", StringComparison.Ordinal), "First sign must emit Add.");
        Require(entries[8].Payload.StartsWith("Delete|", StringComparison.Ordinal), "Moved sign must emit Delete for old target.");
        Require(entries[9].Payload.StartsWith("Add|", StringComparison.Ordinal), "Moved sign must emit Add for new target.");
        Require(entries[10].Payload.StartsWith("Delete|", StringComparison.Ordinal), "Cleared sign must emit Delete.");
    }

    private static void VerifyStatusTrackingAndDeduplication()
    {
        var synthesizer = CreateSynthesizer();
        var t0 = new DateTime(2026, 12, 6, 2, 2, 0, DateTimeKind.Local);
        var entries = new List<ClientHookLogEntry>();

        // Initial apply emits line 26.
        synthesizer.SynthesizeStatusSet(t0, 0x40000002u, 0, ClientHookLogSynthesizer.StormBiteStatusId, 0, 45f, 0x10000001u, entries);
        Require(entries.Count == 1 && entries[0].MessageType == LogMessageType.StatusAdd, "Initial status must emit StatusAdd.");

        // Redundant tick 1 second later with 44s remaining (delta ~ 0s) must be deduplicated.
        entries.Clear();
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(1), 0x40000002u, 0, ClientHookLogSynthesizer.StormBiteStatusId, 0, 44f, 0x10000001u, entries);
        Require(entries.Count == 0, "Unchanged status duration tick must not emit duplicate StatusAdd.");

        // IronJaws marks StormBite RefreshPending so a small 0.5s refresh is emitted.
        var ironJaws = new ClientHookActionEffectPayload(
            0x10000001u,
            ClientHookLogSynthesizer.IronJawsActionId,
            (ushort)ClientHookLogSynthesizer.IronJawsActionId,
            1,
            1u,
            0.6f,
            0,
            [0x40000002u],
            [0, 0, 0, 0, 0, 0, 0, 0]);
        synthesizer.SynthesizeActionEffect(t0.AddSeconds(2), in ironJaws, entries);
        entries.Clear();
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(2), 0x40000002u, 0, ClientHookLogSynthesizer.StormBiteStatusId, 0, 43.5f, 0x10000001u, entries);
        Require(entries.Count == 1 && entries[0].MessageType == LogMessageType.StatusAdd, "IronJaws refresh must emit StatusAdd.");

        // Overwriting slot 0 with another status emits StatusRemove followed by StatusAdd.
        entries.Clear();
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(3), 0x40000002u, 0, ClientHookLogSynthesizer.CausticBiteStatusId, 0, 45f, 0x10000001u, entries);
        Require(
            entries.Count == 2 &&
            entries[0].MessageType == LogMessageType.StatusRemove &&
            entries[1].MessageType == LogMessageType.StatusAdd,
            "Overwriting a status slot must emit StatusRemove then StatusAdd.");

        // Explicit removal emits StatusRemove once; second removal is ignored.
        entries.Clear();
        synthesizer.SynthesizeStatusRemove(t0.AddSeconds(4), 0x40000002u, 0, entries);
        synthesizer.SynthesizeStatusRemove(t0.AddSeconds(4.1), 0x40000002u, 0, entries);
        Require(entries.Count == 1 && entries[0].MessageType == LogMessageType.StatusRemove, "StatusRemove must emit once.");

        // Zone reset clears remaining slots cleanly.
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(5), 0x40000002u, 1, ClientHookLogSynthesizer.StormBiteStatusId, 0, 30f, 0x10000001u, entries);
        synthesizer.ResetZoneState();
        entries.Clear();
        synthesizer.SynthesizeStatusRemove(t0.AddSeconds(6), 0x40000002u, 1, entries);
        Require(entries.Count == 0, "ResetZoneState must clear tracked statuses.");
        // Ignored FC action buffs (e.g. 0x165 = 357, 0x16C = 364) must be suppressed to avoid 3s heartbeat spam.
        entries.Clear();
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(7), 0x10000001u, 2, 0x16C, 0x1E, 30f, ClientHookLogSynthesizer.InvalidActorId, entries);
        synthesizer.SynthesizeStatusSet(t0.AddSeconds(10), 0x10000001u, 3, 0x165, 0x0A, 30f, ClientHookLogSynthesizer.InvalidActorId, entries);
        Require(entries.Count == 0, "Ignored FC status IDs (0x165/0x16C) must not emit StatusAdd lines.");
    }

    private static void VerifyMapEffectSynthesis()
    {
        var now = new DateTime(2026, 12, 6, 2, 3, 0, DateTimeKind.Local);
        var entry = ClientHookLogSynthesizer.SynthesizeMapEffect(
            now,
            new ClientHookMapEffectPayload(0x800375A0u, State: 0x0002, TimelineIndex: 0x0001, Index: 0x0A));
        Require(
            entry.MessageType == ClientHookLogSynthesizer.MapEffectMessageType &&
            !entry.NotifyDataEvent &&
            entry.Payload == "800375A0|00010002|0A||",
            $"Unexpected MapEffect line payload: {entry.Payload}");
    }

    private static void VerifyNonOpcodeLogMarkerAndNoticePolicy()
    {
        var markerMsg = FflogsCaptureGuard.FormatLogMarkerMessage("ClientHookAutoFallback", "2026.12.25.0000.0000", false);
        var markerLine = $"251|2026-12-25T10:00:00.000+08:00|{markerMsg}|0000000000000000";
        Require(
            FflogsCaptureGuard.IsNonOpcodeMarkerLine(markerLine),
            $"Expected marker line to be recognized: {markerLine}");
        Require(
            !FflogsCaptureGuard.IsNonOpcodeMarkerLine("253|2026-12-25T10:00:00.000+08:00|FFXIV_ACT_Plugin Version: 2.7.0.0|0000"),
            "Normal header line must not match non-opcode marker.");

        var tempDir = Path.Combine(Path.GetTempPath(), "dact-day0-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var cleanPath = Path.Combine(tempDir, "clean.log");
            var markedPath = Path.Combine(tempDir, "marked.log");
            File.WriteAllText(cleanPath, "253|2026-12-25T10:00:00.000+08:00|FFXIV_ACT_Plugin Version: 2.7.0.0|0000\n");
            Require(
                !FflogsCaptureGuard.ContainsNonOpcodeCaptureMarker(cleanPath),
                "Clean log must not be flagged as non-opcode.");

            // Keep the marked file open for writing (simulating active FFXIV_ACT_Plugin log output).
            using (var writerStream = new FileStream(markedPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            using (var writer = new StreamWriter(writerStream))
            {
                writer.WriteLine("253|2026-12-25T10:00:00.000+08:00|FFXIV_ACT_Plugin Version: 2.7.0.0|0000");
                writer.WriteLine(markerLine);
                writer.Flush();

                Require(
                    FflogsCaptureGuard.ContainsNonOpcodeCaptureMarker(markedPath),
                    "Actively written non-opcode log file must be detected with shared read.");
            }

            // The FFLogs page polls the newest log: the incremental scan reads only what was
            // appended, carries a half-written line over to the next poll, and finds a marker
            // that arrives later (also when it straddles the 64 KiB read buffer).
            var growingPath = Path.Combine(tempDir, "growing.log");
            using (var growing = new FileStream(growingPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                void Append(string text)
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(text);
                    growing.Write(bytes);
                    growing.Flush();
                }

                long offset = 0;
                var filler = "21|2026-12-25T10:00:01.000+08:00|" + new string('x', 200) + "|0000\n";
                Append(string.Concat(Enumerable.Repeat(filler, 400)));
                Require(!FflogsCaptureGuard.ContainsNonOpcodeCaptureMarkerSince(growingPath, ref offset) &&
                        offset == growing.Length,
                    $"A clean log must be scanned to its end (offset {offset}, length {growing.Length}).");
                var half = markerLine[..20];
                Append(half);
                var beforeHalf = offset;
                Require(!FflogsCaptureGuard.ContainsNonOpcodeCaptureMarkerSince(growingPath, ref offset) && offset == beforeHalf,
                    "A half-written line must not move the scan offset.");
                Append(markerLine[20..] + "\n");
                Require(FflogsCaptureGuard.ContainsNonOpcodeCaptureMarkerSince(growingPath, ref offset),
                    "A marker completed in a later write must be found by the incremental scan.");

                long fresh = 0;
                Require(FflogsCaptureGuard.ContainsNonOpcodeCaptureMarkerSince(growingPath, ref fresh),
                    "A full scan of the same file must find the marker across read-buffer boundaries.");
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // Non-spammy Day-0 popup policy checks.
        var autoFallbackV1 = new ParserCaptureStatus(
            ParserCaptureMode.Auto,
            ParserCaptureBackend.ClientHookAutoFallback,
            "2026.12.25.0000.0000",
            false,
            ["ActionEffect"],
            [],
            "Auto fallback");
        var autoFallbackV2 = autoFallbackV1 with { GameVersion = "2027.01.10.0000.0000" };
        var forcedHook = autoFallbackV1 with
        {
            ConfiguredMode = ParserCaptureMode.ClientHook,
            ActiveBackend = ParserCaptureBackend.ClientHookForced,
        };
        var verifiedOpcode = autoFallbackV1 with
        {
            ActiveBackend = ParserCaptureBackend.OpcodePacket,
            OpcodeProfileVerified = true,
        };

        Require(
            Day0ParserPolicy.ShouldShowDay0FallbackNotice(autoFallbackV1, "", null),
            "First auto fallback on an unverified patch must show the popup once.");
        Require(
            !Day0ParserPolicy.ShouldShowDay0FallbackNotice(autoFallbackV1, "", "2026.12.25.0000.0000"),
            "Popup must not repeat within the same session for the same game version.");
        Require(
            !Day0ParserPolicy.ShouldShowDay0FallbackNotice(autoFallbackV1, "2026.12.25.0000.0000", null),
            "Popup must not repeat across restarts once acknowledged for the same game version.");
        Require(
            Day0ParserPolicy.ShouldShowDay0FallbackNotice(autoFallbackV2, "2026.12.25.0000.0000", "2026.12.25.0000.0000"),
            "Popup must show once again when a newer unverified game version arrives.");
        Require(
            !Day0ParserPolicy.ShouldShowDay0FallbackNotice(forcedHook, "", null),
            "Explicitly forced ClientHook mode must not trigger the patch-update fallback popup.");
        Require(
            !Day0ParserPolicy.ShouldShowDay0FallbackNotice(verifiedOpcode, "", null),
            "Verified OpcodePacket mode must never trigger the fallback popup.");
        Require(
            !Day0ParserPolicy.ShouldShowDay0FallbackNotice(autoFallbackV1 with { GameVersion = "0000.00.00.0000.0000" }, "", null),
            "Unknown sentinel game version must not trigger the fallback popup.");
    }

    private static ClientHookLogSynthesizer CreateSynthesizer()
    {
        var actors = new Dictionary<uint, ClientHookActorSnapshot>
        {
            [0x10000001u] = new(0x10000001u, "Warrior", 150000, 150000, 10000, 10000, 100f, 100f, 0f, 1.5f),
            [0x40000002u] = new(0x40000002u, "Boss", 5000000, 5000000, 10000, 10000, 100f, 95f, 0f, 0f),
            [0x40000003u] = new(0x40000003u, "Add", 500000, 500000, 10000, 10000, 105f, 95f, 0f, 0f),
        };
        var actions = new Dictionary<uint, string>
        {
            [7500u] = "Fell Cleave",
            [ClientHookLogSynthesizer.IronJawsActionId] = "Iron Jaws",
        };
        var statuses = new Dictionary<ushort, string>
        {
            [ClientHookLogSynthesizer.CausticBiteStatusId] = "Caustic Bite",
            [ClientHookLogSynthesizer.StormBiteStatusId] = "Stormbite",
        };
        return new ClientHookLogSynthesizer(
            new LogFormat(),
            id => actors.TryGetValue(id, out var actor) ? actor : ClientHookActorSnapshot.Empty(id),
            id => actions.TryGetValue(id, out var name) ? name : string.Empty,
            id => statuses.TryGetValue(id, out var name) ? name : string.Empty);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
