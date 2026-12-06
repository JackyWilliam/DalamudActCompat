using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Numerics;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace DalamudActCompat.Audio;

public sealed record EdgeVoicePreset(string ShortName, string DisplayName);

/// <summary>
/// Built-in Microsoft Edge Neural TTS synthesizer using the v2 Sec-MS-GEC handshake
/// (protocol design referenced from MIT-licensed AtmoOmen/EdgeTTS), with two-tier memory + disk
/// MP3 caching so repeated raid callouts synthesize in under 1 ms and play through DACT's
/// independent WASAPI output device.
/// </summary>
public sealed class NativeEdgeTtsSynthesizer : IDisposable
{
    internal const string ChromiumFullVersion = "143.0.3650.75";
    internal const string SecMsGecVersion = $"2-{ChromiumFullVersion}";
    internal const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    internal const string DefaultVoice = "zh-CN-XiaoxiaoNeural";

    private const string WssBaseUrl =
        $"wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken={TrustedClientToken}";
    private const long WindowTicks = 3_000_000_000L;
    private const int ReceiveBufferSize = 8192;
    private const int MaxMemoryCacheEntries = 256;

    public static readonly IReadOnlyList<EdgeVoicePreset> BuiltInVoices =
    [
        new("zh-CN-XiaoxiaoNeural", "晓晓 (zh-CN-XiaoxiaoNeural · 女)"),
        new("zh-CN-YunxiNeural", "云希 (zh-CN-YunxiNeural · 男)"),
        new("zh-CN-XiaoyiNeural", "晓伊 (zh-CN-XiaoyiNeural · 女)"),
        new("zh-CN-YunjianNeural", "云健 (zh-CN-YunjianNeural · 男)"),
        new("zh-CN-YunyangNeural", "云扬 (zh-CN-YunyangNeural · 男)"),
        new("zh-CN-liaoning-XiaobeiNeural", "晓北 (zh-CN-liaoning-XiaobeiNeural · 东北)"),
        new("zh-TW-HsiaoChenNeural", "曉臻 (zh-TW-HsiaoChenNeural · 繁中女)"),
        new("zh-TW-YunJheNeural", "雲哲 (zh-TW-YunJheNeural · 繁中男)"),
        new("ja-JP-NanamiNeural", "Nanami (ja-JP-NanamiNeural · 日本語)"),
        new("ja-JP-KeitaNeural", "Keita (ja-JP-KeitaNeural · 日本語)"),
        new("en-US-AriaNeural", "Aria (en-US-AriaNeural · English)"),
        new("en-US-GuyNeural", "Guy (en-US-GuyNeural · English)"),
        new("de-DE-KatjaNeural", "Katja (de-DE-KatjaNeural · Deutsch)"),
        new("fr-FR-DeniseNeural", "Denise (fr-FR-DeniseNeural · Français)"),
    ];

    public static string ResolveDefaultVoiceForLanguage(string? uiLanguage)
    {
        if (string.IsNullOrWhiteSpace(uiLanguage))
        {
            return DefaultVoice;
        }

        var lang = uiLanguage.Trim();
        if (lang.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
            lang.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
            lang.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-TW-HsiaoChenNeural";
        }

        if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultVoice;
        }

        if (lang.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            return "ja-JP-NanamiNeural";
        }

        if (lang.StartsWith("de", StringComparison.OrdinalIgnoreCase))
        {
            return "de-DE-KatjaNeural";
        }

        if (lang.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            return "fr-FR-DeniseNeural";
        }

