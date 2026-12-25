using System.IO;
using System.Windows.Forms;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace DalamudActCompat.Host;

public static partial class LegacyAssemblyRewriter
{
    private static void KeepTriggernometryStartupUnattended(ModuleDefinition module)
    {
        // TN reads its translation and configuration with File.Open(path, mode, access), which
        // means FileShare.None: the read fails whenever any other process has the file open,
        // even only for reading. TN then reports the failure in a modal dialog on the thread
        // that is still loading the plugin, so the Host sat there until its fifteen-second
        // startup limit ended it. Share the read, and keep startup notices out of dialogs.
        MethodReference Bridge(string name, params Type[] parameters) => module.ImportReference(
            typeof(HostPluginBridge).GetMethod(name, parameters)
            ?? throw new MissingMethodException(typeof(HostPluginBridge).FullName, name));
        const string messageBox = "System.Windows.Forms.DialogResult System.Windows.Forms.MessageBox::Show(";
        const string messageArguments =
            "System.String,System.String,System.Windows.Forms.MessageBoxButtons,System.Windows.Forms.MessageBoxIcon)";
        var replacements = new Dictionary<string, MethodReference>(StringComparer.Ordinal)
        {
            ["System.IO.FileStream System.IO.File::Open(System.String,System.IO.FileMode,System.IO.FileAccess)"] =
                Bridge(nameof(HostPluginBridge.OpenTriggernometryFile), typeof(string), typeof(FileMode), typeof(FileAccess)),
            ["System.Void System.IO.StreamReader::.ctor(System.String)"] =
                Bridge(nameof(HostPluginBridge.OpenTriggernometryText), typeof(string)),
            [messageBox + messageArguments] =
                Bridge(nameof(HostPluginBridge.ShowTriggernometryMessage),
                    typeof(string), typeof(string), typeof(MessageBoxButtons), typeof(MessageBoxIcon)),
            [messageBox + "System.Windows.Forms.IWin32Window," + messageArguments] =
                Bridge(nameof(HostPluginBridge.ShowTriggernometryMessage),
                    typeof(IWin32Window), typeof(string), typeof(string), typeof(MessageBoxButtons), typeof(MessageBoxIcon)),
        };
        var replaced = 0;
        // Matched by class rather than by method: players keep their own TN builds, and the
        // methods that load these files have been split and renamed between versions.
        foreach (var instruction in module.Types
                     .Where(type => type.Name is "RealPlugin" or "Configuration")
                     .SelectMany(EnumerateTypes)
                     .SelectMany(type => type.Methods)
                     .Where(method => method.HasBody)
                     .SelectMany(method => method.Body.Instructions))
        {
            // Base-constructor calls share the .ctor signature but must stay untouched.
            if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Newobj) &&
                instruction.Operand is MethodReference called &&
                (called.Name != ".ctor" || instruction.OpCode == OpCodes.Newobj) &&
                replacements.TryGetValue(called.FullName, out var replacement))
            {
                // Same stack effect as the original call, so the rest of the body is unchanged.
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = replacement;
                replaced++;
            }
        }

        Console.WriteLine($"Triggernometry startup files are read shared and startup notices stay out of dialogs ({replaced}).");
    }
}
