using System.Reflection;
using IINACT.Network;
using Machina.FFXIV;
using Unscrambler.Constants;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Selects how the ACT parser obtains game combat events.
/// </summary>
public enum ParserCaptureMode
{
    /// <summary>
    /// Use the verified opcode/unscrambler pipeline whenever the running game build is
    /// supported, and automatically fall back to opcode-free client hooks on Day-0 builds
    /// or when the opcode hook fails to initialize.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Always use the legacy ZoneDown opcode/unscrambler pipeline.
    /// </summary>
    OpcodePacket = 1,

    /// <summary>
    /// Always use the opcode-free client hook layer (useful for testing or bypassing stale opcodes).
    /// </summary>
    ClientHook = 2,
}

/// <summary>
/// Runtime parser capture backend currently feeding ACT log lines.
/// </summary>
public enum ParserCaptureBackend
{
    Inactive = 0,
    OpcodePacket = 1,
    ClientHookAutoFallback = 2,
    ClientHookForced = 3,
}

/// <summary>
/// Snapshot of the active capture backend for status UI and diagnostics.
/// </summary>
public sealed record ParserCaptureStatus(
    ParserCaptureMode ConfiguredMode,
    ParserCaptureBackend ActiveBackend,
    string GameVersion,
    bool OpcodeProfileVerified,
    IReadOnlyList<string> ActiveHooks,
    IReadOnlyList<string> UnavailableHooks,
    string Detail,
    long SynthesizedLineCount = 0)
{
    public bool IsClientHookActive
        => ActiveBackend is ParserCaptureBackend.ClientHookAutoFallback or ParserCaptureBackend.ClientHookForced;

    public bool IsRankingSafe
        => ActiveBackend == ParserCaptureBackend.OpcodePacket && OpcodeProfileVerified;

    public static ParserCaptureStatus Inactive(ParserCaptureMode configuredMode = ParserCaptureMode.Auto)
        => new(
            configuredMode,
            ParserCaptureBackend.Inactive,
            string.Empty,
            false,
            [],
            [],
            "Parser capture is not running.");
}

/// <summary>
/// Decides whether the running game version has a verified opcode/unscrambler profile
/// or should activate the opcode-free Day-0 client hook layer.
/// </summary>
public static class Day0ParserPolicy
{
    private static readonly HashSet<string> VerifiedChineseRuntimeVersions = new(StringComparer.Ordinal)
    {
        "2026.08.05.0000.0000",
        "2026.09.01.0000.0000",
        "2026.09.15.0000.0000",
        "2026.10.06.0000.0000",
        "2026.11.03.0000.0000",
        "2026.11.25.0000.0000",
    };

    private const string VerifiedGlobalRuntimeVersion = "2026.08.11.0000.0000";

    private static readonly MethodInfo? ZoneDownBundledPolicyMethod =
        typeof(ZoneDownHookManager).GetMethod(
            "CanUseBundledVersionConstants",
            BindingFlags.NonPublic | BindingFlags.Static);

    private static readonly MethodInfo? ZoneDownChineseRuntimePolicyMethod =
        typeof(ZoneDownHookManager).GetMethod(
            "CanUseChineseRuntimeVersionConstants",
            BindingFlags.NonPublic | BindingFlags.Static);

    private static readonly MethodInfo? ZoneDownGlobalRuntimePolicyMethod =
        typeof(ZoneDownHookManager).GetMethod(
            "CanUseGlobalRuntimeVersionConstants",
            BindingFlags.NonPublic | BindingFlags.Static);

    public static string ReadRunningGameVersion(string? processPath = null)
    {
        var executablePath = processPath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return "0000.00.00.0000.0000";
        }

        var parent = Directory.GetParent(executablePath)?.FullName;
        if (string.IsNullOrWhiteSpace(parent))
        {
            return "0000.00.00.0000.0000";
        }

