using System.Numerics;

namespace Resurgency.Sim;

public struct GunState
{
    public float Aim;                 // 0 at the hip, 1 on the sights
    public float Lowered;             // 1 while sprinting or pressed against a wall
    public float Blocked;             // how far a wall pushes the muzzle back, 0 to 1
    public float Cooldown, ReloadLeft, ReturnPitch;
    public Vector2 FreeAim;           // gun direction relative to the view, radians (yaw, pitch)
    public Vector2 Sway;
    public Vector2 LastLook;
    public float Time;
    public int Rounds, Shots;
    public bool TriggerHeld, Started;

    public static GunState Fresh(WeaponStats w) => new() { Rounds = (int)w.MagazineRounds };
}

/// <summary>What a gun tick asks the caller to do.</summary>
public struct GunResult
{
    public bool Fired, DryFired, ReloadStarted, ReloadDone;
    public Vector2 ViewKick;          // add to the player's yaw and pitch, radians
    public Vector3 Direction;         // where the round leaves, when Fired
}

public static class Gun
{
    const float Deg = MathF.PI / 180;

    public static Vector3 Aim(float yaw, float pitch) => new(
        -MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>Where the gun points: the view plus free aim plus sway.</summary>
    public static Vector2 Pointing(in GunState g, in Command c) => new(c.Yaw + g.FreeAim.X + g.Sway.X, c.Pitch + g.FreeAim.Y + g.Sway.Y);

    public static GunResult Step(ref GunState g, in Command c, in PlayerState p, Kit kit, IWorld world, float dt)
    {
        var w = kit.Weapon;
        var result = new GunResult();
        g.Time += dt;

        // A long weapon catches on walls sooner.
        var eye = Movement.Eye(p, kit.Movement, c.Yaw);
        var ahead = world.Ray(eye, eye + Aim(c.Yaw, c.Pitch) * w.LengthM);
        var blocked = ahead.Hit ? 1 - Vector3.Distance(eye, ahead.Point) / w.LengthM : 0;
        g.Blocked = Movement.Approach(g.Blocked, Math.Clamp(blocked * 2, 0, 1), dt / 0.12f);

        g.Lowered = Movement.Approach(g.Lowered, p.Sprinting ? 1 : 0, dt / w.SprintOutTimeS);
        bool ready = g.Lowered < 0.05f && g.Blocked < 0.5f && g.ReloadLeft <= 0;
        g.Aim = Movement.Approach(g.Aim, c.Aim && ready ? 1 : 0, dt / w.AimTimeS);

        MoveFreeAim(ref g, c, w, dt);
        MoveSway(ref g, p, kit);

        g.Cooldown -= dt;
        if (g.ReloadLeft > 0 && (g.ReloadLeft -= dt) <= 0)
        {
            g.Rounds = (int)w.MagazineRounds;
            result.ReloadDone = true;
        }
        if (c.Reload && g.ReloadLeft <= 0 && g.Rounds < (int)w.MagazineRounds)
        {
            g.ReloadLeft = w.ReloadTimeS;
            result.ReloadStarted = true;
            ready = false;
        }

        // Part of each shot's climb settles back by itself.
        if (g.ReturnPitch > 0)
        {
            var back = MathF.Min(g.ReturnPitch, MathF.Max(g.ReturnPitch, 0.2f * Deg) * dt / w.Recoil.ReturnTimeS);
            g.ReturnPitch -= back;
            result.ViewKick.Y -= back;
        }

        if (c.Fire && ready && (w.Automatic || !g.TriggerHeld))
        {
            if (g.Rounds <= 0) result.DryFired = !g.TriggerHeld;
            else if (g.Cooldown <= 0) Shoot(ref g, c, p, kit, dt, ref result);
        }
        g.Cooldown = MathF.Max(g.Cooldown, -dt);
        g.TriggerHeld = c.Fire;
        return result;
    }

    static void Shoot(ref GunState g, in Command c, in PlayerState p, Kit kit, float dt, ref GunResult result)
    {
        var w = kit.Weapon;
        // Carry the leftover time so the rate of fire is right at any tick rate.
        g.Cooldown += 60f / w.RoundsPerMinute;
        g.Rounds--;
        g.Shots++;

        var spread = float.Lerp(w.HipSpreadDeg, w.AimSpreadDeg, g.Aim) * Deg;
        var angle = Noise(g.Shots, 1) * MathF.Tau;
        var radius = spread * MathF.Sqrt(Noise(g.Shots, 2));
        var at = Pointing(g, c);
        result.Fired = true;
        result.Direction = Aim(at.X + MathF.Cos(angle) * radius, at.Y + MathF.Sin(angle) * radius);

        var steady = p.Height < kit.Movement.CrouchHeight - 0.1f ? 0.55f : p.Height < kit.Movement.StandHeight - 0.1f ? 0.8f : 1f;
        var climb = w.Recoil.PitchDeg * Deg * steady;
        result.ViewKick += new Vector2((Noise(g.Shots, 3) * 2 - 1) * w.Recoil.YawDeg * Deg * steady, climb);
        g.ReturnPitch += climb * w.Recoil.ReturnFraction;
    }

    /// <summary>From the hip the gun turns first and the view centre catches up, inside a small cone.</summary>
    static void MoveFreeAim(ref GunState g, in Command c, WeaponStats w, float dt)
    {
        var look = new Vector2(c.Yaw, c.Pitch);
        var turn = g.Started ? look - g.LastLook : default;
        g.LastLook = look;
        g.Started = true;
        var cone = w.FreeAimDeg * Deg * (1 - g.Aim) * (1 - g.Lowered);
        g.FreeAim += turn * 0.35f;
        g.FreeAim *= MathF.Exp(-dt / w.FreeAimReturnS);
        var size = g.FreeAim.Length();
        if (size > cone) g.FreeAim *= cone / size;
    }

    static void MoveSway(ref GunState g, in PlayerState p, Kit kit)
    {
        var m = kit.Movement;
        var tired = 1 + 2 * (1 - p.Stamina);
        var moving = 1 + 1.5f * MathF.Min(1, p.Speed / m.RunSpeed);
        var steady = p.Height < m.CrouchHeight - 0.1f ? 0.3f : p.Height < m.StandHeight - 0.1f ? 0.65f : 1f;
        var size = kit.Weapon.SwayDeg * Deg * tired * moving * steady;
        g.Sway = new Vector2(MathF.Sin(g.Time * 1.1f), MathF.Sin(g.Time * 1.9f + 0.7f) * 0.7f) * size;
    }

    /// <summary>Repeatable 0-to-1 noise, so a shot can be replayed exactly.</summary>
    static float Noise(int shot, int salt)
    {
        uint x = (uint)(shot * 73856093) ^ (uint)(salt * 19349663);
        x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
        return (x & 0xFFFFFF) / 16777216f;
    }
}

/// <summary>A round in flight. Every tick checks the whole stretch it travelled, so fast rounds cannot skip a wall.</summary>
public struct Projectile
{
    public Vector3 Position, Velocity;
    public float DragPerM, Age, Travelled;
    public bool Done;

    public static Projectile Fire(Vector3 from, Vector3 direction, Kit kit) => new()
    {
        Position = from,
        Velocity = Vector3.Normalize(direction) * kit.Ammo.MuzzleSpeed(kit.Weapon.BarrelMm),
        DragPerM = kit.Ammo.DragPerM,
    };

    public RayHit Step(IWorld world, float gravity, float dt)
    {
        var pull = new Vector3(0, -gravity, 0);
        // Two half steps keep drag accurate at rifle speeds.
        var mid = Velocity + (pull - Velocity * Velocity.Length() * DragPerM) * (dt / 2);
        var next = Position + mid * dt;
        Velocity += (pull - mid * mid.Length() * DragPerM) * dt;
        var hit = world.Ray(Position, next);
        Travelled += Vector3.Distance(Position, hit.Hit ? hit.Point : next);
        Position = hit.Hit ? hit.Point : next;
        Age += dt;
        Done = hit.Hit || Age > 4;
        return hit;
    }
}
