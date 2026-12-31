using System.Numerics;

namespace Resurgency.Sim;

/// <summary>What others need to know to draw a player and to hit them.</summary>
public struct Pose
{
    public Vector3 Position, Velocity;
    public float Yaw, Pitch, Height, Lean;
    public float Aim, Lowered;        // 0 to 1, as in GunState
    public float Reload;              // progress, 0 when not reloading
    public float Stride;              // walk cycle, radians
    public float Limp;                // 1 when dead; only ever set for drawing
    public bool Sprinting, Grounded;
    public bool Sidearm;              // holding the short weapon

    public static Pose Of(in PlayerState p, in Arms a, float yaw, float pitch) => Of(p, a.InHand, yaw, pitch) with { Sidearm = a.Held == 1 };

    public static Pose Of(in PlayerState p, in GunState g, float yaw, float pitch) => new()
    {
        Position = p.Position, Velocity = p.Velocity, Yaw = yaw, Pitch = pitch, Height = p.Height, Lean = p.Lean,
        Aim = g.Aim, Lowered = MathF.Max(g.Lowered, g.Away), Reload = g.Reload, Stride = p.Stride, Sprinting = p.Sprinting, Grounded = p.Grounded,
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
        pose.Aim = float.Lerp(a.Aim, b.Aim, t);
        pose.Lowered = float.Lerp(a.Lowered, b.Lowered, t);
        // A reload that starts or ends between two updates has nothing to blend with.
        if (a.Reload > 0 && b.Reload > a.Reload) pose.Reload = float.Lerp(a.Reload, b.Reload, t);
        pose.Stride = a.Stride + MathF.IEEERemainder(b.Stride - a.Stride, MathF.Tau) * t;
        return pose;
    }
}

public readonly record struct Part(Zone Zone, Vector3 Centre, Vector3 Half, Quaternion Turn);

/// <summary>Two bones and the joint between them, for arms and legs.</summary>
public static class Limb
{
    /// <summary>Bends toward the pole to reach the target, or points at it when it is too far.</summary>
    public static (Vector3 Joint, Vector3 End) Reach(Vector3 from, Vector3 to, float upper, float lower, Vector3 pole)
    {
        var way = to - from;
        var far = MathF.Max(way.Length(), 1e-4f);
        way /= far;
        far = Math.Clamp(far, MathF.Abs(upper - lower) + 0.01f, (upper + lower) * 0.999f);
        var along = (upper * upper - lower * lower + far * far) / (2 * far);
        var side = pole - way * Vector3.Dot(pole, way);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitX;
        return (from + way * along + side * MathF.Sqrt(MathF.Max(0, upper * upper - along * along)), from + way * far);
    }

    /// <summary>The turn that stands a box's Y axis along a bone, keeping its X axis near "right".</summary>
    public static Quaternion Along(Vector3 from, Vector3 to, Vector3 right)
    {
        var y = Vector3.Normalize(from - to);
        var z = Vector3.Cross(right, y);
        z = z.LengthSquared() > 1e-6f ? Vector3.Normalize(z) : Vector3.UnitZ;
        var x = Vector3.Cross(y, z);
        return Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }
}

/// <summary>
/// The boxes that make up a body, posed. The game draws these same boxes, swinging legs and all, so what you see is exactly what you can hit.
/// </summary>
public static class Hitbox
{
    const float FullHeight = 1.75f, LegBone = 0.21f, ArmBone = 0.28f;

    // Zone, distance from the top of the head to the box centre as a share of height, forward offset, half size.
    static readonly (Zone Zone, float Down, float Ahead, Vector3 Half)[] Trunk =
    [
        (Zone.Head, 0.07f, 0.02f, new(0.09f, 0.0625f, 0.105f)),
        (Zone.Chest, 0.25f, 0, new(0.19f, 0.105f, 0.12f)),
        (Zone.Stomach, 0.44f, 0, new(0.17f, 0.085f, 0.11f)),
        (Zone.Pelvis, 0.56f, 0, new(0.165f, 0.036f, 0.105f)),
    ];

