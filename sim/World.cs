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

/// <summary>A world made of boxes, for the server, its bots, and tests. Looks up only the boxes near a question, so large maps cost little more than small ones.</summary>
public sealed class BoxWorld : IWorld
{
    const float Skin = 0.001f;
    readonly List<(Vector3 Min, Vector3 Max, string Material)> _boxes = [];
    // The ground cut into squares, each listing the boxes over it, in the order they were added.
    int[][]? _squares;
    Vector2 _corner;
    float _side;
    int _wide, _deep;

    public BoxWorld Add(Vector3 min, Vector3 max, string material = "") { _boxes.Add((min, max, material)); _squares = null; return this; }

    public static BoxWorld Flat() => new BoxWorld().Add(new(-500, -1, -500), new(500, 0, 500));

    int[][] Squares()
    {
        if (_squares is { } done) return done;
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var b in _boxes) (lo, hi) = (Vector2.Min(lo, new(b.Min.X, b.Min.Z)), Vector2.Max(hi, new(b.Max.X, b.Max.Z)));
        if (_boxes.Count == 0) (lo, hi) = (default, Vector2.One);
        _side = MathF.Max(3, MathF.Max(hi.X - lo.X, hi.Y - lo.Y) / 128);
        _corner = lo - new Vector2(0.01f);
        (_wide, _deep) = ((int)((hi.X - _corner.X) / _side) + 1, (int)((hi.Y - _corner.Y) / _side) + 1);
        var lists = new List<int>[_wide * _deep];
        for (int i = 0; i < _boxes.Count; i++)
        {
            var (x0, z0, x1, z1) = Under(new(_boxes[i].Min.X, _boxes[i].Min.Z), new(_boxes[i].Max.X, _boxes[i].Max.Z));
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) (lists[z * _wide + x] ??= []).Add(i);
        }
        return _squares = [.. lists.Select(l => l?.ToArray() ?? [])];
    }

    (int X0, int Z0, int X1, int Z1) Under(Vector2 lo, Vector2 hi) =>
        (Math.Clamp((int)MathF.Floor((lo.X - _corner.X) / _side), 0, _wide - 1), Math.Clamp((int)MathF.Floor((lo.Y - _corner.Y) / _side), 0, _deep - 1),
         Math.Clamp((int)MathF.Floor((hi.X - _corner.X) / _side), 0, _wide - 1), Math.Clamp((int)MathF.Floor((hi.Y - _corner.Y) / _side), 0, _deep - 1));

    public Sweep SweepBox(Vector3 feet, float halfWidth, float height, Vector3 motion)
    {
        var (t, normal, _, _) = Cast(feet + new Vector3(0, height / 2, 0), new(halfWidth, height / 2, halfWidth), motion);
        if (t >= 1) return new(motion, false, default);
        var length = motion.Length();
        return new(motion * MathF.Max(0, t - Skin / MathF.Max(length, 1e-6f)), true, normal);
    }

    public bool Fits(Vector3 feet, float halfWidth, float height)
    {
        var squares = Squares();
        var (x0, z0, x1, z1) = Under(new(feet.X - halfWidth, feet.Z - halfWidth), new(feet.X + halfWidth, feet.Z + halfWidth));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                foreach (var i in squares[z * _wide + x])
                {
                    var b = _boxes[i];
                    if (feet.X + halfWidth > b.Min.X && feet.X - halfWidth < b.Max.X && feet.Y + height > b.Min.Y && feet.Y < b.Max.Y && feet.Z + halfWidth > b.Min.Z && feet.Z - halfWidth < b.Max.Z) return false;
                }
        return true;
    }

    public RayHit Ray(Vector3 from, Vector3 to)
    {
        var (t, normal, exit, material) = Cast(from, Vector3.Zero, to - from);
        return t >= 1 ? default : new(true, from + (to - from) * t, normal, material, (exit - t) * (to - from).Length());
    }

    (float T, Vector3 Normal, float Exit, string Material) Cast(Vector3 centre, Vector3 half, Vector3 motion)
    {
        var squares = Squares();
        float best = 1, bestExit = 1;
        var material = "";
        Vector3 normal = default, end = centre + motion;
        var (x0, z0, x1, z1) = Under(new(MathF.Min(centre.X, end.X) - half.X, MathF.Min(centre.Z, end.Z) - half.Z), new(MathF.Max(centre.X, end.X) + half.X, MathF.Max(centre.Z, end.Z) + half.Z));
        if (x1 - x0 + z1 - z0 <= 2 || half != Vector3.Zero)
        {
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) foreach (var i in squares[z * _wide + x]) Try(i);
            return (best, normal, bestExit, material);
        }
        // A long thin ray: go through the squares under it one after another, and stop once nothing nearer can turn up.
        for (int z = z0; z <= z1; z++)
        {
            // Where the ray crosses this row, a little widened against rounding.
            float from = 0, to = 1;
            if (MathF.Abs(motion.Z) > 1e-6f)
            {
                float a = (_corner.Y + z * _side - 0.01f - centre.Z) / motion.Z, b = (_corner.Y + (z + 1) * _side + 0.01f - centre.Z) / motion.Z;
                (from, to) = (MathF.Max(0, MathF.Min(a, b)), MathF.Min(1, MathF.Max(a, b)));
                // What lies outside the map belongs to its outermost row.
                if (z == z0 || z == z1) (from, to) = (centre.Z <= end.Z == (z == z0) ? 0 : from, centre.Z <= end.Z == (z == z1) ? 1 : to);
            }
            if (from > to || from > best) continue;
            float p = centre.X + motion.X * from, q = centre.X + motion.X * to;
            var (c0, _, c1, _) = Under(new(MathF.Min(p, q) - 0.01f, 0), new(MathF.Max(p, q) + 0.01f, 0));
            for (int x = c0; x <= c1; x++) foreach (var i in squares[z * _wide + x]) Try(i);
        }
        return (best, normal, bestExit, material);

        void Try(int which)
        {
            var b = _boxes[which];
            Vector3 lo = b.Min - half, hi = b.Max + half;
            float enter = float.NegativeInfinity, exit = float.PositiveInfinity;
            int axis = -1;
            for (int i = 0; i < 3; i++)
            {
                if (MathF.Abs(motion[i]) < 1e-9f)
                {
                    if (centre[i] <= lo[i] || centre[i] >= hi[i]) return;
                    continue;
                }
                float a = (lo[i] - centre[i]) / motion[i], c = (hi[i] - centre[i]) / motion[i];
                if (a > c) (a, c) = (c, a);
                if (a > enter) { enter = a; axis = i; }
                exit = MathF.Min(exit, c);
            }
            if (axis < 0 || enter >= exit || enter < -1e-4f || enter >= best) return;
            best = MathF.Max(0, enter);
            bestExit = exit;
            material = b.Material;
            normal = default;
            normal[axis] = -MathF.Sign(motion[axis]);
        }
    }
}
