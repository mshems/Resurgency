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
    Spring _kick = new(30, 0.7f), _knock = new(15, 0.5f);
    Vector3 _went, _gain;
    MeshInstance3D? _grenade;
    int _holds;
    Pose _pose;
    /// <summary>How long a body stays where it fell.</summary>
    const float Lies = 10;
    Vector3 _push, _gunGoing;
    Ragdoll? _body;
    float _dead, _flash, _bolt, _floor, _breath = GD.Randf() * 40;

    public static Color Cloth(int id) => Colors[id % Colors.Length];

    /// <param name="team">2 for bots, who all dress alike.</param>
    /// <param name="uniform">The color a side wears, when there are two.</param>
    /// <param name="name">Shown above the head of someone on your side.</param>
    public Figure(int id, Kit kit, int team = 0, string name = "", string? uniform = null)
    {
        TopLevel = true;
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
    public void Struck(Vector3 push = default) 
    {
        _push = push;
        _knock.Push((push.LimitLength(1.3f) * 0.06f) with { Y = -0.025f });
        // The muzzle is thrown off with the body.
        _kick.Push(new(-0.12f, 0, 0.015f));
    }

    /// <summary>Where the feet were last seen.</summary>
    public Vector3 Stands => _pose.Position.G();

    public void Fired(Kit kit)
    {
        _kick.Push(new(0.06f, 0, kit.Weapon.Recoil.KickBackM * 1.6f));
        _bolt = 1;
        _flash = kit.Weapon.Loudness < 0.6f ? 0 : 0.04f;
    }

    /// <summary>Returns true when a footstep should sound.</summary>
    public bool Show(in Pose pose, bool alive, Kit kit, float dt)
    {
        var m = kit.Movement;
        var last = _pose.Stride;
        if (alive) (_pose, _dead, _body, _breath) = (pose with { Breath = _breath, Give = Thrown(pose, dt) }, 0, null, _breath + dt * 1.6f);
        else Collapse(m, dt);
        Visible = _dead < Lies;
        if (!Visible) return false;
        if (_name is not null) (_name.Visible, _name.Position) = (alive, _pose.Position.G() + new Vector3(0, _pose.Height + 0.35f, 0));
        _bolt = Mathf.Max(0, _bolt - dt * 16);
        _flash -= dt;
        _kick.Step(dt);

        _gun.Visible = false;
        _gun = _guns[_pose.Sidearm && _guns.Length > 1 ? 1 : 0];
        _gun.Visible = true;
        if (_body is not null)
        {
            var fallen = _body.Fall(dt, GetWorld3D()?.DirectSpaceState);
            if (_bones is not null) _bones.Position = fallen[3].Origin;
            for (int i = 0; i < fallen.Length; i++)
            {
                if (_bones is not null) _bones.SetBonePose(i, fallen[i] with { Origin = fallen[i].Origin - _bones.Position });
                else { _parts[i].Transform = fallen[i]; if (_vests[i] is { } vest) vest.Transform = i == 0 ? fallen[i].TranslatedLocal(new(0, 0.036f, 0.012f)) : fallen[i]; }
            }
            if (_grenade is not null) _grenade.Visible = false;
            if (_guns[0] != _gun) Sling(fallen[1]);
            (_gun.Bolt, _gun.Flash, _gun.Magazine.Visible) = (0, false, true);
            return false;
        }
        var parts = Hitbox.Parts(_pose, m);
        // The skeleton walks with the body, so the engine can tell when it is out of sight.
        if (_bones is not null) _bones.Position = _pose.Position.G();
        for (int i = 0; i < parts.Length; i++)
        {
            // Heights squash a little when crouching.
            var squash = new Vector3(1, parts[i].Half.Y * 2 / _tall[i], 1);
            var place = new Transform3D(new Basis(Turn(parts[i].Turn)).ScaledLocal(squash), parts[i].Centre.G());
            if (_bones is not null) { _bones.SetBonePose(i, place with { Origin = place.Origin - _bones.Position }); continue; }
            _parts[i].Transform = place;
            if (_vests[i] is { } vest) vest.Transform = parts[i].Zone == Zone.Head ? place.TranslatedLocal(new(0, 0.036f, 0.012f)) : place;
        }
        if (_guns[0] != _gun) Sling(new(new Basis(Turn(parts[1].Turn)), parts[1].Centre.G()));
        Carry(kit, parts[6]);
        var (centre, turn) = Hitbox.Weapon(_pose, m);
        var basis = new Basis(Turn(turn) * new Quaternion(Vector3.Right, _kick.At.X));
        _gun.Transform = new(basis, centre.G() + basis * (new Vector3(0, 0, _kick.At.Z) - _gun.Middle));
        _gun.Bolt = 0.045f * _bolt;
        _gun.Flash = alive && _flash > 0;
        // The hand has the old magazine out of sight for the middle of a reload.
        _gun.Magazine.Visible = _pose.Reload is < 0.2f or > 0.56f;

        bool walking = alive && _pose.Grounded && new Vector2(_pose.Velocity.X, _pose.Velocity.Z).Length() > 0.5f;
        // Seen from outside, a foot lands a quarter of a cycle after it passes under the body.
        return walking && StepBetween(last + Mathf.Pi / 2, _pose.Stride + Mathf.Pi / 2);
    }

    /// <summary>How far the chest is thrown by being hit, and by setting off and stopping: people lean into both.</summary>
    Num.Vector3 Thrown(in Pose pose, float dt)
    {
        if (dt <= 0) return _pose.Give;
        var going = pose.Grounded ? (pose.Velocity with { Y = 0 }).G() : _went;
        _gain = _gain.Lerp((going - _went) / dt, 1 - Mathf.Exp(-dt * 9));
        _went = going;
        _knock.Step(dt);
        return (_knock.At + (_gain * 0.005f).LimitLength(0.045f)).LimitLength(0.09f).N();
    }

    /// <summary>The main weapon hangs in front while the short one is in hand.</summary>
    void Sling(Transform3D chest)
    {
        var turn = new Basis(Turn(Hitbox.SlungTurn));
        _guns[0].Transform = chest * new Transform3D(turn, Hitbox.Slung.G() - turn * _guns[0].Middle);
        (_guns[0].Visible, _guns[0].Flash) = (true, false);
    }

    /// <summary>The grenade in the right hand, until it leaves.</summary>
    void Carry(Kit kit, Part arm)
    {
        bool shown = _pose.Throw is > 0.08f and < 0.52f && _pose.Grenade > 0 && _pose.Grenade <= kit.Grenades.Count;
        if (shown && _holds != _pose.Grenade)
        {
            _grenade?.QueueFree();
            AddChild(_grenade = Game.Thrown.Model(kit.Grenades[(_holds = _pose.Grenade) - 1].Stats));
        }
        if (_grenade is null) return;
        _grenade.Visible = shown;
        var turn = new Basis(Turn(arm.Turn));
        _grenade.Transform = new(turn, arm.Centre.G() + turn * new Vector3(0, -arm.Half.Y - 0.06f, 0));
    }

    /// <summary>True when the walk cycle passed a point where a foot lands.</summary>
    public static bool StepBetween(float before, float after) => Mathf.FloorToInt(before / Mathf.Pi) != Mathf.FloorToInt(after / Mathf.Pi);

    static Quaternion Turn(Num.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W).Normalized();

    /// <summary>The body goes limp, and the weapon falls beside it.</summary>
    void Collapse(MovementStats m, float dt)
    {
        if (_body is null)
        {
            var push = _push == default ? new Vector3(Mathf.Sin(_pose.Yaw), 0, Mathf.Cos(_pose.Yaw)) * _twist : _push;
            _body = new(Hitbox.Parts(_pose, m), _pose.Velocity.G(), push, _twist);
            _gunGoing = _pose.Velocity.G() * 0.8f + push * 0.4f + new Vector3(0, 0.4f, 0);
            _floor = _pose.Position.Y;
            using var under = GetWorld3D()?.DirectSpaceState is { } space ? Ragdoll.Look(space, _gun.Position, _gun.Position + Vector3.Down * 6) : null;
            if (under is { Count: > 0 }) _floor = under["position"].AsVector3().Y;
        }
        _dead += dt;
        var at = _gun.Position;
        if (_gunGoing == default) return;
        _gunGoing.Y -= 9.8f * dt;
        at += _gunGoing * dt;
        if (at.Y <= _floor + 0.03f) (at.Y, _gunGoing) = (_floor + 0.03f, default);
        // It lands on its side.
        var flat = new Basis(Vector3.Up, _pose.Yaw + _twist) * new Basis(Vector3.Back, Mathf.Pi / 2);
        _gun.Transform = new(new Basis(_gun.Quaternion.Slerp(flat.GetRotationQuaternion(), _gunGoing == default ? 1 : 1 - Mathf.Exp(-dt * 6))), at);
    }
}
