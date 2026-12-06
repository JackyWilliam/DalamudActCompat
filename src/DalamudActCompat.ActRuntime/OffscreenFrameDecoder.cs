using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Decodes offscreen Chromium screencast PNG frames into straight-alpha RGBA8 buffers
/// suitable for direct upload to DX11 / ImGui textures.
/// </summary>
public static class OffscreenFrameDecoder
{
    // Precomputed (255 * 65536 + a/2) / a table for fast branchless un-premultiplication.
    private static readonly uint[] InverseAlphaTable = BuildInverseAlphaTable();

    private static uint[] BuildInverseAlphaTable()
    {
        var table = new uint[256];
        table[0] = 0;
        for (var a = 1; a < 256; a++)
        {
            table[a] = (uint)((255 * 65536 + (a / 2)) / a);
        }

        return table;
    }

    public static byte[] DecodePngToStraightRgba(byte[] pngBytes, out int width, out int height)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        using var stream = new MemoryStream(pngBytes, writable: false);
        using var bitmap = new Bitmap(stream);
        width = bitmap.Width;
        height = bitmap.Height;
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        var rect = new Rectangle(0, 0, width, height);
        var locked = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var output = new byte[checked(width * height * 4)];
            var rowBytes = width * 4;
            var stride = locked.Stride;
            var scan0 = locked.Scan0;
            var rowBuffer = new byte[rowBytes];

            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(scan0 + (y * stride), rowBuffer, 0, rowBytes);
                UnpremultiplyBgraRowToRgba(
                    rowBuffer,
                    output.AsSpan(y * rowBytes, rowBytes));
            }

            return output;
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
    }

    /// <summary>
    /// Converts premultiplied BGRA8 (GDI+ Format32bppArgb / Chromium screencast)
    /// into straight-alpha RGBA8 for ImGui's standard SRC_ALPHA / INV_SRC_ALPHA blend.
    /// </summary>
    public static void UnpremultiplyBgraRowToRgba(ReadOnlySpan<byte> srcBgra, Span<byte> dstRgba)
    {
        var length = Math.Min(srcBgra.Length, dstRgba.Length) & ~3;
        var table = InverseAlphaTable;
        for (var i = 0; i < length; i += 4)
        {
            var b = srcBgra[i];
            var g = srcBgra[i + 1];
            var r = srcBgra[i + 2];
            var a = srcBgra[i + 3];

            if (a == 0)
            {
                dstRgba[i] = 0;
                dstRgba[i + 1] = 0;
                dstRgba[i + 2] = 0;
                dstRgba[i + 3] = 0;
            }
            else if (a == 255)
            {
                dstRgba[i] = r;
                dstRgba[i + 1] = g;
                dstRgba[i + 2] = b;
                dstRgba[i + 3] = 255;
            }
            else
            {
                var scale = table[a];
                var ur = (r * scale + 32768) >> 16;
                var ug = (g * scale + 32768) >> 16;
                var ub = (b * scale + 32768) >> 16;
                dstRgba[i] = ur > 255 ? (byte)255 : (byte)ur;
                dstRgba[i + 1] = ug > 255 ? (byte)255 : (byte)ug;
                dstRgba[i + 2] = ub > 255 ? (byte)255 : (byte)ub;
                dstRgba[i + 3] = a;
            }
        }
    }
}
