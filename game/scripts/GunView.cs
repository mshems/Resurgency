using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>A value that is pushed around and settles back to zero, for weight and recoil.</summary>
public struct Spring(float speed, float damping)
{
    public Vector3 At, Going;

    /// <summary>Push so that it moves about this far before coming back.</summary>
    public void Push(Vector3 distance) => Going += distance * speed * 2.2f;

    public void Step(float dt)
    {
        for (float left = Mathf.Min(dt, 0.1f); left > 0; left -= 0.004f)
        {
            float t = Mathf.Min(left, 0.004f);
            Going += (-At * speed * speed - Going * 2 * damping * speed) * t;
            At += Going * t;
        }
    }
}

/// <summary>
/// The weapon and arms on screen. Every movement here is visual only: timing comes from the simulation and nothing changes where rounds go.
/// The sights sit exactly on this node's -Z axis, so when aimed they show where the round goes.
/// </summary>
public partial class GunView : Node3D
{
    static readonly Color Glove = new("a48a66");
    static readonly Vector3 Hip = new(0.13f, -0.125f, -0.39f), Sights = new(0, 0, -0.27f), ShortHip = new(0.1f, -0.12f, -0.46f), ShortSights = new(0, 0, -0.44f);
    const float UpperArm = 0.3f, LowerArm = 0.27f;
    readonly Node3D _gun = new();
    readonly Node3D[] _arms = new Node3D[6];
    GunModel _model = null!;
    OmniLight3D _light = null!;
    Vector2 _lag, _lastLook;
    Spring _back = new(34, 0.75f), _twist = new(26, 0.6f), _weight = new(15, 0.6f);
    float _flashLeft, _lower, _height, _fall, _reload, _bolt, _time, _side;
    bool _empty, _grounded = true;

    GrenadeStats? _held;
    MeshInstance3D? _grenade;
    float _reach, _swing;

    /// <summary>The grenade held ready, or null. Going back to null swings the arm.</summary>
    public GrenadeStats? Holding
    {
        set
        {
            if (value == _held) return;
            if (value is not null)
            {
                _grenade?.QueueFree();
                AddChild(_grenade = Thrown.Model(value));
                _reach = 0;
            }
            else { _swing = 1; if (_grenade is not null) _grenade.Visible = false; }
            _held = value;
        }
    }

    /// <summary>Named sounds that belong to a moment in an animation.</summary>
    public event Action<string>? Cue;

    public override void _Ready()
    {
        AddChild(_gun);
        _light = new OmniLight3D { LightColor = new("ffd08a"), OmniRange = 7, Visible = false };
        AddChild(_light);
    }

