using Godot;

namespace Resurgency.Game;

/// <summary>Models for the district. Each stands on y = 0, in the middle of its footprint, and faces +z unless it says otherwise.</summary>
public static class Props
{
    static readonly Color Iron = new("4a443d"), Dark = new("1d1c1b"), Stone = new("c9bfa9"), Timber = new("8f7a62"), Steel = new("8c8a82");
    static float R(Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);
    static Basis Yaw(float a) => new(Vector3.Up, a);

    /// <summary>Part of the sheet of doors and shutters, counted in its squares.</summary>
    public static Rect2 Part(float x, float y, float w, float h) => new((x + 0.012f) / 8, (y + 0.012f) / 6, (w - 0.024f) / 8, (h - 0.024f) / 6);
    static void Rod(Shapes s, Vector3 a, Vector3 b, float r, Color c, int around = 6) => s.Rod(Surface.Ware, a, b, r, c, around);

    // ---- Windows, for a hole 1.1 wide and 1.5 high. z = 0 is the wall's face, and the hole goes back from there ----

    public const float WinWide = 1.1f, WinHigh = 1.5f;

    static void Frame(Shapes s, bool pane, Color? trim = null)
    {
        float w = WinWide / 2, h = WinHigh;
        if (pane) s.Card(Surface.Pane, new(-w, 0, -0.15f), new(w * 2, 0, 0), new(0, h, 0), Vector3.Back, new(0, h, w * 2, -h), new Color(w / 2, h / 4, 0).LinearToSrgb());
        s.Dyed = true;
        void B(float x0, float x1, float y0, float y1, float d = 0) => s.Block(Surface.Board, new(x0, y0, -0.16f), new(x1, y1, -0.1f + d), Colors.White, 0.006f, 0, x1 - x0 > y1 - y0, x0 + y0);
        B(-w, -w + 0.06f, 0, h); B(w - 0.06f, w, 0, h); B(-w, w, 0, 0.06f); B(-w, w, h - 0.06f, h);
        if (pane) { B(-0.03f, 0.03f, 0, h, -0.01f); B(-w, w, h * 0.66f, h * 0.66f + 0.05f, -0.01f); }
        s.Dyed = false;
        s.Block(Surface.Cement, new(-w - 0.1f, -0.1f, -0.2f), new(w + 0.1f, 0, 0.11f), trim ?? Stone, 0.015f);
    }

    static void Shutter(Shapes s, Vector3 hinge, Vector3 wide, float tall, bool whole = true)
    {
        // Slats between two posts, on a hinge.
        var turn = new Basis(wide.Normalized(), Vector3.Up, wide.Normalized().Cross(Vector3.Up));
        float w = wide.Length();
        var was = s.Place;
        s.Place = was * new Transform3D(turn, hinge);
        s.Dyed = true;
        void B(float x0, float x1, float y0, float y1, float z = 0.02f, bool t = false) => s.Block(Surface.Flaky, new(x0, y0, -z), new(x1, y1, z), Colors.White, 0.004f, 0, t, x0 + y0);
        B(0, 0.06f, 0, tall); B(w - 0.06f, w, 0, tall); B(0.06f, w - 0.06f, 0, 0.07f); B(0.06f, w - 0.06f, tall - 0.07f, tall); B(0.06f, w - 0.06f, tall * 0.5f - 0.03f, tall * 0.5f + 0.03f);
        int n = (int)((tall - 0.2f) / 0.075f);
        for (int i = 0; i < n; i++)
        {
            if (!whole && (i * 7 + 3) % 11 < 3) continue;
            s.Box(Surface.Flaky, new(w / 2, 0.11f + (i + 0.5f) * (tall - 0.2f) / n, 0), new(w - 0.12f, 0.07f, 0.008f), Colors.White, 0.002f, 0, true, i * 0.13f, new Basis(Vector3.Right, 0.6f));
        }
        s.Dyed = false;
        s.Place = was;
    }

    public static readonly (string Name, Action<Shapes> Make, int Often)[] Windows =
    [
        ("open", s => { Frame(s, true); float w = WinWide / 2; Shutter(s, new(-w, 0.01f, 0.03f), new Vector3(-0.53f, 0, 0.07f), WinHigh - 0.02f); Shutter(s, new(w, 0.01f, 0.03f), new Vector3(0.53f, 0, 0.16f), WinHigh - 0.02f, false); }, 5),
        ("shut", s => { Frame(s, false); float w = WinWide / 2; Shutter(s, new(-w, 0.01f, -0.06f), new(w - 0.01f, 0, 0), WinHigh - 0.02f); Shutter(s, new(w, 0.01f, -0.06f), new(-w + 0.01f, 0, 0), WinHigh - 0.02f, false); }, 4),
        ("ajar", s => { Frame(s, true); float w = WinWide / 2; Shutter(s, new(-w, 0.01f, -0.02f), new(0.2f, 0, 0.49f), WinHigh - 0.02f); Shutter(s, new(w, 0.01f, -0.05f), new(-w + 0.01f, 0, 0), WinHigh - 0.02f); }, 2),
        ("bare", s => Frame(s, true), 5),
        ("barred", s => { Frame(s, true); Bars(s); }, 4),
        ("cooled", s => { Frame(s, true); Cooler(s, new(0.1f, -0.72f, 0)); }, 3),
        ("boarded", s =>
        {
            Frame(s, false); float w = WinWide / 2;
            s.Card(Surface.Ware, new(-w, 0, -0.17f), new(w * 2, 0, 0), new(0, WinHigh, 0), Vector3.Back, new(0, 0, 0, 0), new("100e0c"));
            for (int i = 0; i < 5; i++) s.Box(Surface.Board, new(0.03f * (i % 3 - 1), 0.17f + i * 0.29f, -0.07f + i % 2 * 0.02f), new(w * 2 - 0.02f, 0.2f, 0.025f), new Color("9a8467").Darkened(i % 3 * 0.1f), 0.003f, 0, true, i * 0.3f, new Basis(Vector3.Back, (i % 3 - 1) * 0.06f));
        }, 1),
        ("blocked", s => s.Block(Surface.Render, new(-WinWide / 2, 0, -0.2f), new(WinWide / 2, WinHigh, -0.09f), new("b7ac98"), 0.004f, 1), 1),
        ("lattice", s => Lattice(s), 1),
        ("awning", s =>
        {
            Frame(s, true); s.Dyed = true;
            s.Sheet(Surface.Sail, new(-0.75f, 1.7f, 0.02f), new(1.5f, 0, 0), new(0, -0.45f, 0.75f), 8, 4, (u, v) => -0.03f * Mathf.Sin(v * 3.1f) + 0.01f * Mathf.Sin(u * 25), (u, _) => (int)(u * 7.99f) % 2 == 0 ? Colors.White : new("d8ceb8"), 0.06f);
            s.Dyed = false;
            foreach (float x in new[] { -0.74f, 0.74f }) Rod(s, new(x, 1.2f, 0), new(x, 1.24f, 0.76f), 0.009f, Iron, 4);
            Rod(s, new(-0.75f, 1.24f, 0.77f), new(0.75f, 1.24f, 0.77f), 0.01f, Iron, 4);
        }, 1),
    ];

    static void Bars(Shapes s, float w = WinWide, float h = WinHigh, float z = -0.03f)
    {
        for (int i = 0; i <= 7; i++) Rod(s, new(-w / 2 + 0.03f + (w - 0.06f) * i / 7, 0, z), new(-w / 2 + 0.03f + (w - 0.06f) * i / 7, h, z), 0.008f, Iron, 5);
        foreach (float y in new[] { 0.06f, h * 0.33f, h * 0.66f, h - 0.06f }) s.Box(Surface.Ware, new(0, y, z), new(w, 0.025f, 0.008f), Iron, 0.001f);
    }

    static void Cooler(Shapes s, Vector3 at)
    {
        // An air conditioner on brackets, with its pipe.
        s.Block(Surface.Panel, at + new Vector3(-0.42f, 0.04f, 0.07f), at + new Vector3(0.42f, 0.6f, 0.38f), new("cdc6b4"), 0.02f, 0.25f);
        s.Card(Surface.Front, at + new Vector3(-0.38f, 0.07f, 0.385f), new(0.5f, 0, 0), new(0, 0.5f, 0), Vector3.Back, Part(4, 4, 1, 1), new("d8d2c4"));
        for (int i = 0; i < 6; i++) s.Box(Surface.Ware, at + new Vector3(0.27f, 0.14f + i * 0.07f, 0.383f), new(0.2f, 0.02f, 0.008f), new("6a665c"), 0.001f);
        foreach (float x in new[] { -0.33f, 0.33f }) { s.Box(Surface.Ware, at + new Vector3(x, 0.02f, 0.2f), new(0.035f, 0.035f, 0.4f), Iron, 0.003f); Rod(s, at + new Vector3(x, -0.24f, 0.01f), at + new Vector3(x, 0.01f, 0.36f), 0.01f, Iron, 4); }
        s.Tube(Surface.Ware, [at + new Vector3(0.42f, 0.2f, 0.16f), at + new Vector3(0.53f, 0.14f, 0.1f), at + new Vector3(0.55f, -0.4f, 0.03f), at + new Vector3(0.54f, -1.3f, 0.03f)], [0.018f], new("d0c9b8"), 6);
    }

