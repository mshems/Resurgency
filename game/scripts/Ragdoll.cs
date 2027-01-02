using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// A body going down: fourteen solid pieces with the weights and joints of a person, falling in the physics engine. For the first moments muscles still work:
/// somebody hit in the body staggers and goes down as in a recording (Fall.cs), as far as the world lets them, and is limp once on the ground.
/// Shot in the head, or in the air, they drop: legs give way rather than vanish, the trunk folds over the wound, arms come in or go out to the ground.
/// Only for drawing, nobody can hit it.
/// </summary>
public sealed partial class Ragdoll : Node
{
    const int Head = 0, Chest = 1, Belly = 2, Hips = 3, ArmR = 4, ForeR = 5, ArmL = 6, ForeL = 7, ThighR = 8, ShinR = 9, FootR = 10, ThighL = 11, ShinL = 12, FootL = 13, Pieces = 14;
    // Bodies touch the world and each other, and nothing in the game can touch them.
    const uint World = 1, Layer = 1 << 8;
    const float Settled = 6;
    // Which piece each hit box is part of, and what each piece hangs from.
    static readonly int[] Of = [Head, Chest, Belly, Hips, ArmR, ArmR, ForeR, ArmL, ArmL, ForeL, ThighR, ShinR, FootR, ThighL, ShinL, FootL];
    static readonly int[] From = [Chest, Belly, Hips, -1, Chest, ArmR, Chest, ArmL, Hips, ThighR, ShinR, Hips, ThighL, ShinL];
    static readonly float[] Mass = [5.5f, 22, 11, 14, 2.6f, 2, 2.6f, 2, 9, 4.2f, 1.4f, 9, 4.2f, 1.4f];
    // How hard each joint is to turn: about the inertia of what hangs from it.
    static readonly float[] Inertia = [0.09f, 0.7f, 0.9f, 0, 0.16f, 0.05f, 0.16f, 0.05f, 0.75f, 0.2f, 0.02f, 0.75f, 0.2f, 0.02f];
    // The most a joint's muscles manage, in newton metres.
    static readonly float[] Strong = [18, 120, 150, 0, 40, 25, 40, 25, 130, 110, 50, 130, 110, 50];

    readonly Rid[] _bodies = new Rid[Pieces], _joints = new Rid[Pieces];
    readonly PhysicsDirectBodyState3D[] _states = new PhysicsDirectBodyState3D[Pieces];
    readonly List<Shape3D> _shapes = [];
    readonly Transform3D[] _was = new Transform3D[Pieces], _at = new Transform3D[Pieces], _inPiece, _parts;
    readonly Quaternion[] _start = new Quaternion[Pieces], _fold = new Quaternion[Pieces];
    readonly bool[] _behind = new bool[Pieces];
    readonly World3D _world;
    readonly float _legs, _holds;
    float _lets;
    readonly bool _cut, _reaches;
    readonly int _weak;
    Rid _gun, _grip;
    /// <summary>Half the weapon's length, and for how long it has stood on its end.</summary>
    readonly float _gunHalf;
    float _stood;
    Transform3D _gunWas, _gunAt, _gunIn;
    float _time;
    bool _done;

    // Following a recording: which, how quickly, how much of it is left to follow, and the way the hips faced at the start.
    readonly Fall? _fall;
    readonly bool _mirrored;
    readonly float _pace, _from;
    readonly Quaternion _facing;
    readonly Vector3 _begin, _carried, _origin;
    // Where each joint is, in the piece it hangs from and in its own, and each piece's turn from the recorded one at the start.
    readonly Vector3[] _inFrom = new Vector3[Pieces], _inOwn = new Vector3[Pieces];
    readonly Quaternion[] _turns = new Quaternion[Pieces], _apart = new Quaternion[Pieces];
    readonly Transform3D[] _goal = new Transform3D[Pieces];
    readonly Quaternion _gunHeld;
    float _follow, _limp;
    bool _slack;
    static readonly int[] Trunk = [Chest, Belly, Hips];

