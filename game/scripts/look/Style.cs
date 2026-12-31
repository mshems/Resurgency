using Godot;
using Env = Godot.Environment;

namespace Resurgency.Game;

/// <summary>
/// A way for the game to look. Chosen with --look clean, dusty or dusk; with none, the game keeps its plain test boxes.
/// Every style shares the same shapes and differs in surfaces, light and air. Nothing here changes what stops a round or a player.
/// </summary>
public sealed class Style
{
    public string Name = "";
    public float Detail = 1, Relief = 0.9f, Grime = 0.6f;
    public Color Dust = new("a88f6a");
    /// <summary>What smoke and dust are multiplied by, because they are drawn without lighting.</summary>
    public Color Air = Colors.White;
    public bool Lamps;

    public static Style? Now { get; private set; }

    public static void Choose(string name) => Now = name switch
    {
        "" => null,
        "clean" => new() { Name = name, Detail = 0, Relief = 0, Grime = 0.35f, Dust = new("d9b98c") },
        "dusty" => new() { Name = name, Air = new(0.98f, 0.93f, 0.85f) },
        "dusk" => new() { Name = name, Dust = new("8f7d66"), Lamps = true, Air = new(0.3f, 0.29f, 0.36f) },
        _ => throw new ArgumentException($"There is no look called {name}. Try clean, dusty or dusk."),
    };

    public bool Clean => Detail < 0.5f;
    /// <summary>One color for the clean look and another for the detailed ones.</summary>
    public Color Pick(string clean, string detailed) => new(Clean ? clean : detailed);

    readonly Dictionary<(Surface, bool, bool), Material> _paints = [];
    static readonly Dictionary<string, ImageTexture> Pictures = [];

    public static ImageTexture Picture(string name)
    {
        if (Pictures.TryGetValue(name, out var done)) return done;
        // Read directly, because these need mipmaps whatever the import settings say.
        var image = Image.LoadFromFile(ProjectSettings.GlobalizePath($"res://look/{name}.png"));
        image.GenerateMipmaps();
        return Pictures[name] = ImageTexture.CreateFromImage(image);
    }

