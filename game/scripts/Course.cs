using Godot;

namespace Resurgency.Game;

/// <summary>A steel plate that flashes and reports when hit.</summary>
public partial class Target : StaticBody3D
{
    static readonly Color Idle = new("d9674a"), Struck = new("fff2c4");
    readonly StandardMaterial3D _paint = new() { AlbedoColor = Idle, Roughness = 0.7f };
    float _flash;
    public int Metres { get; init; }

    public override void _Ready()
    {
        var size = new Vector3(0.5f, 0.75f, 0.06f);
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = _paint });
        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
    }

    public void Strike() => _flash = 1;

    public override void _Process(double delta)
    {
        if (_flash <= 0) return;
        _flash = Mathf.Max(0, _flash - (float)delta * 3);
        _paint.AlbedoColor = Idle.Lerp(Struck, _flash);
    }
}

/// <summary>Builds the grey-box test yard. Each area exercises one part of the movement.</summary>
public static class Course
{
    public static readonly Vector3 Spawn = new(0, 0, 4);
    static readonly Color Floor = new("8b9094"), Wall = new("a9adaf"), Climb = new("c79a4b"), Low = new("4f8f8b"), Lean = new("7d78a8");

    static readonly Dictionary<string, Color> Looks = new()
    {
        ["material.concrete"] = new("a9adaf"), ["material.wood"] = new("a97c50"), ["material.sand"] = new("b8a77c"), ["material.steel"] = new("6f7c86"), ["material.plaster"] = new("d8d3c6"),
    };

    /// <summary>The group that everything overhead is in, so the view from above can hide it.</summary>
    public const string Roof = "roof";

    /// <summary>Builds a map file: the same boxes the server gives its bots.</summary>
    public static void Build(Node3D root, Sim.MapStats map)
    {
        if (Style.Now is { } style) { Dressing.Build(root, map, style); _bare = true; }
        foreach (var b in map.Boxes)
            Box(root, ((b.Min + b.Max) / 2).G(), (b.Max - b.Min).G(), Color.FromString(b.Color, Looks.GetValueOrDefault(b.Material, Wall)), b.Material);
        _bare = false;
    }

    public static void Build(Node3D root)
    {
        // Yard and outer walls.
        Box(root, new(0, -0.5f, -48), new(100, 1, 120), Floor);
        Box(root, new(0, 2, 12.5f), new(100, 4, 1), Wall);
        Box(root, new(0, 2, -108.5f), new(100, 4, 1), Wall);
        Box(root, new(-50.5f, 2, -48), new(1, 4, 121), Wall);
        Box(root, new(50.5f, 2, -48), new(1, 4, 121), Wall);

        // Run lane: a stripe every 5 m to judge speed, starting and stopping.
        Sign(root, new(0, 2.6f, -2), "RUN LANE");
        for (int m = 0; m <= 50; m += 5)
        {
            Paint(root, new(0, 0.005f, -m), new(4, 0.01f, m % 10 == 0 ? 0.14f : 0.06f));
            if (m % 10 == 0) Sign(root, new(2.6f, 0.3f, -m), $"{m} m", 48);
        }

        // Steps, ramp, ledges and gaps, to the left.
        Sign(root, new(-12, 3.4f, -2), "STEPS AND JUMPS");
        for (int i = 0; i < 8; i++) Box(root, new(-8, 0.1f * (i + 1), -4 - i * 0.4f), new(3, 0.2f * (i + 1), 0.4f), Climb, "material.wood");
        Box(root, new(-8, 0.8f, -9.2f), new(3, 1.6f, 4), Climb, "material.wood");
        Ramp(root, new(-8, 0, -11.2f), 3, 1.6f, 5);
        float[] ledges = [0.35f, 0.5f, 0.9f];
        for (int i = 0; i < ledges.Length; i++)
        {
            Box(root, new(-13 - i * 3, ledges[i] / 2, -6), new(2, ledges[i], 2), Climb, "material.wood");
            Sign(root, new(-13 - i * 3, ledges[i] + 0.35f, -6), $"{ledges[i]:0.00} m", 40);
        }
        float z = -20;
        foreach (var gap in new[] { 0f, 1.0f, 1.5f, 2.0f })
        {
            z -= gap;
            Box(root, new(-14, 0.4f, z - 1.5f), new(3, 0.8f, 3), Climb, "material.wood");
            if (gap > 0) Sign(root, new(-12, 0.6f, z + gap / 2), $"{gap:0.0} m gap", 40);
            z -= 3;
        }
        for (int i = 0; i < 2; i++) Box(root, new(-14, 0.2f * (2 - i), -19.8f + i * 0.4f), new(3, 0.4f * (2 - i), 0.4f), Climb, "material.wood");

        // Crouch and prone passages.
        Sign(root, new(10, 3.2f, -2), "CROUCH / PRONE");
        Tunnel(root, 8.5f, 1.3f);
        Tunnel(root, 12, 0.7f);

        // Corners and a window, for leaning and aiming.
        Sign(root, new(10, 3.2f, -16), "CORNERS");
        Box(root, new(8, 1.5f, -20), new(4, 3, 0.4f), Lean);
        Box(root, new(14, 1.5f, -20), new(4, 3, 0.4f), Lean);
        Box(root, new(11, 1.5f, -25), new(3, 3, 0.4f), Lean);
        Box(root, new(6.2f, 1.5f, -25), new(0.4f, 3, 10.4f), Lean);
        Box(root, new(15.8f, 1.5f, -25), new(0.4f, 3, 10.4f), Lean);
        Box(root, new(11, 0.55f, -30), new(9.2f, 1.1f, 0.4f), Lean);
        AddTarget(root, new(8.5f, 1.3f, -34), 0);
        AddTarget(root, new(13.5f, 1.3f, -34), 0);

        // Panels of different materials with a plate behind each: which rounds get through?
        Sign(root, new(-37, 3.4f, -8), "COVER");
        (string Label, string Material, float Cm, Color Color)[] panels =
        [
            ("Plasterboard 12 cm", "material.plaster", 12, new("d8d3c6")), ("Timber 10 cm", "material.wood", 10, new("a97c50")),
            ("Timber 20 cm", "material.wood", 20, new("8f6540")), ("Sandbag 25 cm", "material.sand", 25, new("b8a77c")),
            ("Steel 0.4 cm", "material.steel", 0.4f, new("6f7c86")), ("Concrete 15 cm", "material.concrete", 15, new("8b9094")),
        ];
        for (int i = 0; i < panels.Length; i++)
        {
            var (label, material, cm, color) = panels[i];
            float x = -30 - i * 2.8f;
            Box(root, new(x, 1.1f, -12 - cm / 200), new(1.8f, 2.2f, cm / 100), color, material);
            Sign(root, new(x, 2.45f, -12), label, 34);
            AddTarget(root, new(x, 1.35f, -14), 0);
        }

        // People-sized targets that the server places: see config/match/yard.json.
        Sign(root, new(43, 3.2f, -13), "ARMOR");

        // Firing range on the far right.
        Sign(root, new(32, 3.2f, -2), "RANGE");
        Box(root, new(32, 0.5f, -1), new(12, 1, 0.4f), Wall);
        int column = 0;
        foreach (var metres in new[] { 10, 25, 50, 100 })
        {
            var x = 27.5f + column++ * 3;
            Box(root, new(x, 0.45f, -metres), new(0.08f, 0.9f, 0.08f), Wall);
            AddTarget(root, new(x, 1.3f, -metres), metres);
            Sign(root, new(x, 2.1f + metres * 0.01f, -metres), $"{metres} m", 32 + metres);
        }
    }

