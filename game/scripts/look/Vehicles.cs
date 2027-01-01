using Godot;

namespace Resurgency.Game;

/// <summary>Cars, vans and buses that fill a given box, with their nose toward +z. Burnt ones have lost their glass, tyres and paint.</summary>
public static class Vehicles
{
    static readonly Color Dark = new("1b1a1a"), Glass = new("1f2a2c"), Chrome = new("9a968a"), Ash = new("6a5c50");

    static void Wheel(Shapes s, float x, float y, float z, float r, bool burnt, bool flat = false)
    {
        float side = Mathf.Sign(x), wide = 0.17f;
        Vector3 At(float u) => new(x - side * u, y - (flat ? 0.05f : 0), z);
        if (!burnt) s.Tube(Surface.Ware, [At(wide), At(wide), At(0.02f), At(0), At(0)], [r * 0.7f, r, r, r * 0.9f, r * 0.62f], new("232221"), 28);
        s.Tube(Surface.Panel, [At(wide - 0.02f), At(0.03f), At(-0.005f), At(0.02f), At(0.01f)], [r * 0.62f, r * 0.64f, r * 0.6f, r * 0.45f, 0.05f], burnt ? Ash : Chrome, 16, false, 1, burnt ? 1 : 0.3f);
    }

    /// <summary>Half a cross-section, from the sill up to the middle, mirrored to the other side.</summary>
    static Vector3[] Ring(float z, params (float X, float Y)[] half) =>
        [.. half.Select(p => new Vector3(-p.X, p.Y, z)), .. half.Reverse().Skip(1).Select(p => new Vector3(p.X, p.Y, z))];