    static void Lattice(Shapes s)
    {
        // A carved wooden box that lets people look out unseen.
        float w = 0.78f, lo = -0.25f, hi = 1.75f, d = 0.55f;
        var c = new Color("7a573a");
        void B(Vector3 a, Vector3 b, bool t = false) => s.Block(Surface.Board, a.Min(b), a.Max(b), c, 0.006f, 0, t, a.X + a.Y);
        B(new(-w, lo, 0), new(w, lo + 0.1f, d + 0.04f), true); B(new(-w - 0.05f, hi, 0), new(w + 0.05f, hi + 0.08f, d + 0.1f), true);
        foreach (float x in new[] { -w, w - 0.07f }) B(new(x, lo, d - 0.07f), new(x + 0.07f, hi, d));
        foreach (float y in new[] { 0.45f, 1.25f }) { B(new(-w, y, d - 0.05f), new(w, y + 0.06f, d), true); foreach (float x in new[] { -w, w - 0.05f }) B(new(x, y, 0), new(x + 0.05f, y + 0.06f, d), true); }
        s.Block(Surface.Board, new(-w + 0.03f, lo + 0.1f, 0.02f), new(w - 0.03f, 0.45f, d - 0.03f), c.Darkened(0.15f), 0.004f, 0, false, 0.4f);
        s.Block(Surface.Ware, new(-w + 0.06f, 0.5f, 0.02f), new(w - 0.06f, hi, d - 0.06f), new("17110c"), 0.004f);
        for (int i = -14; i < 30; i++)
            foreach (int way in new[] { -1, 1 })
            {
                // Crossed laths, cut to the opening.
                float x0 = -w + 0.05f, x1 = w - 0.05f, y0 = 0.5f, y1 = hi, c0 = y0 + i * 0.105f;
                Vector2 a = new(way > 0 ? x0 : x1, c0), dir = new(way, 1);
                float t0 = Mathf.Max(0, y0 - a.Y), t1 = Mathf.Min(x1 - x0, y1 - a.Y);
                if (t1 - t0 < 0.03f) continue;
                Vector2 p = a + dir * t0, q = a + dir * t1;
                s.Rod(Surface.Board, new(p.X, p.Y, d - 0.03f + way * 0.005f), new(q.X, q.Y, d - 0.03f + way * 0.005f), 0.011f, c.Lightened(0.05f), 4);
            }
        foreach (float x in new[] { -w + 0.1f, w - 0.2f }) s.Box(Surface.Board, new(x + 0.05f, lo - 0.15f, 0.2f), new(0.1f, 0.35f, 0.4f), c, 0.01f, 0, false, 0, null, 1, 1);
    }

    /// <summary>A window someone can see and shoot through: a frame in a wall 0.3 thick, with z = 0 in the middle of the wall.</summary>
    public static void Opening(Shapes s, int look)
    {
        float w = WinWide / 2, h = WinHigh, z = 0.15f;
        s.Dyed = true;
        void B(float x0, float x1, float y0, float y1) => s.Block(Surface.Board, new(x0, y0, 0.0f), new(x1, y1, 0.06f), Colors.White, 0.006f, 0, x1 - x0 > y1 - y0, x0 + y0);
        B(-w, -w + 0.05f, 0, h); B(w - 0.05f, w, 0, h); B(-w, w, 0, 0.05f); B(-w, w, h - 0.05f, h);
        s.Dyed = false;
        s.Block(Surface.Cement, new(-w - 0.1f, -0.09f, -z - 0.03f), new(w + 0.1f, 0.01f, z + 0.1f), Stone, 0.015f);
        if (look < 2) { Shutter(s, new(-w, 0.01f, z + 0.03f), new(-0.53f, 0, look == 0 ? 0.06f : 0.3f), h - 0.02f, look == 0); Shutter(s, new(w, 0.01f, z + 0.03f), new(0.53f, 0, look == 0 ? 0.14f : 0.05f), h - 0.02f); }
        // Splinters of glass left in the frame.
        if (look == 2)
            foreach (var (x, y, a, b) in new[] { (-w + 0.04f, 0.04f, 0.16f, 0.3f), (w - 0.04f, 0.04f, -0.22f, 0.14f), (-w + 0.04f, h - 0.04f, 0.13f, -0.22f), (w - 0.04f, h - 0.04f, -0.1f, -0.3f), (0, 0.04f, 0.1f, 0.12f) })
                s.Plate(Surface.Glass, [new(0.03f, y), new(0.03f, y + b), new(0.031f, y)], x, 0.001f, new("7f8a86"));
        if (look == 3) Rod(s, new(-w, h + 0.05f, -z - 0.05f), new(w, h + 0.05f, -z - 0.05f), 0.012f, Iron);
        if (look == 3) Curtain(s, -w, -z - 0.05f, h);
    }

    static void Curtain(Shapes s, float x, float z, float h)
    {
        s.Dyed = true;
        s.Skin(Surface.Sail, [.. Enumerable.Range(0, 13).Select(i => Enumerable.Range(0, 6).Select(k => new Vector3(x - 0.1f + i * 0.035f, h + 0.05f - k * (h + 0.35f) / 5, z + 0.03f * Mathf.Sin(i * 1.6f))).ToArray())], new("c9bda6"), new(x, h / 2, z - 2), 0.1f);
        s.Dyed = false;
    }

    public static void Balcony(Shapes s, float wide = 2.3f)
    {
        float d = 0.95f, w = wide / 2;
        s.Block(Surface.Cement, new(-w, -0.16f, -0.02f), new(w, 0, d), Stone, 0.02f);
        foreach (float x in new[] { -w + 0.25f, w - 0.37f }) s.Box(Surface.Cement, new(x + 0.06f, -0.3f, 0.28f), new(0.14f, 0.3f, 0.56f), Stone, 0.02f);
        void Side(Vector3 a, Vector3 b)
        {
            s.Box(Surface.Ware, (a + b) / 2 + Vector3.Up * 0.98f, (b - a).Abs() + new Vector3(0.05f, 0.035f, 0.05f), Iron, 0.005f);
            s.Box(Surface.Ware, (a + b) / 2 + Vector3.Up * 0.1f, (b - a).Abs() + new Vector3(0.025f, 0.025f, 0.025f), Iron, 0.003f);
            int n = Mathf.Max(2, (int)(a.DistanceTo(b) / 0.115f));
            for (int i = 0; i <= n; i++)
            {
                var p = a.Lerp(b, i / (float)n);
                Rod(s, p + Vector3.Up * 0.02f, p + Vector3.Up * 0.97f, i % 6 == 0 ? 0.014f : 0.007f, Iron, 4);
                if (i % 3 == 1) s.Blob(Surface.Ware, p + Vector3.Up * 0.55f, new(0.02f, 0.05f, 0.02f), Iron, 0, 5, 4);
            }
        }
        Side(new(-w + 0.04f, 0, d - 0.05f), new(w - 0.04f, 0, d - 0.05f)); Side(new(-w + 0.04f, 0, 0), new(-w + 0.04f, 0, d - 0.05f)); Side(new(w - 0.04f, 0, 0), new(w - 0.04f, 0, d - 0.05f));
        s.Tube(Surface.Ware, [new(w - 0.3f, 0, d - 0.25f), new(w - 0.3f, 0.12f, d - 0.25f), new(w - 0.3f, 0.28f, d - 0.25f)], [0.1f, 0.13f, 0.15f], new("9a5a3c"), 10);
        Leaves(s, new(w - 0.3f, 0.45f, d - 0.25f), new(0.25f, 0.24f, 0.2f), 60, 0.1f, 4, new("6a7040"));
    }

    // ---- Doors and shops. z = 0 is the wall's face ----

    /// <summary>A door from the sheet, in a hole 1.1 wide and 2.3 high.</summary>
    public static void Door(Shapes s, int pick)
    {
        var part = pick < 8 ? Part(pick, 0, 1, 2) : Part(0, 4, 1, 2);
        s.Card(Surface.Front, new(-0.55f, 0, -0.14f), new(1.1f, 0, 0), new(0, 2.3f, 0), Vector3.Back, part, Colors.White);
        s.Block(Surface.Cement, new(-0.68f, 0, -0.04f), new(0.68f, 0.1f, 0.24f), Stone, 0.02f);
        foreach (float x in new[] { -0.67f, 0.55f }) s.Block(Surface.Cement, new(x, 0, -0.1f), new(x + 0.12f, 2.3f, 0.035f), Stone, 0.01f);
        s.Block(Surface.Cement, new(-0.74f, 2.3f, -0.1f), new(0.74f, 2.46f, 0.06f), Stone, 0.015f);
    }

