using System.Numerics;

namespace Resurgency.Sim;

public sealed class BlastStats
{
    [Limits(0, 1000)] public required float Damage { get; init; }
    [Limits(0, 50)] public required float InnerM { get; init; }
    [Limits(0.5, 60)] public required float RadiusM { get; init; }
    /// <summary>Chest armor rated at least this takes away <see cref="ArmorShare"/> of the damage.</summary>
    [Limits(0, 500)] public required float Penetration { get; init; }
    [Limits(0, 1)] public required float ArmorShare { get; init; }
}

public sealed class SmokeStats
{
    [Limits(0.5, 15)] public required float RadiusM { get; init; }
    [Limits(0.1, 20)] public required float GrowS { get; init; }
    [Limits(1, 120)] public required float LastsS { get; init; }
    [Limits(0.1, 30)] public required float FadeS { get; init; }
}

public sealed class GrenadeStats
{
    public required string Name { get; init; }
    [Limits(0.05, 5)] public required float WeightKg { get; init; }
    [Limits(0.05, 4)] public required float ReadyTimeS { get; init; }
    [Limits(0, 3)] public required float RecoverTimeS { get; init; }
    [Limits(2, 40)] public required float ThrowSpeed { get; init; }
    [Limits(1, 30)] public required float TossSpeed { get; init; }
    [Limits(0.2, 20)] public required float FuseS { get; init; }
    [Limits(0, 0.9)] public required float Bounce { get; init; }
    [Limits(0, 1)] public required float Friction { get; init; }
    public BlastStats? Blast { get; init; }
    public SmokeStats? Smoke { get; init; }
    public string Tint { get; init; } = "4f5a3c";
}

/// <summary>A grenade a kit carries, with the file it came from.</summary>
public sealed record Carried(string Id, GrenadeStats Stats);

/// <summary>A thrown grenade. The same throw lands in the same place on every machine that has the same walls.</summary>
public sealed class Grenade(string id, GrenadeStats stats, Vector3 from, Vector3 velocity)
{
    public const float Lift = 8 * MathF.PI / 180;
    const float Size = 0.04f, Gravity = 9.81f;

    public string Id { get; } = id;
    public GrenadeStats Stats { get; } = stats;
    public Vector3 Position { get; private set; } = from;
    public Vector3 Velocity { get; private set; } = velocity;
    public float Age { get; private set; }
    public bool Burst => Age >= Stats.FuseS;
    /// <summary>Struck something this tick, faster than a roll.</summary>
    public bool Knocked { get; private set; }

    /// <summary>Speed and direction of a throw: a little above where the view points, plus some of the thrower's own movement.</summary>
    public static Vector3 Launch(GrenadeStats stats, float yaw, float pitch, bool toss, Vector3 moving) =>
        Gun.Aim(yaw, MathF.Min(pitch + Lift, 1.5f)) * (toss ? stats.TossSpeed : stats.ThrowSpeed) + moving * 0.6f;

    /// <summary>Where it leaves the hand: ahead of the eye, unless a wall is there.</summary>
    public static Vector3 Hand(Vector3 eye, float yaw, float pitch, IWorld world)
    {
        var ahead = eye + Gun.Aim(yaw, pitch) * 0.35f;
        return world.Ray(eye, ahead).Hit ? eye : ahead;
    }

    public void Step(IWorld world, float dt)
    {
        Knocked = false;
        if (Burst) return;
        Age += dt;
        Velocity += new Vector3(0, -Gravity * dt, 0);
        var left = dt;
        for (int i = 0; i < 3 && left > 1e-5f; i++)
        {
            var way = Velocity * left;
            var length = way.Length();
            if (length < 1e-5f) return;
            // Look a little ahead, so it rests on surfaces rather than in them.
            var hit = world.Ray(Position, Position + way * ((length + Size) / length));
            if (!hit.Hit) { Position += way; return; }
            var gone = MathF.Max(0, Vector3.Distance(Position, hit.Point) - Size);
            Position += way / length * gone;
            left *= 1 - MathF.Min(1, gone / length);
            var into = Vector3.Dot(Velocity, hit.Normal);
            if (into >= 0) { Position += hit.Normal * 0.002f; return; }
            var along = Velocity - hit.Normal * into;
            if (into < -1) { Knocked = true; Velocity = along * (1 - Stats.Friction) - hit.Normal * into * Stats.Bounce; }
            // Lying on the floor it rolls to a stop.
            else Velocity = along * MathF.Exp(-dt * (2 + 10 * Stats.Friction));
        }
    }
}

public readonly record struct BlastHit(int Id, float Share);

