using System.Numerics;

namespace Resurgency.Sim;

public enum Stance { Stand, Crouch, Prone }

/// <summary>One tick of what a player, or later a bot, wants to do.</summary>
public struct Command
{
    public float Forward, Right;      // -1 to 1
    public float Yaw, Pitch;          // radians; yaw 0 looks down -Z, positive pitch looks up
    public float Lean;                // -1 left, 1 right
    public Stance Stance;
    public bool Sprint, Jump, Aim, Fire, Reload;
    public int Weapon;                // 1 primary, 2 sidearm, 0 keeps what is in hand
    public int Grenade;               // which carried grenade is held ready, from 1; letting go throws it, gently with Aim
}

public struct PlayerState
{
    public Vector3 Position;          // centre of the feet
    public Vector3 Velocity;
    public Vector3 Wish;              // the velocity asked for this tick, which the body is on its way to
    public float Height;              // current body height, moves between stances
    public float Lean;                // -1 to 1 after walls are considered
    public float Stamina;             // 0 to 1
    public float RegenWait;
    public float SprintBlend;         // 0 run, 1 full sprint
    public float LandingPenalty;      // 1 just landed, 0 recovered
    public float Stride;              // walk cycle, radians; a foot lands at every multiple of pi
    public float FallSpeed;           // downward speed just before the last airborne move
    public float ExtraSway, SlowAim;  // from being shot at: 0 when calm, 1 for twice the sway or aiming time
    public bool Grounded, Sprinting, Winded, JumpHeld;
    public float Vault;               // 0, or how far over a wall: up to 1
    public Vector3 VaultFrom, VaultTo; // where it started and where it lands
    public Vector3 VaultAt;           // where the hand goes, on top of the wall by its near edge

    public static PlayerState Spawn(Vector3 at, MovementStats m) =>
        new() { Position = at, Height = m.StandHeight, Stamina = 1 };

    public readonly float Speed => new Vector2(Velocity.X, Velocity.Z).Length();
}

/// <summary>
/// The movement rules. Input asks for a velocity; acceleration and friction pull the player toward it.
/// Step has no hidden state, so client, server and tests all get the same answer.
/// </summary>
public static class Movement
{
    const float GroundProbe = 0.03f;
    const float HeadHalf = 0.13f;

