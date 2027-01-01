using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>What moves in the air of a map: wind, dust carried along the streets, motes, scraps of paper, fires with their smoke, and birds.</summary>
public sealed partial class Weather : Node3D
{
    readonly Style? _style;
    readonly MapStats? _map;
    readonly Random _r = new(4);
    readonly List<(OmniLight3D Light, float Power, float Luck)> _fires = [];
    GpuParticles3D? _motes, _sheets, _scraps;
    double _time, _blown;
    float _used = -1;
    Camera3D? _eye;

    public Weather() { }
    public Weather(Style style, MapStats map) => (_style, _map) = (style, map);

    static readonly Vector2 Toward = new Vector2(0.82f, -0.57f).Normalized();
    float R(float a, float b) => a + (float)_r.NextDouble() * (b - a);

    public override void _Ready()
    {
        if (_style is null || _map is null) return;
        if (Style.High) _motes = Motes();
        _sheets = Sheets();
        _scraps = Scraps();
        foreach (var p in _map.Props)
        {
            var at = new Vector3(p.At[0], p.At[1], p.At[2]);
            if (p.Kind == "column") Smoke(at, p.Size * 9, p.Size * 26, 26, 70, new("4a423b"), 0.55f);
            if (p.Kind == "fire") Fire(at, p.Size);
        }
        Birds(new(0, 27, 22), 16); Birds(new(-20, 30, -70), 11);
    }

