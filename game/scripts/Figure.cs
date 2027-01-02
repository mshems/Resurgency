using Godot;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

/// <summary>Another player: a plain mannequin drawn from the very boxes that rounds are tested against.</summary>
public partial class Figure : Node3D
{
    static readonly Color[] Colors = [new("b8633f"), new("3f7f8c"), new("8c8a3f"), new("7a5a94"), new("4d8a5b"), new("a34f6b"), new("5b6fa8"), new("9a7443")];
    static readonly Color Skin = new("cbb29a"), Boot = new("2d2b28");
    readonly List<MeshInstance3D> _parts = [], _vests = [];
    readonly List<float> _tall = [];
    readonly Skeleton3D? _bones;
    readonly GunModel[] _guns;
    GunModel _gun;
    readonly float _twist;
    readonly Label3D? _name;
    Spring _kick = new(30, 0.7f), _knock = new(15, 0.5f), _hurt = new(14, 0.65f);
    // Being hit: what the body still holds on to, and how far it has got there. It folds fast and comes up slowly.
    Vector3 _held, _bent;
    Vector3 _shy, _ducked;            // where a round that went past close by has the head and shoulders go, and where they are
    float _alert;                     // how long they stay there
    // A step to stay upright: how long ago it began, which foot, and where to.
    float _catch = 9;
    int _foot;
    Vector3 _reach;
    // Standing about, people put a foot somewhere else now and then: how long until the next, how far along this one is, and where each has come to stand.
    float _restless = 4 + GD.Randf() * 9, _shuffle = 1, _idle;
    bool _shifts;
    Vector3 _from, _standsRight, _standsLeft;
    Vector3 _went, _gain;
    float _slowing, _sink, _fell, _stood, _climb, _calm = 9, _ease = 1;
    Num.Vector2 _treads;
    readonly float[] _steps = [float.MinValue, float.MinValue];
    Vector3 _packAt, _packGoing, _hang;
    MeshInstance3D? _grenade;
    int _holds;
    Pose _pose;
    Num.Vector3 _give;
    readonly MovementStats _movement;
    /// <summary>The body as it is drawn, flinching included: what a round on this screen is tested against.</summary>
    public Pose Shown => _pose;
    /// <summary>How long a body stays where it fell.</summary>
    const float Lies = 10;
    Vector3 _push;
    Zone _struck = Zone.Chest;
    Ragdoll? _body;
    Part[]? _now, _before;
    readonly Transform3D[] _hands = new Transform3D[2];
    float _moment, _dead, _flash, _bolt, _breath = GD.Randf() * 40;

    public static Color Cloth(int id) => Colors[id % Colors.Length];

    /// <param name="team">2 for bots, who all dress alike.</param>
    /// <param name="uniform">The color a side wears, when there are two.</param>
    /// <param name="name">Shown above the head of someone on your side.</param>
    public Figure(int id, Kit kit, int team = 0, string name = "", string? uniform = null)
    {
        TopLevel = true;
        _movement = kit.Movement;
        var cloth = uniform is not null ? new Color(uniform).Lightened(id % 4 * 0.05f) : team == 2 ? new Color("8a4a3a").Lightened(id % 4 * 0.04f) : Cloth(id);
        if (name != "") AddChild(_name = new Label3D
        {
            Text = name, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0007f, FontSize = 32, OutlineSize = 8,
            Modulate = new("a8d8ff"), OutlineModulate = new("23272b"), NoDepthTest = true,
        });
        _twist = GD.Randf() * 2 - 1;
        foreach (var part in Hitbox.Parts(new Pose { Height = kit.Movement.StandHeight }, kit.Movement))
        {
            _tall.Add(part.Half.Y * 2);
            if (Style.Now is not null) continue;
            bool boot = part.Zone == Zone.Legs && part.Half.Y < 0.05f;
            _parts.Add(Box(part.Half.G() * 2, part.Zone switch { Zone.Head => Skin, Zone.Legs => boot ? Boot : cloth.Darkened(0.35f), _ => cloth }));
            // Armor is drawn on exactly the parts it protects. A helmet leaves the face showing.
            var worn = kit.Armor.Over(part.Zone);
            if (worn is null) { _vests.Add(null!); continue; }
            float pad = worn.Look.PadMm / 1000;
            var size = part.Half.G() * 2 + new Vector3(pad, part.Zone == Zone.Head ? pad : 0.012f, pad);
            if (part.Zone == Zone.Head) size.Y *= 0.62f;
            _vests.Add(Box(size, Color.FromString(worn.Look.Tint, new("3a4036"))));
        }
        if (Style.Now is { } style) AddChild(_bones = People.Person(id, team == 2, uniform is null ? Cloth(id) : new(uniform), uniform is null ? null : new Color(uniform), kit.Armor, kit.Movement, style));
        _guns = kit.Sidearm is null ? [new GunModel(kit)] : [new GunModel(kit), new GunModel(kit.Sidearm)];
        foreach (var gun in _guns) { AddChild(gun); gun.Visible = false; }
        _gun = _guns[0];
    }