    public void Rebuild(Kit kit, Color cloth)
    {
        _light.Visible = false;
        (_empty, _reload, _flashLeft) = (false, 0, 0);
        foreach (var child in _gun.GetChildren()) { _gun.RemoveChild(child); child.QueueFree(); }
        _gun.AddChild(_model = new GunModel(kit));
        _light.Position = new(0.1f, -0.05f, _model.Muzzle - 0.5f);
        for (int i = 0; i < 6; i++)
        {
            _arms[i]?.QueueFree();
            if (Style.Now is { } style) { AddChild(_arms[i] = People.Sleeve(i, cloth, style)); continue; }
            // Upper arm, forearm and glove, right then left.
            var size = (i % 3) switch { 0 => new Vector3(0.085f, UpperArm, 0.09f), 1 => new(0.066f, LowerArm, 0.07f), _ => new(0.062f, 0.055f, 0.09f) };
            AddChild(_arms[i] = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = size }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = i % 3 == 2 ? Glove : cloth.Darkened(0.3f), Roughness = 0.9f },
            });
        }
    }

    /// <summary>Where the weapon is in the world.</summary>
    public Transform3D Gun => _gun.GlobalTransform;

    public void Fired(Kit kit)
    {
        var r = kit.Weapon.Recoil;
        _side = -_side + (_side >= 0 ? -0.6f : 0.6f);
        _back.Push(new(0, 0, r.KickBackM));
        _twist.Push(new(0.05f * r.PitchDeg, 0.03f * r.YawDeg * _side, 0.06f * _side));
        _bolt = 1;
        _flashLeft = kit.Weapon.Loudness < 0.6f ? 0 : 0.03f;
    }

    /// <summary>Clears motion left over from the last life.</summary>
    public void Settle(in PlayerState p)
    {
        (_back.At, _back.Going, _twist.At, _twist.Going, _weight.At, _weight.Going) = (default, default, default, default, default, default);
        (_height, _reload, _lag, _grounded, _fall) = (p.Height, 0, default, true, 0);
        // The weapon comes up into view.
        _weight.At = new(0, -0.12f, 0);
    }

    static float Ease(float t) { t = Mathf.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    static float Between(float t, float from, float to) => Ease((t - from) / (to - from));
    static float During(float t, float up, float held, float down, float end) => Between(t, up, held) * (1 - Between(t, down, end));

    public void Show(in GunState g, in PlayerState p, Kit kit, Vector2 look, float dt)
    {
        var w = kit.Weapon;
        var m = kit.Movement;
        bool small = w.Look.Shape == Shape.Pistol;
        _time += dt;
        float heavy = w.WeightKg / 3.5f;
        var turn = look - _lastLook;
        _lastLook = look;
        // Heavier guns trail further behind the view.
        _lag = (_lag - turn * 0.1f * heavy).LimitLength(0.05f) * Mathf.Exp(-dt * 11);
        _lower = Mathf.Lerp(_lower, Ease(g.Lowered), 1 - Mathf.Exp(-dt * 30));
        _bolt = Mathf.Max(0, _bolt - dt * 16);

        // Free aim and sway turn the whole gun around the eye, which is where rounds are aimed from.
        Rotation = new(g.FreeAim.Y + g.Sway.Y, g.FreeAim.X + g.Sway.X, 0);

        // Weight: changing stance, jumping and landing push the gun, and it settles.
        if (dt > 0)
        {
            var sinking = Mathf.Clamp((p.Height - _height) / dt, -5, 5);
            _height = p.Height;
            _weight.Going += new Vector3(sinking * 0.02f, -sinking * 0.11f, Mathf.Abs(sinking) * 0.03f) * (heavy * dt * 15);
        }
        if (p.Grounded && !_grounded) _weight.Push(new Vector3(0.006f, -0.014f, 0) * Mathf.Min(_fall, 8) * heavy);
        if (!p.Grounded && _grounded && p.Velocity.Y > 1) _weight.Push(new(0, -0.035f, 0.01f));
        (_grounded, _fall) = (p.Grounded, -p.Velocity.Y);
        _back.Step(dt);
        _twist.Step(dt);
        _weight.Step(dt);

        float aim = Ease(g.Aim), loose = 1 - aim * 0.92f;
        // The walk: down on each step, across once per pair. Running swings the whole weapon.
        float pace = p.Grounded ? Mathf.Min(1.3f, p.Speed / m.RunSpeed) : 0, beat = Mathf.Sin(p.Stride), fall = Mathf.Abs(Mathf.Cos(p.Stride));
        var bob = new Vector3(beat * (0.011f + 0.03f * _lower), -fall * (0.011f + 0.018f * _lower), beat * beat * 0.012f * _lower) * pace * loose;
        var breath = new Vector3(Mathf.Sin(_time * 0.9f) * 0.0012f, Mathf.Sin(_time * 1.7f) * 0.0022f, 0) * loose;
        var across = p.Velocity.X * Mathf.Cos(look.X) - p.Velocity.Z * Mathf.Sin(look.X);

        float reload = g.Reload;
        float raise = During(reload, 0, 0.13f, 0.84f, 0.99f);
        PlayReload(reload, g.Rounds);

        _gun.Position = (small ? ShortHip : Hip).Lerp(small ? ShortSights : Sights, aim) + bob + breath + _weight.At * loose
            + new Vector3(_lag.X * loose * 0.6f, -_lag.Y * loose * 0.6f, _back.At.Z * (1 - aim * 0.4f))
            + new Vector3(-0.035f, -0.005f, -0.03f) * _lower
            // Switching weapons drops one out of view and brings the other up.
            + new Vector3(-0.02f, -0.3f, 0.08f) * Ease(g.Away)
            + new Vector3(0.015f * p.Lean * loose, -0.02f * Mathf.Abs(p.Lean) * loose, 0)
            + new Vector3(0, -0.06f, 0.16f) * g.Blocked
            + new Vector3(-0.06f, 0.075f, -0.09f) * raise;
        _gun.Rotation = new(
            -_lag.Y * loose + _twist.At.X * loose + _weight.At.Y * 0.9f * loose - 0.16f * _lower + 0.9f * g.Blocked + 0.3f * raise - 0.7f * Ease(g.Away),
            _lag.X * loose + _twist.At.Y * loose + ((small ? 0.35f : 0.9f) + beat * 0.07f * pace) * _lower + 0.16f * raise,
            _lag.X * loose * 1.5f + _twist.At.Z * loose - (0.014f * across + 0.09f * p.Lean) * loose + 0.12f * beat * pace * _lower - 0.75f * raise - 0.15f * _lower);

        _model.Aimed = g.Aim > 0.8f;
        MoveHands(reload, aim, _lower);
        _reach = Mathf.MoveToward(_reach, _held is null ? 0 : 1, dt / 0.35f);
        _swing = Mathf.Max(0, _swing - dt / 0.3f);
        if (_held is not null || _swing > 0)
        {
            // Up beside the head while ready, then forward and down as it goes.
            var at = _held is not null ? new Vector3(0.16f, -0.42f, -0.3f).Lerp(new(0.17f, -0.09f, -0.38f), Ease(_reach)) : new Vector3(0.02f, -0.4f, -0.5f).Lerp(new(0.1f, 0.0f, -0.55f), Ease(_swing));
            Arm(0, new(0.24f, -0.26f, 0.1f), at, new(0.7f, -1, 0.1f), Basis.Identity);
            if (_grenade is not null) (_grenade.Position, _grenade.Rotation) = (at + new Vector3(0, 0.045f, -0.01f), new(0.2f, 0, -0.25f));
        }
        _flashLeft -= dt;
        _model.Flash = _light.Visible = _flashLeft > 0;
    }

    /// <summary>Sounds and knocks at the moments that matter: magazine out, magazine in, bolt home.</summary>
    void PlayReload(float now, int rounds)
    {
        if (now > 0 && _reload == 0) _empty = rounds == 0;
        bool Passed(float at) => _reload < at && now >= at;
        if (Passed(0.2f)) { Cue?.Invoke("magout"); _weight.Push(new(0, 0.012f, 0)); }
        if (Passed(0.6f)) { Cue?.Invoke("magin"); _weight.Push(new(0, 0.03f, 0)); }
        if (_empty && Passed(0.82f)) { Cue?.Invoke("bolt"); _back.Push(new(0, 0, -0.012f)); }
        _reload = now;
    }

    void MoveHands(float reload, float aim, float lower)
    {
        // The magazine drops out, a fresh one comes up from below, and a knock seats it.
        Vector3 pouch = new(-0.16f, -0.34f, 0.2f);
        var mag = reload == 0 ? default
            : reload < 0.4f ? new Vector3(0, -0.09f, 0.01f) * Between(reload, 0.18f, 0.24f) + pouch * Between(reload, 0.22f, 0.36f)
            : pouch * (1 - Between(reload, 0.42f, 0.54f)) + new Vector3(0, -0.07f, 0.01f) * (1 - Between(reload, 0.55f, 0.6f));
        _model.Magazine.Position = mag;
        _model.Magazine.Rotation = new(0, 0, -mag.X * 2);
        // An empty gun holds its bolt back until it is released.
        bool held = _empty && reload is > 0 and < 0.82f;
        _model.Bolt = 0.045f * (held ? 1 : _bolt);

        var left = _model.Guard;
        if (reload > 0)
        {
            left = left.Lerp(_model.Well + mag, Between(reload, 0.03f, 0.14f));
            var away = _empty ? _model.Handle + new Vector3(0, 0.02f, 0) : _model.Well;
            left = left.Lerp(away, Between(reload, 0.64f, 0.76f));
            left = left.Lerp(_model.Guard, Between(reload, _empty ? 0.84f : 0.7f, _empty ? 0.97f : 0.88f));
        }
        var at = _gun.Transform;
        Arm(0, new(0.2f, -0.24f - 0.02f * aim, 0.12f), at * _model.Grip, new(0.55f, -1, 0.1f), at.Basis);
        Arm(3, new(-0.2f, -0.26f, 0.06f), at * left, new(-0.5f, -1, 0.1f), at.Basis);
    }

    void Arm(int first, Vector3 shoulder, Vector3 hand, Vector3 bend, Basis gun)
    {
        // The glove sits on the weapon; the forearm ends at the wrist behind it.
        var wrist = hand + (shoulder - hand).Normalized() * 0.05f + new Vector3(0, -0.015f, 0);
        var (joint, end) = Limb.Reach(shoulder.N(), wrist.N(), UpperArm, LowerArm, bend.N());
        var (elbow, reached) = (joint.G(), end.G());
        Bone(_arms[first], shoulder, elbow);
        Bone(_arms[first + 1], elbow, reached);
        _arms[first + 2].Transform = new(gun, reached + (hand - wrist));
    }

    static void Bone(Node3D box, Vector3 from, Vector3 to)
    {
        var q = Limb.Along(from.N(), to.N(), System.Numerics.Vector3.UnitX);
        box.Transform = new(new Basis(new Quaternion(q.X, q.Y, q.Z, q.W)), (from + to) / 2);
    }
}