    /// <summary>Always in the same order: head, chest, stomach, pelvis, then arms (shoulder, upper, lower) and legs (thigh, shin, boot), right side first.</summary>
    public static Part[] Parts(in Pose p, MovementStats m)
    {
        var body = new Frame(p, m);
        var parts = new Part[Trunk.Length + 12];
        int n = 0;
        foreach (var (zone, down, ahead, half) in Trunk)
        {
            bool upper = down * body.Length < body.Rise;
            var turn = body.Tilt * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, upper ? -body.Roll : 0);
            if (zone == Zone.Head) turn *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, body.Tip * 1.2f + p.Pitch * 0.5f * (1 - p.Limp));
            parts[n++] = body.Place(zone, body.At(0, down * body.Length, ahead), half with { Y = half.Y * body.Length }, turn);
        }

        var (gun, gunTurn) = Hold(p, body);
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            var shoulder = body.At(0.215f * side, 0.19f * body.Length, 0);
            var grip = side > 0 ? new Vector3(0, -0.06f, 0.15f) : SupportHand(p.Reload, p.Sidearm);
            var hand = Vector3.Lerp(gun + Vector3.Transform(grip, gunTurn), body.At(0.34f * side, 0.42f * body.Length, 0.1f), p.Limp);
            hand.Y = MathF.Max(hand.Y, 0.06f);
            var (elbow, wrist) = Limb.Reach(shoulder, hand, ArmBone, ArmBone, new(side * 0.45f, -1, 0.2f));
            elbow.Y = MathF.Max(elbow.Y, 0.06f);
            // The shoulder is the top of the upper arm, so armor can cover it on its own.
            var cap = Vector3.Lerp(shoulder, elbow, 0.42f);
            parts[n++] = Bone(body, Zone.Shoulders, shoulder, cap, 0.06f, 0.065f, ArmBone * 0.42f);
            parts[n++] = Bone(body, Zone.Arms, cap, elbow, 0.055f, 0.06f, ArmBone * 0.58f);
            parts[n++] = Bone(body, Zone.Arms, elbow, wrist, 0.045f, 0.045f, ArmBone);
        }

        // Feet swing along the way the body is moving; the one going forward is off the ground.
        var going = Vector3.Transform(p.Velocity with { Y = 0 }, Quaternion.Conjugate(body.Facing));
        var speed = going.Length();
        if (speed > 0.01f) going /= speed;
        var swing = MathF.Min(0.42f, 0.13f * speed) * (1 - p.Limp);
        var bent = Math.Clamp((m.StandHeight - p.Height) / (m.StandHeight - m.CrouchHeight), 0, 1) * (1 - body.Tip);
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            var hip = body.At(0.095f * side, 0.53f * body.Length, 0);
            var foot = body.At((0.105f + 0.1f * body.Tip) * side, body.Length - 0.05f, 0);
            var phase = p.Stride + (side > 0 ? 0 : MathF.PI);
            float forward = MathF.Sin(phase), up = MathF.Max(0, MathF.Cos(phase));
            if (p.Grounded || p.Limp > 0)
            {
                foot += going * (swing * forward * (1 - body.Tip));
                foot.Y += up * swing * 0.45f * (1 - body.Tip);
                // Crawling draws the knees up in turn; crouching keeps one foot ahead.
                foot += new Vector3(side * 0.1f, 0, -0.5f) * (body.Tip * up * MathF.Min(1, speed / m.ProneSpeed) * (1 - p.Limp));
                foot.Z -= side * -0.17f * bent;
            }
            else foot += new Vector3(0, 0.16f, side * 0.14f);
            foot.Y = MathF.Max(float.Lerp(foot.Y, 0.08f, body.Tip), 0.05f);
            var pole = Vector3.Lerp(new(0.15f * side, 0, -1), new(side, 0.1f, 0), body.Tip);
            float bone = LegBone * 2;
            var (knee, ankle) = Limb.Reach(hip, foot, bone, bone, pole);
            knee.Y = MathF.Max(knee.Y, 0.07f);
            parts[n++] = Bone(body, Zone.Legs, hip, knee, 0.08f, 0.085f, bone);
            parts[n++] = Bone(body, Zone.Legs, knee, ankle, 0.06f, 0.065f, bone);
            var toe = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -body.Tip * 1.2f - (1 - body.Tip) * MathF.Max(0, -forward) * swing);
            parts[n++] = body.Place(Zone.Legs, ankle + Vector3.Transform(new(0, -0.005f, -0.045f), toe), new(0.05f, 0.045f, 0.125f), toe);
        }
        return parts;
    }

    static Part Bone(in Frame body, Zone zone, Vector3 from, Vector3 to, float wide, float deep, float length) =>
        body.Place(zone, (from + to) / 2, new(wide, length / 2 + 0.02f, deep), Limb.Along(from, to, Vector3.UnitX));

    /// <summary>Where the middle of the weapon is and how it is turned.</summary>
    public static (Vector3 Centre, Quaternion Turn) Weapon(in Pose p, MovementStats m)
    {
        var body = new Frame(p, m);
        var (at, turn) = Hold(p, body);
        return (p.Position + Vector3.Transform(at, body.Facing), body.Facing * turn);
    }

    static (Vector3 At, Quaternion Turn) Hold(in Pose p, in Frame body)
    {
        static float Smooth(float t) => t * t * (3 - 2 * t);
        float aim = Smooth(p.Aim), low = Smooth(p.Lowered), load = Smooth(Math.Clamp(MathF.Min(p.Reload, 1 - p.Reload) * 7, 0, 1));
        var hold = Vector3.Lerp(p.Sidearm ? new(0.05f, 0.05f, -0.5f) : new(0.13f, 0, -0.33f), p.Sidearm ? new(0.02f, 0.19f, -0.55f) : new(0.05f, 0.19f, -0.37f), aim);
        hold = Vector3.Lerp(hold, new(0.08f, 0.1f, -0.62f), body.Tip);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, p.Pitch);
        hold = Vector3.Transform(hold, turn);
        // Running carries the weapon across the body, swinging with the steps.
        var beat = MathF.Sin(p.Stride);
        hold = Vector3.Lerp(hold, new(0.02f + 0.03f * beat, -0.05f, -0.29f), low);
        turn = Quaternion.Slerp(turn, Quaternion.CreateFromYawPitchRoll(0.85f + 0.12f * beat, -0.35f, 0), low);
        hold += new Vector3(-0.03f, 0.03f, 0.03f) * load;
        turn *= Quaternion.CreateFromYawPitchRoll(0.15f * load, 0.4f * load, -0.5f * load);
        var at = body.At(0, 0.25f * body.Length, 0) + hold;
        return (at with { Y = MathF.Max(at.Y, 0.14f) }, turn);
    }

    /// <summary>The left hand on the weapon: on the handguard, or fetching a magazine during a reload.</summary>
    static Vector3 SupportHand(float reload, bool sidearm)
    {
        // A sidearm is held in both hands, and its magazine goes in the grip.
        Vector3 guard = sidearm ? new(-0.045f, -0.075f, 0.12f) : new(0, -0.05f, -0.13f), well = sidearm ? new(-0.01f, -0.18f, 0.16f) : new(0, -0.17f, 0.03f), pouch = new(-0.1f, -0.38f, 0.22f);
        float Part(float from, float to) { var t = Math.Clamp((reload - from) / (to - from), 0, 1); return t * t * (3 - 2 * t); }
        var hand = Vector3.Lerp(guard, well, Part(0.04f, 0.14f));
        hand = Vector3.Lerp(hand, pouch, Part(0.18f, 0.36f));
        hand = Vector3.Lerp(hand, well, Part(0.42f, 0.58f));
        return Vector3.Lerp(hand, guard, Part(0.7f, 0.9f));
    }

    /// <summary>The body's own space: feet at the origin, facing -Z.</summary>
    readonly struct Frame
    {
        public readonly Quaternion Facing, Tilt;
        public readonly float Tip, Length, Rise, Roll;
        readonly Vector3 _feet;
        readonly float _height, _lean;

        public Frame(in Pose p, MovementStats m)
        {
            // Between crouch and prone the body tips forward around the head until it lies behind it.
            Tip = Math.Clamp((m.CrouchHeight - p.Height) / (m.CrouchHeight - m.ProneHeight), 0, 1);
            var angle = Tip * 86 * MathF.PI / 180;
            // The legs unfold only as fast as there is room for them above the ground.
            Length = MathF.Min(FullHeight, p.Height / MathF.Cos(angle));
            // Lean slides the upper body sideways, matching the camera, and rolls it.
            Rise = 0.55f * Length;
            _lean = p.Lean * m.LeanOffsetM;
            Roll = MathF.Atan2(_lean, Rise);
            Facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, p.Yaw);
            Tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -angle);
            (_feet, _height) = (p.Position, p.Height);
        }

        /// <summary>A point on the body, given how far it is to the side, below the top of the head, and ahead.</summary>
        public Vector3 At(float side, float down, float ahead) =>
            Vector3.Transform(new Vector3(side, -down, -ahead), Tilt)
            + new Vector3(_lean * (MathF.Max(0, Rise - down) / Rise), _height - (0.11f + 0.17f * MathF.Min(1, down / 0.8f)) * Tip, -0.1f * Tip);

        public Part Place(Zone zone, Vector3 centre, Vector3 half, Quaternion turn) =>
            new(zone, _feet + Vector3.Transform(centre with { Y = MathF.Max(centre.Y, 0.05f) }, Facing), half, Facing * turn);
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