    static void Tunnel(Node3D root, float x, float clear)
    {
        const float length = 6;
        Box(root, new(x - 0.9f, 0.9f, -8), new(0.2f, 1.8f, length), Low);
        Box(root, new(x + 0.9f, 0.9f, -8), new(0.2f, 1.8f, length), Low);
        Box(root, new(x, clear + (1.8f - clear) / 2, -8), new(1.6f, 1.8f - clear, length), Low);
        Sign(root, new(x, 2.1f, -4.9f), $"{clear:0.0} m", 40);
    }

    static void AddTarget(Node3D root, Vector3 at, int metres) => root.AddChild(new Target { Position = at, Metres = metres });

    /// <summary>Set while a dressed map is drawn separately, so boxes only collide.</summary>
    static bool _bare;

    static void Box(Node3D root, Vector3 centre, Vector3 size, Color color, string material = "material.concrete")
    {
        var body = new StaticBody3D { Position = centre };
        body.SetMeta("material", material);
        if (!_bare)
        {
            var mesh = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = Grid(color) };
            if (centre.Y - size.Y / 2 > Dressing.RoofFrom) mesh.AddToGroup(Roof);
            body.AddChild(mesh);
        }
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        root.AddChild(body);
    }

    /// <summary>A wedge whose high end faces the player's start.</summary>
    static void Ramp(Node3D root, Vector3 top, float width, float height, float length)
    {
        float w = width / 2;
        Vector3[] p = [new(-w, 0, 0), new(w, 0, 0), new(-w, height, 0), new(w, height, 0), new(-w, 0, -length), new(w, 0, -length)];
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var i in new[] { 2, 4, 5, 2, 5, 3, 0, 4, 2, 1, 3, 5 }) tool.AddVertex(p[i]);
        tool.GenerateNormals();
        var paint = Grid(Climb);
        paint.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        var body = new StaticBody3D { Position = top };
        body.SetMeta("material", "material.wood");
        body.AddChild(new MeshInstance3D { Mesh = tool.Commit(), MaterialOverride = paint });
        body.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = p } });
        root.AddChild(body);
    }

    static void Paint(Node3D root, Vector3 at, Vector3 size) => root.AddChild(new MeshInstance3D
    {
        Position = at,
        Mesh = new BoxMesh { Size = size },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new("f1ede2"), Roughness = 1 },
    });

    static void Sign(Node3D root, Vector3 at, string text, int size = 96) => root.AddChild(new Label3D
    {
        Position = at, Text = text, FontSize = size, PixelSize = 0.006f, OutlineSize = size / 6,
        Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Modulate = new("f6f3ea"), OutlineModulate = new("2b2f33"),
    });

    static ImageTexture? _grid;

    /// <summary>One-metre grid with a faint half-metre line, so distances can be read by eye.</summary>
    static StandardMaterial3D Grid(Color color)
    {
        if (_grid is null)
        {
            var image = Image.CreateEmpty(256, 256, true, Image.Format.Rgb8);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                {
                    bool major = x < 3 || y < 3, minor = x is >= 127 and < 129 || y is >= 127 and < 129;
                    float v = major ? 0.72f : minor ? 0.9f : 1;
                    image.SetPixel(x, y, new Color(v, v, v));
                }
            image.GenerateMipmaps();
            _grid = ImageTexture.CreateFromImage(image);
        }
        return new StandardMaterial3D
        {
            AlbedoColor = color, AlbedoTexture = _grid, Roughness = 0.95f, Uv1Triplanar = true, Uv1WorldTriplanar = true,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }
}
