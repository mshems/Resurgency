using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// The rifle on screen. Its layers (lag, bob, kick, lowering) are visual only and never change movement.
/// The sights sit exactly on this node's -Z axis, so when aimed they show where the round goes.
/// </summary>
public partial class GunView : Node3D
{
    static readonly Color Metal = new("34383c"), Furniture = new("6d7258"), Mark = new("e6b84f");
    static readonly Vector3 Hip = new(0.15f, -0.17f, -0.36f), Sights = new(0, 0, -0.27f);
    readonly Node3D _gun = new();
    MeshInstance3D _flash = null!;
    OmniLight3D _light = null!;
    Vector2 _lag, _lastLook;
    float _bob, _kick, _flashLeft, _lower, _dip;

    public override void _Ready()
    {
        AddChild(_gun);
        _light = new OmniLight3D { LightColor = new("ffd08a"), OmniRange = 7, Visible = false };
        AddChild(_light);
    }

    public void Rebuild(Kit kit)
    {
        foreach (var child in _gun.GetChildren()) { _gun.RemoveChild(child); child.QueueFree(); }
        var w = kit.Weapon;
        float barrel = w.BarrelMm / 1000;
        // Heights are measured down from the sight line. The muzzle points along -Z.
        Part(new(0, -0.062f, 0.02f), new(0.042f, 0.06f, 0.21f), Metal);
        Part(new(0, -0.058f, -0.2f), new(0.05f, 0.05f, 0.23f), Furniture);
        Part(new(0, -0.058f, -0.085f - barrel / 2), new(0.016f, 0.016f, barrel), Metal);
        Part(new(0, -0.07f, 0.2f), new(0.03f, 0.035f, 0.16f), Metal);
        Part(new(0, -0.09f, 0.28f), new(0.036f, 0.1f, 0.04f), Furniture);
        Part(new(0, -0.13f, 0.085f), new(0.032f, 0.09f, 0.042f), Furniture, 0.35f);
        Part(new(0, -0.15f, -0.035f), new(0.026f, 0.14f, 0.056f), Metal, -0.18f);
        // Rear notch: two posts. Front: one post with a painted tip, its top on the sight line.
        Part(new(-0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
        Part(new(0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
        Part(new(0, -0.017f, -0.295f), new(0.005f, 0.034f, 0.006f), Metal);
        Part(new(0, -0.003f, -0.2915f), new(0.004f, 0.006f, 0.002f), Mark);
        float muzzle = -0.085f - barrel;
        if (kit.AttachmentNames.Any(n => n.Contains("suppressor", StringComparison.OrdinalIgnoreCase)))
        {
            Part(new(0, -0.058f, muzzle - 0.08f), new(0.036f, 0.036f, 0.17f), Metal);
            muzzle -= 0.16f;
        }
        if (kit.AttachmentNames.Any(n => n.Contains("foregrip", StringComparison.OrdinalIgnoreCase)))
            Part(new(0, -0.12f, -0.24f), new(0.028f, 0.085f, 0.03f), Metal);
        _flash = new MeshInstance3D
        {
            Position = new(0, -0.058f, muzzle - 0.05f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new SphereMesh { Radius = 0.035f, Height = 0.16f, RadialSegments = 8, Rings = 4 }, RotationDegrees = new(90, 0, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("ffe1a0"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        _gun.AddChild(_flash);
        _light.Position = new(0.1f, -0.05f, muzzle - 0.5f);
    }

    void Part(Vector3 at, Vector3 size, Color color, float tilt = 0) => _gun.AddChild(new MeshInstance3D
    {
        Position = at, Rotation = new(tilt, 0, 0), Mesh = new BoxMesh { Size = size },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.6f },
    });

    public void Fired(Kit kit)
    {
        _kick = kit.Weapon.Recoil.KickBackM;
        _flashLeft = kit.Weapon.Loudness < 0.6f ? 0 : 0.03f;
    }

    public void Show(in GunState g, in PlayerState p, Kit kit, Vector2 look, float dt)
    {
        var w = kit.Weapon;
        var turn = look - _lastLook;
        _lastLook = look;
        // Heavier guns trail further behind the view.
        _lag = (_lag - turn * 0.1f * w.WeightKg / 3.5f).LimitLength(0.05f) * Mathf.Exp(-dt * 11);
        _kick *= Mathf.Exp(-dt * 16);
        _bob += p.Grounded ? p.Speed * dt : 0;
        _lower = Mathf.Lerp(_lower, g.Lowered, 1 - Mathf.Exp(-dt * 22));
        float reload = g.ReloadLeft > 0 ? Mathf.Min(1, Mathf.Min(g.ReloadLeft, w.ReloadTimeS - g.ReloadLeft) * 5) : 0;
        _dip = Mathf.Lerp(_dip, reload, 1 - Mathf.Exp(-dt * 14));

        // Free aim and sway turn the whole gun around the eye, which is where rounds are aimed from.
        Rotation = new(g.FreeAim.Y + g.Sway.Y, g.FreeAim.X + g.Sway.X, 0);

        float aim = g.Aim * g.Aim * (3 - 2 * g.Aim), loose = 1 - aim * 0.92f;
        float pace = Mathf.Min(1, p.Speed / kit.Movement.RunSpeed), step = _bob * 2.1f;
        var bob = new Vector3(Mathf.Sin(step) * 0.009f, -Mathf.Abs(Mathf.Cos(step)) * 0.010f, 0) * pace * loose * (1 + _lower);
        _gun.Position = Hip.Lerp(Sights, aim) + bob
            + new Vector3(_lag.X * loose * 0.6f, -_lag.Y * loose * 0.6f, _kick * (1 - aim * 0.4f))
            + new Vector3(-0.05f, -0.05f, 0.06f) * _lower
            + new Vector3(0, -0.06f, 0.16f) * g.Blocked
            + new Vector3(0, -0.07f, 0.02f) * _dip;
        _gun.Rotation = new(
            -_lag.Y * loose + _kick * 0.5f * loose - 0.5f * _lower + 0.9f * g.Blocked + 0.25f * _dip,
            _lag.X * loose + 0.75f * _lower,
            _lag.X * loose * 1.5f - 0.3f * _dip);

        _flashLeft -= dt;
        _flash.Visible = _light.Visible = _flashLeft > 0;
    }
}
