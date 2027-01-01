using System.Threading.Tasks;
using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// How much sky each spot of a large map can see, and how much sunlight reaches it off other surfaces. It is worked out ahead, because it takes minutes of work,
/// and kept as a picture: godot --headless --path game -- --bake district. Shaders read it, so rooms and alleys are dim without a cost while playing.
/// </summary>
public static class SkyLight
{
    const float Wide = 1, Tall = 0.8f;
    const int Columns = 6;

    static string File(string map) => $"res://look/{map}_light.webp";

    static (Godot.Vector3 From, Vector3I Count) Box(MapStats map)
    {
        var g = map.Boxes.Where(b => b.Look != "edge");
        float x0 = g.Min(b => b.Min.X), x1 = g.Max(b => b.Max.X), z0 = g.Min(b => b.Min.Z), z1 = g.Max(b => b.Max.Z);
        return (new(x0, -3, z0), new((int)((x1 - x0) / Wide), 24, (int)((z1 - z0) / Wide)));
    }

    public static void Bake(MapStats map, string name)
    {
        var world = new BoxWorld();
        foreach (var b in map.Boxes) if (b.Look != "edge") world.Add(b.Min, b.Max, b.Material);
        // Cloth and matting over the streets let little through, so they count as solid here.
        foreach (var p in map.Props)
            if (p.Kind is "reeds" or "awning")
            {
                float w = p.To[0] / 2, d = p.To[1] / 2; if ((int)p.Turn % 180 == 90) (w, d) = (d, w);
                world.Add(new(p.At[0] - w, p.At[1], p.At[2] - d), new(p.At[0] + w, p.At[1] + 0.05f, p.At[2] + d), "");
            }
        var (from, count) = Box(map);
        const int rays = 48;
        var ways = Enumerable.Range(0, rays).Select(i =>
        {
            // Even over a ball, and weighted to what is overhead when added up.
            float y = 1 - 2 * (i + 0.5f) / rays, a = i * 2.39996f, r = MathF.Sqrt(1 - y * y);
            return new System.Numerics.Vector3(r * MathF.Cos(a), y, r * MathF.Sin(a));
        }).ToArray();
        float Weight(float y) => 0.55f + 0.45f * y;
        var suns = new[] { "day", "dusk" }.Select(h => (new Basis(Godot.Vector3.Up, Mathf.DegToRad(Style.Hours[h].Turn)) * new Basis(Godot.Vector3.Right, -Mathf.DegToRad(Style.Hours[h].Height)) * Godot.Vector3.Back).N()).ToArray();
        int nx = count.X, ny = count.Y, nz = count.Z, all = nx * ny * nz;
        int At(int x, int y, int z) => x + nx * (y + ny * z);
        var open = new bool[all];
        var now = new float[3][]; for (int c = 0; c < 3; c++) now[c] = new float[all];
        world.Ray(default, new(0, 1, 0)); // Sorts the boxes before several threads ask.
        for (int pass = 0; pass < 3; pass++)
        {
            var next = new float[3][]; for (int c = 0; c < 3; c++) next[c] = new float[all];
            var was = now;
            Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++)
                {
                    var p = new System.Numerics.Vector3(from.X + (x + 0.5f) * Wide, from.Y + (y + 0.5f) * Tall, from.Z + (z + 0.5f) * Wide);
                    int me = At(x, y, z);
                    if (pass == 0) open[me] = world.Fits(p - new System.Numerics.Vector3(0, 0.1f, 0), 0.1f, 0.2f);
                    if (!open[me]) continue;
                    float total = 0, sky = 0, day = 0, dusk = 0;
                    foreach (var way in ways)
                    {
                        float w = Weight(way.Y); total += w;
                        var hit = world.Ray(p, p + way * 45);
                        if (!hit.Hit) { if (way.Y > 0) sky += w; else { sky += w * 0.2f; day += w * 0.25f; dusk += w * 0.12f; } continue; }
                        var at = hit.Point + hit.Normal * 0.05f;
                        float Sun(int i) { float face = System.Numerics.Vector3.Dot(hit.Normal, suns[i]); return face > 0.01f && !world.Ray(at, at + suns[i] * 60).Hit ? face : 0; }
                        if (pass == 0) { day += w * Sun(0); dusk += w * Sun(1); }
                        else
                        {
                            // First light kept from the first round, later rounds add what came by way of other surfaces.
                            int hx = Math.Clamp((int)((at.X + hit.Normal.X * 0.5f - from.X) / Wide), 0, nx - 1), hy = Math.Clamp((int)((at.Y + hit.Normal.Y * 0.4f - from.Y) / Tall), 0, ny - 1), hz = Math.Clamp((int)((at.Z + hit.Normal.Z * 0.5f - from.Z) / Wide), 0, nz - 1);
                            int h = At(hx, hy, hz);
                            sky += w * 0.5f * was[0][h]; day += w * (Sun(0) + 0.5f * was[1][h]); dusk += w * (Sun(1) + 0.5f * was[2][h]);
                        }
                    }
                    next[0][me] = sky / total; next[1][me] = day / total; next[2][me] = dusk / total;
                }
            });
            now = next;
            GD.Print($"BAKE round {pass + 1}");
        }
        // Spots inside walls take on what is beside them, so that blending between spots does not darken the wall's face.
        for (int round = 0; round < 2; round++)
        {
            var was = (bool[])open.Clone();
            for (int z = 0; z < nz; z++) for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++)
            {
                int me = At(x, y, z); if (was[me]) continue;
                float a = 0, b = 0, c = 0; int n = 0;
                foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0), (0, -1, 0) })
                {
                    int ox = x + dx, oy = y + dy, oz = z + dz; if (ox < 0 || oy < 0 || oz < 0 || ox >= nx || oy >= ny || oz >= nz) continue;
                    int o = At(ox, oy, oz); if (!was[o]) continue;
                    a += now[0][o]; b += now[1][o]; c += now[2][o]; n++;
                }
                if (n > 0) { now[0][me] = a / n; now[1][me] = b / n; now[2][me] = c / n; open[me] = true; }
            }
        }
        float top = Mathf.Max(now[1].Max(), now[2].Max());
        var sheet = Image.CreateEmpty(nx * Columns, nz * ((ny + Columns - 1) / Columns), false, Image.Format.Rgb8);
        for (int y = 0; y < ny; y++) for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
        {
            int me = At(x, y, z);
            static float Code(float v) => Mathf.Sqrt(Mathf.Clamp(v, 0, 1)); // Dim rooms get more of the steps.
            sheet.SetPixel(y % Columns * nx + x, y / Columns * nz + z, new(Code(now[0][me] / 0.8f), Code(now[1][me]), Code(now[2][me])));
        }
        sheet.SaveWebp(ProjectSettings.GlobalizePath(File(name)), true, 0.95f);
        GD.Print($"BAKED {nx}x{ny}x{nz}, strongest bounce {top:0.00}");
    }

    /// <summary>Hands the map's light to the shaders, or tells them there is none.</summary>
    public static void Use(MapStats? map, Style? style)
    {
        string name = map?.Name.ToLowerInvariant() ?? "";
        if (style is null || map is null || !(OS.HasFeature("editor") ? Godot.FileAccess.FileExists(File(name)) : ResourceLoader.Exists(File(name)))) { _levels = null; RenderingServer.GlobalShaderParameterSet("sky_size", Godot.Vector3.Zero); return; }
        var (from, n) = Box(map);
        var sheet = Style.Plain($"{name}_light");
        sheet.Convert(Image.Format.Rgb8);
        var from8 = sheet.GetData();
        int wide = sheet.GetWidth(), second = style.Lamps ? 2 : 1;
        var layersAt = new byte[n.Z][];
        var layers = new Godot.Collections.Array<Image>();
        for (int z = 0; z < n.Z; z++)
        {
            var data = new byte[n.X * n.Y * 2];
            for (int y = 0; y < n.Y; y++) for (int x = 0; x < n.X; x++)
            {
                int at = ((y / Columns * n.Z + z) * wide + y % Columns * n.X + x) * 3;
                float a = from8[at] / 255f, b = from8[at + second] / 255f;
                // Even a back room keeps a little light, so that people in it can be made out.
                a = Mathf.Sqrt(0.05f + 0.95f * Mathf.Pow(a, 1.5f));
                data[(y * n.X + x) * 2] = (byte)(a * a * 255); data[(y * n.X + x) * 2 + 1] = (byte)(b * b * 255);
            }
            layersAt[z] = data;
            layers.Add(Image.CreateFromData(n.X, n.Y, false, Image.Format.Rg8, data));
        }
        (_levels, _from, _count) = (layersAt, from, n);
        _volume = new ImageTexture3D();
        _volume.Create(Image.Format.Rg8, n.X, n.Y, n.Z, false, layers);
        RenderingServer.GlobalShaderParameterSet("sky_light", _volume);
        RenderingServer.GlobalShaderParameterSet("sky_from", from);
        RenderingServer.GlobalShaderParameterSet("sky_size", new Godot.Vector3(n.X * Wide, n.Y * Tall, n.Z * Wide));
        var sun = new Color(style.Hour.Sun).SrgbToLinear() * style.Hour.SunPower * style.Hour.Bounced;
        RenderingServer.GlobalShaderParameterSet("sun_bounce", sun with { A = 1 });
    }

    static ImageTexture3D? _volume;
    static byte[][]? _levels;
    static Godot.Vector3 _from;
    static Vector3I _count;

    /// <summary>How light it is at a spot, from 0 to 1, for an eye that gets used to the dark.</summary>
    public static float At(Godot.Vector3 p)
    {
        if (_levels is null) return 1;
        int x = (int)((p.X - _from.X) / Wide), y = (int)((p.Y - _from.Y) / Tall), z = (int)((p.Z - _from.Z) / Wide);
        if (x < 0 || y < 0 || z < 0 || x >= _count.X || y >= _count.Y || z >= _count.Z) return 1;
        int at = (y * _count.X + x) * 2;
        return Mathf.Min(1, _levels[z][at] / 255f + 0.5f * _levels[z][at + 1] / 255f);
    }
}
