using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Draws a map file as a place rather than boxes. It reads the same box list the server uses and dresses each box by its material and size,
/// so rules, bots and maps stay as they are. Solid things keep to their box; anything beyond it is thin, high up or outside the walls.
/// </summary>
public sealed class Dressing
{
    readonly Style _style;
    readonly Shapes _s = new(16);
    // Small things that only matter close by: fruit, stones, grass. They cast no shadow and vanish with distance.
    readonly Shapes _small = new(12);
    // Whatever is overhead, apart so the view from above can lift it off.
    readonly Shapes _roof = new(16);
    readonly Node3D _root;
    readonly Random _r = new(5);
    readonly List<Vector3> _lamps = [];
    // Tall ones over open ground reach further.
    readonly HashSet<Vector3> _tall = [];
    /// <summary>Boxes that start higher than this are overhead.</summary>
    public const float RoofFrom = 3.3f;
    const Surface Wood = Surface.Planks, Iron = Surface.Metal;

    float R(float a, float b) => a + (float)_r.NextDouble() * (b - a);
    T Any<T>(params T[] of) => of[_r.Next(of.Length)];
    Color Shutter() => Any(new Color("4d7f86"), new Color("5f7f5c"), new Color("8a6a4a"), new Color("56718a"));
    Color Wall() => Any(new Color("e8cfa4"), new Color("d9b48c"), new Color("efe2c8"), new Color("cf9f80"), new Color("cfc8b4"));

    Dressing(Node3D root, Style style) => (_root, _style) = (root, style);

    public static void Build(Node3D root, MapStats map, Style style)
    {
        // A map whose boxes say what they are is drawn from that.
        if (map.Boxes.Any(b => b.Look != "")) { District.Build(root, map, style); return; }
        SkyLight.Use(null, style);
        new Dressing(root, style).Run(map);
    }

    void Run(MapStats map)
    {
        var ground = map.Boxes[0];
        Vector3 lo = ground.Min.G(), hi = ground.Max.G();
        foreach (var b in map.Boxes)
        {
            Vector3 min = b.Min.G(), max = b.Max.G(), size = max - min;
            bool edge = min.X <= lo.X || max.X >= hi.X || min.Z <= lo.Z || max.Z >= hi.Z;
            var kind = b.Material["material.".Length..];
            if (max.Y <= 0.01f) Ground(min, max);
            else if (edge) Boundary(min, max);
            else if (kind == "sand") Sandbags(min, max);
            else if (min.Y > RoofFrom && kind == "wood") Matting(min, max);
            else if (min.Y > RoofFrom && kind == "concrete") Slab(min, max);
            else if (kind == "steel" && (min.Y > RoofFrom || size.Y > 5 && size.X < 1.5f)) Girder(min, max, b.Color);
            else if (kind == "steel" && size.Y is > 1.5f and < 1.8f) Flatbed(min, max);
            else if (kind == "steel" && size.X < 2.1f && size.Y > 2) Cab(min, max, b.Color);
            else if (kind == "steel" && size.Y > 2) { if (size.X > size.Z && size.Z < 2.1f) Truck(min, max); else Containers(min, max, b.Color); }
            else if (kind == "steel") Cabinet(min, max);
            else if (kind == "wood" && min.Y > 2) Awning(min, max, b.Color);
            else if (kind == "wood" && min.Y > 0.5f) _s.Block(Wood, min, max, new Color("8f7a62"), 0.01f);
            else if (kind == "wood" && b.Color != "") Stall(min, max);
            else if (kind == "wood" && size.Y < 1.15f) Counter(min, max);
            else if (kind == "wood") Crate(min, max);
            else if (Mathf.Min(size.X, size.Z) > 5) { Building(min, max with { Y = max.Y }, Wall(), 2, true); }
            else if (b.Color == "bdb6a6") Basin(min, max);
            else if (kind == "concrete" && Mathf.Min(size.X, size.Z) > 1.5f || size.Y < 0.95f) _s.Block(Surface.Concrete, min, max, new Color("c4beb0"), 0.03f, 0, false, R(0, 1));
            else if (min.Y > 1.5f || kind == "plaster" || Mathf.Min(size.X, size.Z) < 0.45f && b.Color != "") RoomWall(min, max, kind == "plaster" && b.Color == "c9a982" ? new Color("e6c79c") : new Color("d3d6c8"));
            else LooseWall(min, max);
        }
        if (map.Name == "Market") Market();
        if (map.Name == "Harbor") Harbor(map, lo, hi);
        Around(lo, hi, map.Name == "Harbor");
        Litter(map, lo, hi);
        _s.AddTo(_root, _style);
        _small.AddTo(_root, _style, shadow: false, near: 38);
        var above = new Node3D();
        above.AddToGroup(Course.Roof);
        _root.AddChild(above);
        _roof.AddTo(above, _style);
        Hide(map);
        if (_style.Lamps) foreach (var at in _lamps)
            _root.AddChild(new OmniLight3D { Position = at, LightColor = new("ffb56a"), LightEnergy = _tall.Contains(at) ? 4.5f : 2.4f, OmniRange = _tall.Contains(at) ? 15 : 8.5f, OmniAttenuation = 1.3f, ShadowEnabled = _lamps.IndexOf(at) % 3 == 0, OmniShadowMode = OmniLight3D.ShadowMode.DualParaboloid, DistanceFadeEnabled = true, DistanceFadeBegin = _tall.Contains(at) ? 60 : 34, DistanceFadeLength = 10, DistanceFadeShadow = 16, LightVolumetricFogEnergy = 1.4f, LightSize = 0.05f });
    }

    /// <summary>Tells the renderer what is solid, so it can skip whatever is behind it.</summary>
    void Hide(MapStats map)
    {
        foreach (var b in map.Boxes)
        {
            Vector3 min = b.Min.G(), max = b.Max.G(), size = max - min;
            if (max.Y < 1.6f || size.Y < 1.6f || Mathf.Max(size.X, size.Z) < 2.5f) continue;
            _root.AddChild(new OccluderInstance3D { Position = (min + max) / 2, Occluder = new BoxOccluder3D { Size = size - Vector3.One * 0.04f } });
        }
        _root.Ready += () => _root.GetViewport().UseOcclusionCulling = true;
        if (_root.IsInsideTree()) _root.GetViewport().UseOcclusionCulling = true;
    }

    void Ground(Vector3 min, Vector3 max)
    {
        // Paving down the middle of the streets, worn to dirt toward the walls.
        _s.Sheet(Surface.Ground, new(min.X, 0, min.Z), new(max.X - min.X, 0, 0), new(0, 0, max.Z - min.Z), 50, 84, (_, _) => 0, (_, _) => new Color("ffffff"), 0.62f);
        _s.Sheet(Surface.Dirt, new(min.X - 60, -0.05f, min.Z - 60), new(max.X - min.X + 120, 0, 0), new(0, 0, max.Z - min.Z + 120), 4, 4, (_, _) => 0, (_, _) => new Color("ffffff"));
    }

    void Boundary(Vector3 min, Vector3 max)
    {
        var tint = new Color("d8c2a0");
        _s.Block(Surface.Plaster, min, max, tint, 0.01f, 0.55f);
        bool wide = max.X - min.X > max.Z - min.Z;
        _s.Block(Surface.Concrete, new(min.X - 0.08f, max.Y, min.Z - 0.08f), new(max.X + 0.08f, max.Y + 0.14f, max.Z + 0.08f), new Color("ded6c6"), 0.03f);
        float from = wide ? min.X : min.Z, to = wide ? max.X : max.Z;
        for (float at = from + 2; at < to - 1; at += 4)
        {
            Vector3 mid = wide ? new(at, 0, (min.Z + max.Z) / 2) : new((min.X + max.X) / 2, 0, at), half = wide ? new(0.25f, 0, 0.56f) : new(0.56f, 0, 0.25f);
            _s.Block(Surface.Plaster, mid - half, mid + half + new Vector3(0, max.Y, 0), tint, 0.03f, 0.7f);
        }
    }