        var versionFile = Path.Combine(parent, "ffxivgame.ver");
        return File.Exists(versionFile)
            ? File.ReadAllText(versionFile).Trim()
            : "0000.00.00.0000.0000";
    }

    /// <summary>
    /// Returns true when the bundled Unscrambler/IINACT tables carry a verified profile
    /// for <paramref name="gameVersion"/> in <paramref name="region"/>.
    /// </summary>
    public static bool IsOpcodeProfileVerified(GameRegion region, string? gameVersion)
    {
        var normalized = gameVersion?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalized) || normalized == "0000.00.00.0000.0000")
        {
            return false;
        }

        if (ZoneDownBundledPolicyMethod is not null &&
            ZoneDownBundledPolicyMethod.Invoke(null, [region, normalized]) is true)
        {
            return true;
        }

        if (region == GameRegion.Global)
        {
            if (VersionConstants.Constants.ContainsKey(normalized))
            {
                return true;
            }

            if (ZoneDownGlobalRuntimePolicyMethod is not null &&
                ZoneDownGlobalRuntimePolicyMethod.Invoke(null, [region, normalized, 77 * sizeof(int)]) is true)
            {
                return true;
            }

            return string.Equals(normalized, VerifiedGlobalRuntimeVersion, StringComparison.Ordinal);
        }

        if (region == GameRegion.Chinese)
        {
            if (!VersionConstants.Constants.TryGetValue(normalized, out var bundled) ||
                bundled.OpcodeKeyTableSize <= 0 ||
                bundled.ObfuscatedOpcodes.Count != 19 ||
                !bundled.ObfuscatedOpcodes.Values.All(static opcode => opcode != 0))
            {
                return false;
            }

            if (ZoneDownChineseRuntimePolicyMethod is not null &&
                ZoneDownChineseRuntimePolicyMethod.Invoke(null, [region, normalized, bundled.OpcodeKeyTableSize]) is true)
            {
                return true;
            }

            return VerifiedChineseRuntimeVersions.Contains(normalized);
        }

        return false;
    }

    public static (bool UseClientHooks, ParserCaptureBackend Backend) ResolveBackend(
        ParserCaptureMode configuredMode,
        bool opcodeProfileVerified)
        => configuredMode switch
        {
            ParserCaptureMode.ClientHook => (true, ParserCaptureBackend.ClientHookForced),
            ParserCaptureMode.OpcodePacket => (false, ParserCaptureBackend.OpcodePacket),
            _ when opcodeProfileVerified => (false, ParserCaptureBackend.OpcodePacket),
            _ => (true, ParserCaptureBackend.ClientHookAutoFallback),
        };

    public static ParserCaptureMode Normalize(ParserCaptureMode mode)
        => Enum.IsDefined(mode) ? mode : ParserCaptureMode.Auto;

    /// <summary>
    /// Returns true when the Day-0 automatic client-hook fallback notice popup should be
    /// displayed. Only fires for automatic fallback (not explicit user selection or verified
    /// opcode mode), and at most once per unverified game version.
    /// </summary>
    public static bool ShouldShowDay0FallbackNotice(
        ParserCaptureStatus status,
        string? lastAcknowledgedGameVersion,
        string? shownInSessionGameVersion)
    {
        if (status.ActiveBackend != ParserCaptureBackend.ClientHookAutoFallback)
        {
            return false;
        }

        var version = status.GameVersion?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(version) || version == "0000.00.00.0000.0000")
        {
            return false;
        }

        if (string.Equals(lastAcknowledgedGameVersion?.Trim(), version, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(shownInSessionGameVersion?.Trim(), version, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Client hooks do not synthesize EffectResult (line 37), so duties running under
    /// client-hook mode must confirm damage timing directly from ActionEffect lines
    /// instead of waiting indefinitely for line 37.
    /// </summary>
    public static bool ShouldConfirmActionDamageDirectly(
        EncounterMode encounterMode,
        bool isClientHookActive)
        => encounterMode == EncounterMode.OpenWorld || isClientHookActive;

    /// <summary>
    /// Uses EffectResult-confirmed damage totals only in duties backed by full packet capture.
    /// Under client-hook mode (no line 37), ACT's 21/22/24 totals prevent DoT-only ledger skew.
    /// </summary>
    public static bool ShouldUseEffectResultConfirmedDamage(
        EncounterMode encounterMode,
        bool isClientHookActive)
        => encounterMode != EncounterMode.OpenWorld && !isClientHookActive;
}
