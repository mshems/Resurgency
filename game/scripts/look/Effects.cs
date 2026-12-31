using Godot;

namespace Resurgency.Game;

/// <summary>Short-lived things for the dressed looks: dust and chips where a round lands, a ragged muzzle flash, spent cases.</summary>
public static class Effects
{
    static readonly Random R = new(3);
    static readonly QuadMesh Unit = new() { Size = Vector2.One };
    static readonly Dictionary<string, StandardMaterial3D> Paints = [];
    static float Any(float a, float b) => a + (float)R.NextDouble() * (b - a);

    static StandardMaterial3D Paint(string key, Func<StandardMaterial3D> make) => Paints.TryGetValue(key, out var p) ? p : Paints[key] = make();

    static Color Dust(string material) => material switch
    {
        "material.wood" => new("8a6f50"), "material.sand" => new("cbb486"), "material.steel" => new("8d8d8a"), "material.plaster" => new("d8c8ab"), _ => new("b9ac96"),
    };

    /// <summary>A sheet of four ragged puffs; pick says which.</summary>
    public static StandardMaterial3D Puff(Color color, Style style, int pick) => new()
    {
        AlbedoColor = color * style.Air, AlbedoTexture = Style.Picture("puff"), Uv1Scale = new(0.5f, 0.5f, 1), Uv1Offset = new(pick % 2 * 0.5f, pick / 2 % 2 * 0.5f, 0),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true,
        ProximityFadeEnabled = true, ProximityFadeDistance = 0.25f,
    };