    /// <param name="before">The same parts a moment earlier, so that swinging limbs keep swinging.</param>
    /// <param name="push">How the last hit moves the chest, in m/s.</param>
    /// <param name="zone">Where it hit.</param>
    /// <param name="twist">From -1 to 1, so that no two fall alike.</param>
    /// <param name="gun">The weapon's box in the world, and the box's half size.</param>
    public Ragdoll(World3D world, Part[] parts, Part[]? before, float moment, Vector3 velocity, Vector3 push, Zone zone, float twist, (Transform3D At, Vector3 Half) gun)
    {
        _world = world;
        float chance = Mathf.Abs(twist) % 0.1f * 10;
        _cut = zone == Zone.Head;
        _weak = twist > 0 ? 0 : 1;
        (_legs, _holds, _lets) = _cut ? (0.3f, 0.2f, 0.1f + 0.2f * chance) : (Mathf.Lerp(0.3f, 0.6f, chance), Mathf.Lerp(0.8f, 1.5f, chance), Mathf.Lerp(0.35f, 0.9f, 1 - chance));
        _parts = [.. parts.Select(Placed)];
        var pieces = Assemble(parts);
        _inPiece = [.. _parts.Select((p, i) => pieces[Of[i]].AffineInverse() * p)];
        var old = before is null ? null : Assemble(before);
        var ahead = -pieces[Chest].Basis.Z;
        var level = new Vector2(velocity.X, velocity.Z).Length();
        if (!_cut && level < 7.5f && pieces[Hips].Origin.Y - Mathf.Min(pieces[FootR].Origin.Y, pieces[FootL].Origin.Y) is > 0.3f and var tall && Mathf.Abs(velocity.Y) < 1.5f)
        {
            var front = -pieces[Hips].Basis.Z with { Y = 0 };
            _facing = new(Vector3.Up, Mathf.Atan2(-front.X, -front.Z));
            // The round comes at the way they look, not at their hips, which stand aside from it.
            var look = ahead with { Y = 0 };
            look = look.Normalized();
            (_fall, _mirrored) = Fall.For(new(push.Dot(look.Cross(Vector3.Up)), -push.Dot(look)), tall < 0.58f, level > 3, Mathf.Abs(twist) * 7.3f % 1);
            // Soon enough on the ground that nobody takes them for alive, and sooner at a run.
            _from = level > 3 ? 0.8f : Mathf.Lerp(0.25f, 0.55f, chance);
            _pace = Mathf.Clamp((_fall.Down - _from) / (level > 3 ? 0.7f : Mathf.Lerp(0.7f, 1.05f, 1 - chance)), 1, 1.8f);
            (_follow, _begin, _carried) = (1, pieces[Hips].Origin, velocity with { Y = 0 });
            // The hand keeps the weapon until the body is down.
            _lets = (_fall.Down - _from) / _pace * Mathf.Lerp(0.75f, 1.05f, chance);
            _origin = _fall.At(_from, _mirrored, _turns);
            for (int i = 0; i < Pieces; i++) _apart[i] = ((_facing * _turns[i]).Inverse() * pieces[i].Basis.GetRotationQuaternion()).Normalized();
            _gunHeld = (pieces[ForeR].Basis.GetRotationQuaternion().Inverse() * gun.At.Basis.GetRotationQuaternion()).Normalized();
        }
        _reaches = !_cut && (velocity + push * 0.6f).Dot(ahead) > 0.8f;
        for (int i = 0; i < Pieces; i++)
        {
            var body = _bodies[i] = PhysicsServer3D.BodyCreate();
            _was[i] = _at[i] = pieces[i];
            Vector3 going = velocity, spin = default;
            if (old is not null && moment > 0.001f)
            {
                going = velocity + ((pieces[i].Origin - old[i].Origin) / moment - velocity).LimitLength(4);
                var turn = (pieces[i].Basis * old[i].Basis.Transposed()).GetRotationQuaternion();
                spin = Turning(turn) / moment;
                spin = spin.LimitLength(9);
            }
            if (_fall is null) going += push * (i is Head ? _cut ? 0.8f : 0.6f : i is Chest or ArmL or ArmR ? _cut ? 0.1f : 0.5f : i is Belly ? _cut ? 0.05f : 0.35f : i is Hips ? 0.2f : 0.1f);
            else going += push * (i is Head or Chest ? 0.35f : 0.1f);
            if (_fall is null && i is Chest or Belly) spin += Vector3.Up * (twist * 1.6f);
            // Knees unlock, one before the other.
            if (_fall is null && i >= ThighR && i is not (FootR or FootL) && pieces[Hips].Origin.Y - pieces[i >= ThighL ? FootL : FootR].Origin.Y > 0.6f)
                spin += pieces[Hips].Basis.X * ((i is ThighR or ThighL ? 2.4f : -2.8f) * ((i >= ThighL ? 1 : 0) == _weak ? 1 : 0.6f) * (_cut ? 1.3f : 1));
            Make(body, Mass[i], pieces[i], going, spin, 0.75f);
            AddShapes(i, body, parts);
        }
        for (int i = 0; i < Pieces; i++) if (From[i] >= 0) Join(i, pieces);
        // Neighbours overlap at the joint.
        for (int i = 0; i < Pieces; i++)
            for (int k = 0; k < i; k++)
                if (From[i] == k || From[k] == i || From[i] >= 0 && From[i] == From[k] && i is not (ThighL or ThighR) || Near(i, k)) { PhysicsServer3D.BodyAddCollisionException(_bodies[i], _bodies[k]); PhysicsServer3D.BodyAddCollisionException(_bodies[k], _bodies[i]); }

        _gun = PhysicsServer3D.BodyCreate();
        (_gunWas, _gunAt, _gunIn) = (gun.At, gun.At, gun.At);
        _gunHalf = gun.Half.Z;
        Make(_gun, 3.6f, gun.At, velocity + push * 0.4f, default, 0.5f);
        var box = new BoxShape3D { Size = gun.Half * 2 };
        _shapes.Add(box);
        PhysicsServer3D.BodyAddShape(_gun, box.GetRid());
        PhysicsServer3D.BodySetCollisionMask(_gun, World);
        PhysicsServer3D.BodySetCollisionLayer(_gun, 0);
        var hand = pieces[ForeR] * new Vector3(0, -0.14f, 0);
        PhysicsServer3D.JointMakePin(_grip = PhysicsServer3D.JointCreate(), _bodies[ForeR], pieces[ForeR].AffineInverse() * hand, _gun, gun.At.AffineInverse() * hand);

        for (int i = 0; i < Pieces; i++)
        {
            if (From[i] < 0) continue;
            _start[i] = Between(pieces, i);
            _fold[i] = Folded(i, twist, chance);
        }
        for (int i = ArmR; i < Pieces; i++) if (Blocked(pieces[i].Origin)) { _behind[i] = true; PhysicsServer3D.BodySetCollisionMask(_bodies[i], 0); }
    }