    public static Vector3 Forward(float yaw) => new(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
    public static Vector3 Right(float yaw) => new(MathF.Cos(yaw), 0, -MathF.Sin(yaw));

    public static Vector3 Eye(in PlayerState s, MovementStats m, float yaw)
    {
        // The head swings on an arc, so it drops a little at full lean.
        var drop = m.LeanOffsetM * MathF.Tan(m.LeanDeg * MathF.PI / 360) * MathF.Abs(s.Lean);
        return s.Position + new Vector3(0, s.Height - m.EyeBelowTop - drop, 0) + Right(yaw) * (s.Lean * m.LeanOffsetM);
    }

    /// <summary>0 for no load, 1 at the heavy limit.</summary>
    public static float Load(MovementStats m, float carriedKg) => Math.Clamp(carriedKg / m.HeavyWeightKg, 0, 1);

    public static void Step(ref PlayerState s, in Command c, MovementStats m, float carriedKg, IWorld world, float dt)
    {
        var load = Load(m, carriedKg);
        if (s.Vault > 0) { GoOver(ref s, c, m, world, dt); return; }
        ChangeStance(ref s, c, m, world, dt);
        CheckGround(ref s, m, world);

        var forward = Math.Clamp(c.Forward, -1, 1);
        var right = Math.Clamp(c.Right, -1, 1);
        var wish = Forward(c.Yaw) * forward + Right(c.Yaw) * right;
        var amount = MathF.Min(1, wish.Length());
        if (amount > 0.001f) wish = Vector3.Normalize(wish);

        bool standing = s.Height > m.StandHeight - 0.05f && c.Stance == Stance.Stand;
        if (s.Stamina <= 0) s.Winded = true;
        if (s.Stamina >= 0.2f) s.Winded = false;
        s.Sprinting = c.Sprint && !c.Aim && forward > 0.5f && standing && s.Grounded && !s.Winded;
        s.SprintBlend = Approach(s.SprintBlend, s.Sprinting ? 1 : 0, dt / MathF.Max(m.SprintRampS, 0.001f));

        var top = TopSpeed(s, c, m) * (1 - m.HeavySpeedLoss * load);
        // Moving backward or sideways is slower; diagonals land in between.
        var direction = forward < 0 ? m.BackwardFactor : forward > 0 ? 1 : m.StrafeFactor;
        if (forward != 0 && right != 0) direction = (direction + m.StrafeFactor) / 2;
        s.LandingPenalty = Approach(s.LandingPenalty, 0, dt / m.LandingRecoverS);
        top *= direction * (1 - m.LandingSpeedLoss * s.LandingPenalty);
        var wanted = top * amount;
        s.Wish = wish * wanted;

        var flat = new Vector3(s.Velocity.X, 0, s.Velocity.Z);
        if (s.Grounded)
        {
            flat = Friction(flat, m, top, dt);
            flat = Accelerate(flat, wish, wanted, m.GroundAccel, dt);
        }
        else flat = Accelerate(flat, wish, wanted, m.GroundAccel * m.AirControl, dt);

        UseStamina(ref s, m, load, dt);
        s.Velocity = new(flat.X, s.Grounded ? 0 : s.Velocity.Y, flat.Z);

        if (c.Jump && !s.JumpHeld && s.Grounded && standing && forward >= 0 && s.Stamina >= m.VaultStaminaCost && Vault(ref s, c, m, world))
        {
            s.JumpHeld = true;
            GoOver(ref s, c, m, world, dt);
            return;
        }
        if (c.Jump && !s.JumpHeld && s.Grounded && standing && s.Stamina >= m.JumpStaminaCost)
        {
            s.Velocity.Y = MathF.Sqrt(2 * m.Gravity * m.JumpHeight);
            s.Grounded = false;
            s.Stamina -= m.JumpStaminaCost;
            s.RegenWait = m.StaminaRegenDelayS;
        }
        s.JumpHeld = c.Jump;

        if (s.Grounded) WalkMove(ref s, m, world, dt);
        else
        {
            s.Velocity.Y -= m.Gravity * dt / 2;
            s.FallSpeed = -s.Velocity.Y;
            Slide(ref s.Position, ref s.Velocity, s.Height, m, world, dt);
            s.Velocity.Y -= m.Gravity * dt / 2;
        }
        MoveLean(ref s, c, m, world, dt);
        if (s.Grounded) s.Stride = (s.Stride + StrideRate(s.Speed, Ahead(s.Velocity, c.Yaw)) * dt) % MathF.Tau;
    }

    /// <summary>Looks for a low wall close ahead with room over it and somewhere to come down, and starts over it.</summary>
    static bool Vault(ref PlayerState s, in Command c, MovementStats m, IWorld world)
    {
        if (!VaultFrom(s.Position, c.Yaw, m, world, out var to, out var at)) return false;
        (s.VaultFrom, s.VaultTo, s.VaultAt) = (s.Position, to, at);
        s.Vault = 1e-4f;
        s.Stamina -= m.VaultStaminaCost;
        s.RegenWait = m.StaminaRegenDelayS;
        return true;
    }

    /// <summary>Whether someone standing here and facing this way could go over or onto what is in front of them, where they would come down, and where their hand would go.</summary>
    public static bool VaultFrom(Vector3 from, float yaw, MovementStats m, IWorld world, out Vector3 to, out Vector3 at)
    {
        (to, at) = (default, default);
        if (m.VaultMaxHeight <= m.StepHeight) return false;
        var ahead = Forward(yaw);
        float half = m.HullHalfWidth, folded = m.CrouchHeight - 0.25f;
        // Something upright in the way, above what feet step onto.
        var face = world.SweepBox(from + new Vector3(0, m.StepHeight + 0.02f, 0), half, 0.1f, ahead * m.VaultReachM);
        if (!face.Hit || MathF.Abs(face.Normal.Y) > 0.3f || Vector3.Dot(face.Normal, ahead) > -0.7f) return false;
        float near = face.Travel.Length() + half;
        // Its top, a hand's width in from the edge.
        var over = from + ahead * (near + 0.1f) + new Vector3(0, m.VaultMaxHeight + 0.05f, 0);
        if (!world.Fits(over, 0.08f, 0.1f)) return false;
        var top = world.SweepBox(over, 0.08f, 0.1f, new(0, -m.VaultMaxHeight, 0));
        if (!top.Hit || top.Normal.Y < 0.9f) return false;
        float high = over.Y + top.Travel.Y, rise = high - from.Y;
        if (rise <= m.StepHeight || rise > m.VaultMaxHeight + 0.02f) return false;
        // Room to pass over it folded up, and the first place beyond it to come down.
        Vector3? onto = null, land = null;
        for (float far = near + half + 0.05f; far <= near + half + 0.05f + m.VaultMaxDepth && land is null; far += 0.15f)
        {
            var above = from + ahead * far + new Vector3(0, rise + 0.05f, 0);
            if (!world.Fits(above, half, folded)) break;
            var down = world.SweepBox(above, half, folded, new(0, -0.05f - m.VaultMaxDrop, 0));
            if (!down.Hit) { if (onto is not null) break; continue; }
            if (!Walkable(down.Normal, m)) continue;
            var ground = above + down.Travel;
            if (ground.Y < high - m.StepHeight)
            {
                land = ground;
                // A step clear of the wall, where there is room for one: hips follow the head over and need somewhere to come down.
                var further = world.SweepBox(above + ahead * 0.4f, half, folded, new(0, -0.05f - m.VaultMaxDrop, 0));
                if (world.Fits(above + ahead * 0.4f, half, folded) && further.Hit && Walkable(further.Normal, m) && MathF.Abs(further.Travel.Y - down.Travel.Y) < m.StepHeight) land = above + ahead * 0.4f + further.Travel;
            }
            else onto ??= ground;
        }
        if (!world.Fits(from + ahead * near + new Vector3(0, rise + 0.05f, 0), half, folded)) return false;
        if ((land ?? onto) is not { } down_) return false;
        (to, at) = (down_, from + ahead * (near + 0.1f) + new Vector3(0, rise, 0));
        return true;
    }

    /// <summary>How far the feet stay below the top of a wall on the way over it: the legs fold up and swing over beside the hand.</summary>
    public const float VaultTuck = 0.24f;

    /// <summary>
    /// Where someone is, this far through going over a wall. Half the time goes on getting up to it, with the head over the hand at the half,
    /// and half on coming down beyond it, so anyone who knows how far along it is knows what the body is doing.
    /// </summary>
    public static Vector3 VaultPath(Vector3 from, Vector3 to, Vector3 at, float share)
    {
        var flat = (to - from) with { Y = 0 };
        float all = MathF.Max(flat.Length(), 0.01f), peak = MathF.Max(at.Y - VaultTuck, MathF.Max(from.Y, to.Y));
        float crest = Math.Clamp(Vector3.Dot(at - from, flat) / all, 0.1f * all, 0.9f * all);
        // One smooth run through the three places, never going back.
        float first = crest * 2, second = (all - crest) * 2, through = MathF.Min(all, 3 * MathF.Min(first, second));
        float t = Math.Clamp(share, 0, 1) * 2, gone;
        if (t < 1) gone = Hermite(0, first * 0.8f, crest, through, t);
        else gone = Hermite(crest, through, all, second * 0.8f, t - 1);
        // The hips trail the head over, so the body stays up until they are clear.
        float y = t < 1.45f ? float.Lerp(from.Y, peak, Ease(t / 0.85f)) : float.Lerp(peak, to.Y, Ease((t - 1.45f) / 0.55f));
        return from + flat * (gone / all) + new Vector3(0, y - from.Y, 0);
    }

    /// <summary>From one place to another over half the time, arriving at a given speed (in distance over the whole time).</summary>
    static float Hermite(float a, float leave, float b, float arrive, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * leave / 2 + (-2 * t3 + 3 * t2) * b + (t3 - t2) * arrive / 2;
    }

    static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>Over a wall there is no steering and no stopping. The body folds up to clear it and unfolds to land.</summary>
    static void GoOver(ref PlayerState s, in Command c, MovementStats m, IWorld world, float dt)
    {
        float share = MathF.Min(1, s.Vault + dt / m.VaultTimeS);
        ChangeStance(ref s, c with { Stance = share < 0.55f ? Stance.Crouch : c.Stance }, m, world, dt);
        var to = VaultPath(s.VaultFrom, s.VaultTo, s.VaultAt, share);
        s.Velocity = (to - s.Position) / dt;
        s.Position = to;
        (s.Grounded, s.Sprinting, s.FallSpeed, s.Wish, s.JumpHeld) = (false, false, 0, s.Velocity with { Y = 0 }, c.Jump);
        s.SprintBlend = Approach(s.SprintBlend, 0, dt / MathF.Max(m.SprintRampS, 0.001f));
        s.Lean = Approach(s.Lean, 0, dt / m.LeanTimeS);
        s.Vault = share;
        if (share < 1) return;
        // Down on the far side, going on at a walk.
        var way = (s.VaultTo - s.VaultFrom) with { Y = 0 };
        (s.Vault, s.Grounded, s.LandingPenalty) = (0, true, MathF.Max(s.LandingPenalty, 0.5f));
        s.Velocity = Vector3.Normalize(way) * MathF.Min(m.RunSpeed * 0.6f, way.Length() / m.VaultTimeS);
    }

    /// <summary>How fast the walk cycle turns, radians a second. Steps get longer with speed.</summary>
    public static float StrideRate(float speed, float ahead = 1) => MathF.PI * speed / StepLength(speed, ahead);

    /// <summary>From one foot to the other, in metres. Nobody dares a long step sideways, and less so backward.</summary>
    /// <param name="ahead">1 going forward, 0 sideways, -1 backward.</param>
    public static float StepLength(float speed, float ahead = 1) => (0.45f + 0.25f * speed) * (0.85f + 0.15f * ahead);

    /// <summary>How far a movement goes where someone faces: 1 forward, 0 sideways, -1 backward.</summary>
    public static float Ahead(Vector3 velocity, float yaw)
    {
        var flat = velocity with { Y = 0 };
        return flat.LengthSquared() < 1e-6f ? 1 : Vector3.Dot(Vector3.Normalize(flat), Forward(yaw));
    }

    static float TopSpeed(in PlayerState s, in Command c, MovementStats m)
    {
        // Speed follows actual body height, so a stance change speeds up or slows down smoothly.
        var run = s.SprintBlend > 0 ? float.Lerp(m.RunSpeed, m.SprintSpeed, s.SprintBlend) : m.RunSpeed;
        var speed = s.Height >= m.CrouchHeight
            ? float.Lerp(m.CrouchSpeed, run, Ratio(MathF.Max(s.Height, CrouchTop(m)), CrouchTop(m), m.StandHeight))
            : float.Lerp(m.ProneSpeed, m.CrouchSpeed, Ratio(s.Height, m.ProneHeight, m.CrouchHeight));
        return c.Aim ? MathF.Min(speed, m.AimSpeed) : speed;
    }

    static Vector3 Friction(Vector3 v, MovementStats m, float top, float dt)
    {
        var speed = v.Length();
        if (speed < 0.01f) return Vector3.Zero;
        // Friction fades with speed but not below this floor, which is what ends a slide cleanly.
        var control = MathF.Max(speed, m.StopSpeedFraction * top);
        return v * (MathF.Max(0, speed - control * m.GroundFriction * dt) / speed);
    }

    static Vector3 Accelerate(Vector3 v, Vector3 wish, float wanted, float rate, float dt)
    {
        var missing = wanted - Vector3.Dot(v, wish);
        return missing <= 0 ? v : v + wish * MathF.Min(missing, rate * wanted * dt);
    }

    static void UseStamina(ref PlayerState s, MovementStats m, float load, float dt)
    {
        if (s.Sprinting && s.Speed > m.RunSpeed * 0.5f)
        {
            s.Stamina = MathF.Max(0, s.Stamina - dt / (m.SprintSeconds * (1 - m.HeavyStaminaLoss * load)));
            s.RegenWait = m.StaminaRegenDelayS;
        }
        else if ((s.RegenWait -= dt) <= 0) s.Stamina = MathF.Min(1, s.Stamina + dt / m.StaminaRegenS);
    }

    static float CrouchTop(MovementStats m) => MathF.Max(m.CrouchHeight, m.CrouchWalkHeight);

    /// <summary>Nobody walks on their haunches: people rise a little to walk crouched, as they pick up speed, and sink again as they stop.</summary>
    static float CrouchedAt(float speed, MovementStats m)
    {
        float t = Math.Clamp(speed / (0.8f * m.CrouchSpeed), 0, 1);
        return float.Lerp(m.CrouchHeight, CrouchTop(m), t * t * (3 - 2 * t));
    }

    static void ChangeStance(ref PlayerState s, in Command c, MovementStats m, IWorld world, float dt)
    {
        var target = c.Stance switch { Stance.Prone => m.ProneHeight, Stance.Crouch => s.Vault > 0 ? m.CrouchHeight : CrouchedAt(s.Speed, m), _ => m.StandHeight };
        if (s.Height == target) return;
        // stand<->crouch takes crouch_time; stand<->prone takes prone_time in total.
        var upper = m.StandHeight - m.CrouchHeight;
        var lower = m.CrouchHeight - m.ProneHeight;
        bool low = target < s.Height ? s.Height <= m.CrouchHeight + 1e-4f : s.Height < m.CrouchHeight - 1e-4f;
        var rate = low ? lower / MathF.Max(0.02f, m.ProneTimeS - m.CrouchTimeS) : upper / m.CrouchTimeS;
        var next = Approach(s.Height, target, rate * dt);
        if (next > s.Height && !world.Fits(s.Position + new Vector3(0, 0.02f, 0), m.HullHalfWidth, next)) return;
        s.Height = next;
    }

    static void CheckGround(ref PlayerState s, MovementStats m, IWorld world)
    {
        bool was = s.Grounded;
        s.Grounded = false;
        if (s.Velocity.Y > 0.1f) return;
        var down = world.SweepBox(s.Position, m.HullHalfWidth, s.Height, new(0, -GroundProbe, 0));
        if (!down.Hit || !Walkable(down.Normal, m)) return;
        s.Position += down.Travel;
        s.Grounded = true;
        if (!was && s.FallSpeed > m.LandingMinFallSpeed)
        {
            s.LandingPenalty = 1;
            s.Velocity *= 1 - m.LandingSpeedLoss;
        }
        s.FallSpeed = 0;
        s.Velocity.Y = 0;
    }

    static bool Walkable(Vector3 normal, MovementStats m) => normal.Y >= MathF.Cos(m.MaxSlopeDeg * MathF.PI / 180);

    /// <summary>Walks along the ground, trying both a straight path and one lifted over a step.</summary>
    static void WalkMove(ref PlayerState s, MovementStats m, IWorld world, float dt)
    {
        if (s.Speed < 0.001f) return;
        Vector3 lowPos = s.Position, lowVel = s.Velocity;
        bool blocked = Slide(ref lowPos, ref lowVel, s.Height, m, world, dt);
        if (blocked && m.StepHeight > 0)
        {
            var up = world.SweepBox(s.Position, m.HullHalfWidth, s.Height, new(0, m.StepHeight, 0)).Travel;
            Vector3 highPos = s.Position + up, highVel = s.Velocity;
            Slide(ref highPos, ref highVel, s.Height, m, world, dt);
            var down = world.SweepBox(highPos, m.HullHalfWidth, s.Height, new(0, -up.Y - GroundProbe, 0));
            if (down.Hit && Walkable(down.Normal, m) && Flat(highPos - s.Position) > Flat(lowPos - s.Position) + 1e-5f)
            {
                s.Position = highPos + down.Travel;
                s.Velocity = highVel with { Y = 0 };
                return;
            }
        }
        // Stick to the ground when walking down steps and slopes.
        var stick = world.SweepBox(lowPos, m.HullHalfWidth, s.Height, new(0, -m.StepHeight - GroundProbe, 0));
        if (stick.Hit && Walkable(stick.Normal, m)) lowPos += stick.Travel;
        s.Position = lowPos;
        s.Velocity = lowVel with { Y = 0 };
    }

    static float Flat(Vector3 v) => v.X * v.X + v.Z * v.Z;

    /// <summary>Moves and slides along whatever is hit. Returns true if anything was in the way.</summary>
    static bool Slide(ref Vector3 position, ref Vector3 velocity, float height, MovementStats m, IWorld world, float dt)
    {
        var left = velocity * dt;
        bool blocked = false;
        Vector3 first = default;
        for (int i = 0; i < 4 && left.LengthSquared() > 1e-10f; i++)
        {
            var sweep = world.SweepBox(position, m.HullHalfWidth, height, left);
            position += sweep.Travel;
            if (!sweep.Hit) break;
            blocked = true;
            left -= sweep.Travel;
            left = Clip(left, sweep.Normal);
            velocity = Clip(velocity, sweep.Normal);
            // In a corner, only movement along the crease is left.
            if (i > 0 && Vector3.Dot(left, first) < 0)
            {
                var crease = Vector3.Cross(first, sweep.Normal);
                if (crease.LengthSquared() < 1e-6f) { velocity = Vector3.Zero; break; }
                crease = Vector3.Normalize(crease);
                left = crease * Vector3.Dot(left, crease);
                velocity = crease * Vector3.Dot(velocity, crease);
            }
            first = sweep.Normal;
        }
        return blocked;
    }

    static Vector3 Clip(Vector3 v, Vector3 normal)
    {
        var into = Vector3.Dot(v, normal);
        return into < 0 ? v - normal * into : v;
    }

    static void MoveLean(ref PlayerState s, in Command c, MovementStats m, IWorld world, float dt)
    {
        var target = s.Sprinting || s.Height < m.CrouchHeight - 0.05f ? 0 : Math.Clamp(c.Lean, -1, 1);
        s.Lean = Approach(s.Lean, target, dt / m.LeanTimeS);
        if (s.Lean == 0 || m.LeanOffsetM <= 0) return;
        // Keep the head out of walls.
        var head = s.Position + new Vector3(0, s.Height - m.EyeBelowTop - HeadHalf, 0);
        var side = Right(c.Yaw) * (s.Lean * m.LeanOffsetM);
        var sweep = world.SweepBox(head, HeadHalf, HeadHalf * 2, side);
        if (sweep.Hit) s.Lean *= Math.Clamp(sweep.Travel.Length() / side.Length(), 0, 1);
    }

    public static float Approach(float from, float to, float by) =>
        from < to ? MathF.Min(to, from + by) : MathF.Max(to, from - by);

    static float Ratio(float v, float lo, float hi) => Math.Clamp((v - lo) / MathF.Max(hi - lo, 1e-4f), 0, 1);
}