    static void Drift(Node3D root, Vector3 at, Vector3 to, Color color, float from, float size, float time, Style style)
    {
        var paint = Puff(color, style, R.Next(4));
        var puff = new MeshInstance3D { Mesh = Unit, MaterialOverride = paint, Position = at, Scale = Vector3.One * from, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        root.AddChild(puff);
        var t = puff.CreateTween().SetParallel();
        t.TweenProperty(puff, "position", to, time).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        t.TweenProperty(puff, "scale", Vector3.One * size, time).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        t.TweenProperty(paint, "albedo_color:a", 0, time).SetEase(Tween.EaseType.In);
        t.Chain().TweenCallback(Callable.From(puff.QueueFree));
    }

    /// <summary>Dust, chips and a hole. Returns the hole, which the caller keeps count of.</summary>
    public static MeshInstance3D Impact(Node3D root, Vector3 at, Vector3 normal, string material, Style style)
    {
        if (normal.LengthSquared() < 0.5f) normal = Vector3.Up;
        var color = Dust(material);
        for (int i = 0; i < 3; i++)
            Drift(root, at + normal * 0.03f, at + normal * Any(0.18f, 0.6f) + new Vector3(Any(-0.15f, 0.15f), Any(-0.02f, 0.25f), Any(-0.15f, 0.15f)), color with { A = 0.7f }, 0.06f, Any(0.35f, 0.75f), Any(0.5f, 1.1f), style);
        for (int i = 0; i < 4; i++) Fling(root, at + normal * 0.02f, normal * Any(1, 3.2f) + new Vector3(Any(-1.2f, 1.2f), Any(0, 1.8f), Any(-1.2f, 1.2f)), Vector3.One * Any(0.003f, 0.011f), Chip(material, color), 0.6f);
        var up = Mathf.Abs(normal.Y) > 0.9f ? Vector3.Right : Vector3.Up;
        var hole = new MeshInstance3D
        {
            Mesh = Unit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Transform = new(Basis.LookingAt(-normal, up).Rotated(normal.Normalized(), Any(0, 6)).Scaled(Vector3.One * Any(0.075f, 0.12f)), at + normal * 0.012f),
            MaterialOverride = Paint("hole/" + material, () => new() { AlbedoColor = color.Lightened(0.1f), AlbedoTexture = Style.Picture("hole"), Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.5f, Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
        };
        root.AddChild(hole);
        return hole;
    }

    static StandardMaterial3D Chip(string material, Color color) => material == "material.steel"
        ? Paint("spark", () => new() { AlbedoColor = new Color(1, 0.75f, 0.35f) * 2.5f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded })
        : Paint("chip/" + material, () => new() { AlbedoColor = color, Roughness = 1 });

    static readonly BoxMesh Bit = new() { Size = Vector3.One };

    static void Fling(Node3D root, Vector3 at, Vector3 speed, Vector3 size, StandardMaterial3D paint, float life)
    {
        var bit = new MeshInstance3D { Mesh = Bit, MaterialOverride = paint, Position = at, Scale = size, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        root.AddChild(bit);
        var spin = new Vector3(Any(-20, 20), Any(-20, 20), Any(-20, 20));
        var t = bit.CreateTween();
        t.TweenMethod(Callable.From((float s) => { bit.Position = at + speed * s + Vector3.Down * 4.9f * s * s; bit.Rotation = spin * s; }), 0f, life, life);
        t.TweenCallback(Callable.From(bit.QueueFree));
    }

    /// <summary>A spent case thrown out to the right.</summary>
    public static void Case(Node3D root, Transform3D gun, Style style)
    {
        var brass = Paint("brass", () => new() { AlbedoColor = new("c79a4a"), Metallic = 0.7f, Roughness = 0.35f });
        Fling(root, gun * new Vector3(0.035f, -0.05f, 0), gun.Basis * new Vector3(Any(1.5f, 2.3f), Any(1.1f, 1.8f), Any(0.1f, 0.6f)), new(0.007f, 0.007f, 0.03f), brass, 0.7f);
        Drift(root, gun * new Vector3(0, -0.055f, -0.75f), gun * new Vector3(Any(-0.05f, 0.05f), 0.08f, -1.05f), new Color("cfcac0") with { A = 0.16f }, 0.05f, 0.4f, 0.5f, style);
    }

    /// <summary>Three crossed sheets, so the flash has a shape from every side.</summary>
    public static MeshInstance3D Flash(Vector3 at)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Sheet(Vector3 x, Vector3 y, Vector3 off)
        {
            foreach (var (u, v) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) }) { tool.SetUV(new(u, v)); tool.AddVertex(off + x * (u - 0.5f) + y * (v - 0.5f)); }
        }
        Sheet(new(0.26f, 0, 0), new(0, 0.26f, 0), Vector3.Zero);
        Sheet(new(0.17f, 0, 0), new(0, 0, 0.42f), new(0, 0, -0.1f));
        Sheet(new(0, 0.17f, 0), new(0, 0, 0.42f), new(0, 0, -0.1f));
        return new MeshInstance3D
        {
            Mesh = tool.Commit(), Position = at, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = Paint("flash", () => new() { AlbedoColor = new Color(1, 0.86f, 0.6f) * 2.2f, AlbedoTexture = Style.Picture("flash"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
        };
    }

    /// <summary>Dirt thrown up by a blast, on top of the usual flash and dust.</summary>
    public static void Blast(Node3D root, Vector3 at, Style style)
    {
        for (int i = 0; i < 26; i++)
        {
            var way = new Vector3(Any(-1, 1), Any(0.2f, 2.2f), Any(-1, 1));
            Drift(root, at + way * 0.3f, at + way * Any(1, 1.9f), new Color("5d5448").Lightened(Any(0, 0.3f)) with { A = 0.85f }, 0.7f, Any(1.6f, 3), Any(1.4f, 2.8f), style);
        }
        for (int i = 0; i < 40; i++) Fling(root, at + Vector3.Up * 0.1f, new Vector3(Any(-1, 1), Any(0.5f, 1.6f), Any(-1, 1)) * Any(3, 7), Vector3.One * Any(0.015f, 0.05f), i % 4 == 0 ? Chip("material.steel", default) : Chip("dirt", new("7a6a52")), Any(0.6f, 1.2f));
    }
}
