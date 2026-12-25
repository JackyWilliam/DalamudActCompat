using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace DalamudActCompat.Host;

public static partial class HostPluginBridge
{
    // Other processes keep these files open for milliseconds (hashing, copying, scanning).
    // Startup reads at most two files in a row and must stay well inside the Host's
    // fifteen-second startup limit even when neither is released.
    private static readonly TimeSpan TriggernometryFileWait = TimeSpan.FromSeconds(2);
    private static volatile bool triggernometryStarted;

    /// <summary>From here on somebody can answer Triggernometry's dialogs without blocking Host startup.</summary>
    internal static void MarkTriggernometryStarted() => triggernometryStarted = true;

    /// <summary>Replaces TN's <c>File.Open(path, mode, access)</c>, which refuses to share the file.</summary>
    public static FileStream OpenTriggernometryFile(string path, FileMode mode, FileAccess access)
    {
        if (mode != FileMode.Open || access != FileAccess.Read)
        {
            // Writes keep upstream's exclusive access, so nobody reads a half-written file.
            return File.Open(path, mode, access);
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                // Writers stay excluded: a partly written configuration must not be parsed.
                return new FileStream(path, mode, access, FileShare.Read | FileShare.Delete);
            }
            catch (IOException ex) when (IsFileInUse(ex) && waited.Elapsed < TriggernometryFileWait)
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Replaces TN's <c>new StreamReader(path)</c> with the same sharing and waiting rules.</summary>
    public static StreamReader OpenTriggernometryText(string path)
        => new(OpenTriggernometryFile(path, FileMode.Open, FileAccess.Read));

    public static DialogResult ShowTriggernometryMessage(
        string text,
        string caption,
        MessageBoxButtons buttons,
        MessageBoxIcon icon)
        => ShowTriggernometryMessage(null, text, caption, buttons, icon);

    /// <summary>
    /// Replaces TN's message boxes in code that also runs while the Host starts. The dialog would
    /// hold the plugin's UI thread behind a full-screen game until the startup limit kills the Host.
    /// </summary>
    public static DialogResult ShowTriggernometryMessage(
        IWin32Window? owner,
        string text,
        string caption,
        MessageBoxButtons buttons,
        MessageBoxIcon icon)
    {
        // A question needs a real answer; only plain notices may be turned into diagnostics.
        if (triggernometryStarted || buttons != MessageBoxButtons.OK)
        {
            return MessageBox.Show(owner, text, caption, buttons, icon);
        }

        Console.Error.WriteLine($"Triggernometry startup notice (dialog not shown): {text}");
        ReportException("triggernometry", "Startup notice", new InvalidOperationException(text));
        return DialogResult.OK;
    }

    private static bool IsFileInUse(IOException exception)
    {
        const int sharingViolation = 32;
        const int lockViolation = 33;
        return (exception.HResult & 0xFFFF) is sharingViolation or lockViolation;
    }
}