public static class Blast
{
    /// <summary>How much of a blast each person takes, 0 to 1: less with distance, and only for the parts of them it can reach.</summary>
    public static List<BlastHit> Hits(IWorld world, BlastStats stats, Vector3 at, IEnumerable<Body> bodies)
    {
        var hits = new List<BlastHit>();
        var from = at + new Vector3(0, 0.12f, 0);
        foreach (var body in bodies)
        {
            var foot = body.Pose.Position;
            if (Vector3.Distance(foot, at) > stats.RadiusM + 2) continue;
            var parts = Hitbox.Parts(body.Pose, body.Kit.Movement);
            Vector3[] marks = [parts[0].Centre, parts[1].Centre, Vector3.Lerp(foot, parts[1].Centre, 0.6f), foot + new Vector3(0, 0.25f, 0)];
            float reached = marks.Count(m => !world.Ray(from, m).Hit) / (float)marks.Length;
            if (reached == 0) continue;
            var share = reached * Falloff(stats, marks.Min(m => Vector3.Distance(from, m)));
            if (share > 0.01f) hits.Add(new(body.Id, share));
        }
        return hits;
    }

    public static float Falloff(BlastStats stats, float metres)
    {
        var t = Math.Clamp((metres - stats.InnerM) / MathF.Max(0.01f, stats.RadiusM - stats.InnerM), 0, 1);
        return (1 - t) * (1 - t);
    }

    public static Wound Wound(BlastStats stats, Armor armor, float share)
    {
        bool stopped = armor.Rating(Zone.Chest) >= stats.Penetration;
        return new(stats.Damage * share * (stopped ? 1 - stats.ArmorShare : 1), stopped, 0);
    }
}

/// <summary>One cloud of smoke. It grows, hangs and thins out.</summary>
public sealed class Cloud(SmokeStats stats, Vector3 at, double born)
{
    public SmokeStats Stats { get; } = stats;
    public double Born { get; } = born;
    public Vector3 Centre { get; } = at + new Vector3(0, stats.RadiusM * 0.35f, 0);
    public float Age(double now) => (float)(now - Born);
    public float Radius(double now) => Stats.RadiusM * MathF.Sqrt(Math.Clamp(Age(now) / Stats.GrowS, 0, 1));
    public float Density(double now) => Math.Clamp((Stats.LastsS - Age(now)) / Stats.FadeS, 0, 1);
    public bool Gone(double now) => Age(now) >= Stats.LastsS;
}

/// <summary>All the smoke on the map, and whether it hides one place from another.</summary>
public sealed class Smoke
{
    /// <summary>Metres of thick smoke that nobody can see through.</summary>
    const float Hidden = 1.5f;
    readonly List<Cloud> _clouds = [];
    double _now;

    public IReadOnlyList<Cloud> Clouds => _clouds;
    public Cloud Add(SmokeStats stats, Vector3 at, double born) { var c = new Cloud(stats, at, born); _clouds.Add(c); return c; }
    public void Step(double now) { _now = now; _clouds.RemoveAll(c => c.Gone(now)); }
    public void Clear() => _clouds.Clear();

    public bool Hides(Vector3 from, Vector3 to)
    {
        float thick = 0;
        foreach (var c in _clouds)
            if ((thick += Through(c.Centre, c.Radius(_now), from, to) * c.Density(_now)) > Hidden) return true;
        return false;
    }

    /// <summary>Length of a line that lies inside a ball.</summary>
    static float Through(Vector3 centre, float radius, Vector3 from, Vector3 to)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 0.01f) return 0;
        way /= length;
        var near = Vector3.Dot(centre - from, way);
        var off = radius * radius - Vector3.DistanceSquared(centre, from + way * near);
        if (off <= 0) return 0;
        var half = MathF.Sqrt(off);
        return MathF.Max(0, MathF.Min(length, near + half) - MathF.Max(0, near - half));
    }
}

/// <summary>Finds how to throw to a place by trying throws, as a practised person knows from feel.</summary>
public static class Toss
{
    public readonly record struct Plan(float Yaw, float Pitch, bool Short, Vector3 Lands);

    public static Plan? Find(IWorld world, GrenadeStats stats, Vector3 eye, Vector3 target, float within)
    {
        var way = target - eye;
        var yaw = MathF.Atan2(-way.X, -way.Z);
        Plan? best = null;
        var nearest = within;
        foreach (var toss in new[] { false, true })
            for (var pitch = -0.35f; pitch < 1.1f; pitch += 0.09f)
            {
                var g = new Grenade("", stats, Grenade.Hand(eye, yaw, pitch, world), Grenade.Launch(stats, yaw, pitch, toss, default));
                while (!g.Burst) g.Step(world, 1 / 30f);
                var off = Vector3.Distance(g.Position, target);
                if (off < nearest) (nearest, best) = (off, new(yaw, pitch, toss, g.Position));
            }
        return best;
    }
}
