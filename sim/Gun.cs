using System.Numerics;

namespace Resurgency.Sim;

/// <summary>Spare magazines and how many rounds each still holds. One that is taken out half full goes back in the pouch.</summary>
[System.Runtime.CompilerServices.InlineArray(Most)]
public struct Pouch
{
    public const int Most = 12;
    byte _first;

    public static Pouch Full(int magazines, int rounds)
    {
        var p = new Pouch();
        for (int i = 0; i < Math.Min(magazines, Most); i++) p[i] = (byte)Math.Clamp(rounds, 0, 255);
        return p;
    }

    public readonly int Count { get { int n = 0; foreach (var r in this) if (r > 0) n++; return n; } }
    public readonly int Fullest { get { int most = 0; foreach (var r in this) most = Math.Max(most, r); return most; } }

    /// <summary>Takes the fullest one out and puts this many rounds in its place.</summary>
    public int Swap(int rounds)
    {
        int at = 0;
        for (int i = 1; i < Most; i++) if (this[i] > this[at]) at = i;
        var taken = this[at];
        this[at] = (byte)Math.Clamp(rounds, 0, 255);
        return taken;
    }
}

public struct GunState
{
    public float Aim;                 // 0 at the hip, 1 on the sights
    public float Lowered;             // 1 while sprinting or going over a wall
    public float Away;                // 1 when put away, 0 when up and ready
    public float Blocked;             // how far a wall pushes the muzzle back, 0 to 1
    public float Cooldown, ReloadLeft, ReturnPitch;
    public float Reload;              // progress of a reload, 0 when not reloading
    public Vector2 FreeAim;           // gun direction relative to the view, radians (yaw, pitch)
    public Vector2 Sway;
    public Vector2 LastLook;
    public float Time;
    public int Rounds, Shots;
    public Pouch Spare;
    public bool TriggerHeld, Started;

    public static GunState Fresh(WeaponStats w) => new() { Rounds = (int)w.MagazineRounds, Spare = Pouch.Full((int)w.SpareMagazines, (int)w.MagazineRounds) };
    public static GunState Fresh(Kit kit) => Fresh(kit.Weapon) with { Spare = Full(kit) };
    public static Pouch Full(Kit kit) => Pouch.Full(kit.Spares, (int)kit.Weapon.MagazineRounds);
    /// <summary>Nothing in the weapon and nothing to load.</summary>
    public readonly bool Dry => Rounds == 0 && Spare.Fullest == 0;
}

/// <summary>The weapons a player carries and which one is in hand. Each remembers its own magazine.</summary>
public struct Arms
{
    const float PutAwayShare = 0.6f;
    public GunState Primary, Sidearm;
    public int Held, Wanted;          // 0 primary, 1 sidearm
    public int Ready;                 // the grenade in hand, from 1; 0 for none
    public int Spent;                 // one bit for each grenade already thrown
    public float ReadyTime, Recover;  // seconds since reaching for it, and left after a throw
    public bool Loose;                // let go early: throw as soon as it is ready
    public float Throw;               // how far the arm is: up to 0.5 while readying, on to 1 after letting go, 0 when not throwing
    public bool Thrown;               // the weapon is away because of a throw, or on its way back from one
    public int Last;                  // the grenade that motion is for, from 1
    public float Toss;                // how much of a toss from below that motion is, rather than a throw: 0 to 1, on its way while somebody makes up their mind

    /// <param name="grenade">Counted from 1.</param>
    public readonly bool Has(Kit kit, int grenade) => grenade > 0 && grenade <= kit.Grenades.Count && (Spent & 1 << grenade) == 0;
    /// <summary>The next grenade of this kind, from 1, or 0 when there is none left.</summary>
    public readonly int Next(Kit kit, string id)
    {
        for (int i = 1; i <= kit.Grenades.Count; i++) if (kit.Grenades[i - 1].Id == id && Has(kit, i)) return i;
        return 0;
    }

    public static Arms Fresh(Kit kit) => new()
    {
        Primary = GunState.Fresh(kit), Sidearm = kit.Sidearm is null ? default : GunState.Fresh(kit.Sidearm),
    };

    /// <summary>Fills the pouches again, grenades included. The magazine in the weapon stays as it is.</summary>
    public void Resupply(Kit kit)
    {
        Primary.Spare = GunState.Full(kit);
        if (kit.Sidearm is not null) Sidearm.Spare = GunState.Full(kit.Sidearm);
        Spent = 0;
    }

    public readonly GunState InHand => Held == 1 ? Sidearm : Primary;

