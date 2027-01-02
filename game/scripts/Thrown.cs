using Godot;
using Resurgency.Net;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Grenades in flight, and the blasts and smoke they leave. Your own are the real ones; other people's are shown until word of the burst arrives.</summary>
public partial class Thrown : Node3D
{
    sealed class Item
    {
        public required Grenade Grenade;
        public required Node3D Model;
        public required Label3D Warning;
        public required byte From, Key;
        public bool Mine;
        public float Spin, Late;
        public readonly Parting Parting = new();
    }

    /// <summary>The player's own hand: whether the grenade is still drawn in it, and where it is or was.</summary>
    public (bool Holds, Transform3D At) Hand;
    /// <summary>The player's own grenade has left that hand, and is drawn in the air from now on.</summary>
    public event Action? Left;

    /// <summary>A grenade flies from the moment it is let go of, which is a little before the arm is seen to come round. Until then it stays in the hand, and from there it catches up with itself.</summary>
    public sealed class Parting
    {
        const float Within = 0.24f;
        float _age, _out = -1;
        Vector3 _behind;
        Transform3D? _hand;
        Quaternion _held;

        /// <summary>Whether it has only now left.</summary>
        public bool Fresh => _out == 0;

        /// <summary>Where to draw it, or null while it is still in the hand.</summary>
        public Transform3D? Shown(bool holds, Transform3D? hand, Transform3D really, Vector3 going, float dt)
        {
            _age += dt;
            _hand = hand ?? _hand;
            if (_out < 0)
            {
                if (holds && _age < 0.6f) return null;
                // It has already gone one step further than where the hand last showed it.
                var from = _hand ?? really.Translated(-going * dt);
                (_out, _behind, _held) = (0, (from.Origin + going * dt - really.Origin).LimitLength(8), from.Basis.GetRotationQuaternion());
            }
            else _out += dt;
            float left = 1 - Mathf.Min(1, _out / Within);
            left = left * left * (3 - 2 * left);
            return new(new Basis(really.Basis.GetRotationQuaternion().Slerp(_held, left)), really.Origin + _behind * left);
        }
    }

    static readonly GradientTexture2D Soft = new()
    {
        Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(0.5f, 0), Width = 64, Height = 64,
        Gradient = new Gradient { Offsets = [0, 0.45f, 1], Colors = [new(1, 1, 1, 1), new(1, 1, 1, 0.75f), new(1, 1, 1, 0)] },
    };

    readonly List<Item> _items = [];
    readonly List<(Cloud Cloud, Node3D Node, StandardMaterial3D[] Paints, StandardMaterial3D Core)> _clouds = [];
    readonly Random _random = new(5);
    byte _key;

    public Smoke Smoke { get; } = new();
    public IEnumerable<Grenade> Flying => _items.Where(i => !i.Grenade.Burst).Select(i => i.Grenade);
    public int Bursts { get; private set; }

    /// <summary>Where somebody else's hand is, while it still holds what they are throwing. People are seen a little later than word of their throw arrives.</summary>
    public Func<byte, Transform3D?>? HandOf;
    /// <summary>A sound to play at a place.</summary>
    public event Action<string, Vector3>? Heard;
    /// <summary>One of the local player's grenades went off.</summary>
    public event Action<Grenade, byte>? MineWent;
    /// <summary>Something exploded here.</summary>
    public event Action<Vector3, BlastStats>? Shook;

