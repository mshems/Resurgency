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
    readonly Node3D _root;
    readonly Random _r = new(5);
    readonly List<Vector3> _lamps = [];
    const Surface Wood = Surface.Planks, Iron = Surface.Metal;

    float R(float a, float b) => a + (float)_r.NextDouble() * (b - a);
    Color C(string clean, string detailed) => _style.Pick(clean, detailed);
    T Any<T>(params T[] of) => of[_r.Next(of.Length)];
    Color Shutter() => Any(C("3f8f93", "4d7f86"), C("5a9a72", "5f7f5c"), C("d9834f", "8a6a4a"), C("4f79a8", "56718a"));
    Color Wall() => Any(C("f0cf9d", "e8cfa4"), C("e8b98a", "d9b48c"), C("f3dfbf", "efe2c8"), C("d99b78", "cf9f80"), C("d5cdb8", "cfc8b4"));

    Dressing(Node3D root, Style style) => (_root, _style) = (root, style);

    public static void Build(Node3D root, MapStats map, Style style) => new Dressing(root, style).Run(map);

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
            else if (kind == "steel" && size.Y > 2) { if (size.X > size.Z && size.Z < 2.1f) Truck(min, max); else Container(min, max); }
            else if (kind == "steel") Cabinet(min, max);
            else if (kind == "wood" && min.Y > 2) Awning(min, max, b.Color);
            else if (kind == "wood" && min.Y > 0.5f) _s.Block(Wood, min, max, C("8a5f3c", "8f7a62"), 0.01f);
            else if (kind == "wood" && b.Color != "") Stall(min, max);
            else if (kind == "wood" && size.Y < 1.15f) Counter(min, max);
            else if (kind == "wood") Crate(min, max);
            else if (Mathf.Min(size.X, size.Z) > 5) { Building(min, max with { Y = max.Y }, Wall(), 2, true); }
            else if (b.Color == "bdb6a6") Basin(min, max);
            else if (kind == "concrete" && Mathf.Min(size.X, size.Z) > 1.5f || size.Y < 0.95f) _s.Block(Surface.Concrete, min, max, C("e0d2b4", "c4beb0"), 0.03f, 0, false, R(0, 1));
            else if (min.Y > 1.5f || kind == "plaster" || Mathf.Min(size.X, size.Z) < 0.45f && b.Color != "") RoomWall(min, max, kind == "plaster" && b.Color == "c9a982" ? C("efc48d", "e6c79c") : C("dcd6c4", "d3d6c8"));
            else LooseWall(min, max);
        }
        if (map.Name == "Market") Market();
        Around(lo, hi);
        Litter(map, lo, hi);
        _s.AddTo(_root, _style);
        _small.AddTo(_root, _style, shadow: false, near: 38);
        Hide(map);
        if (_style.Lamps) foreach (var at in _lamps)
            _root.AddChild(new OmniLight3D { Position = at, LightColor = new("ffb56a"), LightEnergy = 2.4f, OmniRange = 8.5f, OmniAttenuation = 1.3f, ShadowEnabled = _lamps.IndexOf(at) % 3 == 0, OmniShadowMode = OmniLight3D.ShadowMode.DualParaboloid, DistanceFadeEnabled = true, DistanceFadeBegin = 34, DistanceFadeLength = 10, DistanceFadeShadow = 16, LightVolumetricFogEnergy = 1.4f, LightSize = 0.05f });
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
        _s.Sheet(Surface.Ground, new(min.X, 0, min.Z), new(max.X - min.X, 0, 0), new(0, 0, max.Z - min.Z), 50, 84, (_, _) => 0, (_, _) => C("ffe6c4", "ffffff"), _style.Clean ? 0 : 0.62f);
        _s.Sheet(Surface.Dirt, new(min.X - 60, -0.05f, min.Z - 60), new(max.X - min.X + 120, 0, 0), new(0, 0, max.Z - min.Z + 120), 4, 4, (_, _) => 0, (_, _) => C("d8b183", "ffffff"));
    }

    void Boundary(Vector3 min, Vector3 max)
    {
        var tint = C("e2b98c", "d8c2a0");
        _s.Block(Surface.Plaster, min, max, tint, 0.01f, 0.55f);
        bool wide = max.X - min.X > max.Z - min.Z;
        _s.Block(Surface.Concrete, new(min.X - 0.08f, max.Y, min.Z - 0.08f), new(max.X + 0.08f, max.Y + 0.14f, max.Z + 0.08f), C("c79a72", "ded6c6"), 0.03f);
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
        var frame = C("3f8f93", "9a8468");
        if (max.Y < 1.2f && length < 2.5f)
        {
            // A window: sill, sides and head, and shutters folded back.
            _s.Block(Surface.Concrete, At(-0.08f, 1, -0.1f), At(length + 0.08f, 1.05f, thick + 0.1f), C("f3e6cc", "d8d2c4"), 0.012f);
            Piece(-0.02f, 0.06f, 1.05f, 2, frame); Piece(length - 0.06f, length + 0.02f, 1.05f, 2, frame); Piece(-0.08f, length + 0.08f, 1.98f, 2.08f, frame);
            var paint = C("3f8f93", "4d7f86");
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
        if (max.Y > 3) _s.Block(Surface.Concrete, At(-0.02f, max.Y, -0.07f), At(length + 0.02f, max.Y + 0.12f, thick + 0.07f), C("f3e6cc", "d8d2c4"), 0.02f);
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
        var iron = C("4a4f55", "4a4642");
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
            _s.Block(tall ? Surface.Concrete : Surface.Concrete, p, q, C("cfc6b4", "c9c4b8").Darkened(R(0, 0.12f)), 0.03f, 0, false, R(0, 1));
            if (tall) { var g = wide ? new Vector3(0, 0, 0.1f) : new(0.1f, 0, 0); _s.Block(Surface.Concrete, p - g, (q + g) with { Y = 0.16f }, C("b8ad98", "b5afa2"), 0.05f); }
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
                    _s.Blob(Surface.Cloth, at, new(length / n * 0.53f, tall * 0.62f, thick / deep * 0.54f), C("dcbf8a", "cdb68c").Darkened(R(0, 0.22f)), 0.38f, 12, 7, turn);
                }
    }

    void Crate(Vector3 min, Vector3 max)
    {
        var size = max - min;
        // A big box is shown as a few crates standing together.
        int nx = Mathf.Max(1, Mathf.RoundToInt(size.X / 1.05f)), nz = Mathf.Max(1, Mathf.RoundToInt(size.Z / 1.05f));
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
            {
                var a = new Vector3(min.X + size.X * i / nx + 0.01f, 0, min.Z + size.Z * k / nz + 0.01f);
                var b = new Vector3(min.X + size.X * (i + 1) / nx - 0.01f, max.Y - R(0, 0.06f), min.Z + size.Z * (k + 1) / nz - 0.01f);
                var tint = Any(C("c98d52", "c9b08a"), C("b97b45", "b39a76"), C("d79c5e", "d6bd95"));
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
        var tint = C("a9683c", "a58a68");
        _s.Block(Wood, min + new Vector3(0.05f, 0, 0.05f), max - new Vector3(0.05f, 0.05f, 0.05f), tint, 0.01f);
        _s.Block(Wood, min with { Y = max.Y - 0.06f }, max, tint.Lightened(0.12f), 0.015f, 0, max.X - min.X > max.Z - min.Z);
        _s.Block(Wood, min with { Y = 0 }, max with { Y = 0.1f }, tint.Darkened(0.3f), 0.01f);
        for (int i = 0; i < 4; i++) Pot(new(R(min.X + 0.15f, max.X - 0.15f), max.Y, R(min.Z + 0.15f, max.Z - 0.15f)), R(0.06f, 0.1f), Any(C("d9674a", "a8674a"), C("e8e0cc", "d8d0bc"), C("3f8f93", "5a8288")));
    }

    void Pot(Vector3 at, float r, Color tint) => _s.Tube(Surface.Gear, [at, at + Vector3.Up * r * 0.8f, at + Vector3.Up * r * 1.7f, at + Vector3.Up * r * 2.1f, at + Vector3.Up * r * 2.4f], [r * 0.6f, r, r * 0.75f, r * 0.42f, r * 0.55f], tint, 12);

    static readonly string[][] Goods = [["ef9a3c", "d9822f"], ["c9402f", "a83226"], ["7fa83f", "6d8a3a"], ["e8c04a", "cfa63c"], ["7a4a78", "5a3658"]];

    void Stall(Vector3 min, Vector3 max)
    {
        var tint = C("b5794a", "b39874");
        // A plank top and skirt; the front hangs with cloth.
        _s.Block(Wood, min with { Y = max.Y - 0.07f }, max, tint, 0.01f, 0, true);
        _s.Block(Wood, min + new Vector3(0.06f, 0, 0.06f), max - new Vector3(0.06f, 0.07f, 0.06f), tint.Darkened(0.35f), 0.01f, 0, true, R(0, 1));
        var cloth = Any(C("c9563f", "a5523c"), C("3f8f93", "4f7a80"), C("e0b04a", "b8924a"));
        foreach (float z in new[] { min.Z + 0.045f, max.Z - 0.045f }) _s.Block(Surface.Cloth, new(min.X + 0.1f, 0.18f, z - 0.012f), new(max.X - 0.1f, max.Y - 0.05f, z + 0.012f), cloth, 0.004f);
        int n = 4;
        for (int i = 0; i < n; i++)
        {
            if (_r.NextDouble() < 0.15) continue;
            float w = (max.X - min.X) / n, x = min.X + w * (i + 0.5f), z = (min.Z + max.Z) / 2;
            var g = Goods[_r.Next(Goods.Length)];
            var tray = C("d79c5e", "c4a981");
            // Trays of fruit, tipped toward the buyer.
            float h = 0.13f, d = 0.36f;
            foreach (float s in new[] { -1f, 1f })
            {
                _s.Box(Wood, new(x + s * (w / 2 - 0.04f), max.Y + h / 2, z), new(0.02f, h, d * 2), tray, 0.003f, 0, false, R(0, 1));
                _s.Box(Wood, new(x, max.Y + h / 2, z + s * d), new(w - 0.08f, h, 0.02f), tray, 0.003f, 0, true, R(0, 1));
            }
            for (int a = 0; a < 5; a++)
                for (int b = 0; b < 7; b++)
                    _small.Blob(Surface.Gear, new(x + (a - 2) * (w - 0.16f) / 5 + R(-0.01f, 0.01f), max.Y + 0.09f + R(0, 0.05f), z + (b - 3) * 0.1f + R(-0.012f, 0.012f)), Vector3.One * R(0.045f, 0.06f), C(g[0], g[1]).Darkened(R(0, 0.2f)), 0, 8, 5);
        }
    }

    void Awning(Vector3 min, Vector3 max, string color)
    {
        var a = Color.FromString(color, Colors.White);
        a = _style.Clean ? a.Lightened(0.08f) with { S = Mathf.Min(1, a.S * 1.25f) } : a.Darkened(0.05f);
        var b = C("f6ead0", "ddd2ba");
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
        var stone = C("e0d2b4", "cfc7b6");
        _s.Block(Surface.Concrete, min with { Y = 0 }, max with { Y = max.Y - 0.12f }, stone, 0.04f);
        _s.Block(Surface.Concrete, new(min.X - 0.04f, max.Y - 0.14f, min.Z - 0.04f), new(max.X + 0.04f, max.Y, max.Z + 0.04f), stone.Lightened(0.1f), 0.03f);
        _s.Block(Surface.Glass, new(min.X + 0.2f, max.Y - 0.02f, min.Z + 0.2f), new(max.X - 0.2f, max.Y + 0.004f, max.Z - 0.2f), C("4fa3ad", "3a4c4a"), 0.001f);
        _s.Rod(Surface.Concrete, new((min.X + max.X) / 2, max.Y, 0), new((min.X + max.X) / 2, max.Y + 0.55f, 0), 0.09f, stone, 12, 0.06f);
        _s.Blob(Surface.Concrete, new((min.X + max.X) / 2, max.Y + 0.6f, 0), Vector3.One * 0.12f, stone);
    }

    void Cabinet(Vector3 min, Vector3 max)
    {
        var tint = C("6f9a9a", "7d8a86");
        _s.Block(Iron, min, max, tint, 0.02f);
        for (float z = min.Z + 0.1f; z < max.Z - 0.3f; z += 0.6f)
            foreach (float x in new[] { min.X - 0.012f, max.X - 0.012f })
                for (int y = 0; y < 3; y++) _s.Block(Iron, new(x, 0.08f + y * 0.4f, z), new(x + 0.024f, 0.44f + y * 0.4f, z + 0.55f), tint.Lightened(0.08f), 0.006f);
    }

    void Container(Vector3 min, Vector3 max)
    {
        var tint = C("3f86a0", "5f8794");
        _s.Block(Iron, min + new Vector3(0.05f, 0.06f, 0.05f), max - new Vector3(0.05f, 0.05f, 0.05f), tint, 0.01f);
        for (float z = min.Z + 0.12f; z < max.Z - 0.1f; z += 0.24f) foreach (float x in new[] { min.X, max.X - 0.05f }) _s.Block(Iron, new(x, 0.15f, z), new(x + 0.05f, max.Y - 0.15f, z + 0.12f), tint, 0.018f);
        for (float x = min.X + 0.12f; x < max.X - 0.1f; x += 0.24f) foreach (float z in new[] { min.Z, max.Z - 0.05f }) _s.Block(Iron, new(x, 0.15f, z), new(x + 0.12f, max.Y - 0.15f, z + 0.05f), tint, 0.018f);
        var rail = tint.Darkened(0.2f);
        foreach (float y in new[] { 0f, max.Y - 0.16f })
        {
            foreach (float z in new[] { min.Z, max.Z - 0.1f }) _s.Block(Iron, new(min.X, y, z), new(max.X, y + 0.16f, z + 0.1f), rail, 0.015f);
            foreach (float x in new[] { min.X, max.X - 0.1f }) _s.Block(Iron, new(x, y, min.Z), new(x + 0.1f, y + 0.16f, max.Z), rail, 0.015f);
        }
        foreach (float x in new[] { min.X, max.X - 0.12f }) foreach (float z in new[] { min.Z, max.Z - 0.12f }) _s.Block(Iron, new(x, 0, z), new(x + 0.12f, max.Y, z + 0.12f), rail, 0.015f);
    }

    void Truck(Vector3 min, Vector3 max)
    {
        // A box van, nose to the west, filling its box.
        Color paint = C("4f9a8a", "8ea294"), dark = new("26272a"), trim = C("e9e2d0", "b9b6aa");
        float mid = (min.Z + max.Z) / 2, cab = min.X + 1.55f;
        _s.Block(Iron, new(cab + 0.06f, 0.55f, min.Z), max, C("efe6d2", "d6d0c0"), 0.04f);
        for (float x = cab + 0.4f; x < max.X - 0.2f; x += 0.55f) foreach (float z in new[] { min.Z - 0.012f, max.Z - 0.012f }) _s.Block(Iron, new(x, 0.62f, z), new(x + 0.05f, max.Y - 0.08f, z + 0.024f), trim, 0.008f);
        _s.Block(Iron, new(min.X + 0.1f, 0.42f, min.Z + 0.12f), new(max.X - 0.05f, 0.6f, max.Z - 0.12f), dark, 0.02f);
        _s.Block(Iron, new(min.X, 0.45f, min.Z + 0.06f), new(cab, 1.2f, max.Z - 0.06f), paint, 0.07f);
        _s.Box(Iron, new(min.X + 0.93f, 1.62f, mid), new(1.24f, 0.9f, max.Z - min.Z - 0.16f), paint, 0.06f, 0, false, 0, null, 0.86f, 0.94f);
        _s.Box(Surface.Glass, new(min.X + 0.93f, 1.6f, mid), new(0.86f, 0.52f, max.Z - min.Z - 0.12f), new("1c2529"), 0.03f, 0, false, 0, null, 0.9f, 0.95f);
        _s.Box(Surface.Glass, new(min.X + 0.35f, 1.6f, mid), new(0.12f, 0.54f, max.Z - min.Z - 0.42f), new("1c2529"), 0.03f, 0, false, 0, new Basis(Vector3.Back, -0.16f));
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
                _s.Rod(Iron, at + new Vector3(-0.8f, 1.6f, 0), at + new Vector3(0.8f, 1.6f, 0), 0.52f, C("e9e2d0", "bdbab0"), 18);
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
        var trim = C("f6ead0", "ddd5c4");
        for (int f = 0; f < floors; f++)
            for (int i = 0; i < n; i++)
            {
                float mid = (i + 0.5f) * wide / n, y = f == 0 ? 0 : ground + floor * (f - 1) + 0.95f;
                bool lit = _style.Lamps && _r.NextDouble() < 0.3;
                var pane = lit ? new Color("ffb765").Darkened(R(0.2f, 0.55f)) : C("33515c", "20282b");
                var glass = lit ? Surface.Glow : Surface.Glass;
                if (f == 0)
                {
                    if (i % 2 == 0)
                    {
                        // A rolled-down shop shutter, with a painted board above it.
                        float w = 1.15f;
                        var steel = Any(C("5fa0a0", "7f9490"), C("d9a24f", "a39070"), C("7f9fb8", "8795a0"));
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
                    B(Iron, mid - 0.42f, mid + 0.42f, y - 0.8f, y - 0.24f, 0.05f, 0.38f, C("efe9da", "cfcbc0"), 0.03f);
                    for (int k = 0; k < 6; k++) B(Iron, mid - 0.36f, mid + 0.2f, y - 0.72f + k * 0.075f, y - 0.69f + k * 0.075f, 0.375f, 0.39f, new("4a4a48"), 0.003f);
                }
                else if (!inPlay && _r.NextDouble() < 0.25 || inPlay && i % 3 == 1)
                {
                    B(Surface.Concrete, mid - 1.05f, mid + 1.05f, y - 0.95f, y - 0.8f, 0, 0.85f, trim, 0.02f);
                    var iron = C("4a4f55", "4b4540");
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
            _s.Box(Surface.Cloth, at - Vector3.Up * h / 2, new(w, h, 0.015f), Any(C("f6ead0", "ddd6c6"), C("c9563f", "9c5a48"), C("4f79a8", "64788c"), C("e0b04a", "b59a62")), 0.005f, 0, false, 0, new Basis(Vector3.Up, 0.07f));
        }
        // Tea house: round beams with reed matting over part of the room, which stripes the light.
        for (float x = -19.4f; x < -8.2f; x += 1.1f) _s.Rod(Surface.Planks, new(x, 3.34f, 13.7f), new(x, 3.34f, 26.6f), 0.075f, C("a9683c", "a08663"), 9);
        for (float z = 14.6f; z < 20.6f; z += 0.13f) _s.Box(Surface.Planks, new(-14, 3.44f + R(0, 0.012f), z), new(12, 0.02f, 0.075f), C("dcb272", "cbb485").Darkened(R(0, 0.2f)), 0.004f, 0, true, R(0, 1));
        // Rugs and low cushions on the tea house floor.
        for (int i = 0; i < 3; i++)
        {
            var c = Any(C("c9563f", "8f4034"), C("3f6f93", "3f5f70"));
            var at = new Vector3(-17 + i * 3.1f, 0.006f, 19.5f + R(-0.6f, 0.6f));
            _s.Box(Surface.Cloth, at, new(1.8f, 0.012f, 2.7f), c, 0.003f);
            _s.Box(Surface.Cloth, at + Vector3.Up * 0.003f, new(1.5f, 0.012f, 2.4f), C("f0d9a8", "c9b080"), 0.003f);
            _s.Box(Surface.Cloth, at + Vector3.Up * 0.006f, new(1.36f, 0.012f, 2.26f), c.Darkened(0.2f), 0.003f);
        }
        // Post office: pigeonholes for letters on the inner wall, papers on the floor, lamps, and rubble under the holes in the roof.
        for (int c = 0; c < 14; c++)
            for (int k = 0; k <= 6; k++)
            {
                float z = -29 + c * 0.42f;
                if (c < 13) _s.Block(Wood, new(2.86f, 0.5f + k * 0.3f, z), new(3, 0.52f + k * 0.3f, z + 0.42f), C("a9683c", "a08663"), 0.004f, 0, true);
                if (k == 0) _s.Block(Wood, new(2.86f, 0.42f, z - 0.01f), new(3, 2.32f, z + 0.01f), C("a9683c", "a08663"), 0.004f);
                else if (c < 13 && _r.NextDouble() < 0.4) for (int e = 0; e < 3; e++) _small.Box(Surface.Gear, new(2.9f, 0.32f + k * 0.3f, z + 0.1f + e * 0.05f), new(0.1f, 0.18f, 0.012f), C("f6ead0", "d8cfb8").Darkened(R(0, 0.2f)), 0.002f, 0, false, 0, new Basis(Vector3.Right, R(-0.2f, 0.2f)));
            }
        for (int i = 0; i < 90; i++) _small.Box(Surface.Gear, new(R(-10, 12), 0.006f + i * 0.00004f, R(-33, -18.5f)), new(0.15f, 0.002f, 0.21f), C("f6ead0", "d8cfb8").Darkened(R(0, 0.25f)), 0.0005f, 0, false, 0, new Basis(Vector3.Up, R(0, 6)));
        foreach (var hole in new Vector3[] { new(-5.5f, 0, -28.3f), new(8.2f, 0, -28.3f) })
            for (int i = 0; i < 120; i++)
            {
                float far = 1.7f * Mathf.Pow(R(0, 1), 0.7f), a = R(0, 6.3f), size = 0.04f + 0.13f * Mathf.Pow(R(0, 1), 3);
                _small.Box(i % 5 == 0 ? Surface.Brick : Surface.Concrete, hole + new Vector3(Mathf.Cos(a) * far, size * 0.4f + 0.12f * Mathf.Max(0, 1 - far), Mathf.Sin(a) * far), new(size * 2, size, size * 1.5f), i % 5 == 0 ? Colors.White : C("cfc6b4", "c4beb0"), size * 0.25f, 0, false, R(0, 1), new Basis(new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).Normalized(), R(0, 3)), R(0.7f, 1), R(0.7f, 1));
            }
        foreach (var at in new Vector3[] { new(-8.2f, 2.55f, -21.5f), new(0.2f, 2.55f, -21.5f), new(8, 2.55f, -21.5f), new(-1, 2.55f, -32) })
        {
            _s.Rod(Surface.Gear, at, at + Vector3.Up * 0.8f, 0.006f, new("302c28"), 5);
            _s.Tube(Surface.Gear, [at + Vector3.Up * 0.1f, at], [0.03f, 0.15f], C("3f8f93", "4d6f70"), 16, false, 1, 0, false);
            _s.Blob(Surface.Glow, at, Vector3.One * 0.04f, new("ffd9a0"), 0, 8, 6);
            // Indoor lamps are on at any hour.
            _root.AddChild(new OmniLight3D { Position = at - Vector3.Up * 0.12f, LightColor = new("ffc689"), LightEnergy = _style.Lamps ? 2.4f : 1.9f, OmniRange = 9, OmniAttenuation = 1.1f, DistanceFadeEnabled = true, DistanceFadeBegin = 36, DistanceFadeLength = 8, LightVolumetricFogEnergy = 0.5f });
        }
        // Hanging dust, so the sun shows as shafts through the holes and the slatted roof.
        if (RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && !_style.Clean)
            foreach (var (at, size, thick) in new[] { (new Vector3(-4, 1.7f, -26), new Vector3(13.5f, 3.4f, 15.5f), 0.022f), (new Vector3(8, 1.7f, -26), new Vector3(9.5f, 3.4f, 15.5f), 0.022f), (new Vector3(-14, 1.6f, 20), new Vector3(11.4f, 3.2f, 11.4f), 0.02f) })
                _root.AddChild(new FogVolume { Position = at, Size = size, Shape = RenderingServer.FogVolumeShape.Box, Material = new FogMaterial { Density = thick, Albedo = new("efe4cf"), EdgeFade = 0.15f } });
        // Post office: a flat roof with two holes blown in it.
        var roof = C("cfc6b4", "bdb8ac");
        foreach (var (x0, x1, z0, z1) in new[] { (-11f, 13f, -34f, -30.5f), (-11f, -7f, -30.5f, -26f), (-4f, 7f, -30.5f, -26f), (9.5f, 13f, -30.5f, -26f), (-11f, 13f, -26f, -17.7f) })
            _s.Block(Surface.Concrete, new(x0, 3.42f, z0), new(x1, 3.62f, z1), roof, 0.02f);
        for (float x = -9.5f; x < 13; x += 2.2f) _s.Block(Surface.Concrete, new(x, 3.2f, -33.7f), new(x + 0.2f, 3.42f, -18), roof.Darkened(0.1f), 0.015f);
    }

    /// <summary>The town beyond the walls, which nobody can reach.</summary>
    void Around(Vector3 lo, Vector3 hi)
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
        Row(new(lo.X, 0, lo.Z), Vector3.Back, hi.Z - lo.Z, Vector3.Left);
        Row(new(hi.X, 0, lo.Z), Vector3.Back, hi.Z - lo.Z, Vector3.Right);
        // A tower to steer by, to the north.
        Vector3 t = new(9, 0, lo.Z - 20);
        var pale = C("f3dfbf", "e6dcc8");
        _s.Block(Surface.Plaster, t - new Vector3(2, 0, 2), t + new Vector3(2, 12, 2), pale, 0.1f, 0.4f);
        _s.Block(Surface.Concrete, t + new Vector3(-2.4f, 12, -2.4f), t + new Vector3(2.4f, 12.5f, 2.4f), pale, 0.08f);
        foreach (float x in new[] { -1.6f, 1.6f }) foreach (float z in new[] { -1.6f, 1.6f }) _s.Rod(Surface.Concrete, t + new Vector3(x, 12.5f, z), t + new Vector3(x, 15.5f, z), 0.28f, pale, 12);
        _s.Block(Surface.Concrete, t + new Vector3(-2.3f, 15.5f, -2.3f), t + new Vector3(2.3f, 16, 2.3f), pale, 0.08f);
        _s.Box(Surface.Planks, t + new Vector3(0, 17.2f, 0), new(4.4f, 2.4f, 4.4f), C("c9563f", "a8674a"), 0.05f, 0, false, 0, null, 0.08f, 0.08f);
        foreach (var at in new Vector3[] { new(-27.5f, 0, 12), new(27, 0, 30), new(26.8f, 0, -8), new(-3, 0, -45), new(17, 0, -45.5f), new(-27, 0, -20) }) Palm(at, R(6.5f, 9));
        foreach (var at in new Vector3[] { new(-22.3f, 0, 10.5f), new(22.4f, 0, 12.5f), new(22.6f, 0, -14) }) Palm(at, R(5.5f, 7));
    }

    void Palm(Vector3 at, float tall)
    {
        Vector3 bend = new(R(-0.9f, 0.9f), 0, R(-0.9f, 0.9f));
        var trunk = Enumerable.Range(0, 15).Select(i => at + bend * (i / 14f) * (i / 14f) + Vector3.Up * tall * i / 14f).ToArray();
        _s.Tube(Surface.Dirt, trunk, [.. Enumerable.Range(0, 15).Select(i => (i % 2 == 0 ? 0.17f : 0.145f) * (1.15f - i * 0.03f))], C("a9794f", "a08a70"), 9);
        for (int i = 0; i < 17; i++)
        {
            float turn = i * 2.4f + R(-0.2f, 0.2f), lift = R(-0.15f, 0.95f), length = R(2, 2.8f);
            var out_ = new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn));
            var side = out_.Cross(Vector3.Up);
            Vector3 Spine(float t) => trunk[^1] + out_ * length * t * (1 - 0.2f * t) + Vector3.Up * (lift * t * 1.7f - 1.9f * t * t);
            var green = C("6f9f3f", "6b7b3c").Darkened(R(0, 0.25f));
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
                _small.Box(brick ? Surface.Brick : Surface.Concrete, at + Vector3.Up * s * 0.4f, new Vector3(s * 2, s * R(0.7f, 1.4f), s * R(1, 1.8f)), brick ? C("d08a62", "ffffff") : C("cbb796", "cdbfa6"), s * 0.35f, 0, false, R(0, 1), turn, R(0.6f, 1), R(0.6f, 1));
            }
            else
                for (int k = 0; k < 9; k++)
                {
                    var lean = new Vector3(R(-0.1f, 0.1f), R(0.09f, 0.24f), R(-0.1f, 0.1f));
                    var root = at + new Vector3(R(-0.05f, 0.05f), 0, R(-0.05f, 0.05f));
                    _small.Tube(Surface.Leaf, [root, root + lean * 0.6f, root + lean + new Vector3(lean.X, -0.02f, lean.Z)], [0.006f, 0.005f, 0.001f], C("8faf4f", "8a8548").Darkened(R(0, 0.3f)), 3, false, 1, 0, false);
                }
        }
    }
}
