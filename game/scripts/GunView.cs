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
    Vector2 _lastLook;
    Vector3 _went;
    // Quick ones for a shot, a slow one for the shoulder giving way over several, and two for the weight of the weapon.
    Spring _back = new(34, 0.75f), _twist = new(26, 0.6f), _climb = new(9, 0.85f), _weight = new(15, 0.6f), _lag = new(13, 0.62f);
    float _flashLeft, _lower, _height, _fall, _reload, _bolt, _time, _side, _step, _away, _across;
    bool _empty, _grounded = true;

    GrenadeStats? _held;
    MeshInstance3D? _grenade;
    float _reach, _swing;
    Node3D? _spent;
    Vector3 _falling;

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
        _spent?.QueueFree();
        _spent = null;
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
        // No two shots kick quite alike.
        float strong = 0.85f + GD.Randf() * 0.3f, stray = GD.Randf() - 0.5f;
        _twist.Push(new(0.05f * r.PitchDeg * strong, 0.03f * r.YawDeg * (_side + stray * 0.6f), 0.06f * _side * strong));
        _climb.Push(new(0.007f * r.PitchDeg, 0.004f * r.YawDeg * stray, 0.2f * r.KickBackM));
        _bolt = 1;
        _flashLeft = kit.Weapon.Loudness < 0.6f ? 0 : 0.03f;
    }

    /// <summary>Clears motion left over from the last life.</summary>
    public void Settle(in PlayerState p)
    {
        (_back.At, _back.Going, _twist.At, _twist.Going, _weight.At, _weight.Going) = (default, default, default, default, default, default);
        (_climb.At, _climb.Going, _lag.At, _lag.Going, _went) = (default, default, default, default, default);
        (_height, _reload, _grounded, _fall, _step, _away) = (p.Height, 0, true, 0, p.Stride, 0);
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
        // Heavier guns trail further behind the view, and swing a little past it.
        _lag.At = (_lag.At - new Vector3(turn.X, turn.Y, 0) * 0.1f * heavy).LimitLength(0.05f);
        _lag.Step(dt);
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
        // Setting off, stopping and changing direction leave the gun behind for a moment.
        var going = new Vector3(p.Velocity.X * Mathf.Cos(look.X) - p.Velocity.Z * Mathf.Sin(look.X), 0, p.Velocity.X * Mathf.Sin(look.X) + p.Velocity.Z * Mathf.Cos(look.X));
        var gained = (going - _went).LimitLength(2);
        _went = going;
        _weight.Going -= new Vector3(gained.X * 0.05f, Mathf.Abs(gained.Z) * 0.03f, gained.Z * 0.04f) * heavy;
        // Every step lands in the hands.
        if (p.Grounded && p.Speed > 0.8f && Figure.StepBetween(_step, p.Stride)) _weight.Push(new Vector3(0, -0.0022f, 0.0008f) * Mathf.Min(p.Speed, 6) * heavy);
        _step = p.Stride;
        // A weapon just drawn comes up a touch too far.
        if (_away > 0 && g.Away == 0) _weight.Push(new(0, 0.012f, 0));
        _away = g.Away;
        _back.Step(dt);
        _twist.Step(dt);
        _climb.Step(dt);
        _weight.Step(dt);

        float aim = Ease(g.Aim), loose = 1 - aim * 0.92f, half = Mathf.Sin(aim * Mathf.Pi);
        // The walk: down on each step, across once per pair. Running swings the whole weapon.
        float pace = p.Grounded ? Mathf.Min(1.3f, p.Speed / m.RunSpeed) : 0, beat = Mathf.Sin(p.Stride), fall = Mathf.Cos(p.Stride) * Mathf.Cos(p.Stride);
        var bob = new Vector3(beat * (0.011f + 0.03f * _lower), -fall * (0.011f + 0.018f * _lower), beat * beat * 0.012f * _lower) * pace * loose;
        var breath = new Vector3(Mathf.Sin(_time * 0.9f) * 0.0012f, Mathf.Sin(_time * 1.7f) * 0.0022f, 0) * loose;
        float across = _across = Mathf.Lerp(_across, going.X, 1 - Mathf.Exp(-dt * 9));

        float reload = g.Reload;
        // The gun is brought up to the face with the magazine well turned to the left hand, and never quite rests there.
        var (moved, turned) = reload > 0 ? ((_empty ? EmptyMoves : FullMoves)[reload], (_empty ? EmptyTurns : FullTurns)[reload]) : (Vector3.Zero, Vector3.Zero);
        PlayReload(reload, g.Rounds);

        _gun.Position = (small ? ShortHip : Hip).Lerp(small ? ShortSights : Sights, aim) + bob + breath + _weight.At * loose
            + new Vector3(_lag.At.X * loose * 0.6f, -_lag.At.Y * loose * 0.6f, _back.At.Z * (1 - aim * 0.4f) + _climb.At.Z * loose)
            + new Vector3(-0.035f, -0.005f, -0.03f) * _lower
            // Switching weapons drops one out of view and brings the other up.
            + new Vector3(-0.02f, -0.3f, 0.08f) * Ease(g.Away)
            + new Vector3(0.015f * p.Lean * loose, -0.02f * Mathf.Abs(p.Lean) * loose, 0)
            + new Vector3(0, -0.06f, 0.16f) * g.Blocked
            + moved
            // Coming up to the eye, the gun swings in from below rather than sliding there.
            + new Vector3(0.004f, -0.014f, 0.012f) * half;
        _gun.Rotation = new(
            -_lag.At.Y * loose + _twist.At.X * loose + _weight.At.Y * 0.9f * loose - 0.16f * _lower + 0.9f * g.Blocked + turned.X - 0.7f * Ease(g.Away)
                + _climb.At.X * loose - 0.05f * half + 0.006f * Mathf.Cos(p.Stride * 2 - 0.9f) * pace * loose,
            _lag.At.X * loose + _twist.At.Y * loose + ((small ? 0.35f : 0.9f) + beat * 0.07f * pace) * _lower + turned.Y
                + _climb.At.Y * loose - 0.009f * beat * pace * loose + 0.3f * Ease(g.Away),
            _lag.At.X * loose * 1.5f + _twist.At.Z * loose - (0.014f * across + 0.09f * p.Lean) * loose + 0.12f * beat * pace * _lower + turned.Z - 0.15f * _lower
                + 0.09f * half + 0.014f * beat * pace * loose - 0.35f * Ease(g.Away));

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
        if (_spent is not null)
        {
            _falling.Y -= 9.8f * dt;
            _spent.Position += _falling * dt;
            // It tumbles about its own middle, not the gun's.
            var middle = _spent.Transform * _model.Well;
            _spent.Basis = new Basis(Vector3.Right, -2.2f * dt) * _spent.Basis;
            _spent.Position += middle - _spent.Transform * _model.Well;
            if (_spent.Position.Y < -1.5f) { _spent.QueueFree(); _spent = null; }
        }
        _flashLeft -= dt;
        _model.Flash = _light.Visible = _flashLeft > 0;
    }

    /// <summary>Sounds and knocks at the moments that matter: magazine out, magazine in, bolt home.</summary>
    void PlayReload(float now, int rounds)
    {
        if (now > 0 && _reload == 0) _empty = rounds == 0;
        bool Passed(float at) => _reload < at && now >= at;
        if (_empty && Passed(0.2f)) Drop();
        if (Passed(0.2f)) { Cue?.Invoke("magout"); _weight.Push(new(0, 0.012f, 0)); _twist.Push(new(-0.02f, 0.015f, -0.04f)); }
        if (Passed(0.6f)) { Cue?.Invoke("magin"); _weight.Push(new(0, 0.03f, 0)); _twist.Push(new(0.05f, 0, 0.05f)); }
        if (_empty && Passed(0.82f)) { Cue?.Invoke("bolt"); _back.Push(new(0, 0, -0.012f)); _twist.Push(new(-0.025f, 0, 0.03f)); }
        _reload = now;
    }

    // The gun through a reload: how far it moves and how far it turns. An empty one stays up at the end for the bolt to be sent home.
    static readonly Track FullMoves = new((0, default), (0.11f, new(-0.062f, 0.066f, -0.08f)), (0.17f, new(-0.06f, 0.07f, -0.085f)), (0.21f, new(-0.058f, 0.05f, -0.08f)),
        (0.3f, new(-0.046f, 0.058f, -0.062f)), (0.4f, new(-0.05f, 0.05f, -0.06f)), (0.52f, new(-0.064f, 0.066f, -0.082f)), (0.585f, new(-0.064f, 0.058f, -0.082f)), (0.61f, new(-0.062f, 0.08f, -0.084f)),
        (0.67f, new(-0.05f, 0.066f, -0.075f)), (0.78f, new(-0.018f, 0.018f, -0.02f)), (0.88f, new(0.002f, -0.006f, 0.004f)), (1, default));
    static readonly Track FullTurns = new((0, default), (0.11f, new(0.3f, 0.2f, -0.74f)), (0.17f, new(0.32f, 0.22f, -0.8f)), (0.21f, new(0.25f, 0.2f, -0.72f)),
        (0.3f, new(0.2f, 0.28f, -0.62f)), (0.4f, new(0.24f, 0.3f, -0.66f)), (0.52f, new(0.33f, 0.24f, -0.8f)), (0.585f, new(0.3f, 0.22f, -0.78f)), (0.61f, new(0.38f, 0.2f, -0.72f)),
        (0.67f, new(0.28f, 0.16f, -0.6f)), (0.78f, new(0.08f, 0.04f, -0.16f)), (0.88f, new(-0.03f, -0.01f, 0.04f)), (1, default));
    static readonly Track EmptyMoves = new((0, default), (0.11f, new(-0.062f, 0.066f, -0.08f)), (0.17f, new(-0.05f, 0.074f, -0.085f)), (0.21f, new(-0.066f, 0.056f, -0.08f)),
        (0.3f, new(-0.046f, 0.058f, -0.062f)), (0.4f, new(-0.05f, 0.05f, -0.06f)), (0.52f, new(-0.064f, 0.066f, -0.082f)), (0.585f, new(-0.064f, 0.058f, -0.082f)), (0.61f, new(-0.062f, 0.08f, -0.084f)),
        (0.67f, new(-0.058f, 0.066f, -0.08f)), (0.76f, new(-0.062f, 0.056f, -0.076f)), (0.815f, new(-0.05f, 0.05f, -0.072f)), (0.84f, new(-0.05f, 0.052f, -0.07f)), (0.93f, new(0, -0.006f, 0.002f)), (1, default));
    static readonly Track EmptyTurns = new((0, default), (0.11f, new(0.3f, 0.2f, -0.74f)), (0.17f, new(0.34f, 0.12f, -0.5f)), (0.21f, new(0.28f, 0.24f, -0.85f)),
        (0.3f, new(0.2f, 0.28f, -0.62f)), (0.4f, new(0.24f, 0.3f, -0.66f)), (0.52f, new(0.33f, 0.24f, -0.8f)), (0.585f, new(0.3f, 0.22f, -0.78f)), (0.61f, new(0.38f, 0.2f, -0.72f)),
        (0.67f, new(0.3f, 0.17f, -0.62f)), (0.76f, new(0.26f, 0.2f, -0.56f)), (0.815f, new(0.24f, 0.12f, -0.42f)), (0.84f, new(0.22f, 0.13f, -0.46f)), (0.93f, new(-0.02f, -0.01f, -0.03f)), (1, default));
    // The left hand, from the magazine well: to the magazine, down to the pouch with it, back up with a fresh one, and a slap to be sure.
    static readonly Vector3 Pouch = new(-0.135f, -0.25f, 0.125f);
    static readonly Track Fetch = new((0.1f, default), (0.17f, new(0, 0.004f, 0)), (0.2f, new(0, -0.012f, 0.002f)), (0.26f, new(-0.02f, -0.11f, 0.03f)), (0.325f, Pouch), (0.375f, Pouch + new Vector3(0.01f, -0.015f, 0.01f)), (0.44f, new(-0.055f, -0.15f, 0.045f)),
        (0.51f, new(-0.012f, -0.1f, 0.012f)), (0.55f, new(0, -0.062f, 0.004f)), (0.575f, new(0, -0.05f, 0.002f)), (0.6f, default), (0.635f, new(-0.012f, -0.075f, 0.01f)), (0.66f, new(0, -0.052f, 0)), (0.69f, new(-0.01f, -0.07f, 0.005f)));

    /// <summary>A turn for the left hand that points its fingers and its palm these ways, in the space of the gun.</summary>
    static Quaternion Facing(Vector3 fingers, Vector3 palm)
    {
        static Basis Of(Vector3 f, Vector3 n) { f = f.Normalized(); n = (n - f * n.Dot(f)).Normalized(); return new(f, n, f.Cross(n)); }
        return (Of(fingers, palm) * Of(new(0.62f, 0.1f, -0.8f), new(0.05f, 1, 0.05f)).Transposed()).GetRotationQuaternion();
    }

    static readonly Quaternion AtMagazine = Facing(new(0.2f, 0.45f, -0.85f), new(1, 0, 0.15f)), AtPouch = Facing(new(0.35f, -0.7f, -0.6f), new(0.8f, 0.3f, 0.2f)),
        Slap = Facing(new(0.35f, 0.1f, -0.9f), new(0, 1, 0)), AtBolt = Facing(new(0.1f, 0.55f, -0.8f), new(1, -0.1f, 0.1f));

    /// <summary>The spent magazine of an empty gun slides out and falls past the view.</summary>
    void Drop()
    {
        _spent?.QueueFree();
        AddChild(_spent = (Node3D)_model.Magazine.Duplicate());
        _spent.Transform = _gun.Transform;
        _falling = _gun.Basis * new Vector3(0, -0.5f, 0.05f);
    }

    void MoveHands(float reload, float aim, float lower)
    {
        // An empty gun holds its bolt back until it is released.
        bool held = _empty && reload is > 0 and < 0.82f;
        _model.Bolt = 0.045f * (held ? 1 : _bolt);

        var left = _model.Guard;
        var turn = Quaternion.Identity;
        float close = 0, open = 0;
        _model.Magazine.Transform = Transform3D.Identity;
        if (reload > 0)
        {
            var fetch = _model.Well + Fetch[reload];
            turn = turn.Slerp(AtMagazine, Between(reload, 0.02f, 0.11f)).Slerp(AtPouch, Between(reload, 0.23f, 0.32f)).Slerp(AtMagazine, Between(reload, 0.375f, 0.48f))
                .Slerp(Slap, Between(reload, 0.605f, 0.65f));
            left = left.Lerp(fetch, Between(reload, 0.015f, 0.11f)) + new Vector3(-0.03f, -0.02f, 0) * Mathf.Sin(Between(reload, 0.015f, 0.11f) * Mathf.Pi);
            if (_empty)
            {
                float over = Between(reload, 0.68f, 0.77f), back = Between(reload, 0.835f, 0.95f);
                // Back from the gun, then the palm slaps the catch on its side.
                left = left.Lerp(new(-0.1f, _model.Handle.Y - 0.05f, _model.Well.Z + 0.02f), over);
                left += new Vector3(0.062f, 0.012f, 0) * During(reload, 0.77f, 0.815f, 0.83f, 0.88f);
                left = left.Lerp(_model.Guard, back) + new Vector3(-0.02f, -0.02f, 0) * Mathf.Sin(back * Mathf.Pi);
                turn = turn.Slerp(AtBolt, over).Slerp(Quaternion.Identity, back);
                open = During(reload, 0.7f, 0.75f, 0.88f, 0.95f);
            }
            else
            {
                float back = Between(reload, 0.69f, 0.84f);
                left = left.Lerp(_model.Guard, back) + new Vector3(-0.02f, -0.03f, 0) * Mathf.Sin(back * Mathf.Pi);
                turn = turn.Slerp(Quaternion.Identity, back);
                open = During(reload, 0.7f, 0.74f, 0.79f, 0.85f);
            }
            float taken = _empty ? During(reload, 0.335f, 0.365f, 0.6f, 0.625f) : During(reload, 0.09f, 0.12f, 0.32f, 0.335f) + During(reload, 0.35f, 0.37f, 0.6f, 0.625f);
            close = Mathf.Max(close, taken);
            open = Mathf.Max(open, Between(reload, 0.015f, 0.04f) * (1 - taken) * (1 - Between(reload, 0.65f, 0.72f)));
            // The magazine is in the hand from the moment it is out until it is home. One from an empty gun is left to fall.
            if (reload is > 0.18f and < 0.6f)
            {
                var grip = new Transform3D(new(turn), left);
                _model.Magazine.Transform = grip * new Transform3D(new(AtMagazine), _model.Well).AffineInverse();
            }
            _model.Magazine.Visible = !_empty || reload is < 0.2f or > 0.34f;
        }
        else _model.Magazine.Visible = true;
        Fingers(5, close, open);
        Fingers(2, _flashLeft > 0 ? 1 : Mathf.Max(0, _bolt), 0);
        var at = _gun.Transform;
        Arm(0, new(0.2f, -0.24f - 0.02f * aim, 0.12f), at * _model.Grip, new(0.55f, -1, 0.1f), at.Basis);
        Arm(3, new(-0.2f, -0.26f, 0.06f), at * left, new(-0.5f, -1, 0.1f), at.Basis * new Basis(turn));
    }

    /// <summary>How far a hand has gone from its usual grip to its other shapes.</summary>
    void Fingers(int piece, float first, float second)
    {
        if (_arms[piece].GetChildCount() == 0 || _arms[piece].GetChild(0) is not MeshInstance3D hand || hand.GetBlendShapeCount() == 0) return;
        hand.SetBlendShapeValue(0, Mathf.Clamp(first, 0, 1));
        if (hand.GetBlendShapeCount() > 1) hand.SetBlendShapeValue(1, Mathf.Clamp(second, 0, 1 - Mathf.Clamp(first, 0, 1)));
    }

    void Arm(int first, Vector3 shoulder, Vector3 hand, Vector3 bend, Basis gun)
    {
        // The shoulder follows when the hand is far out, so that hands never leave the weapon.
        const float most = UpperArm + LowerArm + 0.03f;
        if (shoulder.DistanceTo(hand) is var far && far > most) shoulder += (hand - shoulder) * ((far - most) / far);
        // The glove sits on the weapon; the forearm ends just inside its cuff.
        var wrist = hand + gun * (first == 0 ? new Vector3(0.0295f, 0.0088f, 0.0704f) : new(-0.044f, -0.0329f, 0.0538f));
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
