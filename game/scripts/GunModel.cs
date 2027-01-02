using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// A weapon built from boxes to match its config: shape, barrel, stock, magazine and everything fitted to it all show.
/// The sight line runs along this node's -Z axis. The magazine and bolt are separate so they can move.
/// </summary>
public partial class GunModel : Node3D
{
    static readonly Color Metal = new("34383c"), Mark = new("e6b84f"), Brass = new("b98f45");
    /// <summary>Where hands go: the grip, the support hand, the magazine well and the bolt handle.</summary>
    public Vector3 Grip { get; private set; } = new(0, -0.125f, 0.1f);
    public Vector3 Guard { get; private set; } = new(-0.006f, -0.1f, -0.21f);
    public Vector3 Well { get; private set; } = new(0, -0.2f, -0.02f);
    public Vector3 Handle { get; private set; } = new(0.035f, -0.045f, 0.05f);
    /// <summary>The middle of the weapon, which is what a figure's pose places.</summary>
    public Vector3 Middle { get; private set; } = new(0, -0.06f, -0.06f);

    readonly Node3D _bolt = new();
    readonly MeshInstance3D _flash;
    public Node3D Magazine { get; } = new();
    /// <summary>The feed cover of a belt-fed gun, with whatever is fitted on top of it.</summary>
    public Node3D Cover { get; } = new();
    public bool Belted { get; }
    static readonly Vector3 Hinge = new(0, -0.053f, -0.077f);
    /// <summary>Where a hand takes the cover to lift it, wherever the cover is now.</summary>
    public Vector3 Latch => Cover.Transform * new Vector3(0, -0.034f, 0.105f);
    /// <summary>How far the cover is lifted, in radians.</summary>
    public float Lifted { get; set { field = value; Cover.Transform = new Transform3D(Basis.Identity, Hinge) * new Transform3D(new Basis(Vector3.Right, -value), Vector3.Zero) * new Transform3D(Basis.Identity, -Hinge); } }
    /// <summary>Has a scope, which the eye goes closer to than to open sights.</summary>
    public bool Scoped { get; }
    public float Muzzle { get; private set; }
    /// <summary>Back end of the weapon.</summary>
    public float Butt { get; private set; }
    public float Bolt { set => _bolt.Position = new(0, 0, value); }
    public bool Flash { set { if (value && !_flash.Visible) _flash.Rotation = new(_flash.Rotation.X, 0, Style.Now is null ? 0 : GD.Randf() * 6); _flash.Visible = value; } }

