using Godot;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

/// <summary>Another player: a plain mannequin drawn from the very boxes that rounds are tested against.</summary>
public partial class Figure : Node3D
{
    static readonly Color[] Cloth = [new("b8633f"), new("3f7f8c"), new("8c8a3f"), new("7a5a94"), new("4d8a5b"), new("a34f6b"), new("5b6fa8"), new("9a7443")];
    static readonly Color Skin = new("cbb29a"), Vest = new("3a4036"), Metal = new("34383c");
    readonly List<MeshInstance3D> _parts = [], _vests = [];
    readonly MeshInstance3D _gun = new();
    Pose _pose;
    float _fall, _stride, _flinch;

    public Figure(int id, Kit kit)
    {
        TopLevel = true;
        var cloth = Cloth[id % Cloth.Length];
        foreach (var part in Hitbox.Parts(new Pose { Height = kit.Movement.StandHeight }, kit.Movement))
        {
            _parts.Add(Box(part.Half.G() * 2, part.Zone switch { Zone.Head => Skin, Zone.Legs => cloth.Darkened(0.35f), _ => cloth }));
            bool worn = kit.Armor.Zones.Contains(part.Zone);
            // Heavier armor looks thicker.
            var pad = 0.03f + kit.Armor.WeightKg * 0.004f;
            _vests.Add(worn ? Box(part.Half.G() * 2 + new Vector3(pad, 0.01f, pad), Vest) : null!);
        }
        _gun.Mesh = new BoxMesh { Size = new(0.045f, 0.075f, kit.Weapon.LengthM) };
        _gun.MaterialOverride = new StandardMaterial3D { AlbedoColor = Metal, Roughness = 0.6f };
        AddChild(_gun);
    }

    MeshInstance3D Box(Vector3 size, Color color)
    {
        var box = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f } };
        AddChild(box);
        return box;
    }

    public void Struck() => _flinch = 1;

    /// <summary>Returns true when a footstep should sound.</summary>
    public bool Show(in Pose pose, bool alive, Kit kit, float dt)
    {
        var m = kit.Movement;
        if (alive) (_pose, _fall) = (pose, 0);
        else
        {
            // Falling reuses the going-prone motion, only faster.
            _fall += dt * 2.6f;
            _pose.Height = Mathf.MoveToward(_pose.Height, m.ProneHeight - 0.12f, dt * 3.2f);
            _pose.Lean = Mathf.MoveToward(_pose.Lean, 0, dt * 4);
        }
        Visible = _fall < 6;
        _flinch = Mathf.Max(0, _flinch - dt * 6);

        var parts = Hitbox.Parts(_pose, m);
        for (int i = 0; i < parts.Length; i++)
        {
            var turn = new Quaternion(parts[i].Turn.X, parts[i].Turn.Y, parts[i].Turn.Z, parts[i].Turn.W);
            // Heights squash a little when crouching.
            var squash = new Vector3(1, parts[i].Half.Y * 2 / ((BoxMesh)_parts[i].Mesh).Size.Y, 1);
            var place = new Transform3D(new Basis(turn).ScaledLocal(squash), parts[i].Centre.G() + new Vector3(0, -0.03f * _flinch, 0));
            _parts[i].Transform = place;
            if (_vests[i] is { } vest) vest.Transform = place;
        }
        var chest = parts[1].Centre.G();
        var aim = new Basis(Vector3.Up, _pose.Yaw) * new Basis(Vector3.Right, _pose.Sprinting ? -0.6f : _pose.Reloading ? 0.5f : _pose.Pitch);
        var hold = _pose.Aiming ? new Vector3(0.03f, 0.2f, -0.42f) : new Vector3(0.14f, 0.02f, -0.38f);
        if (_pose.Height < m.CrouchHeight - 0.2f) hold = new(0.1f, 0.12f, -0.75f);
        _gun.Visible = alive;
        _gun.Transform = new(aim, chest + aim * hold);

        if (!alive || !_pose.Grounded) return false;
        _stride += new Vector2(_pose.Velocity.X, _pose.Velocity.Z).Length() * dt;
        if (_stride < (_pose.Sprinting ? 2.1f : 1.5f)) return false;
        _stride = 0;
        return true;
    }
}
