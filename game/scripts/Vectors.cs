using Godot;

namespace Resurgency.Game;

public static class Flat
{
    public static System.Numerics.Vector2 N(this Vector2 v) => new(v.X, v.Y);
}