    /// <param name="flying">Out of the hand, where the lever has come off.</param>
    public static MeshInstance3D Model(GrenadeStats stats, bool flying = false)
    {
        if (Style.Now is { } style)
        {
            var dressed = Dress(stats, style);
            dressed.GetChild<Node3D>(0).Visible = !flying;
            return dressed;
        }
        Mesh shape = stats.Blast is not null ? new SphereMesh { Radius = 0.036f, Height = 0.085f, RadialSegments = 10, Rings = 5 } : new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 0.13f, RadialSegments = 10 };
        var body = new MeshInstance3D { Mesh = shape, MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromString(stats.Tint, new("4f5a3c")), Roughness = 0.7f } };
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new(0.02f, 0.035f, 0.02f) }, Position = new(0, shape is SphereMesh ? 0.055f : 0.08f, 0), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("2c3033"), Metallic = 0.4f },
        });
        return body;
    }

    /// <summary>Returns the number that tells this throw apart from the thrower's others.</summary>
    public byte Throw(string id, GrenadeStats stats, System.Numerics.Vector3 from, System.Numerics.Vector3 velocity) => Add(0, ++_key, id, stats, from, velocity, true);

    public void Show(ThrowNews news, GrenadeStats stats) => Add(news.From, news.Key, news.Id, stats, news.At, news.Velocity, false);

    byte Add(byte who, byte key, string id, GrenadeStats stats, System.Numerics.Vector3 from, System.Numerics.Vector3 velocity, bool mine)
    {
        var item = new Item
        {
            Grenade = new Grenade(id, stats, from, velocity), Model = Model(stats, true), From = who, Key = key, Mine = mine,
            Warning = new Label3D
            {
                Text = "GRENADE", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0009f, FontSize = 34, OutlineSize = 10,
                Modulate = new("ff7a5c"), OutlineModulate = new("23272b"), Visible = false,
            },
        };
        AddChild(item.Model);
        AddChild(item.Warning);
        _items.Add(item);
        return key;
    }

    public void Fly(IWorld world, float dt)
    {
        foreach (var item in _items.ToList())
        {
            var g = item.Grenade;
            if (g.Burst)
            {
                // Someone else's: wait a moment for the word on where it really went off.
                if ((item.Late += dt) > 1) Remove(item);
                continue;
            }
            g.Step(world, dt);
            if (g.Knocked) Heard?.Invoke("clink", g.Position.G());
            item.Spin += g.Velocity.Length() * dt * 2.2f;
            var really = new Transform3D(Basis.FromEuler(new(item.Spin, item.Spin * 0.3f, 0.4f)), g.Position.G());
            // It leaves the hand that is seen to throw it, and has soon caught up with where it really is.
            var hand = item.Mine ? Hand.At : HandOf?.Invoke(item.From);
            var shown = item.Parting.Shown(item.Mine ? Hand.Holds : hand is not null, hand, really, g.Velocity.G(), dt);
            item.Model.Visible = shown is not null;
            item.Model.Transform = shown ?? really;
            if (item.Mine && item.Parting.Fresh) Left?.Invoke();
            if (!g.Burst) continue;
            item.Model.Visible = item.Warning.Visible = false;
            if (!item.Mine) continue;
            Remove(item);
            MineWent?.Invoke(g, item.Key);
        }
    }

    public void Went(BurstNews news)
    {
        if (_items.FirstOrDefault(i => !i.Mine && i.From == news.From && i.Key == news.Key) is { } item) Remove(item);
    }

    void Remove(Item item)
    {
        item.Model.QueueFree();
        item.Warning.QueueFree();
        _items.Remove(item);
    }

    public void Clear()
    {
        foreach (var item in _items.ToList()) Remove(item);
        foreach (var c in _clouds) c.Node.QueueFree();
        _clouds.Clear();
        Smoke.Clear();
    }

    /// <summary>Draws what a grenade does when it goes off.</summary>
    /// <param name="age">Seconds ago, for smoke that was there before this player arrived.</param>
    public void Burst(GrenadeStats stats, System.Numerics.Vector3 at, double now, float age = 0)
    {
        Bursts++;
        if (stats.Blast is { } blast && age < 1)
        {
            Explode(at.G());
            Heard?.Invoke("blast", at.G());
            Shook?.Invoke(at.G(), blast);
        }
        if (stats.Smoke is not { } smoke) return;
        if (age < 1) Heard?.Invoke("hiss", at.G());
        var cloud = Smoke.Add(smoke, at, now - age);
        var node = new Node3D { Position = cloud.Centre.G() };
        AddChild(node);
        var core = Paint(new("b9bfc2"), false);
        core.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        node.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.72f, Height = 1.44f, RadialSegments = 20, Rings = 10 }, MaterialOverride = core, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        var paints = new StandardMaterial3D[4];
        if (Style.Now is { } style) { core.AlbedoColor *= style.Air; for (int i = 0; i < 4; i++) paints[i] = Effects.Puff(new Color("dfe2e2").Darkened(i * 0.09f), style, i); }
        else for (int i = 0; i < 4; i++) paints[i] = Paint(new Color("c4c9cb").Darkened(i * 0.035f), true);
        int puffs = Style.Now is null ? 60 : 110;
        for (int i = 0; i < puffs; i++)
        {
            // Spread evenly over the ball, most of them near its surface.
            float up = 1 - 2 * (i + 0.5f) / puffs, around = i * 2.39996f, out_ = 0.62f + 0.24f * (float)_random.NextDouble(), flat = Mathf.Sqrt(1 - up * up);
            node.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = Vector2.One * (0.75f + 0.35f * (float)_random.NextDouble()) }, MaterialOverride = Style.Now is null ? paints[i % 4] : paints[Math.Clamp(i * 4 / puffs + _random.Next(-1, 2), 0, 3)],
                Position = new Vector3(Mathf.Cos(around) * flat, up, Mathf.Sin(around) * flat) * out_, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        _clouds.Add((cloud, node, paints, core));
    }

    static StandardMaterial3D Paint(Color color, bool puff) => new()
    {
        AlbedoColor = color, AlbedoTexture = puff ? Soft : null, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        BillboardMode = puff ? BaseMaterial3D.BillboardModeEnum.Enabled : BaseMaterial3D.BillboardModeEnum.Disabled, BillboardKeepScale = true,
    };

    void Explode(Vector3 at)
    {
        if (Style.Now is { } style) Effects.Blast(this, at, style);
        var light = new OmniLight3D { Position = at + Vector3.Up * 0.5f, LightColor = new("ffc27a"), OmniRange = 16, LightEnergy = 7 };
        var ball = Puff(at + Vector3.Up * 0.3f, new("ffe3a8"), 2.4f);
        AddChild(light);
        var fade = CreateTween();
        fade.TweenProperty(light, "light_energy", 0, 0.18);
        fade.Parallel().TweenProperty(ball, "scale", Vector3.One * 1.6f, 0.1);
        fade.Parallel().TweenProperty(ball.MaterialOverride, "albedo_color:a", 0, 0.13);
        fade.TweenCallback(Callable.From(() => { light.QueueFree(); ball.QueueFree(); }));
        for (int i = 0; i < 16; i++)
        {
            var way = new Vector3((float)_random.NextDouble() * 2 - 1, (float)_random.NextDouble() * 1.1f + 0.15f, (float)_random.NextDouble() * 2 - 1);
            var dust = Puff(at + way * 0.4f, new Color("6f675b").Lightened((float)_random.NextDouble() * 0.25f), 1.1f);
            float time = 0.9f + (float)_random.NextDouble() * 0.9f;
            var tween = CreateTween().SetParallel();
            tween.TweenProperty(dust, "position", at + way * (2.1f + (float)_random.NextDouble()), time).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(dust, "scale", Vector3.One * 2.3f, time).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(dust.MaterialOverride, "albedo_color:a", 0, time);
            tween.Chain().TweenCallback(Callable.From(dust.QueueFree));
        }
        var mark = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.9f, BottomRadius = 0.9f, Height = 0.006f, RadialSegments = 14 }, Position = at with { Y = at.Y - 0.034f }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new(0.13f, 0.13f, 0.13f, 0.65f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 1 },
        };
        AddChild(mark);
        GetTree().CreateTimer(40).Timeout += () => { if (IsInstanceValid(mark)) mark.QueueFree(); };
    }

    MeshInstance3D Puff(Vector3 at, Color color, float size)
    {
        var puff = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * size }, MaterialOverride = Paint(color, true), Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(puff);
        return puff;
    }

    /// <summary>Updates clouds and warnings. Returns how thick the smoke is around the eye, 0 to 1.</summary>
    public float Draw(Vector3 eye, double now)
    {
        Smoke.Step(now);
        float around = 0;
        for (int i = _clouds.Count - 1; i >= 0; i--)
        {
            var (cloud, node, paints, core) = _clouds[i];
            if (cloud.Gone(now)) { node.QueueFree(); _clouds.RemoveAt(i); continue; }
            float radius = cloud.Radius(now), density = cloud.Density(now);
            node.Scale = Vector3.One * Mathf.Max(0.05f, radius);
            node.Rotation = new(0, cloud.Age(now) * 0.05f, 0);
            foreach (var p in paints) p.AlbedoColor = p.AlbedoColor with { A = density * 0.85f };
            core.AlbedoColor = core.AlbedoColor with { A = density * 0.97f };
            around = Mathf.Max(around, density * Mathf.Clamp((radius - eye.DistanceTo(node.Position)) / 0.8f, 0, 1));
        }
        foreach (var item in _items)
        {
            var at = item.Grenade.Position.G();
            item.Warning.Visible = item.Grenade.Stats.Blast is { } b && !item.Grenade.Burst && item.Grenade.Age > 0.5f && eye.DistanceTo(at) < b.RadiusM;
            item.Warning.Position = at + Vector3.Up * 0.4f;
        }
        return around;
    }
}