    /// <summary>A rolled-down shutter over a shop 2.7 wide and 2.6 high.</summary>
    public static void Shop(Shapes s, int pick)
    {
        var part = Part(pick % 4 * 2, 2, 2, 2);
        s.Card(Surface.Front, new(-1.35f, 0, -0.14f), new(2.7f, 0, 0), new(0, 2.6f, 0), Vector3.Back, part, Colors.White);
        foreach (float x in new[] { -1.47f, 1.35f }) s.Block(Surface.Cement, new(x, 0, -0.1f), new(x + 0.12f, 2.6f, 0.05f), Stone, 0.01f);
        s.Block(Surface.Cement, new(-1.6f, 2.6f, -0.1f), new(1.6f, 2.75f, 0.1f), Stone, 0.015f);
        s.Block(Surface.Cement, new(-1.5f, 0, -0.1f), new(1.5f, 0.06f, 0.12f), Stone, 0.015f);
    }

    public static void Board(Shapes s, int pick)
    {
        s.Block(Surface.Board, new(-1.45f, 0, 0), new(1.45f, 0.5f, 0.05f), Timber, 0.008f, 0, true);
        s.Card(Surface.Sign, new(-1.42f, 0.02f, 0.054f), new(2.84f, 0, 0), new(0, 0.46f, 0), Vector3.Back, new(0, pick / 8f + 0.002f, 1, 0.121f), Colors.White);
    }

    public static void Awning(Shapes s, float w, float d)
    {
        s.Dyed = true;
        int stripes = Mathf.Max(4, (int)(w / 0.28f));
        for (int i = 0; i < stripes; i++)
        {
            float u0 = i / (float)stripes;
            var c = i % 2 == 0 ? Colors.White : new Color("e0d6c0");
            s.Sheet(Surface.Sail, new(-w / 2 + w * u0, 0, 0), new(w / stripes, 0, 0), new(0, -0.55f, d), 2, 6, (u, v) => -0.07f * Mathf.Sin(v * 3.1f) + 0.014f * Mathf.Sin((u0 + u / stripes) * 21), (_, _) => c, 0.05f);
            s.Card(Surface.Sail, new(-w / 2 + w * u0, -0.75f, d), new(w / stripes, 0, 0), new(0, 0.2f, 0), Vector3.Back, new(2, 0, 0, 0), c, 0.1f);
        }
        s.Dyed = false;
        foreach (float x in new[] { -w / 2, w / 2 }) { Rod(s, new(x, -0.55f, 0), new(x, -0.56f, d), 0.012f, Iron); Rod(s, new(x, 0, 0), new(x, -0.55f, d), 0.01f, Iron); }
        Rod(s, new(-w / 2, -0.55f, d), new(w / 2, -0.55f, d), 0.013f, Iron);
    }

    /// <summary>A bulb under an iron shade on an arm.</summary>
    public static void Lamp(Shapes s)
    {
        s.Tube(Surface.Ware, [new(0, 0, 0), new(0, 0.12f, 0.1f), new(0, 0.14f, 0.28f), new(0, 0.08f, 0.36f)], [0.014f], Iron, 6);
        s.Tube(Surface.Ware, [new(0, 0.09f, 0.36f), new(0, 0.03f, 0.36f), new(0, -0.02f, 0.36f)], [0.03f, 0.09f, 0.15f], new("54605a"), 14, false, 1, 0, false);
        s.Blob(Surface.Glow, new(0, -0.01f, 0.36f), Vector3.One * 0.045f, new("ffcf90"), 0, 8, 6);
        s.Box(Surface.Ware, new(0, 0, 0.01f), new(0.1f, 0.16f, 0.02f), Iron, 0.004f);
    }

