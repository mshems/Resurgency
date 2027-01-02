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
    public float Ease;                // only ever set for drawing: 1 when nothing has been shot at for a while and the weapon has come down to rest
    public float Breath;              // radians; only ever set for drawing: breathing, shifting weight and looking about while standing
    public float Away;                // 1 with the weapon in hand all the way put away, while switching or throwing
    public float Throw;               // as in Arms, and 1 from there until the weapon is back in hand
    public float Toss;                // as in Arms: 1 for one tossed from below
    public Vector3 Give;              // only ever set for drawing: how far a knock or a change of pace has thrown the chest, a few centimetres
    public Vector3 Jolt;              // only ever set for drawing: how far firing or a hit has the weapon turned up and to the left, in radians, and then pushed back, in metres. The hands go with it
    public float Duck;                // only ever set for drawing: 0 to 1, chin down and shoulders up from a round that went past close by
    public Vector2 Treads;            // only ever set for drawing: how far the ground under the right foot and the left is above where the body stands
    public int Grenade;               // which one is being thrown, from 1
    public bool Sprinting, Grounded;
    public float Vault;               // 0, or how far over a wall: the head is over the hand at a half
    public Vector3 VaultAt;           // where the hand goes, on top of the wall
    public float VaultRise, VaultDrop; // how far the top of the wall is above the ground before it and beyond it
    public bool Sidearm;              // holding the short weapon
    public Steps Steps;               // which recorded movement the legs and back follow

    public static Pose Of(in PlayerState p, in Arms a, float yaw, float pitch) => Of(p, a.InHand, yaw, pitch) with { Sidearm = a.Held == 1, Throw = a.Thrown && a.Throw == 0 ? 1 : a.Throw, Grenade = a.Throw > 0 ? a.Last : 0, Toss = a.Toss };

    public static Pose Of(in PlayerState p, in GunState g, float yaw, float pitch) => new()
    {
        Vault = p.Vault, VaultAt = p.Vault > 0 ? p.VaultAt : default, VaultRise = p.Vault > 0 ? p.VaultAt.Y - p.VaultFrom.Y : 0, VaultDrop = p.Vault > 0 ? p.VaultAt.Y - p.VaultTo.Y : 0,
        Position = p.Position, Velocity = p.Velocity, Yaw = yaw, Pitch = pitch, Height = p.Height, Lean = p.Lean,
        Aim = g.Aim, Lowered = g.Lowered, Away = g.Away, Reload = g.Reload, Stride = p.Stride, Sprinting = p.Sprinting, Grounded = p.Grounded,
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
        if (a.Vault > 0 && b.Vault > a.Vault) (pose.Vault, pose.VaultAt, pose.VaultRise, pose.VaultDrop) = (float.Lerp(a.Vault, b.Vault, t), b.VaultAt, b.VaultRise, b.VaultDrop);
        if (a.Sidearm == b.Sidearm) pose.Away = float.Lerp(a.Away, b.Away, t);
        if (a.Throw > 0 && b.Throw > a.Throw) pose.Throw = float.Lerp(a.Throw, b.Throw, t);
        pose.Toss = float.Lerp(a.Toss, b.Toss, t);
        // A reload that starts or ends between two updates has nothing to blend with.
        if (a.Reload > 0 && b.Reload > a.Reload) pose.Reload = float.Lerp(a.Reload, b.Reload, t);
        pose.Stride = a.Stride + MathF.IEEERemainder(b.Stride - a.Stride, MathF.Tau) * t;
        pose.Steps = Steps.Lerp(a, b, t);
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
    // A grown man of 1.75 m: hip joints a little over half way up, thigh and shin each near a quarter of his height.
    /// <summary>The ball of a foot, from the ankle.</summary>
    static readonly Vector3 Ball = new(0, -0.05f, -0.11f);

    const float LegBone = 0.419f, ArmBone = 0.28f, Forearm = 0.215f, Back = 0.5175f, NeckDown = 0.3325f, HeadDown = 0.1225f;

    // Half sizes of what does not bend.
    static readonly (Zone Zone, Vector3 Half)[] Trunk =
    [
        (Zone.Head, new(0.09f, 0.109375f, 0.105f)), (Zone.Chest, new(0.19f, 0.18375f, 0.12f)), (Zone.Stomach, new(0.17f, 0.115f, 0.11f)), (Zone.Pelvis, new(0.165f, 0.063f, 0.105f)),
    ];

    /// <summary>Always in the same order: head, chest, stomach, pelvis, then arms (shoulder, upper, lower) and legs (thigh, shin, boot), right side first.</summary>
    public static Part[] Parts(in Pose p, MovementStats m)
    {
        var body = new Frame(p, m);
        var parts = new Part[Trunk.Length + 12];
        int n = 0;
        foreach (var (zone, half) in Trunk)
        {
            var (at, turn) = zone switch
            {
                Zone.Head => (body.Head, body.Gaze),
                Zone.Chest => (body.Neck - body.Spine * 0.105f, body.Chest),
                Zone.Stomach => (body.Neck - body.Spine * (0.4f * body.Long / Back), Quaternion.Slerp(body.Chest, body.Pelvis, 0.5f)),
                _ => (body.Hip - Vector3.Transform(new(0, 0.0525f, 0), body.Pelvis), body.Pelvis),
            };
            parts[n++] = body.Place(zone, at, half, turn);
        }

        var (gun, gunTurn) = Hold(p, body);
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            var (shoulder, elbow, wrist, _, _, hinge, free) = Arm(p, body, gun, gunTurn, side);
            // The forearm's box takes in the fist.
            wrist = elbow + (wrist - elbow) * (ArmBone / Forearm);
            // The shoulder is the top of the upper arm, so armor can cover it on its own.
            var cap = Vector3.Lerp(shoulder, elbow, 0.42f);
            // Rolled from how it hangs, or the sleeve would spin round whenever the arm points straight out to the side.
            var sleeve = Vector3.Transform(Vector3.UnitX, Between(-Vector3.UnitY, elbow - shoulder));
            sleeve = Rolled(elbow - shoulder, sleeve, hinge, side > 0 ? -2.6f : -0.75f, free);
            parts[n++] = Bone(body, Zone.Shoulders, shoulder, cap, 0.06f, 0.065f, ArmBone * 0.42f, sleeve);
            parts[n++] = Bone(body, Zone.Arms, cap, elbow, 0.055f, 0.06f, ArmBone * 0.58f, sleeve);
            // A forearm points every way there is, straight across included, so it is rolled from how it lies along a weapon: nothing else keeps it from spinning round on the way.
            var along = Vector3.Normalize(new(-0.5f * side, -0.4f, -0.77f));
            // The sleeve goes some of the way round with the hand.
            var cuff = Vector3.Transform(Vector3.UnitX - along * along.X, Between(along, wrist - elbow));
            parts[n++] = Bone(body, Zone.Arms, elbow, wrist, 0.045f, 0.045f, ArmBone, Rolled(wrist - elbow, cuff, hinge, (side > 0 ? -2.45f : -0.37f) + 0.4f * Heave.Of(p).Palm(side, body.Tip), free));
        }

        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            var hip = body.Hip + Vector3.Transform(new(0.095f * side, 0, 0), body.Pelvis);
            var (foot, pole, sole) = body.Step(side, p, m);
            var (knee, ankle) = Limb.Reach(hip, foot, LegBone, LegBone, pole);
            knee.Y = MathF.Max(knee.Y, 0.07f + body.Floor);
            var right = Vector3.Cross(pole, hip - ankle);
            right = right.LengthSquared() > 1e-6f ? Vector3.Normalize(right) : Vector3.UnitX;
            parts[n++] = Bone(body, Zone.Legs, hip, knee, 0.08f, 0.085f, LegBone, right);
            parts[n++] = Bone(body, Zone.Legs, knee, ankle, 0.06f, 0.065f, LegBone, right);
            parts[n++] = body.Place(Zone.Legs, ankle + Vector3.Transform(new(0, -0.005f, -0.045f), sole), new(0.05f, 0.045f, 0.125f), sole);
        }
        return parts;
    }

    /// <summary>How fast and which way the legs carry the body.</summary>
    static Vector3 Pace(in Pose p) => new(p.Velocity.X + p.Steps.Late.X, 0, p.Velocity.Z + p.Steps.Late.Y);

    static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>The smallest turn that takes one way to another.</summary>
    static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        return Quaternion.Normalize(new(Vector3.Cross(from, to), 1.0001f + Vector3.Dot(from, to)));
    }

    /// <summary>Which way a bone's own side faces: as it was, or, as far as "much" says, turned this far about the bone from the axis its elbow bends on.
    /// An arm that swings over the head passes every way there is, and only its elbow says how it is rolled there.</summary>
    static Vector3 Rolled(Vector3 bone, Vector3 was, Vector3 hinge, float by, float much)
    {
        if (much <= 0) return was;
        bone = Vector3.Normalize(bone);
        was = Vector3.Normalize(was - bone * Vector3.Dot(was, bone));
        var to = Vector3.Transform(Vector3.Normalize(hinge - bone * Vector3.Dot(hinge, bone)), Quaternion.CreateFromAxisAngle(bone, by));
        float turn = MathF.Atan2(Vector3.Dot(bone, Vector3.Cross(was, to)), Vector3.Dot(was, to));
        return Vector3.Transform(was, Quaternion.CreateFromAxisAngle(bone, turn * much));
    }

    static Quaternion Spin(float yaw) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);

    static Part Bone(in Frame body, Zone zone, Vector3 from, Vector3 to, float wide, float deep, float length, Vector3? right = null) =>
        body.Place(zone, (from + to) / 2, new(wide, length / 2 + 0.02f, deep), Limb.Along(from, to, right ?? Vector3.UnitX));

    /// <summary>Where the middle of the weapon is and how it is turned.</summary>
    public static (Vector3 Centre, Quaternion Turn) Weapon(in Pose p, MovementStats m)
    {
        var body = new Frame(p, m);
        var (at, turn) = Hold(p, body);
        return (p.Position + Vector3.Transform(at, body.Facing), body.Facing * turn);
    }

    /// <summary>Where the ball of a foot is in the world, and whether it is on the ground.</summary>
    public static (Vector3 Ball, bool Down) Foot(in Pose p, MovementStats m, int side)
    {
        var body = new Frame(p, m);
        var (foot, _, sole) = body.Step(side, p, m);
        return (p.Position + Vector3.Transform(foot + Vector3.Transform(Ball, sole), body.Facing), body.Down(side));
    }

    static (Vector3 At, Quaternion Turn) Hold(in Pose p, in Frame body)
    {
        float aim = Smooth(p.Aim), low = Smooth(p.Lowered), load = Smooth(Math.Clamp(MathF.Min(p.Reload, 1 - p.Reload) * 7, 0, 1));
        var hold = Vector3.Lerp(p.Sidearm ? new(0.05f, 0.05f, -0.5f) : new(0.165f, -0.035f, -0.31f), p.Sidearm ? new(0.02f, 0.25f, -0.55f) : new(0.05f, 0.245f, -0.41f), aim);
        // Lying down, the butt is in front of the shoulder, which leaves the arms room to bend.
        hold = Vector3.Lerp(hold, new(0.07f, 0.1f, p.Sidearm ? -0.73f : -0.66f), body.Tip);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, p.Pitch);
        // Aimed, it turns about the eye and stays in front of it, whether up at a roof or down a stairwell. Otherwise it turns about the chest. The last of the way down the chest cannot follow.
        float eye = MathF.Max(aim, body.Tip) * (p.Pitch > 0 ? 1 : 0.6f);
        var about = (body.Head + new Vector3(0, 0.015f, -0.06f) - body.Rest - body.Sway) * eye;
        // The shoulder goes back as the back arches, and the butt with it.
        var drawn = new Vector3(0, -0.02f, 0.11f) * (MathF.Sin(MathF.Max(0, p.Pitch)) * aim * (1 - body.Tip));
        // Pointing down, the butt slides up over the shoulder and the weapon goes further out, which leaves the right arm room.
        drawn.Z -= 0.05f * Smooth(-MathF.Sin(p.Pitch) * 1.7f) * aim * (1 - body.Tip) * (p.Sidearm ? 0.5f : 1);
        hold = about + Vector3.Transform(hold + drawn - about, turn);
        // Leaning, the head goes further than the chest, and the sights go with it.
        hold.X += (body.Head.X - body.Rest.X - body.Sway.X) * aim;
        // Ready but not aimed, the muzzle is a little across the body, which brings the handguard to the left hand.
        if (!p.Sidearm) turn *= Spin(0.16f * (1 - aim) * (1 - body.Tip));
        // Nobody holds a rifle level at the hip all day. With nothing to shoot at it comes down: butt by the shoulder, muzzle at the ground ahead and a little across the body.
        float eased = Smooth(p.Ease) * (1 - aim) * (1 - body.Tip) * (p.Sidearm ? 0.5f : 1);
        if (eased > 0)
        {
            hold = Vector3.Lerp(hold, Vector3.Transform(new(0.135f, -0.085f, -0.345f), turn), eased);
            turn *= Quaternion.Slerp(Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(0.2f, -0.55f, 0.12f), eased);
        }
        // Running carries the weapon across the body, swinging with the steps. At a jog it sinks part of the way there.
        float beat = MathF.Sin(p.Stride - 0.35f), bounce = MathF.Cos(p.Stride * 2 - 1.1f);
        float pace = Pace(p).Length() * (1 - body.Tip) * (1 - body.Over), loose = 1 - aim, jog = Smooth((pace - 2.4f) / 1.8f) * loose;
        hold += new Vector3(0.012f * beat, 0.011f * MathF.Cos(p.Stride * 2 - 0.7f), 0.008f * MathF.Sin(p.Stride * 2)) * (Smooth(pace / 3) * (0.25f + 0.75f * loose));
        // It follows how the shoulders really turn and dip, about half as far, and hardly at all when aimed.
        turn = Spin(body.Turned * (0.55f * loose + 0.06f)) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, body.Dipped * 0.5f * loose) * turn;
        low = MathF.Max(low, jog * 0.14f);
        // The short one is kept close to the chest in the right hand, and the left arm runs along.
        hold = Vector3.Lerp(hold, p.Sidearm ? new(0.1f + 0.05f * beat, -0.08f + 0.024f * bounce, -0.3f - 0.015f * bounce) : new(-0.01f + 0.075f * beat, -0.07f + 0.024f * bounce, -0.27f - 0.015f * bounce), low);
        turn = Quaternion.Slerp(turn, p.Sidearm ? Quaternion.CreateFromYawPitchRoll(0.75f + 0.15f * beat, -0.1f + 0.07f * bounce, 0.1f * beat) : Quaternion.CreateFromYawPitchRoll(1.1f + 0.12f * beat, -0.2f + 0.07f * bounce, 0.1f * beat), low);
        if (body.Crawl > 0)
        {
            // Crawling, it lies on its side in the crooks of both arms, and goes forward one end at a time with the elbows.
            float pull = MathF.Cos(p.Stride);
            hold = Vector3.Lerp(hold, new(-0.03f, -0.13f, -0.43f), body.Crawl);
            turn = Quaternion.Slerp(turn, Quaternion.CreateFromYawPitchRoll(1.4f - 0.24f * pull, 0.03f, 1.3f), body.Crawl);
        }
        hold += new Vector3(-0.03f, 0.03f, 0.03f) * load;
        turn *= Quaternion.CreateFromYawPitchRoll(0.15f * load, 0.4f * load, -0.5f * load);
        if (p.Reload > 0)
        {
            // One hand alone holds it less steady: it sags while the other is at the pouch, and gives when the magazine is pulled out and when the new one is pushed home.
            var (pull, reach, seat) = Work(p.Reload);
            hold += new Vector3(0.01f * reach, -0.018f * pull - 0.025f * reach + 0.022f * seat, 0);
            turn *= Quaternion.CreateFromYawPitchRoll(-0.06f * reach, -0.05f * pull - 0.16f * reach + 0.09f * seat, 0.14f * reach - 0.06f * seat);
        }
        // Put away, the main weapon hangs across the front on its sling and the short one is at the hip.
        float away = Smooth(p.Sidearm ? (p.Away - 0.25f * body.Tip) / (1 - 0.25f * body.Tip) : p.Away);
        // The weapon rides with the chest, less so when it is held to the eye.
        var at = body.Rest + body.Sway * (1 - 0.35f * aim) + hold;
        // Not aimed, the weapon is carried by the chest and goes where it goes: leaning, twisting and bouncing with every step.
        // Bent low, the chest folds over the knees and the arms keep the weapon level instead of pointing it at the ground.
        float carried = (1 - aim) * (1 - body.Tip) * (1 - 0.85f * body.Bent);
        if (carried > 0)
        {
            var ride = Quaternion.Slerp(Quaternion.Identity, body.Ride, carried * 0.75f);
            at = Vector3.Lerp(at, body.Neck + Vector3.Transform(hold - new Vector3(0, 0.105f, 0), ride), carried);
            turn = ride * turn;
        }
        if (away > 0)
        {
            var chest = body.Neck - body.Spine * 0.105f;
            var (hung, hangs) = Hang(body);
            var rest = p.Sidearm ? body.Hip + Vector3.Transform(AtHip, body.Pelvis) : chest + Vector3.Transform(hung, body.Chest);
            var way = p.Sidearm ? body.Pelvis * InHolster : body.Chest * hangs;
            at = Vector3.Lerp(at, rest, away);
            if (p.Sidearm) at.X += 0.26f * body.Flat * MathF.Sin(away * MathF.PI);
            // Lying down, the holster points the other way from the eye. It goes round with the muzzle inward and the hand outside, so that there is only one way to go.
            var aside = Quaternion.Slerp(Quaternion.Slerp(turn, way, 0.5f), Quaternion.CreateFromYawPitchRoll(1.3f, -0.3f, 0), body.Tip);
            turn = p.Sidearm ? Quaternion.Slerp(Quaternion.Slerp(turn, aside, away), Quaternion.Slerp(aside, way, away), away) : Quaternion.Slerp(turn, way, away);
        }
        if (p.Jolt != default)
        {
            turn *= Spin(p.Jolt.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, p.Jolt.X);
            at += Vector3.Transform(new(0, 0, p.Jolt.Z), turn);
        }
        return (at with { Y = MathF.Max(at.Y, 0.14f - 0.02f * body.Crawl - 0.07f * away * body.Tip) }, turn);
    }

    /// <summary>The short weapon in its holster on the thigh, from the hips, and where its grip is.</summary>
    static readonly Vector3 AtHip = new(0.2f, -0.222f, -0.078f), Grip = new(0, -0.065f, 0.16f);
    static readonly Quaternion InHolster = Quaternion.CreateFromYawPitchRoll(0, -1.35f, 0);

    static readonly Vector3 Slung = new(-0.05f, -0.23f, -0.2f);
    static readonly Quaternion SlungTurn = Quaternion.CreateFromYawPitchRoll(0.75f, -0.95f, 0);

    /// <summary>Where the main weapon hangs while something else is in hand, from the middle of the chest and turned with it. Someone lying down has it flat on the ground under them.</summary>
    public static (Vector3 At, Quaternion Turn) Hangs(in Pose p, MovementStats m) => Hang(new Frame(p, m));

    static (Vector3 At, Quaternion Turn) Hang(in Frame body)
    {
        float down = Smooth(body.Tip * 1.6f);
        if (down <= 0) return (Slung, SlungTurn);
        var (chest, back) = (body.Neck - body.Spine * 0.105f, Quaternion.Conjugate(body.Chest));
        var under = new Vector3(body.Neck.X - 0.06f, 0.075f, body.Neck.Z - 0.05f);
        return (Vector3.Lerp(Slung, Vector3.Transform(under - chest, back), down), Quaternion.Slerp(SlungTurn, back * Quaternion.CreateFromYawPitchRoll(1.4f, 0, 1.4f), down));
    }

    // Hands in the weapon's own space, as tools/make_people.py shapes them round it: where the wrist is from the middle of the palm, and which way the fingers and the palm face.
    static readonly Vector3 WristR = new(0.0295f, 0.0088f, 0.0704f), WristL = new(-0.044f, -0.0329f, 0.0538f);
    static readonly Quaternion FistR = Facing(new(-0.05f, -0.12f, -1), new(-1, 0, 0.1f)), FistL = Facing(new(0.62f, 0.1f, -0.8f), new(0.05f, 1, 0.05f));
    static readonly Quaternion AtMagazine = Facing(new(0.2f, 0.45f, -0.85f), new(1, 0, 0.15f)) * Quaternion.Conjugate(FistL);

    /// <summary>The turn that takes X to where fingers point and Y to where the palm faces.</summary>
    static Quaternion Facing(Vector3 fingers, Vector3 palm)
    {
        var x = Vector3.Normalize(fingers);
        var y = Vector3.Normalize(palm - x * Vector3.Dot(palm, x));
        var z = Vector3.Cross(x, y);
        return Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }

    /// <summary>An arm from the shoulder to the hand: the hand is where the weapon has it, bent at the wrist, and the elbow follows.</summary>
    static (Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Palm, Quaternion Turn, Vector3 Hinge, float Free) Arm(in Pose p, in Frame body, Vector3 gun, Quaternion gunTurn, int side)
    {
        // The left shoulder comes forward to reach the handguard, and both rise a little to the weapon.
        float up = (1 - Smooth(p.Away)) * (1 - body.Tip), raise = Smooth(p.Aim) * up;
        var shoulder = body.Neck + Vector3.Transform(new((0.215f - 0.012f * raise) * side, (side > 0 ? 0.03f : 0.016f) * raise + 0.025f * p.Duck, side > 0 ? 0.01f * up - 0.03f * raise : -0.03f * up), body.Chest) + new Vector3(0, 0, side > 0 ? 0 : -0.05f * body.Tip);
        var (palm, hold, turned) = side > 0 ? (Grip, 1f, 0f) : SupportHand(p.Reload, p.Sidearm);
        // On their elbows, people hold it further back.
        if (side < 0 && !p.Sidearm) palm.Z += 0.125f * body.Tip * (1 - Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 8));
        palm = gun + Vector3.Transform(palm, gunTurn);
        float pump = side < 0 && p.Sidearm ? Smooth(p.Lowered) * (1 - Smooth(p.Aim)) * (1 - body.Tip) * (1 - Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 8)) : 0;
        if (pump > 0)
        {
            float ahead = MathF.Sin(p.Stride + 0.25f);   // with the right leg
            palm = Vector3.Lerp(palm, body.Neck + Vector3.Transform(new(-0.25f + 0.07f * MathF.Max(0, ahead), -0.4f + (ahead > 0 ? 0.09f : 0.05f) * ahead, -0.13f - 0.21f * ahead), body.Chest), pump);
            hold *= 1 - pump;
        }
        var bend = new Vector3(side * (side > 0 ? 0.6f + 0.1f * raise : 0.3f), -1, 0.2f + 0.15f * (side > 0 ? raise : 0));
        // Aimed at the ground, the right hand tips further on the grip.
        float below = MathF.Max(0, -MathF.Sin(p.Pitch)) * (side > 0 ? Smooth(p.Aim) * (1 - Smooth(p.Away)) : 0);
        // Elbows that carry the weapon stand on the ground.
        bend = Vector3.Lerp(Vector3.Lerp(bend, new(-0.2f, -0.1f, 1), pump), new(side * 0.1f, -1, 0), body.Tip);
        if (p.Away > 0 || p.Throw > 0 || p.Steps.Bowed > 0)
        {
            var was = palm;
            (palm, bend) = Busy(p, body, side, palm, bend);
            // The left hand turns on its way from under the handguard, and not as it lets go.
            hold *= 1 - Smooth((palm - was).Length() / (side < 0 && p.Sidearm ? 0.16f : 0.24f));
            // It closes on the short weapon as that leaves the hip.
            if (side > 0 && p.Sidearm) hold *= 1 - Smooth((p.Away - 0.5f) * 2);
        }
        float prop = Smooth(MathF.Sin(body.Tip * MathF.PI) * 1.2f - 0.12f) * (1 - Smooth(p.Away)) * (1 - Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 8));
        if (side < 0 && prop > 0)
        {
            // Getting down and up, the left hand takes the weight while the right one keeps the weapon off the ground.
            palm = Vector3.Lerp(palm, new(body.Neck.X - 0.24f, 0.03f, body.Neck.Z - 0.16f), prop);
            hold *= 1 - prop;
            bend = Vector3.Lerp(bend, new(-1, 0.1f, 0.5f), prop);
        }
        if (body.Crawl > 0)
        {
            // The forearms lie flat and pull in turn, each with the knee of the other side, in loose fists.
            float ahead = -side * MathF.Cos(p.Stride);
            palm = Vector3.Lerp(palm, new(body.Neck.X + (0.2f - 0.05f * ahead) * side, 0.065f + 0.03f * Smooth(side * MathF.Sin(p.Stride)), body.Neck.Z - 0.37f - 0.14f * ahead), body.Crawl);
            hold *= 1 - body.Crawl;
            bend = Vector3.Lerp(bend, new(side, -1, 0.3f), body.Crawl);
        }
        if (side < 0 && body.Grip > 0)
        {
            palm = Vector3.Lerp(palm, body.Plant, body.Grip);
            hold *= 1 - body.Grip;
            bend = Vector3.Lerp(bend, new(-1, -0.2f, 0.6f), body.Grip);
        }
        if (side > 0 && p.Away > 0 && body.Tip > 0)
            // Getting down or up, a hand that goes past the shoulder goes round the outside of it: an arm folded to nothing has its elbow anywhere. Busy does it for somebody flat on the ground.
            palm.X += 0.2f * Smooth(1 - (palm - shoulder).Length() / 0.3f) * Smooth(body.Tip * 4) * (1 - body.Flat) * (p.Throw <= 0 ? 1 : Smooth(p.Throw * 10 - 9));
        palm.Y = MathF.Max(palm.Y, 0.06f);
        var wrist = side > 0 ? WristR : WristL;
        var turn = turned > 0 ? gunTurn * Quaternion.Slerp(Quaternion.Identity, AtMagazine, turned) : gunTurn;
        // With the weapon up, or hanging with its muzzle down, the forearm comes from below, and the hand sits a little tipped up on the grip. Square to it, the wrist would have to fold further than wrists do.
        if (side > 0) turn *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.35f * below + 0.32f * MathF.Max(MathF.Max(raise, Smooth(p.Ease) * (1 - Smooth(p.Aim)) * up), body.Tip * (1 - Smooth(p.Away)) * (1 - body.Crawl)));
        // A free hand follows the forearm. One on the weapon says where the wrist has to be.
        var (elbow, end) = Limb.Reach(shoulder, palm, ArmBone, Forearm + 0.07f, bend);
        var free = elbow + (end - elbow) * (Forearm / (Forearm + 0.07f));
        (elbow, end) = Limb.Reach(shoulder, Vector3.Lerp(free, palm + Vector3.Transform(wrist, turn), hold), ArmBone, Forearm, bend);
        elbow.Y = MathF.Max(elbow.Y, 0.06f);
        // The axis an elbow bends on, toward the middle of the body. The bend says where it is even when the arm is straight.
        var hinge = Vector3.Normalize(Vector3.Cross(end - shoulder, bend)) * side;
        var heave = Heave.Of(p);
        // So it is for a hand on its way from one weapon to the other, which goes down, back and round.
        float rolls = MathF.Max(heave.Arms, Smooth(p.Away * 3));
        if (hold < 1)
        {
            var inward = Vector3.Lerp(Vector3.Transform(new(-side, 0, 0.3f), body.Chest), new(-0.5f * side, -1, 0), body.Crawl);
            var fingers = end - elbow;
            if (rolls > 0)
            {
                inward = Rolled(fingers, inward, hinge, heave.Palm(side, body.Tip), rolls);
                // The wrist is laid back behind the grenade, and snaps over after it.
                if (side > 0) (fingers, inward) = (Vector3.Transform(fingers, Snapped()), Vector3.Transform(inward, Snapped()));
                Quaternion Snapped() => Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(fingers, inward)), heave.Wrist);
            }
            turn = Quaternion.Slerp(Facing(fingers, inward) * Quaternion.Conjugate(side > 0 ? FistR : FistL), turn, hold);
        }
        return (shoulder, elbow, end, end - Vector3.Transform(wrist, turn), turn, hinge, rolls);
    }

    /// <summary>Where the right and left palms are in the world, and how the hands are turned. Only for drawing: rounds find them as part of the forearm.</summary>
    public static ((Vector3 Palm, Quaternion Turn) Right, (Vector3 Palm, Quaternion Turn) Left) Hands(in Pose p, MovementStats m)
    {
        var body = new Frame(p, m);
        var (gun, gunTurn) = Hold(p, body);
        var at = p.Position;
        (Vector3, Quaternion) Hand(in Pose pose, in Frame frame, int side)
        {
            var (_, _, _, palm, turn, _, _) = Arm(pose, frame, gun, gunTurn, side);
            return (at + Vector3.Transform(palm, frame.Facing), frame.Facing * turn);
        }
        return (Hand(p, body, 1), Hand(p, body, -1));
    }

    /// <summary>How far into a throw the arm is over the top and the fingers open, as in <see cref="Pose.Throw"/>. The grenade is on its way from 0.5, which is when it counts as thrown.</summary>
    public const float LetsGo = 0.69f;

    /// <summary>What a hand does instead of holding the weapon: going to the hip for the other one, or throwing.</summary>
    static (Vector3 Hand, Vector3 Bend) Busy(in Pose p, in Frame body, int side, Vector3 hand, Vector3 bend)
    {
        float ready = Math.Clamp(p.Throw * 2, 0, 1), after = Math.Clamp(p.Throw * 2 - 1, 0, 1);
        var neck = body.Neck;
        Vector3 From(float x, float y, float z) => neck + new Vector3(x, y, z);
        var chest = body.Chest;
        Vector3 On(Vector3 v) => neck + Vector3.Transform(v, chest);
        var toss = Heave.Of(p);
        float tip = body.Tip, standing = 1 - Smooth(tip * 2);
        if (side < 0)
        {
            // The left hand pulls the pin, then steadies whatever hangs in front. Between weapons it waits at the chest.
            // By the time one weapon is changed for the other, it is there whichever that is.
            hand = Vector3.Lerp(hand, From(-0.1f, -0.3f, -0.27f), p.Sidearm ? Smooth(p.Away * 1.5f) : Smooth((p.Away - 0.4f) / 0.6f));
            float pin = Smooth(ready / 0.25f) * (1 - Smooth((ready - 0.45f) / 0.3f));
            hand = Vector3.Lerp(hand, From(-0.03f, -0.23f, -0.29f), pin);
            if (standing < 1 && (p.Throw > 0 || p.Steps.Bowed > 0))
                // Lying down it is put flat on the ground, and stays there while the body goes up and over it.
                hand = Vector3.Lerp(hand, new(body.Propped.X - 0.2f, 0.06f, body.Propped.Z - 0.33f), body.Flat * Smooth((p.Away - 0.4f) / 0.6f) * (p.Throw > 0 ? Smooth((ready - 0.45f) / 0.35f) : 1));
            if (standing > 0 && toss.Free > 0)
            {
                // It points at the target while the other winds up, and is pulled in hard to bring the shoulders round.
                float aims = Smooth((toss.At - 0.5f) / 0.4f) * standing * toss.Points, pulls = Smooth((toss.At - 1) / 0.6f);
                var to = Vector3.Lerp(From(-0.13f, 0.05f, -0.56f), On(new(-0.33f, -0.52f, 0)), pulls) + Vector3.Transform(new(-0.08f, -0.1f, 0), chest) * MathF.Sin(pulls * MathF.PI);
                hand = Vector3.Lerp(hand, to, aims * toss.Trail);
                bend = Vector3.Lerp(bend, Vector3.Transform(new(-0.6f, -0.1f, 1), body.Chest), aims * toss.Trail * pulls);
            }
            return (hand, bend);
        }
        // For a throw, the weapon only hangs on its sling, and the hand goes from it and back to it.
        // Lying down, it goes round the outside, rather than back through the shoulder.
        float goes = Smooth((p.Away - 0.45f) * 2);
        // The elbow is out of the way before the hand goes, and over it on the way past.
        bend = Vector3.Lerp(bend, Vector3.Lerp(new(1, 0.1f, -0.1f), new(1, 0.6f, 0.3f), p.Sidearm ? Smooth((p.Away - 0.3f) / 0.25f) * (1 - Smooth((p.Away - 0.65f) / 0.35f)) * body.Flat : 0), p.Throw > 0 ? 0 : Smooth(body.Tip * 2) * Smooth(p.Away * 3.3f));
        if (!p.Sidearm && p.Throw <= 0) hand = Vector3.Lerp(hand, body.Hip + Vector3.Transform(AtHip + Vector3.Transform(Grip, InHolster), body.Pelvis), goes) + new Vector3(0.26f * body.Flat * MathF.Sin(goes * MathF.PI), 0, 0);
        if (p.Throw <= 0)
        {
            if (p.Steps.Thrown > 0)
            {
                var (hung, hangs) = Hang(body);
                var left = neck - body.Spine * 0.105f + Vector3.Transform(hung + Vector3.Transform(Grip, hangs), body.Chest);
                hand = Vector3.Lerp(hand, left, Smooth(p.Steps.Thrown));
            }
            return Swung(hand, bend);
        }
        (hand, bend) = Lying(hand, bend);
        return Swung(hand, bend);

        (Vector3, Vector3) Swung(Vector3 hand, Vector3 bend)
        {
            // The arm hangs on the chest and goes where that takes it. By itself it only swings down and back, up behind the head, and over.
            float much = standing * toss.Trail * Smooth((toss.At - 0.04f) / 0.26f);
            if (much <= 0) return (hand, bend);
            var at = Vector3.Lerp(hand, On(toss.Hand), much);
            if (toss.Points < 1)
            {
                // Getting up or down in the middle of a toss, or changing one's mind about it, it goes round the shoulder from one way of throwing to the other, and not through it: an arm folded to nothing has its elbow anywhere.
                var (shoulder, right) = (On(new(0.215f, 0, 0)), Vector3.Transform(Vector3.UnitX, chest));
                float clear = MathF.Max((1 - toss.Points) * Smooth(MathF.Min(standing, 1 - standing) * 6), Smooth(4 * toss.Points * (1 - toss.Points)));
                var away = at - shoulder + right * (0.1f * clear);
                at = shoulder + away * MathF.Max(1, float.Lerp(1, 0.36f / MathF.Max(away.Length(), 0.05f), clear));
            }
            return (at, Vector3.Lerp(bend, Vector3.Transform(toss.Elbow, chest), much * Smooth((toss.At - 0.25f) / 0.3f)));
        }

        // Lying down: to the pin, back beside the head, over the top, and down across the body.
        (Vector3, Vector3) Lying(Vector3 hand, Vector3 bend)
        {
            if (standing >= 1) return (hand, bend);
            // Back it goes round the outside, not through the shoulder, where the elbow would not know which way to go.
            float wind = Smooth((ready - 0.4f) / 0.55f);
            var path = Vector3.Lerp(From(0.04f, -0.22f, -0.28f), From(0.42f, 0.34f, 0.27f), wind) + new Vector3(0.24f, -0.08f, 0.02f) * MathF.Sin(wind * MathF.PI);
            path = Vector3.Lerp(path, From(0.22f, 0.4f, -0.38f), Smooth(after / 0.35f));
            path = Vector3.Lerp(path, From(-0.06f, -0.24f, -0.47f), Smooth((after - 0.36f) / 0.45f)) + new Vector3(0.05f, 0.04f, -0.14f) * MathF.Sin(Smooth((after - 0.25f) / 0.6f) * MathF.PI);
            float busy = Smooth(ready / 0.3f) * (1 - Smooth((after - 0.7f) / 0.3f));
            return (Vector3.Lerp(hand, path, busy), Vector3.Lerp(bend, new(0.9f, -0.6f, 0.25f), busy * Smooth((ready - 0.25f) / 0.3f) * (1 - Smooth((after - 0.3f) / 0.4f))));
        }
    }

    /// <summary>
    /// A throw by somebody on their feet, after recordings of people throwing: the right foot goes back and the body winds up over it, the left foot strides out,
    /// and then everything comes round one thing after another, from the ground up: hips, chest, elbow and hand. The right foot follows through, and both step back to where they were.
    /// </summary>
    readonly struct Heave
    {
        /// <summary>0 to 1 winding up, where it can be held, and to 2 throwing.</summary>
        public readonly float At;
        /// <summary>1 while the body belongs to the throw, and back to 0 as it recovers. The arm is done sooner.</summary>
        public readonly float Free, Trail;
        /// <summary>How far the arms are rolled by how their elbows bend, and not by what they hold.</summary>
        public readonly float Arms;
        /// <summary>How much of it is a toss from below instead: the knees give, the arm swings back past the hip and through, and the right foot stays where it is.</summary>
        readonly float _toss;
        /// <summary>How far the shoulders and the hips are turned to the left.</summary>
        public readonly float Shoulders, Pelvis;
        public readonly Vector3 Chest, Hips, Right, Left;
        public readonly float Fold, Tilt, Toes, RightTurn, LeftTurn;

        public static Heave Of(in Pose p) => p.Throw > 0 || p.Steps.Bowed > 0 ? new(p) : default;

        Heave(in Pose p)
        {
            static float Part(float at, float from, float to) => Smooth((at - from) / (to - from));
            // Somebody who reaches for the next one straight away is still getting up from the last.
            bool again = p.Throw is > 0 and <= 0.5f;
            float bow = again ? 1 : p.Throw > 0 ? Steps.Bow(p) : p.Steps.Bowed, back = 1 - bow;
            At = p.Throw > 0 ? p.Throw * 2 : 2;
            float at = At, left = again ? 1 : Smooth(bow), toss = _toss = Smooth(p.Toss);
            float Or(float thrown, float tossed) => float.Lerp(thrown, tossed, toss);
            Vector3 Both(Vector3 thrown, Vector3 tossed) => Vector3.Lerp(thrown, tossed, toss);
            // Where each part ends up: on its way back from there, and wound up.
            float hipsOn = Or(0.95f, 0.3f), chestOn = Or(1.05f, 0.3f), foldOn = Or(-0.4f, -0.08f);
            Vector3 hipsTo = Both(new(-0.05f, 0, -0.15f), new(-0.02f, 0, -0.06f)), chestTo = Both(new(-0.09f, -0.06f, -0.16f), new(-0.03f, -0.07f, -0.1f)), foldTo = Both(new(-0.02f, -0.1f, -0.14f), default);
            Vector3 rearTo = Both(new(0.03f, 0, 0.2f), default), throughTo = Both(new(0.02f, 0, -0.3f), default), strideTo = Both(new(-0.05f, 0, -0.21f), new(-0.02f, 0, -0.14f));
            float lifts = 1 - toss, turns = Or(0.75f, 0.1f);
            Arms = again ? Part(at, 0.1f, 0.5f) : 1 - Part(back, 0.3f, 0.95f);
            (Free, Trail) = (again ? Part(at, 0, 0.2f) : left, again ? 1 : 1 - Part(back, 0.22f, 0.55f));
            float coil = Part(at, 0.12f, 0.85f), hips = Part(at, 0.94f, 1.36f), weight = Part(at, 0.94f, 1.5f), chest = Part(at, 1.06f, 1.56f), fold = Part(at, 1.24f, 1.85f);
            Pelvis = Or(-0.38f, -0.15f) * coil * (1 - hips) + hipsOn * hips * left;
            Shoulders = Or(-1.25f, -0.45f) * coil * (1 - chest) + chestOn * chest * left;
            Hips = Both(new(0.04f, 0, 0.07f), new(0.02f, 0, 0.07f)) * (coil * (1 - weight)) + hipsTo * (weight * left);
            Chest = Both(new(0.06f, -0.095f, 0.17f), new(0.03f, -0.11f, -0.02f)) * (coil * (1 - weight)) + chestTo * (weight * left) + foldTo * (fold * left);
            // For a moment the hips are ahead and the chest is still laid back, like a bow.
            Fold = Or(0.1f, -0.1f) * coil * (1 - chest) + 0.14f * hips * (1 - chest) * lifts + foldOn * fold * left;
            Tilt = -0.1f * coil * (1 - chest) + Or(0.24f, 0.04f) * chest * (1 - 0.6f * fold) * left;
            // Feet: back, out, through, and back to where they were.
            float rear = Part(at, 0.06f, 0.42f), stride = Part(at, 0.46f, 0.92f), through = Part(at, 1.3f, 1.95f), home = Part(back, 0.26f, 0.68f), last = Part(back, 0.58f, 1);
            static float Lift(float t) => 4 * t * (1 - t);
            Right = rearTo * (rear * (1 - through)) + throughTo * (through * (1 - home)) + new Vector3(0, (0.05f * Lift(rear) + 0.11f * Lift(through) + 0.06f * Lift(home)) * lifts, 0);
            Left = strideTo * (stride * (1 - last)) + new Vector3(0, Or(0.1f, 0.06f) * Lift(stride) + 0.06f * Lift(last), 0);
            RightTurn = -0.25f * rear * (1 - hips) * lifts + turns * hips * (1 - home);
            LeftTurn = 0.2f * stride * (1 - last);
            Toes = Part(at, 0.98f, 1.3f) * (1 - Part(at, 1.55f, 1.95f)) * Or(1, 0.5f);
            if (!again || p.Steps.Bowed <= 0) return;
            // What is left of the last one.
            float still = Smooth(p.Steps.Bowed), up = 1 - p.Steps.Bowed;
            (home, last) = (Part(up, 0.26f, 0.68f), Part(up, 0.58f, 1));
            Pelvis += hipsOn * still;
            Shoulders += chestOn * still;
            Hips += hipsTo * still;
            Chest += (chestTo + foldTo) * still;
            Fold += foldOn * still;
            Tilt += Or(0.24f, 0.04f) * 0.4f * still;
            Right += throughTo * (1 - home) + new Vector3(0, 0.06f * Lift(home) * lifts, 0);
            Left += strideTo * (1 - last) + new Vector3(0, 0.06f * Lift(last), 0);
            RightTurn += turns * (1 - home);
            LeftTurn += 0.2f * (1 - last);
            Free = MathF.Max(Free, still);
        }

        // Where the hand and the elbow go, from the neck and turned with the chest: to the pin, down past the hip, up behind, laid back, over the top, and down across the body.
        static readonly (float At, Vector3 Hand, Vector3 Elbow)[] Keys =
        [
            (0.3f, new(0.05f, -0.24f, -0.28f), new(0.7f, -0.7f, 0.2f)), (0.5f, new(0.3f, -0.43f, -0.1f), new(0.7f, -0.3f, 0.7f)), (0.7f, new(0.49f, -0.29f, 0.17f), new(1, -0.2f, 0.25f)),
            (0.85f, new(0.51f, -0.02f, 0.28f), new(1, -0.25f, 0.1f)), (1, new(0.45f, 0.22f, 0.14f), new(1, -0.3f, 0)), (1.2f, new(0.43f, 0.18f, 0.17f), new(1, -0.1f, -0.3f)),
            (1.4f, new(0.3f, 0.48f, -0.24f), new(0.9f, -0.1f, -0.3f)), (1.6f, new(0.14f, 0.08f, -0.52f), new(0.9f, 0, -0.1f)), (1.8f, new(-0.02f, -0.25f, -0.42f), new(0.9f, 0, -0.3f)), (2, new(-0.03f, -0.36f, -0.3f), new(0.9f, -0.1f, -0.3f)),
        ];

        // Tossed from below: down past the hip, back, and through underneath until the arm points ahead.
        static readonly (float At, Vector3 Hand, Vector3 Elbow)[] Under =
        [
            (0.3f, new(0.05f, -0.24f, -0.28f), new(0.7f, -0.7f, 0.2f)), (0.5f, new(0.26f, -0.45f, -0.16f), new(0.5f, -0.1f, 0.9f)), (0.7f, new(0.31f, -0.5f, 0.06f), new(0.4f, 0, 1)),
            (0.85f, new(0.31f, -0.5f, 0.24f), new(0.4f, 0.1f, 1)), (1, new(0.3f, -0.45f, 0.33f), new(0.4f, 0.2f, 1)), (1.2f, new(0.28f, -0.53f, 0.02f), new(0.4f, 0, 1)),
            (1.4f, new(0.2f, -0.2f, -0.48f), new(0.6f, -0.9f, 0.3f)), (1.6f, new(0.15f, 0.06f, -0.5f), new(0.6f, -1, 0)), (1.8f, new(0.12f, -0.02f, -0.44f), new(0.6f, -1, 0)), (2, new(0.08f, -0.16f, -0.36f), new(0.7f, -0.9f, 0.1f)),
        ];

        public Vector3 Hand => Vector3.Lerp(Along(Keys, At, false), Along(Under, At, false), _toss);
        public Vector3 Elbow => Vector3.Lerp(Along(Keys, At, true), Along(Under, At, true), _toss);
        /// <summary>How much the left arm points the way: not for a toss.</summary>
        public float Points => 1 - _toss;

        /// <summary>How far a palm is turned from facing inward, thumb up: for the right hand, above 0 is toward the face and below 0 away from it.</summary>
        public float Palm(int side, float tip)
        {
            // Lying down there is only the one way to throw.
            float toss = _toss * (1 - Smooth(tip * 2));
            if (At <= 0) return 0;
            static float Part(float at, float from, float to) => Smooth((at - from) / (to - from));
            return side < 0 ? 0.7f * Part(At, 0.5f, 0.9f) * (1 - Part(At, 1, 1.4f)) * (1 - toss) : float.Lerp(-0.9f * Part(At, 1.25f, 1.6f), 1.2f * Part(At, 1, 1.35f) * (1 - 0.5f * Part(At, 1.6f, 2)), toss);
        }

        /// <summary>How far the right wrist is folded toward the palm.</summary>
        public float Wrist => float.Lerp(-0.45f * Smooth((At - 0.6f) / 0.35f) * (1 - Smooth((At - 1.28f) / 0.2f)) + 0.45f * Smooth((At - 1.3f) / 0.25f) * (1 - Smooth((At - 1.7f) / 0.3f)), 0.15f * Smooth((At - 1.1f) / 0.3f) * (1 - Smooth((At - 1.7f) / 0.3f)), _toss);

        static Vector3 Along((float At, Vector3 Hand, Vector3 Elbow)[] Keys, float at, bool elbow)
        {
            Vector3 Key(int i) => elbow ? Keys[i].Elbow : Keys[i].Hand;
            int k = 0;
            while (k < Keys.Length - 2 && at > Keys[k + 1].At) k++;
            float wide = Keys[k + 1].At - Keys[k].At, t = Math.Clamp((at - Keys[k].At) / wide, 0, 1), t2 = t * t, t3 = t2 * t;
            var leave = k == 0 ? default : (Key(k + 1) - Key(k - 1)) / (Keys[k + 1].At - Keys[k - 1].At);
            var arrive = k + 2 >= Keys.Length ? default : (Key(k + 2) - Key(k)) / (Keys[k + 2].At - Keys[k].At);
            return (2 * t3 - 3 * t2 + 1) * Key(k) + (t3 - 2 * t2 + t) * wide * leave + (3 * t2 - 2 * t3) * Key(k + 1) + (t3 - t2) * wide * arrive;
        }
    }

    /// <summary>The parts of a reload that the rest of the body joins in with: tugging the old magazine out, reaching for a new one, and pushing it home.</summary>
    static (float Pull, float Reach, float Seat) Work(float reload)
    {
        float Part(float from, float to) => Smooth((reload - from) / (to - from));
        return (Part(0.12f, 0.18f) * (1 - Part(0.18f, 0.28f)), Part(0.18f, 0.34f) * (1 - Part(0.4f, 0.55f)), Part(0.55f, 0.61f) * (1 - Part(0.62f, 0.74f)));
    }

    /// <summary>Where the left hand has hold of a magazine that is in the weapon, in the weapon's own space.</summary>
    public static (Vector3 At, Quaternion Turn) AtWell(bool sidearm) => (Well(sidearm), AtMagazine);

    static Vector3 Well(bool sidearm) => sidearm ? new(-0.01f, -0.18f, 0.16f) : new(0, -0.17f, 0.03f);

    /// <summary>The left palm on the weapon: under the handguard, or fetching a magazine during a reload. Also how firmly it holds, and how far it is turned to take a magazine.</summary>
    static (Vector3 Palm, float Hold, float Turned) SupportHand(float reload, bool sidearm)
    {
        // A sidearm is held in both hands, and its magazine goes in the grip.
        Vector3 guard = sidearm ? new(-0.022f, -0.08f, 0.142f) : new(-0.006f, -0.04f, -0.13f), well = Well(sidearm), pouch = new(-0.1f, -0.38f, 0.22f);
        if (reload <= 0) return (guard, 1, 0);
        float Part(float from, float to) => Smooth((reload - from) / (to - from));
        var hand = Vector3.Lerp(guard, well, Part(0.04f, 0.14f));
        // Straight down out of the weapon, and straight up into it again.
        var below = well - new Vector3(0, 0.09f, 0);
        hand = Vector3.Lerp(hand, below, Part(0.14f, 0.21f));
        hand = Vector3.Lerp(hand, pouch, Part(0.19f, 0.36f));
        hand = Vector3.Lerp(hand, below, Part(0.42f, 0.56f));
        hand = Vector3.Lerp(hand, well, Part(0.54f, 0.6f));
        return (Vector3.Lerp(hand, guard, Part(0.7f, 0.9f)), 1 - Part(0.2f, 0.32f) * (1 - Part(0.44f, 0.56f)), Part(0.03f, 0.13f) * (1 - Part(0.7f, 0.86f)));
    }

    /// <summary>
    /// The body's own space: feet at the origin, facing -Z. The head stays by the camera and the rest hangs from it, moved by the clips in <see cref="Moves"/>.
    /// It all follows from the pose, with nothing remembered, so the server, the bots and every screen agree.
    /// </summary>
    readonly struct Frame
    {
        /// <summary>From standing or crouching to lying down.</summary>
        public readonly float Tip;
        readonly Vector3 _stepRight, _stepLeft;
        readonly float _turnRight, _turnLeft;
        /// <summary>How hard the body drives off its back foot in a throw.</summary>
        public readonly float Driven;
        /// <summary>The last of the way down: 1 only when nearly flat.</summary>
        public float Flat => Smooth((Tip - 0.6f) / 0.4f);
        /// <summary>How much of a crawl it is, with the weapon across the arms.</summary>
        public readonly float Crawl;
        /// <summary>How far down from standing to crouching.</summary>
        public float Bent => _bent;
        public readonly Vector3 Head, Neck, Hip, Spine;
        /// <summary>From the hips to the neck: a rounded back is shorter than a straight one.</summary>
        public readonly float Long;
        /// <summary>Where the chest is when nothing moves it, and how far the clip has moved it from there.</summary>
        public readonly Vector3 Rest, Sway;
        /// <summary>How far the recorded shoulders have turned and dipped.</summary>
        public readonly float Turned, Dipped;
        public readonly Quaternion Gaze, Chest, Pelvis, Facing;
        /// <summary>How the chest is turned from standing still: what it does to whatever it carries.</summary>
        public readonly Quaternion Ride;
        readonly Vector3 _feet, _going;
        /// <summary>Going over a wall: how much of the body is given to it, and how much of the left hand's weight is on top of the wall.</summary>
        public readonly float Over, Grip;
        /// <summary>Where that hand goes.</summary>
        public readonly Vector3 Plant;
        /// <summary>Lying down to throw: where the neck is before the body comes up, and how far it has rolled onto its left side and then been shoved forward again.</summary>
        public readonly Vector3 Propped;
        public readonly float Rolls, Shoves;
        readonly Vector3 _wall, _way, _side;
        readonly float _before, _after, _phase;
        /// <summary>Where the hips are but for being hit, which moves no feet.</summary>
        readonly Vector3 _stands;
        readonly Stand _stand;
        /// <summary>The lowest ground there is for any part of the body.</summary>
        public readonly float Floor;
        readonly float _speed, _bent, _still, _braced, _arched, _leaned;

        public Frame(in Pose p, MovementStats m)
        {
            Facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, p.Yaw);
            _feet = p.Position;
            Tip = Math.Clamp((m.CrouchHeight - p.Height) / (m.CrouchHeight - m.ProneHeight), 0, 1);
            float bent = Math.Clamp((m.StandHeight - p.Height) / (m.StandHeight - m.CrouchHeight), 0, 1), up = 1 - Smooth(Tip);

            _bent = bent;
            _going = Vector3.Transform(Pace(p), Quaternion.Conjugate(Facing));
            // In the air too: whoever lands running was running all along, and the back must not snap to it on touching down.
            _speed = _going.Length();
            if (_speed > 0.01f) _going /= _speed;
            // Over a wall, the body is given to that instead, and only leans into a run again once the legs are clear of it.
            if (p.Vault > 0) _speed *= 1 - Smooth(p.Vault / 0.14f) * (1 - Smooth((p.Vault - 0.94f) / 0.06f));
            float move = Smooth(_speed / 0.9f);
            _still = (1 - move) * up;

            _stand = Moved(p, m, Vector3.Transform(Pace(p), Quaternion.Conjugate(Facing)));

            // A clip leans for swinging arms; hands on a weapon hold the chest steadier and more upright.
            float low = Smooth(p.Lowered), run = Smooth((_speed - 2.2f) / 2) * (1 - Smooth(p.Aim)), steady = 0.65f + 0.35f * MathF.Max(run, low);
            float blade = p.Sidearm ? -0.08f : -(0.38f + 0.06f * Smooth(p.Aim) - 0.28f * low);
            // Changing weapons, the chest is on its way from one stance to the other.
            blade = float.Lerp(blade, -0.23f, Smooth(p.Away));
            // A throw winds the chest up to the right, then brings it round and over.
            // After a throw, people come back up as the weapon does, not before it.
            float cast = p.Throw <= 0 && p.Steps.Bowed > 0 ? 1 : p.Throw, wound = Smooth((cast * 2 - 0.4f) / 0.55f), thrown = Smooth((cast * 2 - 1) / 0.45f), done = 1 - Smooth(p.Throw > 0 ? Steps.Bow(p) : p.Steps.Bowed);
            // Somebody who goes down to lie there has no time for it.
            done = float.Lerp(done, Smooth((cast * 2 - 1.6f) / 0.4f), Smooth(Tip * 4));
            blade += (0.32f - 0.6f * wound + 0.95f * thrown) * Smooth(cast * 6) * (1 - done) * Smooth(Tip * 2);
            var toss = Heave.Of(p);
            float whole = 1 - Smooth(Tip * 2);
            blade += toss.Shoulders * whole;
            var spine = _stand.Spine;
            // Ready to fight, people settle a little lower and lean into the weapon. Sprinting they do not.
            float ready = (0.35f + 0.65f * Smooth(p.Aim)) * (1 - low) * (1 - bent) * up, high = p.Height - 0.038f * ready;
            // Moving with the weapon up, and backing away or sidestepping in a hurry, people sink onto bent knees and lean over them.
            float glide = MathF.Max(Smooth(p.Aim) * move, Smooth((_speed - 1.8f) / 1.5f) * Smooth((_going.Z + 0.75f) / 0.5f) * (1 - 0.8f * Smooth((_going.Z - 0.5f) / 0.4f))) * (1 - low) * (1 - bent) * up;
            high -= 0.03f * glide;
            // On stairs, the body keeps low enough for the lower leg to reach its step.
            Floor = MathF.Min(0, MathF.Min(p.Treads.X, p.Treads.Y)) * up;
            high += MathF.Max(-0.12f, (0.4f + 0.45f * _still) * Floor) * (1 - bent);
            // At a run the knees never straighten: the whole body comes down a little, or the legs could not reach the ground ahead of it and behind it.
            high -= (0.035f * Smooth((_speed - 2) / 2) + 0.035f * Smooth((_speed - 4.7f) / 1.1f)) * (1 - bent) * up;
            // Only a little: the head stays with the view, so whatever the back leans, the hips go backward, and recorded soldiers keep theirs over their feet.
            _braced = 0.04f * ready + 0.03f * glide;
            var push = Vector3.Transform(new Vector3(p.Steps.Push.X, 0, p.Steps.Push.Y), Quaternion.Conjugate(Facing)) * up * (1 - 0.6f * Smooth(p.Aim));
            // Nobody with a weapon up bends over it the way someone does who throws themselves into a run.
            float most = float.Lerp(0.55f, 0.2f, Smooth(p.Aim)), bow = most * MathF.Tanh(MathF.Atan2(-spine.Z, spine.Y) / most) * (0.35f + 0.65f * move);
            float ahead = _braced - push.Z + float.Lerp(bow * (0.92f - 0.45f * Smooth(p.Aim)) + 0.04f * Smooth(p.Aim), float.Lerp(0.3f, 0.82f + 0.05f * Smooth(-_going.Z) + 0.15f * bow, move), bent) + (-0.1f * wound + 0.32f * thrown) * (1 - done) * (1 - up), over = 0.16f * MathF.Tanh(spine.X * 0.7f / 0.16f) * (0.35f + 0.65f * move) + push.X;
            // Leaning round a corner slides the head and chest sideways, matching the camera. The hips go part of the way over the feet, the back bends the rest and the neck a little more.
            float lean = p.Lean * m.LeanOffsetM * (1 - Tip), roll = MathF.Atan2(lean * 0.37f, Back);
            _leaned = lean * 0.28f;
            // Flat out, the whole body tips into it.
            ahead += 0.15f * Smooth((_speed - 4.7f) / 1.1f) * Smooth((-_going.Z - 0.5f) / 0.4f) * (1 - bent) * up;
            // Backing away in a hurry, people bend over their knees, or the knees would lead and the chest trail behind them.
            ahead += 0.24f * Smooth((_speed - 1) / 1.5f) * Smooth((_going.Z - 0.2f) / 0.6f) * (1 - bent) * up;
            // Aiming up arches the back and brings the hips forward, and aiming down rounds it: the shoulder goes with the weapon.
            float arch = p.Pitch * (p.Pitch > 0 ? 0.24f : 0.14f) * (0.3f + 0.7f * Smooth(p.Aim)) * up, lower = arch * (1 - 0.6f * bent);
            ahead -= lower;
            _arched = Back * MathF.Sin(lower);
            if (p.Vault > 0)
            {
                // Over a wall, the body folds over the hand on top of it and rolls onto that arm, and the legs swing over beside it.
                _phase = p.Vault * 2 - 1;
                Over = Smooth(p.Vault / 0.14f) * (1 - Smooth((p.Vault - 0.8f) / 0.2f));
                Grip = Over * Smooth((_phase + 0.8f) / 0.3f) * (1 - Smooth((_phase - 0.25f) / 0.3f));
                var back = Quaternion.Conjugate(Facing);
                var way = p.Velocity with { Y = 0 };
                _wall = Vector3.Transform(p.VaultAt - p.Position, back);
                _way = way.LengthSquared() > 0.01f ? Vector3.Transform(Vector3.Normalize(way), back) : -Vector3.UnitZ;
                _side = new(-_way.Z, 0, _way.X);
                (_before, _after) = (_wall.Y - p.VaultRise, _wall.Y - p.VaultDrop);
                Plant = _wall - _side * 0.2f + new Vector3(0, 0.03f, 0);
                // Coming down, the feet reach for the ground and the body sits back over them.
                ahead += 0.3f * Over - 0.4f * Over * Smooth((_phase + 0.1f) / 0.45f) * Smooth(p.VaultDrop / 0.5f);
                roll -= 0.22f * Grip;
            }
            // With nothing going on, people stand on one leg more than on the other, and change over every few seconds.
            float idle = _still * (1 - bent) * Smooth(p.Ease) * (1 - Smooth(p.Aim)), rests = idle * MathF.Tanh(3.5f * (MathF.Sin(p.Breath * 0.27f) + 0.45f * MathF.Sin(p.Breath * 0.113f + 1)));
            // The head follows how the hips rise, sink and sway, so far as the view from it allows.
            var sway = new Vector3(MathF.Sin(p.Breath * 0.37f) * 0.006f + MathF.Tanh(1.8f * MathF.Sin(p.Breath * 0.083f + 0.7f)) * 0.022f, MathF.Sin(p.Breath) * 0.007f, 0) * _still;
            var bob = new Vector3(_stand.Hips.X * 0.7f, float.Lerp(_stand.Hips.Y, Math.Clamp(_stand.Hips.Y + Moves.Lowness, -0.05f, 0.05f) * move, bent), _stand.Hips.Z * 0.5f) * up + sway;
            // Nobody on watch stares straight ahead: the head goes from one thing to the next and rests there, and the shoulders follow a little. With the weapon up, eyes stay on the sights.
            float watch = (0.38f * MathF.Tanh(2.2f * MathF.Sin(p.Breath * 0.19f)) + 0.16f * MathF.Sin(p.Breath * 0.071f + 2) + 0.05f * MathF.Sin(p.Breath * 0.53f)) * _still * (1 - Smooth(p.Aim)) * (p.Breath == 0 ? 0 : 1);

            watch += _still * Smooth(p.Ease) * (1 - Smooth(p.Aim)) * (0.26f * MathF.Tanh(3 * MathF.Sin(p.Breath * 0.41f + 2)) - 0.12f * MathF.Sin(p.Breath * 0.071f + 2));
            // Crawling rolls the shoulders from one elbow to the other.
            // A shot brings the weapon up at once, and it stays up until things have been quiet for a while.
            Crawl = Smooth(p.Ease) * Smooth((Tip - 0.6f) / 0.4f) * Smooth(_speed / (0.7f * m.ProneSpeed)) * (1 - Smooth(p.Aim)) * (1 - Smooth(p.Away)) * (1 - Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 8)) * (p.Sidearm ? 0 : 1);
            float crawl = MathF.Sin(p.Stride) * Smooth(Tip) * MathF.Min(1, _speed / m.ProneSpeed);
            // Shoulders counter the hips; what is left of that shows even with a weapon up.
            var chest = Vector3.Transform(-Vector3.UnitZ, _stand.Chest);
            float hips = MathF.IEEERemainder(p.Steps.Yaw, MathF.Tau), swing = MathF.Atan2(-chest.X, -chest.Z), dip = Vector3.Transform(Vector3.UnitX, _stand.Chest).Y;
            // Both hands on a weapon, shoulders cannot swing the way free arms throw them about.
            swing = 0.36f * MathF.Tanh(swing / 0.36f);
            (Turned, Dipped) = (swing * up, dip * up);
            // A neck only turns so far: the chest stays within reach of where the head looks, except to throw.
            float reach = 0.62f + 0.6f * Smooth(cast * 6) * (1 - done) + 1.6f * toss.Free * whole, turned = blade * up - 0.42f * Smooth(Tip) * (1 - Crawl) * float.Lerp(p.Sidearm ? 0 : 1, 0.5f, Smooth(p.Away)) + (swing * steady + (p.Steps.Any ? hips + 0.4f : 0) * 0.3f + (MathF.Sin(p.Breath * 0.37f + 1) * 0.02f + watch * 0.22f) * _still) * up + crawl * (0.2f + 0.14f * Crawl) - 0.12f * MathF.Cos(p.Stride) * Crawl;
            var upright = Spin(reach * MathF.Tanh(turned / reach)) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.1f * MathF.Tanh(dip * steady * up / 0.1f));
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -roll - over) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -float.Lerp(ahead, 70 * MathF.PI / 180, Smooth(Tip)));
            Chest = tilt * upright;
            Ride = Chest * Quaternion.Conjugate(Spin(blade * up));
            Spine = Vector3.Transform(Vector3.UnitY, tilt);
            // The upper back bends as far again as the lower, and further on one knee, where the hips stay put.
            Chest = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2 * arch - lower) * Chest;
            // Bent over to walk crouched, the hips tip along with the back, or the belly would fold in two.
            Pelvis = Quaternion.Slerp(Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, tilt, 0.5f * bent * move * up) * _stand.Pelvis), tilt, Smooth(Tip));

            // The side whose knee comes up rolls off the ground.
            if (Crawl > 0) Pelvis = Quaternion.Normalize(Pelvis * Spin(0.3f * MathF.Cos(p.Stride) * Crawl));

            // Creeping along, people round their backs and pull their heads in between their shoulders, which leaves the legs more room: knees stay clear of the ground.
            float creep = bent * move * up, sunk = NeckDown - 0.035f * creep;
            Long = Back - 0.045f * creep;
            float drop = Smooth(Tip);
            Head = new Vector3(lean * 0.87f, high - HeadDown + 0.02f * drop, -0.02f - 0.03f * creep - 0.05f * MathF.Sin(ahead) * up) + bob;
            // Lying down, the neck is behind the head rather than under it.
            var neck = new Vector3(lean * 0.65f, high - sunk, 0.02f + 0.08f * MathF.Sin(ahead) * up);
            Rest = Vector3.Lerp(neck - new Vector3(0, 0.105f, 0), new(0, p.Height - 0.25f, 0.34f), drop);
            Neck = Vector3.Lerp(neck + bob, new(0, p.Height - 0.23f + 0.03f * Crawl, 0.14f), drop);
            Sway = bob + new Vector3(crawl * 0.035f, MathF.Abs(crawl) * 0.02f, MathF.Cos(p.Stride * 2) * 0.03f * Smooth(Tip) * MathF.Min(1, _speed / m.ProneSpeed));
            Neck += new Vector3(crawl * 0.03f, 0, 0);
            Hip = Neck - Spine * Long;
            if (Hip.Y < 0.12f) Hip = Hip with { Y = 0.12f };
            // Feet stay where they are under a body that sways.
            _stands = Hip - sway with { Y = 0 };
            if (whole > 0 && toss.Free > 0)
            {
                // The weight goes back over the right foot and then drives forward over the left one, and the back folds down after the arm.
                float much = whole * up * (1 - 0.45f * bent) * (1 - 0.35f * move), steps = whole * _still * (1 - bent) * (p.Grounded ? 1 : 0);
                Driven = toss.Toes * steps;
                (_stepRight, _stepLeft, _turnRight, _turnLeft) = (toss.Right * steps, toss.Left * steps, toss.RightTurn * steps, toss.LeftTurn * steps);
                var was = Spine;
                var chest0 = toss.Chest * much;
                (Neck, Head, Rest) = (Neck + chest0, Head + chest0 * 0.92f, Rest + chest0);
                Hip += toss.Hips * much;
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Between(was, Spine) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, toss.Fold * much) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, toss.Tilt * much) * Chest);
                Pelvis = Quaternion.Normalize(Spin(toss.Pelvis * whole * up * (1 - 0.5f * bent) * (1 - 0.5f * move)) * Pelvis);
            }
            Propped = Neck;
            if (drop > 0 && (p.Throw > 0 || p.Steps.Bowed > 0 || p.Reload > 0))
            {
                // Lying down, people come up off their chest and roll onto one arm to throw with the other or to reach their pouches. The upper knee comes up beside them,
                // and the throw is driven from that leg: hips, then shoulders, until the body lands on its chest again with the arm out ahead, and takes a moment to settle.
                float at = cast * 2, eases = Smooth(p.Throw > 0 ? Steps.Bow(p) : p.Steps.Bowed);
                float load = Smooth((at - 0.2f) / 0.75f) * (1 - Smooth((at - 1.02f) / 0.5f)) * drop, drive = Smooth((at - 1.08f) / 0.45f) * eases * drop, fetch = p.Reload > 0 ? Work(p.Reload).Reach * drop : 0;
                Rolls = Smooth((at - 0.1f) / 0.75f) * (1 - Smooth((at - 1) / 0.4f)) * drop;
                Shoves = Smooth((at - 1) / 0.4f) * eases * drop;
                var raised = new Vector3(-0.05f, 0.12f, 0.07f) * load + new Vector3(0.01f, 0.015f, -0.08f) * drive + new Vector3(0.03f, 0.045f, 0.02f) * fetch;
                (Neck, Head, Rest) = (Neck + raised, Head + raised, Rest + raised * 0.4f);
                Hip += new Vector3(0, 0.05f, 0) * Rolls;
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Spin(-0.45f * load + 0.34f * drive + 0.1f * fetch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.8f * load - 0.26f * drive - 0.3f * fetch) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.25f * load - 0.08f * drive) * Chest);
                Pelvis = Quaternion.Normalize(Spin(-0.12f * Rolls + 0.1f * Shoves) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f * Rolls - 0.12f * Shoves - 0.12f * fetch) * Pelvis);
            }
            if (drop > 0 && p.Pitch > 0)
                // Looking up lying down takes the back as well as the neck: the chest comes up off the ground, over the elbows.
                Chest = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f * MathF.Tanh(p.Pitch) * drop) * Chest);
            if (rests != 0)
            {
                // The hips go out over the leg that stands, higher on that side, and the shoulders level up above them.
                var onto = new Vector3(0.014f * rests, -0.006f * MathF.Abs(rests), 0);
                (Neck, Head, Rest) = (Neck + onto, Head + onto, Rest + onto);
                var was = Spine;
                Hip += new Vector3(0.042f * rests, 0, 0);
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, Between(was, Spine), 0.5f) * Chest);
                Pelvis = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.07f * rests) * Pelvis);
            }
            // Lying still, the back rises and falls with each breath, and now and then the head comes up from the sights to look round.
            float lies = drop * (1 - move) * (1 - Crawl) * (p.Breath == 0 ? 0 : 1), peers = lies * Smooth(p.Ease) * (1 - Smooth(p.Aim)) * (1 - Smooth(p.Away * 3)) * Smooth((MathF.Sin(p.Breath * 0.23f) + 0.5f * MathF.Sin(p.Breath * 0.097f) + 0.2f) / 0.5f);
            if (lies > 0)
            {
                Chest = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, (0.02f * MathF.Sin(p.Breath) + 0.07f * peers)) * Chest);
                Head += new Vector3(0, 0.003f * MathF.Sin(p.Breath) + 0.02f * peers, 0);
                watch += 0.5f * peers * MathF.Tanh(2.5f * MathF.Sin(p.Breath * 0.41f + 2));
            }
            float leap = p.Steps.Leaping * (p.Grounded ? 0.5f : 1) * (1 - move);
            if (p.Steps.Sunk > 0 || leap > 0)
            {
                // Off the ground, people curl up a little. Landing, they fold at the knees and the hips, over feet that have already stopped.
                float much = up * (1 - 0.5f * bent), soft = p.Steps.Sunk * much, curl = leap * much;
                var down = new Vector3(0, -soft, -0.4f * soft - 0.04f * curl);
                (Neck, Head, Rest) = (Neck + down, Head + down, Rest + down);
                var was = Spine;
                Hip += new Vector3(0, 0, 0.5f * soft + 0.03f * curl);
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Between(was, Spine) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.7f * soft) * Chest);
            }
            float dig = p.Throw > 0 ? 0 : Smooth((p.Away - 0.3f) / 0.7f) * (1 - Smooth(p.Steps.Thrown)) * (1 - Smooth(p.Steps.Bowed)) * up;
            if (dig > 0)
            {
                // Changing weapons, the right shoulder goes down and back with the hand that reaches for the hip, over knees that give a little.
                var down = new Vector3(0.03f, -0.035f, 0.01f) * (dig * (1 - 0.5f * bent));
                (Neck, Head, Rest) = (Neck + down, Head + down, Rest + down);
                var was = Spine;
                Hip += new Vector3(-0.02f, 0, 0.01f) * dig;
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Between(was, Spine) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.09f * dig) * Spin(-0.24f * dig) * Chest);
            }
            if (p.Reload > 0)
            {
                // Knees give a little, the left shoulder goes down and back with the hand that fetches the magazine, and the chest meets the push that seats it.
                var (pull, fetch, seat) = Work(p.Reload);
                float busy = Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 6);
                var down = new Vector3(-0.03f * fetch, -0.025f * busy - 0.012f * fetch - 0.012f * seat, -0.012f * pull - 0.02f * seat) * (up * (1 - 0.5f * bent));
                (Neck, Head, Rest) = (Neck + down, Head + down, Rest + down);
                var was = Spine;
                Hip += new Vector3(0.02f * fetch, 0, 0.015f * busy) * up;
                Spine = Vector3.Normalize(Neck - Hip);
                Hip = Neck - Spine * Long;
                Chest = Quaternion.Normalize(Between(was, Spine) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.07f * fetch * up) * Spin((0.24f * fetch - 0.07f * seat - 0.05f * pull) * up) * Chest);
            }
            var snap = Quaternion.Identity;
            if (p.Give != default)
            {
                var give = Vector3.Transform(p.Give, Quaternion.Conjugate(Facing)) * up;
                // The whole body is shoved, hips and all, and folds over where it hurts: nobody bends backward from a round.
                var fold = new Vector3(0, 0, 0.4f * MathF.Min(0, give.Y));
                (Neck, Head, Rest) = (Neck + give + fold, Head + give * 0.9f + fold * 1.15f, Rest + give + fold);
                Hip += give with { Y = 0 } * 0.55f;
                Spine = Vector3.Normalize(Neck - Hip);
                // A back bends but does not stretch: knocked down, the hips go down too, onto the knees.
                Hip = Neck - Spine * Long;
                // The struck side is turned away, and the chest folds with it.
                Chest = Quaternion.CreateFromAxisAngle(Vector3.UnitX, give.Z * 0.8f + give.Y * 1.5f) * Spin(-give.X * 4) * Chest;
                // A head is heavy and the neck is not ready for it: it goes further than the chest does, and drops with a blow that folds the body.
                snap = Quaternion.CreateFromAxisAngle(Vector3.UnitX, give.Z * 1.2f + give.Y * 1.8f) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -give.X * 2.2f);
            }
            if (p.Duck > 0)
            {
                // The chin goes to the chest and the back rounds. Someone lying down has only the head to put down.
                // With a cheek on the stock there is less room for it.
                float tuck = p.Duck * (1 - 0.6f * Smooth(p.Aim));
                Head += new Vector3(0, -0.03f - 0.03f * drop, -0.025f * up) * tuck;
                Chest = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.16f * p.Duck * up) * Chest);
                snap = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.42f * tuck) * snap;
            }
            // Eyes go down to the magazine well during a reload, and up again while the hand finds the next one by itself, and the cheek to the stock when aiming. Otherwise the head keeps level while the shoulders turn under it.
            float cheek = Smooth(p.Aim) * (p.Sidearm ? 0.3f : 1) * up;
            float nod = p.Pitch * (0.5f + 0.4f * Smooth(p.Aim));
            // A neck that is bent back already, as it is lying down, has little left to give: the eyes do the rest.
            if (nod > 0) nod = float.Lerp(nod, 0.5f * MathF.Tanh(nod / 0.5f), drop);
            Gaze = snap * Spin(swing * 0.15f * up - 0.05f * cheek + watch * 0.78f) * Quaternion.Slerp(Quaternion.Identity, tilt, 0.12f * up) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.16f * cheek - 0.75f * lean) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, nod - 0.1f * cheek - 0.36f * Smooth(MathF.Min(p.Reload, 1 - p.Reload) * 6) * (1 - 0.85f * Smooth((p.Reload - 0.22f) / 0.1f) * (1 - Smooth((p.Reload - 0.42f) / 0.1f))) * up - (0.1f + 0.14f * Crawl) * drop);
        }

        /// <summary>The recorded movement, turned from where its hips face, with its steps fitted to how fast and which way the body really goes.</summary>
        static Stand Moved(in Pose p, MovementStats m, Vector3 going)
        {
            var steps = p.Steps;
            var by = Spin(steps.Yaw);
            float low = Smooth((m.StandHeight - p.Height) / (m.StandHeight - m.CrouchHeight));
            // Each moment is fitted on its own: half way from steps to the left to steps to the right there is no telling how long they should be.
            Stand At(float frame) => Fitted(Moves.At(frame).Turned(by), by, going, Moves.IsJump((int)frame) ? 0 : 1, low);
            Stand stand;
            if (!steps.Any) stand = Moves.Frames[low > 0.5f ? Moves.Kneel.From : Moves.Ready.From].Turned(by);
            else
            {
                stand = At(steps.First);
                if (steps.Second > 0) stand = Stand.Mix(stand, At(steps.Second), Smooth(steps.SecondShare));
                if (steps.Third > 0) stand = Stand.Mix(stand, At(steps.Third), Smooth(steps.ThirdShare));
            }
            // To lift one foot, people first get their weight over the other.
            float lifted = Math.Clamp((steps.Right.Y - steps.Left.Y) / 0.06f, -1, 1);
            if (lifted != 0 && p.Grounded) stand.Hips += ((lifted > 0 ? stand.Left : stand.Right).Ankle with { Y = -0.1f }) * (0.14f * MathF.Abs(lifted));
            return stand;
        }

        /// <param name="known">How much there is to fit: nothing in a jump.</param>
        /// <param name="low">How far down from standing to crouching.</param>
        static Stand Fitted(Stand stand, Quaternion by, Vector3 going, float known, float low)
        {
            float speed = going.Length(), theirs = stand.Going.Length();
            known *= Smooth((theirs - 0.25f) / 0.6f);
            if (known <= 0) return stand;
            var way = Vector3.Transform(new(stand.Going.X / theirs, 0, -stand.Going.Y / theirs), by);
            var onward = speed > 1e-3f ? going / speed : way;
            // Steps recorded going one way are not bent round into steps the other way: until the legs have caught up with a change of mind, they only get shorter, and the feet come in under the body.
            float agrees = Smooth((Vector3.Dot(onward, way) - 0.1f) / 0.6f) * Smooth((speed - 0.25f) / 0.9f);
            var longer = Vector3.Lerp(way * 0.4f, onward * Math.Clamp(speed / (theirs * Steps.Quicker(speed, theirs, -onward.Z)), 0.4f, 1.9f), agrees);
            Vector3 Fit(Vector3 ankle) => ankle + Vector3.Dot(ankle, way) * (longer - way) * known;
            stand.Right = stand.Right with { Ankle = Fit(stand.Right.Ankle) };
            stand.Left = stand.Left with { Ankle = Fit(stand.Left.Ankle) };
            // The view keeps the head, and so the hips, higher than recorded people carry theirs, or bends them further down. Feet come down nearer under the body for it instead of being thrown out ahead,
            // and push off further behind.
            known *= agrees;
            float back = (0.05f - 0.03f * low) * known * MathF.Max(0, -onward.Z), far = 0.3f + 0.19f * low;
            Vector3 Under(Vector3 ankle)
            {
                float reach = Vector3.Dot(ankle, onward), to = reach - back;
                if (to > far) to = float.Lerp(to, far + 0.12f * MathF.Tanh((to - far) / 0.12f), known);
                return ankle + onward * (to - reach);
            }
            stand.Right = stand.Right with { Ankle = Under(stand.Right.Ankle) };
            stand.Left = stand.Left with { Ankle = Under(stand.Left.Ankle) };
            return stand;
        }

        /// <summary>
        /// Where an ankle is on the way over a wall. The left hand is on top and the legs pass to the right of it: the right knee comes up and that leg swings over first,
        /// the left pushes off the ground, folds and follows, and they come down one after the other.
        /// </summary>
        Vector3 OverWall(int side)
        {
            var (way, right) = (_way, _side);
            Vector3 By(Vector3 from, float along, float across, float high) => (from + way * along + right * across) with { Y = high };
            // Coming down off a wall the feet reach ahead for the ground; climbing onto something, they stay under the body.
            float top = _wall.Y, reach = Smooth((top - _after) / 0.5f);
            ReadOnlySpan<(float At, Vector3 Where)> keys = side > 0
                ? [
                    (-1, By(default, 0.1f, 0.1f, _before + 0.05f)), (-0.55f, By(default, 0, 0.18f, float.Lerp(_before, top, 0.55f))), (-0.28f, By(_wall, -0.34f, 0.32f, top + 0.1f)), (-0.05f, By(_wall, -0.05f, 0.42f, top + 0.15f)),
                    (0.35f, By(_wall, 0.42f, 0.3f, float.Lerp(top + 0.1f, _after + 0.05f, 0.5f))), (0.75f, By(default, 0.22f * reach - 0.1f * (1 - reach), 0.1f, _after + 0.06f)), (1, By(default, 0.1f * reach, 0.1f, _after + 0.05f)),
                ]
                : [
                    (-1, By(default, -0.2f, -0.1f, _before + 0.05f)), (-0.55f, By(_wall, -0.5f, -0.08f, _before + 0.05f)), (-0.2f, By(_wall, -0.48f, -0.08f, _before + 0.12f)), (0.15f, By(_wall, -0.12f, 0.2f, top + 0.24f)),
                    (0.55f, By(_wall, 0.45f, 0.02f, float.Lerp(top + 0.2f, _after + 0.05f, 0.35f))), (0.9f, By(default, -0.12f, -0.1f, _after + 0.05f)), (1, By(default, -0.12f, -0.1f, _after + 0.05f)),
                ];
            int k = 0;
            while (k < keys.Length - 2 && _phase > keys[k + 1].At) k++;
            var (a, b) = (keys[k], keys[k + 1]);
            // Through each place at the pace of the ones on either side of it, so nothing stops on the way.
            var leave = k <= 0 ? default : (b.Where - keys[k - 1].Where) / (b.At - keys[k - 1].At);
            var arrive = k + 2 >= keys.Length ? default : (keys[k + 2].Where - a.Where) / (keys[k + 2].At - a.At);
            float wide = b.At - a.At, t = Math.Clamp((_phase - a.At) / wide, 0, 1), t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * a.Where + (t3 - 2 * t2 + t) * wide * leave + (-2 * t3 + 3 * t2) * b.Where + (t3 - t2) * wide * arrive;
        }

        /// <summary>Where a foot goes, where its knee points, and how the sole is turned.</summary>
        public (Vector3 Foot, Vector3 Knee, Quaternion Sole) Step(int side, in Pose p, MovementStats m)
        {
            var leg = side > 0 ? _stand.Right : _stand.Left;
            float flat = Smooth(Tip);
            // Bent forward, the weight is between the hips and the head.
            var under = _stands * float.Lerp(1, 0.55f + 0.2f * (1 - _still), _bent) - _stand.Hips + new Vector3(-float.Lerp(0.9f, 0.5f, _bent) * _leaned, 0, 0.035f * _still * (1 - _bent) - 0.5f * Back * _braced + float.Lerp(0.8f, 0.4f, _bent) * _arched);
            var foot = under + leg.Ankle + Vector3.Transform(side > 0 ? p.Steps.Right : p.Steps.Left, Quaternion.Conjugate(Facing));
            var hip = Hip + Vector3.Transform(new(0.095f * side, 0, 0), Pelvis);
            var meant = (under + leg.Ankle) with { Y = 0.05f + MathF.Max(0, leg.Ankle.Y) } - hip;
            foot.Y = 0.05f + MathF.Max(0, leg.Ankle.Y) + (side > 0 ? p.Steps.Right : p.Steps.Left).Y;
            var sole = Quaternion.Normalize(leg.Foot);
            // A foot on its way is picked up properly, toe and all. On legs bent further than the recorded ones, it would scrape along.
            float toe = leg.Ankle.Y + 0.05f + Vector3.Transform(Ball, sole).Y;
            foot.Y += (0.015f + 0.03f * _bent) * Smooth((toe - 0.01f) / 0.05f) * MathF.Min(1, _speed);
            foot.Y += side > 0 ? p.Treads.X : p.Treads.Y;
            // Hips that drop in the middle of a stride take a heel that is swung up behind down with them. Left up there, it would be level with the hip, and the knee would flip over.
            float top = MathF.Max(0.1f, hip.Y - 0.3f);
            if (foot.Y > top) foot.Y = float.Lerp(top + 0.08f * MathF.Tanh((foot.Y - top) / 0.08f), foot.Y, MathF.Max(flat, Over));
            if (!p.Grounded && !p.Steps.Any) foot = new(0.1f * side, 0.2f + 0.08f * side, 0.1f * side);
            var knee = leg.Knee;
            foot += side > 0 ? _stepRight : _stepLeft;
            if ((side > 0 ? _turnRight : _turnLeft) is not 0 and var spun) (sole, knee) = (Spin(spun) * sole, Vector3.Transform(knee, Spin(spun * 0.7f)));
            if ((side > 0 ? p.Steps.RightTurn : p.Steps.LeftTurn) is not 0 and var turned) (sole, knee) = (Spin(turned) * sole, Vector3.Transform(knee, Spin(turned * 0.6f)));
            // A foot that is held away from where the recording has it takes the knee round with it. Pointed the old way, the knee of a leg swung far enough would flip over.
            knee = Vector3.Transform(knee, Between(meant, foot - hip));
            if (Over > 0)
            {
                foot = Vector3.Lerp(foot, OverWall(side), Over);
                knee = Vector3.Lerp(knee, _way + _side * 0.5f + new Vector3(0, 0.25f, 0), Over);
            }
            if (flat > 0)
            {
                // Lying down, legs trail behind, and crawling draws the knees up in turn.
                float draw = Smooth(0.5f + 0.75f * MathF.Cos(p.Stride + (side > 0 ? 0 : MathF.PI))) * MathF.Min(1, _speed / m.ProneSpeed);
                // The leg that drives a throw is drawn up beside the body first, and then pushes.
                if (side > 0) draw = MathF.Max(draw, 0.95f * Rolls);
                // Going down, the knees come first and then the legs slide out behind.
                float kneel = MathF.Sin(flat * MathF.PI);
                var trail = new Vector3((0.27f + 0.1f * draw - 0.13f * kneel) * side, 0.08f, Hip.Z + 0.8f - 0.29f * draw - 0.3f * kneel);
                foot = Vector3.Lerp(foot, trail, flat);
                // They go by way of the front and the ground. Straight from one side to the other, the leg would flip over half way.
                knee = Vector3.Lerp(Vector3.Lerp(Vector3.Normalize(knee), new(0.6f * side, -0.4f, -0.7f), Smooth(flat / 0.45f)), new(side, 0, 0), Smooth((flat - 0.55f) / 0.45f));
                sole = Quaternion.Slerp(sole, Spin(-0.5f * side) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -1.2f), flat);
            }
            // The back foot pushes a throw off its toes.
            if (side > 0 && Driven > 0)
            {
                var pushed = sole * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.6f * Driven);
                foot += Vector3.Transform(Ball, sole) - Vector3.Transform(Ball, pushed);
                sole = pushed;
            }
            // An ankle folds only so far. When the shin leans further over the foot, the heel comes up, and the ball stays where it is.
            float bends = 1 - Smooth((flat - 0.5f) / 0.3f);
            if (bends > 0)
                for (int i = 0; i < 3; i++)
                {
                    var (bent, ankle) = Limb.Reach(hip, foot, LegBone, LegBone, knee);
                    float left = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(bent - ankle), Vector3.Transform(-Vector3.UnitZ, sole)), -1, 1)), past = MathF.Max(0, 1.13f - left);
                    if (past <= 0) break;
                    var raised = sole * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -past * past / (past + 0.2f) * bends);
                    foot += Vector3.Transform(Ball, sole) - Vector3.Transform(Ball, raised);
                    sole = raised;
                }
            return (foot, knee, sole);
        }

        /// <summary>Whether a foot bears weight.</summary>
        public bool Down(int side) => (side > 0 ? _stand.RightDown : _stand.LeftDown) > 0.5f;

        public Part Place(Zone zone, Vector3 centre, Vector3 half, Quaternion turn) =>
            new(zone, _feet + Vector3.Transform(centre with { Y = MathF.Max(centre.Y, 0.05f + Floor) }, Facing), half, Facing * turn);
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
