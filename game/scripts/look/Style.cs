using Godot;
using Env = Godot.Environment;

namespace Resurgency.Game;

/// <summary>The light and air of one time of day. A new one, such as night, is one more entry in <see cref="Style.Hours"/>.</summary>
public sealed record Hour
{
    /// <summary>Degrees the sun or moon stands above the ground.</summary>
    public required float Height { get; init; }
    public float Turn { get; init; } = 56;
    public required string Sun { get; init; }
    public required float SunPower { get; init; }
    public required string Top { get; init; }
    public required string Horizon { get; init; }
    public required string GroundHorizon { get; init; }
    public required string Ground { get; init; }
    public required string Hills { get; init; }
    /// <summary>How brightly haze shines round the sun, and how much thin cloud there is.</summary>
    public float SunGlow { get; init; } = 1;
    public float Cloud { get; init; } = 0.34f;
    /// <summary>The sunny and the shaded side of heaped cloud.</summary>
    public string CloudLit { get; init; } = "fff4e2";
    public string CloudDark { get; init; } = "8f9aa8";
    /// <summary>What the horizon under a low sun turns to, and how strongly.</summary>
    public string Ember { get; init; } = "ff9a4a";
    public float EmberPower { get; init; }
    /// <summary>How far off the sun still throws shadows, on high quality.</summary>
    public float ShadowReach { get; init; } = 120;
    public float Exposure { get; init; } = 1;
    public required string Fog { get; init; }
    public required float FogDensity { get; init; }
    public float FogSky { get; init; } = 0.1f;
    public float FogSun { get; init; } = 0.2f;
    public float Saturation { get; init; } = 1.08f;
    public float Contrast { get; init; } = 1.12f;
    /// <summary>Haze that catches light and shadow, on high quality only.</summary>
    public required string Haze { get; init; }
    public required float HazeDensity { get; init; }
    public float HazeForward { get; init; } = 0.5f;
    public float Bounce { get; init; } = 0.9f;
    public float Glow { get; init; } = 0.35f;
    public float Bloom { get; init; } = 0.02f;
    /// <summary>How strong sunlight is once it has come off walls and streets, on maps that know where it goes.</summary>
    public float Bounced { get; init; } = 0.34f;
    /// <summary>What settles on level surfaces.</summary>
    public string Dust { get; init; } = "a88f6a";
    /// <summary>What smoke and dust are multiplied by, because they are drawn without lighting.</summary>
    public required Color Air { get; init; }
    /// <summary>Street lamps and some windows are lit.</summary>
    public bool Lamps { get; init; }
}

/// <summary>
/// How the game looks. Without one, it keeps its plain test boxes, as when it runs without a screen.
/// Nothing here changes what stops a round or a player.
/// </summary>
public sealed class Style
{
    /// <summary>What the menu offers, by the names used in the settings and after --look.</summary>
    public static readonly (string Id, string Label)[] Offered = [("day", "Day"), ("dusk", "Dusk"), ("plain", "Plain test boxes")];

    public static readonly Dictionary<string, Hour> Hours = new()
    {
        ["day"] = new()
        {
            Height = 33, Sun = "ffe2ba", SunPower = 3.3f, Top = "3f79b0", Horizon = "dcd3bd", GroundHorizon = "d9c19a", Ground = "8a7455", Hills = "8d7c66", Cloud = 0.5f,
            Fog = "cfc3ab", FogDensity = 0.004f, Haze = "e6dcc8", HazeDensity = 0.007f, Air = new(0.98f, 0.93f, 0.85f),
        },
        ["dusk"] = new()
        {
            // The sun is nearly down: it still catches upper walls and throws long shadows, while the streets are left to the lamps.
            Height = 7, Turn = 62, Sun = "ff9a55", SunPower = 1.25f, Top = "1c3468", Horizon = "6f80a8", GroundHorizon = "5b5f78", Ground = "20283a", Hills = "2c2f48", SunGlow = 1.2f, Cloud = 0.42f, Exposure = 1.45f,
            CloudLit = "ffac7c", CloudDark = "3b4466", Ember = "ff8f45", EmberPower = 0.8f, ShadowReach = 150,
            Fog = "6b6877", FogDensity = 0.008f, FogSky = 0.15f, FogSun = 0.3f, Saturation = 1.02f, Contrast = 1.1f, Haze = "b9b6c2", HazeDensity = 0.02f, HazeForward = 0.55f,
            Bounce = 1, Glow = 0.7f, Bloom = 0.05f, Dust = "8f7d66", Air = new(0.42f, 0.36f, 0.36f), Lamps = true,
        },
    };

