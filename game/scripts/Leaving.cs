using System.Runtime.InteropServices;
using Godot;

namespace Resurgency.Game;

/// <summary>
/// Closes the game: says goodbye to the server, then ends the program at once.
/// The engine's own way out takes everything apart while the garbage collector may still be handing objects back,
/// and now and then crashes doing so. Nothing is left to save by then, and the system frees the rest.
/// </summary>
public static class Leaving
{
    public static void Leave(this SceneTree tree, int code = 0)
    {
        (tree.CurrentScene as Main)?.HangUp();
        // A recording is only finished by the engine's own way out.
        if (OS.HasFeature("movie")) { tree.Quit(code); return; }
        // The usual exit still runs the engine's last clean-up while its audio and other threads carry on, which can crash too.
        try
        {
            if (OperatingSystem.IsWindows()) TerminateProcess(GetCurrentProcess(), (uint)code);
            else if (OperatingSystem.IsLinux()) { fflush(0); _exit(code); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        System.Environment.Exit(code);
    }

    [DllImport("kernel32")] static extern nint GetCurrentProcess();
    [DllImport("kernel32")] static extern bool TerminateProcess(nint process, uint code);
    [DllImport("libc")] static extern int fflush(nint stream);
    [DllImport("libc")] static extern void _exit(int code);
}