    public static void Car(Shapes s, Vector3 size, bool burnt, int seed)
    {
        float w = size.X / 2, l = size.Z / 2, h = size.Y, r = 0.3f;
        bool estate = seed % 3 == 1;
        float wear = burnt ? 1 : 0.34f;
        s.Dyed = true;
        // The lower body: bonnet, doors and boot in one skin.
        float low = burnt ? 0.14f : 0.24f, belt = h * 0.61f;
        (float Z, float W, float Top, float Drop)[] plan = [(l - 0.02f, 0.9f, belt - 0.2f, 0.03f), (l - 0.06f, 0.95f, belt - 0.13f, 0.02f), (l - 0.5f, 0.985f, belt - 0.085f, 0.015f), (l * 0.42f, 1, belt - 0.02f, 0.01f), (0, 1, belt, 0.01f), (-l * 0.45f, 1, belt, 0.01f), (-l + 0.5f, 0.985f, belt - 0.03f, 0.015f), (-l + 0.07f, 0.95f, belt - 0.05f, 0.02f), (-l + 0.02f, 0.91f, belt - 0.12f, 0.03f)];
        s.Skin(Surface.Panel, [.. plan.Select(p => { float x = w * p.W; return Ring(p.Z, (x * 0.9f, low), (x * 0.965f, low + 0.07f), (x * 0.985f, low + 0.24f), (x, belt * 0.72f), (x * 0.985f, belt * 0.74f), (x * 0.975f, p.Top - 0.05f), (x * 0.93f, p.Top - 0.006f), (x * 0.9f, p.Top), (x * 0.55f, p.Top + p.Drop), (0, p.Top + p.Drop * 1.4f)); })], Colors.White, new(0, belt * 0.6f, 0), wear);
        // Ends.
        foreach (int e in new[] { -1, 1 })
        {
            float z = e * (l - 0.02f);
            s.Box(Surface.Panel, new(0, (low + belt - 0.15f) / 2, z - e * 0.03f), new(w * 1.8f, belt - 0.17f - low, 0.06f), Colors.White, 0.02f, wear);
        }
        // The cabin.
        float top = h - 0.015f, f0 = l * 0.36f, f1 = l * 0.06f, b1 = estate ? -l * 0.78f : -l * 0.42f, b0 = estate ? -l * 0.94f : -l * 0.7f;
        Vector3[] Slice(float z, float y, float ww) => Ring(z, (w * ww, belt - 0.02f), (Mathf.Lerp(w * ww, w * 0.76f, Mathf.Max(0, (y - 0.05f - belt) / (top - belt))), Mathf.Max(belt - 0.015f, y - 0.05f)), (Mathf.Lerp(w * ww, w * 0.7f, (y - belt) / (top - belt)), y - 0.01f), (w * 0.4f, y + 0.008f), (0, y + 0.012f));
        s.Skin(Surface.Panel, [Slice(f0, belt, 0.93f), Slice(f1, top - 0.02f, 0.935f), Slice(f1 - 0.06f, top, 0.94f), Slice((f1 + b1) / 2, top, 0.94f), Slice(b1 + 0.05f, top - 0.005f, 0.94f), Slice(b1, top - 0.02f, 0.935f), Slice(b0, belt, 0.93f)], Colors.White, new(0, belt, 0), wear);
        s.Dyed = false;
        // Windows: glass, or black holes where it has burnt out.
        var pane = burnt ? new Color("0c0a09") : Glass;
        var glass = burnt ? Surface.Ware : Surface.Screen;
        float ty = top - 0.07f, by = belt + 0.02f, off = 0.012f;
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var n = (b - a).Cross(d - a).Normalized(); if (n.Dot((a + c) / 2 - new Vector3(0, belt, 0)) < 0) n = -n;
            s.Skin(glass, [[a + n * off, d + n * off], [b + n * off, c + n * off]], pane, (a + c) / 2 - n * 3);
        }
        Quad(new(-w * 0.82f, by, f0 - 0.03f), new(w * 0.82f, by, f0 - 0.03f), new(w * 0.66f, ty + 0.01f, f1 + 0.05f), new(-w * 0.66f, ty + 0.01f, f1 + 0.05f));
        Quad(new(-w * 0.82f, by, b0 + 0.03f), new(w * 0.82f, by, b0 + 0.03f), new(w * 0.66f, ty + 0.01f, b1 - 0.05f), new(-w * 0.66f, ty + 0.01f, b1 - 0.05f));
        float mid = (f1 + b1) / 2 + 0.08f;
        foreach (int side in new[] { -1, 1 })
        {
            float X(float y) => side * Mathf.Lerp(w * 0.935f, w * 0.765f, (y - belt) / (top - 0.05f - belt));
            Quad(new(X(by), by, f0 - 0.2f), new(X(by), by, mid + 0.04f), new(X(ty), ty, mid + 0.04f), new(X(ty), ty, f1 - 0.03f));
            Quad(new(X(by), by, mid - 0.04f), new(X(by), by, b0 + 0.18f), new(X(ty), ty, b1 + 0.03f), new(X(ty), ty, mid - 0.04f));
            // Door seams, handles, sill and mirror.
            foreach (float z in new[] { f0 - 0.1f, mid, b0 + 0.22f }) s.Box(Surface.Ware, new(side * w * 0.984f, belt * 0.68f, z), new(0.012f, belt * 0.62f, 0.008f), Dark, 0.001f);
            foreach (float z in new[] { mid + 0.16f, b0 + 0.42f }) s.Box(Surface.Ware, new(side * (w * 0.985f + 0.008f), belt - 0.11f, z), new(0.02f, 0.025f, 0.13f), Chrome, 0.005f);
            s.Box(Surface.Ware, new(side * w * 0.995f, belt * 0.73f, 0), new(0.016f, 0.03f, l * 1.75f), burnt ? Ash : Chrome.Darkened(0.2f), 0.004f);
            if (!burnt) s.Blob(Surface.Ware, new(side * (w + 0.02f), belt + 0.1f, f0 - 0.3f), new(0.07f, 0.06f, 0.04f), Dark, 0.4f, 10, 6);
            // Wheels in dark arches.
            foreach (float z in new[] { l * 0.62f, -l * 0.6f })
            {
                s.Tube(Surface.Ware, [new(side * (w - 0.24f), r + 0.03f, z), new(side * (w * 0.987f + 0.006f), r + 0.03f, z)], [0.35f], Dark, 28);
                Wheel(s, side * (w - 0.005f), burnt ? r * 0.55f : r, z, r, burnt, (seed + (z > 0 ? 1 : 0) + side) % 3 == 0);
            }
        }
        foreach (int e in new[] { -1, 1 })
        {
            float z = e * l;
            s.Box(Surface.Ware, new(0, low + 0.14f, z - e * 0.02f), new(w * 1.9f, 0.13f, 0.1f), burnt ? Ash : e > 0 ? Chrome : Chrome.Darkened(0.1f), 0.03f);
            if (burnt) { s.Box(Surface.Ware, new(0, belt - 0.27f, z - e * 0.012f), new(w * 1.5f, 0.15f, 0.02f), Dark, 0.005f); continue; }
            s.Box(Surface.Ware, new(0, belt - 0.27f, z - e * 0.012f), new(w * 1.06f, 0.14f, 0.02f), Dark, 0.005f);
            for (int i = 0; i < 4 && e > 0; i++) s.Box(Surface.Ware, new(0, belt - 0.325f + i * 0.035f, z), new(w * 1.04f, 0.01f, 0.012f), Chrome, 0.002f);
            foreach (int side in new[] { -1, 1 })
                if (e > 0) { s.Blob(Surface.Screen, new(side * w * 0.72f, belt - 0.27f, z - 0.02f), new(0.095f, 0.085f, 0.04f), new("d9d6c6"), 0.1f, 14, 7); s.Tube(Surface.Ware, [new(side * w * 0.72f, belt - 0.27f, z - 0.05f), new(side * w * 0.72f, belt - 0.27f, z)], [0.11f], Chrome, 16); }
                else s.Box(Surface.Screen, new(side * w * 0.74f, belt - 0.24f, z + 0.01f), new(0.25f, 0.12f, 0.03f), new("7a1d16"), 0.01f);
            s.Box(Surface.Ware, new(0, low + 0.16f, z + e * 0.035f), new(0.42f, 0.1f, 0.01f), new("d3cba9"), 0.002f);
        }
        if (burnt) s.Box(Surface.Panel, new(0.05f, belt + 0.06f, l * 0.67f), new(w * 1.55f, 0.03f, l * 0.5f), new("8a5a40"), 0.01f, 1, false, 0, new Basis(Vector3.Right, 0.16f) * new Basis(Vector3.Back, 0.07f));
        if (!burnt && seed % 2 == 0)
        {
            // Luggage roped to a rack.
            foreach (float z in new[] { 0f, -l * 0.3f }) s.Box(Surface.Ware, new(0, h + 0.02f, z), new(w * 1.5f, 0.025f, 0.03f), Dark, 0.004f);
            s.Blob(Surface.Cloth, new(-0.1f, h + 0.17f, -l * 0.15f), new(0.5f, 0.16f, 0.42f), new("7d7358"), 0.5f, 14, 8);
            s.Box(Surface.Ware, new(0.42f, h + 0.13f, -l * 0.12f), new(0.3f, 0.2f, 0.55f), new("7a4b31"), 0.02f);
        }
    }

    public static void Van(Shapes s, Vector3 size)
    {
        float w = size.X / 2, l = size.Z / 2, h = size.Y, r = 0.33f, belt = h * 0.55f;
        s.Dyed = true;
        Vector3[] Slice(float z, float top, float ww) => Ring(z, (w * ww * 0.93f, 0.28f), (w * ww * 0.985f, 0.36f), (w * ww, belt * 0.7f), (w * ww, belt), (w * ww * 0.94f, Mathf.Max(belt, top - 0.12f)), (w * ww * 0.86f, Mathf.Max(belt, top - 0.02f)), (w * 0.4f, top), (0, top + 0.01f));
        s.Skin(Surface.Panel, [Slice(l - 0.02f, belt - 0.16f, 0.93f), Slice(l - 0.1f, belt - 0.04f, 0.97f), Slice(l - 0.36f, belt + 0.05f, 0.99f), Slice(l - 1.0f, h - 0.05f, 1), Slice(l - 1.15f, h - 0.02f, 1), Slice(-l + 0.15f, h - 0.02f, 1), Slice(-l + 0.03f, h - 0.1f, 0.985f)], Colors.White, new(0, h / 2, 0), 0.36f);
        s.Box(Surface.Panel, new(0, h * 0.53f, -l + 0.035f), new(w * 1.92f, h * 0.8f, 0.04f), Colors.White, 0.03f, 0.4f);
        s.Box(Surface.Panel, new(0, belt * 0.6f, l - 0.05f), new(w * 1.82f, belt * 0.62f, 0.06f), Colors.White, 0.03f, 0.36f);
        s.Dyed = false;
        void Pane(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) => s.Skin(Surface.Screen, [[a + n * 0.015f, d + n * 0.015f], [b + n * 0.015f, c + n * 0.015f]], Glass, (a + c) / 2 - n * 3);
        Pane(new(-w * 0.86f, belt + 0.1f, l - 0.4f), new(w * 0.86f, belt + 0.1f, l - 0.4f), new(w * 0.8f, h - 0.14f, l - 0.96f), new(-w * 0.8f, h - 0.14f, l - 0.96f), new Vector3(0, 0.6f, 0.8f));
        foreach (int side in new[] { -1, 1 })
        {
            float x0 = side * w, x1 = side * w * 0.955f;
            Pane(new(x0, belt + 0.06f, l - 0.72f), new(x0, belt + 0.06f, l - 1.6f), new(x1, h - 0.2f, l - 1.6f), new(x1, h - 0.2f, l - 1.1f), new(side, 0, 0));
            foreach (float z in new[] { l - 1.68f, l - 0.55f, -0.3f }) s.Box(Surface.Ware, new(side * (w + 0.001f), h * 0.46f, z), new(0.01f, h * 0.56f, 0.01f), Dark, 0.001f);
            s.Box(Surface.Ware, new(side * (w + 0.01f), belt - 0.15f, l - 1.5f), new(0.02f, 0.03f, 0.15f), Dark, 0.004f);
            s.Box(Surface.Ware, new(side * (w + 0.01f), belt * 0.62f, 0), new(0.02f, 0.06f, l * 1.8f), Dark, 0.006f);
            s.Box(Surface.Ware, new(side * (w + 0.06f), belt + 0.2f, l - 0.75f), new(0.1f, 0.24f, 0.05f), Dark, 0.02f);
            foreach (float z in new[] { l * 0.66f, -l * 0.58f }) { s.Tube(Surface.Ware, [new(side * (w - 0.25f), r + 0.04f, z), new(side * (w + 0.004f), r + 0.04f, z)], [0.41f], Dark, 20); Wheel(s, side * (w + 0.005f), r, z, r, false); }
            s.Blob(Surface.Screen, new(side * w * 0.73f, belt * 0.68f, l - 0.02f), new(0.11f, 0.1f, 0.04f), new("d9d6c6"), 0.1f, 14, 7);
            s.Box(Surface.Screen, new(side * w * 0.86f, belt * 0.8f, -l + 0.005f), new(0.12f, 0.3f, 0.03f), new("7a1d16"), 0.01f);
            Pane(new(side * 0.06f, belt + 0.1f, -l + 0.01f), new(side * w * 0.82f, belt + 0.1f, -l + 0.01f), new(side * w * 0.8f, h - 0.25f, -l + 0.01f), new(side * 0.06f, h - 0.25f, -l + 0.01f), Vector3.Forward);
        }
        foreach (int e in new[] { -1, 1 }) s.Box(Surface.Ware, new(0, 0.36f, e * (l - 0.01f)), new(w * 1.96f, 0.17f, 0.12f), Dark, 0.03f);
        s.Box(Surface.Ware, new(0, belt * 0.68f, l - 0.012f), new(w, 0.16f, 0.02f), Dark, 0.005f);
    }

    public static void Bus(Shapes s, Vector3 size, bool burnt)
    {
        float w = size.X / 2, l = size.Z / 2, h = size.Y, r = 0.46f, belt = h * 0.47f, low = 0.34f;
        float wear = burnt ? 1 : 0.42f;
        s.Dyed = true;
        Vector3[] Lower(float z, float ww) => Ring(z, (w * ww * 0.97f, low), (w * ww, low + 0.1f), (w * ww, belt), (w * 0.5f, belt), (0, belt));
        s.Skin(Surface.Panel, [Lower(l - 0.01f, 0.94f), Lower(l - 0.14f, 1), Lower(-l + 0.14f, 1), Lower(-l + 0.01f, 0.94f)], Colors.White, new(0, belt * 0.7f, 0), wear);
        foreach (int e in new[] { -1, 1 }) s.Box(Surface.Panel, new(0, (low + belt) / 2, e * (l - 0.03f)), new(w * 1.88f, belt - low, 0.05f), Colors.White, 0.015f, wear);
        Vector3[] Upper(float z, float ww) => Ring(z, (w * ww, h - 0.5f), (w * ww, h - 0.28f), (w * ww * 0.94f, h - 0.1f), (w * ww * 0.8f, h - 0.02f), (w * 0.4f, h), (0, h + 0.01f));
        s.Skin(Surface.Panel, [Upper(l - 0.03f, 0.94f), Upper(l - 0.2f, 0.995f), Upper(-l + 0.2f, 0.995f), Upper(-l + 0.03f, 0.94f)], burnt ? Colors.White : new("e6dcc6"), new(0, h - 1, 0), wear);
        foreach (int e in new[] { -1, 1 }) s.Box(Surface.Panel, new(0, h - 0.33f, e * (l - 0.05f)), new(w * 1.86f, 0.46f, 0.05f), burnt ? Colors.White : new("e6dcc6"), 0.02f, wear);
        s.Dyed = false;
        // Posts between windows, seats that show through them, and glass in some.
        int n = (int)(l * 2 / 1.25f);
        for (int i = 0; i <= n; i++)
        {
            float z = Mathf.Lerp(-l + 0.08f, l - 0.08f, i / (float)n);
            foreach (int side in new[] { -1, 1 }) s.Box(Surface.Panel, new(side * (w - 0.04f), (belt + h - 0.5f) / 2, z), new(0.06f, h - 0.5f - belt + 0.04f, 0.09f), burnt ? new("6e5747") : new("cfc5ae"), 0.01f, wear);
            if (i == n) break;
            foreach (int side in new[] { -1, 1 })
            {
                if (!burnt && (i * 5 + side) % 7 != 0) s.Box(Surface.Screen, new(side * (w - 0.035f), (belt + h - 0.5f) / 2, z + (l - 0.08f) / n), new(0.012f, h - 0.5f - belt, 2 * (l - 0.08f) / n - 0.08f), new("2b3634"), 0.001f);
                s.Box(Surface.Ware, new(side * w * 0.55f, belt + 0.18f, z + 0.3f), new(w * 0.7f, 0.6f, 0.07f), burnt ? new("3a2f28") : new("6a3a2c"), 0.02f, 0, false, 0, new Basis(Vector3.Right, -0.12f));
            }
        }
        s.Block(Surface.Ware, new(-w + 0.08f, belt - 0.03f, -l + 0.1f), new(w - 0.08f, belt + 0.01f, l - 0.1f), Dark, 0.002f);
        s.Block(Surface.Ware, new(-w + 0.1f, h - 0.5f, -l + 0.1f), new(w - 0.1f, h - 0.47f, l - 0.1f), new("2c2825"), 0.002f);
        if (!burnt) s.Box(Surface.Screen, new(0, (belt + h - 0.5f) / 2, l - 0.05f), new(w * 1.84f, h - 0.52f - belt, 0.015f), new("263130"), 0.002f);
        s.Box(Surface.Panel, new(0, (belt + h - 0.5f) / 2, l - 0.05f), new(0.07f, h - 0.5f - belt, 0.05f), burnt ? new("6e5747") : new("cfc5ae"), 0.01f, wear);
        foreach (int side in new[] { -1, 1 })
        {
            foreach (float z in new[] { l * 0.58f, -l * 0.5f }) { s.Tube(Surface.Ware, [new(side * (w - 0.35f), r + 0.04f, z), new(side * (w + 0.006f), r + 0.04f, z)], [0.57f], Dark, 22); Wheel(s, side * (w + 0.008f), burnt ? r * 0.7f : r, z, r, burnt); }
            s.Box(Surface.Ware, new(side * (w + 0.008f), belt - 0.12f, 0), new(0.014f, 0.07f, l * 1.94f), burnt ? Ash : new("7c3a2a"), 0.002f);
            s.Blob(burnt ? Surface.Ware : Surface.Screen, new(side * w * 0.74f, low + 0.42f, l - 0.01f), new(0.13f, 0.13f, 0.04f), burnt ? Dark : new("d9d6c6"), 0, 14, 7);
        }
        // The door, on the right-hand side.
        s.Box(Surface.Ware, new(w + 0.004f, h * 0.46f, l - 0.75f), new(0.012f, h * 0.7f, 0.85f), Dark, 0.002f);
        foreach (int e in new[] { -1, 1 }) s.Box(Surface.Ware, new(0, low + 0.06f, e * l), new(w * 1.94f, 0.24f, 0.12f), burnt ? Ash : Chrome.Darkened(0.3f), 0.03f);
        s.Box(Surface.Ware, new(0, low + 0.42f, l + 0.002f), new(w * 0.9f, 0.3f, 0.02f), Dark, 0.006f);
        if (!burnt) for (int i = 0; i < 5; i++) s.Box(Surface.Ware, new(0, h + 0.06f, -l * 0.7f + i * 0.9f), new(w * 1.6f, 0.03f, 0.03f), Dark, 0.004f);
        if (!burnt) { s.Blob(Surface.Cloth, new(-0.3f, h + 0.24f, -l * 0.5f), new(0.55f, 0.22f, 0.9f), new("8a7a58"), 0.5f, 14, 8); s.Blob(Surface.Cloth, new(0.4f, h + 0.2f, -l * 0.3f), new(0.5f, 0.18f, 0.6f), new("6d7568"), 0.5f, 14, 8); }
    }

    public static void Container(Shapes s, Vector3 size)
    {
        float w = size.X / 2, d = size.Z / 2, h = size.Y;
        s.Dyed = true;
        // Pressed sides: trapezoid ribs in one skin.
        List<Vector2> Wave(float half)
        {
            var line = new List<Vector2>(); int n = Mathf.RoundToInt(half * 2 / 0.28f); float step = half * 2 / n;
            for (int i = 0; i < n; i++) { float a = -half + i * step; foreach (var (u, o) in new[] { (0f, 0f), (0.18f, 0f), (0.18f, 0f), (0.32f, -0.036f), (0.32f, -0.036f), (0.68f, -0.036f), (0.68f, -0.036f), (0.82f, 0f), (0.82f, 0f) }) line.Add(new(a + u * step, o)); }
            line.Add(new(half, 0)); return line;
        }
        foreach (int side in new[] { -1, 1 })
        {
            s.Skin(Surface.Panel, [.. Wave(w - 0.06f).Select(p => new[] { new Vector3(p.X, 0.14f, side * (d - 0.03f + p.Y)), new Vector3(p.X, h - 0.1f, side * (d - 0.03f + p.Y)) })], Colors.White, new(0, h / 2, 0), 0.45f);
            s.Skin(Surface.Panel, [.. Wave(d - 0.06f).Select(p => new[] { new Vector3(side * (w - 0.03f + p.Y), 0.14f, p.X), new Vector3(side * (w - 0.03f + p.Y), h - 0.1f, p.X) })], Colors.White, new(0, h / 2, 0), 0.45f);
        }
        s.Block(Surface.Panel, new(-w + 0.03f, h - 0.1f, -d + 0.03f), new(w - 0.03f, h - 0.03f, d - 0.03f), Colors.White, 0.01f, 0.75f);
        var rail = new Color("c8c8c8");
        foreach (float y in new[] { 0, h - 0.12f }) { foreach (int e in new[] { -1, 1 }) { s.Box(Surface.Panel, new(0, y + 0.07f, e * (d - 0.05f)), new(w * 2, 0.14f, 0.1f), rail, 0.012f, 0.5f); s.Box(Surface.Panel, new(e * (w - 0.05f), y + 0.07f, 0), new(0.1f, 0.14f, d * 2), rail, 0.012f, 0.5f); } }
        foreach (float x in new[] { -w, w - 0.12f }) foreach (float z in new[] { -d, d - 0.12f }) s.Block(Surface.Panel, new(x, 0, z), new(x + 0.12f, h, z + 0.12f), rail, 0.012f, 0.5f);
        s.Dyed = false;
        foreach (float z in new[] { -d * 0.7f, -d * 0.25f, d * 0.25f, d * 0.7f }) { s.Rod(Surface.Ware, new(w + 0.012f, 0.1f, z), new(w + 0.012f, h - 0.1f, z), 0.016f, Chrome, 6); s.Rod(Surface.Ware, new(w + 0.03f, 1.05f, z), new(w + 0.03f, 1.05f, z + (z < 0 ? 0.2f : -0.2f)), 0.012f, Chrome, 5); }
    }
}
