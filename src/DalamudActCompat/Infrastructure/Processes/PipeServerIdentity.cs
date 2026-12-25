using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DalamudActCompat.Infrastructure.Processes;

// CurrentUserOnly keeps other Windows accounts out, but not another program of the same user
// that creates the pipe first. What goes through these pipes includes the player's AI key and
// commands for the game, so the other end has to be the process that was just started.
internal static partial class PipeServerIdentity
{
    public static void Require(PipeStream pipe, int processId)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != (uint)processId)
            throw new IOException($"The pipe is not served by process {processId}.");
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
