using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Draws a map whose boxes say what they are. Solid things keep to their box, because that is what stops a round or a person;
/// anything beyond it is thin, overhead or out of reach.
/// </summary>
public sealed class District
{
    const float Up = 3.6f, Bed = -2.6f, LipNorth = -62.8f, Lip = -56;
    readonly Node3D _root;
    readonly Style _style;
    readonly MapStats _map;
    readonly BoxWorld _world = new();
    readonly Shapes _s = new(32), _ground = new(32), _roof = new(32);
    readonly Stamps _stamps;
    readonly Random _r = new(11);
    readonly List<(Vector3 At, float Reach, float Power)> _lamps = [];
    readonly Vector3 _lo, _hi;

    static readonly string[] Shutters = ["4d7f86", "5f7f5c", "8a6a4a", "56718a", "6f8f8a", "9a6a4e", "b3a684"];
    static readonly string[] Cloths = ["a5523c", "c9a24e", "5d7f7a", "d8ccb0", "8a5a6a", "6b7f5a"];
    static readonly string[] Drums = ["5b7486", "8a4a34", "6c7a5c", "b08a3e", "7d7466"];

    float R(float a, float b) => a + (float)_r.NextDouble() * (b - a);
    bool Maybe(double chance) => _r.NextDouble() < chance;
    T Any<T>(params T[] of) => of[_r.Next(of.Length)];
    Color Paint(string[] of) => new(of[_r.Next(of.Length)]);
    static Basis Yaw(float a) => new(Vector3.Up, a);
    static Transform3D At(Vector3 at, float turn = 0) => new(Yaw(turn), at);

    District(Node3D root, MapStats map, Style style)
    {
        (_root, _map, _style, _stamps) = (root, map, style, new(style));
        var real = map.Boxes.Where(b => b.Look != "edge").ToArray();
        foreach (var b in real) _world.Add(b.Min, b.Max, b.Material);
        _lo = new(real.Min(b => b.Min.X), -3, real.Min(b => b.Min.Z));
        _hi = new(real.Max(b => b.Max.X), 20, real.Max(b => b.Max.Z));
    }

    public static void Build(Node3D root, MapStats map, Style style) => new District(root, map, style).Run();

    void Run()
    {
        ulong from = Time.GetTicksMsec();
        void Took(string what) { GD.Print($"DISTRICT {what} {Time.GetTicksMsec() - from} ms"); from = Time.GetTicksMsec(); }
        Survey();
        Streets();
        Took("ground");
        foreach (var b in _map.Boxes) Dress(b);
        foreach (var p in _map.Props) Dress(p);
        KhanArches();
        Took("boxes");
        Scatter();
        Beyond();
        Took("rest");
        _s.AddTo(_root, _style);
        _ground.AddTo(_root, _style, shadow: false);
        Took("meshes");
        _stamps.AddTo(_root);
        var above = new Node3D();
        above.AddToGroup(Course.Roof);
        _root.AddChild(above);
        _roof.AddTo(above, _style);
        Took("stamps");
        Hide();
        Lamps();
        SkyLight.Use(_map, _style);
        _root.AddChild(new Weather(_style, _map));
        Took("light");
    }

    // ---- What is where ----

    const float Step = 0.5f;
    int _nx, _nz;
    float[] _wall = [];     // metres to the nearest wall, for each square
    bool[] _inside = [];    // under a roof

    static readonly HashSet<string> Walls = ["house", "wall", "khan", "yard", "compound", "twall", "clocktower", "inner", "culvert", "container", "hesco"];

    static float Floor(float x, float z) => z < LipNorth ? Up : z < Lip ? (x is > 8 and < 20 or > -67.5f and < -62.5f or > 49.5f and < 54.5f ? 0 : Up) : z is < -9 and > -20 ? Bed : 0;

    void Survey()
    {
        _nx = (int)((_hi.X - _lo.X) / Step); _nz = (int)((_hi.Z - _lo.Z) / Step);
        _wall = new float[_nx * _nz]; _inside = new bool[_nx * _nz];
        Array.Fill(_wall, 99);
        foreach (var b in _map.Boxes)
        {
            bool wall = Walls.Contains(b.Look), cover = b.Look is "roof" or "slab" or "tinroof" or "canopy" or "bridge" or "oldbridge";
            if (!wall && !cover) continue;
            for (int i = Math.Max(0, (int)((b.Min.X - _lo.X) / Step)); i < Math.Min(_nx, Math.Ceiling((b.Max.X - _lo.X) / Step)); i++)
                for (int k = Math.Max(0, (int)((b.Min.Z - _lo.Z) / Step)); k < Math.Min(_nz, Math.Ceiling((b.Max.Z - _lo.Z) / Step)); k++)
                {
                    float y = Floor(_lo.X + (i + 0.5f) * Step, _lo.Z + (k + 0.5f) * Step);
                    if (wall && b.Min.Y < y + 0.5f && b.Max.Y > y + 1) _wall[k * _nx + i] = 0;
                    if (cover && b.Min.Y > y + 2 && b.Min.Y < y + 7) _inside[k * _nx + i] = true;
                }
        }
        void Near(int i, int k, int di, int dk, float cost)
        {
            int a = i + di, c = k + dk; if (a < 0 || c < 0 || a >= _nx || c >= _nz) return;
            _wall[k * _nx + i] = Mathf.Min(_wall[k * _nx + i], _wall[c * _nx + a] + cost * Step);
        }
        for (int k = 0; k < _nz; k++) for (int i = 0; i < _nx; i++) { Near(i, k, -1, 0, 1); Near(i, k, 0, -1, 1); Near(i, k, -1, -1, 1.41f); Near(i, k, 1, -1, 1.41f); }
        for (int k = _nz - 1; k >= 0; k--) for (int i = _nx - 1; i >= 0; i--) { Near(i, k, 1, 0, 1); Near(i, k, 0, 1, 1); Near(i, k, 1, 1, 1.41f); Near(i, k, -1, 1, 1.41f); }
    }

    int Square(float x, float z) => Math.Clamp((int)((z - _lo.Z) / Step), 0, _nz - 1) * _nx + Math.Clamp((int)((x - _lo.X) / Step), 0, _nx - 1);

    // ---- The ground ----

    static readonly (float X0, float Z0, float X1, float Z1)[] Roads =
        [(-23.6f, 52, -9.4f, 108), (-91, -9, 91, -1.5f), (-91, -27.5f, 91, -20), (6.5f, -63, 21.5f, -20), (41, -2, 50.5f, 108), (-9, 66, 50, 100), (52, 74, 86, 102), (-91, -74, 91, -62.8f), (-9, 64, 42, 76), (7, -2, 21, 8), (-90, -74, -82, -60)];
    static readonly (float X0, float Z0, float X1, float Z1)[] Setts = [(-26, 9.5f, 28, 53), (9, -98, 19, -73), (-50, 10, -46, 86)], Flags = [(-67, 8, -59, 88), (-34, -54, 4, -28), (-2, -101, 30, -96), (3, 28, 19, 42), (-8, 24, 4, 36), (22, -54, 26, -28), (70, -2, 90, 10)];

    void Streets()
    {
        static float In((float X0, float Z0, float X1, float Z1)[] of, float x, float z) => of.Max(r => Mathf.Clamp(0.5f + Mathf.Min(Mathf.Min(x - r.X0, r.X1 - x), Mathf.Min(z - r.Z0, r.Z1 - z)) * 0.55f, 0, 1));
        void Lay(float x0, float z0, float x1, float z1, float y)
        {
            for (float a = x0; a < x1 - 0.01f; a += 16) for (float c = z0; c < z1 - 0.01f; c += 16)
            {
                float w = Mathf.Min(16, x1 - a), d = Mathf.Min(16, z1 - c); int nx = Mathf.Max(1, Mathf.RoundToInt(w)), nz = Mathf.Max(1, Mathf.RoundToInt(d));
                float h0 = a, h1 = c;
                _ground.Grid(Surface.Terrain, nx, nz, (i, k) =>
                {
                    float x = h0 + w * i / nx, z = h1 + d * k / nz;
                    int q = Square(x, z);
                    float wall = _wall[q]; bool inside = _inside[q];
                    float road = In(Roads, x, z), sett = In(Setts, x, z), flag = In(Flags, x, z);
                    float path = Mathf.Clamp((2.3f - wall) * 1.2f, 0, 1);
                    if (road > 0.3f) { flag = Mathf.Max(flag, path * road); road *= 1 - path; }
                    road *= 1 - Mathf.Max(sett, flag); sett *= 1 - flag;
                    if (y == Bed) (road, sett, flag) = (0, 0, 0);
                    float drift = Mathf.Clamp(0.27f + 0.5f * Mathf.Exp(-wall / 0.9f) + 0.2f * Mathf.Sin(x * 0.21f) * Mathf.Sin(z * 0.17f + 1), 0, 0.85f);
                    bool room = inside && wall < 20 && y != Bed && !(x is > 52 and < 86 && z is > 74 and < 102) && !(x is > 4 and < 24 && z is > 76 and < 90) && !(x is > -60 and < -41 && z is > -52 and < -31);
                    if (room) drift = 0.1f + 0.3f * Mathf.Exp(-wall / 0.5f);
                    return (new(x, y, z), Vector3.Up, new Color(room ? 0 : road, room ? 0 : flag, room ? 0 : sett, drift), new(room ? 1 : 0, Mathf.Exp(-wall / 0.45f)));
                }, (_, _) => true);
            }
        }
        Lay(_lo.X, -9, _hi.X, _hi.Z, 0);
        Lay(_lo.X, -20, _hi.X, -9, Bed);
        Lay(_lo.X, Lip, _hi.X, -20, 0);
        float at = _lo.X;
        foreach (var (a, b) in new[] { (-67.5f, -62.5f), (8f, 20f), (49.5f, 54.5f) }) { Lay(at, LipNorth, a, Lip, Up); at = b; }
        Lay(at, LipNorth, _hi.X, Lip, Up);
        Lay(_lo.X, _lo.Z, _hi.X, LipNorth, Up);
        // The land outside.
        void Far(float x0, float z0, float x1, float z1, float y) => _ground.Grid(Surface.Terrain, 12, 12, (i, k) => (new(Mathf.Lerp(x0, x1, i / 12f), y, Mathf.Lerp(z0, z1, k / 12f)), Vector3.Up, new Color(0, 0, 0, 0.4f), Vector2.Zero), (_, _) => true);
        Far(-420, Lip, _lo.X, 420, -0.03f); Far(_hi.X, Lip, 420, 420, -0.03f); Far(_lo.X, _hi.Z, _hi.X, 420, -0.03f);
        Far(-420, -420, _lo.X, Lip, Up - 0.03f); Far(_hi.X, -420, 420, Lip, Up - 0.03f); Far(_lo.X, -420, _hi.X, _lo.Z, Up - 0.03f);
        // The canal's walls and the wall that holds up the upper town.
        var stone = new Color("b9ab90");
        void Hold(Vector3 a, Vector3 along, float high, Vector3 way)
        {
            float length = along.Length(); var d = along / length; int n = Mathf.Max(1, (int)(length / 7.5f));
            for (int i = 0; i < n; i++)
            {
                _s.Face(Surface.Khan, a + along * i / n, along / n, Vector3.Up * high, way, stone, new(R(0.3f, 0.8f), R(0.3f, 0.8f), R(0, 0.4f), R(0, 0.4f)));
                if (i == 0 || length < 9) continue;
                // Piers that lean into the wall. They are thin enough to walk past.
                var p = a + along * i / n;
                _s.Box(Surface.Khan, p + Vector3.Up * (high - 0.3f) / 2 + way * 0.04f, new Vector3(0.9f, high - 0.3f, 0.9f) * (d.Abs() + Vector3.Up) + way.Abs() * 0.14f, stone.Darkened(0.06f), 0.02f, 0.5f);
                if (high > 3) Hole(p + along / n / 2 + Vector3.Up * 0.9f, d, way);
            }
        }
        void Hole(Vector3 p, Vector3 d, Vector3 way)
        {
            // A drain, and what has run out of it.
            _s.Tube(Surface.Cement, [p - way * 0.1f, p + way * 0.1f], [0.12f], new("a89c86"), 12);
            _s.Rod(Surface.Ware, p + way * 0.098f, p + way * 0.103f, 0.09f, new("0d0c0a"), 12);
        }
        Hold(new(_lo.X, Bed, -9), new(_hi.X - _lo.X, 0, 0), -Bed, Vector3.Forward); Hold(new(_lo.X, Bed, -20), new(_hi.X - _lo.X, 0, 0), -Bed, Vector3.Back);
        at = _lo.X;
        foreach (var (a, b) in new[] { (-67.5f, -62.5f), (8f, 20f), (49.5f, 54.5f), (_hi.X, _hi.X) })
        {
            Hold(new(at, 0, Lip), new(a - at, 0, 0), Up, Vector3.Back);
            if (a < _hi.X) { Hold(new(a, 0, LipNorth), new(0, 0, Lip - LipNorth), Up, Vector3.Right); Hold(new(b, 0, LipNorth), new(0, 0, Lip - LipNorth), Up, Vector3.Left); }
            at = b;
        }
    }

