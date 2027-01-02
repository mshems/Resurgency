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
    /// <summary>How much larger the gun and hands are drawn across the view than they measure, as through a longer lens. Their depth is left alone, so the sights stay true.</summary>
    const float Presence = 1.22f;
    static readonly Vector3 Hip = new(0.088f, -0.075f, -0.31f), Sights = new(0, 0, -0.215f), ShortHip = new(0.095f, -0.075f, -0.33f), ShortSights = new(0, 0, -0.385f);
    const float HipCant = -0.045f;
    const float UpperArm = 0.3f, LowerArm = 0.27f;
    readonly Node3D _gun = new();
    readonly Node3D[] _arms = new Node3D[6];
    GunModel _model = null!;
    OmniLight3D _light = null!;
    Vector2 _lastLook;
    Vector3 _went;
    // Quick ones for a shot, a slow one for the shoulder giving way over several, and two for the weight of the weapon.
    Spring _back = new(34, 0.75f), _twist = new(26, 0.6f), _climb = new(9, 0.85f), _weight = new(15, 0.6f), _lag = new(13, 0.62f);
    // The head: a quick one for shots and knocks, a slow one for landings and effort. And how far the weapon is swung down for a sprint.
    Spring _jolt = new(30, 0.55f), _head = new(11, 0.7f), _swung = new(11, 0.72f), _pressed = new(10, 0.75f);
    float _aimed, _going, _tilt, _blur, _punch;
    bool _rising;
    CameraAttributesPractical? _lens;
    float _flashLeft, _lower, _height, _fall, _reload, _bolt, _time, _side, _step, _away, _across;
    bool _small, _empty, _grounded = true;

    GrenadeStats? _held;
    MeshInstance3D? _grenade;
    float _free, _crawl, _elbow, _pinch, _spread, _vault, _over, _gait;
    float _catch;
    Vector3 _neckRest, _chest, _chestRest;
    // How the recorded neck and chest swing: with the sine and cosine of a pair of steps, and of each step.
    readonly Vector3[] _necks = new Vector3[4], _chests = new Vector3[4];

    /// <summary>Slow enough that a skip in the recording changes the swing over several steps.</summary>
    static void Learn(Vector3[] swings, Vector3 now, float stride, float dt)
    {
        float by = 1 - Mathf.Exp(-dt * 2.5f);
        for (int k = 0; k < 4; k++) swings[k] = swings[k].Lerp(now * (2 * (k % 2 == 0 ? Mathf.Sin(stride * (k / 2 + 1)) : Mathf.Cos(stride * (k / 2 + 1)))), by);
    }

    /// <summary>Held within a limit without ever running into it.</summary>
    static Vector3 Soft(Vector3 v, float limit) => v * (limit / (limit + v.Length()));

    static Vector3 Played(Vector3[] swings, float stride) => swings[0] * Mathf.Sin(stride) + swings[1] * Mathf.Cos(stride) + swings[2] * Mathf.Sin(stride * 2) + swings[3] * Mathf.Cos(stride * 2);

    /// <summary>The body's own steps, from recordings of real people: the view takes its footfalls, the head's rise and sway and the turn of the chest from them.</summary>
    public Steps Body;
    /// <summary>How far the head is from where it rides on average, in the view's own space. The camera is moved by this.</summary>
    public Vector3 Head => _walked + _hurled.Shift * Sway;
    Vector3 _walked;
    // What a throw does to the rest of the body: the turn of the head, how far it is carried, and the turn of the shoulders. And the time since one left the hand.
    (Vector3 Look, Vector3 Shift, Vector3 Shoulders) _hurled;
    float _flung = 9, _lying;
    /// <summary>What a hand on the ground feels for. Without it the ground is taken to be flat.</summary>
    public IWorld? Ground;
    Vector3 _vaultAt, _groundAt, _planted, _from, _plantedUp = Vector3.Up;
    float _plantedYaw, _landing, _pull, _raised, _calm = 9;
    bool _reaching;
    // Where a reload had got to when it was broken off, how much of that is left, and whether the magazine was out of the gun.
    (Vector3 Moved, Vector3 Turned, Vector3 Nod, Vector3 Left, Quaternion Hand, float Close, float Open, float Lifted) _was;
    float _cut, _busy, _close, _down, _downGoing, _bowed, _under;
    // Where the way a weapon is put away or brought up has it, and what is left of the last way when it goes over to another.
    (Vector3 At, Vector3 Turn) _put, _seam, _slungPut;
    float _seamLeft, _loosened = -1;
    int _way = -1;
    // The left hand as it was last drawn, and what is left of where it was when it was called to something else.
    (Vector3 At, Quaternion Turn) _hand = (default, Quaternion.Identity), _handSeam = (default, Quaternion.Identity);
    Quaternion _holds = Quaternion.Identity, _goes = Quaternion.Identity;
    Vector3 _handGoing, _handCarry, _offWas;
    float _handLeft, _flat;
    int _errand = -1;
    // Time with nothing to do, how far through a small habit the hands are, and how much of it shows.
    float _bored, _habit, _shown, _regrip;
    int _habits;
    // A jolt from the legs that has yet to reach the hands.
    (Vector3 Shove, Vector3 Turn) _jar;
    bool _bare;
    MeshInstance3D? _touch;
    Quaternion _level = Quaternion.Identity;
    bool _pulled, _let;
    // Changing weapons: the rifle that was let go hangs from its sling for a moment while the pistol is already on its way.
    GunModel? _slung;
    Transform3D _slungFrom;
    float _slungFor, _hung;
    bool _tossed;
    bool _swap;
    // How fast the body is going down or up, from -1 to 1, and where the arms have got to in following a lean.
    float _sink, _leaned, _air, _float, _brace;
    // The snap of a single shot through the sights: how long ago, how long it lasts and how far it goes.
    float _shot = 1, _shotLasts = 0.2f, _shotTurn;
    Vector3 _rightAt, _leftAt;
    Quaternion _rightTurn = Quaternion.Identity, _leftTurn = Quaternion.Identity;
    MeshInstance3D? _ring;

    /// <summary>How far a throw has gone: up to a half while the grenade is made ready and held, on to 1 after it leaves the hand, 0 when nothing is being thrown.</summary>
    public float Throw { get; set; }
    /// <summary>A short underarm toss rather than a full throw.</summary>
    public bool Toss { get; set; }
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
                _ring?.QueueFree();
                // The pin and its ring, which stay in the left hand.
                _grenade.AddChild(_ring = new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = 0.009f, OuterRadius = 0.012f, Rings = 12, RingSegments = 6 }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new("8d9096"), Metallic = 0.8f, Roughness = 0.35f },
                });
                (_pulled, _let) = (false, false);
            }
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
        (_empty, _reload, _flashLeft, _cut, _bare) = (false, 0, 0, 0, false);
        _spent?.QueueFree();
        _spent = null;
        // Going back to a rifle that is still on its way down, it is caught where it is.
        bool caught = _slung is not null && kit.Weapon.Look.Shape != Shape.Pistol;
        if (caught) _put = (_slungPut.At + Slung(_slungFor).Origin - _slungFrom.Origin, _slungPut.Turn);
        (_way, _seamLeft, _loosened) = (caught ? -2 : -1, 0, -1);
        (_errand, _handLeft) = (-1, 0);
        _slung?.QueueFree();
        _slung = null;
        if (_swap && !_small && _model is not null && _model.GetParent() == _gun && kit.Weapon.Look.Shape == Shape.Pistol)
        {
            (_slung, _slungFrom, _slungFor, _slungPut) = (_model, _gun.Transform, 0, _put);
            _gun.RemoveChild(_slung);
            AddChild(_slung);
            _slung.Transform = _slungFrom;
        }
        _hung = 0;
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
        _model.SeeThrough(_arms);
    }

    /// <summary>How much the view moves with the body, 0 to 1. For people who get sick from it.</summary>
    public static float Sway { get; set; } = 1;
    /// <summary>What the body does to the view: pitch, yaw and roll to add to the camera, and a share to widen it by. Rounds and sights do not follow it.</summary>
    public Vector3 Nod { get; private set; }
    public float Widen => _punch * Sway;

    /// <summary>Something shoved the player: a blast, a hit or a near miss.</summary>
    public void Knock(float strong)
    {
        _jolt.Push(new Vector3(0.5f, 0, GD.Randf() < 0.5f ? 0.9f : -0.9f) * 0.02f * strong);
        _weight.Push(new Vector3(GD.Randf() - 0.5f, -0.5f, 0.3f) * 0.03f * strong);
    }

    /// <summary>Where the weapon is in the world.</summary>
    public Transform3D Gun => _gun.GlobalTransform;

    public void Fired(Kit kit)
    {
        var r = kit.Weapon.Recoil;
        // From one side to the other, never the same amount twice, and never adding up.
        _side = (_side > 0 ? -1 : 1) * (0.7f + 0.5f * GD.Randf());
        _back.Push(new(0, 0, r.KickBackM));
        // No two shots kick quite alike.
        float strong = 0.85f + GD.Randf() * 0.3f, stray = GD.Randf() - 0.5f;
        _twist.Push(new((_small ? 0.085f : 0.05f) * r.PitchDeg * strong, 0.03f * r.YawDeg * (_side + stray * 0.6f), 0.06f * _side * strong));
        _climb.Push(new(0.007f * r.PitchDeg, 0.004f * r.YawDeg * stray, 0.2f * r.KickBackM));
        _jolt.Push(new(0.0035f * r.PitchDeg * strong, 0.002f * stray, 0.006f * (_side > 0 ? 1 : -1) * r.PitchDeg * strong));
        // It is over before the trigger can be pulled again, so the sights are back on what will be hit. Automatic fire only has room for a rattle.
        (_shot, _shotLasts) = (0, Mathf.Min(_small ? 0.24f : 0.3f, 57 / kit.Weapon.RoundsPerMinute));
        _shotTurn = _model.Scoped ? 0 : Mathf.Min(0.18f, (_small ? 0.135f : kit.Weapon.Automatic ? 0.017f : 0.026f) * r.PitchDeg) * strong;
        _punch = Mathf.Min(0.03f, _punch + 0.006f + 0.1f * r.KickBackM);
        (_bolt, _calm) = (1, 0);
        _flashLeft = kit.Weapon.Loudness < 0.6f ? 0 : 0.03f;
    }

    /// <summary>The trigger was pulled on nothing: the hammer falls and the hands twitch.</summary>
    public void Clicked()
    {
        _twist.Push(new(-0.006f, 0.002f, 0.008f));
        _back.Push(new(0, 0, -0.002f));
        _bolt = Mathf.Max(_bolt, 0.25f);
    }

    /// <summary>Clears motion left over from the last life.</summary>
    public void Settle(in PlayerState p)
    {
        (_sink, _leaned, _air, _float, _brace, _pull, _calm, _down) = (0, p.Lean, 0, 0, 0, 0, 9, 0);
        (_downGoing, _bowed, _way, _seamLeft, _loosened) = (0, 0, -1, 0, -1);
        (_errand, _handLeft, _flat) = (-1, 0, 0);
        (_bored, _habit, _shown) = (0, 0, 0);
        _jar = default;
        (_back.At, _back.Going, _twist.At, _twist.Going, _weight.At, _weight.Going) = (default, default, default, default, default, default);
        (_climb.At, _climb.Going, _lag.At, _lag.Going, _went) = (default, default, default, default, default);
        (_height, _reload, _grounded, _fall, _step, _away) = (p.Height, 0, true, 0, p.Stride, 0);
        (_jolt.At, _jolt.Going, _head.At, _head.Going, _swung.At, _swung.Going) = (default, default, default, default, default, default);
        (_neckRest, _chest, _chestRest, _catch, _gait) = (default, default, default, 0, p.Stride);
        Array.Clear(_necks);
        Array.Clear(_chests);
        (_tilt, _punch, _blur, _going) = (0, 0, 0, 0);
        _slung?.QueueFree();
        (_slung, _swap, _hung, _tossed) = (null, false, 0, false);
        // The weapon comes up into view.
        _weight.At = new(0, -0.12f, 0);
    }

    static float Ease(float t) { t = Mathf.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    static float Between(float t, float from, float to) => Ease((t - from) / (to - from));
    static float During(float t, float up, float held, float down, float end) => Between(t, up, held) * (1 - Between(t, down, end));

    /// <summary>The weapon part way between two ticks, so that a screen faster than the simulation sees it move on every frame. Whatever starts over is taken as it now is.</summary>
    public static GunState Between(in GunState a, in GunState b, float t) => b with
    {
        Aim = Mix(a.Aim, b.Aim, t), Lowered = Mix(a.Lowered, b.Lowered, t), Away = Mix(a.Away, b.Away, t), Blocked = Mix(a.Blocked, b.Blocked, t), Reload = Onward(a.Reload, b.Reload, t),
        FreeAim = System.Numerics.Vector2.Lerp(a.FreeAim, b.FreeAim, t), Sway = System.Numerics.Vector2.Lerp(a.Sway, b.Sway, t),
    };

    static float Mix(float a, float b, float t) => a == b ? b : Mathf.Lerp(a, b, t);

    /// <summary>For something that runs from 0 to 1 and then starts again.</summary>
    public static float Onward(float a, float b, float t) => b > a ? Mathf.Lerp(a, b, t) : b;

    public void Show(in GunState g, in PlayerState p, Kit kit, Vector2 look, float dt)
    {
        var w = kit.Weapon;
        var m = kit.Movement;
        bool small = _small = w.Look.Shape == Shape.Pistol;
        _time += dt;
        float heavy = w.WeightKg / 3.5f;
        var turn = new Vector2(Mathf.AngleDifference(_lastLook.X, look.X), look.Y - _lastLook.Y);
        _lastLook = look;
        // Heavier guns trail further behind the view, and swing a little past it.
        _lag.At = (_lag.At - new Vector3(turn.X, turn.Y, 0) * 0.1f * heavy).LimitLength(0.05f);
        _lag.Step(dt);
        // Going into a sprint the weapon swings down and settles; coming out it is snatched back up a touch too far.
        float wanted = Ease(g.Lowered);
        _swung.At.X += _lower - wanted;
        _lower = wanted;
        _swung.Step(dt);
        // A wall in the way pushes it in and down, and it comes out again with its weight behind it.
        float shut = (1 - (1 - g.Blocked) * (1 - g.Blocked)) * (1 - 0.6f * Ease(g.Lowered)) * (1 - _busy);
        _pressed.At.X += _close - shut;
        _close = shut;
        _pressed.Step(dt);
        float near = Mathf.Clamp(shut + _pressed.At.X, 0, 1);
        var (close, closeTurn) = (Press[near] * (small ? 0.7f : 1), PressTurns[near] * (small ? 0.75f : 1));
        // Busy with a magazine, the weapon stays up in front even on the run.
        _busy = Mathf.Lerp(_busy, g.Reload is > 0 and < 0.88f ? 1 : 0, 1 - Mathf.Exp(-dt * 9));
        float low = (wanted + _swung.At.X * (1 - g.Aim)) * (1 - 0.78f * _busy);
        _bolt = Mathf.Max(0, _bolt - dt * 16);

        // Weight: changing stance, jumping and landing push the gun, and it settles.
        if (dt > 0)
        {
            var sinking = Mathf.Clamp((p.Height - _height) / dt, -5, 5);
            _height = p.Height;
            float fastest = Mathf.Max(0.1f, (m.StandHeight - m.CrouchHeight) / Mathf.Max(0.05f, m.CrouchTimeS));
            _sink = Mathf.Lerp(_sink, p.Vault > 0 ? 0 : Mathf.Clamp(sinking / fastest, -1, 1), 1 - Mathf.Exp(-dt * 13));
            _leaned = Mathf.Lerp(_leaned, p.Lean, 1 - Mathf.Exp(-dt * 8));
            // Off the ground the weapon is left low by the spring of the legs, grows light at the top and floats up as the body drops away under it.
            bool flying = !p.Grounded && p.Vault <= 0;
            _air = Mathf.Lerp(_air, flying ? 1 : 0, 1 - Mathf.Exp(-dt * (flying ? 9 : 13)));
            _float = Mathf.Lerp(_float, flying ? Mathf.Clamp(-p.Velocity.Y / 3, -1, 1) : 0, 1 - Mathf.Exp(-dt * 12));
            _weight.Going += new Vector3(sinking * 0.02f, -sinking * 0.11f, Mathf.Abs(sinking) * 0.03f) * (heavy * dt * 15);
            _head.Going += new Vector3(sinking * 0.1f, 0, sinking * 0.05f) * (dt * 12);
        }
        if (p.Grounded && !_grounded)
        {
            float hard = Mathf.Min(_fall, 8);
            // Knees and arms give, so it reaches the gun over a few hundredths of a second, and a heavy gun does not go that much further.
            float give = Mathf.Pow(heavy, 0.55f);
            _jar.Shove += new Vector3(0.006f, -0.017f, 0.004f) * (hard * give);
            // The muzzle dips and the weapon rolls as the arms take its weight.
            _jar.Turn += new Vector3(-0.012f, 0.004f, 0.018f) * (hard * give);
            // The head drops with the knees and comes back up.
            _head.Push(new Vector3(-0.009f, 0, 0.0035f) * hard);
        }
        if (!p.Grounded && _grounded && p.Velocity.Y > 1) { _jar.Shove += new Vector3(0, -0.045f, 0.012f); _jar.Turn += new Vector3(-0.03f, 0, -0.03f) * Mathf.Pow(heavy, 0.55f); _head.Push(new(0.014f, 0, -0.006f)); }
        float felt = 1 - Mathf.Exp(-dt * 26);
        _weight.Push(_jar.Shove * felt);
        _twist.Push(_jar.Turn * felt);
        _jar = (_jar.Shove * (1 - felt), _jar.Turn * (1 - felt));
        // The last moment of a fall is cut short by the ground, so the speed is remembered from just before it.
        (_grounded, _fall) = (p.Grounded, p.Grounded || p.Vault > 0 ? 0 : Mathf.Max(-p.Velocity.Y, _fall - 10 * dt));
        // Setting off, stopping and changing direction leave the gun behind for a moment.
        var going = new Vector3(p.Velocity.X * Mathf.Cos(look.X) - p.Velocity.Z * Mathf.Sin(look.X), 0, p.Velocity.X * Mathf.Sin(look.X) + p.Velocity.Z * Mathf.Cos(look.X));
        var gained = (going - _went).LimitLength(2);
        _went = going;
        _weight.Going -= new Vector3(gained.X * 0.05f, Mathf.Abs(gained.Z) * 0.03f, gained.Z * 0.04f) * heavy;
        // The muzzle is the far end of it: it lifts as the body sets off, and nods as it stops.
        _twist.Going += new Vector3(-gained.Z * 1.1f, gained.X * 0.5f, gained.X * 0.9f) * heavy * (1 - g.Aim);
        // Every step lands in the hands, and a little in the head.
        bool real = Body.Any && p.Grounded && p.Vault <= 0 && p.Height > (m.CrouchHeight + m.ProneHeight) / 2;
        var stand = real ? Body.Stand : default;
        // The weapon keeps its own steady count of steps and is only eased toward the feet: the recordings skip from one moment to another that
        // fits better, which legs can blend over but a view would show as a jerk.
        float ahead = Mathf.Wrap(p.Stride - _step, -Mathf.Pi, Mathf.Pi), behind = real ? Mathf.Wrap((stand.Phase - 0.25f) * Mathf.Tau + 0.175f - _gait, -Mathf.Pi, Mathf.Pi) : 0;
        // Nearly opposite, either way round is as good, so it keeps the one it has.
        if (Mathf.Abs(behind) > 2.6f && behind * _catch < 0) behind = -behind;
        _catch = Mathf.Lerp(_catch, Mathf.Clamp(behind * 3, -1.5f, 1.5f) * Mathf.Min(1, _going * 1.5f), 1 - Mathf.Exp(-dt * 6));
        float before = _gait;
        _gait += ahead + _catch * dt;
        bool footfall = Figure.StepBetween(before, _gait);
        if (p.Grounded && p.Speed > 0.8f && footfall)
        {
            _weight.Push(new Vector3(0, -0.0022f, 0.0008f) * Mathf.Min(p.Speed, 6) * heavy);
            _jolt.Push(new Vector3(-0.0005f - 0.0006f * low, 0, 0) * Mathf.Min(p.Speed, 6));
        }
        _step = p.Stride;
        // A weapon just drawn comes up a touch too far.
        if (_away > 0 && g.Away == 0) { _weight.Push(new(0, 0.014f, -0.008f)); _twist.Push(new(0.02f, 0.01f, 0.05f)); }
        if (g.Away != _away) _rising = g.Away < _away;
        if (Throw > 0) _tossed = true;
        else if (g.Away <= 0) _tossed = false;
        if (Throw > 0 || g.Away <= 0) _swap = false;
        // After a throw the left hand brings the weapon back up, as it does after a pistol.
        else if (_tossed) _swap = true;
        else if (g.Away > _away) _swap = true;
        // Changing one's mind half way goes over from one way of moving to the other.
        _hung = _swap && !_rising ? _away <= 0 ? 1 : Mathf.MoveToward(_hung, 1, dt * 7) : Mathf.MoveToward(_hung, 0, dt * 7);
        _away = g.Away;
        // Reaching the eye, the stock meets the shoulder.
        if (_aimed < 1 && g.Aim >= 1) { _back.Push(new(0, 0, 0.004f)); _jolt.Push(new(0.0012f, 0, 0.0025f)); }
        _aimed = g.Aim;
        _back.Step(dt);
        _twist.Step(dt);
        _climb.Step(dt);
        _weight.Step(dt);
        _jolt.Step(dt);
        _head.Step(dt);
        _punch *= Mathf.Exp(-dt * 14);

        float aim = Ease(g.Aim), loose = 1 - aim * 0.92f, half = Mathf.Sin(aim * Mathf.Pi);
        // The walk: down on each step, across once per pair. Running swings the whole weapon in a lying eight, turning a moment behind the move.
        _going = Mathf.Lerp(_going, p.Grounded ? Mathf.Min(1.3f, p.Speed / m.RunSpeed) : 0, 1 - Mathf.Exp(-dt * 10));
        // The head rides the way the recorded one does. What repeats with every pair of steps is picked out of it, twice and once a pair, and played back
        // on the weapon's own count, so it is as smooth as the count is.
        float stride = _gait;
        if (real)
        {
            var hips = new Basis(Vector3.Up, Body.Yaw);
            var neck = hips * (new Vector3(stand.Hips.X, stand.Hips.Y, stand.Hips.Z) + new Vector3(stand.Spine.X, stand.Spine.Y, stand.Spine.Z) * 0.52f);
            var chest = (hips * new Basis(new Quaternion(stand.Chest.X, stand.Chest.Y, stand.Chest.Z, stand.Chest.W).Normalized())).GetEuler();
            if (_neckRest == default) (_neckRest, _chestRest) = (neck, chest);
            _neckRest = _neckRest.Lerp(neck, 1 - Mathf.Exp(-dt * 2));
            _chestRest = _chestRest.Lerp(chest, 1 - Mathf.Exp(-dt * 2));
            Learn(_necks, neck - _neckRest, stride, dt);
            Learn(_chests, chest - _chestRest, stride, dt);
        }
        else { Learn(_necks, default, stride, dt); Learn(_chests, default, stride, dt); }
        float walking = Mathf.Min(1, _going * 2);
        _chest = Soft(Played(_chests, stride), 0.2f) * walking;
        _walked = _walked.Lerp(Soft(Played(_necks, stride), 0.05f) * new Vector3(1, 1, 0.5f) * (0.75f * walking * Sway * (1 - 0.7f * Ease(g.Aim))), 1 - Mathf.Exp(-dt * 20));
        float pace = _going, beat = Mathf.Sin(stride), late = Mathf.Sin(stride - 0.6f), fall = Mathf.Cos(stride * 2), fallLate = Mathf.Cos(stride * 2 - 0.9f);
        var bob = new Vector3(beat * (0.011f + 0.022f * low), -(fall * 0.5f + 0.5f) * (0.011f + 0.02f * low), late * late * 0.014f * low) * pace * loose;
        // Walking, the weight of it goes from hand to hand: it swings and rolls across with each pair of steps, a moment behind them, and its muzzle dips as each foot lands.
        float walk = Mathf.Min(1, pace * 1.3f) * (1 - low) * loose, land = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(stride * 2 - 0.5f), 1.8f);
        bob += new Vector3(Mathf.Sin(stride - 0.45f) * 0.007f, 0.003f - land * 0.0095f, late * late * 0.007f) * walk;
        var carried = new Vector3(0.007f - land * 0.024f, Mathf.Sin(stride - 0.8f) * 0.022f, Mathf.Sin(stride - 1) * 0.034f) * walk;
        // Never still: slow breaths with smaller drifts on top that do not line up.
        var breath = new Vector3(Mathf.Sin(_time * 0.9f) * 0.0012f + Mathf.Sin(_time * 0.37f + 1) * 0.001f, Mathf.Sin(_time * 1.7f) * 0.0022f + Mathf.Sin(_time * 0.53f) * 0.0008f, 0) * loose;
        // Sprinting, the arms pump: the weapon swings across the body with each pair of steps, out and back as it goes, and drops hard on every footfall.
        float run = low * Mathf.Min(pace, 1.3f), swing = Mathf.Sin(stride - 0.5f), reachOut = Mathf.Cos(stride - 0.5f), strike = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(stride * 2 - 0.35f), 2.2f);
        bob += new Vector3(swing * 0.03f, 0.01f - strike * 0.034f, reachOut * 0.03f) * run;
        var pump = new Vector3(0.035f - strike * 0.1f, swing * 0.13f, swing * 0.15f) * run;
        // Lying down, the weapon rests lower on the elbows, and crawling drags it from one elbow to the other.
        float prone = Mathf.Clamp((m.CrouchHeight - p.Height) / Mathf.Max(0.01f, m.CrouchHeight - m.ProneHeight), 0, 1) * (1 - low);
        _crawl = Mathf.Lerp(_crawl, p.Grounded ? prone * Mathf.Clamp(p.Speed / Mathf.Max(0.1f, m.ProneSpeed), 0, 1) : 0, 1 - Mathf.Exp(-dt * 8));
        // The left arm does the pulling, and only when it has nothing better to do: any use of the gun brings the hand straight back. It sets off at the start of a reach.
        _calm += dt;
        bool used = g.Aim > 0 || g.Reload > 0 || g.Away > 0 || Throw > 0 || _tossed || _calm < 0.8f, pulls = !used && prone > 0.9f && _crawl > 0.4f && (_pull > 0 || p.Stride > Lift);
        _pull = pulls ? Mathf.Lerp(_pull, 1, 1 - Mathf.Exp(-dt * 7)) : _pull < 0.01f ? 0 : Mathf.Lerp(_pull, 0, 1 - Mathf.Exp(-dt * (used ? 18 : 8)));
        float reach = Mathf.Sin(p.Stride), plant = Mathf.Abs(Mathf.Cos(p.Stride)), crawl = _crawl * (1 - aim * 0.75f);
        bob += new Vector3(reach * 0.034f, -plant * 0.02f - 0.012f, plant * 0.02f) * crawl + new Vector3(-0.006f, -0.014f, 0.012f) * prone * loose;
        var drag = new Vector3(-0.05f * plant, 0.09f * reach, 0.2f * reach) * crawl + new Vector3(0, 0, -0.07f) * prone * loose + pump + carried;
        // Going down, the elbows come in and the gun tips over and hangs back; getting up, the legs push and the muzzle drops behind. Crouched, it stays tucked in.
        // In a lean the head goes first and the gun rolls over after it, never quite as far.
        float fold = Mathf.Abs(_sink), crouched = Mathf.Clamp((m.StandHeight - p.Height) / Mathf.Max(0.01f, m.StandHeight - m.CrouchHeight), 0, 1) * (1 - prone) * (1 - low), trailing = p.Lean - _leaned;
        bob += (new Vector3(-0.014f * fold, -0.024f * _sink, 0.026f * fold) + new Vector3(-0.007f, 0.005f, 0.012f) * crouched + new Vector3(-0.045f * trailing, 0.008f * Mathf.Abs(trailing), 0)) * loose;
        bob += new Vector3(-0.008f * _air, 0.032f * _float + 0.006f * _air, 0.02f * _air) * loose;
        drag += new Vector3(0.075f * _float, 0.02f * _air, 0.07f * _air + 0.04f * _float) * loose;
        drag += new Vector3(-0.07f * _sink - 0.02f * fold, 0.05f * fold, 0.15f * fold + 0.05f * crouched) * loose + new Vector3(0, 0, 0.24f * trailing) * (0.12f + 0.88f * loose);
        // Lying down and getting up, the left hand leaves the gun for the ground and the right holds it clear, muzzle up. Never while the gun is being used.
        float between = prone is > 0 and < 1 && g.Reload <= 0 && g.Away <= 0 && Throw <= 0 && _flashLeft <= 0 ? Mathf.Min(1, fold * 2.5f) * (_sink < 0 ? Between(prone, 0, 0.12f) : Between(prone, 0.2f, 0.5f)) : 0;
        _brace = Mathf.Lerp(_brace, between, 1 - Mathf.Exp(-dt * (between > _brace ? 13 : g.Reload > 0 || g.Aim > 0 || _flashLeft > 0 ? 18 : 8)));
        float braced = Ease(_brace) * loose;
        bob += new Vector3(0.03f, -0.012f, 0.03f) * braced;
        drag += new Vector3(0.24f, -0.14f, -0.28f) * braced;
        // The trip between the gun and the ground takes a hand about a fifth of a second, and less when the gun is needed.
        bool grounded = Mathf.Max(_brace, _pull) > 0.3f && !used;
        // Called back half way, it slows before it turns.
        float trip = (grounded ? 1 : -1) / (grounded ? 0.21f : used ? 0.17f : 0.25f);
        _downGoing = Mathf.MoveToward(_downGoing, trip, dt * 85);
        _down = Mathf.Clamp(_down + _downGoing * dt, 0, 1);
        if (_down <= 0 && _downGoing < 0 || _down >= 1 && _downGoing > 0) _downGoing = 0;
        _bowed = Mathf.Lerp(_bowed, braced, 1 - Mathf.Exp(-dt * 16));
        _under = Mathf.MoveToward(_under, Toss ? 1 : 0, Throw > 0 ? dt / 0.2f : 1);
        // While the left hand holds the ground the right lifts the gun and slides it forward, then leans on it while the left reaches.
        float pulled = Ease(_pull) * loose, slid = Mathf.Max(0, reach);
        bob += new Vector3(0.016f, -0.012f + 0.03f * slid, 0.01f + 0.05f * Mathf.Cos(p.Stride)) * pulled;
        drag += new Vector3(0.1f + 0.07f * slid, 0.05f, -0.26f - 0.1f * reach) * pulled;
        float across = _across = Mathf.Lerp(_across, going.X, 1 - Mathf.Exp(-dt * 9));

        float reload = g.Reload;
        // The gun is brought up to the face with the magazine well turned to the left hand, and never quite rests there.
        var (moved, turned) = reload <= 0 ? (Vector3.Zero, Vector3.Zero) : _model.Belted ? (BeltMoves[reload], BeltTurns[reload]) : ((_empty ? EmptyMoves : FullMoves)[reload], (_empty ? EmptyTurns : FullTurns)[reload]);
        if (reload > 0 && !_model.Belted)
        {
            // With the other hand away, one arm holds it all: the muzzle sags and the weapon wanders until the hand is back.
            float alone = Between(reload, 0.1f, 0.22f) * (1 - Between(reload, 0.57f, 0.63f)) * Mathf.Min(1.4f, heavy);
            moved += new Vector3(Mathf.Sin(_time * 2.1f) * 0.003f, -0.007f + Mathf.Sin(_time * 3.3f + 1) * 0.0025f, 0) * alone;
            turned += new Vector3(-0.045f + Mathf.Sin(_time * 2.6f) * 0.012f, Mathf.Sin(_time * 1.9f + 2) * 0.014f, Mathf.Sin(_time * 1.6f + 1) * 0.022f) * alone;
        }
        // Close enough to the face to see the magazine go in.
        if (!small && !_model.Belted && reload > 0) moved += new Vector3(-0.012f, -0.012f, 0.085f) * Mathf.Clamp(-moved.Z / 0.08f, 0, 1);
        PlayReload(reload, g.Rounds);
        if (reload > 0 && _small && PistolReload is { } clip)
        {
            // A pistol goes the way an animator took it, up into the view and not so steeply, since the eye here does not look down at it.
            var hands = clip[Share(reload)];
            float up = Mathf.Clamp(hands.Moved.Z / 0.186f, 0, 1);
            turned = new Basis(Quaternion.Identity.Slerp(hands.Turned, 0.8f)).GetEuler();
            moved = new Vector3(-0.045f * up, 0.045f * up + hands.Moved.Y, hands.Moved.Z * 0.1f) + _model.Grip - Basis.FromEuler(turned) * _model.Grip;
        }

        // Broken off half way, the gun and the hand come back from where they were instead of starting over.
        var bow = reload > 0 ? HeadTurns[reload] : Vector3.Zero;
        if (reload > 0) (_was.Moved, _was.Turned, _was.Nod, _cut, _bare) = (moved, turned, bow, reload < 0.85f ? 1 : 0, reload is > 0.19f and < 0.6f);
        else
        {
            _cut = Mathf.Max(0, _cut - dt * 4);
            (moved, turned, bow) = (_was.Moved * Ease(_cut), _was.Turned * Ease(_cut), _was.Nod * Ease(_cut));
            if (_cut <= 0 && g.Away is <= 0 or > 0.95f) _bare = false;
        }

        // With nothing to do for a while, the left hand shifts its grip, or the gun is rolled over and looked at on both sides. Doing anything ends it at once.
        bool idle = !used && p.Grounded && p.Speed < 0.1f && p.Vault <= 0 && g.Lowered <= 0 && g.Blocked <= 0 && fold < 0.05f && Mathf.Abs(trailing) < 0.05f && _down <= 0 && new Vector2(turn.X, turn.Y).Length() < 2.5f * dt;
        _shown = Mathf.Lerp(_shown, idle || _habit > 0 && !used && p.Speed < 0.1f ? 1 : 0, 1 - Mathf.Exp(-dt * 13));
        _bored = idle || _habit > 0 ? _bored + dt : 0;
        bool checks = _habits % 3 == 1;
        if (_habit <= 0 && _bored > 7 + 4 * Mathf.PosMod(_habits * 0.618f, 1)) _habit = 0.001f;
        if (_habit > 0 && ((_habit += dt / (checks ? 2.9f : 1.15f)) >= 1 || _shown < 0.02f)) (_habit, _bored, _habits) = (0, 0, _habits + 1);
        float shows = _shown * (1 - aim) * (reload > 0 ? 0 : 1);
        if (_habit > 0 && checks)
        {
            moved += Glance[_habit] * shows;
            turned += GlanceTurns[_habit] * (small ? 0.8f : 1) * shows;
            bow += new Vector3(-0.014f, 0.006f, 0) * (During(_habit, 0.08f, 0.24f, 0.7f, 0.95f) * shows);
        }
        _regrip = _habit > 0 && !checks ? During(_habit, 0.05f, 0.4f, 0.55f, 0.95f) * shows : 0;
        turned += new Vector3(-0.018f, 0.006f, 0.03f) * _regrip;
        moved += new Vector3(0, -0.004f, 0.003f) * _regrip;

        // The head follows the work: it tips toward the magazine, rolls with a run and leans into a sidestep.
        _tilt = Mathf.Lerp(_tilt, -0.0035f * across * (1 - aim * 0.6f), 1 - Mathf.Exp(-dt * 7));
        _lying = prone;
        ThrowBody(dt);
        var nod = _jolt.At + _head.At + bow
            + new Vector3((0.0012f + 0.004f * low) * fallLate, (0.0008f + 0.004f * low) * beat, -(0.0016f + 0.009f * low) * late) * pace * loose
            + new Vector3(-0.012f * Mathf.Sin(Ease(g.Away) * Mathf.Pi), 0, 0) + new Vector3(0, 0, _tilt + 0.004f * half)
            + new Vector3(-0.012f * Mathf.Abs(Mathf.Cos(p.Stride)), 0.012f * Mathf.Sin(p.Stride), -0.03f * Mathf.Sin(p.Stride)) * _crawl
            // It bows over the knees as they bend, and ducks into a lean.
            + new Vector3(-0.03f * fold, 0, 0.008f * _sink) + new Vector3(-0.012f * Mathf.Abs(trailing), 0, -0.02f * trailing)
            + _hurled.Look
            // Going over a wall, the head drops toward the planted hand and leans onto it.
            + new Vector3(0, 0.06f * _chest.Y, 0.09f * _chest.Z) * loose
            // Or toward the ground it is about to lie on.
            + new Vector3(-0.3f, 0.045f, 0.05f) * _bowed
            + new Vector3(-0.34f * During(p.Vault, 0, 0.18f, 0.42f, 0.8f), 0.04f * _over, 0.07f * _over);
        Nod = nod * Sway;
        // Free aim and sway turn the whole gun around the eye, which is where rounds are aimed from.
        // The view's own nodding is taken out again, so the sights stay on what will be hit.
        Basis = Basis.FromEuler(Nod).Inverse() * Basis.FromEuler(new(g.FreeAim.Y + g.Sway.Y, g.FreeAim.X + g.Sway.X, 0)) * Basis.FromScale(new(Presence, Presence, 1));
        if (Mathf.Max(_down, Mathf.Max(_brace, _pull)) > 0.01f && IsInsideTree() && GetParent() is Node3D camera)
        {
            if (_pull > 0.01f) Crawl(p, camera.GlobalPosition, look.X, dt);
            else _raised = 0;
            // The left hand picks one spot on the ground ahead of the shoulder and stays on it while the body moves over it. The view has yet to nod, so that is counted in.
            if (_planted == default)
            {
                (_planted, _plantedUp) = Meet(camera.GlobalPosition + new Basis(Vector3.Up, look.X) * new Vector3(-0.2f, 0, _sink < 0 ? -0.66f : -0.6f), p);
                _plantedYaw = look.X;
            }
            var seen = camera.GlobalBasis * Basis.FromEuler(Nod) * Basis;
            _level = (seen.Orthonormalized().Inverse() * Flat()).GetRotationQuaternion();
            _groundAt = seen.Inverse() * (_planted + new Vector3(0, 0.014f + _raised, 0) - camera.GlobalPosition);
        }
        else (_planted, _reaching) = (default, false);
        // Where the top of a wall being vaulted is, as the arms see it.
        _vault = p.Vault;
        _over = Mathf.Lerp(_over, p.Vault > 0 ? Mathf.Sin(p.Vault * Mathf.Pi) : 0, 1 - Mathf.Exp(-dt * 14));
        if (p.Vault > 0 && IsInsideTree()) _vaultAt = ToLocal(new Vector3(p.VaultAt.X, p.VaultAt.Y, p.VaultAt.Z));

        float away = Ease(g.Away);
        // A pistol follows its holster both ways; a long gun comes up off its sling with the hand already on the grip.
        bool path = small || _rising || _swap || _tossed;
        // It goes back in a little later than it came out, so that the view is not left empty.
        float holster = 1 - Mathf.Lerp(g.Away, g.Away * g.Away, _hung);
        var (drawn, drawnTurn) = small ? (Holster[holster], HolsterTurns[holster]) : (Sling[1 - g.Away], SlingTurns[1 - g.Away]);
        // For a throw the left hand lowers a rifle onto its sling, and it is on its way up again as the arm comes down.
        // A heavy one goes as quickly as a light one, since the hands are needed.
        float down = Mathf.Max(g.Away, Mathf.Min(1, Throw * 3.8f)), thrown = Mathf.Clamp(Throw * 2 - 1, 0, 1), sooner = 0.16f * (Throw > 0 ? Between(thrown, 0.45f, 1) : 1);
        if (!small && _tossed) (drawn, drawnTurn) = thrown > 0.4f || Throw <= 0 ? (Sling[sooner + (1 - sooner) * (1 - g.Away)], SlingTurns[sooner + (1 - sooner) * (1 - g.Away)]) : (Lower[down], LowerTurns[down]);
        if (!small) (drawn, drawnTurn) = (drawn.Lerp(Stow[g.Away], _hung), drawnTurn.Lerp(StowTurns[g.Away], _hung));
        // Put away, a gun tips forward and drops. Drawn, it comes up from the side with the muzzle high.
        var (gone, goneTurn) = _rising ? (new Vector3(0.05f, -0.3f, 0.1f), new Vector3(small ? -0.9f : 0.75f, 0.35f, 0.7f)) : (new Vector3(-0.02f, -0.3f, 0.08f), new Vector3(-0.7f, 0.3f, -0.35f));
        if (!path) (drawn, drawnTurn) = (gone * away, goneTurn * away);
        // Changing its mind on the way, it sets off from where it is.
        int way = (path ? 1 : _rising ? 2 : 3) + (!small && _tossed ? thrown > 0.4f || Throw <= 0 ? 4 : 8 : 0);
        if (_way != way && _way != -1) (_seam, _seamLeft) = ((_put.At - drawn, _put.Turn - drawnTurn), 1);
        _way = way;
        _seamLeft = Mathf.MoveToward(_seamLeft, 0, dt / 0.22f);
        _put = (drawn, drawnTurn) = (drawn + _seam.At * Ease(_seamLeft), drawnTurn + _seam.Turn * Ease(_seamLeft));
        // The eye comes close enough for the glass to fill most of the view, whatever the zoom.
        var through = new Vector3(0, 0, -GunModel.Eyepiece - 0.038f * w.Zoom);
        bool scoped = _model.Scoped;
        // Sprinting, a rifle is carried across the chest with its muzzle up and its side to the eye.
        var (carry, carryTurn) = small ? (new Vector3(-0.03f, -0.01f, 0.03f), new Vector3(0.45f, 0.3f, 0.12f)) : (new Vector3(-0.03f, -0.045f, 0.02f), new Vector3(0.34f, 0.72f, 0.42f));
        _gun.Position = (small ? ShortHip : Hip).Lerp(small ? ShortSights : _model.Scoped ? through : Sights, aim) + bob + breath + _weight.At * loose
            + new Vector3(_lag.At.X * loose * 0.6f, -_lag.At.Y * loose * 0.6f, _back.At.Z * (1 + aim * (scoped ? -0.72f : 0.3f)) + _climb.At.Z * loose)
            + carry * low + drawn
            + new Vector3(0.024f * _leaned * loose, -0.012f * Mathf.Abs(_leaned) * loose, 0)
            + new Vector3(0.045f, -0.035f, 0.05f) * _over
            // The arms do not follow the head all the way.
            - _walked * 0.35f
            + close
            + moved
            // Coming up to the eye, the gun swings in from below rather than sliding there.
            + new Vector3(0.004f, -0.016f, 0.014f) * half;
        _gun.Rotation = new(
            -_lag.At.Y * loose + _twist.At.X * loose + _weight.At.Y * 0.9f * loose + carryTurn.X * low + closeTurn.X + turned.X + drawnTurn.X
                + _climb.At.X * loose - 0.05f * half + drag.X + (0.006f + 0.05f * low) * fallLate * pace * loose,
            _lag.At.X * loose + _twist.At.Y * loose + (carryTurn.Y + late * 0.06f * pace) * low + closeTurn.Y + turned.Y
                + _climb.At.Y * loose - 0.009f * beat * pace * loose + drag.Y + drawnTurn.Y,
            // Turning about the sight line moves nothing off the target, so some of this stays when aimed.
            _lag.At.X * (0.25f + loose) * 1.5f + _twist.At.Z * (small || scoped ? 0.3f + 0.7f * loose : 0.85f + 0.15f * loose) + (0.08f * _leaned - 0.014f * across) * loose + 0.13f * late * pace * low + closeTurn.Z + turned.Z + carryTurn.Z * low
                + 0.11f * half + 0.014f * beat * pace * loose + drag.Z + drawnTurn.Z + HipCant * (1 - aim) * (1 - low));
        // A shot turns a rifle about the shoulder and a pistol about the wrist: the muzzle flips while the back end stays put.
        _shot += dt;
        // Up in a fiftieth of a second, then eased back down onto the target.
        float since = Mathf.Min(1, _shot / _shotLasts), risen = Mathf.Min(1, _shot / 0.02f), snap = risen * (1 - Ease(Mathf.Clamp((since - 0.1f) / 0.9f, 0, 1))) * aim;
        _gun.Rotation += new Vector3(_shotTurn * snap, 0, 0);
        _gun.Position += new Vector3(0, 0, 0.1f * _shotTurn * snap);
        var flip = Basis.FromEuler(new Vector3(_twist.At.X + _climb.At.X, _twist.At.Y + _climb.At.Y, 0) * loose + new Vector3(_shotTurn * snap, 0, 0));
        var pivot = small ? _model.Grip + new Vector3(0, -0.06f, 0.035f) : new Vector3(0, -0.06f, _model.Butt);
        _gun.Position += _gun.Basis * (flip.Inverse() * pivot - pivot);
        Focus(scoped ? 0 : aim, dt);

        _model.Aimed = g.Aim > 0.6f;
        _model.Look(Mathf.Clamp((g.Aim - 0.6f) / 0.4f, 0, 1), new Vector2(-_lag.At.X - _twist.At.Y * 2 + _weight.At.X * 3, _lag.At.Y + _twist.At.X * 3 + _weight.At.Y * 3 + _back.At.Z * 3) * 2.2f);
        MoveHands(reload, aim, g.Away, dt);
        if (_slung is not null)
        {
            _slungFor += dt;
            _slung.Transform = Slung(_slungFor);
            if (_slungFor > 0.5f) { _slung.QueueFree(); _slung = null; }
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

    /// <summary>A rifle let go: it swings on down and back across the body until it is out of sight.</summary>
    Transform3D Slung(float time)
    {
        float t = Mathf.Min(1, time / 0.34f), down = 0.35f * t + 0.65f * t * t;
        return new(new Basis(Vector3.Right, -0.5f * down) * _slungFrom.Basis, _slungFrom.Origin + new Vector3(-0.1f * down, -0.42f * down, 0.1f * down));
    }

    /// <summary>With the eye on the front sight, the stock right under it goes soft.</summary>
    void Focus(float aim, float dt)
    {
        if (!Style.High || Style.Now is null || GetParent() is not Camera3D eye || RenderingServer.GetCurrentRenderingMethod() != "forward_plus") return;
        _lens ??= new() { DofBlurNearDistance = 0.21f, DofBlurNearTransition = 0.15f };
        eye.Attributes ??= _lens;
        _lens.DofBlurNearEnabled = aim > 0.02f;
        _lens.DofBlurAmount = 0.045f * aim;
    }

    /// <summary>Sounds and knocks at the moments that matter: magazine out, magazine in, bolt home.</summary>
    void PlayReload(float now, int rounds)
    {
        if (now > 0 && _reload == 0) _empty = rounds == 0;
        bool Passed(float at) => _reload < at && now >= at;
        if (_empty && !_model.Belted && Passed(0.2f)) Drop();
        if (_model.Belted)
        {
            // The cover is thrown open, and slammed shut on the new belt.
            if (Passed(0.13f)) { Cue?.Invoke("magout"); _twist.Push(new(0.02f, 0, 0.02f)); _jolt.Push(new(0.002f, 0, 0.002f)); }
            if (Passed(0.775f)) { Cue?.Invoke("magin"); _weight.Push(new(0, -0.02f, 0)); _twist.Push(new(-0.05f, 0, -0.03f)); _jolt.Push(new(-0.004f, 0, -0.004f)); }
        }
        if (Passed(0.2f)) { Cue?.Invoke("magout"); _weight.Push(new(0, 0.012f, 0)); _twist.Push(new(-0.02f, 0.015f, -0.04f)); _jolt.Push(new(-0.002f, 0.001f, -0.003f)); }
        if (Passed(0.6f)) { Cue?.Invoke("magin"); _weight.Push(new(0, 0.03f, 0)); _twist.Push(new(0.05f, 0, 0.05f)); _jolt.Push(new(0.005f, 0, 0.006f)); }
        if (_empty && Passed(0.82f)) { Cue?.Invoke("bolt"); _back.Push(new(0, 0, -0.012f)); _twist.Push(new(-0.025f, 0, 0.03f)); _jolt.Push(new(0.0025f, -0.003f, -0.006f)); }
        _reload = now;
    }

    /// <summary>The head through a reload: down and toward the magazine, with a glance at the pouch, then back.</summary>
    static readonly Track HeadTurns = new((0, default), (0.12f, new(-0.008f, 0.006f, 0.014f)), (0.2f, new(-0.014f, 0.01f, 0.02f)), (0.33f, new(-0.02f, 0.018f, 0.028f)), (0.5f, new(-0.01f, 0.01f, 0.016f)),
        (0.59f, new(-0.006f, 0.006f, 0.01f)), (0.64f, new(0.004f, 0.002f, 0.004f)), (0.8f, new(-0.002f, -0.002f, -0.006f)), (1, default));

    static readonly Clip? PistolReload = Clip.Named("pistol_reload");

    /// <summary>Where the clip is at this share of a reload: its magazine leaves and goes home when the game's does, and an empty one stays up until the slide is home.</summary>
    float Share(float reload) => (_empty ? EmptyTiming : Timing)[reload].X;
    static readonly Track Timing = new((0, default), (0.2f, new(0.2f, 0, 0)), (0.34f, new(0.3f, 0, 0)), (0.6f, new(0.56f, 0, 0)), (0.7f, new(0.68f, 0, 0)), (0.86f, new(0.84f, 0, 0)), (1, new(1, 0, 0))),
        EmptyTiming = new((0, default), (0.2f, new(0.2f, 0, 0)), (0.34f, new(0.3f, 0, 0)), (0.6f, new(0.56f, 0, 0)), (0.83f, new(0.71f, 0, 0)), (0.93f, new(0.86f, 0, 0)), (1, new(1, 0, 0)));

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
        AroundGrip = Facing(new(0.3f, 0.12f, -0.95f), new(0.95f, 0.15f, 0.3f)), Slap = Facing(new(0.35f, 0.1f, -0.9f), new(0, 1, 0)), AtBolt = Facing(new(0.1f, 0.55f, -0.8f), new(1, -0.1f, 0.1f));

    /// <summary>The spent magazine of an empty gun slides out and falls past the view.</summary>
    void Drop()
    {
        _spent?.QueueFree();
        AddChild(_spent = (Node3D)_model.Magazine.Duplicate());
        _spent.Transform = _gun.Transform;
        _falling = _gun.Basis * new Vector3(0, -0.5f, 0.05f);
    }

    // How far through a crawl's cycle the left hand lets go of the ground. It comes down again at the end of it.
    const float Lift = 3.8f;

    /// <summary>The way a hand lying on the ground faces: along the arm, and tipped with the slope.</summary>
    Basis Flat() => new Basis(new Quaternion(Vector3.Up, _plantedUp)) * new Basis(Vector3.Up, _plantedYaw);

    /// <summary>Where a hand put down near here meets the ground, short of anything in the way, and which way the ground faces.</summary>
    (Vector3 At, Vector3 Up) Meet(Vector3 at, in PlayerState p)
    {
        var feet = p.Position.G();
        if (Ground is null) return (at with { Y = feet.Y }, Vector3.Up);
        var chest = feet + Vector3.Up * 0.32f;
        var out_ = (at with { Y = chest.Y }) - chest;
        if (Ground.Ray(chest.N(), (chest + out_ * 1.1f).N()) is { Hit: true } wall) out_ = out_.LimitLength(Mathf.Max(0.05f, chest.DistanceTo(wall.Point.G()) - 0.1f));
        at = chest + out_;
        var floor = Ground.Ray(at.N(), (at + Vector3.Down * 0.8f).N());
        return floor.Hit && floor.Normal.Y > 0.6f ? (floor.Point.G(), floor.Normal.G().Normalized()) : (at with { Y = feet.Y }, Vector3.Up);
    }

    /// <summary>The left hand of a crawl. It stays on one spot while the body is pulled past it, then swings ahead to the next.</summary>
    void Crawl(in PlayerState p, Vector3 eye, float yaw, float dt)
    {
        var facing = new Basis(Vector3.Up, yaw);
        var going = new Vector3(p.Velocity.X, 0, p.Velocity.Z);
        float rate = Mathf.Max(1, Movement.StrideRate(p.Speed)), through = Mathf.Clamp((p.Stride - Lift) / (Mathf.Tau - Lift), 0, 1);
        // Half of the pull is ahead of the middle and half behind, whichever way it goes.
        var ahead = facing.Inverse() * (going * ((1 - through) * (Mathf.Tau - Lift) + Lift / 2) / rate).LimitLength(0.9f);
        // It never crosses under the gun.
        var next = eye + facing * new Vector3(Mathf.Clamp(-0.21f + 0.5f * ahead.X, -0.42f, -0.16f), 0, -0.37f + ahead.Z);
        if (p.Stride > Lift || _planted == default)
        {
            (next, var up) = Meet(next, p);
            if (_planted == default) (_planted, _plantedUp, _plantedYaw) = p.Stride > Lift ? (Meet(eye + facing * new Vector3(-0.2f, 0, -0.45f), p).At, up, yaw) : (next, up, yaw);
            if (!_reaching) (_from, _landing) = (_planted, next.Y);
            // It feels its way onto a step rather than jumping up it.
            next.Y = _landing = Mathf.Lerp(_landing, next.Y, 1 - Mathf.Exp(-dt * 20));
            _plantedUp = _plantedUp.Lerp(up, 1 - Mathf.Exp(-dt * 12)).Normalized();
        }
        if (p.Stride > Lift)
        {
            _reaching = true;
            _planted = _from.Lerp(next, Ease(Mathf.Pow(through, 1.35f)));
            _plantedYaw = Mathf.LerpAngle(_plantedYaw, yaw, through);
            _raised = 0.1f * Mathf.Sin(Mathf.Sqrt(through) * Mathf.Pi);
        }
        else
        {
            (_reaching, _raised) = (false, 0);
            // Turning on the spot drags the hand round rather than twisting the arm.
            var aside = facing.Inverse() * (_planted - eye);
            _planted = eye + facing * (aside with { X = Mathf.Clamp(aside.X, -0.5f, -0.12f) });
        }
    }

    void MoveHands(float reload, float aim, float away, float dt)
    {
        // An empty gun holds its bolt back until it is released.
        bool held = _empty && reload is > 0 and < 0.82f;
        float rack = _model.Belted && _empty ? During(reload, 0.8f, 0.83f, 0.835f, 0.87f) : 0;
        if (reload <= 0) _model.Lifted = _was.Lifted * Ease(_cut);

        var left = _model.Guard;
        // Under a rifle's guard, or wrapped round the other hand on a pistol.
        var rest = _small ? AroundGrip : Quaternion.Identity;
        var turn = rest;
        float close = _small ? 0.85f : 0, open = 0;
        _model.Magazine.Transform = Transform3D.Identity;
        (_elbow, _pinch, _spread) = (0, 0, 0);
        if (reload > 0 && _model.Belted) BeltHands(reload, ref left, ref turn, ref close, ref open);
        else if (reload > 0)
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
                turn = turn.Slerp(AtBolt, over).Slerp(rest, back);
                open = During(reload, 0.7f, 0.75f, 0.88f, 0.95f);
                if (_small && PistolReload is { } clip)
                {
                    // The magazine falls by itself, so the hand goes straight down for the next and brings it to this pistol's own well.
                    // Then it closes round the grip again, and its thumb lets the slide go before the pistol comes down.
                    var (start, home, now) = (clip[0], clip[0.56f], clip[reload < 0.66f ? Share(reload) : Mathf.Lerp(Share(0.66f), 0.96f, Between(reload, 0.66f, 0.79f))]);
                    float meet = Between(reload, 0.36f, 0.56f) * (1 - Between(reload, 0.66f, 0.77f));
                    left = _model.Guard + (now.Left - start.Left) + (_model.Well - _model.Guard - (home.Left - start.Left)) * meet;
                    left += new Vector3(-0.02f, 0, 0) * During(reload, 0.64f, 0.71f, 0.72f, 0.79f);
                    turn = (now.LeftTurned * rest).Slerp(AtMagazine, meet);
                    // With the pistol rolled over, the forearm has to come in from the side to stay in line with the hand.
                    (open, _elbow) = (0, During(reload, 0.63f, 0.7f, 0.86f, 0.97f));
                }
            }
            else
            {
                float back = Between(reload, 0.69f, 0.84f);
                left = left.Lerp(_model.Guard, back) + new Vector3(-0.02f, -0.03f, 0) * Mathf.Sin(back * Mathf.Pi);
                turn = turn.Slerp(rest, back);
                open = During(reload, 0.7f, 0.74f, 0.79f, 0.85f);
            }
            float taken = _empty ? During(reload, 0.335f, 0.365f, 0.6f, 0.625f) : During(reload, 0.09f, 0.12f, 0.32f, 0.335f) + During(reload, 0.35f, 0.37f, 0.6f, 0.625f);
            close = Mathf.Max(close * Mathf.Max(1 - Between(reload, 0.015f, 0.05f), Between(reload, _small && _empty ? 0.72f : _empty ? 0.9f : 0.78f, _small && _empty ? 0.79f : _empty ? 0.97f : 0.86f)), taken);
            open = Mathf.Max(open, Between(reload, 0.015f, 0.04f) * (1 - taken) * (1 - Between(reload, 0.65f, 0.72f)));
            // The magazine is in the hand from the moment it is out until it is home. One from an empty gun is left to fall.
            if (reload is > 0.18f and < 0.6f)
            {
                var grip = new Transform3D(new(turn), left);
                // A fresh magazine goes in front edge first and is rocked back until it locks.
                float rock = 0.3f * Between(reload, 0.46f, 0.53f) * (1 - Between(reload, 0.565f, 0.6f));
                var lip = _model.Well + new Vector3(0, 0.1f, -0.025f);
                var rocked = new Transform3D(Basis.Identity, lip) * new Transform3D(new Basis(Vector3.Right, rock), Vector3.Zero) * new Transform3D(Basis.Identity, -lip);
                _model.Magazine.Transform = grip * new Transform3D(new(AtMagazine), _model.Well).AffineInverse() * rocked;
            }
            _model.Magazine.Visible = !_empty || reload is < 0.2f or > 0.34f;
        }
        else _model.Magazine.Visible = !_bare || _model.Belted;
        if (reload > 0) (_was.Left, _was.Hand, _was.Close, _was.Open, _was.Lifted) = (left, turn, close, open, _model.Lifted);
        else if (_cut > 0)
        {
            float still = Ease(_cut);
            (left, turn, close, open) = (left.Lerp(_was.Left, still), rest.Slerp(_was.Hand, still), Mathf.Lerp(close, _was.Close, still), Mathf.Lerp(open, Mathf.Max(0.5f, _was.Open), still));
        }
        // The fingers open, the palm slides back along the guard, and they close again.
        left += new Vector3(-0.006f, -0.012f, _small ? 0 : 0.04f) * _regrip;
        open = Mathf.Max(open, 0.75f * Mathf.Min(1, _regrip * 1.6f));
        _model.Bolt = _model.Belted ? 0.045f * Mathf.Max(_bolt, rack) : 0.045f * (held ? 1 : _bolt) + 0.006f * rack;
        var at = _gun.Transform;
        var (right, rightTurn) = (at * _model.Grip, at.Basis.GetRotationQuaternion());
        // An empty belt-fed gun is cocked by the right hand while the left holds it up.
        if (rack > 0 || _model.Belted && _empty && reload > 0) right = right.Lerp(at * new Vector3(0.05f, -0.088f, 0.03f + 0.045f * rack), During(reload, 0.765f, 0.8f, 0.87f, 0.91f));
        var (off, offTurn) = (at * left, (at.Basis * new Basis(turn)).GetRotationQuaternion());
        // The support hand lets go first when a weapon is put away, and finds it last when one comes up.
        float loose = _rising ? Between(away, 0.25f, 0.62f) : Between(away, 0.04f, _small ? 0.95f : 0.4f), leftFree = loose;
        var (leftGoes, leftTurns) = (new Vector3(-0.2f, -0.44f, -0.12f), Facing(new(0.4f, 0.1f, -0.9f), new(0.9f, 0.3f, 0)));
        if (_swap && !_small)
        {
            // Between rifle and pistol the left hand never leaves the rifle, and the right goes to the holster and back.
            leftFree = 0;
            float gone = Mathf.Lerp(Between(away, 0.34f, 0.68f), Between(away, 0.28f, 0.8f), _hung);
            right = right.Lerp(_tossed ? AtSide : AtHolster, gone) + new Vector3(0.03f, 0.01f, 0.02f) * Mathf.Sin(gone * Mathf.Pi);
            rightTurn = rightTurn.Slerp(Eulers(new(_tossed ? -0.5f : -1.1f, 0, 0.1f)), gone);
        }
        else if (_slung is not null)
        {
            // It lets the rifle down before it comes to the pistol.
            var hangs = Slung(_slungFor);
            float let = Between(_slungFor, 0.1f, 0.24f);
            leftGoes = (hangs * _slung.Guard).Lerp(leftGoes, let);
            leftTurns = hangs.Basis.GetRotationQuaternion().Slerp(leftTurns, let);
        }
        leftFree = _loosened = _loosened < 0 ? leftFree : Mathf.MoveToward(_loosened, leftFree, dt * 7.5f);
        _free = Mathf.MoveToward(_free, Throw > 0 ? 1 : 0, dt / (Throw > 0 ? 0.1f : 0.16f));
        if (Throw > 0)
        {
            float r = Mathf.Clamp(Throw * 2, 0, 1), u = Mathf.Clamp(Throw * 2 - 1, 0, 1);
            // Going over to the other way of throwing takes the arm a moment.
            float under = Ease(_under);
            var (ready, readyTurn) = (Ready[r].Lerp(Over.At.Lerp(Under.At, under), Between(r, 0.68f, 1)), Eulers(ReadyTurns[r]).Slerp(Over.Turn.Slerp(Under.Turn, under), Between(r, 0.66f, 0.96f)));
            // Never quite still while it is held.
            ready += new Vector3(Mathf.Sin(_time * 5.1f), Mathf.Sin(_time * 3.7f + 1), 0) * (0.0025f * Between(r, 0.9f, 1)) + new Vector3(Mathf.Sin(_time * 1.3f - 0.4f) * 0.006f, Mathf.Sin(_time * 2.1f - 0.5f) * 0.005f, 0) * Between(r, 0.85f, 1);
            (_rightAt, _rightTurn) = u > 0 ? (Hurl[u].Lerp(Lob[u], under), Eulers(HurlTurns[u]).Slerp(Eulers(LobTurns[u]), under)) : (ready, readyTurn);
            // The left hand takes the ring, tears it out, and then points the way for a full throw.
            var body = new Transform3D(new Basis(readyTurn) * new Basis(new Vector3(0, 0, 1), -0.25f), ready + new Basis(readyTurn) * new Vector3(-0.002f, 0.028f, -0.012f));
            var ring = body * Thrown.Ring;
            // It stays on the weapon until that is down.
            float to = _small ? Between(r, 0.08f, 0.44f) : Between(r, 0.22f, 0.47f), torn = Between(r, 0.57f, 0.68f), out_ = Between(r, 0.73f, 1) * (1 - Between(u, 0.02f, 0.48f));
            _leftAt = off.Lerp(ring - new Basis(AtRing) * Tips, to) + new Vector3(-0.1f, -0.055f, 0.05f) * torn;
            _leftAt = _leftAt.Lerp(new Vector3(-0.11f, -0.17f, -0.47f).Lerp(new(-0.13f, -0.2f, -0.37f), under), out_).Lerp(new(-0.21f, -0.35f, -0.12f), Between(u, 0, 0.52f));
            _leftTurn = offTurn.Slerp(AtRing, to).Slerp(Pointing.Slerp(AtRing, under), out_);
            // And it is back on a long weapon before that comes into view. A pistol is drawn by the other hand alone.
            float back = _small ? 0 : Between(u, 0.55f, 1);
            (_leftAt, _leftTurn) = (_leftAt.Lerp(off, back), _leftTurn.Slerp(offTurn, back));
            (close, open, _pinch) = (0, Mathf.Max((1 - under) * out_ * 0.9f, 0.8f * During(r, 0.2f, 0.28f, 0.36f, 0.46f)), During(r, 0.36f, 0.46f, 0.73f, 0.87f));
            _spread = Between(u, LetGo - 0.05f, LetGo + 0.06f);
            if (_grenade is not null && _ring is not null)
            {
                InHand = _held is not null || u < LetGo;
                if (!InHand && u > LetGo + 0.2f) _grenade.Visible = false;
                // Made ready, it is held still for the left hand, and then goes wherever the right one does.
                _grenade.Transform = u > 0 ? new Transform3D(new Basis(_rightTurn) * new Basis(new Vector3(0, 0, 1), -0.25f), _rightAt + new Basis(_rightTurn) * new Vector3(-0.002f, 0.028f, -0.012f)) : body;
                if (_grenade.Visible && IsInsideTree()) Palm = _grenade.GlobalTransform.Orthonormalized();
                // Out of the fuse it goes with the hand, and falls when the hand opens.
                float fallen = Between(r, 0.75f, 0.97f);
                var pin = _grenade.Transform.AffineInverse() * new Transform3D(Basis.Identity, new(0, -0.45f * fallen * fallen, 0)) * new Transform3D(new Basis(_leftTurn) * new Basis(Vector3.Up, 1.4f), _leftAt + new Basis(_leftTurn) * (Tips + new Vector3(0.006f, 0, -0.006f)));
                _ring.Transform = torn > 0 ? pin : new(new Basis(Vector3.Up, 1.4f), Thrown.Ring);
                _ring.Visible = fallen < 1;
            }
            if (!_pulled && r >= 0.62f) { _pulled = true; _jolt.Push(new(0.002f, 0.004f, 0.003f)); }
            if (!_let && u > 0) { _let = true; _jolt.Push(Toss ? default : new(-0.004f, 0.003f, 0.003f)); }
            leftFree = 1;
        }
        else if (_tossed && !_small) (_leftAt, _leftTurn) = (off, offTurn);
        else { (_leftAt, _leftTurn) = (leftGoes, leftTurns); if (loose > 0.5f) open = Mathf.Max(open, 0.4f * loose); }
        if (Throw <= 0) { InHand = false; Empty(); }
        float flat = 0, aside = 0;
        if (_touch is not null) _touch.Visible = false;
        if (_vault > 0 && Throw <= 0)
        {
            // Over a wall: the left hand goes flat on top of it, takes the weight as the body passes, and pushes off.
            float reach = Between(_vault, 0.02f, 0.2f), plant = reach * (1 - Between(_vault, 0.5f, 0.74f));
            var shoulder = new Vector3(-0.2f, -0.26f, 0.06f);
            var on = _vaultAt + new Vector3(-0.17f, 0.035f + 0.07f * (1 - reach), 0) - shoulder;
            // It is shown where the eye can follow it: no steeper below the view than the dipped head can see, until the body is past.
            var seen = _vaultAt + new Vector3(-0.17f, 0.035f + 0.07f * (1 - reach), 0);
            float ahead = Mathf.Max(-seen.Z, -seen.Y / 0.78f);
            seen.Z = Mathf.Lerp(-ahead, seen.Z, Between(_vault, 0.36f, 0.52f));
            on = seen - shoulder;
            _leftAt = shoulder + on.LimitLength(0.62f);
            _leftTurn = OnWall;
            (leftFree, flat) = (Mathf.Max(leftFree, plant), plant);
        }
        else if (_down > 0 && Throw <= 0)
        {
            // Down to the ground, as far as the arm goes with the shoulder behind it.
            const float far = 0.82f;
            float planted = Ease(_down);
            var shoulder = new Vector3(-0.2f, -0.26f, 0.06f);
            var down = _groundAt - shoulder;
            _leftAt = shoulder + down.LimitLength(far);
            // The wrist is bent back until the palm meets the ground, and the elbow goes out to the side to take the weight.
            _leftTurn = _level * Reaching.Slerp(OnGround, 1 - Mathf.Clamp((down.Length() - far) / 0.2f + _raised * 9, 0, 1));
            (leftFree, flat, aside) = (Mathf.Max(leftFree, _down), planted, planted);
            Touch(off.Lerp(_leftAt, Ease(leftFree)).DistanceTo(_groundAt) + _raised);
        }
        float free = Ease(_free);
        leftFree = Mathf.Max(Ease(leftFree), Throw > 0 ? free : Mathf.Min(free, 1));
        _flat = Mathf.MoveToward(_flat, flat, dt * 12);
        Fingers(5, close, open, _pinch, _flat);
        // The forefinger leaves the trigger to press the magazine catch.
        float press = reload > 0 && !_model.Belted ? 0.8f * During(reload, 0.14f, 0.175f, 0.2f, 0.25f) : 0;
        Fingers(2, free > 0.5f ? 0 : _flashLeft > 0 ? 1 : Mathf.Max(press, Mathf.Max(0, _bolt)), _spread * free, Throw > 0 ? free * (1 - _spread) : 0);
        // Drawn back to throw, the elbow is up and out to the side.
        float cocked = Throw > 0 ? Between(Throw * 2, 0.66f, 1) * (1 - Between(Throw * 2 - 1, 0.15f, 0.5f)) * (1 - Ease(_under)) : 0;
        Arm(0, Shoulder(new(0.2f, -0.24f - 0.02f * aim, 0.12f)), right.Lerp(_rightAt, free), new Vector3(0.55f, -1, 0.1f).Lerp(new(1, -0.45f, 0.3f), cocked), new(rightTurn.Slerp(_rightTurn, free)));
        // The wrist keeps turning the way round it started, even when the other way becomes the shorter one.
        var (holds, goes) = (Alike(offTurn, _holds), Alike(_leftTurn, _goes));
        if (leftFree is < 0.02f or > 0.98f) goes = Alike(goes, holds);
        (_holds, _goes) = (holds, goes);
        var (handAt, handTurn) = (off.Lerp(_leftAt, leftFree), Round(holds, goes, leftFree));
        // Called from one thing to another, it sets off from where it is.
        int errand = Throw > 0 ? 1 : _vault > 0 ? 2 : _down > 0 ? 3 : 0;
        if (errand != _errand && _errand >= 0) (_handSeam, _handLeft, _handCarry) = ((_hand.At - handAt, (_hand.Turn * handTurn.Inverse()).Normalized()), 1, (_handGoing - (errand < 2 ? (off - _offWas) / Mathf.Max(dt, 0.001f) : default)).LimitLength(4));
        _errand = errand;
        _handLeft = Mathf.MoveToward(_handLeft, 0, dt / 0.2f);
        _offWas = off;
        // What speed it had, beyond that of the weapon it is going to, is not lost at once either.
        var wasAt = _hand.At;
        _hand = (handAt + (_handSeam.At + _handCarry * (0.2f * (1 - _handLeft))) * Ease(_handLeft), (Quaternion.Identity.Slerp(_handSeam.Turn, Ease(_handLeft)) * handTurn).Normalized());
        _handGoing = (_hand.At - wasAt) / Mathf.Max(dt, 0.001f);
        Arm(3, Shoulder(new Vector3(-0.2f, -0.26f, 0.06f) + new Vector3(-0.04f, -0.02f, 0) * _elbow), _hand.At, new Vector3(-0.5f, -1, 0.1f).Lerp(new(-1, -0.42f, 0.3f), _elbow).Lerp(new(-1, -0.75f, 0.2f), aside), new(_hand.Turn));
    }

    /// <summary>The same turn, written the way that is nearer to another.</summary>
    static Quaternion Alike(Quaternion q, Quaternion to) => q.Dot(to) < 0 ? -q : q;

    /// <summary>Part of the way from one turn to another, the long way round if they are written so.</summary>
    static Quaternion Round(Quaternion a, Quaternion b, float t)
    {
        float dot = Mathf.Clamp(a.Dot(b), -1, 1), angle = Mathf.Acos(dot), sin = Mathf.Sin(angle);
        // All but opposite there is no one way round, so the shorter is as good as any.
        return sin < 0.02f ? a.Slerp(b, t) : (a * (Mathf.Sin((1 - t) * angle) / sin) + b * (Mathf.Sin(t * angle) / sin)).Normalized();
    }

    /// <summary>The left hand through a belt change: lift the cover, swap the box, lay the belt on the tray, and press the cover down.</summary>
    void BeltHands(float r, ref Vector3 left, ref Quaternion turn, ref float close, ref float open)
    {
        float lift = Between(r, 0.1f, 0.15f) * (1 - Between(r, 0.74f, 0.775f));
        // Thrown up, it shivers against its stop.
        _model.Lifted = 1.8f * lift + 0.07f * Mathf.Sin((r - 0.15f) * 260) * Mathf.Exp(-(r - 0.15f) * 60) * (r > 0.15f ? 1 : 0);
        var rest = turn;
        var (latch, tray, fetch) = (_model.Latch + new Vector3(-0.03f, 0.006f, 0.012f), new Vector3(-0.04f, -0.046f, -0.03f), _model.Well + Fetch[r]);
        float toLatch = Between(r, 0.02f, 0.09f), toBox = Between(r, 0.113f, 0.19f), toTray = Between(r, 0.625f, 0.68f), toCover = Between(r, 0.69f, 0.735f), home = Between(r, 0.8f, 0.93f);
        left = left.Lerp(latch, toLatch) + new Vector3(-0.03f, 0.03f, 0) * Mathf.Sin(toLatch * Mathf.Pi);
        left = left.Lerp(fetch, toBox).Lerp(tray, toTray) + new Vector3(-0.015f, 0.03f, 0) * Mathf.Sin(toTray * Mathf.Pi);
        // It is pulled down by its middle, which is nearer than its far end.
        left = left.Lerp(_model.Cover.Transform * new Vector3(-0.022f, -0.02f, 0.035f), toCover) + new Vector3(-0.02f, 0.02f, 0.02f) * Mathf.Sin(toCover * Mathf.Pi);
        left = left.Lerp(_model.Guard, home) + new Vector3(-0.03f, -0.02f, 0) * Mathf.Sin(home * Mathf.Pi);
        turn = rest.Slerp(OnTop, toLatch).Slerp(AtMagazine, toBox).Slerp(AtPouch, Between(r, 0.23f, 0.32f)).Slerp(AtMagazine, Between(r, 0.375f, 0.48f))
            .Slerp(OnTop, toTray).Slerp(rest, home);
        // Over the gun the elbow comes out a little, but stays low: any higher and the forearm lies across the view.
        _elbow = 0.3f * Mathf.Max(toLatch * (1 - toBox), toTray * (1 - home));
        float taken = During(r, 0.17f, 0.2f, 0.6f, 0.625f);
        close = taken;
        _pinch = During(r, 0.625f, 0.645f, 0.68f, 0.7f);
        open = Mathf.Max(0.8f * During(r, 0.04f, 0.09f, 0.12f, 0.16f), 0.9f * During(r, 0.7f, 0.735f, 0.79f, 0.84f)) * (1 - close);
        if (r is > 0.18f and < 0.6f) _model.Magazine.Transform = new Transform3D(new(turn), left) * new Transform3D(new(AtMagazine), _model.Well).AffineInverse();
        _model.Magazine.Visible = true;
    }

    static readonly Quaternion OnWall = Facing(new(0.3f, 0.05f, -0.95f), new(0, -1, 0));
    static readonly Quaternion OnGround = Facing(new(0.22f, 0, -0.97f), new(0, -1, 0)), Reaching = Facing(new(0.2f, 0.3f, -0.93f), new(0, -0.95f, -0.3f));
    static readonly Quaternion OnTop = Facing(new(0.36f, 0.3f, -0.88f), new(0.72f, -0.66f, 0.1f));
    // A belt-fed gun through a reload: held level enough to see into the feed, rolled over for the box, and knocked down by the cover.
    static readonly Track BeltMoves = new((0, default), (0.07f, new(-0.03f, 0.04f, -0.02f)), (0.125f, new(-0.03f, 0.036f, -0.02f)), (0.14f, new(-0.03f, 0.046f, -0.022f)), (0.18f, new(-0.04f, 0.05f, -0.04f)), (0.23f, new(-0.05f, 0.06f, -0.06f)), (0.58f, new(-0.05f, 0.064f, -0.06f)), (0.605f, new(-0.05f, 0.076f, -0.06f)),
        (0.66f, new(-0.032f, 0.042f, -0.024f)), (0.765f, new(-0.03f, 0.04f, -0.02f)), (0.785f, new(-0.03f, 0.022f, -0.02f)), (0.82f, new(-0.028f, 0.036f, -0.02f)), (0.88f, new(-0.02f, 0.026f, -0.014f)), (0.95f, new(0.002f, -0.006f, 0.003f)), (1, default));
    static readonly Track BeltTurns = new((0, default), (0.07f, new(0.1f, 0.2f, -0.12f)), (0.125f, new(0.1f, 0.2f, -0.12f)), (0.14f, new(0.14f, 0.2f, -0.1f)), (0.18f, new(0.18f, 0.22f, -0.3f)), (0.23f, new(0.26f, 0.24f, -0.55f)), (0.58f, new(0.28f, 0.24f, -0.58f)), (0.605f, new(0.34f, 0.22f, -0.52f)),
        (0.66f, new(0.12f, 0.2f, -0.14f)), (0.765f, new(0.1f, 0.2f, -0.12f)), (0.785f, new(0.03f, 0.2f, -0.12f)), (0.82f, new(0.1f, 0.18f, -0.1f)), (0.88f, new(0.06f, 0.1f, -0.06f)), (0.95f, new(-0.02f, -0.01f, 0.02f)), (1, default));

    // The body through a throw. Winding up, by how far the grenade is made ready: a look down at the pin, then the weight goes onto the back foot and the chest turns away.
    static readonly Track CoilLook = new((0, default), (0.28f, new(-0.018f, 0.012f, 0.008f)), (0.5f, new(-0.05f, 0.018f, 0.004f)), (0.6f, new(-0.046f, 0.01f, -0.004f)), (0.68f, new(-0.02f, -0.022f, -0.02f)), (0.88f, new(0.042f, -0.072f, -0.046f)), (1, new(0.046f, -0.078f, -0.05f)));
    static readonly Track CoilShift = new((0, default), (0.5f, new(0, -0.014f, -0.006f)), (0.62f, new(0.004f, -0.016f, 0)), (0.88f, new(0.04f, -0.026f, 0.075f)), (1, new(0.045f, -0.03f, 0.085f)));
    static readonly Track CoilShoulders = new((0, default), (0.5f, new(0, 0.1f, 0)), (0.62f, new(0, -0.05f, 0)), (0.88f, new(0.04f, -0.6f, -0.12f)), (1, new(0.05f, -0.66f, -0.14f)));
    // And by the seconds since it was let fly: the chest comes round first, the arm is dragged after it, and the head goes down and over the front foot before it comes up again.
    static readonly Track LooseLook = new((0, new(0.046f, -0.078f, -0.05f)), (0.045f, new(0.052f, -0.05f, -0.044f)), (0.11f, new(-0.03f, 0.03f, 0.016f)), (0.2f, new(-0.1f, 0.066f, 0.05f)), (0.3f, new(-0.084f, 0.056f, 0.042f)), (0.56f, new(0.01f, -0.006f, -0.006f)), (0.8f, default));
    static readonly Track LooseShift = new((0, new(0.045f, -0.03f, 0.085f)), (0.045f, new(0.032f, -0.034f, 0.045f)), (0.12f, new(-0.018f, -0.03f, -0.075f)), (0.21f, new(-0.045f, -0.056f, -0.12f)), (0.32f, new(-0.036f, -0.05f, -0.095f)), (0.6f, new(0, 0.005f, 0.006f)), (0.82f, default));
    static readonly Track LooseShoulders = new((0, new(0.05f, -0.66f, -0.14f)), (0.05f, new(0, -0.34f, 0)), (0.11f, new(-0.05f, 0.24f, 0.12f)), (0.2f, new(-0.1f, 0.6f, 0.16f)), (0.32f, new(-0.08f, 0.5f, 0.12f)), (0.6f, default));
    // Underarm it comes from the knees: down as the arm goes back, and up with it.
    static readonly Track DipLook = new((0, default), (0.28f, new(-0.018f, 0.012f, 0.008f)), (0.5f, new(-0.05f, 0.018f, 0.004f)), (0.64f, new(-0.046f, 0, -0.004f)), (0.9f, new(-0.034f, -0.034f, -0.024f)), (1, new(-0.03f, -0.036f, -0.026f)));
    static readonly Track DipShift = new((0, default), (0.5f, new(0, -0.014f, -0.006f)), (0.66f, new(0.002f, -0.026f, 0)), (0.9f, new(0.016f, -0.075f, 0.022f)), (1, new(0.018f, -0.08f, 0.024f)));
    static readonly Track DipShoulders = new((0, default), (0.5f, new(0, 0.1f, 0)), (0.9f, new(0, -0.3f, -0.16f)), (1, new(0, -0.32f, -0.17f)));
    static readonly Track RiseLook = new((0, new(-0.03f, -0.036f, -0.026f)), (0.05f, new(-0.042f, -0.026f, -0.022f)), (0.14f, new(0.018f, 0.016f, 0.012f)), (0.24f, new(0.034f, 0.022f, 0.016f)), (0.52f, new(-0.006f, 0, 0)), (0.75f, default));
    static readonly Track RiseShift = new((0, new(0.018f, -0.08f, 0.024f)), (0.05f, new(0.014f, -0.088f, 0.01f)), (0.15f, new(-0.01f, -0.016f, -0.055f)), (0.25f, new(-0.016f, 0.008f, -0.07f)), (0.55f, new(0, -0.004f, 0.003f)), (0.78f, default));
    static readonly Track RiseShoulders = new((0, new(0, -0.32f, -0.17f)), (0.06f, new(0, -0.18f, -0.1f)), (0.16f, new(0, 0.2f, 0.1f)), (0.28f, new(0, 0.26f, 0.12f)), (0.6f, default));

    /// <summary>The whole body through a throw: back and round with the shoulder, then forward ahead of the arm.</summary>
    void ThrowBody(float dt)
    {
        float r = Mathf.Clamp(Throw * 2, 0, 1), under = Ease(_under);
        // One let fly while the last is still settling starts from where that had got to.
        _flung = Throw > 0.5f && !_let ? 0 : _flung + dt;
        bool winds = Throw is > 0 and <= 0.5f;
        float since = _flung, held = winds ? Between(r, 0.9f, 1) : 0;
        Vector3 Of(Track over, Track below, float at) => over[at].Lerp(below[at], under);
        var (look, shift, shoulders) = (Of(LooseLook, RiseLook, since), Of(LooseShift, RiseShift, since), Of(LooseShoulders, RiseShoulders, since));
        if (winds)
        {
            look += Of(CoilLook, DipLook, r);
            shift += Of(CoilShift, DipShift, r);
            shoulders += Of(CoilShoulders, DipShoulders, r);
        }
        // Held there, the weight shifts from foot to foot and the chest goes on breathing.
        look += new Vector3(Mathf.Sin(_time * 2.1f) * 0.0035f, Mathf.Sin(_time * 1.3f) * 0.004f, Mathf.Sin(_time * 1.3f + 0.5f) * 0.004f) * held;
        shift += new Vector3(Mathf.Sin(_time * 1.3f) * 0.007f, Mathf.Sin(_time * 2.1f) * 0.004f, Mathf.Cos(_time * 1.3f) * 0.008f) * held;
        shoulders += new Vector3(Mathf.Sin(_time * 2.1f + 0.4f) * 0.02f, Mathf.Sin(_time * 1.3f - 0.3f) * 0.05f, 0) * held;
        // On the ground there is only the chest to throw with.
        float free = 1 - 0.55f * _lying, by = 1 - Mathf.Exp(-dt * (Throw > 0.5f ? 70 : 22));
        _hurled = (_hurled.Look.Lerp(look * free, by), _hurled.Shift.Lerp(shift * (free * free), by), _hurled.Shoulders.Lerp(shoulders, by));
    }

    /// <summary>A shoulder, turned with the chest about the spine below the neck.</summary>
    Vector3 Shoulder(Vector3 rests)
    {
        var spine = new Vector3(0, -0.3f, 0.1f);
        return spine + Basis.FromEuler(_hurled.Shoulders) * (rests - spine);
    }

    /// <summary>How far into the second half of a throw the fingers open. The grenade is on its way by then, so it is drawn in the hand until this and catches up.</summary>
    const float LetGo = Hitbox.LetsGo * 2 - 1;
    /// <summary>Whether the grenade is still to be seen in the hand.</summary>
    public bool InHand { get; private set; }
    /// <summary>Where it is, or was when it left.</summary>
    public Transform3D Palm { get; private set; } = Transform3D.Identity;
    /// <summary>From here on the grenade is drawn in the air. Until this is said the hand goes on showing it, so that it is never seen in neither place.</summary>
    public void Empty() { if (!InHand && _grenade is not null) _grenade.Visible = false; }

    static Quaternion Eulers(Vector3 turn) => Basis.FromEuler(turn).GetRotationQuaternion();

    // The right hand with a grenade, in the space of the eye: up from the belt to the middle of the chest where the left hand can get at the pin.
    static readonly Track Ready = new((0, new(0.2f, -0.46f, -0.2f)), (0.12f, new(0.19f, -0.46f, -0.2f)), (0.38f, new(0.075f, -0.2f, -0.37f)), (0.54f, new(0.072f, -0.195f, -0.37f)), (0.62f, new(0.082f, -0.185f, -0.365f)), (0.7f, new(0.09f, -0.19f, -0.36f)), (1, new(0.09f, -0.19f, -0.36f)));
    static readonly Track ReadyTurns = new((0, new(-0.5f, 0, 0)), (0.12f, new(-0.5f, 0, 0)), (0.38f, new(0.25f, 0.45f, 0.35f)), (0.54f, new(0.27f, 0.47f, 0.35f)), (0.62f, new(0.3f, 0.38f, 0.25f)), (1, new(0.3f, 0.38f, 0.25f)));
    // Wound up: beside the head for a full throw, low by the hip for a toss.
    static readonly (Vector3 At, Quaternion Turn) Over = (new(0.275f, 0.02f, -0.285f), Eulers(new(0.85f, 0.15f, -0.3f))), Under = (new(0.185f, -0.225f, -0.33f), Eulers(new(-0.35f, 0.1f, 0.15f)));
    // Letting go: left behind for a moment as the chest comes round, over the top, out in front, then down across the body.
    static readonly Track Hurl = new((0, Over.At), (0.13f, new(0.285f, 0.045f, -0.25f)), (0.28f, new(0.215f, 0.09f, -0.38f)), (0.38f, new(0.135f, 0.06f, -0.56f)), (0.5f, new(0.035f, -0.06f, -0.63f)), (0.67f, new(-0.07f, -0.22f, -0.55f)), (0.84f, new(-0.125f, -0.32f, -0.43f)), (1, new(-0.125f, -0.38f, -0.34f)));
    static readonly Track HurlTurns = new((0, new(0.85f, 0.15f, -0.3f)), (0.13f, new(1.05f, 0.14f, -0.32f)), (0.28f, new(0.75f, 0.08f, -0.18f)), (0.38f, new(0.35f, 0.05f, 0.1f)), (0.5f, new(0, 0.08f, 0.6f)), (0.67f, new(-0.35f, 0.32f, 0.95f)), (1, new(-0.7f, 0.75f, 1)));
    static readonly Track Lob = new((0, Under.At), (0.13f, new(0.2f, -0.3f, -0.27f)), (0.28f, new(0.19f, -0.25f, -0.44f)), (0.38f, new(0.168f, -0.175f, -0.56f)), (0.52f, new(0.14f, -0.08f, -0.63f)), (0.72f, new(0.13f, -0.1f, -0.61f)), (1, new(0.09f, -0.36f, -0.42f)));
    static readonly Track LobTurns = new((0, new(-0.35f, 0.1f, 0.15f)), (0.13f, new(-0.6f, 0.08f, 0.14f)), (0.28f, new(-0.15f, 0, 0.1f)), (0.38f, new(0.25f, 0, 0.1f)), (0.52f, new(0.65f, 0, 0.1f)), (0.72f, new(0.55f, 0, 0.1f)), (1, new(-0.25f, 0, 0.1f)));
    // Where the thumb and forefinger of the left hand meet, in the hand's own space.
    static readonly Vector3 Tips = new(0.012f, 0.03f, -0.034f);
    static readonly Quaternion AtRing = Facing(new(0.9f, 0.1f, -0.4f), new(0.1f, 0.3f, 0.95f)), Pointing = Facing(new(0.15f, 0.25f, -0.95f), new(0.9f, -0.3f, 0.1f));
    // A long gun off its sling: hanging muzzle down across the body, swung up and out, then seated.
    static readonly Track Sling = new((0, new(-0.12f, -0.32f, 0.08f)), (0.13f, new(-0.1f, -0.135f, 0.07f)), (0.36f, new(-0.05f, -0.06f, 0.06f)), (0.65f, new(-0.012f, -0.022f, 0.05f)), (0.85f, new(0, 0.006f, 0.02f)), (1, default));
    static readonly Track SlingTurns = new((0, new(-0.8f, 0.55f, 0.4f)), (0.13f, new(-0.42f, 0.55f, 0.42f)), (0.36f, new(-0.06f, 0.4f, 0.34f)), (0.65f, new(0.07f, 0.16f, 0.16f)), (0.85f, new(0.05f, 0.03f, 0.08f)), (1, default));
    // And let down on it, by how far away it is: rolled over toward the left hand, then swung down that side.
    // Lowered for a throw: the muzzle swings across to the left and the whole of it goes down after it.
    static readonly Track Lower = new((0, default), (0.14f, new(-0.02f, -0.004f, 0.01f)), (0.45f, new(-0.13f, -0.15f, 0.04f)), (0.75f, new(-0.2f, -0.36f, 0.08f)), (1, new(-0.22f, -0.46f, 0.1f)));
    static readonly Track LowerTurns = new((0, default), (0.14f, new(0.03f, 0.14f, 0.16f)), (0.45f, new(-0.16f, 0.5f, 0.5f)), (0.75f, new(-0.45f, 0.62f, 0.62f)), (1, new(-0.6f, 0.65f, 0.65f)));
    // A look at the gun: brought in and rolled to show its left side, then its right.
    static readonly Track Glance = new((0, default), (0.18f, new(-0.035f, 0.035f, 0.03f)), (0.4f, new(-0.04f, 0.042f, 0.035f)), (0.56f, new(-0.05f, 0.04f, 0.03f)), (0.76f, new(-0.052f, 0.035f, 0.03f)), (0.92f, new(0, -0.005f, 0.002f)), (1, default));
    static readonly Track GlanceTurns = new((0, default), (0.18f, new(0.14f, 0.26f, -0.5f)), (0.4f, new(0.17f, 0.32f, -0.58f)), (0.56f, new(0.12f, 0.5f, 0.42f)), (0.76f, new(0.15f, 0.55f, 0.5f)), (0.92f, new(-0.02f, -0.01f, -0.02f)), (1, default));
    // With a wall in front: drawn back to the chest and swung across it, muzzle up and to the left, clear of the wall and of most of the view.
    static readonly Track Press = new((0, default), (0.35f, new(0.006f, -0.006f, 0.08f)), (0.7f, new(0.025f, -0.035f, 0.14f)), (1, new(0.045f, -0.045f, 0.18f)));
    static readonly Track PressTurns = new((0, default), (0.35f, new(0.06f, 0.36f, 0.18f)), (0.7f, new(0.24f, 0.95f, 0.36f)), (1, new(0.36f, 1.28f, 0.44f)));
    static readonly Track Stow = new((0, default), (0.2f, new(-0.012f, 0.012f, 0.015f)), (0.55f, new(-0.07f, 0.002f, 0.02f)), (1, new(-0.17f, -0.05f, 0.02f)));
    static readonly Track StowTurns = new((0, default), (0.2f, new(0.06f, 0.12f, 0.16f)), (0.55f, new(0, 0.42f, 0.5f)), (1, new(-0.28f, 0.72f, 0.72f)));
    // Or only down by the side, out of the way of a rifle on its way up after a throw.
    static readonly Vector3 AtSide = new(0.17f, -0.42f, -0.14f);
    static readonly Vector3 AtHolster = new(0.22f, -0.5f, 0.02f);
    // A pistol out of its holster: up the side, level at the chest, then pressed out.
    static readonly Track Holster = new((0, new(0.14f, -0.3f, 0.3f)), (0.12f, new(0.125f, -0.17f, 0.24f)), (0.34f, new(0.06f, -0.05f, 0.18f)), (0.68f, new(0.012f, 0, 0.09f)), (1, default));
    static readonly Track HolsterTurns = new((0, new(-1.4f, 0, 0.15f)), (0.12f, new(-0.9f, 0, 0.2f)), (0.34f, new(-0.2f, 0.12f, 0.32f)), (0.68f, new(0.035f, 0.04f, 0.12f)), (1, default));

    /// <summary>How far a hand has gone from its usual grip to its other shapes.</summary>
    /// <summary>The soft shadow under a palm on the ground, which darkens as the hand comes down onto it.</summary>
    void Touch(float gap)
    {
        if (_touch is null)
        {
            var soft = new Gradient { Offsets = [0, 0.6f, 1], Colors = [new(0, 0, 0, 1), new(0, 0, 0, 0.72f), new(0, 0, 0, 0)] };
            var round = new GradientTexture2D { Gradient = soft, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.5f), Width = 64, Height = 64 };
            AddChild(_touch = new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new(0.27f, 0.33f) }, TopLevel = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoTexture = round },
            });
        }
        float near = Mathf.Clamp(1 - gap / 0.16f, 0, 1);
        _touch.Visible = near > 0;
        _touch.GlobalTransform = new(Flat() * Basis.FromScale(Vector3.One * (1.5f - 0.5f * near)), _planted + _plantedUp * 0.006f + Flat() * new Vector3(0.008f, 0, -0.02f));
        ((StandardMaterial3D)_touch.MaterialOverride).AlbedoColor = new(1, 1, 1, 0.95f * near * near);
    }

    void Fingers(int piece, float first, float second, float third = 0, float flat = 0)
    {
        if (_arms[piece].GetChildCount() == 0 || _arms[piece].GetChild(0) is not MeshInstance3D hand || hand.GetBlendShapeCount() == 0) return;
        flat = hand.GetBlendShapeCount() > 3 ? Mathf.Clamp(flat, 0, 1) : 0;
        third = hand.GetBlendShapeCount() > 2 ? Mathf.Clamp(third, 0, 1) * (1 - flat) : 0;
        float left = 1 - third - flat;
        hand.SetBlendShapeValue(0, Mathf.Clamp(first, 0, 1) * left);
        if (hand.GetBlendShapeCount() > 1) hand.SetBlendShapeValue(1, Mathf.Clamp(second, 0, 1 - Mathf.Clamp(first, 0, 1)) * left);
        if (hand.GetBlendShapeCount() > 2) hand.SetBlendShapeValue(2, third);
        if (hand.GetBlendShapeCount() > 3) hand.SetBlendShapeValue(3, flat);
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
        // The forearm turns with the hand, as the two bones in it do, so the cuff stays square to the wrist.
        Bone(_arms[first + 1], elbow, reached, (gun.X.Normalized() + Vector3.Right * 0.3f).Normalized());
        _arms[first + 2].Transform = new(gun, reached + (hand - wrist));
    }

    static void Bone(Node3D box, Vector3 from, Vector3 to, Vector3? right = null)
    {
        var q = Limb.Along(from.N(), to.N(), (right ?? Vector3.Right).N());
        box.Transform = new(new Basis(new Quaternion(q.X, q.Y, q.Z, q.W)), (from + to) / 2);
    }
}