    MeshInstance3D Box(Vector3 size, Color color)
    {
        var box = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f } };
        AddChild(box);
        return box;
    }

    /// <param name="push">Which way the hit shoves the body, in m/s. It shows if this was the last one.</param>
    public void Struck(Vector3 push = default, Zone zone = Zone.Chest)
    {
        (_push, _struck) = (push, zone);
        // Where it lands decides what gives: a leg buckles, a belly folds, a shoulder is spun back, a head snaps away.
        var flat = (push with { Y = 0 }).LimitLength(1.3f);
        var side = new Vector3(flat.Z, 0, -flat.X) * (GD.Randf() < 0.5f ? 1 : -1);
        var much = zone switch
        {
            Zone.Legs => flat * 0.04f + side * 0.05f + new Vector3(0, -0.2f, 0),
            Zone.Stomach or Zone.Pelvis => flat * 0.11f + new Vector3(0, -0.17f, 0),
            Zone.Shoulders or Zone.Arms => flat * 0.07f + side * 0.11f + new Vector3(0, -0.07f, 0),
            Zone.Head => flat * 0.13f + new Vector3(0, -0.06f, 0),
            _ => flat * 0.15f + new Vector3(0, -0.14f, 0),
        };
        _hurt.Push(much * 0.4f);
        _held = (_held * 0.5f + much).LimitLength(0.3f);
        // Shoved off balance while standing, people put a foot out the way they are going.
        if (_catch > 0.9f && zone != Zone.Legs && flat.Length() > 0.8f && _went.Length() < 0.5f && _pose.Grounded)
        {
            var way = flat.Normalized();
            Vector3 Ball(int s) => Hitbox.Foot(_pose, _movement, s).Ball.G();
            _foot = (Ball(1) - Ball(-1)).Dot(way) > 0 ? 1 : -1;
            (_catch, _reach) = (0, way * 0.2f);
        }
        // The muzzle is thrown off with the body.
        _kick.Push(new(-0.12f, 0, 0.015f));
        _calm = Mathf.Min(_calm, 0.6f);
    }

    /// <summary>Where the feet were last seen.</summary>
    public Vector3 Stands => _pose.Position.G();

    /// <summary>Where the middle of the body is, also after it falls.</summary>
    public Vector3 Middle => _body?.Fallen().Parts[2].Origin ?? Stands;

    /// <summary>A round went past close by: head and shoulders go down and away from it before anybody has time to think, and come back up once it is quiet.</summary>
    /// <param name="near">1 right beside the head, 0 too far off to matter.</param>
    /// <param name="stays">How much longer than for a round they stay down, in seconds.</param>
    public void Passed(Vector3 away, float near, float stays = 0)
    {
        if (near <= 0) return;
        var aside = away with { Y = 0 };
        var goes = (aside.LengthSquared() > 1e-6f ? aside.Normalized() * 0.022f : default) + new Vector3(0, -0.085f, 0);
        // One after another they keep somebody down, but no further.
        _shy = (_shy * 0.6f + goes * near).LimitLength(0.09f);
        _alert = Mathf.Max(_alert, 0.16f + (0.2f + stays) * near);
    }

    public void Fired(Kit kit)
    {
        _kick.Push(new(0.06f, 0, kit.Weapon.Recoil.KickBackM * 1.6f));
        _calm = 0;
        // Whoever shoots back has pulled themselves together.
        _held *= 0.7f;
        _shy *= 0.7f;
        // The shoulder takes the shot, and the body rocks with a burst.
        _knock.Push(new Basis(Vector3.Up, _pose.Yaw) * new Vector3(GD.Randf() * 0.004f - 0.002f, 0.001f, 0.55f * kit.Weapon.Recoil.KickBackM));
        _bolt = 1;
        _flash = kit.Weapon.Loudness < 0.6f ? 0 : 0.04f;
    }

    /// <summary>Returns true when a footstep should sound.</summary>
    public bool Show(in Pose pose, bool alive, Kit kit, float dt)
    {
        var m = kit.Movement;
        var last = _pose.Stride;
        if (alive)
        {
            (_pose, _dead, _breath) = (pose, 0, _breath + dt * 1.6f);
            (_ease, _give) = (Eased(pose, dt), Thrown(pose, dt));
            _kick.Step(dt);
            Tread(pose, m, dt);
            _pose = Felt(pose);
            _body?.QueueFree();
            _body = null;
        }
        else Collapse(m, dt);
        Visible = _dead < Lies;
        if (!Visible) return false;
        if (_name is not null) (_name.Visible, _name.Position) = (alive, _pose.Position.G() + new Vector3(0, _pose.Height + 0.35f, 0));
        _bolt = Mathf.Max(0, _bolt - dt * 16);
        _flash -= dt;

        _gun.Visible = false;
        _gun = _guns[_pose.Sidearm && _guns.Length > 1 ? 1 : 0];
        _gun.Visible = true;
        if (_body is not null)
        {
            var (fallen, dropped) = _body.Fallen();
            _gun.Transform = dropped * new Transform3D(Basis.Identity, -Box(_gun).Middle);
            if (_bones is not null) _bones.Position = fallen[3].Origin;
            for (int i = 0; i < fallen.Length; i++)
            {
                if (_bones is not null)
                {
                    _bones.SetBonePose(i, fallen[i] with { Origin = fallen[i].Origin - _bones.Position });
                    if (i == 1) _bones.SetBonePose(People.Pack, fallen[i] with { Origin = fallen[i].Origin - _bones.Position });
                    if (i == 10) Holster(fallen[i]);
                    if (i is 12 or 15) _bones.SetBonePose(People.Toes + (i - 12) / 3, fallen[i] with { Origin = fallen[i].Origin - _bones.Position });
                }
                else { _parts[i].Transform = fallen[i]; if (_vests[i] is { } vest) vest.Transform = i == 0 ? fallen[i].TranslatedLocal(new(0, 0.036f, 0.012f)) : fallen[i]; }
            }
            // Hands go limp with the forearms.
            for (int i = 0; i < 2 && _bones is not null; i++) { var hand = fallen[6 + i * 3] * _hands[i]; _bones.SetBonePose(fallen.Length + i, hand with { Origin = hand.Origin - _bones.Position }); }
            if (_grenade is not null) _grenade.Visible = false;
            if (_guns[0] != _gun) Sling(fallen[1], m);
            (_gun.Bolt, _gun.Flash, _gun.Magazine.Visible) = (0, false, true);
            return false;
        }
        var parts = Hitbox.Parts(_pose, m);
        if (alive) (_before, _now, _moment) = (_now, parts, dt);
        // The skeleton walks with the body, so the engine can tell when it is out of sight.
        if (_bones is not null) _bones.Position = _pose.Position.G();
        for (int i = 0; i < parts.Length; i++)
        {
            // Heights squash a little when crouching.
            var squash = new Vector3(1, parts[i].Half.Y * 2 / _tall[i], 1);
            var place = new Transform3D(new Basis(Turn(parts[i].Turn)).ScaledLocal(squash), parts[i].Centre.G());
            if (_bones is not null)
            {
                _bones.SetBonePose(i, place with { Origin = place.Origin - _bones.Position });
                if (i == 10) Holster(place);
                if (i is 12 or 15) { var toes = People.Bent(place, _pose.Position.Y + (i == 12 ? _pose.Treads.X : _pose.Treads.Y)); _bones.SetBonePose(People.Toes + (i - 12) / 3, toes with { Origin = toes.Origin - _bones.Position }); }
                if (i == 1) _bones.SetBonePose(People.Pack, Hung(place, dt) with { Origin = place.Origin - _bones.Position + _hang });
                continue;
            }
            _parts[i].Transform = place;
            if (_vests[i] is { } vest) vest.Transform = parts[i].Zone == Zone.Head ? place.TranslatedLocal(new(0, 0.036f, 0.012f)) : place;
        }
        if (_bones is not null)
        {
            var (right, left) = Hitbox.Hands(_pose, m);
            for (int i = 0; i < 2; i++)
            {
                var (palm, turned) = i == 0 ? right : left;
                var hand = new Transform3D(new Basis(Turn(turned)), palm.G());
                _bones.SetBonePose(parts.Length + i, hand with { Origin = hand.Origin - _bones.Position });
                _hands[i] = new Transform3D(new Basis(Turn(parts[6 + i * 3].Turn)), parts[6 + i * 3].Centre.G()).AffineInverse() * hand;
            }
        }
        if (_guns[0] != _gun) Sling(new(new Basis(Turn(parts[1].Turn)), parts[1].Centre.G()), m);
        Carry(kit, parts[6]);
        var (centre, turn) = Hitbox.Weapon(_pose, m);
        var basis = new Basis(Turn(turn));
        _gun.Transform = new(basis, centre.G() - basis * _gun.Middle);
        _gun.Bolt = 0.045f * _bolt;
        _gun.Flash = alive && _flash > 0;
        // The old magazine goes to the pouch in the hand, and the new one comes from there.
        _gun.Magazine.Visible = _pose.Reload is < 0.31f or > 0.4f;
        _gun.Magazine.Transform = Transform3D.Identity;
        if (_pose.Reload is > 0.13f and < 0.6f)
        {
            var (palm, turned) = Hitbox.Hands(_pose, m).Left;
            var (well, grip) = Hitbox.AtWell(_pose.Sidearm);
            var middle = new Transform3D(Basis.Identity, -_gun.Middle);
            var held = new Transform3D(new Basis(Turn(turned)), palm.G()) * new Transform3D(new Basis(Turn(grip)), well.G()).AffineInverse();
            _gun.Magazine.Transform = (new Transform3D(new Basis(Turn(turn)), centre.G()) * middle).AffineInverse() * held * middle;
        }

        bool walking = alive && _pose.Grounded && new Vector2(_pose.Velocity.X, _pose.Velocity.Z).Length() > 0.5f;
        return walking && Steps.Landed(last, _pose);
    }

    /// <summary>How far the weapon has come down to rest: up at once to shoot or when hurt, and down again after a couple of quiet seconds.</summary>
    float Eased(in Pose pose, float dt)
    {
        if (pose.Aim > 0.05f || pose.Reload > 0 || pose.Throw > 0) _calm = Mathf.Min(_calm, 0.9f);
        _calm += dt;
        _ease = Mathf.MoveToward(_ease, _calm > 1.6f ? 1 : 0, dt * (_calm > 1.6f ? 1.8f : 9));
        return _ease;
    }

    /// <summary>What the feet stand on. Without it they stay as level as the ground under the middle of the body.</summary>
    public IWorld? Ground { get; set; }

    /// <summary>Finds the step under each foot. A foot on the ground stays on the one it came down on, and one on its way is over the next before it gets there.</summary>
    void Tread(in Pose pose, MovementStats m, float dt)
    {
        float at = pose.Position.Y;
        // Further off than this nobody can tell.
        bool near = Ground is not null && GetViewport()?.GetCamera3D() is { } eye && eye.GlobalPosition.DistanceSquaredTo(pose.Position.G()) < 40 * 40;
        var flat = pose with { Treads = default };
        for (int side = 1; side >= -1; side -= 2)
        {
            int i = side > 0 ? 0 : 1;
            float under = at, next = at;
            if (near && pose.Grounded && pose.Vault <= 0 && pose.Height > m.CrouchHeight - 0.05f && dt > 0)
            {
                var (ball, down) = Hitbox.Foot(flat, m, side);
                under = next = Below(ball, at);
                if (!down) next = Mathf.Max(under, Below(ball + (pose.Velocity with { Y = 0 }) * 0.07f, at));
            }
            // The step itself, not how far it is from the body, which goes up and down in between.
            // Nor is there one in the air: it would come down slower than somebody falling, and hold their feet up as they land.
            if (Mathf.Abs(_steps[i] - at) > 0.8f || dt <= 0 || !pose.Grounded) _steps[i] = next;
            _steps[i] = Mathf.Max(Mathf.MoveToward(_steps[i], next, dt * (next > _steps[i] ? 7 : 3.5f)), under - 0.03f);
            _treads[i] = _steps[i] - at;
        }
    }

    /// <summary>How high the ground is at a place, when there is any within a step or two of where the body stands.</summary>
    float Below(Num.Vector3 place, float at)
    {
        var from = place with { Y = at + 0.42f };
        var hit = Ground!.SweepBox(from, 0.045f, 0.05f, new(0, -0.9f, 0));
        return hit.Hit && hit.Travel.Y < -0.01f ? from.Y + hit.Travel.Y : at;
    }

    /// <summary>The short weapon is in its holster unless it is in hand.</summary>
    void Holster(Transform3D thigh) => _bones!.SetBonePose(People.Holstered, new(thigh.Basis.Scaled(Vector3.One * (_guns.Length > 1 && !_pose.Sidearm ? 1 : 0.001f)), thigh.Origin - _bones.Position));

    /// <summary>A pack is a weight on straps: it lags behind the back that carries it, bounces once when a foot comes down, and settles.</summary>
    Transform3D Hung(Transform3D chest, float dt)
    {
        if (dt <= 0 || _packAt.DistanceSquaredTo(chest.Origin) > 1) (_packAt, _packGoing) = (chest.Origin, Vector3.Zero);
        for (float left = Mathf.Min(dt, 0.1f); left > 0; left -= 0.008f)
        {
            float t = Mathf.Min(left, 0.008f);
            _packGoing += ((chest.Origin - _packAt) * 21 * 21 - _packGoing * 2 * 0.4f * 21) * t;
            _packAt += _packGoing * t;
        }
        var lag = (_packAt - chest.Origin).LimitLength(0.05f);
        _packAt = chest.Origin + lag;
        _hang = new Vector3(lag.X * 0.5f, lag.Y, lag.Z * 0.5f);
        var local = chest.Basis.Inverse() * lag;
        return new(chest.Basis * new Basis(Vector3.Right, local.Y * -2.2f) * new Basis(Vector3.Forward, local.X * 2.2f), chest.Origin);
    }

    /// <summary>How far the chest is thrown by being hit, and by setting off and stopping: people lean into both.</summary>
    Num.Vector3 Thrown(in Pose pose, float dt)
    {
        if (dt <= 0) return _give;
        var going = pose.Grounded ? (pose.Velocity with { Y = 0 }).G() : _went;
        _gain = _gain.Lerp((going - _went) / dt, 1 - Mathf.Exp(-dt * 9));
        _went = going;
        // Landing drops the chest and the weapon onto the knees.
        if (pose.Grounded && _fell > 0) _knock.Push(new(0, -0.006f * Mathf.Min(5, _fell), 0));
        // The ground takes the speed away a moment before the pose says that it is there. Over a wall the body is let down, and only the end of it counts.
        _fell = pose.Grounded ? 0 : pose.Vault > 0 ? -pose.Velocity.Y : Mathf.Max(_fell, -pose.Velocity.Y);
        _knock.Step(dt);
        _hurt.Step(dt);
        _alert -= dt;
        if (_alert <= 0) _shy *= Mathf.Exp(-dt * 4);
        _ducked = _ducked.Lerp(_shy, 1 - Mathf.Exp(-dt * (_alert > 0 ? 17 : 6)));
        _held *= Mathf.Exp(-dt * 2.1f);
        _bent = _bent.Lerp(_held, 1 - Mathf.Exp(-dt * 19));
        _catch += dt;
        Fidget(pose, dt);
        // Pulling up short, the knees take it: the body sinks as it brakes and comes back up once it stands.
        float braking = going.Length() < _slowing ? Mathf.Min(1, _gain.Length() / 14) : 0;
        _slowing = going.Length() + 0.01f;
        _sink = Mathf.Lerp(_sink, braking, 1 - Mathf.Exp(-dt * (braking > _sink ? 16 : 4.5f)));
        // A step is taken by the foot first: the body comes up after it on a bent knee, or down onto one, instead of jumping the height of the step at once.
        float stepped = pose.Position.Y - _stood;
        _stood = pose.Position.Y;
        _climb = pose.Grounded && _pose.Grounded && Mathf.Abs(stepped) is > 0.02f and < 0.5f ? Mathf.Clamp(_climb - stepped, -0.17f, 0.1f) : _climb;
        _climb *= Mathf.Exp(-dt * 13);
        return ((_knock.At + (_gain * 0.005f).LimitLength(0.045f) + new Vector3(0, -0.075f * _sink, 0)).LimitLength(0.11f) + new Vector3(0, _climb, 0) + _ducked + Pain.LimitLength(0.32f)).N();
    }

    void Fidget(in Pose pose, float dt)
    {
        bool idle = _ease >= 1 && pose.Grounded && (pose.Velocity with { Y = 0 }).Length() < 0.1f && pose.Height > _movement.StandHeight - 0.05f;
        _idle = Mathf.MoveToward(_idle, idle ? 1 : 0, dt * 3);
        if (_idle <= 0) { (_standsRight, _standsLeft, _shuffle) = (default, default, 1); return; }
        if (_shuffle < 1)
        {
            _shuffle = Mathf.Min(1, _shuffle + dt / 0.45f);
            return;
        }
        if (!idle || (_restless -= dt) > 0) return;
        (_restless, _shuffle, _shifts) = (7 + GD.Randf() * 10, 0, !_shifts);
        ref var stands = ref _shifts ? ref _standsRight : ref _standsLeft;
        _from = stands;
        stands = new Vector3(GD.Randf() - 0.5f, 0, GD.Randf() - 0.5f).LimitLength(0.5f) * 0.13f;
    }

    Vector3 Pain => _hurt.At + _bent;

    /// <summary>A pose with everything added that this figure feels: breath, rest, and the last hit. Rounds are tested against the same.</summary>
    public Pose Felt(Pose pose)
    {
        pose.Duck = Mathf.Min(1, -_ducked.Y / 0.085f);
        (pose.Breath, pose.Ease, pose.Give, pose.Treads) = (_breath, _ease, _give, pose.Grounded ? _treads : default);
        // Hurt, the arms go slack for a moment: the muzzle drops and swings off with the body before it is brought back up.
        pose.Jolt = new(_kick.At.X - Mathf.Min(0.5f, Pain.Length() * 1.9f), Mathf.Clamp(Pain.X * 1.8f, -0.4f, 0.4f), _kick.At.Z);
        float still = 1 - Mathf.SmoothStep(0.3f, 0.9f, (pose.Velocity with { Y = 0 }).Length());
        if (_idle > 0 && still > 0)
        {
            Vector3 Stands(bool moves, Vector3 to) => (moves && _shuffle < 1 ? _from.Lerp(to, Mathf.SmoothStep(0, 1, _shuffle)) + Vector3.Up * (0.05f * Mathf.Sin(_shuffle * Mathf.Pi)) : to) * (still * _idle);
            pose.Steps.Right += Stands(_shifts, _standsRight).N();
            pose.Steps.Left += Stands(!_shifts, _standsLeft).N();
        }
        if (_catch >= 0.95f || still <= 0 || !pose.Grounded || pose.Height < (_movement.CrouchHeight + _movement.StandHeight) / 2) return pose;
        float there = Mathf.SmoothStep(0, 0.17f, _catch) * (1 - Mathf.SmoothStep(0.65f, 0.92f, _catch));
        var off = (_reach * there + Vector3.Up * (0.07f * 4 * there * (1 - there))) * still;
        if (_foot > 0) pose.Steps.Right += off.N(); else pose.Steps.Left += off.N();
        return pose;
    }

    /// <summary>The main weapon hangs in front while the short one is in hand.</summary>
    void Sling(Transform3D chest, MovementStats m)
    {
        var (at, turned) = Hitbox.Hangs(_pose, m);
        var turn = new Basis(Turn(turned));
        _guns[0].Transform = chest * new Transform3D(turn, at.G() - turn * _guns[0].Middle);
        (_guns[0].Visible, _guns[0].Flash) = (true, false);
    }

    /// <summary>Where the grenade is that this person is about to throw, for as long as it is in the hand.</summary>
    public Transform3D? Holding => _dead <= 0 && IsVisibleInTree() && _pose.Throw > 0.3f && _pose.Throw < Hitbox.LetsGo && _grenade is { Visible: true } held ? held.GlobalTransform : null;

    /// <summary>The grenade in the right hand, until it leaves.</summary>
    void Carry(Kit kit, Part arm)
    {
        bool shown = _pose.Throw is > 0.08f and < Hitbox.LetsGo && _pose.Grenade > 0 && _pose.Grenade <= kit.Grenades.Count;
        if (shown && _holds != _pose.Grenade)
        {
            _grenade?.QueueFree();
            AddChild(_grenade = Game.Thrown.Model(kit.Grenades[(_holds = _pose.Grenade) - 1].Stats));
        }
        if (_grenade is null) return;
        _grenade.Visible = shown;
        var turn = new Basis(Turn(arm.Turn));
        // In the palm, with the fingers round it.
        _grenade.Transform = new(turn, Hitbox.Hands(_pose, kit.Movement).Right.Palm.G() + turn * new Vector3(0, -0.035f, 0));
    }

    /// <summary>True when the walk cycle passed a point where a foot lands.</summary>
    public static bool StepBetween(float before, float after) => Mathf.FloorToInt(before / Mathf.Pi) != Mathf.FloorToInt(after / Mathf.Pi);

    static Quaternion Turn(Num.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W).Normalized();

    /// <summary>The space a weapon takes up, from its sight line.</summary>
    static (Vector3 Middle, Vector3 Half) Box(GunModel gun) => (new(0, gun.Middle.Y, (gun.Muzzle + gun.Butt) / 2), new(0.025f, 0.075f, (gun.Butt - gun.Muzzle) / 2));

    /// <summary>The body goes down where it was last seen, still moving as it was, and the weapon slips from the hand.</summary>
    void Collapse(MovementStats m, float dt)
    {
        _dead += dt;
        if (_body is not null || GetWorld3D() is not { } world) return;
        var parts = _now ?? Hitbox.Parts(_pose, m);
        var (middle, half) = Box(_gun);
        AddChild(_body = new(world, parts, _before, _moment, _pose.Velocity.G(), _push, _struck, _twist, (_gun.Transform * new Transform3D(Basis.Identity, middle), half)));
        (_now, _before, _push, _struck) = (null, null, default, Zone.Chest);
    }
}
