using System.Numerics;

namespace Resurgency.Sim;

/// <summary>What others need to know to draw a player and to hit them.</summary>
public struct Pose
{
    public Vector3 Position, Velocity;
    public float Yaw, Pitch, Height, Lean;
    public bool Aiming, Sprinting, Grounded, Reloading;

    public static Pose Of(in PlayerState p, in GunState g, float yaw, float pitch) => new()
    {
        Position = p.Position, Velocity = p.Velocity, Yaw = yaw, Pitch = pitch, Height = p.Height, Lean = p.Lean,
        Aiming = g.Aim > 0.5f, Sprinting = p.Sprinting, Grounded = p.Grounded, Reloading = g.ReloadLeft > 0,
    };

    public static Pose Lerp(in Pose a, in Pose b, float t)
    {
        var pose = t < 0.5f ? a : b;
        pose.Position = Vector3.Lerp(a.Position, b.Position, t);
        pose.Velocity = Vector3.Lerp(a.Velocity, b.Velocity, t);
        pose.Yaw = a.Yaw + MathF.IEEERemainder(b.Yaw - a.Yaw, MathF.Tau) * t;
        pose.Pitch = float.Lerp(a.Pitch, b.Pitch, t);
        pose.Height = float.Lerp(a.Height, b.Height, t);
        pose.Lean = float.Lerp(a.Lean, b.Lean, t);
        return pose;
    }
}

public readonly record struct Part(Zone Zone, Vector3 Centre, Vector3 Half, Quaternion Turn);

/// <summary>
/// The boxes that make up a body. The game draws these same boxes, so what you see is exactly what you can hit.
/// </summary>
public static class Hitbox
{
    const float FullHeight = 1.75f;

    // Zone, distance from the top of the head to the box centre as a share of height, side offset, forward offset, half size.
    static readonly (Zone Zone, float Down, float Side, float Ahead, Vector3 Half)[] Layout =
    [
        (Zone.Head, 0.07f, 0, 0.02f, new(0.09f, 0.0625f, 0.105f)),
        (Zone.Chest, 0.25f, 0, 0, new(0.19f, 0.105f, 0.12f)),
        (Zone.Stomach, 0.44f, 0, 0, new(0.17f, 0.085f, 0.11f)),
        (Zone.Arms, 0.31f, 0.25f, 0.06f, new(0.055f, 0.15f, 0.07f)),
        (Zone.Arms, 0.31f, -0.25f, 0.06f, new(0.055f, 0.15f, 0.07f)),
        (Zone.Legs, 0.765f, 0.095f, 0, new(0.08f, 0.235f, 0.09f)),
        (Zone.Legs, 0.765f, -0.095f, 0, new(0.08f, 0.235f, 0.09f)),
    ];

    public static Part[] Parts(in Pose p, MovementStats m)
    {
        // Between crouch and prone the body tips forward around the head until it lies behind it.
        var tip = Math.Clamp((m.CrouchHeight - p.Height) / (m.CrouchHeight - m.ProneHeight), 0, 1);
        var angle = tip * 86 * MathF.PI / 180;
        // The legs unfold only as fast as there is room for them above the ground.
        var length = MathF.Min(FullHeight, p.Height / MathF.Cos(angle));
        // Lean slides the upper body sideways, matching the camera, and rolls it.
        var rise = 0.55f * length;
        var roll = MathF.Atan2(p.Lean * m.LeanOffsetM, rise);

        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, p.Yaw);
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -angle);
        var parts = new Part[Layout.Length];
        for (int i = 0; i < Layout.Length; i++)
        {
            var (zone, down, side, ahead, half) = Layout[i];
            var fromTop = down * length;
            var above = MathF.Max(0, rise - fromTop) / rise;
            var local = new Vector3(side, -fromTop, -ahead);
            var turned = Vector3.Transform(local, tilt) + new Vector3(p.Lean * m.LeanOffsetM * above, p.Height - 0.11f * tip, -0.1f * tip);
            var turn = facing * tilt * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, above > 0 ? -roll : 0);
            parts[i] = new(zone, p.Position + Vector3.Transform(turned, facing), half with { Y = half.Y * length }, turn);
        }
        return parts;
    }

    /// <summary>
    /// Finds where a segment enters the body, as shares of its length, and the most serious zone on its path.
    /// </summary>
    public static (Zone Zone, float At, float Depth)? Ray(in Pose pose, MovementStats m, Vector3 from, Vector3 to, BodyStats body)
    {
        // Cheap reject: nothing reaches further than this from the feet.
        var d = to - from;
        var nearest = from + d * Math.Clamp(Vector3.Dot(pose.Position - from, d) / MathF.Max(d.LengthSquared(), 1e-9f), 0, 1);
        if (Vector3.DistanceSquared(nearest, pose.Position) > 2.3f * 2.3f) return null;

        float at = float.PositiveInfinity, depth = 0, worst = -1;
        Zone zone = default;
        foreach (var part in Parts(pose, m))
        {
            if (Box(part, from, d) is not { } hit) continue;
            at = MathF.Min(at, hit.In);
            depth += hit.Out - hit.In;
            if (body.Zones[part.Zone] > worst) (worst, zone) = (body.Zones[part.Zone], part.Zone);
        }
        return worst < 0 ? null : (zone, at, depth);
    }

    static (float In, float Out)? Box(in Part part, Vector3 from, Vector3 d)
    {
        var back = Quaternion.Conjugate(part.Turn);
        var o = Vector3.Transform(from - part.Centre, back);
        var v = Vector3.Transform(d, back);
        float enter = 0, exit = float.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            if (MathF.Abs(v[i]) < 1e-9f)
            {
                if (MathF.Abs(o[i]) > part.Half[i]) return null;
                continue;
            }
            float a = (-part.Half[i] - o[i]) / v[i], b = (part.Half[i] - o[i]) / v[i];
            enter = MathF.Max(enter, MathF.Min(a, b));
            exit = MathF.Min(exit, MathF.Max(a, b));
        }
        return enter <= exit && enter <= 1 ? (enter, exit) : null;
    }
}