    ShaderMaterial Puff(Color tone, float soft, bool outdoors)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/puff.gdshader") };
        m.SetShaderParameter("puffs", Style.Picture("puff")); m.SetShaderParameter("tone", tone * _style!.Air); m.SetShaderParameter("soft", soft); m.SetShaderParameter("outdoors", outdoors ? 1f : 0f);
        return m;
    }

    static Curve Line(params (float At, float Value)[] points)
    {
        var c = new Curve { MaxValue = Mathf.Max(1, points.Max(p => p.Value)) };
        foreach (var (at, value) in points) c.AddPoint(new(at, value));
        return c;
    }

    static GradientTexture1D Fade(Color tint, params (float At, float Alpha)[] stops) =>
        new() { Gradient = new Gradient { Offsets = [.. stops.Select(s => s.At)], Colors = [.. stops.Select(s => tint with { A = s.Alpha })] } };

    /// <summary>Specks that hang in the air round the eye and catch the light.</summary>
    GpuParticles3D Motes()
    {
        var bright = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, VertexColorUseAsAlbedo = true, AlbedoColor = new Color("ffeccb") * _style!.Air * 1.3f,
            AlbedoTexture = Style.Picture("puff"), Uv1Scale = new(0.5f, 0.5f, 1), BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha, DistanceFadeMinDistance = 0.25f, DistanceFadeMaxDistance = 1,
        };
        return Add(new GpuParticles3D
        {
            Amount = 420, Lifetime = 7, Preprocess = 5, LocalCoords = false, VisibilityAabb = new(new(-12, -6, -12), new(24, 12, 24)), DrawPass1 = new QuadMesh { Size = Vector2.One * 0.011f, Material = bright },
            ProcessMaterial = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new(7, 2.6f, 7), Gravity = new(0.05f, -0.01f, -0.03f), Direction = new(Toward.X, 0.1f, Toward.Y), Spread = 60, InitialVelocityMin = 0.05f, InitialVelocityMax = 0.35f,
                ScaleMin = 0.5f, ScaleMax = 1.8f, ColorRamp = Fade(Colors.White, (0, 0), (0.2f, 0.55f), (0.75f, 0.5f), (1, 0)), TurbulenceEnabled = true, TurbulenceNoiseStrength = 0.4f, TurbulenceNoiseScale = 2.5f, TurbulenceInfluenceMin = 0.03f, TurbulenceInfluenceMax = 0.09f,
            },
        });
    }

    /// <summary>Thin dust that the wind carries along the ground, seen best against the sun.</summary>
    GpuParticles3D Sheets() => Add(new GpuParticles3D
    {
        Amount = Style.High ? 70 : 24, Lifetime = 7, Preprocess = 7, LocalCoords = false, VisibilityAabb = new(new(-60, -12, -60), new(120, 24, 120)), DrawPass1 = new QuadMesh { Size = Vector2.One, Material = Puff(new("dcc49b"), 1.6f, true) },
        ProcessMaterial = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new(34, 1.1f, 34), Gravity = Vector3.Zero, Direction = new(Toward.X, 0.05f, Toward.Y), Spread = 14, InitialVelocityMin = 1.4f, InitialVelocityMax = 3.6f,
            ScaleMin = 3, ScaleMax = 8.5f, ScaleCurve = new CurveTexture { Curve = Line((0, 0.45f), (1, 1)) }, AngleMin = 0, AngleMax = 360, AngularVelocityMin = -9, AngularVelocityMax = 9, ColorRamp = Fade(Colors.White, (0, 0), (0.3f, 0.085f), (0.65f, 0.07f), (1, 0)),
        },
    });

    /// <summary>Paper and leaves that tumble along the street.</summary>
    GpuParticles3D Scraps()
    {
        var paper = new StandardMaterial3D { AlbedoColor = new("c9bb98"), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true };
        return Add(new GpuParticles3D
        {
            Amount = Style.High ? 34 : 12, Lifetime = 9, Preprocess = 9, LocalCoords = false, VisibilityAabb = new(new(-50, -12, -50), new(100, 24, 100)), TransformAlign = GpuParticles3D.TransformAlignEnum.Disabled, DrawPass1 = new QuadMesh { Size = new(0.1f, 0.14f), Material = paper },
            CollisionBaseSize = 0.05f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ProcessMaterial = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new(22, 0.5f, 22), Gravity = new(0, -0.12f, 0), Direction = new(Toward.X, 0.25f, Toward.Y), Spread = 25, InitialVelocityMin = 0.8f, InitialVelocityMax = 2.6f,
                ScaleMin = 0.3f, ScaleMax = 1, ParticleFlagRotateY = true, AngleMin = 0, AngleMax = 360, AngularVelocityMin = -260, AngularVelocityMax = 260, TurbulenceEnabled = true, TurbulenceNoiseStrength = 2.4f, TurbulenceNoiseScale = 3, TurbulenceInfluenceMin = 0.08f, TurbulenceInfluenceMax = 0.2f,
                ScaleCurve = new CurveTexture { Curve = Line((0, 0), (0.08f, 1), (0.9f, 1), (1, 0)) }, Color = Colors.White,
            },
        });
    }

    GpuParticles3D Add(GpuParticles3D p) { p.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; AddChild(p); return p; }

    void Smoke(Vector3 at, float from, float to, float life, int amount, Color tone, float thick)
    {
        float rise = to * 3.2f / life;
        Add(new GpuParticles3D
        {
            Position = at, Amount = Style.High ? amount : amount / 2, Lifetime = life, Preprocess = life, VisibilityAabb = new(new(-to * 4, -2, -to * 4), new(to * 8, to * 5, to * 8)), DrawPass1 = new QuadMesh { Size = Vector2.One, Material = Puff(tone, Mathf.Min(from, 4), false) },
            ProcessMaterial = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = from * 0.2f, Gravity = new Vector3(Toward.X, 0, Toward.Y) * rise * 0.035f, Direction = Vector3.Up, Spread = 9, InitialVelocityMin = rise * 0.8f, InitialVelocityMax = rise * 1.15f,
                ScaleMin = to * 0.8f, ScaleMax = to * 1.1f, ScaleCurve = new CurveTexture { Curve = Line((0, from / to), (0.4f, 0.62f), (1, 1)) }, AngleMin = 0, AngleMax = 360, AngularVelocityMin = -14, AngularVelocityMax = 14,
                ColorRamp = Fade(Colors.White, (0, 0), (0.06f, thick), (0.5f, thick * 0.6f), (1, 0)),
            },
        });
    }

    void Fire(Vector3 at, float size)
    {
        var sheet = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/flame.gdshader") };
        sheet.SetShaderParameter("blend", Style.Picture("blend"));
        for (int i = 0; i < 4; i++)
            AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new(0.9f, 1.5f), CenterOffset = new(0, 0.6f, 0) }, MaterialOverride = sheet, Position = at + new Vector3(R(-0.5f, 0.5f), -0.15f, R(-0.5f, 0.5f)) * size, Scale = Vector3.One * size * R(0.6f, 1.15f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        Smoke(at + Vector3.Up * 0.9f * size, 0.9f * size, 4.6f * size, 7, 34, new("2c2724"), 0.5f);
        var spark = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0.5f, 0.15f) * 5, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles };
        Add(new GpuParticles3D
        {
            Position = at, Amount = 22, Lifetime = 2.2f, Preprocess = 2, VisibilityAabb = new(new(-3, -1, -3), new(6, 7, 6)), DrawPass1 = new QuadMesh { Size = Vector2.One * 0.022f, Material = spark },
            ProcessMaterial = new ParticleProcessMaterial { EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.4f * size, Gravity = new(0.3f, 0.6f, -0.2f), Direction = Vector3.Up, Spread = 30, InitialVelocityMin = 0.5f, InitialVelocityMax = 2, ScaleMin = 0.4f, ScaleMax = 1.2f, TurbulenceEnabled = true, TurbulenceNoiseStrength = 2, TurbulenceInfluenceMin = 0.05f, TurbulenceInfluenceMax = 0.15f },
        });
        var light = new OmniLight3D { Position = at + Vector3.Up * 0.8f * size, LightColor = new("ff8a3c"), OmniRange = 9 * size, OmniAttenuation = 1.4f, LightEnergy = 3, DistanceFadeEnabled = true, DistanceFadeBegin = 60, DistanceFadeLength = 12, ShadowEnabled = Style.High, DistanceFadeShadow = 22 };
        AddChild(light);
        _fires.Add((light, _style!.Lamps ? 4.5f : 2.6f, R(0, 100)));
    }

    void Birds(Vector3 over, int count)
    {
        // Two bent wings and a body, 0.5 m across.
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Tri(Vector3 a, Vector3 b, Vector3 c) { foreach (var v in new[] { a, b, c }) { tool.SetNormal(Vector3.Up); tool.AddVertex(v); } }
        foreach (int s in new[] { -1, 1 }) { Tri(new(0, 0, -0.07f), new(s * 0.18f, 0, -0.1f), new(0, 0, 0.07f)); Tri(new(s * 0.18f, 0, -0.1f), new(s * 0.18f, 0, 0.02f), new(0, 0, 0.07f)); Tri(new(s * 0.18f, 0, -0.1f), new(s * 0.36f, 0, 0.04f), new(s * 0.18f, 0, 0.02f)); }
        Tri(new(0, 0, -0.17f), new(0.035f, 0, 0), new(-0.035f, 0, 0)); Tri(new(0.035f, 0, 0), new(0.05f, 0, 0.18f), new(-0.05f, 0, 0.18f)); Tri(new(0.035f, 0, 0), new(-0.05f, 0, 0.18f), new(-0.035f, 0, 0));
        var paint = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/bird.gdshader") };
        paint.SetShaderParameter("tone", new Color("4a4540") * _style!.Air);
        var flock = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = tool.Commit(), InstanceCount = count };
        for (int i = 0; i < count; i++) { flock.SetInstanceTransform(i, Transform3D.Identity); flock.SetInstanceCustomData(i, new(R(0, 1), R(0, 1), R(0, 1))); }
        AddChild(new MultiMeshInstance3D { Multimesh = flock, MaterialOverride = paint, Position = over, CustomAabb = new(new(-34, -6, -34), new(68, 18, 68)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public override void _Process(double delta)
    {
        if (_style is null) return;
        _time += delta;
        // Steady wind with slow swells and now and then a gust.
        float t = (float)_time, gust = Mathf.Pow(Mathf.Max(0, Mathf.Sin(t * 0.23f) * 0.6f + Mathf.Sin(t * 0.61f + 1.7f) * 0.4f), 2);
        float strong = 0.55f + 0.12f * Mathf.Sin(t * 0.9f) + gust * 0.95f;
        _blown += delta * (0.55 + strong * 0.6);
        RenderingServer.GlobalShaderParameterSet("wind", new Vector4(Toward.X, Toward.Y, strong, (float)(_blown % 4096)));
        foreach (var (light, power, luck) in _fires) light.LightEnergy = power * (0.8f + 0.14f * Mathf.Sin(t * 11 + luck) + 0.1f * Mathf.Sin(t * 23.7f + luck * 2) + 0.08f * Mathf.Sin(t * 5.1f + luck));
        if (GetViewport().GetCamera3D() is not { } eye) return;
        var at = eye.GlobalPosition;
        // The eye opens up in dim rooms, and is dazzled for a moment on the way out.
        float seen = SkyLight.At(at), want = Mathf.Clamp(Mathf.Pow(0.62f / Mathf.Max(0.05f, seen), 0.55f), 0.94f, 2.5f);
        _used = _used < 0 || GetViewport().GetCamera3D() != _eye ? want : Mathf.Lerp(_used, want, 1 - Mathf.Exp(-(float)delta * (want > _used ? 1.6f : 3.2f)));
        _eye = eye;
        if (Style.Air3D is { } air) air.TonemapExposure = _style.Hour.Exposure * _used;
        if (_motes is not null) _motes.GlobalPosition = at;
        // Dust rises upwind of the eye and blows past it.
        var away = new Vector3(Toward.X, 0, Toward.Y) * -9;
        if (_sheets is not null) { _sheets.GlobalPosition = at + away + Vector3.Down * 0.9f; _sheets.SpeedScale = 0.75f + 0.5f * strong; }
        if (_scraps is not null) _scraps.GlobalPosition = at + away * 0.7f + Vector3.Down * 0.9f;
    }
}