    /// <summary>What fills the corners of an opening so that its top is a pointed arch. It hangs from y = 0 and spans the given width.</summary>
    public static void Arch(Shapes s, Surface stone, float wide, float rise, float thick, float above, Color tint)
    {
        var was = s.Place;
        s.Place = was * new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), Vector3.Zero);
        foreach (int side in new[] { -1, 1 })
        {
            const int n = 12;
            var line = new List<Vector2> { new(side * wide / 2, above), new(side * wide / 2, -rise) };
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n, a = t * 1.12f;
                // Two arcs that meet at a point over the middle.
                float x = wide / 2 * (1 - (1 - Mathf.Cos(a)) / (1 - Mathf.Cos(1.12f))), y = -rise + rise * Mathf.Sin(a) / Mathf.Sin(1.12f) * 0.94f;
                line.Add(new(side * x * 0.985f, y));
            }
            line.Add(new(0, above));
            if (side < 0) line.Reverse();
            s.Plate(stone, [.. line], 0, thick, tint, 0.01f);
        }
        s.Place = was;
    }

    // ---- Roofs ----

    public static void Tank(Shapes s, int look)
    {
        if (look == 0)
        {
            foreach (float x in new[] { -0.45f, 0.45f }) foreach (float z in new[] { -0.4f, 0.4f }) { Rod(s, new(x, 0, z), new(x, 0.75f, z), 0.025f, Iron); }
            foreach (float z in new[] { -0.4f, 0.4f }) { Rod(s, new(-0.45f, 0.1f, z), new(0.45f, 0.7f, z), 0.012f, Iron, 4); s.Box(Surface.Ware, new(0, 0.76f, z), new(1.1f, 0.05f, 0.05f), Iron, 0.004f); }
            s.Dyed = true;
            s.Tube(Surface.Panel, [new(-0.75f, 1.25f, 0), new(-0.72f, 1.25f, 0), new(0.72f, 1.25f, 0), new(0.75f, 1.25f, 0)], [0.38f, 0.46f, 0.46f, 0.38f], Colors.White, 20, false, 1, 0.4f);
            s.Dyed = false;
            Rod(s, new(0, 1.7f, 0), new(0, 1.78f, 0), 0.14f, Steel, 10);
            s.Tube(Surface.Ware, [new(0.7f, 1, 0), new(0.9f, 0.9f, 0), new(0.9f, 0.05f, 0), new(1.5f, 0.04f, 0.2f)], [0.02f], Steel);
        }
        else
        {
            // Ribbed plastic, on a few blocks.
            foreach (float x in new[] { -0.35f, 0.35f }) s.Block(Surface.Render, new(x - 0.12f, 0, -0.45f), new(x + 0.12f, 0.22f, 0.45f), new("b9ad98"), 0.01f, 1);
            var path = new List<Vector3>(); var r = new List<float>();
            for (int i = 0; i <= 16; i++) { path.Add(new(0, 0.22f + i * 0.07f, 0)); r.Add(0.52f + 0.018f * (i % 2)); }
            path.Add(new(0, 1.46f, 0)); r.Add(0.35f); path.Add(new(0, 1.52f, 0)); r.Add(0.2f); path.Add(new(0, 1.6f, 0)); r.Add(0.2f);
            s.Tube(Surface.Ware, [.. path], [.. r], look == 1 ? new("2f3a40") : new("b8b2a2"), 18);
        }
    }

    public static void Dish(Shapes s)
    {
        Rod(s, Vector3.Zero, new(0, 0.75f, 0), 0.025f, Iron);
        Rod(s, new(0, 0.01f, 0), new(0, 0.05f, 0), 0.16f, Iron, 8);
        var turn = new Transform3D(new Basis(Vector3.Right, -0.75f), new(0, 0.95f, 0.05f));
        var rows = Enumerable.Range(0, 7).Select(i => Enumerable.Range(0, 19).Select(k =>
        {
            float r = 0.44f * i / 6, a = k * Mathf.Tau / 18;
            return turn * new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 1.06f, r * r * 0.9f);
        }).ToArray()).ToArray();
        s.Skin(Surface.Panel, rows, new("c9c3b4"), turn * new Vector3(0, 0, 3), 0.35f);
        Rod(s, turn * new Vector3(0, -0.42f, 0.16f), turn * new Vector3(0, 0, 0.5f), 0.01f, Iron, 4);
        Rod(s, turn * new Vector3(0, 0, 0.44f), turn * new Vector3(0, 0, 0.55f), 0.035f, new("d8d2c4"), 8);
        Rod(s, new(0, 0.7f, 0), turn * new Vector3(0, 0, 0), 0.03f, Iron);
    }

    public static void Vent(Shapes s)
    {
        s.Block(Surface.Panel, new(-0.5f, 0.1f, -0.4f), new(0.5f, 0.95f, 0.4f), new("c4bdac"), 0.02f, 0.45f);
        s.Card(Surface.Front, new(-0.38f, 0.13f, 0.405f), new(0.76f, 0, 0), new(0, 0.76f, 0), Vector3.Back, Part(4, 4, 1, 1), new("d8d2c4"));
        foreach (float x in new[] { -0.4f, 0.4f }) s.Box(Surface.Cement, new(x, 0.05f, 0), new(0.14f, 0.1f, 0.9f), Stone, 0.01f);
        s.Tube(Surface.Ware, [new(0.5f, 0.3f, 0), new(0.75f, 0.28f, 0), new(0.8f, 0.05f, 0.1f), new(1.3f, 0.03f, 0.5f)], [0.03f], Steel);
    }

    public static void Aerial(Shapes s, bool tall)
    {
        float h = tall ? 3.4f : 1.9f;
        Rod(s, Vector3.Zero, new(0, h, 0), 0.016f, Iron, 5);
        int n = tall ? 7 : 5;
        Rod(s, new(0, h * 0.94f, -0.5f), new(0, h * 0.94f, 0.5f), 0.01f, Steel, 4);
        for (int i = 0; i < n; i++) { float z = -0.45f + i * 0.9f / (n - 1), w = 0.42f - i * 0.035f; Rod(s, new(-w, h * 0.94f, z), new(w, h * 0.94f, z), 0.006f, Steel, 4); }
        if (!tall) return;
        foreach (var (x, z) in new[] { (1.2f, 0.7f), (-1.2f, 0.7f), (0, -1.3f) }) Rod(s, new(x, 0, z), new(0, h * 0.75f, 0), 0.004f, Iron, 3);
    }

    // ---- Green things ----

    /// <summary>Loose leaves inside an egg shape, thicker toward its skin.</summary>
    public static void Leaves(Shapes s, Vector3 middle, Vector3 half, int count, float size, int seed, Color tint)
    {
        var r = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            var d = new Vector3(R(r, -1, 1), R(r, -0.9f, 1), R(r, -1, 1));
            if (d.LengthSquared() > 1 || d.LengthSquared() < 0.12f) { i--; continue; }
            var at = middle + d * half;
            var way = (d + new Vector3(R(r, -0.6f, 0.6f), R(r, -0.5f, 0.7f), R(r, -0.6f, 0.6f))).Normalized();
            var side = way.Cross(new Vector3(R(r, -1, 1), R(r, -1, 1), R(r, -1, 1))).Normalized();
            float l = size * R(r, 0.6f, 1.25f), w = l * 0.3f;
            s.Leaf(at, at + way * l, side * w, (d * 0.7f + way.Cross(side) * 0.3f + Vector3.Up * 0.25f).Normalized(), tint.Darkened(R(r, 0, 0.35f) + 0.25f * (1 - d.Length())).Lerp(new("a89a58"), R(r, 0, 0.3f)), 0.35f);
        }
    }

    public static void Palm(Shapes s, int seed)
    {
        var r = new Random(seed);
        float tall = 6.3f, lean = R(r, 0.1f, 0.55f);
        var path = Enumerable.Range(0, 23).Select(i => { float t = i / 22f; return new Vector3(lean * t * t, tall * t, lean * 0.3f * Mathf.Sin(t * 3)); }).ToArray();
        s.Tube(Surface.Trunk, path, [.. path.Select((_, i) => (i == 0 ? 0.25f : 0.155f) + 0.022f * (i % 2) - i * 0.0012f + (i > 19 ? 0.05f : 0))], new("a08a6c"), 12);
        var top = path[^1];
        for (int k = 0; k < 24; k++)
        {
            // Old fronds hang, new ones stand.
            float turn = k * 2.39996f, age = k / 23f, rise = Mathf.Lerp(1.15f, -0.95f, age), length = R(r, 2, 2.6f) * (age > 0.8f ? 0.8f : 1);
            var outward = new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn));
            var dead = new Color("8f7746");
            var green = new Color("5d6a35").Lerp(new("7f7f45"), R(r, 0, 0.6f));
            var tint = age > 0.78f ? dead.Darkened(R(r, 0, 0.25f)) : green.Darkened(R(r, 0, 0.2f));
            Vector3 At(float t) => top + outward * length * (t - 0.18f * t * t) * Mathf.Cos(rise * 0.75f) + Vector3.Up * (length * (rise * 0.75f * t - 0.95f * t * t * (1.1f - 0.35f * rise)));
            var spine = Enumerable.Range(0, 9).Select(i => At(i / 8f)).ToArray();
            s.Tube(Surface.Frond, spine, [.. spine.Select((_, i) => 0.022f - i * 0.0022f)], tint.Lightened(0.15f), 4, false, 1, 0);
            const int pairs = 26;
            for (int i = 2; i < pairs; i++)
            {
                float t = i / (float)pairs;
                Vector3 p = At(t), along = (At(Mathf.Min(1, t + 0.04f)) - At(t - 0.04f)).Normalized(), side = along.Cross(Vector3.Up).Normalized(), up = side.Cross(along);
                float l = 0.55f * Mathf.Sin(Mathf.Pow(t, 0.7f) * 2.9f) + 0.1f;
                foreach (int w in new[] { -1, 1 })
                {
                    if (r.NextDouble() < 0.07 + age * 0.12) continue;
                    var tip = p + (side * w * 0.9f + along * 0.55f - Vector3.Up * R(r, 0.15f, 0.5f) + up * 0.15f).Normalized() * l * R(r, 0.85f, 1.1f);
                    s.Leaf(p, tip, along * 0.02f + up * 0.012f, (up + side * w * 0.4f).Normalized(), tint.Darkened(R(r, 0, 0.18f)), 0.25f + 0.75f * t);
                }
            }
        }
        for (int i = 0; i < 5; i++) { float a = i * 1.3f; var o = new Vector3(Mathf.Cos(a), -0.6f, Mathf.Sin(a)); for (int k = 0; k < 14; k++) s.Blob(Surface.Ware, top + o * 0.3f + new Vector3(R(r, -0.1f, 0.1f), R(r, -0.35f, 0), R(r, -0.1f, 0.1f)), Vector3.One * 0.025f, new("9a5a26"), 0, 5, 3); }
    }

    public static void Olive(Shapes s, int seed)
    {
        var r = new Random(seed);
        s.Tube(Surface.Trunk, [new(0, 0, 0), new(0.05f, 0.5f, 0.03f), new(-0.05f, 1.1f, 0.05f), new(0.05f, 1.7f, 0)], [0.27f, 0.19f, 0.17f, 0.15f], new("6e6455"), 12, false, 0.85f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.05f + R(r, -0.2f, 0.2f), d = R(r, 0.7f, 1.35f);
            Vector3 to = new(Mathf.Cos(a) * d, R(r, 2.5f, 3.5f), Mathf.Sin(a) * d), mid = new Vector3(0.05f, 1.65f, 0).Lerp(to, 0.5f) + Vector3.Up * 0.12f;
            s.Tube(Surface.Trunk, [new(0.05f, 1.6f, 0), mid, to], [0.1f, 0.06f, 0.025f], new("6e6455"), 7);
            Leaves(s, to + Vector3.Up * 0.1f, new(R(r, 0.7f, 1), R(r, 0.5f, 0.75f), R(r, 0.7f, 1)), 560, 0.105f, seed * 31 + i, new("80875e"));
        }
    }

    public static void Bush(Shapes s, int seed)
    {
        var r = new Random(seed);
        for (int i = 0; i < 3; i++) Leaves(s, new(R(r, -0.5f, 0.5f), R(r, 0.3f, 0.5f), R(r, -0.2f, 0.2f)), new(0.5f, 0.42f, 0.42f), 340, 0.11f, seed * 17 + i, new("737a48"));
        for (int i = 0; i < 8; i++) { float a = R(r, 0, 6.2f); s.Tube(Surface.Trunk, [Vector3.Zero, new(Mathf.Cos(a) * 0.4f, 0.55f, Mathf.Sin(a) * 0.3f)], [0.02f, 0.006f], new("75664f"), 4); }
    }

    public static void Tuft(Shapes s, int seed)
    {
        var r = new Random(seed);
        for (int i = 0; i < 26; i++)
        {
            float a = R(r, 0, 6.28f), h = R(r, 0.1f, 0.34f), o = R(r, 0.05f, 0.2f);
            var foot = new Vector3(Mathf.Cos(a * 3) * 0.07f, 0, Mathf.Sin(a * 3) * 0.07f);
            s.Leaf(foot, foot + new Vector3(Mathf.Cos(a) * o, h, Mathf.Sin(a) * o), new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a)) * 0.006f, Vector3.Up, new Color("a4935c").Lerp(new("7d7f48"), R(r, 0, 0.6f)), 0.35f);
        }
    }

    // ---- Streets ----

    public static void Pole(Shapes s, bool lamp)
    {
        s.Tube(Surface.Trunk, [Vector3.Zero, new(0, 3.5f, 0), new(0.02f, 7.6f, 0)], [0.14f, 0.12f, 0.095f], new("7b6a54"), 10);
        foreach (float y in new[] { 7.05f, 6.5f })
        {
            s.Box(Surface.Board, new(0, y, 0.11f), new(1.7f, 0.1f, 0.09f), new("75644e"), 0.008f, 0, true);
            foreach (float x in new[] { -0.7f, -0.3f, 0.3f, 0.7f }) s.Tube(Surface.Ware, [new(x, y + 0.05f, 0.11f), new(x, y + 0.1f, 0.11f), new(x, y + 0.13f, 0.11f), new(x, y + 0.17f, 0.11f)], [0.02f, 0.045f, 0.03f, 0.035f], new("b8b0a0"), 8);
        }
        Rod(s, new(-0.55f, 6.5f, 0.1f), new(0, 5.95f, 0.06f), 0.014f, Iron, 4); Rod(s, new(0.55f, 6.5f, 0.1f), new(0, 5.95f, 0.06f), 0.014f, Iron, 4);
        s.Block(Surface.Panel, new(-0.19f, 1.5f, 0.12f), new(0.19f, 2.1f, 0.32f), new("8d9488"), 0.012f, 0.4f);
        s.Tube(Surface.Ware, [new(0.1f, 2.1f, 0.2f), new(0.12f, 2.5f, 0.14f), new(0.11f, 6.4f, 0.1f)], [0.016f], Dark, 5);
        if (lamp) Rod(s, new(0, 5, 0), new(0, 5.3f, 1.2f), 0.03f, Iron);
    }

    /// <summary>A street lamp on a bent pipe, reaching toward +z.</summary>
    public static void StreetLamp(Shapes s)
    {
        s.Tube(Surface.Panel, [Vector3.Zero, new(0, 0.5f, 0), new(0, 0.52f, 0), new(0, 4.6f, 0), new(0, 5.1f, 0.12f), new(0, 5.35f, 0.5f), new(0, 5.4f, 1.2f)], [0.1f, 0.1f, 0.06f, 0.05f, 0.045f, 0.04f, 0.035f], new("6f7468"), 10, false, 1, 0.5f);
        s.Box(Surface.Panel, new(0, 5.4f, 1.5f), new(0.26f, 0.12f, 0.66f), new("8b8d80"), 0.03f, 0.4f);
        s.Box(Surface.Glow, new(0, 5.335f, 1.5f), new(0.18f, 0.02f, 0.5f), new("ffd9a0"), 0.004f);
    }

    public static void Barrier(Shapes s, Vector3 size)
    {
        float w = size.X / 2 - 0.01f, h = size.Y, d = size.Z / 2;
        var half = new Vector2[] { new(d, 0), new(d, 0.1f), new(d * 0.93f, 0.14f), new(d * 0.55f, 0.36f), new(d * 0.36f, h - 0.03f), new(d * 0.3f, h) };
        Vector2[] outline = [.. half, .. half.Reverse().Select(p => new Vector2(-p.X, p.Y))];
        var was = s.Place;
        s.Place = was * new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), Vector3.Zero);
        s.Plate(Surface.Cement, outline, 0, w * 2, new("bab2a2"), 0.012f);
        s.Place = was;
        foreach (float x in new[] { -w * 0.55f, w * 0.55f }) s.Tube(Surface.Ware, [new(x - 0.1f, h - 0.02f, 0), new(x - 0.09f, h + 0.06f, 0), new(x + 0.09f, h + 0.06f, 0), new(x + 0.1f, h - 0.02f, 0)], [0.009f], Iron, 5);
    }

    public static void TWall(Shapes s, Vector3 size)
    {
        float w = size.X / 2 - 0.01f, h = size.Y;
        Vector2[] outline = [new(0.55f, 0), new(0.55f, 0.12f), new(0.16f, 0.4f), new(0.13f, h - 0.15f), new(0.09f, h), new(-0.09f, h), new(-0.13f, h - 0.15f), new(-0.16f, 0.4f), new(-0.55f, 0.12f), new(-0.55f, 0)];
        s.Place = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), Vector3.Zero);
        s.Plate(Surface.Cement, outline, 0, w * 2, new("b5ad9d"), 0.015f);
        s.Place = Transform3D.Identity;
    }

    /// <summary>A wire basket lined with cloth and filled with earth.</summary>
    public static void Hesco(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        float w = size.X / 2, h = size.Y;
        s.Blob(Surface.Cloth, new(0, h / 2, 0), new(w * 0.99f, h * 0.56f, w * 0.99f), new("a8946e"), 0.72f, 20, 10);
        s.Sheet(Surface.Heap, new(-w * 0.93f, h - 0.06f, -w * 0.93f), new(w * 1.86f, 0, 0), new(0, 0, w * 1.86f), 8, 8, (u, v) => 0.14f * Mathf.Sin(u * 3.14f) * Mathf.Sin(v * 3.14f) + 0.02f * Mathf.Sin(u * 19 + seed) * Mathf.Sin(v * 17), (_, _) => new("b9a480"));
        foreach (int side in new[] { 0, 1, 2, 3 })
        {
            var b = Yaw(side * Mathf.Pi / 2);
            for (int i = 0; i <= 10; i++) s.Rod(Surface.Ware, b * new Vector3(-w + i * w / 5, 0, w * 1.005f), b * new Vector3(-w + i * w / 5, h, w * 1.005f), 0.0035f, Steel, 3);
            for (int i = 0; i <= 12; i++) s.Rod(Surface.Ware, b * new Vector3(-w, i * h / 12, w * 1.005f), b * new Vector3(w, i * h / 12, w * 1.005f), 0.0035f, Steel, 3);
        }
    }

    public static void Bags(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        bool wide = size.X > size.Z;
        float length = Mathf.Max(size.X, size.Z), thick = Mathf.Min(size.X, size.Z), tall = 0.13f;
        int rows = Mathf.RoundToInt(size.Y / tall), deep = Mathf.Max(1, Mathf.RoundToInt(thick / 0.35f)), n = Mathf.RoundToInt(length / 0.5f);
        for (int y = 0; y < rows; y++) for (int k = 0; k < deep; k++) for (int i = 0; i < n + y % 2; i++)
        {
            float u = Mathf.Clamp((i + (y % 2 == 0 ? 0.5f : 0)) * length / n, 0.2f, length - 0.2f) - length / 2, v = (k + 0.5f) * thick / deep - thick / 2;
            var at = new Vector3(wide ? u : v, (y + 0.47f) * size.Y / rows, wide ? v : u) + new Vector3(R(r, -0.03f, 0.03f), 0, R(r, -0.03f, 0.03f));
            var turn = Yaw((wide ? 0 : Mathf.Pi / 2) + R(r, -0.12f, 0.12f)) * new Basis(Vector3.Back, R(r, -0.07f, 0.07f));
            s.Blob(Surface.Cloth, at, new(length / n * 0.54f, tall * 0.64f, thick / deep * 0.55f), new Color("bda67d").Darkened(R(r, 0, 0.25f)), 0.36f, 12, 7, turn);
        }
    }

    public static void Crate(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        int nx = Mathf.Max(1, Mathf.RoundToInt(size.X / 1.05f)), nz = Mathf.Max(1, Mathf.RoundToInt(size.Z / 1.05f));
        for (int i = 0; i < nx; i++) for (int k = 0; k < nz; k++)
        {
            Vector3 a = new(-size.X / 2 + size.X * i / nx + 0.012f, 0, -size.Z / 2 + size.Z * k / nz + 0.012f), b = new(-size.X / 2 + size.X * (i + 1) / nx - 0.012f, size.Y - R(r, 0, 0.05f), -size.Z / 2 + size.Z * (k + 1) / nz - 0.012f);
            var tint = new Color("b59d78").Darkened(R(r, 0, 0.2f));
            s.Block(Surface.Board, a + Vector3.One * 0.03f, b - Vector3.One * 0.03f, tint.Darkened(0.25f), 0.004f, 0, true, R(r, 0, 1));
            float w = 0.09f;
            // Planks with gaps between them, on all sides.
            foreach (bool x in new[] { true, false }) foreach (bool far in new[] { true, false })
            {
                int n = Mathf.RoundToInt((b.Y - a.Y) / 0.17f);
                for (int y = 0; y < n; y++)
                {
                    float y0 = a.Y + (b.Y - a.Y) * y / n + 0.006f, y1 = a.Y + (b.Y - a.Y) * (y + 1) / n - 0.006f;
                    if (x) { float z = far ? a.Z + 0.008f : b.Z - 0.03f; s.Block(Surface.Board, new(a.X + 0.01f, y0, z), new(b.X - 0.01f, y1, z + 0.022f), tint.Darkened(R(r, 0, 0.18f)), 0.004f, 0, true, R(r, 0, 1)); }
                    else { float z = far ? a.X + 0.008f : b.X - 0.03f; s.Block(Surface.Board, new(z, y0, a.Z + 0.01f), new(z + 0.022f, y1, b.Z - 0.01f), tint.Darkened(R(r, 0, 0.18f)), 0.004f, 0, true, R(r, 0, 1)); }
                }
            }
            for (float z = a.Z + 0.01f; z < b.Z - 0.08f; z += 0.17f) s.Block(Surface.Board, new(a.X + 0.01f, b.Y - 0.025f, z), new(b.X - 0.01f, b.Y, Mathf.Min(z + 0.16f, b.Z - 0.01f)), tint.Darkened(R(r, 0, 0.18f)), 0.004f, 0, true, R(r, 0, 1));
            foreach (float x in new[] { a.X, b.X - w }) foreach (float z in new[] { a.Z - 0.004f, b.Z - 0.016f }) s.Block(Surface.Board, new(x, a.Y, z), new(x + w, b.Y, z + 0.02f), tint.Lightened(0.08f), 0.004f, 0, false, R(r, 0, 1));
            foreach (float z in new[] { a.Z, b.Z - w }) foreach (float x in new[] { a.X - 0.004f, b.X - 0.016f }) s.Block(Surface.Board, new(x, a.Y, z), new(x + 0.02f, b.Y, z + w), tint.Lightened(0.08f), 0.004f, 0, false, R(r, 0, 1));
        }
    }

    public static void Drum(Shapes s, Vector3 at, Basis turn)
    {
        var path = new[] { 0, 0.02f, 0.27f, 0.285f, 0.3f, 0.57f, 0.585f, 0.6f, 0.86f, 0.88f };
        var r = new[] { 0.29f, 0.3f, 0.29f, 0.302f, 0.29f, 0.29f, 0.302f, 0.29f, 0.3f, 0.29f };
        s.Tube(Surface.Panel, [.. path.Select(y => at + turn * new Vector3(0, y, 0))], r, Colors.White, 18, false, 1, 0.55f);
        Rod(s, at + turn * new Vector3(0.17f, 0.87f, 0), at + turn * new Vector3(0.17f, 0.9f, 0), 0.035f, Steel, 8);
    }

    public static void Drums(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        int nx = Mathf.Max(1, (int)(size.X / 0.6f)), nz = Mathf.Max(1, (int)(size.Z / 0.6f));
        s.Dyed = true;
        for (int i = 0; i < nx; i++) for (int k = 0; k < nz; k++) Drum(s, new(-size.X / 2 + size.X * (i + 0.5f) / nx, 0, -size.Z / 2 + size.Z * (k + 0.5f) / nz), Yaw(R(r, 0, 6)));
        s.Dyed = false;
    }

    public static void Tyre(Shapes s) => s.Tube(Surface.Ware, [.. Enumerable.Range(0, 21).Select(i => new Vector3(Mathf.Cos(i * Mathf.Tau / 20) * 0.24f, 0.1f, Mathf.Sin(i * Mathf.Tau / 20) * 0.24f))], [0.095f], new("242322"), 8, false, 1, 0, false);

    /// <summary>A slope of broken wall, with slabs, blocks and bent rods in it.</summary>
    public static void Rubble(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        float Mound(float x, float z)
        {
            float u = Mathf.Abs(x) / (size.X / 2), v = Mathf.Abs(z) / (size.Z / 2), d = Mathf.Max(u, v) * 0.7f + Mathf.Sqrt(u * u + v * v) * 0.3f;
            float h = size.Y * Mathf.Clamp(1.18f - d * 1.02f, 0, 0.97f);
            return h + Mathf.Min(h, 0.1f) * (Mathf.Sin(x * 5 + seed) * Mathf.Sin(z * 4.3f) + 0.5f * Mathf.Sin(x * 11 + z * 9)) * 0.7f;
        }
        float wx = size.X * 1.26f, wz = size.Z * 1.26f;
        s.Sheet(Surface.Heap, new(-wx / 2, -0.02f, -wz / 2), new(wx, 0, 0), new(0, 0, wz), 22, 20, (u, v) => Mound((u - 0.5f) * wx, (v - 0.5f) * wz), (_, _) => new("a59576"));
        for (int i = 0; i < 90; i++)
        {
            float x = R(r, -0.62f, 0.62f) * size.X, z = R(r, -0.62f, 0.62f) * size.Z, big = Mathf.Pow(R(r, 0, 1), 3) * 0.42f + 0.07f, y = Mound(x, z);
            var turn = new Basis(new Vector3(R(r, -1, 1), R(r, -1, 1), R(r, -1, 1)).Normalized(), R(r, 0, 3));
            int kind = r.Next(10);
            if (kind < 3) s.Box(Surface.Brick, new(x, y + 0.02f, z), new(0.21f, 0.07f, 0.1f), new Color("c4937a").Darkened(R(r, 0, 0.3f)), 0.008f, 0, false, R(r, 0, 1), turn);
            else if (kind < 5) s.Box(Surface.Render, new(x, y, z), new(big * 1.5f, big * 1.1f, 0.14f), new("d3b98e"), 0.012f, 1, false, R(r, 0, 1), turn, R(r, 0.6f, 1), R(r, 0.7f, 1));
            else s.Box(Surface.Cement, new(x, y, z), new(big * 1.6f, big * 0.55f, big), new Color("b9b09f").Darkened(R(r, 0, 0.2f)), 0.02f, 0, false, R(r, 0, 1), turn, R(r, 0.6f, 1), R(r, 0.6f, 1));
        }
        for (int i = 0; i < 9; i++)
        {
            float x = R(r, -0.35f, 0.35f) * size.X, z = R(r, -0.35f, 0.35f) * size.Z; var p = new Vector3(x, Mound(x, z) - 0.05f, z); var d = new Vector3(R(r, -0.5f, 0.5f), R(r, 0.25f, 0.6f), R(r, -0.5f, 0.5f));
            s.Tube(Surface.Ware, [p, p + d * 0.5f, p + d + new Vector3(d.Z, -0.1f, d.X) * 0.4f], [0.008f], new("6b4530"), 5);
        }
        s.Box(Surface.Board, new(0.2f, Mound(0.2f, 0.3f) + 0.03f, 0.3f), new(1.7f, 0.1f, 0.12f), new("7c6a52"), 0.006f, 0, true, 0, Yaw(0.5f) * new Basis(Vector3.Back, 0.28f));
    }

    public static void Litter(Shapes s, int look)
    {
        var r = new Random(look);
        switch (look)
        {
            case 0: for (int i = 0; i < 12; i++) s.Box(Surface.Cement, new(R(r, -0.5f, 0.5f), 0.015f, R(r, -0.5f, 0.5f)), new(R(r, 0.03f, 0.11f), R(r, 0.03f, 0.06f), R(r, 0.03f, 0.1f)), new Color("bdb29c").Darkened(R(r, 0, 0.25f)), 0.008f, 0, false, i, Yaw(i), 0.8f, 0.8f); break;
            case 1: for (int i = 0; i < 5; i++) s.Box(Surface.Ware, new(R(r, -0.6f, 0.6f), 0.006f, R(r, -0.6f, 0.6f)), new(0.21f, 0.002f, 0.29f), new Color("c9c0a8").Darkened(R(r, 0, 0.3f)), 0.0005f, 0, false, 0, Yaw(i * 1.7f)); break;
            case 2: for (int i = 0; i < 6; i++) s.Box(Surface.Brick, new(R(r, -0.4f, 0.4f), 0.035f, R(r, -0.4f, 0.4f)), new(0.21f, 0.07f, 0.1f), new Color("c4937a").Darkened(R(r, 0, 0.3f)), 0.008f, 0, false, i, Yaw(i * 1.1f)); break;
            case 3: s.Box(Surface.Slats, new(0, 0.02f, 0), new(0.6f, 0.02f, 0.45f), new("a98c62"), 0.002f, 0, false, 0, Yaw(0.4f)); s.Box(Surface.Ware, new(0.5f, 0.06f, 0.2f), new(0.24f, 0.12f, 0.16f), new("a98c62"), 0.004f); break;
            case 4: for (int i = 0; i < 4; i++) { var p = new Vector3(R(r, -0.5f, 0.5f), 0.033f, R(r, -0.5f, 0.5f)); Rod(s, p, p + new Vector3(Mathf.Cos(i * 2), 0, Mathf.Sin(i * 2)) * 0.12f, 0.033f, new Color(new[] { "9a3b2c", "b9b6ac", "4f7082", "6a6f48" }[i]).Darkened(0.15f), 8); } break;
            case 5: s.Blob(Surface.Cloth, new(0, 0.2f, 0), new(0.3f, 0.24f, 0.26f), new("2a2a2c"), 0.1f, 12, 8); s.Blob(Surface.Cloth, new(0.45f, 0.16f, 0.15f), new(0.24f, 0.19f, 0.22f), new("33302e"), 0.1f, 12, 8); s.Box(Surface.Ware, new(-0.4f, 0.14f, 0.2f), new(0.35f, 0.28f, 0.3f), new("a08358"), 0.005f, 0, false, 0, Yaw(0.3f)); break;
            case 6: Tyre(s); break;
            case 7: for (int i = 0; i < 4; i++) { s.Place = new Transform3D(Yaw(i), new(R(r, -0.03f, 0.03f), i * 0.19f, R(r, -0.03f, 0.03f))); Tyre(s); } s.Place = Transform3D.Identity; break;
            default: for (int i = 0; i < 3; i++) s.Box(Surface.Board, new(R(r, -0.2f, 0.2f), 0.015f + i * 0.022f, R(r, -0.2f, 0.2f)), new(R(r, 1, 1.9f), 0.022f, 0.12f), new("8d7b62"), 0.003f, 0, true, i, Yaw(i * 0.5f)); break;
        }
    }

    public static void Skip(Shapes s, Vector3 size)
    {
        float w = size.X / 2, d = size.Z / 2, h = size.Y;
        void P(Vector3 a, Vector3 b) => s.Block(Surface.Panel, a.Min(b), a.Max(b), new("5b7486"), 0.012f, 0.7f);
        P(new(-w, 0.1f, -d), new(w, h, -d + 0.05f)); P(new(-w, 0.1f, d - 0.05f), new(w, h, d)); P(new(-w, 0.1f, -d), new(-w + 0.05f, h, d)); P(new(w - 0.05f, 0.1f, -d), new(w, h, d));
        for (int i = 0; i < 4; i++) foreach (float z in new[] { -d - 0.03f, d - 0.03f }) { float x = -w + 0.1f + i * (w * 2 - 0.3f) / 3; P(new(x, 0.1f, z), new(x + 0.1f, h - 0.1f, z + 0.06f)); }
        foreach (float z in new[] { -d - 0.05f, d - 0.03f }) P(new(-w - 0.04f, h - 0.1f, z), new(w + 0.04f, h, z + 0.08f));
        s.Sheet(Surface.Junk, new(-w + 0.05f, h - 0.35f, -d + 0.05f), new(w * 2 - 0.1f, 0, 0), new(0, 0, d * 2 - 0.1f), 12, 12, (u, v) => 0.25f * Mathf.Sin(u * 3.1f) * Mathf.Sin(v * 3.1f) + 0.05f * Mathf.Sin(u * 21) * Mathf.Sin(v * 17), (_, _) => Colors.White);
    }

    public static void Well(Shapes s, Vector3 size)
    {
        float r = size.X / 2;
        s.Tube(Surface.Khan, [new(0, 0, 0), new(0, size.Y - 0.1f, 0), new(0, size.Y - 0.1f, 0), new(0, size.Y, 0), new(0, size.Y, 0), new(0, size.Y, 0), new(0, size.Y - 0.25f, 0)], [r, r, r + 0.06f, r + 0.06f, r * 0.72f, r * 0.72f, r * 0.72f], new("c9b28c"), 24, false, 1, 0, false);
        Rod(s, new(0, size.Y - 0.26f, 0), new(0, size.Y - 0.25f, 0), r * 0.73f, new("12100e"), 20);
        foreach (float x in new[] { -r + 0.1f, r - 0.1f }) s.Box(Surface.Board, new(x, 1.1f, 0), new(0.12f, 2.2f, 0.12f), Timber, 0.01f);
        s.Box(Surface.Board, new(0, 2.15f, 0), new(size.X + 0.3f, 0.12f, 0.12f), Timber, 0.01f, 0, true);
        Rod(s, new(0, 2.1f, 0), new(0, size.Y + 0.35f, 0), 0.01f, new("a08f6c"), 5);
        s.Tube(Surface.Panel, [new(0, size.Y + 0.05f, 0), new(0, size.Y + 0.33f, 0)], [0.1f, 0.14f], Steel, 12, false, 1, 0.5f);
    }

    public static void Pump(Shapes s, Vector3 size)
    {
        float w = size.X / 2 - 0.03f, d = size.Z / 2 - 0.02f, h = size.Y;
        s.Block(Surface.Panel, new(-w, 0, -d), new(w, h - 0.35f, d), new("b5533f"), 0.03f, 0.5f);
        s.Block(Surface.Panel, new(-w, h - 0.34f, -d), new(w, h, d), new("d8cfb8"), 0.03f, 0.35f);
        foreach (int side in new[] { -1, 1 })
        {
            s.Box(Surface.Ware, new(0, h * 0.62f, side * (d + 0.005f)), new(w * 1.5f, 0.36f, 0.02f), Dark, 0.006f);
            for (int i = 0; i < 3; i++) s.Box(Surface.Ware, new(0, h * 0.62f + (i - 1) * 0.1f, side * (d + 0.017f)), new(w * 1.1f, 0.07f, 0.01f), new("d5cfb8"), 0.003f);
            s.Box(Surface.Ware, new(w + 0.03f, h * 0.45f, side * 0.1f), new(0.06f, 0.3f, 0.09f), Dark, 0.01f);
            s.Tube(Surface.Ware, [new(w, h * 0.55f, side * 0.1f), new(w + 0.14f, h * 0.35f, side * 0.14f), new(w + 0.16f, 0.12f, side * 0.18f), new(w + 0.1f, 0.06f, side * 0.1f), new(w, 0.25f, side * 0.05f)], [0.017f], Dark, 6);
        }
    }

    // ---- Inside ----

    public static void Table(Shapes s, Vector3 size, bool desk)
    {
        float w = size.X / 2, d = size.Z / 2, h = size.Y;
        var c = desk ? new Color("a68a62") : new Color("7f6040");
        s.Block(Surface.Board, new(-w, h - 0.045f, -d), new(w, h, d), c, 0.006f, 0, size.X > size.Z);
        foreach (float x in new[] { -w + 0.04f, w - 0.1f }) foreach (float z in new[] { -d + 0.04f, d - 0.1f })
            if (desk) Rod(s, new(x + 0.03f, 0, z + 0.03f), new(x + 0.03f, h - 0.04f, z + 0.03f), 0.016f, Iron); else s.Block(Surface.Board, new(x, 0, z), new(x + 0.06f, h - 0.04f, z + 0.06f), c.Darkened(0.1f), 0.005f);
        if (!desk) { s.Block(Surface.Board, new(-w + 0.06f, h - 0.14f, -d + 0.05f), new(w - 0.06f, h - 0.04f, -d + 0.075f), c, 0.003f, 0, true); s.Block(Surface.Board, new(-w + 0.06f, h - 0.14f, d - 0.075f), new(w - 0.06f, h - 0.04f, d - 0.05f), c, 0.003f, 0, true); }
        s.Tube(Surface.Ware, [new(0.2f, h, 0.05f), new(0.2f, h + 0.07f, 0.05f), new(0.2f, h + 0.13f, 0.05f), new(0.2f, h + 0.2f, 0.05f)], [0.06f, 0.08f, 0.04f, 0.045f], new("6f8f92"), 10);
        for (int i = 0; i < 3; i++) s.Box(Surface.Ware, new(-0.25f + i * 0.03f, h + 0.004f + i * 0.003f, -0.03f), new(0.21f, 0.003f, 0.29f), new Color("d5ccb4").Darkened(i * 0.06f), 0.0005f, 0, false, 0, Yaw(i * 0.7f));
    }

    public static void Bed(Shapes s, Vector3 size, int seed)
    {
        bool wide = size.X > size.Z;
        float l = Mathf.Max(size.X, size.Z), w = Mathf.Min(size.X, size.Z);
        s.Place = new Transform3D(Yaw(wide ? Mathf.Pi / 2 : 0), Vector3.Zero);
        foreach (float z in new[] { -l / 2, l / 2 - 0.04f })
        {
            foreach (float x in new[] { -w / 2 + 0.03f, w / 2 - 0.03f }) Rod(s, new(x, 0, z + 0.02f), new(x, z < 0 ? 0.95f : 0.65f, z + 0.02f), 0.018f, new("6f7a74"));
            for (int i = 0; i < 2; i++) Rod(s, new(-w / 2 + 0.03f, (z < 0 ? 0.92f : 0.62f) - i * 0.2f, z + 0.02f), new(w / 2 - 0.03f, (z < 0 ? 0.92f : 0.62f) - i * 0.2f, z + 0.02f), 0.012f, new("6f7a74"));
        }
        s.Block(Surface.Cloth, new(-w / 2 + 0.03f, 0.28f, -l / 2 + 0.05f), new(w / 2 - 0.03f, 0.46f, l / 2 - 0.05f), new("c9bda6"), 0.04f);
        s.Dyed = true;
        s.Sheet(Surface.Sail, new(-w / 2 - 0.02f, 0.47f, -l * 0.2f), new(w + 0.04f, 0, 0), new(0, 0, l * 0.66f), 16, 16, (u, v) => 0.03f * Mathf.Sin(u * 9 + v * 7 + seed) * Mathf.Sin(v * 11) - 0.2f * Mathf.Pow(Mathf.Abs(u - 0.5f) * 2, 12) + 0.015f, (_, _) => Colors.White);
        s.Dyed = false;
        s.Blob(Surface.Cloth, new(0.05f, 0.52f, -l / 2 + 0.3f), new(w * 0.32f, 0.08f, 0.2f), new("d5ccba"), 0.35f, 14, 8, Yaw(0.15f));
        s.Place = Transform3D.Identity;
    }

    public static void Cupboard(Shapes s, Vector3 size, bool shelf, int seed)
    {
        var r = new Random(seed);
        float w = size.X / 2, d = size.Z / 2, h = size.Y;
        bool wide = size.X > size.Z;
        var c = shelf ? new Color("a88f6a") : new[] { new Color("6e4c31"), new Color("8a7352"), new Color("5d6f68") }[seed % 3];
        if (!shelf)
        {
            s.Block(Surface.Board, new(-w, 0, -d), new(w, h, d), c, 0.008f);
            s.Block(Surface.Board, new(-w - 0.02f, h - 0.06f, -d - 0.02f), new(w + 0.02f, h, d + 0.02f), c.Darkened(0.1f), 0.008f, 0, true);
            foreach (int side in new[] { -1, 1 }) foreach (float u in new[] { -0.5f, 0.5f })
            {
                // Doors on both long sides, since either may face the room.
                var size2 = wide ? new Vector3(w * 0.92f, h * 0.86f, 0.02f) : new(0.02f, h * 0.86f, d * 0.92f);
                var at = wide ? new Vector3(u * w, h * 0.48f, side * (d + 0.005f)) : new(side * (w + 0.005f), h * 0.48f, u * d);
                s.Box(Surface.Board, at, size2, c.Lightened(0.06f), 0.006f, 0, false, u);
                s.Box(Surface.Board, at, (wide ? new Vector3(size2.X - 0.16f, size2.Y - 0.2f, 0.03f) : new(0.03f, size2.Y - 0.2f, size2.Z - 0.16f)), c.Darkened(0.06f), 0.008f, 0, false, u + 2);
                s.Blob(Surface.Ware, at + (wide ? new Vector3(-u * w * 0.8f, 0, side * 0.025f) : new(side * 0.025f, 0, -u * d * 0.8f)), Vector3.One * 0.018f, new("a08b58"), 0, 6, 5);
            }
            return;
        }
        foreach (float x in new[] { -w, w - 0.04f }) foreach (float z in new[] { -d, d - 0.04f }) s.Block(Surface.Board, new(x, 0, z), new(x + 0.04f, h, z + 0.04f), c, 0.004f);
        for (int i = 0; i < 5; i++)
        {
            float y = 0.1f + i * (h - 0.14f) / 4;
            s.Block(Surface.Board, new(-w, y, -d), new(w, y + 0.03f, d), c, 0.004f, 0, wide, i);
            if (i == 4) break;
            for (float u = -(wide ? w : d) + 0.15f; u < (wide ? w : d) - 0.12f; u += 0.24f)
            {
                if (r.NextDouble() < 0.35) continue;
                var p = wide ? new Vector3(u, y + 0.03f, R(r, -d * 0.4f, d * 0.4f)) : new(R(r, -w * 0.4f, w * 0.4f), y + 0.03f, u);
                var tint = new Color(new[] { "b56a3c", "d8cfb4", "56777c", "8a9a5a", "c49a4a", "7a4030", "9a9488" }[r.Next(7)]);
                if (r.NextDouble() < 0.5) { float k = R(r, 0.05f, 0.09f), t = R(r, 0.14f, 0.26f); s.Tube(Surface.Ware, [p, p + Vector3.Up * t * 0.8f, p + Vector3.Up * t], [k, k, k * 0.6f], tint, 8); }
                else s.Box(Surface.Ware, p + Vector3.Up * 0.1f, new(R(r, 0.12f, 0.2f), 0.2f, R(r, 0.1f, 0.2f)), tint, 0.004f, 0, false, 0, Yaw(R(r, -0.3f, 0.3f)));
            }
        }
    }

    public static void Sofa(Shapes s, Vector3 size)
    {
        bool wide = size.X > size.Z;
        float l = Mathf.Max(size.X, size.Z) / 2, d = Mathf.Min(size.X, size.Z) / 2;
        s.Place = new Transform3D(Yaw(wide ? 0 : Mathf.Pi / 2), Vector3.Zero);
        s.Dyed = true;
        s.Box(Surface.Cloth, new(0, 0.2f, 0), new(l * 2 - 0.06f, 0.3f, d * 2 - 0.06f), Colors.White, 0.04f);
        foreach (float x in new[] { -l / 2 + 0.06f, l / 2 - 0.06f }) s.Blob(Surface.Cloth, new(x, 0.42f, 0.06f), new(l / 2 - 0.07f, 0.11f, d - 0.12f), Colors.White, 0.6f, 16, 8);
        s.Blob(Surface.Cloth, new(0, 0.56f, -d + 0.14f), new(l - 0.03f, 0.27f, 0.13f), Colors.White, 0.6f, 20, 8);
        foreach (float x in new[] { -l + 0.12f, l - 0.12f }) s.Blob(Surface.Cloth, new(x, 0.38f, 0), new(0.12f, 0.24f, d - 0.03f), Colors.White, 0.55f, 12, 8);
        s.Dyed = false;
        s.Place = Transform3D.Identity;
    }

    public static void Counter(Shapes s, Vector3 size, bool steel)
    {
        float w = size.X / 2, d = size.Z / 2, h = size.Y;
        if (steel) { s.Block(Surface.Panel, new(-w, 0, -d), new(w, h, d), new("7d8a86"), 0.02f, 0.5f); return; }
        s.Block(Surface.Board, new(-w + 0.04f, 0, -d + 0.04f), new(w - 0.04f, h - 0.05f, d - 0.04f), new("8a6e4e"), 0.008f);
        s.Block(Surface.Board, new(-w, h - 0.05f, -d), new(w, h, d), new("a98b62"), 0.012f, 0, size.X > size.Z);
        s.Box(Surface.Panel, new(w * 0.3f, h + 0.1f, 0), new(0.3f, 0.2f, 0.28f), new("77746a"), 0.02f, 0.3f);
        for (int i = 0; i < 4; i++) s.Tube(Surface.Ware, [new(-w * 0.7f + i * 0.14f * Mathf.Min(1, w), h, 0), new(-w * 0.7f + i * 0.14f * Mathf.Min(1, w), h + 0.14f, 0)], [0.045f, 0.045f], new(new[] { "c9a24e", "9a4a32", "d8cfb4", "5d7a6a" }[i]), 9);
    }

    public static void Stall(Shapes s, Vector3 size, int seed)
    {
        var r = new Random(seed);
        bool wide = size.X > size.Z;
        float l = Mathf.Max(size.X, size.Z), d = Mathf.Min(size.X, size.Z), h = size.Y;
        s.Place = new Transform3D(Yaw(wide ? 0 : Mathf.Pi / 2), Vector3.Zero);
        s.Block(Surface.Board, new(-l / 2, h - 0.05f, -d / 2), new(l / 2, h, d / 2), new("a58a64"), 0.008f, 0, true);
        foreach (float x in new[] { -l / 2 + 0.05f, 0, l / 2 - 0.12f }) foreach (float z in new[] { -d / 2 + 0.05f, d / 2 - 0.12f }) s.Block(Surface.Board, new(x, 0, z), new(x + 0.07f, h - 0.05f, z + 0.07f), new("7f6a4e"), 0.006f);
        s.Block(Surface.Board, new(-l / 2 + 0.05f, 0.2f, -d / 2 + 0.06f), new(l / 2 - 0.05f, 0.23f, d / 2 - 0.06f), new("7f6a4e"), 0.006f, 0, true);
        foreach (float x in new[] { -l / 2 + 0.03f, l / 2 - 0.03f }) foreach (float z in new[] { -d / 2 + 0.03f, d / 2 - 0.03f }) Rod(s, new(x, h, z), new(x, z < 0 ? 2.45f : 2.2f, z), 0.022f, new("7f6a4e"));
        s.Dyed = true;
        int n = 10;
        for (int i = 0; i < n; i++)
        {
            float u0 = i / (float)n; var c = i % 2 == 0 ? Colors.White : new Color("e6dcc6");
            s.Sheet(Surface.Sail, new(-l / 2 - 0.12f + (l + 0.24f) * u0, 2.46f, -d / 2 - 0.1f), new((l + 0.24f) / n, 0, 0), new(0, -0.26f, d + 0.35f), 2, 8, (u, v) => -0.08f * Mathf.Sin(v * 3.1f) * (0.6f + 0.4f * Mathf.Sin((u0 + u / n) * 3.1f)), (_, _) => c, 0.12f);
            s.Card(Surface.Sail, new(-l / 2 - 0.12f + (l + 0.24f) * u0, 2.02f, d / 2 + 0.25f), new((l + 0.24f) / n, 0, 0), new(0, 0.18f, 0), Vector3.Back, new(2, 0, 0, 0), c, 0.25f);
        }
        // Cloth down the front.
        s.Skin(Surface.Sail, [.. Enumerable.Range(0, 25).Select(i => Enumerable.Range(0, 5).Select(k => new Vector3(-l / 2 + i * l / 24, h - 0.03f - k * 0.17f, d / 2 + 0.02f + 0.014f * k * Mathf.Sin(i * 1.4f))).ToArray())], new("e9dfca"), new(0, 0.5f, 0), 0.06f);
        s.Dyed = false;
        string[] goods = ["d9822f", "a83226", "6d8a3a", "cfa63c", "5a3658", "b56a3c"];
        for (int i = 0; i < 4; i++)
        {
            float w = l / 4, x = -l / 2 + w * (i + 0.5f);
            if (r.NextDouble() < 0.2) continue;
            var g = new Color(goods[r.Next(goods.Length)]);
            if (r.NextDouble() < 0.35)
            {
                // A sack of spice, rolled open.
                s.Tube(Surface.Cloth, [new(x, h, 0), new(x, h + 0.16f, 0), new(x, h + 0.2f, 0)], [0.22f, 0.25f, 0.21f], new("b8a27c"), 14, false, 1, 0, false);
                s.Tube(Surface.Cloth, [new(x, h + 0.16f, 0), new(x, h + 0.22f, 0), new(x, h + 0.32f, 0)], [0.21f, 0.15f, 0.01f], g, 14);
                continue;
            }
            foreach (int side in new[] { -1, 1 })
            {
                s.Box(Surface.Board, new(x + side * (w / 2 - 0.04f), h + 0.07f, 0), new(0.02f, 0.14f, d * 0.8f), new("b59a70"), 0.003f);
                s.Box(Surface.Board, new(x, h + 0.07f, side * d * 0.4f), new(w - 0.08f, 0.14f, 0.02f), new("b59a70"), 0.003f, 0, true);
            }
            for (int a = 0; a < 5; a++) for (int b = 0; b < 7; b++)
                s.Blob(Surface.Ware, new(x + (a - 2) * (w - 0.16f) / 5 + R(r, -0.01f, 0.01f), h + 0.1f + R(r, 0, 0.05f), (b - 3) * d * 0.11f), Vector3.One * R(r, 0.045f, 0.06f), g.Darkened(R(r, 0, 0.3f)), 0, 7, 5);
        }
        s.Place = Transform3D.Identity;
    }
}
