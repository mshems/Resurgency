using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// A weapon built from boxes to match its config: barrel length, suppressor and foregrip all show.
/// The sight line runs along this node's -Z axis. The magazine and bolt are separate so they can move.
/// </summary>
public partial class GunModel : Node3D
{
    static readonly Color Metal = new("34383c"), Furniture = new("6d7258"), Mark = new("e6b84f"), Brass = new("b98f45");
    public static readonly Vector3 Grip = new(0, -0.125f, 0.1f), Guard = new(-0.006f, -0.1f, -0.21f), Well = new(0, -0.2f, -0.02f), Handle = new(0.035f, -0.045f, 0.05f);
    /// <summary>The middle of the weapon, which is what a figure's pose places.</summary>
    public static readonly Vector3 Middle = new(0, -0.06f, -0.06f);

    readonly Node3D _bolt = new();
    readonly MeshInstance3D _flash;
    public Node3D Magazine { get; } = new();
    public float Muzzle { get; }
    public float Bolt { set => _bolt.Position = new(0, 0, value); }
    public bool Flash { set => _flash.Visible = value; }

    public GunModel(Kit kit)
    {
        float barrel = kit.Weapon.BarrelMm / 1000;
        // Heights are measured down from the sight line. The muzzle points along -Z.
        Part(new(0, -0.062f, 0.02f), new(0.042f, 0.06f, 0.21f), Metal);
        Part(new(0, -0.058f, -0.2f), new(0.05f, 0.05f, 0.23f), Furniture);
        Part(new(0, -0.058f, -0.085f - barrel / 2), new(0.016f, 0.016f, barrel), Metal);
        Part(new(0, -0.07f, 0.2f), new(0.03f, 0.035f, 0.16f), Metal);
        Part(new(0, -0.09f, 0.28f), new(0.036f, 0.1f, 0.04f), Furniture);
        Part(new(0, -0.13f, 0.085f), new(0.032f, 0.09f, 0.042f), Furniture, 0.35f);
        AddChild(Magazine);
        Part(new(0, -0.15f, -0.035f), new(0.026f, 0.14f, 0.056f), Metal.Lightened(0.08f), -0.18f, Magazine);
        Part(new(0, -0.082f, -0.025f), new(0.014f, 0.012f, 0.045f), Brass, 0, Magazine);
        AddChild(_bolt);
        Part(new(0.022f, -0.05f, 0.0f), new(0.006f, 0.018f, 0.07f), Metal.Lightened(0.25f), 0, _bolt);
        Part(new(0.029f, -0.05f, 0.025f), new(0.012f, 0.008f, 0.012f), Metal.Lightened(0.25f), 0, _bolt);
        // Rear notch: two posts. Front: one post with a painted tip, its top on the sight line.
        Part(new(-0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
        Part(new(0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
        Part(new(0, -0.017f, -0.295f), new(0.005f, 0.034f, 0.006f), Metal);
        Part(new(0, -0.003f, -0.2915f), new(0.004f, 0.006f, 0.002f), Mark);
        Muzzle = -0.085f - barrel;
        if (kit.AttachmentNames.Any(n => n.Contains("suppressor", StringComparison.OrdinalIgnoreCase)))
        {
            Part(new(0, -0.058f, Muzzle - 0.08f), new(0.036f, 0.036f, 0.17f), Metal);
            Muzzle -= 0.16f;
        }
        if (kit.AttachmentNames.Any(n => n.Contains("foregrip", StringComparison.OrdinalIgnoreCase)))
            Part(new(0, -0.12f, -0.24f), new(0.028f, 0.085f, 0.03f), Metal);
        _flash = new MeshInstance3D
        {
            Position = new(0, -0.058f, Muzzle - 0.05f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new SphereMesh { Radius = 0.035f, Height = 0.16f, RadialSegments = 8, Rings = 4 }, RotationDegrees = new(90, 0, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("ffe1a0"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        AddChild(_flash);
    }

    void Part(Vector3 at, Vector3 size, Color color, float tilt = 0, Node3D? on = null) => (on ?? this).AddChild(new MeshInstance3D
    {
        Position = at, Rotation = new(tilt, 0, 0), Mesh = new BoxMesh { Size = size },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.6f },
    });
}
