using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DalamudActCompat.Infrastructure.Storage;

/// <summary>
/// Makes one folder stand for another (an NTFS junction). Symbolic links would do the same with
/// one .NET call, but Windows only lets administrators create those.
/// </summary>
internal static class DirectoryJunction
{
    private const uint GenericWrite = 0x40000000;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint OpenLinkItself = 0x02000000 | 0x00200000;
    private const uint SetReparsePoint = 0x000900A4;
    private const uint MountPointTag = 0xA0000003;
    // ReparseDataLength does not count the tag, itself and the reserved word before the data.
    private const int HeaderBytes = 8;
    // Two offset and length pairs in front of the two names.
    private const int NameTableBytes = 8;

    /// <summary>Where the folder really is, or null when it is an ordinary folder or missing.</summary>
    public static string? TargetOf(string directory)
    {
        var info = new DirectoryInfo(directory);
        if (string.IsNullOrEmpty(info.LinkTarget)) return null;

        // A link the player made can hold a relative path, which counts from where the link is.
        return info.ResolveLinkTarget(returnFinalTarget: false) is { } target
            ? Path.TrimEndingDirectorySeparator(target.FullName)
            : null;
    }

    /// <summary>The same place without going through links on the way. Parts that do not exist yet stay as they are.</summary>
    public static string WithoutLinks(string path) => WithoutLinks(path, linksLeft: 32);

    // Two links can lead to each other; then the path stays as it is from there on.
    private static string WithoutLinks(string path, int linksLeft)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.GetPathRoot(full)!;
        var real = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            // A link can lead to a place below another link.
            if (linksLeft > 0 && TargetOf(real) is { } target) real = WithoutLinks(target, linksLeft - 1);
        }

        return real;
    }

    /// <summary>Creates <paramref name="link"/>, which must not exist yet.</summary>
    public static void Create(string link, string target)
    {
        if (Directory.Exists(link) || File.Exists(link)) throw new IOException($"Already exists: {link}");

        Directory.CreateDirectory(link);
        try
        {
            using var handle = CreateFileW(link, GenericWrite, ShareAll, IntPtr.Zero, OpenExisting, OpenLinkItself, IntPtr.Zero);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

            var data = Describe(target);
            if (!DeviceIoControl(handle, SetReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        catch (Exception ex)
        {
            // Left behind, the empty folder would pass for the player's settings.
            Directory.Delete(link);
            throw new IOException($"Could not link {link} to {target}: {ex.Message}", ex);
        }
    }

    /// <summary>Removes only the link. What it stands for stays untouched.</summary>
    public static void Remove(string link)
    {
        if (TargetOf(link) is null) throw new IOException($"Not a link: {link}");
        Directory.Delete(link, recursive: false);
    }

    // REPARSE_DATA_BUFFER for a mount point: the name Windows opens, then the name it shows.
    private static byte[] Describe(string target)
    {
        var shown = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var opened = Encoding.Unicode.GetBytes(@"\??\" + shown);
        var printed = Encoding.Unicode.GetBytes(shown);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(MountPointTag);
        writer.Write((ushort)(NameTableBytes + opened.Length + 2 + printed.Length + 2));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)opened.Length);
        writer.Write((ushort)(opened.Length + 2));
        writer.Write((ushort)printed.Length);
        writer.Write(opened);
        writer.Write((ushort)0);
        writer.Write(printed);
        writer.Write((ushort)0);
        writer.Flush();
        System.Diagnostics.Debug.Assert(stream.Length == HeaderBytes + NameTableBytes + opened.Length + printed.Length + 4);
        return stream.ToArray();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, byte[] input, int inputLength, IntPtr output, int outputLength, out int returned, IntPtr overlapped);
}
