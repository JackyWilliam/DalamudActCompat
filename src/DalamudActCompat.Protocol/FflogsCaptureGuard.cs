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

    // Scans only what was appended after `offset` (a byte position at the start of a line) and
    // moves `offset` past the last complete line, so a caller polling a growing log reads each
    // byte once instead of the whole file on every poll. A partial last line is read again
    // next time. Matches IsNonOpcodeMarkerLine: the marker is ASCII, so bytes are compared.
    public static bool ContainsNonOpcodeCaptureMarkerSince(string logFilePath, ref long offset)
    {
        using var stream = new FileStream(
            logFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 1);
        if (offset < 0 || offset > stream.Length)
        {
            // Truncated or replaced: start over.
            offset = 0;
        }

        stream.Seek(offset, SeekOrigin.Begin);
        var token = Encoding.ASCII.GetBytes(NonOpcodeMarkerToken);
        var buffer = new byte[65536];
        var carry = Array.Empty<byte>();
        var position = offset;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            var chunk = buffer.AsSpan(0, read);
            var start = 0;
            int newline;
            while ((newline = chunk[start..].IndexOf((byte)'\n')) >= 0)
            {
                var end = start + newline;
                var line = chunk[start..end];
                if (carry.Length > 0)
                {
                    var joined = new byte[carry.Length + line.Length];
                    carry.CopyTo(joined, 0);
                    line.CopyTo(joined.AsSpan(carry.Length));
                    line = joined;
                    carry = Array.Empty<byte>();
                }

                start = end + 1;
                offset = position + start;
                if (line.StartsWith("251|"u8) && line.IndexOf(token) >= 0)
                {
                    return true;
                }
            }

            var rest = chunk[start..];
            if (!rest.IsEmpty)
            {
                var merged = new byte[carry.Length + rest.Length];
                carry.CopyTo(merged, 0);
                rest.CopyTo(merged.AsSpan(carry.Length));
                carry = merged;
            }

            position += read;
        }

        return false;
    }
}
