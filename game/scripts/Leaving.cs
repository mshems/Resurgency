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
        System.Environment.Exit(code);
    }
}