    void RoomWall(Vector3 min, Vector3 max, Color tint)
    {
        var size = max - min;
        bool wide = size.X > size.Z;
        var along = wide ? Vector3.Right : Vector3.Back;
        // Slightly long, so neighbours meet without light showing between them.
        _s.Block(Surface.Plaster, min - along * 0.004f, max + along * 0.004f, tint, 0.0004f, R(0.35f, 0.62f));
        var across = wide ? Vector3.Back : Vector3.Right;
        float length = wide ? size.X : size.Z, thick = wide ? size.Z : size.X;
        Vector3 At(float u, float y, float v) => min with { Y = 0 } + along * u + across * v + Vector3.Up * y;
        void Piece(float u0, float u1, float y0, float y1, Color c) { var a = At(u0, y0, -0.045f); var b = At(u1, y1, thick + 0.045f); _s.Block(Wood, a, b, c, 0.012f, 0, y1 - y0 < u1 - u0, u0); }
        var frame = new Color("9a8468");
        if (max.Y < 1.2f && length < 2.5f)
        {
            // A window: sill, sides and head, and shutters folded back.
            _s.Block(Surface.Concrete, At(-0.08f, 1, -0.1f), At(length + 0.08f, 1.05f, thick + 0.1f), new Color("d8d2c4"), 0.012f);
            Piece(-0.02f, 0.06f, 1.05f, 2, frame); Piece(length - 0.06f, length + 0.02f, 1.05f, 2, frame); Piece(-0.08f, length + 0.08f, 1.98f, 2.08f, frame);
            var paint = new Color("4d7f86");
            foreach (float v in new[] { -0.06f, thick + 0.02f })
                foreach (float u in new[] { -0.66f, length + 0.06f })
                    Slats(At(u, 1.02f, v), along * 0.6f, across * 0.04f, 1, paint);
        }
        else if (min.Y > 2.1f)
        {
            Piece(-0.02f, 0.07f, 0, 2.2f, frame); Piece(length - 0.07f, length + 0.02f, 0, 2.2f, frame); Piece(-0.08f, length + 0.08f, 2.16f, 2.28f, frame);
            _lamps.Add(At(length / 2, 2.55f, -0.5f));
            Lamp(At(length / 2, 2.6f, -0.12f), across * -0.18f);
        }
        if (max.Y > 3) _s.Block(Surface.Concrete, At(-0.02f, max.Y, -0.07f), At(length + 0.02f, max.Y + 0.12f, thick + 0.07f), new Color("d8d2c4"), 0.02f);
    }

    void Slats(Vector3 at, Vector3 wide, Vector3 deep, float tall, Color paint, bool far = false)
    {
        Vector3 up = Vector3.Up * tall;
        void B(Vector3 a, Vector3 b, bool turned = false) => _s.Block(Wood, a.Min(b), a.Max(b), paint, 0.006f, 0, turned);
        B(at, at + wide * 0.12f + deep + up); B(at + wide * 0.88f, at + wide + deep + up);
        int n = far ? 5 : (int)(tall / 0.085f);
        for (int i = 0; i < n; i++) B(at + wide * 0.1f + deep * 0.2f + up * (i / (float)n), at + wide * 0.9f + deep * 0.8f + up * ((i + 0.72f) / n), true);
    }

    void Lamp(Vector3 at, Vector3 reach)
    {
        var iron = new Color("4a4642");
        _s.Rod(Surface.Gear, at - reach * 0.3f, at + reach, 0.012f, iron, 6);
        _s.Tube(Surface.Gear, [at + reach + Vector3.Up * 0.03f, at + reach - Vector3.Up * 0.05f], [0.03f, 0.11f], iron, 12, false, 1, 0, false);
        _s.Blob(Surface.Glow, at + reach - Vector3.Up * 0.05f, Vector3.One * 0.035f, new("ffd9a0"), 0, 8, 6);
    }