    // ---- Boxes ----

    static string Size(Vector3 v) => $"{v.X:0.00},{v.Y:0.00},{v.Z:0.00}";

    /// <summary>A model that fills a box. Boxes of the same size share up to a few versions of it.</summary>
    void Fill(string kind, Vector3 min, Vector3 max, Action<Shapes, Vector3, int> make, Color? paint = null, int versions = 1, float near = 0, bool shadow = true)
    {
        var size = max - min; int v = _r.Next(versions);
        _stamps.Add($"{kind}/{Size(size)}/{v}", s => make(s, size, v), At(new((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2)), paint, near, shadow);
    }

    /// <summary>A vehicle: its nose points along the longer side, either way.</summary>
    void Park(string kind, Vector3 min, Vector3 max, Action<Shapes, Vector3, int> make, Color paint, int versions)
    {
        var size = max - min; bool along = size.X > size.Z; int v = _r.Next(versions);
        var body = along ? new Vector3(size.Z, size.Y, size.X) : size;
        _stamps.Add($"{kind}/{Size(body)}/{v}", s => make(s, body, v), At(new((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2), (along ? Mathf.Pi / 2 : 0) + (Maybe(0.5) ? Mathf.Pi : 0)), paint);
    }

    static float Worn(string color) => 0.1f + 0.5f * (Math.Abs(color.Sum(c => c * 37)) % 100) / 100f;

    void Dress(MapBox b)
    {
        Vector3 min = b.Min.G(), max = b.Max.G(), size = max - min, mid = (min + max) / 2;
        var tint = b.Color == "" ? new Color("cbb994") : new Color(b.Color);
        switch (b.Look)
        {
            case "ground" or "canalbed" or "terrace" or "edge" or "rubble": break;
            case "house": House(min, max, tint); break;
            case "wall": _s.Block(b.Material.EndsWith("concrete") ? Surface.Cement : Surface.Render, min, max, tint, 0.0005f, Worn(b.Color)); break;
            case "inner": _s.Block(Surface.Render, min, max, new Color(Any("cfc6ae", "b9c0ae", "c9b596")).Lerp(tint, 0.5f), 0.0005f, 0.12f); break;
            case "khan": _s.Block(Surface.Khan, min, max, tint.Lerp(new("b8ad9c"), 0.45f), 0.0005f, 0.3f); break;
            case "khanpillar":
                tint = tint.Lerp(new("b8ad9c"), 0.45f); _s.Block(Surface.Khan, min, max, tint, 0.03f, 0.35f);
                foreach (float y in new[] { min.Y, max.Y - 1.25f }) _s.Box(Surface.Khan, new(mid.X, y + 0.09f, mid.Z), new(size.X + 0.09f, 0.18f, size.Z + 0.09f), tint.Lightened(0.12f), 0.02f, 0.1f);
                break;
            case "khanrail": Coped(Surface.Khan, min, max, tint, 0.05f); break;
            case "slab": _s.Block(Surface.Cement, min, max, new("bdb29c"), 0.0005f, 0); break;
            case "roof": (min.Y > Dressing.RoofFrom ? _roof : _s).Block(Surface.Cement, min, max, new("c2b598"), 0.0005f, 0); break;
            case "tinroof" or "canopy": Tin(min, max, b.Look == "canopy"); break;
            case "parapet": Coped(Surface.Render, min, max, tint, 0.04f, Worn(b.Color), true); break;
            case "yard": Coped(Surface.Render, min, max, tint, 0.05f, 0.45f); break;
            case "compound": Coped(Surface.Render, min, max, tint, 0.07f, 0.3f); break;
            case "stairs" or "streetstairs": _s.Block(b.Look == "stairs" ? Surface.Cement : Surface.Khan, min, max, new("bfb297"), 0.018f, 0.2f); break;
            case "canalrail": Rail(min, max); break;
            case "bridge" or "oldbridge" or "footbridge" or "culvert" or "pier": _s.Block(b.Look == "oldbridge" ? Surface.Khan : Surface.Cement, min, max, new("b9ab90"), 0.02f, 0.4f); if (b.Look == "culvert") Mouth(min, max); break;
            case "bridgerail" or "oldbridgerail": Rail(min, max); break;
            case "footbridgerail": Bars(min, max); break;
            case "column" or "porchpillar": if (b.Material.EndsWith("concrete")) Pillar(min, max, tint); else Steel(min, max); break;
            case "pump": Fill("pump", min, max, (s, z, _) => Props.Pump(s, z)); break;
            case "kerb" or "plinth": _s.Block(Surface.Cement, min, max, new("b9ae98"), 0.03f, 0.2f); break;
            case "clocktower": ClockTower(min, max, tint); break;
            case "fountain": Basin(min, max); break;
            case "well": Fill("well", min, max, (s, z, _) => Props.Well(s, z)); break;
            case "planter": Planter(min, max); break;
            case "trunk" or "pole": break;
            case "balustrade": Balusters(min, max, tint); break;
            case "tank": Fill("tank", min, max, (s, _, v) => Props.Tank(s, v), new("c9c2ae"), 3); break;
            case "cooler": Fill("vent", min, max, (s, _, _) => Props.Vent(s)); break;
            case "car": Park("car", min, max, (s, z, v) => Vehicles.Car(s, z, false, v), tint.Lerp(new("a89a80"), 0.15f), 3); break;
            case "burnt": Park("burnt", min, max, (s, z, v) => Vehicles.Car(s, z, true, v), new("7d5a45"), 2); break;
            case "van": Park("van", min, max, (s, z, _) => Vehicles.Van(s, z), tint.Lerp(new("a89a80"), 0.12f), 1); break;
            case "bus": Park("bus", min, max, (s, z, _) => Vehicles.Bus(s, z, false), tint.Lerp(new("a89a80"), 0.1f), 1); break;
            case "burntbus": Park("burntbus", min, max, (s, z, _) => Vehicles.Bus(s, z, true), new("7a5845"), 1); break;
            case "container": Park("container", min, max, (s, z, _) => Vehicles.Container(s, z), tint.Lerp(new("9a8a72"), 0.15f), 1); break;
            case "skip": Fill("skip", min, max, (s, z, _) => Props.Skip(s, z)); break;
            case "barrier" or "twall":
                var body = size.X > size.Z ? size : new Vector3(size.Z, size.Y, size.X);
                _stamps.Add($"{b.Look}/{Size(body)}", s => { if (b.Look == "twall") Props.TWall(s, body); else Props.Barrier(s, body); }, At(mid with { Y = min.Y }, (size.X > size.Z ? 0 : Mathf.Pi / 2) + R(-0.02f, 0.02f)));
                break;
            case "hesco": Fill("hesco", min, max, Props.Hesco, null, 3); break;
            case "sandbags": Fill("bags", min, max, Props.Bags, null, 2); break;
            case "crate": Fill("crate", min, max, Props.Crate, null, 2); break;
            case "pallet": Fill("crate", min, max, Props.Crate, null, 2); break;
            case "drums": Fill("drums", min, max, Props.Drums, Paint(Drums), 2); break;
            case "rubbletop":
                var wide = new Vector3(size.X / 0.6f, 0, size.Z / 0.6f);
                Fill("rubble", (mid - wide / 2) with { Y = min.Y - 0.32f }, (mid + wide / 2) with { Y = max.Y }, Props.Rubble, null, 2);
                break;
            case "stall": Fill("stall", min, max, Props.Stall, tint, 3); break;
            case "counter": Fill("counter", min, max, (s, z, _) => Props.Counter(s, z, b.Material.EndsWith("steel"))); break;
            case "shelf": Fill("shelf", min, max, (s, z, v) => Props.Cupboard(s, z, true, v), null, 3, 60); break;
            case "cupboard": Fill("cupboard", min, max, (s, z, v) => Props.Cupboard(s, z, false, v), null, 3, 60); break;
            case "table" or "desk": Fill(b.Look, min, max, (s, z, _) => Props.Table(s, z, b.Look == "desk"), null, 1, 60); break;
            case "bed": Fill("bed", min, max, Props.Bed, Paint(["8a4a38", "4f6a78", "8f8a5a", "b59a6a"]), 2, 60); break;
            case "sofa": Fill("sofa", min, max, (s, z, _) => Props.Sofa(s, z), Paint(["7a4636", "5a6a58", "9a7f52", "59606e"]), 1, 60); break;
            default: _s.Block(Surface.Cement, min, max, tint, 0.02f, 0.3f); break;
        }
    }

    /// <summary>A low or garden wall with a cap along its top.</summary>
    void Coped(Surface s, Vector3 min, Vector3 max, Color tint, float over, float wear = 0.3f, bool roof = false)
    {
        var into = roof && min.Y > Dressing.RoofFrom ? _roof : _s;
        into.Block(s, min, max with { Y = max.Y - 0.08f }, tint, 0.0005f, wear);
        bool wide = max.X - min.X > max.Z - min.Z;
        var o = wide ? new Vector3(0, 0, over) : new(over, 0, 0);
        into.Block(Surface.Cement, (min - o) with { Y = max.Y - 0.09f }, max + o, new Color("c9bda4"), 0.02f, 0.1f);
    }

    void Rail(Vector3 min, Vector3 max)
    {
        bool wide = max.X - min.X > max.Z - min.Z; float length = wide ? max.X - min.X : max.Z - min.Z;
        var stone = new Color("c2b498");
        Coped(Surface.Khan, min, max, stone, 0.05f, 0.35f);
        int n = Mathf.Max(1, Mathf.RoundToInt(length / 5));
        for (int i = 0; i <= n; i++)
        {
            var p = wide ? new Vector3(Mathf.Lerp(min.X + 0.2f, max.X - 0.2f, i / (float)n), 0, (min.Z + max.Z) / 2) : new((min.X + max.X) / 2, 0, Mathf.Lerp(min.Z + 0.2f, max.Z - 0.2f, i / (float)n));
            _s.Block(Surface.Khan, p with { X = p.X - 0.21f, Y = min.Y, Z = p.Z - 0.21f }, p with { X = p.X + 0.21f, Y = max.Y + 0.1f, Z = p.Z + 0.21f }, stone.Lightened(0.06f), 0.025f, 0.3f);
        }
    }

    void Bars(Vector3 min, Vector3 max)
    {
        float x = (min.X + max.X) / 2; var iron = new Color("4f5a58");
        foreach (float y in new[] { 0.12f, max.Y / 2, max.Y }) _s.Box(Surface.Ware, new(x, y, (min.Z + max.Z) / 2), new(0.05f, 0.05f, max.Z - min.Z), iron, 0.01f);
        for (float z = min.Z; z <= max.Z; z += 1.1f) _s.Box(Surface.Ware, new(x, max.Y / 2, z), new(0.06f, max.Y, 0.06f), iron, 0.01f);
        for (float z = min.Z; z <= max.Z; z += 0.14f) _s.Rod(Surface.Ware, new(x, 0.1f, z), new(x, max.Y, z), 0.008f, iron, 4);
    }

    void Mouth(Vector3 min, Vector3 max)
    {
        // The canal goes on underground.
        float x = min.X < 0 ? max.X + 0.02f : min.X - 0.02f; var way = min.X < 0 ? Vector3.Right : Vector3.Left;
        _s.Face(Surface.Ware, new(x, Bed, -18), new(0, 0, 7), new(0, 2, 0), way, new("090807"), Vector4.Zero);
        for (float z = -17.8f; z < -11; z += 0.3f) _s.Rod(Surface.Ware, new(x + way.X * 0.05f, Bed, z), new(x + way.X * 0.05f, Bed + 2, z), 0.02f, new("5a4636"), 5);
        _s.Block(Surface.Khan, new(Mathf.Min(x, x + way.X * 0.15f), Bed + 2, -18.3f), new(Mathf.Max(x, x + way.X * 0.15f), Bed + 2.35f, -10.7f), new("c2b498"), 0.02f, 0.3f);
    }

    void Pillar(Vector3 min, Vector3 max, Color tint)
    {
        var mid = (min + max) / 2; float r = (max.X - min.X) / 2;
        _s.Tube(Surface.Render, [new(mid.X, min.Y + 0.25f, mid.Z), new(mid.X, max.Y - 0.3f, mid.Z)], [r * 0.95f, r * 0.82f], tint.Lightened(0.06f), 20, false, 1, 0.3f);
        foreach (float y in new[] { min.Y + 0.12f, max.Y - 0.13f }) _s.Box(Surface.Cement, new(mid.X, y, mid.Z), new(r * 2.15f, 0.25f, r * 2.15f), tint.Lightened(0.1f), 0.04f);
    }

    void Steel(Vector3 min, Vector3 max)
    {
        // An I-beam, painted to shoulder height.
        var mid = (min + max) / 2; var size = max - min;
        foreach (int side in new[] { -1, 1 }) _s.Box(Surface.Panel, new(mid.X, mid.Y, mid.Z + side * (size.Z / 2 - 0.02f)), new(size.X, size.Y, 0.04f), new("8a7d68"), 0.004f, 0.6f);
        _s.Box(Surface.Panel, mid, new(0.05f, size.Y, size.Z - 0.06f), new("8a7d68"), 0.004f, 0.6f);
        _s.Box(Surface.Cement, new(mid.X, min.Y + 0.12f, mid.Z), new(size.X + 0.14f, 0.24f, size.Z + 0.14f), new("b9ae98"), 0.03f);
    }

    void Tin(Vector3 min, Vector3 max, bool canopy)
    {
        float y = min.Y + 0.1f;
        _roof.Block(canopy ? Surface.Panel : Surface.Tin, new(min.X, y, min.Z), max, canopy ? new Color("c9bfa8") : Colors.White, 0.01f, 0.5f, true);
        var iron = new Color("6d6254");
        for (float x = min.X + 0.15f; x < max.X; x += 2.3f) _roof.Block(Surface.Panel, new(x, min.Y - 0.12f, min.Z), new(x + 0.09f, y, max.Z), iron, 0.006f, 0.7f);
        if (!canopy) return;
        foreach (float z in new[] { min.Z - 0.04f, max.Z - 0.02f }) _roof.Block(Surface.Panel, new(min.X - 0.04f, min.Y, z), new(max.X + 0.04f, max.Y + 0.12f, z + 0.06f), new("b5533f"), 0.01f, 0.5f);
        foreach (float x in new[] { min.X - 0.04f, max.X - 0.02f }) _roof.Block(Surface.Panel, new(x, min.Y, min.Z), new(x + 0.06f, max.Y + 0.12f, max.Z), new("b5533f"), 0.01f, 0.5f);
        foreach (var (z, way) in new[] { (min.Z - 0.05f, -1), (max.Z + 0.05f, 1) })
            _roof.Card(Surface.Sign, new((min.X + max.X) / 2 - way * 2, min.Y + 0.02f, z), new(way * 4, 0, 0), new(0, 0.62f, 0), new(0, 0, way), new(0, 1 / 8f + 0.002f, 1, 0.121f), Colors.White);
        foreach (float x in new[] { 0.3f, 0.7f }) foreach (float z in new[] { 0.3f, 0.7f })
        {
            var p = new Vector3(Mathf.Lerp(min.X, max.X, x), min.Y - 0.05f, Mathf.Lerp(min.Z, max.Z, z));
            _roof.Box(Surface.Glow, p, new(1.2f, 0.04f, 0.16f), new("ffe2b0"), 0.005f);
            _lamps.Add((p - Vector3.Up * 0.6f, 11, 2.6f));
        }
    }

    void Planter(Vector3 min, Vector3 max)
    {
        var t = 0.13f; var c = new Color("bfb196");
        foreach (var (a, b) in new[] { (min, max with { Z = min.Z + t }), (min with { Z = max.Z - t }, max), (min, max with { X = min.X + t }), (min with { X = max.X - t }, max) }) _s.Block(Surface.Cement, a, b, c, 0.03f, 0.3f);
        _s.Block(Surface.Heap, new(min.X + t, min.Y, min.Z + t), new(max.X - t, max.Y - 0.08f, max.Z - t), new("8d7656"), 0.01f);
    }

    void Basin(Vector3 min, Vector3 max)
    {
        var c = new Color("c9bb9f"); Vector3 mid = (min + max) / 2; float w = 0.5f, h = max.Y - min.Y;
        foreach (var (a, b) in new[] { (min, max with { Z = min.Z + w }), (min with { Z = max.Z - w }, max), (min + new Vector3(0, 0, w), new Vector3(min.X + w, max.Y, max.Z - w)), (new Vector3(max.X - w, min.Y, min.Z + w), max - new Vector3(0, 0, w)) })
        {
            _s.Block(Surface.Khan, a, b with { Y = max.Y - 0.1f }, c, 0.02f, 0.3f);
            _s.Block(Surface.Cement, (a - new Vector3(0.05f, 0, 0.05f)) with { Y = max.Y - 0.12f }, b + new Vector3(0.05f, 0, 0.05f), c.Lightened(0.15f), 0.03f, 0.2f);
        }
        // Dry but for sand and leaves.
        _s.Sheet(Surface.Heap, new(min.X + w, max.Y - 0.3f, min.Z + w), new(max.X - min.X - 2 * w, 0, 0), new(0, 0, max.Z - min.Z - 2 * w), 10, 10, (u, v) => 0.12f * Mathf.Max(0, u + v - 1) + 0.03f * Mathf.Sin(u * 12) * Mathf.Sin(v * 9), (_, _) => new("c2a97e"));
        _s.Tube(Surface.Khan, [new(mid.X, min.Y, mid.Z), new(mid.X, max.Y, mid.Z), new(mid.X, max.Y + 0.15f, mid.Z), new(mid.X, max.Y + 1, mid.Z), new(mid.X, max.Y + 1.12f, mid.Z)], [0.45f, 0.45f, 0.24f, 0.2f, 0.32f], c, 16, false, 1, 0.3f);
        _s.Tube(Surface.Cement, [new(mid.X, max.Y + 1.1f, mid.Z), new(mid.X, max.Y + 1.2f, mid.Z), new(mid.X, max.Y + 1.38f, mid.Z), new(mid.X, max.Y + 1.38f, mid.Z), new(mid.X, max.Y + 1.26f, mid.Z), new(mid.X, max.Y + 1.22f, mid.Z)], [0.25f, 0.72f, 1, 0.92f, 0.66f, 0.05f], c.Lightened(0.12f), 24, false, 1, 0.2f);
        _s.Tube(Surface.Khan, [new(mid.X, max.Y + 1.2f, mid.Z), new(mid.X, max.Y + 1.7f, mid.Z), new(mid.X, max.Y + 1.8f, mid.Z)], [0.14f, 0.1f, 0.16f], c, 12);
        _ = h;
    }

    void Balusters(Vector3 min, Vector3 max, Color tint)
    {
        bool wide = max.X - min.X > max.Z - min.Z; float length = wide ? max.X - min.X : max.Z - min.Z; var mid = (min + max) / 2;
        _s.Block(Surface.Cement, min, max with { Y = min.Y + 0.14f }, tint, 0.02f); _s.Block(Surface.Cement, min with { Y = max.Y - 0.12f }, max, tint, 0.03f);
        int n = (int)(length / 0.26f);
        for (int i = 0; i < n; i++)
        {
            float u = (i + 0.5f) * length / n; var p = wide ? new Vector3(min.X + u, 0, mid.Z) : new(mid.X, 0, min.Z + u);
            if (i % 11 == 0) { _s.Box(Surface.Cement, p with { Y = mid.Y }, new(0.3f, max.Y - min.Y + 0.12f, 0.3f), tint, 0.03f); continue; }
            float h = max.Y - min.Y - 0.24f;
            _s.Tube(Surface.Cement, [.. new[] { 0, 0.1f, 0.35f, 0.7f, 0.85f, 1 }.Select(t => p with { Y = min.Y + 0.13f + t * h })], [0.07f, 0.06f, 0.1f, 0.045f, 0.06f, 0.07f], tint, 9, false, 1, 0, false);
        }
    }

    void ClockTower(Vector3 min, Vector3 max, Color tint)
    {
        var mid = (min + max) / 2; float w = (max.X - min.X) / 2;
        foreach (var (b, _) in Sides(min, max)) Wall(new(b, mid with { Y = min.Y } + b.Z * w - b.X * w), w * 2, max.Y - min.Y, [new(w - 0.4f, 6.2f, 0.8f, 1.9f), new(w - 0.4f, 10, 0.8f, 1.9f)], Surface.Khan, tint, 0.35f);
        void Ring(float y, float h, float o) => _s.Box(Surface.Cement, mid with { Y = y + h / 2 }, new(w * 2 + o * 2, h, w * 2 + o * 2), tint.Lightened(0.2f), 0.04f, 0.15f);
        Ring(min.Y, 0.7f, 0.12f); Ring(5, 0.3f, 0.12f); Ring(13, 0.35f, 0.18f); Ring(max.Y - 0.5f, 0.5f, 0.3f);
        foreach (var (b, _) in Sides(min, max))
        {
            // A clock that stopped at twenty to four.
            var face = new Transform3D(b, mid with { Y = 15.2f } + b.Z * (w + 0.02f));
            _s.Place = face;
            _s.Tube(Surface.Cement, [new(0, 0, 0), new(0, 0, 0.12f)], [1.25f], tint.Lightened(0.2f), 36);
            _s.Rod(Surface.Panel, new(0, 0, 0.1f), new(0, 0, 0.135f), 1.08f, new("e2d9c2"), 36);
            for (int i = 0; i < 12; i++) { float a = i * Mathf.Tau / 12; _s.Box(Surface.Ware, new(Mathf.Sin(a) * 0.9f, Mathf.Cos(a) * 0.9f, 0.14f), new(i % 3 == 0 ? 0.09f : 0.05f, 0.2f, 0.01f), new("2a2622"), 0.002f, 0, false, 0, new Basis(Vector3.Back, -a)); }
            foreach (var (a, l, t) in new[] { (Mathf.Tau * 3.67f / 12, 0.55f, 0.09f), (Mathf.Tau * 40 / 60, 0.85f, 0.06f) }) _s.Box(Surface.Ware, new(Mathf.Sin(a) * l / 2, Mathf.Cos(a) * l / 2, 0.16f), new(t, l, 0.012f), new("2a2622"), 0.002f, 0, false, 0, new Basis(Vector3.Back, -a));
            _s.Place = Transform3D.Identity;
        }
        // An open lantern and a small dome.
        foreach (float x in new[] { -1f, 1 }) foreach (float z in new[] { -1f, 1 }) _s.Block(Surface.Khan, new(mid.X + x * (w - 0.25f) - 0.22f, max.Y, mid.Z + z * (w - 0.25f) - 0.22f), new(mid.X + x * (w - 0.25f) + 0.22f, max.Y + 2.2f, mid.Z + z * (w - 0.25f) + 0.22f), tint, 0.03f, 0.3f);
        foreach (var (b, _) in Sides(min, max)) { _s.Place = new(b, mid with { Y = max.Y + 2.2f } + b.Z * (w - 0.25f)); Props.Arch(_s, Surface.Khan, w * 2 - 0.9f, 0.9f, 0.4f, 0, tint); _s.Place = Transform3D.Identity; }
        _s.Box(Surface.Cement, mid with { Y = max.Y + 2.35f }, new(w * 2 + 0.5f, 0.3f, w * 2 + 0.5f), tint.Lightened(0.2f), 0.05f, 0.1f);
        _s.Blob(Surface.Khan, mid with { Y = max.Y + 2.5f }, new(w * 0.85f, 1.7f, w * 0.85f), tint.Darkened(0.05f), 0, 24, 10, null, 1, 1, 0.2f, 0.5f, 1);
        _s.Rod(Surface.Ware, mid with { Y = max.Y + 4.1f }, mid with { Y = max.Y + 5.2f }, 0.04f, new("8a7448"), 6);
    }

    // ---- Closed houses ----

    static IEnumerable<(Basis Turn, float Wide)> Sides(Vector3 min, Vector3 max)
    {
        // Each has its right along x, up along y and points out along z.
        yield return (Yaw(0), max.X - min.X); yield return (Yaw(Mathf.Pi / 2), max.Z - min.Z); yield return (Yaw(Mathf.Pi), max.X - min.X); yield return (Yaw(-Mathf.Pi / 2), max.Z - min.Z);
    }

    /// <summary>A flat wall with holes that go back 0.2 m. Place has its origin at the lower left corner.</summary>
    void Wall(Transform3D place, float wide, float high, List<Rect2> holes, Surface s, Color tint, float wear)
    {
        float[] us = [.. holes.SelectMany(h => new[] { h.Position.X, h.End.X }).Append(0).Append(wide).Distinct().Order()], vs = [.. holes.SelectMany(h => new[] { h.Position.Y, h.End.Y }).Append(0).Append(high).Distinct().Order()];
        _s.Place = place;
        float W(float u, float v) => Mathf.Clamp(wear + (u < 0.01f || u > wide - 0.01f ? 0.12f : 0) + 0.14f * Mathf.Sin(u * 1.3f + v * 2.1f + place.Origin.X), 0, 1);
        for (int i = 0; i + 1 < us.Length; i++) for (int k = 0; k + 1 < vs.Length; k++)
        {
            float u0 = us[i], u1 = us[i + 1], v0 = vs[k], v1 = vs[k + 1];
            if (u1 - u0 < 0.001f || v1 - v0 < 0.001f || holes.Any(h => h.HasPoint(new((u0 + u1) / 2, (v0 + v1) / 2)))) continue;
            _s.Face(s, new(u0, v0, 0), new(u1 - u0, 0, 0), new(0, v1 - v0, 0), Vector3.Back, tint, new(W(u0, v0), W(u1, v0), W(u1, v1), W(u0, v1)));
        }
        foreach (var h in holes)
        {
            Vector3 a = new(h.Position.X, h.Position.Y, 0), b = new(h.End.X, h.End.Y, 0), deep = new(0, 0, -0.2f); var w = Vector4.One * wear * 0.7f;
            _s.Face(s, a, deep, new(0, h.Size.Y, 0), Vector3.Right, tint, w); _s.Face(s, new(b.X, a.Y, 0), deep, new(0, h.Size.Y, 0), Vector3.Left, tint, w);
            _s.Face(s, a, new(h.Size.X, 0, 0), deep, Vector3.Up, tint, w); _s.Face(s, new(a.X, b.Y, 0), new(h.Size.X, 0, 0), deep, Vector3.Down, tint, w);
            _s.Face(s, a + deep, new(h.Size.X, 0, 0), new(0, h.Size.Y, 0), Vector3.Back, tint.Darkened(0.3f), Vector4.One);
        }
        _s.Place = Transform3D.Identity;
    }

    bool Open(Vector3 p) => p.X > _lo.X + 0.2f && p.X < _hi.X - 0.2f && p.Z > _lo.Z + 0.2f && p.Z < _hi.Z - 0.2f && _world.Fits(new(p.X, p.Y, p.Z), 0.15f, 0.3f);

    void House(Vector3 min, Vector3 max, Color tint)
    {
        float high = max.Y - min.Y, wear = R(0.02f, 0.62f), first = 3.5f, storey = 3.15f;
        int floors = Mathf.Max(1, 1 + (int)((high - first + 0.2f) / storey));
        var paint = Paint(Shutters); int style = _r.Next(4); var mid = (min + max) / 2;
        bool banded = Maybe(0.6), stone = Maybe(0.1);
        var trim = tint.Lightened(0.22f).Lerp(new("cfc4ad"), 0.5f);
        var surface = stone ? Surface.Khan : Surface.Render;
        foreach (var (turn, wide) in Sides(min, max))
        {
            float deep = Mathf.Abs(turn.Z.X) > 0.5f ? (max.X - min.X) / 2 : (max.Z - min.Z) / 2;
            var corner = (mid + turn.Z * deep - turn.X * wide / 2) with { Y = min.Y };
            var place = new Transform3D(turn, corner);
            Vector3 P(float u, float v, float o) => place * new Vector3(u, v, o);
            var holes = new List<Rect2>();
            int n = Mathf.Max(1, Mathf.RoundToInt((wide - 0.6f) / 2.75f)), shops = 0;
            bool shopping = Maybe(0.65), any = false; int door = _r.Next(n);
            for (int i = 0; i < n; i++)
            {
                float u = wide * (i + 0.5f) / n;
                if (Open(P(u, 0.6f, 0.5f)) && Open(P(u - 0.8f, 0.6f, 0.6f)) && Open(P(u + 0.8f, 0.6f, 0.6f)))
                {
                    any = true;
                    if (i == door)
                    {
                        holes.Add(new(u - 0.55f, 0, 1.1f, 2.3f));
                        int pick = _r.Next(9); _stamps.Add($"door{pick}", s => Props.Door(s, pick), new(turn, P(u, 0, 0)));
                        if (Maybe(0.5)) { _stamps.Add("lamp", Props.Lamp, new(turn, P(u, 2.75f, 0)), null, 70); _lamps.Add((P(u, 2.6f, 0.7f), 8, 1.8f)); }
                    }
                    else if (shopping && wide / n > 2.9f - 0.3f && Maybe(0.62) && wide / n >= 2.72f)
                    {
                        float w = Mathf.Min(2.7f, wide / n - 0.25f); shops++;
                        holes.Add(new(u - w / 2, 0, w, 2.6f));
                        int pick = _r.Next(4); _stamps.Add($"shop{pick}", s => Props.Shop(s, pick), new(turn * Basis.FromScale(new(w / 2.7f, 1, 1)), P(u, 0, 0)));
                        if (Maybe(0.55)) { int sign = 2 + _r.Next(6); _stamps.Add($"board{sign}", s => Props.Board(s, sign), new(turn * Basis.FromScale(new(w / 2.9f, 1, 1)), P(u, 2.82f, 0.02f)), null, 140); }
                        if (Maybe(0.4)) _stamps.Add("awning2.8", s => Props.Awning(s, 2.8f, 1.4f), new(turn * Basis.FromScale(new(w / 2.7f, 1, 1)), P(u, 2.95f, 0.06f)), Paint(Cloths), 160);
                    }
                    else if (Maybe(0.6)) Window(holes, u, 1.15f, true);
                }
                for (int f = 1; f < floors; f++)
                {
                    float v = first + (f - 1) * storey + 0.85f;
                    if (v + Props.WinHigh > high - 0.35f || !Open(P(u, v + 0.5f, 0.6f))) continue;
                    any = true;
                    if (Maybe(0.13)) continue;
                    if (Maybe(style == 0 ? 0.4 : 0.12) && wide / n > 2.4f && Open(P(u, v, 1)))
                    {
                        float foot = v - 0.8f;
                        holes.Add(new(u - 0.55f, foot, 1.1f, 2.3f)); int pick = Any(2, 0, 3, 4);
                        _stamps.Add($"door{pick}", s => Props.Door(s, pick), new(turn, P(u, foot, 0)));
                        _stamps.Add("balcony", s => Props.Balcony(s), new(turn, P(u, foot, 0)), null, 120);
                        if (Maybe(0.35)) Washing(P(u - 1, foot + 1.02f, 0.93f), P(u + 1, foot + 1.02f, 0.93f), 0.02f, 3);
                    }
                    else Window(holes, u, v, false);
                }
            }
            if (!any) { _s.Place = place; _s.Face(surface, Vector3.Zero, new(wide, 0, 0), new(0, high, 0), Vector3.Back, tint, Vector4.One * wear); _s.Place = Transform3D.Identity; continue; }
            Wall(place, wide, high, holes, surface, tint, wear);
            // Ledges between storeys, and pipes and cables down the wall.
            _s.Place = place;
            if (banded) for (int f = 1; f < floors; f++) _s.Block(Surface.Cement, new(-0.06f, first + (f - 1) * storey - 0.02f, 0), new(wide + 0.06f, first + (f - 1) * storey + 0.14f, 0.07f), trim, 0.015f, 0.2f);
            _s.Block(Surface.Cement, new(-0.12f, high - 0.28f, 0), new(wide + 0.12f, high - 0.08f, 0.13f), trim, 0.03f, 0.2f);
            if (Maybe(0.55))
            {
                float u = Maybe(0.5) ? 0.22f : wide - 0.22f;
                _s.Tube(Surface.Ware, [new(u, high, -0.1f), new(u, high - 0.1f, 0.1f), new(u, 0.3f, 0.1f), new(u + 0.05f, 0.12f, 0.25f)], [0.05f], new(Any("8a7f6c", "6d5a48", "a79b85")), 8);
                for (float y = 1; y < high - 1; y += 2.1f) _s.Box(Surface.Ware, new(u, y, 0.06f), new(0.16f, 0.04f, 0.12f), new("5a5046"), 0.005f);
            }
            if (Maybe(0.6) && wide > 6)
            {
                float y = first - 0.35f, sag = R(0.05f, 0.25f);
                _s.Tube(Surface.Ware, [.. Enumerable.Range(0, 13).Select(i => new Vector3(wide * i / 12, y - Mathf.Abs(Mathf.Sin(i * 0.79f)) * sag, 0.05f))], [0.012f], new("2a2622"), 4);
                if (Maybe(0.6)) { float u = R(0.5f, wide - 0.5f); _s.Block(Surface.Panel, new(u, 1.5f, 0), new(u + 0.35f, 2, 0.16f), new("8b9084"), 0.01f, 0.5f); _s.Tube(Surface.Ware, [new(u + 0.17f, 2, 0.06f), new(u + 0.2f, y, 0.05f)], [0.013f], new("2a2622"), 4); }
            }
            _s.Place = Transform3D.Identity;

            void Window(List<Rect2> into, float u, float v, bool low)
            {
                float h = low ? 1.25f : Props.WinHigh;
                into.Add(new(u - Props.WinWide / 2, v, Props.WinWide, h));
                var of = Props.Windows; int pick;
                if (low) pick = Any(4, 4, 1, 3);
                else { int roll = _r.Next(of.Sum(w => w.Often)); for (pick = 0; roll >= of[pick].Often; pick++) roll -= of[pick].Often; if (style == 1 && Maybe(0.5)) pick = 1; if (style == 2 && Maybe(0.35)) pick = 8; }
                var (name, make, _) = of[pick];
                if (name == "blocked" || name == "lattice" && !Open(P(u, v, 0.8f))) (name, make, _) = of[3];
                _stamps.Add("win/" + name, make, new(turn * Basis.FromScale(new(1, h / Props.WinHigh, 1)), P(u, v, 0)), name == "awning" ? Paint(Cloths) : paint, 0);
            }
        }
        // The roof: a low wall, or the posts of a storey nobody built.
        _s.Block(Surface.Cement, new(min.X, max.Y - 0.05f, min.Z), max, new("c2b598"), 0.001f);
        float rim = R(0.45f, 0.95f), t = 0.2f;
        foreach (var (a, b) in new[] { (min, max with { Z = min.Z + t }), (min with { Z = max.Z - t }, max), (min + new Vector3(0, 0, t), new Vector3(min.X + t, 0, max.Z - t)), (new Vector3(max.X - t, 0, min.Z + t), max - new Vector3(0, 0, t)) })
        { _s.Block(surface, a with { Y = max.Y }, b with { Y = max.Y + rim }, tint, 0.001f, wear); _s.Block(Surface.Cement, (a with { Y = max.Y + rim }) - new Vector3(0.04f, 0, 0.04f), b with { Y = max.Y + rim + 0.08f } + new Vector3(0.04f, 0, 0.04f), trim, 0.015f, 0.2f); }
        if (Maybe(0.3))
            foreach (float x in new[] { min.X + 0.4f, mid.X, max.X - 0.4f }) foreach (float z in new[] { min.Z + 0.4f, max.Z - 0.4f })
            {
                float h = R(1.2f, 2.4f); _s.Box(Surface.Cement, new(x, max.Y + h / 2, z), new(0.28f, h, 0.28f), new("b0a590"), 0.015f);
                for (int i = 0; i < 4; i++) { var p = new Vector3(x + (i % 2 - 0.5f) * 0.18f, max.Y + h, z + (i / 2 - 0.5f) * 0.18f); _s.Rod(Surface.Ware, p, p + new Vector3(R(-0.1f, 0.1f), R(0.5f, 0.9f), R(-0.1f, 0.1f)), 0.01f, new("6b4530"), 4); }
            }
        else if (Maybe(0.55) && Mathf.Min(max.X - min.X, max.Z - min.Z) > 5)
        {
            // The head of a stair, with a door onto the roof.
            var a = new Vector3(Maybe(0.5) ? min.X + 0.5f : max.X - 3.5f, max.Y, mid.Z - 1.3f);
            _s.Block(surface, a, a + new Vector3(3, 2.4f, 2.6f), tint.Darkened(0.04f), 0.001f, wear); _s.Block(Surface.Cement, a + new Vector3(-0.15f, 2.4f, -0.15f), a + new Vector3(3.15f, 2.55f, 2.75f), trim, 0.02f);
            _stamps.Add("door5", s => Props.Door(s, 5), At(a + new Vector3(1.5f, 0, 2.8f)));
        }
    }

    // ---- Props ----

    void Dress(MapProp p)
    {
        var at = new Vector3(p.At[0], p.At[1], p.At[2]); float turn = Mathf.DegToRad(p.Turn); var b = Yaw(turn);
        float w = p.To.Length > 1 ? p.To[0] : 0, h = p.To.Length > 1 ? p.To[1] : 0, t = p.To.Length > 2 ? p.To[2] : 0;
        var to = p.To.Length > 2 ? new Vector3(p.To[0], p.To[1], p.To[2]) : default;
        var tint = p.Color == "" ? Colors.White : new Color(p.Color);
        switch (p.Kind)
        {
            case "window":
                int look = Any(0, 0, 1, 2, 2, 3); var paint = new Color(Shutters[Math.Abs((int)(at.X * 0.07f) + (int)(at.Z * 0.06f) * 3) % Shutters.Length]);
                _stamps.Add($"opening{look}", s => Props.Opening(s, look), new(b * Basis.FromScale(new(w / Props.WinWide, h / Props.WinHigh, t / 0.3f)), at), look == 3 ? Paint(Cloths) : paint, 0);
                break;
            case "grille": Frame(b, at, w, h, t, 0.1f, 0.05f); _s.Place = new(b, at); for (float x = -w / 2 + 0.12f; x < w / 2; x += 0.16f) _s.Rod(Surface.Ware, new(x, 0, 0), new(x, h, 0), 0.011f, new("4a443d"), 5); foreach (float y in new[] { h * 0.33f, h * 0.66f }) _s.Box(Surface.Ware, new(0, y, 0), new(w, 0.03f, 0.03f), new("4a443d"), 0.002f); _s.Place = Transform3D.Identity; break;
            case "narrow": Frame(b, at, w, h, t, 0.12f, 0.06f, Surface.Khan); _s.Place = new(b, at + Vector3.Up * h); Props.Arch(_s, Surface.Khan, w, 0.45f, t, 0, new("c8b594")); _s.Place = Transform3D.Identity; break;
            case "door" or "arch" or "bigarch": Doorway(p.Kind, b, at, w, h, t); break;
            case "shopfront": Shopfront(b, at, w, h, t); break;
            case "balcony": Doorway("door", b, at, w, h, t); _stamps.Add("balcony", s => Props.Balcony(s), new(b, at + b.Z * t / 2), null, 140); break;
            case "breach": Breach(b, at, w, h, t); break;
            case "gate": Gate(b, at, w, h, t); break;
            case "yardgate" or "irongate" or "irondoor": Leaves(b, at, w, h, t, p.Kind); break;
            case "tank": int kind = _r.Next(3); _stamps.Add($"tank{kind}", s => Props.Tank(s, kind), new(b, at), new(Any("c9c2ae", "a8917a", "8fa0a0")), 0); break;
            case "dish": _stamps.Add("dish", Props.Dish, At(at, Mathf.Pi * 0.15f + R(-0.25f, 0.25f)), null, 130); break;
            case "vent": _stamps.Add("vent", Props.Vent, new(b, at), null, 170); break;
            case "antenna" or "aerial": _stamps.Add(p.Kind, s => Props.Aerial(s, p.Kind == "antenna"), new(b, at), null, 130); break;
            case "palm": int palm = _r.Next(3); _stamps.Add($"palm{palm}", s => Props.Palm(s, palm), new(b * Basis.FromScale(new(p.Size, p.Size * R(0.95f, 1.2f), p.Size)), at)); break;
            case "olive": int olive = _r.Next(2); _stamps.Add($"olive{olive}", s => Props.Olive(s, olive), new(b * Basis.FromScale(Vector3.One * p.Size), at)); break;
            case "bush": int bush = _r.Next(2); _stamps.Add($"bush{bush}", s => Props.Bush(s, bush), new(b * Basis.FromScale(Vector3.One * p.Size), at), null, 110); break;
            case "pole": _stamps.Add("pole", s => Props.Pole(s, false), At(at, PoleTurn(at))); break;
            case "wire" or "bulbs": Wire(at, to, p.Size, p.Kind == "bulbs"); break;
            case "washing": Wire(at, to, p.Size, false); Washing(at, to, p.Size, (int)(at.DistanceTo(to) / 1)); break;
            case "reeds":
                _s.Block(Surface.Reed, new(at.X - w / 2, at.Y, at.Z - h / 2), new(at.X + w / 2, at.Y + 0.05f, at.Z + h / 2), new("b8985f"), 0.004f);
                for (float z = at.Z - h / 2 + 0.3f; z < at.Z + h / 2; z += 1.6f) _s.Rod(Surface.Trunk, new(at.X - w / 2, at.Y - 0.07f, z), new(at.X + w / 2, at.Y - 0.07f, z), 0.065f, new("85704f"), 8);
                break;
            case "clothshade":
                _stamps.Add($"shade{w:0.0},{h:0.0}", s =>
                {
                    s.Dyed = true;
                    s.Sheet(Surface.Sail, new(-w / 2, 0, -h / 2), new(w, 0, 0), new(0, 0, h), 20, 10, (u, v) => -0.55f * 4 * u * (1 - u) * (0.75f + 0.25f * Mathf.Cos((v - 0.5f) * 5)) + 0.04f * Mathf.Sin(v * 14 + u * 3), (_, _) => Colors.White, 0.25f);
                    s.Dyed = false;
                    foreach (float x in new[] { -w / 2, w / 2 }) foreach (float z in new[] { -h / 2, h / 2 }) s.Rod(Surface.Ware, new(x, 0, z), new(x * 1.12f, 0.25f, z), 0.007f, new("a08f6c"), 4);
                }, At(at), tint);
                break;
            case "awning": _stamps.Add($"awning{w:0.0},{h:0.0}", s => Props.Awning(s, w, h), new(b, at), tint); break;
            case "sign":
                _s.Place = new(b, at);
                _s.Box(Surface.Board, Vector3.Zero, new(w, h, 0.08f), new("7d6a50"), 0.01f, 0, true); _s.Card(Surface.Sign, new(-w / 2 + 0.03f, -h / 2 + 0.03f, 0.045f), new(w - 0.06f, 0, 0), new(0, h - 0.06f, 0), Vector3.Back, new(0, 0.002f, 1, 0.121f), Colors.White);
                _s.Place = Transform3D.Identity; break;
            case "rug":
                _stamps.Add($"rug{w:0.0},{h:0.0}", s =>
                {
                    s.Dyed = true;
                    s.Box(Surface.Cloth, new(0, 0.006f, 0), new(w, 0.012f, h), Colors.White, 0.003f); s.Box(Surface.Cloth, new(0, 0.009f, 0), new(w - 0.3f, 0.012f, h - 0.3f), new("fff0d0"), 0.003f); s.Box(Surface.Cloth, new(0, 0.012f, 0), new(w - 0.42f, 0.012f, h - 0.42f), new("b0a8a0"), 0.003f);
                    for (int i = 0; i < 3; i++) s.Box(Surface.Cloth, new(0, 0.015f, (i - 1) * h * 0.25f), new(w * 0.24f, 0.012f, w * 0.24f), new("fff0d0"), 0.003f, 0, false, 0, Yaw(Mathf.Pi / 4));
                }, new(b, at), tint, 45, false);
                break;
            case "bulb":
                _stamps.Add("bulb", s =>
                {
                    s.Rod(Surface.Ware, new(0, -0.55f, 0), Vector3.Zero, 0.005f, new("242120"), 4);
                    s.Tube(Surface.Ware, [new(0, -0.5f, 0), new(0, -0.56f, 0), new(0, -0.66f, 0)], [0.025f, 0.05f, 0.17f], new("5c7470"), 14, false, 1, 0, false);
                    s.Blob(Surface.Glow, new(0, -0.645f, 0), Vector3.One * 0.045f, new("ffcf90"), 0, 8, 6);
                }, At(at), null, 60, false);
                _indoors.Add(at - Vector3.Up * 0.8f);
                break;
            case "streetlamp": _stamps.Add("streetlamp", Props.StreetLamp, new(b, at)); _lamps.Add((at + b.Z * 1.5f + Vector3.Up * 4.6f, 16, 5)); break;
        }
    }

    /// <summary>A pole's arms stand across its wires.</summary>
    float PoleTurn(Vector3 at)
    {
        var wire = _map.Props.FirstOrDefault(q => q.Kind == "wire" && q.To.Length > 2 && (new Vector2(q.At[0], q.At[2]).DistanceTo(new(at.X, at.Z)) < 0.9f || new Vector2(q.To[0], q.To[2]).DistanceTo(new(at.X, at.Z)) < 0.9f));
        return wire is null ? 0 : Mathf.Abs(wire.To[0] - wire.At[0]) > Mathf.Abs(wire.To[2] - wire.At[2]) ? Mathf.Pi / 2 : 0;
    }

    void Wire(Vector3 a, Vector3 b, float sag, bool bulbs)
    {
        const int n = 12;
        var path = Enumerable.Range(0, n + 1).Select(i => a.Lerp(b, i / (float)n) - Vector3.Up * sag * 4 * (i / (float)n) * (1 - i / (float)n)).ToArray();
        _s.Tube(Surface.Ware, path, [0.011f], new("242120"), 4, false, 1, 0, false);
        if (!bulbs) return;
        int count = (int)(a.DistanceTo(b) / 1.1f);
        for (int i = 1; i < count; i++)
        {
            float t = i / (float)count; var p = a.Lerp(b, t) - Vector3.Up * (sag * 4 * t * (1 - t) + 0.1f);
            _s.Rod(Surface.Ware, p, p + Vector3.Up * 0.1f, 0.012f, new("242120"), 4); _s.Blob(Surface.Glow, p, Vector3.One * 0.045f, new("ffcf90"), 0, 7, 5);
            if (i % 6 == 3) _lamps.Add((p - Vector3.Up * 0.4f, 9, 1.5f));
        }
    }

    void Washing(Vector3 a, Vector3 b, float sag, int count)
    {
        var along = (b - a).Normalized(); var across = along.Cross(Vector3.Up).Normalized();
        for (float t = 0.08f; t < 0.92f;)
        {
            float w = R(0.35f, 1.1f), h = R(0.5f, 1.05f), span = w / a.DistanceTo(b); if (t + span > 0.95f || count-- <= -3) break;
            Vector3 P(float u) { float q = t + span * u; return a.Lerp(b, q) - Vector3.Up * sag * 4 * q * (1 - q); }
            var c = new Color(Any("ddd4bf", "ddd4bf", "9c5a48", "64788c", "b59a62", "7f8a6a", "54586a", "c98f7a"));
            _s.Skin(Surface.Sail, [.. Enumerable.Range(0, 7).Select(i => Enumerable.Range(0, 7).Select(k => P(i / 6f) - Vector3.Up * h * k / 6 + across * 0.02f * k / 6 * Mathf.Sin(i * 2)).ToArray())], c, P(0.5f) - across * 4, 0.45f);
            foreach (float u in new[] { 0.04f, 0.96f }) _s.Box(Surface.Board, P(u), new(0.02f, 0.07f, 0.02f), new("b59a70"), 0.002f);
            t += span + R(0.01f, 0.06f);
        }
    }

    /// <summary>A flat frame round both faces of an opening.</summary>
    void Frame(Basis b, Vector3 at, float w, float h, float t, float wide, float over, Surface s = Surface.Cement)
    {
        _s.Place = new(b, at); var c = s == Surface.Khan ? new Color("d2c3a4") : new("c9bda4"); float z = t / 2 + over;
        foreach (int side in new[] { -1, 1 }) foreach (int f in new[] { -1, 1 }) _s.Box(s, new(side * (w + wide) / 2, h / 2, f * (t / 2 + over / 2)), new(wide, h, over), c, 0.012f, 0.2f);
        foreach (int f in new[] { -1, 1 }) _s.Box(s, new(0, h + wide / 2, f * (t / 2 + over / 2)), new(w + wide * 2, wide, over), c, 0.012f, 0.2f);
        if (at.Y > 0.5f && Mathf.Abs(at.Y - Up) > 0.5f) _s.Box(s, new(0, -0.05f, 0), new(w + wide * 2, 0.1f, z * 2 + 0.06f), c, 0.015f, 0.2f);
        _s.Place = Transform3D.Identity;
    }

    void Doorway(string kind, Basis b, Vector3 at, float w, float h, float t)
    {
        bool khan = kind == "bigarch" && t > 0.4f;
        Frame(b, at, w, h, t, kind == "door" ? 0.12f : 0.24f, kind == "door" ? 0.035f : 0.08f, khan ? Surface.Khan : Surface.Cement);
        if (kind != "door")
        {
            _s.Place = new(b, at + Vector3.Up * h); Props.Arch(_s, khan ? Surface.Khan : Surface.Cement, w, Mathf.Min(0.75f, w * 0.34f), t + 0.06f, 0, khan ? new("d2c3a4") : new("cfc3aa")); _s.Place = Transform3D.Identity;
            if (!khan) return;
            // Great doors, folded back against the inside.
            foreach (int side in new[] { -1, 1 })
            {
                _s.Place = new Transform3D(b, at) * new Transform3D(Yaw(side * 1.45f), new(side * (w / 2 - 0.02f), 0, -t / 2));
                var a = new Vector3(side > 0 ? -w / 2 : 0, 0.05f, -0.05f);
                _s.Block(Surface.Board, a, a + new Vector3(w / 2, h - 0.15f, 0.08f), new("6e5336"), 0.01f);
                for (int i = 0; i < 4; i++) { _s.Block(Surface.Ware, a + new Vector3(0.03f, 0.3f + i * 0.6f, -0.02f), a + new Vector3(w / 2 - 0.03f, 0.4f + i * 0.6f, 0.1f), new("3c352e"), 0.005f); }
                _s.Place = Transform3D.Identity;
            }
            return;
        }
        _s.Place = new(b, at);
        foreach (int side in new[] { -1, 1 }) _s.Box(Surface.Board, new(side * (w / 2 - 0.025f), h / 2, 0), new(0.05f, h, 0.1f), new("7d6a50"), 0.006f);
        _s.Box(Surface.Board, new(0, h - 0.025f, 0), new(w, 0.05f, 0.1f), new("7d6a50"), 0.006f, 0, true);
        _s.Place = Transform3D.Identity;
        if (!Maybe(0.6)) return;
        // The door stands open against the wall inside.
        int pick = Any(0, 1, 2, 3, 4, 8), hand = Maybe(0.5) ? 1 : -1; float leaf = Mathf.Min(1, w - 0.1f);
        _stamps.Add($"leaf{pick}/{leaf:0.0}", s =>
        {
            var part = pick < 8 ? Props.Part(pick, 0, 1, 2) : Props.Part(0, 4, 1, 2);
            s.Card(Surface.Front, new(0, 0.02f, 0.022f), new(leaf, 0, 0), new(0, h - 0.08f, 0), Vector3.Back, part, Colors.White); s.Card(Surface.Front, new(leaf, 0.02f, -0.022f), new(-leaf, 0, 0), new(0, h - 0.08f, 0), Vector3.Forward, part, Colors.White);
            s.Box(Surface.Board, new(leaf / 2, h / 2 - 0.02f, 0), new(leaf, h - 0.08f, 0.04f), new("7d6a50"), 0.004f);
        }, new(b * Yaw(hand > 0 ? Mathf.Pi + 1.5f - Mathf.Pi : Mathf.Pi - 1.5f), at + b * new Vector3(-hand * (w / 2 - 0.03f), 0, -t / 2)), null, 70);
    }

    void Shopfront(Basis b, Vector3 at, float w, float h, float t)
    {
        Frame(b, at, w, h, t, 0.14f, 0.05f);
        var front = new Transform3D(b, at + b.Z * t / 2);
        _s.Place = front;
        // The shutter, rolled up into its box, and its rails.
        _s.Box(Surface.Panel, new(0, h - 0.16f, -t / 2), new(w, 0.32f, t + 0.04f), new("8b9590"), 0.02f, 0.5f);
        for (int i = 0; i < 3; i++) _s.Box(Surface.Roller, new(0, h - 0.34f - i * 0.03f, -t / 2), new(w - 0.1f, 0.05f, 0.03f), new("9aa39c"), 0.005f, 0.3f, true);
        foreach (int side in new[] { -1, 1 }) _s.Box(Surface.Panel, new(side * (w / 2 - 0.03f), h / 2, -t / 2), new(0.06f, h, 0.1f), new("77807a"), 0.006f, 0.6f);
        _s.Place = Transform3D.Identity;
        int sign = 2 + _r.Next(6);
        _stamps.Add($"board{sign}", s => Props.Board(s, sign), new(b * Basis.FromScale(new(w / 2.9f, 0.85f, 1)), front * new Vector3(0, h + 0.14f, 0.05f)), null, 140);
        if (Maybe(0.5) && Open(front * new Vector3(0, 2.2f, 1.2f))) _stamps.Add("awning2.8", s => Props.Awning(s, 2.8f, 1.4f), new(b * Basis.FromScale(new(w / 2.8f, 1, 0.75f)), front * new Vector3(0, h + 0.1f, 0.1f)), Paint(Cloths), 160);
        _stamps.Add("lamp", Props.Lamp, new(b, front * new Vector3(w / 2 + 0.3f, h - 0.2f, 0)), null, 70);
        _lamps.Add((front * new Vector3(0, h - 0.6f, -2), 7.5f, 1.8f));
    }

    void Breach(Basis b, Vector3 at, float w, float h, float t)
    {
        // Ragged brick where the wall was blown in.
        _s.Place = new(b, at);
        for (int i = 0; i < 46; i++)
        {
            float q = i / 46f * (w + 2 * h); bool top = q > h && q < h + w; float u = top ? q - h - w / 2 : q <= h ? -w / 2 : w / 2, v = top ? h : q <= h ? q : 2 * h + w - q;
            var size = new Vector3(R(0.14f, 0.5f), R(0.1f, 0.34f), t * R(0.75f, 1.02f));
            _s.Box(i % 3 == 0 ? Surface.Render : Surface.Brick, new(u, v, 0), size, i % 3 == 0 ? new("cbb08c") : new("c4937a"), 0.012f, 1, false, R(0, 1), new Basis(Vector3.Back, R(-0.5f, 0.5f)), R(0.7f, 1), 1);
        }
        for (int i = 0; i < 7; i++) { float u = R(-w / 2, w / 2); _s.Tube(Surface.Ware, [new(u, h + 0.1f, 0), new(u + R(-0.1f, 0.1f), h - 0.3f, R(0, 0.3f)), new(u + R(-0.2f, 0.2f), h - R(0.4f, 0.9f), R(0, 0.6f))], [0.009f], new("6b4530"), 5); }
        _s.Place = Transform3D.Identity;
    }

    void Gate(Basis b, Vector3 at, float w, float h, float t)
    {
        Frame(b, at, w, h, t, 0.22f, 0.07f);
        _s.Place = new(b, at);
        _s.Box(Surface.Roller, new(0, h - 0.3f, 0), new(w, 0.6f, 0.05f), new("7f8f8a"), 0.006f, 0.3f, true); _s.Box(Surface.Panel, new(0, h - 0.62f, 0), new(w, 0.06f, 0.1f), new("5b5a50"), 0.01f, 0.7f);
        _s.Tube(Surface.Panel, [new(-w / 2, h - 0.05f, -t / 2 - 0.3f), new(w / 2, h - 0.05f, -t / 2 - 0.3f)], [0.3f], new("7f8f8a"), 16, false, 1, 0.6f);
        foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 5; i++) _s.Box(Surface.Panel, new(side * (w / 2 + 0.11f), 0.15f + i * 0.28f, t / 2 + 0.08f), new(0.2f, 0.14f, 0.02f), i % 2 == 0 ? new("c9a23a") : new("2b2a28"), 0.002f, 0.4f);
        _s.Place = Transform3D.Identity;
    }

    void Leaves(Basis b, Vector3 at, float w, float h, float t, string kind)
    {
        // Posts, and two leaves standing open.
        _s.Place = new(b, at);
        foreach (int side in new[] { -1, 1 }) { _s.Box(Surface.Khan, new(side * (w / 2 + 0.13f), h / 2 + 0.15f, 0), new(0.3f, h + 0.3f, t + 0.16f), new("c8b594"), 0.02f, 0.3f); _s.Box(Surface.Cement, new(side * (w / 2 + 0.13f), h + 0.36f, 0), new(0.42f, 0.14f, t + 0.28f), new("cfc3aa"), 0.03f); }
        var paint = kind == "irongate" ? new Color("39413c") : new(Any("5b7f7a", "6f7f5c", "7a5a44"));
        foreach (int side in new[] { -1, 1 })
        {
            _s.Place = new Transform3D(b, at) * new Transform3D(Yaw(side * 1.35f), new(side * (w / 2 - 0.04f), 0.05f, -t / 2));
            float l = w / 2 - 0.05f; int s = -side;
            void Bar(Vector3 a, Vector3 c) => _s.Block(Surface.Panel, a.Min(c), a.Max(c), paint, 0.006f, 0.45f);
            Bar(new(0, 0, -0.025f), new(s * 0.05f, h - 0.15f, 0.025f)); Bar(new(s * (l - 0.05f), 0, -0.025f), new(s * l, h - 0.15f, 0.025f));
            foreach (float y in new[] { 0.05f, 0.95f, h - 0.2f }) Bar(new(0, y, -0.02f), new(s * l, y + 0.05f, 0.02f));
            if (kind == "irongate") for (float u = 0.12f; u < l; u += 0.13f) { _s.Rod(Surface.Ware, new(s * u, 0, 0), new(s * u, h - 0.02f, 0), 0.01f, paint, 5); _s.Blob(Surface.Ware, new(s * u, h, 0), new(0.018f, 0.06f, 0.018f), new("8a7448"), 0, 5, 4); }
            else Bar(new(s * 0.04f, 0.05f, -0.008f), new(s * (l - 0.04f), h - 0.18f, 0.008f));
        }
        _s.Place = Transform3D.Identity;
    }

    /// <summary>Pointed arches between neighbouring pillars round the khan's yard.</summary>
    void KhanArches()
    {
        var pillars = _map.Boxes.Where(b => b.Look == "khanpillar").Select(b => (Min: b.Min.G(), Max: b.Max.G())).ToArray();
        foreach (var a in pillars) foreach (var c in pillars)
        {
            if (Mathf.Abs(a.Min.Y - c.Min.Y) > 0.1f) continue;
            Vector3 p = (a.Min + a.Max) / 2, q = (c.Min + c.Max) / 2; bool x = Mathf.Abs(p.Z - q.Z) < 0.4f && q.X > p.X; float gap = x ? q.X - p.X : q.Z - p.Z;
            if (!x && !(Mathf.Abs(p.X - q.X) < 0.4f && q.Z > p.Z) || gap is < 2 or > 4.2f) continue;
            float half = x ? a.Max.X - a.Min.X : a.Max.Z - a.Min.Z;
            _s.Place = new(Yaw(x ? 0 : Mathf.Pi / 2), ((p + q) / 2) with { Y = a.Max.Y });
            Props.Arch(_s, Surface.Khan, gap - half, 1.05f, 0.42f, 0, new("c8b594"));
            _s.Place = Transform3D.Identity;
        }
    }

    // ---- Small things and far things ----

    void Scatter()
    {
        for (int i = 0; i < 5200; i++)
        {
            float x = R(_lo.X + 9, _hi.X - 9), z = R(_lo.Z + 6, _hi.Z - 6), y = Floor(x, z); int q = Square(x, z); float wall = _wall[q];
            if (wall < 0.35f || !_world.Fits(new(x, y + 0.02f, z), 0.3f, 1)) continue;
            bool close = wall < 1.6f;
            if (!close && Maybe(0.72)) continue;
            var at = new Transform3D(Yaw(R(0, 6.28f)) * Basis.FromScale(Vector3.One * R(0.75f, 1.3f)), new(x, y, z));
            if (!_inside[q] && (close && Maybe(0.4) || y == Bed && Maybe(0.75))) { int k = _r.Next(3); _stamps.Add($"tuft{k}", s => Props.Tuft(s, k), at, null, 34, false); continue; }
            int kind = close ? _r.Next(9) : Any(0, 0, 1, 1, 4, 2); if (kind is 6 or 7 && Maybe(0.6) || _inside[q] && kind is 5 or 7) kind = 1;
            _stamps.Add($"litter{kind}", s => Props.Litter(s, kind), at, null, kind is 5 or 6 or 7 ? 70 : 36, kind is 5 or 6 or 7);
        }
    }

    void Beyond()
    {
        void Block(float x0, float z0, float w, float d, float h, float y)
        {
            var tint = new Color(Any("d9bd92", "cfae86", "e3d0ab", "c9a07c", "d8c7a8", "c4b294", "b9a98f")); Vector3 a = new(x0, y - 0.5f, z0), b = new(x0 + w, y + h, z0 + d);
            _s.Block(Surface.Render, a, b, tint, 0.02f, R(0.1f, 0.5f)); _s.Block(Surface.Cement, new(a.X - 0.1f, b.Y, a.Z - 0.1f), new(b.X + 0.1f, b.Y + 0.25f, b.Z + 0.1f), tint.Lightened(0.2f), 0.03f);
            var mid = (a + b) / 2;
            foreach (var (turn, wide) in Sides(a, b))
            {
                if (turn.Z.Dot(-mid with { Y = 0 }) < 0) continue;
                float deep = Mathf.Abs(turn.Z.X) > 0.5f ? w / 2 : d / 2; int n = (int)(wide / 2.8f);
                _s.Place = new(turn, (mid + turn.Z * (deep + 0.01f) - turn.X * wide / 2) with { Y = y });
                for (int i = 0; i < n; i++) for (float v = 4.4f; v < h - 1.6f; v += 3.1f) if (Maybe(0.85)) _s.Card(Maybe(0.45) ? Surface.Flaky : Surface.Pane, new(wide * (i + 0.5f) / n - 0.5f, v, 0), new(1, 0, 0), new(0, 1.45f, 0), Vector3.Back, new(0, 1.45f, 1, -1.45f), new Color(0.25f, 0.36f, 0.5f).LinearToSrgb());
                _s.Place = Transform3D.Identity;
            }
            if (Maybe(0.7)) { int kind = _r.Next(3); _stamps.Add($"tank{kind}", s => Props.Tank(s, kind), At(new(mid.X + R(-2, 2), b.Y + 0.25f, mid.Z), R(0, 6)), new("b9b2a0")); }
            if (Maybe(0.6)) _stamps.Add("antenna", s => Props.Aerial(s, true), At(new(mid.X + R(-3, 3), b.Y + 0.25f, mid.Z + 1), R(0, 6)), null, 130);
        }
        for (int ring = 0; ring < 3; ring++)
        {
            float off = 5 + ring * 19;
            void Row(bool alongX, float at, float from, float to)
            {
                for (float u = from; u < to;)
                {
                    float w = R(9, 17), d = R(9, 14), h = R(7, 12) + ring * R(1, 4); if (Maybe(0.07)) h += 9;
                    float x = alongX ? u : at, z = alongX ? at : u, y = (z < Lip ? Up : 0);
                    if (!(z + (alongX ? d : w) > -24 && z < -5 && !alongX)) Block(x, z, alongX ? w : d, alongX ? d : w, h, y);
                    u += w + (Maybe(0.35) ? R(3, 8) : 0.1f);
                }
            }
            Row(true, _hi.Z + off, -130, 130); Row(true, _lo.Z - off - 14, -130, 130); Row(false, _hi.X + off, -140, 130); Row(false, _lo.X - off - 14, -140, 130);
        }
        // Towers to steer by, outside each side of the town.
        foreach (var (x, z, h, y) in new[] { (58f, -152f, 31f, Up), (-128f, -34f, 27f, Up), (126f, 46f, 24f, 0f) })
        {
            var c = new Color("dccdae"); var p = new Vector3(x, y, z);
            _s.Box(Surface.Khan, p + Vector3.Up * h * 0.2f, new(5, h * 0.4f, 5), c, 0.1f, 0.2f);
            _s.Tube(Surface.Khan, [p + Vector3.Up * h * 0.4f, p + Vector3.Up * h * 0.78f], [1.9f, 1.6f], c, 20, false, 1, 0.2f);
            _s.Tube(Surface.Cement, [p + Vector3.Up * h * 0.76f, p + Vector3.Up * h * 0.8f, p + Vector3.Up * h * 0.83f, p + Vector3.Up * h * 0.83f], [1.7f, 2.6f, 2.6f, 2.3f], c, 20);
            _s.Tube(Surface.Khan, [p + Vector3.Up * h * 0.83f, p + Vector3.Up * h * 0.93f, p + Vector3.Up * h * 0.97f, p + Vector3.Up * h * 1.03f], [1.1f, 1.1f, 1.25f, 0.1f], c, 16, false, 1, 0.1f);
        }
        for (int i = 0; i < 46; i++) { float a = R(0, 6.28f), d = R(118, 175); int k = _r.Next(3); var p = new Vector3(Mathf.Cos(a) * d, 0, Mathf.Sin(a) * d - 9); if (Mathf.Abs(p.X) < 104 && p.Z is > -134 and < 116) continue; _stamps.Add($"palm{k}", s => Props.Palm(s, k), new(Yaw(a * 7) * Basis.FromScale(Vector3.One * R(1, 1.5f)), p with { Y = p.Z < Lip ? Up : 0 })); }
    }

    /// <summary>Tells the renderer what is solid, as one shape, so it can skip whatever is behind it.</summary>
    void Hide()
    {
        var at = new List<Vector3>(); var order = new List<int>();
        foreach (var b in _map.Boxes)
        {
            if (b.Look is "edge" or "trunk" or "pole") continue;
            Vector3 min = b.Min.G(), max = b.Max.G(), size = max - min; float face = Mathf.Max(size.X, size.Z);
            bool ground = b.Look is "terrace" or "ground";
            if (!ground && (size.Y < 2.2f || face < 2.2f || face * size.Y < 9)) continue;
            if (b.Look is "car" or "burnt" or "van" or "bus" or "burntbus") continue;
            int first = at.Count; var shrink = Vector3.One * 0.06f; min += shrink; max -= shrink;
            if (b.Look == "house") { min += new Vector3(0.2f, 0, 0.2f); max -= new Vector3(0.2f, 0, 0.2f); }
            for (int i = 0; i < 8; i++) at.Add(new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z));
            foreach (int i in new[] { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 }) order.Add(first + i);
        }
        var shape = new ArrayOccluder3D(); shape.SetArrays([.. at], [.. order]);
        _root.AddChild(new OccluderInstance3D { Occluder = shape });
        _root.Ready += () => _root.GetViewport().UseOcclusionCulling = true;
        if (_root.IsInsideTree()) _root.GetViewport().UseOcclusionCulling = true;
    }

    readonly List<Vector3> _indoors = [];

    void Lamps()
    {
        // Bulbs in rooms are on at any hour.
        foreach (var p in _indoors) _root.AddChild(new OmniLight3D { Position = p, LightColor = new("ffbe7c"), LightEnergy = _style.Lamps ? 2.2f : 1.5f, OmniRange = 7.5f, OmniAttenuation = 1.2f, DistanceFadeEnabled = true, DistanceFadeBegin = 30, DistanceFadeLength = 10, LightVolumetricFogEnergy = 0.6f, LightSpecular = 0.3f });
        if (!_style.Lamps) return;
        int i = 0;
        foreach (var (at, reach, power) in _lamps)
            _root.AddChild(new OmniLight3D { Position = at, LightColor = new("ffb56a"), LightEnergy = power, OmniRange = reach, OmniAttenuation = 1.3f, ShadowEnabled = i++ % 4 == 0 && Style.High, OmniShadowMode = OmniLight3D.ShadowMode.DualParaboloid, DistanceFadeEnabled = true, DistanceFadeBegin = reach > 10 ? 75 : 38, DistanceFadeLength = 12, DistanceFadeShadow = 16, LightVolumetricFogEnergy = 1.4f, LightSize = 0.05f });
    }
}
