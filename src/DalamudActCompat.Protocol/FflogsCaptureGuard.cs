using System.Text;

namespace DalamudActCompat.Protocol;

/// <summary>
/// Shared marker format and log scanner used to prevent logs captured outside the verified
/// original opcode pipeline (for example Day-0 client-hook logs or unverified opcode runs)
/// from being uploaded to FFLogs.
/// </summary>
public static class FflogsCaptureGuard
{
    public const string NonOpcodeMarkerToken = "DACT_NON_OPCODE_CAPTURE";

    public const string UnsupportedCaptureReason =
        "Logs captured without the verified original opcode pipeline cannot be uploaded to FFLogs.";

    public static string FormatLogMarkerMessage(
        string backend,
        string? gameVersion,
        bool opcodeProfileVerified)
    {
        var safeBackend = string.IsNullOrWhiteSpace(backend) ? "Unknown" : backend.Trim();
        var safeVersion = string.IsNullOrWhiteSpace(gameVersion) ? "unknown" : gameVersion.Trim();
        return $"[DACT] {NonOpcodeMarkerToken} backend={safeBackend} gameVersion={safeVersion} " +
               $"opcodeVerified={(opcodeProfileVerified ? "true" : "false")} uploadBlocked=true";
    }

    public static bool IsNonOpcodeMarkerLine(ReadOnlySpan<char> line)
        => line.StartsWith("251|", StringComparison.Ordinal) &&
           line.IndexOf(NonOpcodeMarkerToken.AsSpan(), StringComparison.Ordinal) >= 0;

    public static bool ContainsNonOpcodeCaptureMarker(string? logFilePath, bool failClosedOnError = false)
    {
        if (string.IsNullOrWhiteSpace(logFilePath) || !File.Exists(logFilePath))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(
                logFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 65536);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is { } line)
            {
                if (IsNonOpcodeMarkerLine(line))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (failClosedOnError)
            {
                throw;
            }

            return false;
        }

        return false;
    }
}