        return "en-US-AriaNeural";
    }

    private readonly string cacheDirectory;
    private readonly ConcurrentDictionary<string, byte[]> memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> memoryCacheOrder = new();
    private readonly Dictionary<string, InflightGate> inflightLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly object inflightLockSync = new();
    private readonly object gecLock = new();
    private string? cachedSecMsGec;
    private long cachedSecMsGecAlignedTicks;
    private int disposed;

    public NativeEdgeTtsSynthesizer(string cacheDirectory)
    {
        this.cacheDirectory = cacheDirectory;
    }

    public async Task<byte[]> SynthesizeMp3Async(
        string text,
        string voice,
        int speed,
        int pitch,
        string? proxyAddress,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var effectiveVoice = string.IsNullOrWhiteSpace(voice) ? DefaultVoice : voice.Trim();
        var clampedSpeed = Math.Clamp(speed, 50, 200);
        var clampedPitch = Math.Clamp(pitch, 50, 200);
        var sanitized = SanitizeText(text);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return [];
        }

        var cacheKey = ComputeCacheKey(sanitized, effectiveVoice, clampedSpeed, clampedPitch);
        if (memoryCache.TryGetValue(cacheKey, out var cachedBytes) && cachedBytes.Length > 0)
        {
            return cachedBytes;
        }

        var gate = AcquireInflightGate(cacheKey);
        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (memoryCache.TryGetValue(cacheKey, out cachedBytes) && cachedBytes.Length > 0)
                {
                    return cachedBytes;
                }

                var diskPath = Path.Combine(cacheDirectory, cacheKey + ".mp3");
                if (File.Exists(diskPath))
                {
                    var diskBytes = await File.ReadAllBytesAsync(diskPath, cancellationToken).ConfigureAwait(false);
                    if (diskBytes.Length > 0)
                    {
                        StoreInMemoryCache(cacheKey, diskBytes);
                        return diskBytes;
                    }
                }

                var proxy = TryCreateProxy(proxyAddress);
                var mp3 = await SynthesizeWithRetryAsync(
                    sanitized,
                    effectiveVoice,
                    clampedSpeed,
                    clampedPitch,
                    proxy,
                    cancellationToken).ConfigureAwait(false);

                if (mp3.Length == 0)
                {
                    throw new IOException("Edge Neural TTS returned empty audio.");
                }

                StoreInMemoryCache(cacheKey, mp3);
                TryWriteDiskCache(diskPath, mp3);
                return mp3;
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            ReleaseInflightGate(cacheKey, gate);
        }
    }

    public int ClearCache()
    {
        memoryCache.Clear();
        while (memoryCacheOrder.TryDequeue(out _)) { }
        var removed = 0;
        try
        {
            if (Directory.Exists(cacheDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(cacheDirectory, "*.mp3"))
                {
                    try
                    {
                        File.Delete(file);
                        removed++;
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }

        return removed;
    }

    internal static IWebProxy? TryCreateProxy(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        var validScheme = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("socks4", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("socks4a", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("socks5", StringComparison.OrdinalIgnoreCase);

        if (!validScheme)
        {
            return null;
        }

        var proxy = new WebProxy(uri);
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var parts = uri.UserInfo.Split(':', 2);
            var user = Uri.UnescapeDataString(parts[0]);
            var pass = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            proxy.Credentials = new NetworkCredential(user, pass);
        }

        return proxy;
    }

    internal static string ComputeSecMsGecToken(DateTime utcNow)
    {
        var ticks = utcNow.ToFileTimeUtc();
        var alignedTicks = ticks - (ticks % WindowTicks);
        return SecMsGecV2Hash.Compute(alignedTicks.ToString(CultureInfo.InvariantCulture) + TrustedClientToken);
    }

    private string GetSecMsGecToken()
    {
        var nowTicks = DateTime.UtcNow.ToFileTimeUtc();
        var alignedTicks = nowTicks - (nowTicks % WindowTicks);
        lock (gecLock)
        {
            if (cachedSecMsGec is null || alignedTicks != cachedSecMsGecAlignedTicks)
            {
                cachedSecMsGec = SecMsGecV2Hash.Compute(
                    alignedTicks.ToString(CultureInfo.InvariantCulture) + TrustedClientToken);
                cachedSecMsGecAlignedTicks = alignedTicks;
            }

            return cachedSecMsGec;
        }
    }

    private async Task<byte[]> SynthesizeWithRetryAsync(
        string sanitizedText,
        string voice,
        int speed,
        int pitch,
        IWebProxy? proxy,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                using var ws = new ClientWebSocket();
                ConfigureWebSocket(ws, proxy);
                var uri = new Uri($"{WssBaseUrl}&Sec-MS-GEC={GetSecMsGecToken()}&Sec-MS-GEC-Version={SecMsGecVersion}");
                await ws.ConnectAsync(uri, attemptCts.Token).ConfigureAwait(false);
                return await ExecuteSynthesisAsync(ws, sanitizedText, voice, speed, pitch, attemptCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (attempt == 0)
                {
                    // Refresh Sec-MS-GEC token once in case we crossed a 5-minute boundary.
                    lock (gecLock) { cachedSecMsGec = null; }
                    await Task.Delay(150, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw new IOException($"Edge Neural TTS synthesis failed: {lastError?.GetBaseException().Message}", lastError);
    }

    private static void ConfigureWebSocket(ClientWebSocket ws, IWebProxy? proxy)
    {
        var major = ChromiumFullVersion.Split('.')[0];
        var options = ws.Options;
        if (proxy is not null)
        {
            options.Proxy = proxy;
        }

        options.SetRequestHeader("Accept-Encoding", "gzip, deflate, br");
        options.SetRequestHeader("Cache-Control", "no-cache");
        options.SetRequestHeader("Pragma", "no-cache");
        options.SetRequestHeader("User-Agent",
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0");
        options.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
        options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        options.SetRequestHeader("Sec-CH-UA",
            $"\" Not;A Brand\";v=\"99\", \"Microsoft Edge\";v=\"{major}\", \"Chromium\";v=\"{major}\"");
        options.SetRequestHeader("Sec-CH-UA-Mobile", "?0");
        options.SetRequestHeader("Accept", "*/*");
        options.SetRequestHeader("Sec-Fetch-Site", "none");
        options.SetRequestHeader("Sec-Fetch-Mode", "cors");
        options.SetRequestHeader("Sec-Fetch-Dest", "empty");
    }

    private static async Task<byte[]> ExecuteSynthesisAsync(
        ClientWebSocket ws,
        string sanitizedText,
        string voice,
        int speed,
        int pitch,
        CancellationToken cancellationToken)
    {
        var requestId = Guid.NewGuid().ToString("N");
        var timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffK", CultureInfo.InvariantCulture);

        var configMessage =
            $"Path:speech.config\r\n" +
            $"X-RequestID:{requestId}\r\n" +
            $"X-Timestamp:{timestamp}\r\n" +
            $"Content-Type:application/json\r\n\r\n" +
            """{"context":{"synthesis":{"audio":{"metadataoptions":{"sentenceBoundaryEnabled":"false","wordBoundaryEnabled":"false"},"outputFormat":"audio-24khz-48kbitrate-mono-mp3"}}}}""";

        await SendTextAsync(ws, configMessage, cancellationToken).ConfigureAwait(false);

        var rateDelta = speed - 100;
        var pitchDelta = (pitch - 100) / 2;
        var rateStr = rateDelta >= 0 ? $"+{rateDelta}%" : $"{rateDelta}%";
        var pitchStr = pitchDelta >= 0 ? $"+{pitchDelta}%" : $"{pitchDelta}%";
        var voiceLang = ExtractVoiceLocale(voice);
        var ssml =
            $"<speak xmlns=\"http://www.w3.org/2001/10/synthesis\" xmlns:mstts=\"http://www.w3.org/2001/mstts\" version=\"1.0\" xml:lang=\"{SecurityElement.Escape(voiceLang)}\">" +
            $"<voice name=\"{SecurityElement.Escape(voice)}\">" +
            $"<prosody rate=\"{rateStr}\" pitch=\"{pitchStr}\" volume=\"100\">{sanitizedText}</prosody>" +
            $"</voice></speak>";

        var ssmlMessage =
            $"Path:ssml\r\n" +
            $"X-RequestID:{requestId}\r\n" +
            $"X-Timestamp:{timestamp}\r\n" +
            $"Content-Type:application/ssml+xml\r\n\r\n" +
            ssml;

        await SendTextAsync(ws, ssmlMessage, cancellationToken).ConfigureAwait(false);

        using var audioBuffer = new MemoryStream();
        using var messageBuffer = new MemoryStream();
        using var textBuffer = new MemoryStream();
        var receiveBuffer = new byte[ReceiveBufferSize];

        while (!cancellationToken.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                // Never treat a premature close before Path:turn.end as complete audio so
                // truncated MP3 frames are never permanently cached.
                throw new IOException("Edge TTS WebSocket closed before Path:turn.end.");
            }

            if (result.MessageType == WebSocketMessageType.Text)
            {
                textBuffer.Write(receiveBuffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    var textMessage = Encoding.UTF8.GetString(textBuffer.GetBuffer(), 0, (int)textBuffer.Length);
                    textBuffer.SetLength(0);
                    if (textMessage.Contains(requestId, StringComparison.OrdinalIgnoreCase) &&
                        textMessage.Contains("Path:turn.end", StringComparison.OrdinalIgnoreCase))
                    {
                        return audioBuffer.ToArray();
                    }
                }
            }
            else if (result.MessageType == WebSocketMessageType.Binary)
            {
                messageBuffer.Write(receiveBuffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    var span = messageBuffer.GetBuffer().AsSpan(0, (int)messageBuffer.Length);
                    if (span.Length >= 2)
                    {
                        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(span);
                        if (span.Length >= 2 + headerLength)
                        {
                            var header = Encoding.UTF8.GetString(span.Slice(2, headerLength));
                            if (header.Contains("Path:audio", StringComparison.OrdinalIgnoreCase) &&
                                header.Contains(requestId, StringComparison.OrdinalIgnoreCase))
                            {
                                audioBuffer.Write(span[(2 + headerLength)..]);
                            }
                        }
                    }

                    messageBuffer.SetLength(0);
                }
            }
        }

        throw new OperationCanceledException(cancellationToken);
    }

    private static string ExtractVoiceLocale(string voice)
    {
        var parts = voice.Split('-');
        return parts.Length >= 2 && parts[0].Length == 2 && parts[1].Length == 2
            ? $"{parts[0]}-{parts[1]}"
            : "en-US";
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string message, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string SanitizeText(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Trim())
        {
            if (ch == '：')
            {
                sb.Append(':');
            }
            else if (ch >= 0x20 || ch is '\t' or '\r' or '\n')
            {
                sb.Append(ch);
            }
        }

        return SecurityElement.Escape(sb.ToString()) ?? string.Empty;
    }

    private InflightGate AcquireInflightGate(string cacheKey)
    {
        lock (inflightLockSync)
        {
            if (!inflightLocks.TryGetValue(cacheKey, out var gate))
            {
                gate = new InflightGate();
                inflightLocks[cacheKey] = gate;
            }

            gate.RefCount++;
            return gate;
        }
    }

    private void ReleaseInflightGate(string cacheKey, InflightGate gate)
    {
        var shouldDispose = false;
        lock (inflightLockSync)
        {
            gate.RefCount--;
            if (gate.RefCount <= 0)
            {
                if (inflightLocks.TryGetValue(cacheKey, out var current) && ReferenceEquals(current, gate))
                {
                    inflightLocks.Remove(cacheKey);
                }
                shouldDispose = true;
            }
        }

        if (shouldDispose)
        {
            gate.Semaphore.Dispose();
        }
    }

    private sealed class InflightGate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount { get; set; }
    }

    private static string ComputeCacheKey(string sanitizedText, string voice, int speed, int pitch)
    {
        var raw = $"{voice}|{speed}|{pitch}|{sanitizedText}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private void StoreInMemoryCache(string key, byte[] mp3)
    {
        if (memoryCache.TryAdd(key, mp3))
        {
            memoryCacheOrder.Enqueue(key);
            while (memoryCache.Count > MaxMemoryCacheEntries && memoryCacheOrder.TryDequeue(out var oldest))
            {
                memoryCache.TryRemove(oldest, out _);
            }
        }
    }

    private void TryWriteDiskCache(string diskPath, byte[] mp3)
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            var tmp = $"{diskPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tmp, mp3);
            File.Move(tmp, diskPath, overwrite: true);
        }
        catch
        {
            // Disk cache failure must never prevent in-memory playback.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        memoryCache.Clear();
    }

    /// <summary>
    /// Microsoft Edge TTS v2 Sec-MS-GEC token hash (adapted from MIT-licensed AtmoOmen/EdgeTTS).
    /// </summary>
    private static class SecMsGecV2Hash
    {
        private const uint Sha256Adjustment = 0xC9DC06A7;
        private const uint Sha256Sigma0Adjustment = 0x059C0B80;
        private const uint Sha256Sigma1Adjustment = 0x000B92C0;
        private const uint Cs64KeyFactor = 0x82893933;
        private const uint Cs64TermAdjustment = 0xF2F90B1A;
        private const uint Cs64OffsetAdjustment = 0x0B1A0000;
        private const uint Cs64RotateFactorEven = 0xEF0569FB;
        private const uint Cs64RotateFactorOdd = 0xC31713DB;

        private static readonly uint[] Sha256Initial =
        [
            0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A, 0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19
        ];

        private static readonly uint[] Sha256State =
        [
            0xFD9FBEA2, 0x91243CE7, 0xBE499094, 0xCD2E1E0A, 0x6C006F49, 0x04BD35AB, 0xFEB0A7E4, 0x03EFFBD2
        ];

        private static readonly uint[] Sha256Schedule =
        [
            0xEB24BF9E, 0x1558691F, 0xA0C09EE2, 0x0CFA32BA, 0xA622EE8C, 0xD1DD9491, 0xC0DD25A0, 0xF9E70AB6,
            0xF0C31573, 0x7058CE4E, 0x7188E606, 0x00E5AB33, 0xD258B060, 0x72766564
        ];

        private static readonly uint[] Sha256RoundConstants =
        [
            0x428A2F98, 0x71374491, 0xB5C0FBCF, 0xE9B5DBA5, 0x3956C25B, 0x59F111F1, 0x923F82A4, 0xAB1C5ED5,
            0xD807AA98, 0x12835B01, 0x243185BE, 0x550C7DC3, 0x72BE5D74, 0x80DEB1FE, 0x9BDC06A7, 0xC19BF174,
            0xE49B69C1, 0xEFBE4786, 0x0FC19DC6, 0x240CA1CC, 0x2DE92C6F, 0x4A7484AA, 0x5CB0A9DC, 0x76F988DA,
            0x983E5152, 0xA831C66D, 0xB00327C8, 0xBF597FC7, 0xC6E00BF3, 0xD5A79147, 0x06CA6351, 0x14292967,
            0x27B70A85, 0x2E1B2138, 0x4D2C6DFC, 0x53380D13, 0x650A7354, 0x766A0ABB, 0x81C2C92E, 0x92722C85,
            0xA2BFE8A1, 0xA81A664B, 0xC24B8B70, 0xC76C51A3, 0xD192E819, 0xD6990624, 0xF40E3585, 0x106AA070,
            0x19A4C116, 0x1E376C08, 0x2748774C, 0x34B0BCB5, 0x391C0CB3, 0x4ED8AA4A, 0x5B9CCA4F, 0x682E6FF3,
            0x748F82EE, 0x78A5636F, 0x84C87814, 0x8CC70208, 0x90BEFFFA, 0xA4506CEB, 0xBEF9A3F7, 0xC67178F2
        ];

        private static readonly uint[] Sha256BlockConstants = CreateBlockConstants();

        private static readonly (uint Coefficient, uint Offset)[] Cs64Coefficients =
        [
            (0xE82E91B1, 0xB32700D0), (0x44DE24C6, 0x88DFF51D), (0x3BEB65BC, 0x29514038), (0xC89C5933, 0xB328CBDF),
            (0x8D1EC211, 0xD405B4D5), (0x314EF5D5, 0x26E55F3C), (0xE92491B1, 0x607801C6), (0xF0A5B9D5, 0x82B2C1FB),
            (0x06064CF3, 0xFA51A3DA), (0xDA79FA60, 0x207CC464), (0xBED20560, 0x3C3C74F3), (0x89F9C9F8, 0xD2D14B61),
            (0x35FA38C6, 0xBB04A2C1), (0xCB49E3C6, 0xC5626167)
        ];

        public static string Compute(string input)
        {
            var data = Encoding.ASCII.GetBytes(input);
            var digest = ComputeDigest(data);
            var (swap, acc) = ComputeCs64(data, digest);

            Span<byte> cs64 = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(cs64, swap);
            BinaryPrimitives.WriteUInt32LittleEndian(cs64[4..], acc);

            return $"{Convert.ToHexString(cs64)}-{Convert.ToHexString(digest)}";
        }

        private static uint[] CreateBlockConstants()
        {
            var constants = (uint[])Sha256RoundConstants.Clone();
            constants[14] = Sha256Adjustment;
            return constants;
        }

        private static byte[] ComputeDigest(ReadOnlySpan<byte> data)
        {
            var messageBitLength = 57 + data.Length;
            var remainder = messageBitLength % 64;
            var zeroPadding = (55 - remainder + 64) % 64;
            var blockLength = data.Length - 7 + 1 + zeroPadding + 8;

            var padded = new byte[blockLength];
            data[7..].CopyTo(padded);
            padded[data.Length - 7] = 0x80;
            BinaryPrimitives.WriteUInt64BigEndian(padded.AsSpan(blockLength - 8), (ulong)(messageBitLength * 8));

            var state = CreateInitialState(data[..7]);
            var words = new uint[64];

            for (var offset = 0; offset < blockLength; offset += 64)
            {
                for (var index = 0; index < 16; index++)
                    words[index] = BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(offset + (index * 4)));

                ExpandSchedule(words, 16);
                var working = ComputeRounds(state, words, Sha256RoundConstants, 0);
                for (var index = 0; index < 8; index++)
                    state[index] = unchecked(state[index] + working[index]);
            }

            var digest = new byte[32];
            for (var index = 0; index < 8; index++)
                BinaryPrimitives.WriteUInt32BigEndian(digest.AsSpan(index * 4), state[index]);

            return digest;
        }

        private static uint[] CreateInitialState(ReadOnlySpan<byte> prefix)
        {
            var words = new uint[64];
            words[14] = (uint)((prefix[0] << 16) | (prefix[1] << 8) | prefix[2]);
            words[15] = BinaryPrimitives.ReadUInt32BigEndian(prefix[3..]);

            for (var index = 16; index < 30; index++)
            {
                var sigma1 = SmallSigma1(words[index - 2]);
                if (index == 16) sigma1 ^= Sha256Sigma1Adjustment;

                var value = unchecked(Sha256Schedule[index - 16] + sigma1);
                if (index >= 21) value = unchecked(value + words[index - 7]);
                if (index == 29) value = unchecked(value + (SmallSigma0(words[index - 15]) ^ Sha256Sigma0Adjustment));
                words[index] = value;
            }

            words[30] = unchecked(
                SmallSigma1(words[28]) + words[23] + SmallSigma0(words[15]) + words[14] + Sha256Adjustment - Sha256RoundConstants[14]);

            ExpandSchedule(words, 31);
            var working = ComputeRounds(Sha256State, words, Sha256BlockConstants, 14);
            var state = new uint[8];
            for (var index = 0; index < 8; index++)
                state[index] = unchecked(Sha256Initial[index] + working[index]);

            return state;
        }

        private static uint[] ComputeRounds(uint[] state, uint[] words, uint[] constants, int firstRound)
        {
            uint a = state[0], b = state[1], c = state[2], d = state[3];
            uint e = state[4], f = state[5], g = state[6], h = state[7];

            for (var index = firstRound; index < 64; index++)
            {
                var t1 = unchecked(h + Sigma1(e) + (g ^ (e & (f ^ g))) + constants[index] + words[index]);
                var t2 = unchecked(Sigma0(a) + ((a & b) | (c & (a | b))));
                h = g; g = f; f = e; e = unchecked(d + t1);
                d = c; c = b; b = a; a = unchecked(t1 + t2);
            }

            return [a, b, c, d, e, f, g, h];
        }

        private static void ExpandSchedule(uint[] words, int firstIndex)
        {
            for (var index = firstIndex; index < 64; index++)
                words[index] = unchecked(SmallSigma1(words[index - 2]) + words[index - 7] + SmallSigma0(words[index - 15]) + words[index - 16]);
        }

        private static (uint Swap, uint Acc) ComputeCs64(ReadOnlySpan<byte> data, ReadOnlySpan<byte> digest)
        {
            var keyA = BinaryPrimitives.ReadUInt32LittleEndian(digest) | 1;
            var keyB = BinaryPrimitives.ReadUInt32LittleEndian(digest[4..]) | 1;
            uint[] keys = [keyA, keyB];
            uint[] factors = [unchecked(keyA * Cs64KeyFactor), unchecked(keyB * Cs64KeyFactor)];
            uint[] rotateFactors = [Cs64RotateFactorEven, Cs64RotateFactorOdd];

            Span<byte> prefixed = stackalloc byte[data.Length + 1];
            data.CopyTo(prefixed[1..]);
            var words = ToEvenWords(prefixed);

            var terms = new uint[Cs64Coefficients.Length + words.Length];
            var offsets = new uint[terms.Length];

            for (var index = 0; index < Cs64Coefficients.Length; index++)
            {
                var selector = index & 1;
                terms[index] = unchecked(Cs64Coefficients[index].Coefficient * factors[selector]);
                offsets[index] = Cs64Coefficients[index].Offset;
            }

            for (var index = 0; index < words.Length; index++)
            {
                var selector = index & 1;
                var word = words[index];
                var term = unchecked(word * keys[selector]);
                var offset = unchecked(BitOperations.RotateLeft(word, 16) * rotateFactors[selector]);
                if (index == 0)
                {
                    term = unchecked(term + (Cs64TermAdjustment * factors[0]));
                    offset = unchecked(offset + Cs64OffsetAdjustment);
                }

                terms[Cs64Coefficients.Length + index] = term;
                offsets[Cs64Coefficients.Length + index] = offset;
            }

            uint swapAcc = 0, swapLast = 0, state = 0, acc = 0;
            for (var index = 0; index < terms.Length; index += 2)
            {
                var x = terms[index];
                var y = terms[index + 1];

                var t = BitOperations.RotateLeft(unchecked(offsets[index] + x), 16);
                var q = unchecked(t * 0x76F50F34);
                swapAcc = unchecked(swapAcc + (BitOperations.RotateLeft(q, 16) * 0xC3EFEA97) + q);

                t = BitOperations.RotateLeft(unchecked(offsets[index + 1] + y), 16);
                q = unchecked(t * 0x1881CE3C);
                swapLast = unchecked((BitOperations.RotateLeft(q, 16) * 0x35BD1EC9) + q);
                swapAcc = unchecked(swapAcc + swapLast);

                state = unchecked((state * keys[0]) + x);
                state = unchecked(BitOperations.RotateLeft(state, 16) * 0xCF98B111);
                state = unchecked(BitOperations.RotateLeft(state, 16) * 0x87085B9F);
                state = unchecked(BitOperations.RotateLeft(state, 16) * 0x12CEB96D);
                state = unchecked(BitOperations.RotateLeft(state, 16) * 0x257E1D83);
                acc = unchecked(acc + state);

                t = unchecked((state * keys[1]) + y);
                t = unchecked(BitOperations.RotateLeft(t, 16) * 0xA27416F5);
                t = unchecked(BitOperations.RotateLeft(t, 16) * 0xD38396FF);
                state = unchecked(BitOperations.RotateLeft(unchecked(BitOperations.RotateLeft(t, 16) * 0x7C932B89), 16) * 0xBFA49F69);
                acc = unchecked(acc + state);
            }

            return (swapLast ^ state, swapAcc ^ acc);
        }

        private static uint[] ToEvenWords(ReadOnlySpan<byte> data)
        {
            var remainder = data.Length % 4;
            var paddedLength = data.Length + ((4 - remainder) % 4);
            var buffer = new byte[paddedLength];
            data.CopyTo(buffer);

            var wordCount = paddedLength / 4;
            var words = new uint[wordCount + (wordCount & 1)];
            for (var index = 0; index < wordCount; index++)
                words[index] = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(index * 4));

            return words;
        }

        private static uint Sigma0(uint v) => BitOperations.RotateRight(v, 2) ^ BitOperations.RotateRight(v, 13) ^ BitOperations.RotateRight(v, 22);
        private static uint Sigma1(uint v) => BitOperations.RotateRight(v, 6) ^ BitOperations.RotateRight(v, 11) ^ BitOperations.RotateRight(v, 25);
        private static uint SmallSigma0(uint v) => BitOperations.RotateRight(v, 7) ^ BitOperations.RotateRight(v, 18) ^ (v >> 3);
        private static uint SmallSigma1(uint v) => BitOperations.RotateRight(v, 17) ^ BitOperations.RotateRight(v, 19) ^ (v >> 10);
    }
}