    public string Name { get; }
    public Hour Hour { get; }
    public Color Air => Hour.Air;
    public bool Lamps => Hour.Lamps;
    Style(string name, Hour hour) => (Name, Hour) = (name, hour);

    /// <summary>What is on now, or null for the plain test boxes.</summary>
    public static Style? Now { get; private set; }
    /// <summary>High adds light bounced between surfaces, haze in the air, finer shadows and smoother edges.</summary>
    public static bool High { get; private set; } = true;
    // Kept, because meshes made for a style hold on to its materials.
    static readonly Dictionary<string, Style> Made = [];

    public static void Choose(string name, bool high = true)
    {
        High = high;
        if (name == "plain") { Now = null; return; }
        if (!Hours.TryGetValue(name, out var hour)) throw new ArgumentException($"There is no look called {name}. Try {string.Join(", ", Offered.Select(o => o.Id))}.");
        if (!Made.TryGetValue(name, out var style)) Made[name] = style = new(name, hour);
        Now = style;
    }

    readonly Dictionary<(Surface, bool, bool), Material> _paints = [];
    static readonly Dictionary<string, ImageTexture> Pictures = [];

    /// <summary>The file itself while developing, and what was packed from it in a build.</summary>
    public static Image Plain(string name)
    {
        var path = $"res://look/{name}.webp";
        return OS.HasFeature("editor") ? Image.LoadFromFile(ProjectSettings.GlobalizePath(path)) : GD.Load<Texture2D>(path).GetImage();
    }

    public static ImageTexture Picture(string name)
    {
        if (Pictures.TryGetValue(name, out var done)) return done;
        // Mipmaps are made here, whatever the import settings say.
        var image = Plain(name);
        image.GenerateMipmaps();
        return Pictures[name] = ImageTexture.CreateFromImage(image);
    }