    public Material Paint(Surface surface, bool moves, bool boned = false)
    {
        if (_paints.TryGetValue((surface, moves, boned), out var done)) return done;
        return _paints[(surface, moves, boned)] = surface switch
        {
            Surface.Glass => new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.12f, Metallic = 0.3f, MetallicSpecular = 0.8f },
            Surface.Glow => new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = Lamps ? new Color(1, 1, 1) * 3.2f : Colors.White, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            Surface.Leaf => new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.75f, CullMode = BaseMaterial3D.CullModeEnum.Disabled, BacklightEnabled = true, Backlight = new("3a4a18") },
            _ => Shaded(surface, moves, boned),
        };
    }

    ShaderMaterial Shaded(Surface surface, bool moves, bool boned)
    {
        var (main, under, tile, underTile, shine, metal) = surface switch
        {
            Surface.Plaster => ("plaster", "brick", 2.6f, 1.3f, 0f, 0f),
            Surface.Concrete => ("concrete", "", 2.4f, 1, 0, 0),
            Surface.Brick => ("brick", "", 1.3f, 1, 0, 0),
            Surface.Planks => ("planks", "", 1.1f, 1, 0.05f, 0),
            Surface.Ground => ("paving", "dirt", 3.2f, 2.6f, 0.02f, 0),
            Surface.Dirt => ("dirt", "", 2.6f, 1, 0, 0),
            Surface.Cloth => ("cloth", "", moves ? 0.32f : 0.5f, 1, 0, 0),
            Surface.Metal => ("metal", "", moves ? 0.6f : 2.2f, 1, 0.05f, 0.1f),
            _ => ("concrete", "", 0.35f, 1, 0.42f, 0.25f),
        };
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/surface.gdshader") };
        void Set(string key, Variant value) => m.SetShaderParameter(key, value);
        Set("main_c", Picture(main + "_c"));
        Set("main_n", Picture(main + "_n"));
        if (under != "") { Set("under_c", Picture(under + "_c")); Set("under_n", Picture(under + "_n")); Set("worn", true); }
        Set("blend", Picture("blend"));
        Set("tile", tile);
        Set("under_tile", underTile);
        Set("local", moves);
        Set("boned", boned);
        Set("detail", surface == Surface.Gear ? Detail * 0.14f : Detail);
        Set("relief", surface == Surface.Gear ? 0.25f : Relief);
        Set("grime", Grime);
        Set("dust", Dust);
        Set("dyed", surface is Surface.Gear or Surface.Cloth or Surface.Metal);
        Set("shine", Clean ? 0 : shine);
        Set("metal", Clean ? 0 : metal);
        return m;
    }

    public void AddLight(Node3D root)
    {
        bool full = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
        var sky = new ProceduralSkyMaterial { SunAngleMax = 8, SunCurve = 0.1f };
        var sun = new DirectionalLight3D
        {
            ShadowEnabled = true, DirectionalShadowMaxDistance = 70, ShadowBlur = 1.2f, LightAngularDistance = full ? 0.6f : 0,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits, ShadowBias = 0.05f, ShadowNormalBias = 2.4f,
        };
        var env = new Env
        {
            BackgroundMode = Env.BGMode.Sky, Sky = new Sky { SkyMaterial = sky, RadianceSize = Sky.RadianceSizeEnum.Size128 },
            AmbientLightSource = Env.AmbientSource.Sky, TonemapMode = Env.ToneMapper.Agx, FogEnabled = true, AdjustmentEnabled = true,
            SsaoEnabled = true, SsaoRadius = 1.2f, SsaoIntensity = 2.4f, SsaoPower = 1.6f, SsaoLightAffect = 0.15f,
        };
        if (Clean)
        {
            sun.RotationDegrees = new(-44, 52, 0);
            (sun.LightColor, sun.LightEnergy) = (new("ffe9c8"), 1.5f);
            (sky.SkyTopColor, sky.SkyHorizonColor, sky.GroundHorizonColor, sky.GroundBottomColor) = (new("5aa6cf"), new("f3e3c4"), new("f3e3c4"), new("c9a67c"));
            env.TonemapMode = Env.ToneMapper.Filmic;
            (env.AmbientLightEnergy, env.TonemapExposure, env.TonemapWhite) = (0.95f, 1.0f, 3f);
            (env.FogLightColor, env.FogDensity, env.FogSkyAffect, env.FogSunScatter) = (new("f0dcb8"), 0.0045f, 0.1f, 0.1f);
            (env.AdjustmentSaturation, env.AdjustmentContrast) = (0.98f, 1.04f);
        }
        else if (!Lamps)
        {
            sun.RotationDegrees = new(-33, 56, 0);
            (sun.LightColor, sun.LightEnergy) = (new("ffe2ba"), 3.0f);
            (sky.SkyTopColor, sky.SkyHorizonColor, sky.GroundHorizonColor, sky.GroundBottomColor) = (new("4f86b4"), new("dcd3bd"), new("d9c19a"), new("8a7455"));
            (env.AmbientLightEnergy, env.TonemapExposure) = (1.0f, 1.0f);
            (env.FogLightColor, env.FogDensity, env.FogSkyAffect, env.FogSunScatter) = (new("cfc3ab"), 0.004f, 0.1f, 0.2f);
            (env.AdjustmentSaturation, env.AdjustmentContrast) = (1.08f, 1.12f);
            if (full)
            {
                (env.VolumetricFogEnabled, env.VolumetricFogDensity, env.VolumetricFogAlbedo, env.VolumetricFogLength, env.VolumetricFogAnisotropy) = (true, 0.007f, new("e6dcc8"), 60, 0.5f);
                env.VolumetricFogSkyAffect = 0.25f;
                (env.SsilEnabled, env.SsilIntensity, env.SsilRadius) = (true, 0.9f, 4);
            }
            (env.GlowEnabled, env.GlowIntensity, env.GlowBloom) = (true, 0.35f, 0.02f);
        }
        else
        {
            sun.RotationDegrees = new(-14, 62, 0);
            (sun.LightColor, sun.LightEnergy) = (new("ffa582"), 0.3f);
            (sky.SkyTopColor, sky.SkyHorizonColor, sky.GroundHorizonColor, sky.GroundBottomColor) = (new("20386a"), new("a8808a"), new("5b5f78"), new("20283a"));
            sky.SkyCurve = 0.12f;
            (env.AmbientLightEnergy, env.TonemapExposure) = (1.0f, 1.55f);
            (env.FogLightColor, env.FogDensity, env.FogSkyAffect, env.FogSunScatter) = (new("4f5f86"), 0.008f, 0.15f, 0.05f);
            (env.AdjustmentSaturation, env.AdjustmentContrast) = (1.1f, 1.1f);
            if (full)
            {
                (env.VolumetricFogEnabled, env.VolumetricFogDensity, env.VolumetricFogAlbedo, env.VolumetricFogLength, env.VolumetricFogAnisotropy) = (true, 0.022f, new("b9bccb"), 60, 0.3f);
                (env.SsilEnabled, env.SsilIntensity, env.SsilRadius) = (true, 1f, 4);
            }
            (env.GlowEnabled, env.GlowIntensity, env.GlowBloom) = (true, 0.7f, 0.05f);
        }
        RenderingServer.DirectionalSoftShadowFilterSetQuality(RenderingServer.ShadowQuality.SoftHigh);
        root.AddChild(sun);
        root.AddChild(new WorldEnvironment { Environment = env });
    }
}