    void LooseWall(Vector3 min, Vector3 max)
    {
        // Concrete barriers in lengths, on wider feet, with a chipped top.
        bool wide = max.X - min.X > max.Z - min.Z;
        float from = wide ? min.X : min.Z, to = wide ? max.X : max.Z;
        int n = Mathf.Max(1, Mathf.RoundToInt((to - from) / 1.25f));
        bool tall = max.Y > 1.5f;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Lerp(from, to, i / (float)n) + 0.008f, b = Mathf.Lerp(from, to, (i + 1) / (float)n) - 0.008f, down = tall ? R(0, 0.05f) : 0;
            Vector3 p = wide ? new(a, 0, min.Z) : new(min.X, 0, a), q = wide ? new(b, max.Y - down, max.Z) : new(max.X, max.Y - down, b);
            _s.Block(tall ? Surface.Concrete : Surface.Concrete, p, q, new Color("c9c4b8").Darkened(R(0, 0.12f)), 0.03f, 0, false, R(0, 1));
            if (tall) { var g = wide ? new Vector3(0, 0, 0.1f) : new(0.1f, 0, 0); _s.Block(Surface.Concrete, p - g, (q + g) with { Y = 0.16f }, new Color("b5afa2"), 0.05f); }
        }
    }

    void Sandbags(Vector3 min, Vector3 max)
    {
        var size = max - min;
        bool wide = size.X > size.Z;
        float length = wide ? size.X : size.Z, thick = wide ? size.Z : size.X, tall = 0.135f;
        int rows = Mathf.RoundToInt(size.Y / tall), deep = Mathf.Max(1, Mathf.RoundToInt(thick / 0.35f)), n = Mathf.RoundToInt(length / 0.5f);
        for (int y = 0; y < rows; y++)
            for (int k = 0; k < deep; k++)
                for (int i = 0; i < n + y % 2; i++)
                {
                    float u = Mathf.Clamp((i + (y % 2 == 0 ? 0.5f : 0)) * length / n, 0.2f, length - 0.2f), v = (k + 0.5f) * thick / deep;
                    var at = new Vector3(min.X + (wide ? u : v), (y + 0.5f) * size.Y / rows, min.Z + (wide ? v : u)) + new Vector3(R(-0.02f, 0.02f), 0, R(-0.02f, 0.02f));
                    var turn = new Basis(Vector3.Up, (wide ? 0 : Mathf.Pi / 2) + R(-0.09f, 0.09f)) * new Basis(Vector3.Back, R(-0.05f, 0.05f));
                    _s.Blob(Surface.Cloth, at, new(length / n * 0.53f, tall * 0.62f, thick / deep * 0.54f), new Color("cdb68c").Darkened(R(0, 0.22f)), 0.38f, 12, 7, turn);
                }
    }

    void Crate(Vector3 min, Vector3 max)
    {
        var size = max - min;
        // A big box is shown as a few crates standing together.
        int nx = Mathf.Max(1, Mathf.RoundToInt(size.X / 1.05f)), nz = Mathf.Max(1, Mathf.RoundToInt(size.Z / 1.05f)), ny = Mathf.Max(1, Mathf.RoundToInt(size.Y / 1.15f));
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz * ny; k++)
            {
                float low = size.Y * (k / nz) / ny, high = size.Y * (k / nz + 1) / ny;
                var a = new Vector3(min.X + size.X * i / nx + 0.01f, low, min.Z + size.Z * (k % nz) / nz + 0.01f);
                var b = new Vector3(min.X + size.X * (i + 1) / nx - 0.01f, high - (k / nz == ny - 1 ? R(0, 0.06f) : 0), min.Z + size.Z * (k % nz + 1) / nz - 0.01f);
                var tint = Any(new Color("c9b08a"), new Color("b39a76"), new Color("d6bd95"));
                _s.Block(Wood, a + Vector3.One * 0.03f, b - Vector3.One * 0.03f, tint.Darkened(0.12f), 0.005f, 0, true, R(0, 1));
                float w = 0.085f;
                foreach (float y in new[] { a.Y, b.Y - w })
                {
                    foreach (float z in new[] { a.Z, b.Z - 0.035f }) _s.Block(Wood, new(a.X, y, z), new(b.X, y + w, z + 0.035f), tint, 0.006f, 0, true, R(0, 1));
                    foreach (float x in new[] { a.X, b.X - 0.035f }) _s.Block(Wood, new(x, y, a.Z), new(x + 0.035f, y + w, b.Z), tint, 0.006f, 0, true, R(0, 1));
                }
                foreach (float x in new[] { a.X, b.X - w })
                    foreach (float z in new[] { a.Z, b.Z - w }) _s.Block(Wood, new(x - 0.004f, a.Y, z - 0.004f), new(x + w + 0.004f, b.Y, z + w + 0.004f), tint.Lightened(0.05f), 0.006f, 0, false, R(0, 1));
            }
    }

    void Counter(Vector3 min, Vector3 max)
    {
        var tint = new Color("a58a68");
        _s.Block(Wood, min + new Vector3(0.05f, 0, 0.05f), max - new Vector3(0.05f, 0.05f, 0.05f), tint, 0.01f);
        _s.Block(Wood, min with { Y = max.Y - 0.06f }, max, tint.Lightened(0.12f), 0.015f, 0, max.X - min.X > max.Z - min.Z);
        _s.Block(Wood, min with { Y = 0 }, max with { Y = 0.1f }, tint.Darkened(0.3f), 0.01f);
        for (int i = 0; i < 4; i++) Pot(new(R(min.X + 0.15f, max.X - 0.15f), max.Y, R(min.Z + 0.15f, max.Z - 0.15f)), R(0.06f, 0.1f), Any(new Color("a8674a"), new Color("d8d0bc"), new Color("5a8288")));
    }

    void Pot(Vector3 at, float r, Color tint) => _s.Tube(Surface.Gear, [at, at + Vector3.Up * r * 0.8f, at + Vector3.Up * r * 1.7f, at + Vector3.Up * r * 2.1f, at + Vector3.Up * r * 2.4f], [r * 0.6f, r, r * 0.75f, r * 0.42f, r * 0.55f], tint, 12);

    static readonly string[] Goods = ["d9822f", "a83226", "6d8a3a", "cfa63c", "5a3658"];

    void Stall(Vector3 min, Vector3 max)
    {
        var tint = new Color("b39874");
        // A plank top and skirt; the front hangs with cloth.
        _s.Block(Wood, min with { Y = max.Y - 0.07f }, max, tint, 0.01f, 0, true);
        _s.Block(Wood, min + new Vector3(0.06f, 0, 0.06f), max - new Vector3(0.06f, 0.07f, 0.06f), tint.Darkened(0.35f), 0.01f, 0, true, R(0, 1));
        var cloth = Any(new Color("a5523c"), new Color("4f7a80"), new Color("b8924a"));
        foreach (float z in new[] { min.Z + 0.045f, max.Z - 0.045f }) _s.Block(Surface.Cloth, new(min.X + 0.1f, 0.18f, z - 0.012f), new(max.X - 0.1f, max.Y - 0.05f, z + 0.012f), cloth, 0.004f);
        int n = 4;
        for (int i = 0; i < n; i++)
        {
            if (_r.NextDouble() < 0.15) continue;
            float w = (max.X - min.X) / n, x = min.X + w * (i + 0.5f), z = (min.Z + max.Z) / 2;
            var g = Goods[_r.Next(Goods.Length)];
            var tray = new Color("c4a981");
            // Trays of fruit, tipped toward the buyer.
            float h = 0.13f, d = 0.36f;
            foreach (float s in new[] { -1f, 1f })
            {
                _s.Box(Wood, new(x + s * (w / 2 - 0.04f), max.Y + h / 2, z), new(0.02f, h, d * 2), tray, 0.003f, 0, false, R(0, 1));
                _s.Box(Wood, new(x, max.Y + h / 2, z + s * d), new(w - 0.08f, h, 0.02f), tray, 0.003f, 0, true, R(0, 1));
            }
            for (int a = 0; a < 5; a++)
                for (int b = 0; b < 7; b++)
                    _small.Blob(Surface.Gear, new(x + (a - 2) * (w - 0.16f) / 5 + R(-0.01f, 0.01f), max.Y + 0.09f + R(0, 0.05f), z + (b - 3) * 0.1f + R(-0.012f, 0.012f)), Vector3.One * R(0.045f, 0.06f), new Color(g).Darkened(R(0, 0.2f)), 0, 8, 5);
        }
    }

    void Awning(Vector3 min, Vector3 max, string color)
    {
        var a = Color.FromString(color, Colors.White);
        a = a.Darkened(0.05f);
        var b = new Color("ddd2ba");
        Vector3 o = new(min.X - 0.12f, min.Y, min.Z - 0.12f), across = new(max.X - min.X + 0.24f, 0, 0), along = new(0, 0, max.Z - min.Z + 0.24f);
        float Sag(float u, float v) => 0.3f - Mathf.Abs(v - 0.5f) * 0.55f - 0.05f * Mathf.Sin(u * Mathf.Pi) + 0.012f * Mathf.Sin(u * 23 + v * 5);
        Color Stripe(float u) => (int)(u * 9.999f) % 2 == 0 ? a : b;
        for (int i = 0; i < 10; i++)
        {
            float u0 = i / 10f;
            _s.Sheet(Surface.Cloth, o + across * u0, across / 10, along, 2, 10, (u, v) => Sag(u0 + u / 10, v), (_, _) => Stripe(u0 + 0.02f));
            // The hanging edge on both long sides.
            foreach (float v in new[] { 0f, 1f })
            {
                var top = o + across * (u0 + 0.05f) + along * v + Vector3.Up * Sag(u0 + 0.05f, v);
                _s.Box(Surface.Cloth, top - Vector3.Up * 0.075f, new(across.X / 10 - 0.004f, 0.16f, 0.012f), Stripe(u0 + 0.02f), 0.004f);
            }
        }
        _lamps.Add(new((min.X + max.X) / 2, 2.05f, (min.Z + max.Z) / 2));
        _s.Blob(Surface.Glow, _lamps[^1], Vector3.One * 0.045f, new("ffd9a0"), 0, 8, 6);
        _s.Rod(Surface.Gear, _lamps[^1], _lamps[^1] + Vector3.Up * 0.5f, 0.006f, new("302c28"), 5);
    }

    void Basin(Vector3 min, Vector3 max)
    {
        var stone = new Color("cfc7b6");
        _s.Block(Surface.Concrete, min with { Y = 0 }, max with { Y = max.Y - 0.12f }, stone, 0.04f);
        _s.Block(Surface.Concrete, new(min.X - 0.04f, max.Y - 0.14f, min.Z - 0.04f), new(max.X + 0.04f, max.Y, max.Z + 0.04f), stone.Lightened(0.1f), 0.03f);
        _s.Block(Surface.Glass, new(min.X + 0.2f, max.Y - 0.02f, min.Z + 0.2f), new(max.X - 0.2f, max.Y + 0.004f, max.Z - 0.2f), new Color("3a4c4a"), 0.001f);
        _s.Rod(Surface.Concrete, new((min.X + max.X) / 2, max.Y, 0), new((min.X + max.X) / 2, max.Y + 0.55f, 0), 0.09f, stone, 12, 0.06f);
        _s.Blob(Surface.Concrete, new((min.X + max.X) / 2, max.Y + 0.6f, 0), Vector3.One * 0.12f, stone);
    }

    void Cabinet(Vector3 min, Vector3 max)
    {
        var tint = new Color("7d8a86");
        _s.Block(Iron, min, max, tint, 0.02f);
        for (float z = min.Z + 0.1f; z < max.Z - 0.3f; z += 0.6f)
            foreach (float x in new[] { min.X - 0.012f, max.X - 0.012f })
                for (int y = 0; y < 3; y++) _s.Block(Iron, new(x, 0.08f + y * 0.4f, z), new(x + 0.024f, 0.44f + y * 0.4f, z + 0.55f), tint.Lightened(0.08f), 0.006f);
    }

    void Containers(Vector3 min, Vector3 max, string color)
    {
        // The map's own color, sun-bleached, so a call such as "the red one" still works.
        var tint = color == "" ? new Color("5f8794") : new Color(color).Lerp(new("8f8a7c"), 0.18f).Lightened(0.06f);
        if (max.Y < 4) { Container(min, max, tint); return; }
        float half = (min.Y + max.Y) / 2;
        Container(min, max with { Y = half }, tint);
        Container(min with { Y = half }, max, tint.Lerp(new("7a6a58"), 0.35f));
    }

    void Container(Vector3 min, Vector3 max, Color tint)
    {
        _s.Block(Iron, min + new Vector3(0.05f, 0.06f, 0.05f), max - new Vector3(0.05f, 0.05f, 0.05f), tint, 0.01f);
        for (float z = min.Z + 0.12f; z < max.Z - 0.1f; z += 0.24f) foreach (float x in new[] { min.X, max.X - 0.05f }) _s.Block(Iron, new(x, min.Y + 0.15f, z), new(x + 0.05f, max.Y - 0.15f, z + 0.12f), tint, 0.018f);
        for (float x = min.X + 0.12f; x < max.X - 0.1f; x += 0.24f) foreach (float z in new[] { min.Z, max.Z - 0.05f }) _s.Block(Iron, new(x, min.Y + 0.15f, z), new(x + 0.12f, max.Y - 0.15f, z + 0.05f), tint, 0.018f);
        var rail = tint.Darkened(0.2f);
        foreach (float y in new[] { min.Y, max.Y - 0.16f })
        {
            foreach (float z in new[] { min.Z, max.Z - 0.1f }) _s.Block(Iron, new(min.X, y, z), new(max.X, y + 0.16f, z + 0.1f), rail, 0.015f);
            foreach (float x in new[] { min.X, max.X - 0.1f }) _s.Block(Iron, new(x, y, min.Z), new(x + 0.1f, y + 0.16f, max.Z), rail, 0.015f);
        }
        foreach (float x in new[] { min.X, max.X - 0.12f }) foreach (float z in new[] { min.Z, max.Z - 0.12f }) _s.Block(Iron, new(x, min.Y, z), new(x + 0.12f, max.Y, z + 0.12f), rail, 0.015f);
        // Doors at one end: two bars each, with handles.
        bool wide = max.X - min.X > max.Z - min.Z;
        Vector3 side = wide ? Vector3.Back : Vector3.Right, way = wide ? Vector3.Right : Vector3.Back, corner = wide ? new(max.X - 0.02f, min.Y, min.Z) : new(min.X, min.Y, max.Z - 0.02f);
        float span = wide ? max.Z - min.Z : max.X - min.X, tall = max.Y - min.Y;
        foreach (float u in new[] { 0.18f, 0.38f, 0.62f, 0.82f })
        {
            var foot = corner + side * (span * u) + way * 0.015f;
            _s.Rod(Iron, foot + Vector3.Up * 0.12f, foot + Vector3.Up * (tall - 0.12f), 0.017f, new("8c8a82"), 6);
            _s.Rod(Iron, foot + Vector3.Up * 1.05f, foot + Vector3.Up * 1.05f + side * (u < 0.5f ? 0.22f : -0.22f), 0.012f, new("8c8a82"), 5);
        }
    }

    /// <summary>A crane's leg or beam: a box section with stiffening plates, and yellow and black at the foot.</summary>
    void Girder(Vector3 min, Vector3 max, string color)
    {
        var tint = new Color(color == "" ? "c9a23a" : color).Lerp(new("9a8a68"), 0.3f);
        var size = max - min;
        var into = min.Y > RoofFrom ? _roof : _s;
        var inset = new Vector3(0.12f, 0, 0.12f);
        int main = size.Y > size.X && size.Y > size.Z ? 1 : size.X > size.Z ? 0 : 2;
        if (main == 0) inset = new(0, 0, 0.12f); else if (main == 2) inset = new(0.12f, 0, 0);
        into.Block(Iron, min + inset, max - inset, tint, 0.02f);
        for (float at = 0; at < size[main] - 0.05f; at += 1.15f)
        {
            Vector3 a = min, b = max;
            a[main] = min[main] + at;
            b[main] = Mathf.Min(max[main], a[main] + 0.07f);
            into.Block(Iron, a, b, tint.Darkened(0.12f), 0.008f);
        }
        if (main != 1) return;
        _s.Block(Surface.Concrete, min - new Vector3(0.12f, 0, 0.12f), max with { Y = 0.18f } + new Vector3(0.12f, 0, 0.12f), new("b5afa2"), 0.03f);
        for (int i = 0; i < 4; i++) _s.Block(Iron, new(min.X + 0.1f, 0.3f + i * 0.4f, min.Z + 0.1f), new(max.X - 0.1f, 0.5f + i * 0.4f, max.Z - 0.1f), new("2b2a28"), 0.006f);
    }

    /// <summary>A trailer with its load under a sheet, filling its box.</summary>
    void Flatbed(Vector3 min, Vector3 max)
    {
        Color dark = new("2b2c2f"), cover = new("77806a");
        float mid = (min.Z + max.Z) / 2;
        _s.Block(Iron, new(min.X, 0.72f, min.Z), new(max.X, 0.95f, max.Z), new("6d6257"), 0.015f);
        _s.Block(Iron, new(min.X + 0.1f, 0.12f, min.Z + 0.5f), new(max.X - 0.1f, 0.72f, max.Z - 0.5f), dark, 0.02f);
        // A sheet over uneven crates: lumpy on top, roped down the sides.
        Vector3 o = new(min.X + 0.12f, 1.35f, min.Z + 0.06f), along = new(max.X - min.X - 0.24f, 0, 0), across = new(0, 0, max.Z - min.Z - 0.12f);
        _s.Block(Surface.Cloth, o with { Y = 0.95f }, new(max.X - 0.12f, 1.36f, max.Z - 0.06f), cover, 0.03f);
        _s.Sheet(Surface.Cloth, o, along, across, 24, 12, (u, v) => (0.17f + 0.06f * Mathf.Sin(u * 17) * Mathf.Sin(v * 6 + u * 4)) * Mathf.Min(1, 9 * Mathf.Min(Mathf.Min(u, 1 - u) * 2, Mathf.Min(v, 1 - v))), (_, _) => cover);
        for (float x = min.X + 0.6f; x < max.X - 0.3f; x += 0.95f) foreach (float z in new[] { min.Z + 0.05f, max.Z - 0.05f }) _s.Rod(Surface.Cloth, new(x, 0.9f, z), new(x + 0.3f, 1.42f, z), 0.011f, new("c4b48e"), 5);
        foreach (float x in new[] { min.X + 0.75f, min.X + 1.75f, max.X - 1.75f, max.X - 0.75f }) Wheels(x, min.Z, max.Z, mid);
    }

    void Wheels(float x, float z0, float z1, float mid)
    {
        foreach (float z in new[] { z0 + 0.03f, z1 - 0.03f })
        {
            float side = z < mid ? -1 : 1;
            _s.Tube(Surface.Gear, [new(x, 0.42f, z - side * 0.24f), new(x, 0.42f, z - side * 0.03f), new(x, 0.42f, z + side * 0.02f), new(x, 0.42f, z + side * 0.02f)], [0.42f, 0.42f, 0.36f, 0.24f], new("1d1d1e"), 22);
            _s.Rod(Iron, new(x, 0.42f, z), new(x, 0.42f, z + side * 0.03f), 0.22f, new("b9b6aa"), 16);
        }
    }

    /// <summary>The front of a lorry, standing with its trailer. Its nose points away from the nearer end of the map's middle line.</summary>
    void Cab(Vector3 min, Vector3 max, string color)
    {
        var paint = new Color(color == "" ? "8ea294" : color).Lerp(new("9a8f80"), 0.25f);
        float nose = min.X > 0 ? min.X : max.X, way = min.X > 0 ? 1 : -1, mid = (min.Z + max.Z) / 2, wide = max.Z - min.Z;
        void B(Surface s, float x0, float x1, float y0, float y1, float z0, float z1, Color c, float bevel = 0.02f) { Vector3 a = new(nose + way * x0, y0, z0), b = new(nose + way * x1, y1, z1); _s.Block(s, a.Min(b), a.Max(b), c, bevel); }
        B(Iron, 0.05f, 1.75f, 0.45f, 1.35f, min.Z + 0.04f, max.Z - 0.04f, paint, 0.06f);
        _s.Box(Iron, new(nose + way * 0.92f, 1.9f, mid), new(1.7f, 1.16f, wide - 0.1f), paint, 0.06f, 0, false, 0, null, 0.92f, 0.95f);
        B(Surface.Screen, 0.02f, 0.12f, 1.45f, 2.15f, min.Z + 0.18f, max.Z - 0.18f, new("1c2529"));
        B(Surface.Screen, 0.35f, 1.15f, 1.45f, 2.1f, min.Z + 0.02f, max.Z - 0.02f, new("1c2529"));
        B(Iron, 0, 0.1f, 0.75f, 1.2f, min.Z + 0.45f, max.Z - 0.45f, new("2b2c2f"), 0.015f);
        B(Iron, -0.02f, 0.16f, 0.4f, 0.64f, min.Z + 0.02f, max.Z - 0.02f, new("3a3a3a"), 0.03f);
        foreach (float z in new[] { min.Z + 0.26f, max.Z - 0.26f }) _s.Blob(Surface.Glass, new(nose + way * 0.03f, 0.95f, z), new(0.04f, 0.1f, 0.12f), new("d8d4c4"));
        Wheels(nose + way * 0.85f, min.Z, max.Z, mid);
    }

    /// <summary>Reeds laid across beams.</summary>
    void Matting(Vector3 min, Vector3 max)
    {
        for (float z = min.Z + 0.04f; z < max.Z; z += 0.13f) _roof.Box(Wood, new((min.X + max.X) / 2, max.Y - 0.01f + R(0, 0.012f), z), new(max.X - min.X, 0.02f, 0.075f), new Color("cbb485").Darkened(R(0, 0.2f)), 0.004f, 0, true, R(0, 1));
    }

    void Slab(Vector3 min, Vector3 max) => _roof.Block(Surface.Concrete, min, max, new("bdb8ac"), 0.02f);

    void Truck(Vector3 min, Vector3 max)
    {
        // A box van, nose to the west, filling its box.
        Color paint = new Color("8ea294"), dark = new("26272a"), trim = new Color("b9b6aa");
        float mid = (min.Z + max.Z) / 2, cab = min.X + 1.55f;
        _s.Block(Iron, new(cab + 0.06f, 0.55f, min.Z), max, new Color("d6d0c0"), 0.04f);
        for (float x = cab + 0.4f; x < max.X - 0.2f; x += 0.55f) foreach (float z in new[] { min.Z - 0.012f, max.Z - 0.012f }) _s.Block(Iron, new(x, 0.62f, z), new(x + 0.05f, max.Y - 0.08f, z + 0.024f), trim, 0.008f);
        _s.Block(Iron, new(min.X + 0.1f, 0.42f, min.Z + 0.12f), new(max.X - 0.05f, 0.6f, max.Z - 0.12f), dark, 0.02f);
        _s.Block(Iron, new(min.X, 0.45f, min.Z + 0.06f), new(cab, 1.2f, max.Z - 0.06f), paint, 0.07f);
        _s.Box(Iron, new(min.X + 0.93f, 1.62f, mid), new(1.24f, 0.9f, max.Z - min.Z - 0.16f), paint, 0.06f, 0, false, 0, null, 0.86f, 0.94f);
        _s.Box(Surface.Screen, new(min.X + 0.93f, 1.6f, mid), new(0.86f, 0.52f, max.Z - min.Z - 0.12f), new("1c2529"), 0.03f, 0, false, 0, null, 0.9f, 0.95f);
        _s.Box(Surface.Screen, new(min.X + 0.35f, 1.6f, mid), new(0.12f, 0.54f, max.Z - min.Z - 0.42f), new("1c2529"), 0.03f, 0, false, 0, new Basis(Vector3.Back, -0.16f));
        _s.Block(Iron, new(min.X - 0.03f, 0.4f, min.Z + 0.03f), new(min.X + 0.14f, 0.6f, max.Z - 0.03f), dark, 0.03f);
        _s.Block(Iron, new(min.X - 0.01f, 0.7f, min.Z + 0.5f), new(min.X + 0.05f, 1.02f, max.Z - 0.5f), dark, 0.015f);
        foreach (float z in new[] { min.Z + 0.28f, max.Z - 0.28f }) _s.Blob(Surface.Glass, new(min.X, 0.86f, z), new(0.04f, 0.1f, 0.12f), new("d8d4c4"));
        foreach (float x in new[] { min.X + 0.85f, max.X - 0.95f })
            foreach (float z in new[] { min.Z + 0.03f, max.Z - 0.03f })
            {
                float side = z < mid ? -1 : 1;
                _s.Tube(Surface.Gear, [new(x, 0.42f, z - side * 0.24f), new(x, 0.42f, z - side * 0.03f), new(x, 0.42f, z + side * 0.02f), new(x, 0.42f, z + side * 0.02f)], [0.42f, 0.42f, 0.36f, 0.24f], new("1d1d1e"), 22);
                _s.Rod(Iron, new(x, 0.42f, z), new(x, 0.42f, z + side * 0.03f), 0.22f, trim, 16);
            }
    }

    /// <summary>A block with floors of windows. In play it stands on its collision box; the floors above that are only for looks.</summary>
    void Building(Vector3 min, Vector3 max, Color tint, int floors, bool inPlay, float wear = 0.5f)
    {
        float ground = inPlay ? 3.6f : 3.4f, floor = 3.1f, top = inPlay ? Mathf.Max(max.Y, ground + floor * (floors - 1) + 0.5f) : ground + floor * (floors - 1) + 0.5f;
        max.Y = top;
        _s.Block(Surface.Plaster, min, max, tint, 0.02f, wear, false, R(0, 1));
        var stone = tint.Lightened(0.25f);
        void Band(float y, float h, float o) => _s.Block(Surface.Concrete, new(min.X - o, y, min.Z - o), new(max.X + o, y + h, max.Z + o), stone, 0.02f);
        Band(ground, 0.16f, 0.07f); Band(top - 0.5f, 0.14f, 0.09f);
        // A low wall round the roof.
        _s.Block(Surface.Plaster, new(min.X, top, min.Z), new(max.X, top + 0.6f, min.Z + 0.25f), tint, 0.02f, wear); _s.Block(Surface.Plaster, new(min.X, top, max.Z - 0.25f), new(max.X, top + 0.6f, max.Z), tint, 0.02f, wear);
        _s.Block(Surface.Plaster, new(min.X, top, min.Z), new(min.X + 0.25f, top + 0.6f, max.Z), tint, 0.02f, wear); _s.Block(Surface.Plaster, new(max.X - 0.25f, top, min.Z), new(max.X, top + 0.6f, max.Z), tint, 0.02f, wear);
        Face(new(min.X, 0, max.Z), Vector3.Right, Vector3.Back, max.X - min.X, floors, ground, floor, inPlay);
        Face(new(min.X, 0, min.Z), Vector3.Right, Vector3.Forward, max.X - min.X, floors, ground, floor, inPlay);
        Face(new(max.X, 0, min.Z), Vector3.Back, Vector3.Right, max.Z - min.Z, floors, ground, floor, inPlay);
        Face(new(min.X, 0, min.Z), Vector3.Back, Vector3.Left, max.Z - min.Z, floors, ground, floor, inPlay);
        for (int i = 0; i < 2; i++)
        {
            var at = new Vector3(R(min.X + 1.4f, max.X - 1.4f), top, R(min.Z + 1.4f, max.Z - 1.4f));
            if (i == 0)
            {
                // Water tank on a frame.
                foreach (float x in new[] { -0.5f, 0.5f }) foreach (float z in new[] { -0.4f, 0.4f }) _s.Rod(Iron, at + new Vector3(x, 0, z), at + new Vector3(x, 1.1f, z), 0.03f, new("6a5f55"), 6);
                _s.Rod(Iron, at + new Vector3(-0.8f, 1.6f, 0), at + new Vector3(0.8f, 1.6f, 0), 0.52f, new Color("bdbab0"), 18);
            }
            else
            {
                _s.Rod(Iron, at, at + new Vector3(0, 2.4f, 0), 0.02f, new("5a5550"), 6);
                for (int k = 0; k < 4; k++) _s.Rod(Iron, at + new Vector3(-0.35f, 1.6f + k * 0.2f, 0), at + new Vector3(0.35f, 1.6f + k * 0.2f, 0), 0.008f, new("5a5550"), 4);
            }
        }
    }

    void Face(Vector3 corner, Vector3 along, Vector3 way, float wide, int floors, float ground, float floor, bool inPlay)
    {
        Vector3 P(float u, float y, float o) => corner + along * u + Vector3.Up * y + way * o;
        void B(Surface s, float u0, float u1, float y0, float y1, float o0, float o1, Color c, float bevel = 0.012f, bool turned = false) { Vector3 a = P(u0, y0, o0), b = P(u1, y1, o1); _s.Block(s, a.Min(b), a.Max(b), c, bevel, 0, turned, u0 * 0.37f); }
        int n = Mathf.Max(1, Mathf.RoundToInt(wide / 2.9f));
        var paint = Shutter();
        var trim = new Color("ddd5c4");
        for (int f = 0; f < floors; f++)
            for (int i = 0; i < n; i++)
            {
                float mid = (i + 0.5f) * wide / n, y = f == 0 ? 0 : ground + floor * (f - 1) + 0.95f;
                bool lit = _style.Lamps && _r.NextDouble() < 0.3;
                var pane = lit ? new Color("ffb765").Darkened(R(0.2f, 0.55f)) : new Color("20282b");
                var glass = lit ? Surface.Glow : Surface.Glass;
                if (f == 0)
                {
                    if (i % 2 == 0)
                    {
                        // A rolled-down shop shutter, with a painted board above it.
                        float w = 1.15f;
                        var steel = Any(new Color("7f9490"), new Color("a39070"), new Color("8795a0"));
                        B(Surface.Concrete, mid - w - 0.12f, mid + w + 0.12f, 0, 2.62f, 0, 0.05f, trim);
                        for (int k = 0; k < 20; k++) B(Iron, mid - w, mid + w, 0.02f + k * 0.122f, 0.13f + k * 0.122f, 0.04f, 0.075f, steel, 0.02f);
                        B(Wood, mid - w - 0.15f, mid + w + 0.15f, 2.7f, 3.2f, 0, 0.1f, paint, 0.02f, true);
                    }
                    else
                    {
                        B(Surface.Concrete, mid - 0.62f, mid + 0.62f, 0, 2.3f, 0, 0.05f, trim);
                        B(Wood, mid - 0.5f, mid + 0.5f, 0.04f, 2.18f, 0.03f, 0.075f, paint);
                        B(Wood, mid - 0.4f, mid - 0.05f, 0.2f, 1.9f, 0.06f, 0.09f, paint.Lightened(0.1f)); B(Wood, mid + 0.05f, mid + 0.4f, 0.2f, 1.9f, 0.06f, 0.09f, paint.Lightened(0.1f));
                        if (inPlay || _r.NextDouble() < 0.3) { Lamp(P(mid, 2.75f, 0.02f), way * 0.22f); if (inPlay) _lamps.Add(P(mid, 2.55f, 0.6f)); }
                    }
                    if (i > 0 && _r.NextDouble() < 0.35) { float u = i * wide / n; _s.Rod(Surface.Gear, P(u, 0.1f, 0.05f), P(u, ground + floor * (floors - 1), 0.05f), 0.045f, trim.Darkened(0.35f), 8); }
                    continue;
                }
                float h = 1.45f, half = 0.52f;
                B(Surface.Concrete, mid - half - 0.1f, mid + half + 0.1f, y - 0.1f, y + h + 0.1f, 0, 0.06f, trim);
                B(glass, mid - half, mid + half, y, y + h, 0.02f, 0.065f, pane, 0.004f);
                B(Wood, mid - 0.025f, mid + 0.025f, y, y + h, 0.05f, 0.085f, trim); B(Wood, mid - half, mid + half, y + h * 0.62f, y + h * 0.62f + 0.05f, 0.05f, 0.085f, trim, 0.01f, true);
                B(Surface.Concrete, mid - half - 0.16f, mid + half + 0.16f, y - 0.17f, y - 0.08f, 0, 0.16f, trim);
                if (_r.NextDouble() < 0.75) foreach (float s in new[] { mid - half - 0.62f, mid + half + 0.1f }) Slats(P(s, y - 0.02f, 0.02f), along * 0.52f, way * 0.045f, h + 0.04f, paint, !inPlay);
                if (_r.NextDouble() < 0.22)
                {
                    // Cooler box under the window.
                    B(Iron, mid - 0.42f, mid + 0.42f, y - 0.8f, y - 0.24f, 0.05f, 0.38f, new Color("cfcbc0"), 0.03f);
                    for (int k = 0; k < 6; k++) B(Iron, mid - 0.36f, mid + 0.2f, y - 0.72f + k * 0.075f, y - 0.69f + k * 0.075f, 0.375f, 0.39f, new("4a4a48"), 0.003f);
                }
                else if (!inPlay && _r.NextDouble() < 0.25 || inPlay && i % 3 == 1)
                {
                    B(Surface.Concrete, mid - 1.05f, mid + 1.05f, y - 0.95f, y - 0.8f, 0, 0.85f, trim, 0.02f);
                    var iron = new Color("4b4540");
                    B(Iron, mid - 1.02f, mid + 1.02f, y + 0.05f, y + 0.09f, 0.79f, 0.83f, iron, 0.005f);
                    for (int k = 0; k <= 14; k++) { float u = mid - 1 + k / 7f; _s.Rod(Iron, P(u, y - 0.8f, 0.81f), P(u, y + 0.06f, 0.81f), 0.011f, iron, 5); }
                }
            }
    }

    /// <summary>Things that belong to this one map: wires, washing, roof beams and a cloth shade.</summary>
    void Market()
    {
        void Wire(Vector3 a, Vector3 b, float sag, bool bulbs)
        {
            var path = Enumerable.Range(0, 13).Select(i => a.Lerp(b, i / 12f) - Vector3.Up * sag * 4 * (i / 12f) * (1 - i / 12f)).ToArray();
            _s.Tube(Surface.Gear, path, [0.011f], new("262422"), 5);
            if (bulbs) for (int i = 1; i < 12; i++) _s.Blob(Surface.Glow, path[i] - Vector3.Up * 0.07f, Vector3.One * 0.045f, new("ffd9a0"), 0, 8, 5);
        }
        // Over the main street and the square.
        Wire(new(-8, 5.6f, 7), new(6, 5.9f, 17), 0.9f, true);
        Wire(new(-8, 5.2f, 2), new(24, 5, 9), 1.3f, true);
        Wire(new(-8, 5.4f, -7), new(24, 5, -3), 1.5f, true);
        Wire(new(-8, 6.4f, 6), new(6, 6.4f, 25), 0.7f, false);
        Wire(new(-9, 6.6f, 8), new(7, 6.8f, 27), 0.9f, false);
        if (_style.Lamps) _lamps.AddRange([new(2, 4.4f, 5), new(9, 3.9f, 5.5f), new(8, 3.9f, -5), new(-1, 4.6f, 12)]);
        // Washing across the street.
        Wire(new(-8, 3.25f, 25.5f), new(6, 5.6f, 24.5f), 0.35f, false);
        for (int i = 0; i < 7; i++)
        {
            float t = 0.2f + i * 0.09f;
            var at = new Vector3(-8, 3.25f, 25.5f).Lerp(new(6, 5.6f, 24.5f), t) - Vector3.Up * 0.35f * 4 * t * (1 - t);
            float w = R(0.45f, 0.95f), h = R(0.5f, 0.95f);
            _s.Box(Surface.Cloth, at - Vector3.Up * h / 2, new(w, h, 0.015f), Any(new Color("ddd6c6"), new Color("9c5a48"), new Color("64788c"), new Color("b59a62")), 0.005f, 0, false, 0, new Basis(Vector3.Up, 0.07f));
        }
        // Tea house: round beams with reed matting over part of the room, which stripes the light.
        for (float x = -19.4f; x < -8.2f; x += 1.1f) _s.Rod(Surface.Planks, new(x, 3.34f, 13.7f), new(x, 3.34f, 26.6f), 0.075f, new Color("a08663"), 9);
        // Rugs and low cushions on the tea house floor.
        for (int i = 0; i < 3; i++)
        {
            var c = Any(new Color("8f4034"), new Color("3f5f70"));
            var at = new Vector3(-17 + i * 3.1f, 0.006f, 19.5f + R(-0.6f, 0.6f));
            _s.Box(Surface.Cloth, at, new(1.8f, 0.012f, 2.7f), c, 0.003f);
            _s.Box(Surface.Cloth, at + Vector3.Up * 0.003f, new(1.5f, 0.012f, 2.4f), new Color("c9b080"), 0.003f);
            _s.Box(Surface.Cloth, at + Vector3.Up * 0.006f, new(1.36f, 0.012f, 2.26f), c.Darkened(0.2f), 0.003f);
        }
        // Post office: pigeonholes for letters on the inner wall, papers on the floor, lamps, and rubble under the holes in the roof.
        for (int c = 0; c < 14; c++)
            for (int k = 0; k <= 6; k++)
            {
                float z = -29 + c * 0.42f;
                if (c < 13) _s.Block(Wood, new(2.86f, 0.5f + k * 0.3f, z), new(3, 0.52f + k * 0.3f, z + 0.42f), new Color("a08663"), 0.004f, 0, true);
                if (k == 0) _s.Block(Wood, new(2.86f, 0.42f, z - 0.01f), new(3, 2.32f, z + 0.01f), new Color("a08663"), 0.004f);
                else if (c < 13 && _r.NextDouble() < 0.4) for (int e = 0; e < 3; e++) _small.Box(Surface.Gear, new(2.9f, 0.32f + k * 0.3f, z + 0.1f + e * 0.05f), new(0.1f, 0.18f, 0.012f), new Color("d8cfb8").Darkened(R(0, 0.2f)), 0.002f, 0, false, 0, new Basis(Vector3.Right, R(-0.2f, 0.2f)));
            }
        for (int i = 0; i < 90; i++) _small.Box(Surface.Gear, new(R(-10, 12), 0.006f + i * 0.00004f, R(-33, -18.5f)), new(0.15f, 0.002f, 0.21f), new Color("d8cfb8").Darkened(R(0, 0.25f)), 0.0005f, 0, false, 0, new Basis(Vector3.Up, R(0, 6)));
        foreach (var hole in new Vector3[] { new(-5.5f, 0, -28.3f), new(8.2f, 0, -28.3f) })
            for (int i = 0; i < 120; i++)
            {
                float far = 1.7f * Mathf.Pow(R(0, 1), 0.7f), a = R(0, 6.3f), size = 0.04f + 0.13f * Mathf.Pow(R(0, 1), 3);
                _small.Box(i % 5 == 0 ? Surface.Brick : Surface.Concrete, hole + new Vector3(Mathf.Cos(a) * far, size * 0.4f + 0.12f * Mathf.Max(0, 1 - far), Mathf.Sin(a) * far), new(size * 2, size, size * 1.5f), i % 5 == 0 ? Colors.White : new Color("c4beb0"), size * 0.25f, 0, false, R(0, 1), new Basis(new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).Normalized(), R(0, 3)), R(0.7f, 1), R(0.7f, 1));
            }
        foreach (var at in new Vector3[] { new(-8.2f, 2.55f, -21.5f), new(0.2f, 2.55f, -21.5f), new(8, 2.55f, -21.5f), new(-1, 2.55f, -32) })
        {
            _s.Rod(Surface.Gear, at, at + Vector3.Up * 0.8f, 0.006f, new("302c28"), 5);
            _s.Tube(Surface.Gear, [at + Vector3.Up * 0.1f, at], [0.03f, 0.15f], new Color("4d6f70"), 16, false, 1, 0, false);
            _s.Blob(Surface.Glow, at, Vector3.One * 0.04f, new("ffd9a0"), 0, 8, 6);
            // Indoor lamps are on at any hour.
            _root.AddChild(new OmniLight3D { Position = at - Vector3.Up * 0.12f, LightColor = new("ffc689"), LightEnergy = _style.Lamps ? 2.4f : 1.9f, OmniRange = 9, OmniAttenuation = 1.1f, DistanceFadeEnabled = true, DistanceFadeBegin = 36, DistanceFadeLength = 8, LightVolumetricFogEnergy = 0.5f });
        }
        // Hanging dust, so the sun shows as shafts through the holes and the slatted roof.
        if (RenderingServer.GetCurrentRenderingMethod() == "forward_plus")
            foreach (var (at, size, thick) in new[] { (new Vector3(-4, 1.7f, -26), new Vector3(13.5f, 3.4f, 15.5f), 0.022f), (new Vector3(8, 1.7f, -26), new Vector3(9.5f, 3.4f, 15.5f), 0.022f), (new Vector3(-14, 1.6f, 20), new Vector3(11.4f, 3.2f, 11.4f), 0.02f) })
                _root.AddChild(new FogVolume { Position = at, Size = size, Shape = RenderingServer.FogVolumeShape.Box, Material = new FogMaterial { Density = thick, Albedo = new("efe4cf"), EdgeFade = 0.15f } });
        // Beams under the post office roof.
        var roof = new Color("bdb8ac");
        for (float x = -9.5f; x < 13; x += 2.2f) _roof.Block(Surface.Concrete, new(x, 3.2f, -33.7f), new(x + 0.2f, 3.42f, -18), roof.Darkened(0.1f), 0.015f);
    }

    /// <summary>The town beyond the walls, which nobody can reach.</summary>
    void Around(Vector3 lo, Vector3 hi, bool port)
    {
        void Row(Vector3 from, Vector3 step, float length, Vector3 back)
        {
            for (float at = 0; at < length;)
            {
                float wide = R(7, 12), deep = R(8, 11), gap = R(-0.2f, 1.6f);
                var a = from + step * at + back * R(1.5f, 4);
                var b = a + step * wide + back * deep;
                Building(a.Min(b) with { Y = 0 }, a.Max(b), Wall(), _r.Next(2, 5), false, R(0.35f, 0.6f));
                at += wide + gap;
            }
        }
        Row(new(lo.X, 0, lo.Z), Vector3.Right, hi.X - lo.X, Vector3.Forward);
        Row(new(lo.X, 0, hi.Z), Vector3.Right, hi.X - lo.X, Vector3.Back);
        if (port) { Quay(lo.X, -1, lo.Z, hi.Z); Quay(hi.X, 1, lo.Z, hi.Z); }
        else
        {
            Row(new(lo.X, 0, lo.Z), Vector3.Back, hi.Z - lo.Z, Vector3.Left);
            Row(new(hi.X, 0, lo.Z), Vector3.Back, hi.Z - lo.Z, Vector3.Right);
        }
        // A tower to steer by, to the north.
        Vector3 t = new(9, 0, lo.Z - 20);
        var pale = new Color("e6dcc8");
        _s.Block(Surface.Plaster, t - new Vector3(2, 0, 2), t + new Vector3(2, 12, 2), pale, 0.1f, 0.4f);
        _s.Block(Surface.Concrete, t + new Vector3(-2.4f, 12, -2.4f), t + new Vector3(2.4f, 12.5f, 2.4f), pale, 0.08f);
        foreach (float x in new[] { -1.6f, 1.6f }) foreach (float z in new[] { -1.6f, 1.6f }) _s.Rod(Surface.Concrete, t + new Vector3(x, 12.5f, z), t + new Vector3(x, 15.5f, z), 0.28f, pale, 12);
        _s.Block(Surface.Concrete, t + new Vector3(-2.3f, 15.5f, -2.3f), t + new Vector3(2.3f, 16, 2.3f), pale, 0.08f);
        _s.Box(Surface.Planks, t + new Vector3(0, 17.2f, 0), new(4.4f, 2.4f, 4.4f), new Color("a8674a"), 0.05f, 0, false, 0, null, 0.08f, 0.08f);
        // Palms over the walls: a few close, the rest beyond the first houses.
        for (int i = 0; i < 9; i++)
        {
            float side = i % 2 == 0 ? lo.X : hi.X, off = i < 3 ? -2.5f : R(2, 3), z = Mathf.Lerp(lo.Z, hi.Z, (i + R(0.2f, 0.8f)) / 9);
            if (port && i < 3) continue;
            Palm(new(side + (side < 0 ? -off : off), 0, z), R(5.5f, 8.5f));
        }
    }

    /// <summary>Beyond the harbor's long walls: stacked containers, and cranes standing over them.</summary>
    void Quay(float wall, int way, float from, float to)
    {
        string[] paints = ["8c5a4a", "4f7c8b", "6d7d4e", "a07b3c", "5b5f78", "9a9488"];
        for (float z = from + 2; z < to - 6; z += 6.6f)
            for (int row = 0; row < 2; row++)
            {
                int high = _r.Next(row == 0 ? 0 : 2, row == 0 ? 4 : 6);
                float x = wall + way * (4 + row * 2.8f);
                for (int k = 0; k < high; k++)
                {
                    Vector3 a = new(Mathf.Min(x, x + way * 2.4f), k * 2.6f, z + R(-0.1f, 0.1f)), b = a + new Vector3(2.4f, 2.6f, 6);
                    var tint = new Color(Any(paints)).Lerp(new("8f8a7c"), 0.3f);
                    _s.Block(Iron, a + new Vector3(0.05f, 0, 0.05f), b - new Vector3(0.05f, 0.04f, 0.05f), tint, 0.02f);
                    // Ribs only on the side that can be seen from the harbor, and the ends.
                    float near = way > 0 ? a.X : b.X;
                    for (float u = 0.2f; u < 5.8f; u += 0.4f) _s.Block(Iron, new(near - 0.03f, a.Y + 0.15f, a.Z + u), new(near + 0.03f, b.Y - 0.15f, a.Z + u + 0.2f), tint, 0.012f);
                    for (float u = 0.2f; u < 2.2f; u += 0.4f) foreach (float e in new[] { a.Z, b.Z }) _s.Block(Iron, new(a.X + u, a.Y + 0.15f, e - 0.03f), new(a.X + u + 0.2f, b.Y - 0.15f, e + 0.03f), tint, 0.012f);
                }
            }
        for (int i = 0; i < 2; i++) Crane(new(wall + way * 17, 0, Mathf.Lerp(from, to, i == 0 ? 0.27f : 0.71f)), -way);
    }

    /// <summary>A dockside crane: four legs, and a boom out over the yard.</summary>
    void Crane(Vector3 at, int way)
    {
        var tint = _r.Next(2) == 0 ? new Color("a8705a") : new Color("7f95a0");
        void Bar(Vector3 a, Vector3 b, float w) { a += at; b += at; _s.Block(Iron, a.Min(b) - Vector3.One * w / 2, a.Max(b) + Vector3.One * w / 2, tint, 0.04f); }
        foreach (float z in new[] { -4f, 4f })
        {
            foreach (float x in new[] { -4f, 4f }) Bar(new(x, 0, z), new(x, 17, z), 0.7f);
            Bar(new(-4, 9, z), new(4, 9, z), 0.6f);
            Bar(new(-4, 17, z), new(4, 17, z), 0.7f);
            _s.Rod(Iron, at + new Vector3(-4, 9, z), at + new Vector3(4, 17, z), 0.16f, tint, 6);
        }
        foreach (float x in new[] { -4f, 4f }) Bar(new(x, 17, -4), new(x, 17, 4), 0.6f);
        foreach (float z in new[] { -0.9f, 0.9f }) Bar(new(way * -9, 18, z), new(way * 15, 18, z), 0.5f);
        for (float x = -9; x <= 15; x += 2) Bar(new(way * x, 18, -0.9f), new(way * x, 18, 0.9f), 0.2f);
        Bar(new(way * 2, 18, 0), new(way * 2, 25, 0), 0.6f);
        foreach (float x in new[] { -8.5f, 8, 14.5f }) _s.Rod(Iron, at + new Vector3(way * 2, 25, 0), at + new Vector3(way * x, 18.2f, 0), 0.07f, new("3a3835"), 6);
        _s.Block(Iron, at + new Vector3(way * -6 - 1.6f, 18.4f, -1.4f), at + new Vector3(way * -6 + 1.6f, 20.6f, 1.4f), tint.Lightened(0.15f), 0.05f);
        _s.Rod(Iron, at + new Vector3(way * 10, 18, 0), at + new Vector3(way * 10, 11, 0), 0.04f, new("3a3835"), 5);
        _s.Block(Iron, at + new Vector3(way * 10 - 1.2f, 10.7f, -0.5f), at + new Vector3(way * 10 + 1.2f, 11, 0.5f), new("b08f3c"), 0.03f);
    }

    /// <summary>Things that belong to this one map: lamps, and marks on the ground.</summary>
    void Harbor(MapStats map, Vector3 lo, Vector3 hi)
    {
        // Lamps on the long shed walls, facing out of the shed and into it.
        foreach (var b in map.Boxes.Where(b => b.Color == "a08d78"))
        {
            Vector3 min = b.Min.G(), max = b.Max.G(), size = max - min, mid = (min + max) / 2;
            if (Mathf.Max(size.X, size.Z) < 6.5f) continue;
            var way = size.X > size.Z ? Vector3.Back : Vector3.Right;
            foreach (int s in new[] { -1, 1 })
            {
                var at = (mid with { Y = 3.05f }) + way * s * 0.15f;
                Lamp(at, way * s * 0.3f);
                _lamps.Add(at + way * s * 0.6f - Vector3.Up * 0.2f);
            }
        }
        // Floodlights under the crane in the middle.
        foreach (float x in new[] { -3.5f, 3.5f }) foreach (float z in new[] { -6.5f, 6.5f })
        {
            _s.Box(Surface.Gear, new(x, 6.9f, z), new(0.4f, 0.16f, 0.3f), new("3a3835"), 0.02f);
            _s.Box(Surface.Glow, new(x, 6.81f, z), new(0.3f, 0.02f, 0.2f), new("ffd9a0"), 0.002f);
            _lamps.Add(new(x, 5.4f, z));
            _tall.Add(_lamps[^1]);
        }
        // Lamps on arms over the outer walls, and on the tall stacks, so the open ground is not left dark.
        void Arm(Vector3 top, Vector3 way)
        {
            _s.Rod(Iron, top - Vector3.Up * 1.2f, top + Vector3.Up * 1.4f, 0.05f, new("6f6a60"), 8);
            _s.Rod(Iron, top + Vector3.Up * 1.35f, top + Vector3.Up * 1.7f + way * 1.3f, 0.035f, new("6f6a60"), 8);
            _s.Box(Surface.Gear, top + Vector3.Up * 1.7f + way * 1.45f, new(0.34f, 0.12f, 0.34f), new("3a3835"), 0.02f);
            _s.Box(Surface.Glow, top + Vector3.Up * 1.63f + way * 1.45f, new(0.24f, 0.02f, 0.24f), new("ffd9a0"), 0.002f);
            _lamps.Add(top + Vector3.Up * 0.6f + way * 2.4f);
            _tall.Add(_lamps[^1]);
        }
        for (int i = 0; i < 7; i++) foreach (int s in new[] { -1, 1 })
            Arm(new(s < 0 ? lo.X + 0.5f : hi.X - 0.5f, 4, Mathf.Lerp(lo.Z, hi.Z, (i + 0.5f) / 7)), Vector3.Left * s);
        for (int i = 0; i < 4; i++) foreach (int s in new[] { -1, 1 })
            Arm(new(Mathf.Lerp(lo.X, hi.X, (i + 0.5f) / 4), 4, s < 0 ? lo.Z + 0.5f : hi.Z - 0.5f), Vector3.Forward * s);
        foreach (var b in map.Boxes.Where(b => b.Material == "material.steel" && b.Min.Y == 0 && b.Max.Y is > 4 and < 6))
        {
            Vector3 mid = ((b.Min + b.Max) / 2).G(), half = ((b.Max - b.Min) / 2).G();
            foreach (int s in new[] { -1, 1 }) Arm(mid with { Y = b.Max.Y } + (half.X > half.Z ? new Vector3(0, 0, s * (half.Z - 0.1f)) : new(s * (half.X - 0.1f), 0, 0)), half.X > half.Z ? Vector3.Back * s : Vector3.Right * s);
        }
        // Painted lanes between the stacks, worn by tyres.
        foreach (float x in new[] { -30.5f, -10.5f, 10.5f, 30.5f })
            for (float z = lo.Z + 3; z < hi.Z - 4; z += 3.2f)
            {
                var line = new Vector3(x, 0.002f, z);
                if (_r.NextDouble() < 0.25 || map.Boxes.Skip(1).Any(b => b.Min.Y < 1 && x > b.Min.X - 0.3f && x < b.Max.X + 0.3f && z + 1.8f > b.Min.Z && z < b.Max.Z)) continue;
                _small.Box(Surface.Concrete, line + new Vector3(0, 0, 0.9f), new(0.13f, 0.004f, R(1.2f, 1.8f)), new Color("d6c88a").Darkened(R(0, 0.2f)), 0.0005f, 0, false, R(0, 1));
            }
    }

    void Palm(Vector3 at, float tall)
    {
        Vector3 bend = new(R(-0.9f, 0.9f), 0, R(-0.9f, 0.9f));
        var trunk = Enumerable.Range(0, 15).Select(i => at + bend * (i / 14f) * (i / 14f) + Vector3.Up * tall * i / 14f).ToArray();
        _s.Tube(Surface.Dirt, trunk, [.. Enumerable.Range(0, 15).Select(i => (i % 2 == 0 ? 0.17f : 0.145f) * (1.15f - i * 0.03f))], new Color("a08a70"), 9);
        for (int i = 0; i < 17; i++)
        {
            float turn = i * 2.4f + R(-0.2f, 0.2f), lift = R(-0.15f, 0.95f), length = R(2, 2.8f);
            var out_ = new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn));
            var side = out_.Cross(Vector3.Up);
            Vector3 Spine(float t) => trunk[^1] + out_ * length * t * (1 - 0.2f * t) + Vector3.Up * (lift * t * 1.7f - 1.9f * t * t);
            var green = new Color("6b7b3c").Darkened(R(0, 0.25f));
            for (int k = 1; k < 13; k++)
            {
                float t = k / 13f, w = 0.62f * Mathf.Sin(Mathf.Pi * Mathf.Min(1, t * 0.85f + 0.15f));
                foreach (int s in new[] { -1, 1 })
                {
                    Vector3 a = Spine(t), b = a + side * s * w + out_ * 0.25f - Vector3.Up * w * 0.55f;
                    _s.Tube(Surface.Leaf, [a, a.Lerp(b, 0.5f) + Vector3.Up * 0.03f, b], [0.03f, 0.036f, 0.004f], green, 3, false, 0.25f, 0, false);
                }
            }
        }
    }

    /// <summary>Stones, broken brick and tufts of grass, kept low and thickest beside walls.</summary>
    void Litter(MapStats map, Vector3 lo, Vector3 hi)
    {
        var walls = map.Boxes.Where(b => b.Min.Y < 0.1f && b.Max.Y > 0.5f).ToArray();
        for (int i = 0; i < 1500; i++)
        {
            var b = walls[_r.Next(walls.Length)];
            Vector3 min = b.Min.G(), max = b.Max.G();
            float off = 0.04f + 0.7f * Mathf.Pow(R(0, 1), 2.5f), u = R(0, 1);
            var at = _r.Next(4) switch
            {
                0 => new Vector3(Mathf.Lerp(min.X, max.X, u), 0, min.Z - off), 1 => new(Mathf.Lerp(min.X, max.X, u), 0, max.Z + off),
                2 => new(min.X - off, 0, Mathf.Lerp(min.Z, max.Z, u)), _ => new(max.X + off, 0, Mathf.Lerp(min.Z, max.Z, u)),
            };
            if (at.X < lo.X + 1 || at.X > hi.X - 1 || at.Z < lo.Z + 1 || at.Z > hi.Z - 1) continue;
            if (_r.NextDouble() < 0.82)
            {
                float s = 0.02f + 0.07f * Mathf.Pow(R(0, 1), 3);
                var turn = new Basis(new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).Normalized(), R(0, 6));
                bool brick = _r.NextDouble() < 0.25;
                _small.Box(brick ? Surface.Brick : Surface.Concrete, at + Vector3.Up * s * 0.4f, new Vector3(s * 2, s * R(0.7f, 1.4f), s * R(1, 1.8f)), brick ? new Color("ffffff") : new Color("cdbfa6"), s * 0.35f, 0, false, R(0, 1), turn, R(0.6f, 1), R(0.6f, 1));
            }
            else
                for (int k = 0; k < 9; k++)
                {
                    var lean = new Vector3(R(-0.1f, 0.1f), R(0.09f, 0.24f), R(-0.1f, 0.1f));
                    var root = at + new Vector3(R(-0.05f, 0.05f), 0, R(-0.05f, 0.05f));
                    _small.Tube(Surface.Leaf, [root, root + lean * 0.6f, root + lean + new Vector3(lean.X, -0.02f, lean.Z)], [0.006f, 0.005f, 0.001f], new Color("8a8548").Darkened(R(0, 0.3f)), 3, false, 1, 0, false);
                }
        }
    }
}