    public Material Paint(Surface surface, bool moves, bool boned = false)
    {
        if (_paints.TryGetValue((surface, moves, boned), out var done)) return done;
        return _paints[(surface, moves, boned)] = surface switch
        {
            Surface.Glass => new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.12f, Metallic = 0.3f, MetallicSpecular = 0.8f },
            Surface.Screen => Glass(),
            Surface.Glow => new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = Lamps ? new Color(1, 1, 1) * 3.2f : Colors.White, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            Surface.Leaf => new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.75f, CullMode = BaseMaterial3D.CullModeEnum.Disabled, BacklightEnabled = true, Backlight = new("3a4a18") },
            Surface.Garment => Garment(),
            Surface.Weapon => Weapon(),
            >= Surface.Render => Town(surface),
            >= Surface.Face0 => new StandardMaterial3D { AlbedoTexture = Picture($"face{surface - Surface.Face0}"), VertexColorUseAsAlbedo = true, Roughness = 0.62f, MetallicSpecular = 0.35f },
            _ => Shaded(surface, moves, boned),
        };
    }

    /// <summary>The district's surfaces, which come from photographs.</summary>
    ShaderMaterial Town(Surface surface)
    {
        ShaderMaterial Made(string shader, params (string Key, string Name)[] pictures)
        {
            var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://look/{shader}.gdshader") };
            foreach (var (key, name) in pictures.Append(("blend", "blend"))) m.SetShaderParameter(key, Picture(name));
            m.SetShaderParameter("dust", new Color(Hour.Dust));
            return m;
        }
        switch (surface)
        {
            case Surface.Terrain or Surface.Earth:
                var ground = Made("terrain", ("grime", "grime"), ("road_c", "asphalt_c"), ("road_n", "asphalt_n"), ("flag_c", "flags_c"), ("flag_n", "flags_n"), ("sett_c", "cobble_c"), ("sett_n", "cobble_n"), ("sand_c", "sand_c"), ("sand_n", "sand_n"), ("grit_c", "gravel_c"), ("grit_n", "gravel_n"), ("tile_c", "tiles_c"));
                return ground;
            case Surface.Front: return Made("front", ("main_c", "fronts_c"), ("main_n", "fronts_n"));
            case Surface.Sign: return Made("front", ("main_c", "signs_c"), ("main_n", "signs_n"));
            case Surface.Pane: var pane = Made("pane"); pane.SetShaderParameter("lamps", Lamps ? 1f : 0f); return pane;
            case Surface.Sail or Surface.Frond: var sail = Made("sail", ("weave_c", "cloth_c"), ("weave_n", "cloth_n")); sail.SetShaderParameter("leaf", surface == Surface.Frond); return sail;
        }
        // Layers, metres each covers, whether it stands in the weather, whether the tint gives the color, relief, shine, metal, dust.
        var (names, tiles, wall, dyed, relief, shine, metal, dusty) = surface switch
        {
            Surface.Render => (new[] { "stucco", "cement", "oldbrick" }, new Vector3(2.6f, 3.4f, 1.9f), true, true, 0.55f, 0f, 0f, 0.6f),
            Surface.Khan => (["stone", "cement"], new(2.6f, 3.1f, 1), true, true, 1.05f, 0, 0, 0.55f),
            Surface.Cement => (["slab"], new(3.1f, 1, 1), true, true, 1, 0, 0, 0.55f),
            Surface.Panel => (["paintmetal", "rust"], new(1.9f, 0.9f, 1), false, true, 0.5f, 0.1f, 0.2f, 0.45f),
            Surface.Tin => (["corrugated"], new(1.9f, 1, 1), false, false, 1.2f, 0.05f, 0.25f, 0.4f),
            Surface.Roller => (["rollshutter"], new(1.4f, 1, 1), false, true, 1.2f, 0.05f, 0.1f, 0.35f),
            Surface.Board => (["boards"], new(1.3f, 1, 1), false, true, 1, 0, 0, 0.45f),
            Surface.Flaky => (["flaky"], new(1.5f, 1, 1), false, true, 1, 0, 0, 0.3f),
            Surface.Slats => (["crate"], new(1.15f, 1, 1), false, true, 1, 0, 0, 0.4f),
            Surface.Heap => (["rubble"], new(1.0f, 1, 1), true, true, 1.2f, 0, 0, 1),
            Surface.Junk => (["scrap"], new(2.2f, 1, 1), true, false, 1.3f, 0, 0, 0.5f),
            Surface.Reed => (["reed"], new(1.6f, 1, 1), false, true, 1.2f, 0, 0, 0.3f),
            Surface.Trunk => (["bark"], new(0.9f, 1, 1), false, true, 0.8f, 0, 0, 0.3f),
            _ => (new[] { "paintmetal" }, new Vector3(0.7f, 1, 1), false, true, 0.25f, 0.15f, 0f, 0.35f),
        };
        var m = Made("town", [("grime", "grime"), .. names.SelectMany((n, i) => new[] { (new[] { "main", "mid", "deep" }[i] + "_c", n + "_c"), (new[] { "main", "mid", "deep" }[i] + "_n", n + "_n") })]);
        foreach (var (key, value) in new (string, Variant)[] { ("layers", names.Length), ("tiles", tiles), ("wall", wall), ("dyed", dyed), ("relief", relief), ("shine", shine), ("metal", metal), ("dusty", dusty) }) m.SetShaderParameter(key, value);
        return m;
    }

    ShaderMaterial Garment()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/garment.gdshader") };
        foreach (var (key, name) in new[] { ("folds", "folds"), ("weave_c", "cloth_c"), ("weave_n", "cloth_n"), ("blend", "blend") }) m.SetShaderParameter(key, Picture(name));
        m.SetShaderParameter("dust", new Color(Hour.Dust));
        return m;
    }

    ShaderMaterial Glass()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/glass.gdshader") };
        m.SetShaderParameter("blend", Picture("blend"));
        m.SetShaderParameter("dust", new Color(Hour.Dust));
        return m;
    }

    ShaderMaterial Weapon()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/weapon.gdshader") };
        m.SetShaderParameter("blend", Picture("blend"));
        m.SetShaderParameter("grain", Picture("metal_n"));
        m.SetShaderParameter("dust", new Color(Hour.Dust));
        return m;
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
        Set("detail", surface == Surface.Gear ? 0.14f : 1f);
        Set("relief", surface == Surface.Gear ? 0.25f : 0.9f);
        Set("grime", 0.6f);
        Set("dust", new Color(Hour.Dust));
        Set("dyed", surface is Surface.Gear or Surface.Cloth or Surface.Metal);
        Set("shine", shine);
        Set("metal", metal);
        return m;
    }

    /// <summary>The air now in use, whose exposure follows the eye from bright streets into dim rooms.</summary>
    public static Env? Air3D { get; private set; }

    /// <summary>The sun, sky and air, as one node that can be taken away again.</summary>
    public Node3D Light()
    {
        bool full = High && RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
        var h = Hour;
        var root = new Node3D();
        root.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-h.Height, h.Turn, 0), LightColor = new(h.Sun), LightEnergy = h.SunPower,
            ShadowEnabled = true, DirectionalShadowMaxDistance = High ? h.ShadowReach : 45, DirectionalShadowSplit1 = 0.07f, DirectionalShadowSplit2 = 0.18f, DirectionalShadowSplit3 = 0.45f, DirectionalShadowBlendSplits = High, ShadowBlur = 1.2f, // A sun with a size gives softer shadows further off, but speckles anything held close to the eye.
            LightAngularDistance = 0,
            DirectionalShadowMode = High ? DirectionalLight3D.ShadowMode.Parallel4Splits : DirectionalLight3D.ShadowMode.Parallel2Splits, ShadowBias = 0.05f, ShadowNormalBias = 2.4f,
        });
        var sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/sky.gdshader") };
        foreach (var (key, color) in new[] { ("top", h.Top), ("horizon", h.Horizon), ("low", h.GroundHorizon), ("sun", h.Sun), ("hill", h.Hills), ("ember", h.Ember), ("cloud_lit", h.CloudLit), ("cloud_dark", h.CloudDark) }) sky.SetShaderParameter(key, new Color(color));
        sky.SetShaderParameter("blend", Picture("blend"));
        sky.SetShaderParameter("glow", h.SunGlow);
        sky.SetShaderParameter("cloud", h.Cloud);
        sky.SetShaderParameter("ember_power", h.EmberPower);
        var env = new Env
        {
            BackgroundMode = Env.BGMode.Sky, Sky = new Sky { SkyMaterial = sky, RadianceSize = Sky.RadianceSizeEnum.Size128 },
            AmbientLightSource = Env.AmbientSource.Sky, AmbientLightEnergy = 1, TonemapMode = Env.ToneMapper.Agx, TonemapExposure = h.Exposure,
            FogEnabled = true, FogLightColor = new(h.Fog), FogDensity = h.FogDensity, FogSkyAffect = h.FogSky, FogSunScatter = h.FogSun,
            AdjustmentEnabled = true, AdjustmentSaturation = h.Saturation, AdjustmentContrast = h.Contrast,
            SsaoEnabled = true, SsaoRadius = 1.2f, SsaoIntensity = 2.4f, SsaoPower = 1.6f, SsaoLightAffect = 0.15f,
            GlowEnabled = true, GlowIntensity = h.Glow, GlowBloom = h.Bloom,
        };
        if (full)
        {
            (env.VolumetricFogEnabled, env.VolumetricFogDensity, env.VolumetricFogAlbedo, env.VolumetricFogLength, env.VolumetricFogAnisotropy) = (true, h.HazeDensity, new(h.Haze), 60, h.HazeForward);
            if (!h.Lamps) env.VolumetricFogSkyAffect = 0.25f;
            (env.SsilEnabled, env.SsilIntensity, env.SsilRadius) = (true, h.Bounce, 4);
        }
        Air3D = env;
        root.AddChild(new WorldEnvironment { Environment = env });
        return root;
    }

    /// <summary>Settings of the whole picture, which stay with the window rather than the map.</summary>
    public static void Tune(Viewport view)
    {
        bool fine = High || Now is null;
        view.Msaa3D = fine ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled;
        view.ScreenSpaceAA = fine ? Viewport.ScreenSpaceAAEnum.Disabled : Viewport.ScreenSpaceAAEnum.Fxaa;
        // How many pixels a shape may be off by before a simpler version of it is not good enough.
        view.MeshLodThreshold = fine ? 1 : 3;
        var soft = Now is null ? RenderingServer.ShadowQuality.SoftLow : High ? RenderingServer.ShadowQuality.SoftHigh : RenderingServer.ShadowQuality.SoftVeryLow;
        RenderingServer.DirectionalSoftShadowFilterSetQuality(soft);
        RenderingServer.DirectionalShadowAtlasSetSize(High ? 4096 : 2048, true);
        RenderingServer.EnvironmentSetSsaoQuality(High ? RenderingServer.EnvironmentSsaoQuality.Medium : RenderingServer.EnvironmentSsaoQuality.VeryLow, true, 0.5f, 2, 50, 300);
    }
}
