using System.Numerics;

namespace Resurgency.Sim;

/// <summary>How far a moving box got, and the surface that stopped it.</summary>
public readonly record struct Sweep(Vector3 Travel, bool Hit, Vector3 Normal);

/// <summary>Where a ray met a surface, what it is made of, and how much of it lies along the ray (metres).</summary>
public readonly record struct RayHit(bool Hit, Vector3 Point, Vector3 Normal, string Material = "", float Thickness = float.PositiveInfinity);

/// <summary>The only things the simulation asks of a game engine.</summary>
public interface IWorld
{
    /// <summary>Moves an upright box standing at <paramref name="feet"/> along <paramref name="motion"/>.</summary>
    Sweep SweepBox(Vector3 feet, float halfWidth, float height, Vector3 motion);
    bool Fits(Vector3 feet, float halfWidth, float height);
    RayHit Ray(Vector3 from, Vector3 to);
}

/// <summary>A small world made of boxes, for tests and measurements without an engine.</summary>
public sealed class BoxWorld : IWorld
{
    const float Skin = 0.001f;
    readonly List<(Vector3 Min, Vector3 Max, string Material)> _boxes = [];

    public BoxWorld Add(Vector3 min, Vector3 max, string material = "") { _boxes.Add((min, max, material)); return this; }

    public static BoxWorld Flat() => new BoxWorld().Add(new(-500, -1, -500), new(500, 0, 500));

    public Sweep SweepBox(Vector3 feet, float halfWidth, float height, Vector3 motion)
    {
        var (t, normal, _, _) = Cast(feet + new Vector3(0, height / 2, 0), new(halfWidth, height / 2, halfWidth), motion);
        if (t >= 1) return new(motion, false, default);
        var length = motion.Length();
        return new(motion * MathF.Max(0, t - Skin / MathF.Max(length, 1e-6f)), true, normal);
    }

    public bool Fits(Vector3 feet, float halfWidth, float height) => !_boxes.Any(b =>
        feet.X + halfWidth > b.Min.X && feet.X - halfWidth < b.Max.X &&
        feet.Y + height > b.Min.Y && feet.Y < b.Max.Y &&
        feet.Z + halfWidth > b.Min.Z && feet.Z - halfWidth < b.Max.Z);

    public RayHit Ray(Vector3 from, Vector3 to)
    {
        var (t, normal, exit, material) = Cast(from, Vector3.Zero, to - from);
        return t >= 1 ? default : new(true, from + (to - from) * t, normal, material, (exit - t) * (to - from).Length());
    }

    (float T, Vector3 Normal, float Exit, string Material) Cast(Vector3 centre, Vector3 half, Vector3 motion)
    {
        float best = 1, bestExit = 1;
        var material = "";
        Vector3 normal = default;
        foreach (var b in _boxes)
        {
            Vector3 lo = b.Min - half, hi = b.Max + half;
            float enter = float.NegativeInfinity, exit = float.PositiveInfinity;
            int axis = -1;
            for (int i = 0; i < 3; i++)
            {
                if (MathF.Abs(motion[i]) < 1e-9f)
                {
                    if (centre[i] <= lo[i] || centre[i] >= hi[i]) { exit = float.NegativeInfinity; break; }
                    continue;
                }
                float a = (lo[i] - centre[i]) / motion[i], c = (hi[i] - centre[i]) / motion[i];
                if (a > c) (a, c) = (c, a);
                if (a > enter) { enter = a; axis = i; }
                exit = MathF.Min(exit, c);
            }
            if (axis < 0 || enter >= exit || enter < -1e-4f || enter >= best) continue;
            best = MathF.Max(0, enter);
            bestExit = exit;
            material = b.Material;
            normal = default;
            normal[axis] = -MathF.Sign(motion[axis]);
        }
        return (best, normal, bestExit, material);
    }
}