    public GunModel(Kit kit)
    {
        var fitted = kit.Attachments.Select(a => a.Look).ToHashSet();
        var tint = Color.FromString(kit.Weapon.Look.Tint, new("6d7258"));
        bool optic = fitted.Contains(Fitting.Dot) || fitted.Contains(Fitting.Scope);
        AddChild(Magazine);
        AddChild(Cover);
        Belted = kit.Weapon.Look.Shape != Shape.Pistol && kit.Weapon.Look.Make == Make.Belt && Style.Now is not null;
        AddChild(_bolt);
        // Heights are measured down from the sight line. The muzzle points along -Z.
        var style = Style.Now;
        float bore = kit.Weapon.Look.Shape == Shape.Pistol ? style is not null ? DressedPistol(kit.Weapon, tint, optic, style) : Pistol(kit.Weapon, tint, optic) : style is not null ? DressedRifle(kit.Weapon, tint, optic, style) : Rifle(kit.Weapon, tint, optic);
        if (style is not null) DressedEnds(fitted, bore, style);
        if (style is null && fitted.Contains(Fitting.Suppressor))
        {
            Part(new(0, bore, Muzzle - 0.08f), new(0.036f, 0.036f, 0.17f), Metal);
            Muzzle -= 0.16f;
        }
        if (style is null && fitted.Contains(Fitting.Brake))
        {
            Part(new(0, bore, Muzzle - 0.02f), new(0.028f, 0.024f, 0.055f), Metal);
            Part(new(0, bore + 0.002f, Muzzle - 0.022f), new(0.03f, 0.01f, 0.01f), Brass.Darkened(0.5f));
            Muzzle -= 0.05f;
        }
        if (style is null && fitted.Contains(Fitting.Grip)) Part(new(0, -0.12f, Guard.Z - 0.03f), new(0.028f, 0.085f, 0.03f), Metal);
        int before = GetChildCount();
        if (fitted.Contains(Fitting.Dot)) DotSight();
        if (Scoped = fitted.Contains(Fitting.Scope)) Scope();
        // Sights fitted to a belt-fed gun sit on its cover and lift with it.
        if (Belted) foreach (var sight in GetChildren().Skip(before)) { RemoveChild(sight); Cover.AddChild(sight); }
        _flash = new MeshInstance3D
        {
            Position = new(0, bore, Muzzle - 0.05f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new SphereMesh { Radius = 0.035f, Height = 0.16f, RadialSegments = 8, Rings = 4 }, RotationDegrees = new(90, 0, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("ffe1a0"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        if (Style.Now is not null) { _flash.Free(); _flash = Effects.Flash(new(0, bore, Muzzle - 0.04f)); }
        AddChild(_flash);
    }

    float Rifle(WeaponStats w, Color tint, bool optic)
    {
        float barrel = w.BarrelMm / 1000, guard = w.Look.GuardMm / 1000, stock = w.Look.StockMm / 1000, magazine = w.Look.MagazineMm / 1000;
        const float front = -0.085f;
        Part(new(0, -0.062f, 0.02f), new(0.042f, 0.06f, 0.21f), Metal);
        Part(new(0, -0.058f, front - guard / 2), new(0.05f, 0.05f, guard), tint);
        Part(new(0, -0.058f, front - barrel / 2), new(0.016f, 0.016f, barrel), Metal);
        if (stock > 0)
        {
            Part(new(0, -0.07f, 0.12f + stock / 2), new(0.03f, 0.035f, stock), Metal);
            Part(new(0, -0.09f, 0.12f + stock), new(0.036f, 0.1f, 0.04f), tint);
        }
        Part(new(0, -0.13f, 0.085f), new(0.032f, 0.09f, 0.042f), tint, 0.35f);
        Part(new(0, -0.08f - magazine / 2, -0.035f - (magazine - 0.14f) * 0.1f), new(0.026f, magazine, 0.056f), Metal.Lightened(0.08f), -0.18f, Magazine);
        Part(new(0, -0.082f, -0.025f), new(0.014f, 0.012f, 0.045f), Brass, 0, Magazine);
        Part(new(0.022f, -0.05f, 0.0f), new(0.006f, 0.018f, 0.07f), Metal.Lightened(0.25f), 0, _bolt);
        Part(new(0.029f, -0.05f, 0.025f), new(0.012f, 0.008f, 0.012f), Metal.Lightened(0.25f), 0, _bolt);
        // Rear notch: two posts. Front: one post with a painted tip, its top on the sight line. They fold away under an optic.
        if (!optic)
        {
            float post = front - guard + 0.02f;
            Part(new(-0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
            Part(new(0.010f, -0.017f, 0.06f), new(0.006f, 0.038f, 0.01f), Metal);
            Part(new(0, -0.017f, post), new(0.005f, 0.034f, 0.006f), Metal);
            Part(new(0, -0.003f, post + 0.0035f), new(0.004f, 0.006f, 0.002f), Mark);
        }
        Guard = Guard with { Z = front - guard * 0.55f };
        (Muzzle, Butt) = (front - barrel, 0.14f + stock);
        return -0.058f;
    }

    float Pistol(WeaponStats w, Color tint, bool optic)
    {
        float barrel = w.BarrelMm / 1000, magazine = w.Look.MagazineMm / 1000;
        float slide = barrel + 0.065f, back = 0.045f;
        (Grip, Guard) = (new(0, -0.085f, 0.03f), new(-0.022f, -0.1f, 0.012f));
        (Well, Handle, Middle) = (new(0, -0.16f, 0.045f), new(0, -0.02f, 0.03f), new(0, -0.02f, -0.13f));
        Part(new(0, -0.026f, back - slide / 2), new(0.026f, 0.03f, slide), Metal.Lightened(0.06f), 0, _bolt);
        Part(new(0, -0.05f, back - slide / 2 + 0.005f), new(0.024f, 0.018f, slide - 0.02f), tint);
        Part(new(0, -0.028f, back - slide / 2 - 0.01f), new(0.012f, 0.012f, slide), Metal.Lightened(0.3f));
        Part(new(0, -0.1f, 0.026f), new(0.028f, 0.095f, 0.044f), tint, 0.22f);
        Part(new(0, -0.074f, -0.03f), new(0.008f, 0.03f, 0.036f), tint);
        Part(new(0, -0.055f - magazine / 2, 0.028f), new(0.02f, magazine, 0.032f), Metal.Lightened(0.12f), 0.22f, Magazine);
        Part(new(0, -0.052f, 0.018f), new(0.01f, 0.01f, 0.025f), Brass, 0, Magazine);
        if (!optic)
        {
            Part(new(-0.008f, -0.006f, 0.035f), new(0.005f, 0.012f, 0.006f), Metal);
            Part(new(0.008f, -0.006f, 0.035f), new(0.005f, 0.012f, 0.006f), Metal);
            Part(new(0, -0.006f, back - slide + 0.012f), new(0.004f, 0.012f, 0.005f), Mark);
        }
        (Muzzle, Butt) = (back - slide, back);
        return -0.028f;
    }

    /// <summary>A small open window with a glowing dot on the sight line.</summary>
    void DotSight()
    {
        if (Style.Now is { } style) { DressedDot(style); return; }
        Part(new(0, -0.028f, 0.0f), new(0.03f, 0.012f, 0.05f), Metal);
        Part(new(-0.019f, 0.0f, -0.01f), new(0.003f, 0.044f, 0.02f), Metal);
        Part(new(0.019f, 0.0f, -0.01f), new(0.003f, 0.044f, 0.02f), Metal);
        Part(new(0, 0.022f, -0.01f), new(0.041f, 0.003f, 0.02f), Metal);
        Glow(new(0, 0, -0.012f), new(0.0016f, 0.0016f, 0.0004f), new("ff3b2f"));
    }

    /// <summary>
    /// A hollow tube. Looking through it, only the eyepiece and the reticle are drawn; the rest of the tube would
    /// squeeze the picture to a pinhole at this distance.
    /// </summary>
    void Scope()
    {
        AddChild(_tube);
        AddChild(_reticle);
        if (Style.Now is { } style) DressedScope(style);
        else
        {
            Tube(0.075f, 0.03f, 0.025f, 0.023f);
            Tube(0.0f, 0.12f, 0.0165f, 0.0165f, _tube);
            Tube(-0.085f, 0.05f, 0.0165f, 0.025f, _tube);
            Part(new(0, -0.028f, -0.03f), new(0.014f, 0.026f, 0.018f), Metal, 0, _tube);
            Part(new(0, -0.028f, 0.035f), new(0.014f, 0.026f, 0.018f), Metal, 0, _tube);
            Part(new(0.021f, 0, 0), new(0.012f, 0.014f, 0.014f), Metal, 0, _tube);
        }
        if (Style.Now is null)
        {
            var ink = new Color("0c0d0e");
            // Fine lines with a gap at the middle, and thick ones toward the edge.
            foreach (int side in new[] { -1, 1 })
            {
                Glow(new(0.0075f * side, 0, 0), new(0.011f, 0.0003f, 0.0002f), ink, _reticle);
                Glow(new(0.024f * side, 0, 0), new(0.022f, 0.0013f, 0.0002f), ink, _reticle);
            }
            Glow(new(0, -0.0075f, 0), new(0.0003f, 0.011f, 0.0002f), ink, _reticle);
            Glow(new(0, -0.024f, 0), new(0.0013f, 0.022f, 0.0002f), ink, _reticle);
            Glow(default, new(0.0005f, 0.0005f, 0.0003f), new("ff3b2f"), _reticle);
        }
        Aimed = false;
    }

    readonly Node3D _tube = new(), _reticle = new();
    public bool Aimed { set => (_tube.Visible, _reticle.Visible) = (!value, value); }

    void Tube(float at, float length, float back, float front, Node3D? on = null) => (on ?? this).AddChild(new MeshInstance3D
    {
        Position = new(0, 0, at), RotationDegrees = new(-90, 0, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        Mesh = new CylinderMesh { TopRadius = front, BottomRadius = back, Height = length, CapTop = false, CapBottom = false, RadialSegments = 28, Rings = 1 },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new("22262a"), Roughness = 0.7f, CullMode = BaseMaterial3D.CullModeEnum.Disabled },
    });

    void Glow(Vector3 at, Vector3 size, Color color, Node3D? on = null) => (on ?? this).AddChild(new MeshInstance3D
    {
        Position = at, Mesh = new BoxMesh { Size = size }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        MaterialOverride = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    });

    void Part(Vector3 at, Vector3 size, Color color, float tilt = 0, Node3D? on = null) => (on ?? this).AddChild(new MeshInstance3D
    {
        Position = at, Rotation = new(tilt, 0, 0), Mesh = new BoxMesh { Size = size },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.6f },
    });
}