    static bool Near(int a, int b) => (a, b) is (Hips, Chest) or (Chest, Hips) or (ShinR, FootR) or (ShinL, FootL) or (ArmR or ArmL, Belly) or (Belly, ArmR or ArmL) or (Head, ArmR or ArmL) or (ArmR or ArmL, Head) or (ThighR or ThighL, Belly);

    void Make(Rid body, float mass, Transform3D at, Vector3 going, Vector3 spin, float friction)
    {
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodySetSpace(body, _world.Space);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Mass, mass);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Friction, friction);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDamp, 0.05f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDamp, 0.4f);
        PhysicsServer3D.BodySetCollisionLayer(body, Layer);
        PhysicsServer3D.BodySetCollisionMask(body, World | Layer);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, at);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, going);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, spin);
    }

    static Transform3D Placed(Part p) => new(new Basis(new Quaternion(p.Turn.X, p.Turn.Y, p.Turn.Z, p.Turn.W).Normalized()), p.Centre.G());

    /// <summary>Where the pieces are. An arm or leg points down its Y axis, and its elbow or knee turns about X.</summary>
    static Transform3D[] Assemble(Part[] parts)
    {
        var at = parts.Select(Placed).ToArray();
        var pieces = new Transform3D[Pieces];
        for (int i = 0; i <= Hips; i++) pieces[i] = at[i];
        Vector3 End(int part, int way) => at[part].Origin + at[part].Basis.Y * (way * (parts[part].Half.Y - 0.02f));
        for (int side = 0; side < 2; side++)
        {
            int arm = 4 + side * 3, leg = 10 + side * 3;
            Limb(ArmR + side * 2, End(arm, 1), End(arm + 1, -1), End(arm + 2, -1), at[1].Basis.X, 1);
            Limb(ThighR + side * 3, End(leg, 1), End(leg, -1), End(leg + 1, -1), at[leg].Basis.X, -1);
            pieces[FootR + side * 3] = at[leg + 2];
        }
        return pieces;

        void Limb(int piece, Vector3 top, Vector3 joint, Vector3 end, Vector3 across, float way)
        {
            Vector3 upper = (joint - top).Normalized(), lower = (end - joint).Normalized();
            var axis = upper.Cross(lower) * way;
            // A straight limb says nothing about which way it bends.
            axis = across.Lerp(axis.Normalized(), Mathf.Clamp(axis.Length() * 6 - 0.3f, 0, 1));
            Transform3D Along(Vector3 from, Vector3 to, Vector3 dir)
            {
                var x = (axis - dir * axis.Dot(dir)).Normalized();
                return new(new Basis(x, -dir, x.Cross(-dir)), (from + to) / 2);
            }
            (pieces[piece], pieces[piece + 1]) = (Along(top, joint, upper), Along(joint, end, lower));
        }
    }

    void AddShapes(int piece, Rid body, Part[] parts)
    {
        void Add(Shape3D shape, Vector3 at = default)
        {
            _shapes.Add(shape);
            PhysicsServer3D.BodyAddShape(body, shape.GetRid(), new(Basis.Identity, at));
        }
        void Round(float radius, float length) => Add(new CapsuleShape3D { Radius = radius, Height = length + radius });
        switch (piece)
        {
            case Head: Add(new SphereShape3D { Radius = 0.115f }, new(0, 0.01f, 0)); break;
            case Chest: Add(new BoxShape3D { Size = new(0.34f, 0.32f, 0.27f) }); break;
            case Belly: Add(new BoxShape3D { Size = new(0.3f, 0.2f, 0.23f) }); break;
            case Hips: Add(new BoxShape3D { Size = new(0.32f, 0.16f, 0.22f) }); break;
            case ArmR or ArmL: Round(0.05f, 0.24f); break;
            case ForeR or ForeL: Round(0.042f, 0.3f); break;
            case ThighR or ThighL: Round(0.075f, 0.36f); break;
            case ShinR or ShinL: Round(0.055f, 0.36f); break;
            default: Add(new BoxShape3D { Size = parts[12].Half.G() * 2 }); break;
        }
    }

    static Quaternion About(Vector3 axis, float angle) => new(axis, angle);
    static Quaternion Bend(float angle) => new(Vector3.Right, angle);

    /// <summary>A piece's turn from what it hangs from, in the middle of all the joint allows.</summary>
    static Quaternion Middle(int piece)
    {
        float side = piece is ArmR or ThighR ? 1 : -1;
        return piece switch
        {
            Head => Bend(-0.1f),
            Chest or Belly => Bend(-0.2f),
            ArmR or ArmL => About(Vector3.Back, side * 0.55f) * Bend(0.75f),
            ThighR or ThighL => About(Vector3.Back, side * 0.2f) * Bend(0.75f),
            _ => Bend(-0.3f),
        };
    }

    /// <summary>Frames for the joints: turning about X, or swinging round Y.</summary>
    static readonly Basis Frame = new(Vector3.Up, Vector3.Back, Vector3.Right);

    void Join(int i, Transform3D[] pieces)
    {
        int from = From[i];
        Transform3D a = pieces[from], b = pieces[i];
        var at = i switch
        {
            Head => a * new Vector3(0, 0.17f, 0.01f),
            Chest => (a * new Vector3(0, 0.11f, 0) + b * new Vector3(0, -0.17f, 0)) / 2,
            Belly => (a * new Vector3(0, 0.06f, 0) + b * new Vector3(0, -0.12f, 0)) / 2,
            ArmR or ArmL => b * new Vector3(0, 0.14f, 0),
            ForeR or ForeL => b * new Vector3(0, 0.14f, 0),
            ThighR or ThighL or ShinR or ShinL => b * new Vector3(0, 0.197f, 0),
            _ => a * new Vector3(0, -0.197f, 0),
        };
        Vector3 inA = a.AffineInverse() * at, inB = b.AffineInverse() * at;
        (_inFrom[i], _inOwn[i]) = (inA, inB);
        var joint = _joints[i] = PhysicsServer3D.JointCreate();
        if (i is ForeR or ForeL or ShinR or ShinL)
        {
            PhysicsServer3D.JointMakeHinge(joint, _bodies[from], new(Frame, inA), _bodies[i], new(Frame, inB));
            return;
        }
        PhysicsServer3D.JointMakeConeTwist(joint, _bodies[from], new(new Basis(Middle(i)) * Frame, inA), _bodies[i], new(Frame, inB));
        var (swing, twist) = i switch
        {
            Head => (0.75f, 0.9f), Chest or Belly => (0.42f, 0.35f), ArmR or ArmL => (1.45f, 1), ThighR or ThighL => (1.15f, 0.5f), _ => (0.55f, 0.25f),
        };
        // Nothing snaps into place at the start.
        var off = Middle(i).Inverse() * Between(pieces, i);
        var tipped = (off * Vector3.Up).AngleTo(Vector3.Up);
        var spun = 2 * Mathf.Abs(Mathf.Atan2(off.Y, Mathf.Abs(off.W)));
        PhysicsServer3D.ConeTwistJointSetParam(joint, PhysicsServer3D.ConeTwistJointParam.SwingSpan, Mathf.Max(swing, tipped + 0.05f));
        PhysicsServer3D.ConeTwistJointSetParam(joint, PhysicsServer3D.ConeTwistJointParam.TwistSpan, Mathf.Max(twist, spun + 0.05f));
    }

    static Quaternion Between(Transform3D[] pieces, int i) => (pieces[From[i]].Basis.GetRotationQuaternion().Inverse() * pieces[i].Basis.GetRotationQuaternion()).Normalized();

    /// <summary>What the muscles pull each joint toward as the body goes down.</summary>
    Quaternion Folded(int i, float twist, float chance)
    {
        int side = i is ArmR or ForeR or ThighR or ShinR or FootR ? 0 : 1;
        bool weak = side == _weak;
        float way = side == 0 ? 1 : -1;
        return i switch
        {
            Head => Bend(-0.45f) * About(Vector3.Up, twist * 0.5f),
            Chest or Belly => Bend(_reaches ? -0.12f : -0.32f) * About(Vector3.Back, twist * 0.16f),
            // Falling forward the arms go out to the ground. Otherwise one hand goes to the wound, and the other follows.
            ArmR or ArmL => _reaches ? About(Vector3.Back, way * 0.35f) * Bend(1.5f) : About(Vector3.Up, way * (weak ? 0.7f : 0.3f)) * Bend(weak ? 0.45f : 0.7f),
            ForeR or ForeL => Bend(_reaches ? 0.7f : weak ? 1.75f : 1.3f),
            // Knees go forward and the seat drops between the heels.
            ThighR or ThighL => About(Vector3.Back, way * 0.12f) * Bend(weak ? 1.2f + 0.3f * chance : 0.85f),
            ShinR or ShinL => Bend(weak ? -2.1f : -1.75f),
            _ => Bend(-0.2f),
        };
    }

    /// <summary>How a limp body lies: nearly straight.</summary>
    static Quaternion Flat(int i) => i is ThighR or ThighL ? About(Vector3.Back, i == ThighR ? 0.2f : -0.2f) * Bend(0.25f) : Bend(-0.05f);

    static Vector3 Turning(Quaternion q)
    {
        if (q.W < 0) q = -q;
        var v = new Vector3(q.X, q.Y, q.Z);
        float s = v.Length();
        return s < 1e-5f ? v * 2 : v * (2 * Mathf.Atan2(s, q.W) / s);
    }

    bool Blocked(Vector3 to) { using var hit = Look(_world.DirectSpaceState, _at[Chest].Origin, to); return hit.Count > 0; }

    public static Godot.Collections.Dictionary Look(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to)
    {
        using var query = PhysicsRayQueryParameters3D.Create(from, to, World);
        return space.IntersectRay(query);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_done) return;
        float dt = (float)delta;
        bool still = _time > 1.5f && _follow <= 0;
        for (int i = 0; i < Pieces; i++)
        {
            var s = _states[i] ??= PhysicsServer3D.BodyGetDirectState(_bodies[i]);
            (_was[i], _at[i]) = (_at[i], s.Transform);
            still &= s.Sleeping || s.LinearVelocity.LengthSquared() < 0.0004f;
            if (_behind[i] && !Blocked(_at[i].Origin)) { _behind[i] = false; PhysicsServer3D.BodySetCollisionMask(_bodies[i], World | Layer); }
        }
        (_gunWas, _gunAt) = (_gunAt, PhysicsServer3D.BodyGetState(_gun, PhysicsServer3D.BodyState.Transform).AsTransform3D());
        // A weapon that would be left standing on its end slips out of the hand and goes over.
        var along = _gunAt.Basis.Z.Normalized();
        bool stands = Mathf.Abs(along.Y) > 0.7f && _gunAt.Origin.Y - Mathf.Min(_at[FootR].Origin.Y, _at[FootL].Origin.Y) < _gunHalf * Mathf.Abs(along.Y) + 0.13f;
        if (stands && _time > 0.3f) _stood += dt;
        if (_stood > 0.1f && Mathf.Abs(along.Y) > 0.35f)
        {
            _lets = Mathf.Min(_lets, _time);
            var upward = along.Y > 0 ? along : -along;
            var lean = upward with { Y = 0 };
            if (lean.Length() < 0.05f) lean = _at[Hips].Basis.X with { Y = 0 };
            var gun = PhysicsServer3D.BodyGetDirectState(_gun);
            gun.AngularVelocity += Vector3.Up.Cross(lean.Normalized()) * (9 * dt);
        }
        if (_grip != default && _time >= _lets) { PhysicsServer3D.FreeRid(_grip); _grip = default; }
        if (_follow > 0) Guide(dt);
        Muscles();
        // Nobody stays propped on their knees or sitting up: what still stands goes over to one side.
        float lowest = Mathf.Min(_at[FootR].Origin.Y, _at[FootL].Origin.Y), high = Mathf.Max(_at[Hips].Origin.Y, _at[Chest].Origin.Y) - lowest;
        if (_follow > 0) _limp = _time;
        if (_time - _limp is > 0.7f and < 3.5f && high > 0.26f)
        {
            var over = (_at[Hips].Basis.X with { Y = 0 }).Normalized() * (_weak == 0 ? 1 : -1) * Mathf.Min(1, (_time - _limp - 0.7f) * 2);
            _states[Hips].ApplyCentralForce(over * 75);
            _states[Chest].ApplyCentralForce(over * 60);
        }
        // Nor folded up like a tent: limbs slide out and the seat comes down.
        if (_fall is not null && _follow <= 0 && !_slack)
        {
            _slack = true;
            for (int i = ArmR; i < Pieces; i++) PhysicsServer3D.BodySetParam(_bodies[i], PhysicsServer3D.BodyParameter.Friction, 0.25f);
        }
        if (_slack && _time - _limp < 2.5f) foreach (int i in Trunk)
            if (_at[i].Origin.Y - lowest > 0.2f) _states[i].ApplyCentralForce(Vector3.Down * (Mass[i] * 8));
        _time += dt;
        if (still && _time - _limp > 1 && _time > 2 || _time > Settled) { Release(); (_done, _gunWas) = (true, _gunAt); _at.CopyTo(_was, 0); }
    }

    /// <summary>
    /// Pulls every piece toward where it is in the recording, on this body and from where this one began. The pull has a limit, so walls, crates and steps still stop it,
    /// and a body held back by one falls by itself from there.
    /// </summary>
    void Guide(float dt)
    {
        float t = _time + dt, near = 1 - Mathf.SmoothStep(0, 0.32f, t);
        var went = _facing * (_fall!.At(_from + t * _pace, _mirrored, _turns) - _origin);
        // Somebody walking takes a little while to stop.
        went += _carried * (0.4f * (1 - Mathf.Exp(-t / 0.4f)));
        for (int i = 0; i < Pieces; i++) _turns[i] = (_facing * _turns[i] * Quaternion.Identity.Slerp(_apart[i], near)).Normalized();
        _goal[Hips] = new(new(_turns[Hips]), _begin + went);
        foreach (int i in Outward)
        {
            var turn = new Basis(_turns[i]);
            _goal[i] = new(turn, _goal[From[i]] * _inFrom[i] - turn * _inOwn[i]);
        }
        float off = _goal[Hips].Origin.DistanceTo(_at[Hips].Origin);
        bool down = _from + t * _pace > _fall.Down;
        if (down || off > 0.4f) _follow = Mathf.Max(0, _follow - dt / (down ? 0.15f : 0.12f));
        for (int i = 0; i < Pieces; i++)
        {
            var s = _states[i];
            _last[i] = _goal[i].Origin;
            // Legs that fly up as the recorded body lands look wrong on one that goes limp.
            if (down && i >= ThighR) { (s.LinearVelocity, s.AngularVelocity) = (s.LinearVelocity * 0.85f, s.AngularVelocity * 0.8f); continue; }
            // As fast as it takes to be there in a few steps, and no harder than a body could.
            var wanted = (_goal[i].Origin - _at[i].Origin) * 14 + Going(i, dt);
            var pull = ((wanted - s.LinearVelocity) * (0.45f / dt)).LimitLength(70) + Vector3.Up * 9.8f;
            s.ApplyCentralForce(pull * (Mass[i] * _follow));
            var turn = _turns[i] * _at[i].Basis.GetRotationQuaternion().Inverse();
            s.AngularVelocity = s.AngularVelocity.Lerp((Turning(turn.Normalized()) * 14).LimitLength(12), 0.45f * _follow);
        }
        if (_grip == default) return;
        var gun = PhysicsServer3D.BodyGetDirectState(_gun);
        var held = _at[ForeR].Basis.GetRotationQuaternion() * _gunHeld * gun.Transform.Basis.GetRotationQuaternion().Inverse();
        gun.AngularVelocity = gun.AngularVelocity.Lerp((Turning(held.Normalized()) * 12).LimitLength(10), 0.35f * _follow);
    }

    // Pieces after the ones they hang from.
    static readonly int[] Outward = [Belly, Chest, Head, ArmR, ForeR, ArmL, ForeL, ThighR, ShinR, FootR, ThighL, ShinL, FootL];
    readonly Vector3[] _last = new Vector3[Pieces];

    Vector3 Going(int i, float dt) => _time == 0 ? _carried : ((_goal[i].Origin - _last[i]) / dt).LimitLength(7);

    void Muscles()
    {
        // On the ground what is left of it goes quickly.
        float awake = _fall is null ? Mathf.Clamp(1 - _time / _holds, 0, 1) : 0, going = Mathf.SmoothStep(0, 1, Mathf.Clamp(_time / (_cut ? 0.1f : 0.25f), 0, 1));
        for (int i = 0; i < Pieces; i++)
        {
            int from = From[i];
            if (from < 0) continue;
            PhysicsDirectBodyState3D a = _states[from], b = _states[i];
            Quaternion ta = _at[from].Basis.GetRotationQuaternion(), tb = _at[i].Basis.GetRotationQuaternion();
            var now = (ta.Inverse() * tb).Normalized();
            var target = _slack ? Flat(i) : _start[i].Slerp(_fold[i], going);
            bool leg = i >= ThighR;
            float tone = _fall is not null ? _slack && i is (Chest or Belly or ThighR or ThighL) ? 0.5f * Mathf.Clamp(1 - (_time - _limp), 0, 1) : 0 : leg ? Mathf.Clamp(1 - _time / (_legs * ((i >= ThighL ? 1 : 0) == _weak ? 0.6f : 1.4f)), 0, 1) : awake;
            // Limp is not loose: flesh and tendons always slow a joint a little.
            float pull = 90 * tone + (leg ? 6 : 4) * awake, slow = 3.5f + 12 * tone;
            var off = tb * Turning((now.Inverse() * target).Normalized());
            var torque = (off * pull - (b.AngularVelocity - a.AngularVelocity) * slow) * Inertia[i];
            torque = torque.LimitLength(Strong[i]);
            // Elbows and knees bend one way, and only so far.
            if (i is ForeR or ForeL or ShinR or ShinL)
            {
                float bent = 2 * Mathf.Atan2(now.X, now.W);
                bent = Mathf.Wrap(bent, -Mathf.Pi, Mathf.Pi);
                var (least, most) = i is ForeR or ForeL ? (0.08f, 2.45f) : (-2.4f, -0.04f);
                float over = bent < least ? least - bent : bent > most ? most - bent : 0;
                if (over != 0) torque += tb * Vector3.Right * ((over * 400 - (b.AngularVelocity - a.AngularVelocity).Dot(tb * Vector3.Right) * 14) * Inertia[i]);
            }
            // Thighs do not spread or cross far.
            if (i is ThighR or ThighL)
            {
                float side = i == ThighR ? 1 : -1, wide = (now * Vector3.Down).X * side;
                float over = wide > 0.6f ? 0.6f - wide : wide < -0.2f ? -0.2f - wide : 0;
                if (over != 0) torque += ta * Vector3.Back * (side * over * 250 * Inertia[i]);
            }
            if (torque.LengthSquared() < 1e-6f || _time - _limp > 3) continue;
            b.ApplyTorque(torque);
            a.ApplyTorque(-torque);
        }
    }

    /// <summary>Where every hit box is drawn now, and the weapon.</summary>
    public (Transform3D[] Parts, Transform3D Gun) Fallen()
    {
        float t = _done ? 1 : (float)Engine.GetPhysicsInterpolationFraction();
        for (int i = 0; i < _parts.Length; i++) _parts[i] = _was[Of[i]].InterpolateWith(_at[Of[i]], t) * _inPiece[i];
        return (_parts, _gunWas.InterpolateWith(_gunAt, t));
    }

    void Release()
    {
        foreach (var joint in _joints) if (joint != default) PhysicsServer3D.FreeRid(joint);
        if (_grip != default) PhysicsServer3D.FreeRid(_grip);
        foreach (var body in _bodies) PhysicsServer3D.FreeRid(body);
        PhysicsServer3D.FreeRid(_gun);
        Array.Clear(_joints);
        Array.Clear(_states);
        _grip = default;
        _shapes.Clear();
    }

    public override void _ExitTree() { if (!_done) Release(); _done = true; }
}