    /// <param name="kit">The whole kit, with the primary in hand.</param>
    public static GunResult Step(ref Arms a, in Command c, in PlayerState p, Kit kit, IWorld world, float dt)
    {
        if (c.Weapon > 0) a.Wanted = c.Weapon == 2 && kit.Sidearm is not null ? 1 : 0;
        ref var g = ref a.Held == 1 ? ref a.Sidearm : ref a.Primary;
        var time = kit.Held(a.Held).Weapon.DrawTimeS;
        int thrown = 0;
        if (a.Recover > 0) a.Recover -= dt;
        else if (a.Ready == 0 && c.Grenade > 0 && a.Has(kit, c.Grenade) && g.Away < 0.5f)
        {
            // Reaching for a grenade drops a reload that has not finished.
            (a.Ready, a.ReadyTime, a.Loose, g.ReloadLeft) = (c.Grenade, 0, false, 0);
        }
        if (a.Ready > 0)
        {
            a.ReadyTime += dt;
            a.Loose |= c.Grenade != a.Ready;
            var stats = kit.Grenades[a.Ready - 1].Stats;
            if (a.Loose && a.ReadyTime >= stats.ReadyTimeS)
            {
                thrown = a.Ready;
                (a.Spent, a.Ready, a.Recover) = (a.Spent | 1 << thrown, 0, stats.RecoverTimeS);
            }
        }
        // An arm that is swinging already finishes what it started.
        if (a.Ready > 0) a.Toss = Movement.Approach(a.Toss, c.Aim ? 1 : 0, dt * 5);
        if (a.Ready > 0) (a.Last, a.Throw) = (a.Ready, 0.5f * Math.Clamp(a.ReadyTime / MathF.Max(kit.Grenades[a.Ready - 1].Stats.ReadyTimeS, 0.01f), 0.02f, 1));
        else a.Throw = a.Recover > 0 && a.Last > 0 ? 1 - 0.5f * Math.Clamp(a.Recover / MathF.Max(kit.Grenades[a.Last - 1].Stats.RecoverTimeS, 0.01f), 0, 1) : 0;
        if (a.Ready > 0 || a.Recover > 0) g.Away = Movement.Approach(g.Away, 1, dt / (time * PutAwayShare));
        else if (a.Wanted == a.Held) g.Away = Movement.Approach(g.Away, 0, dt / time);
        else
        {
            // Switching drops a reload that has not finished.
            g.ReloadLeft = 0;
            g.Away = Movement.Approach(g.Away, 1, dt / (time * PutAwayShare));
            if (g.Away >= 1)
            {
                ref var next = ref a.Wanted == 1 ? ref a.Sidearm : ref a.Primary;
                (next.Away, next.Aim, next.Lowered, next.Blocked, next.Time, next.TriggerHeld) = (1, 0, g.Lowered, g.Blocked, g.Time, g.TriggerHeld);
                (next.FreeAim, next.LastLook, next.Sway, next.Started, next.ReturnPitch, next.Cooldown) = (g.FreeAim, g.LastLook, g.Sway, g.Started, 0, 0);
                // The other one was never hung up for a throw.
                (a.Held, a.Thrown) = (a.Wanted, false);
                g = ref next;
            }
        }
        a.Thrown = a.Throw > 0 || a.Thrown && g.Away > 0 && a.Wanted == a.Held;
        var result = Gun.Step(ref g, c, p, kit.Held(a.Held), world, dt);
        if (thrown > 0)
        {
            result.Thrown = thrown;
            result.ThrowFrom = Grenade.Hand(Movement.Eye(p, kit.Movement, c.Yaw), c.Yaw, c.Pitch, world);
            result.ThrowVelocity = Grenade.Launch(kit.Grenades[thrown - 1].Stats, c.Yaw, c.Pitch, c.Aim, p.Velocity);
        }
        return result;
    }
}

/// <summary>What a gun tick asks the caller to do.</summary>
public struct GunResult
{
    public bool Fired, DryFired, ReloadStarted, ReloadDone;
    public Vector2 ViewKick;          // add to the player's yaw and pitch, radians
    public Vector3 Direction;         // where the round leaves, when Fired
    public int Thrown;                // the grenade that left the hand, from 1
    public Vector3 ThrowFrom, ThrowVelocity;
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

        g.Lowered = Movement.Approach(g.Lowered, p.Sprinting || p.Vault > 0 ? 1 : 0, dt / w.SprintOutTimeS);
        bool ready = g.Away <= 0 && g.Lowered < 0.05f && g.Blocked < 0.5f && g.ReloadLeft <= 0;
        // The sights start coming up while the weapon is still rising from a sprint, but it cannot fire yet.
        bool raising = c.Aim && g.Away < 0.3f && g.Lowered < 0.65f && g.Blocked < 0.5f && g.ReloadLeft <= 0;
        g.Aim = Movement.Approach(g.Aim, raising ? 1 : 0, dt / (raising ? w.AimTimeS * (1 + p.SlowAim) : w.AimOutTimeS));

        MoveFreeAim(ref g, c, w, dt);
        MoveSway(ref g, p, kit);

        g.Cooldown -= dt;
        if (g.ReloadLeft > 0 && (g.ReloadLeft -= dt) <= 0)
        {
            g.Rounds = g.Spare.Swap(g.Rounds);
            result.ReloadDone = true;
        }
        if (c.Reload && g.Away <= 0 && g.ReloadLeft <= 0 && g.Rounds < (int)w.MagazineRounds && g.Spare.Fullest > g.Rounds)
        {
            g.ReloadLeft = w.ReloadTimeS;
            result.ReloadStarted = true;
            ready = false;
        }
        g.Reload = g.ReloadLeft > 0 ? Math.Clamp(1 - g.ReloadLeft / w.ReloadTimeS, 0.004f, 1) : 0;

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
        var size = kit.Weapon.SwayDeg * Deg * tired * moving * steady * (1 + p.ExtraSway);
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
