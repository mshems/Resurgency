using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>What a grenade looks like: its body, the fuse screwed into the top, the pin's stub, and the lever the palm holds down.</summary>
public partial class Thrown
{
    /// <summary>Where the ring hangs from the fuse, in the grenade's own space. It is the same on every kind, so that one motion of the hands fits them all.</summary>
    public static readonly Vector3 Ring = new(-0.026f, 0.05f, 0);

    static readonly Dictionary<string, (Mesh Body, Mesh Lever)> Dressed = [];

    /// <summary>Its first child is the lever, which is gone once it has been thrown.</summary>
    static MeshInstance3D Dress(GrenadeStats stats, Style style)
    {
        var key = $"{style.Name}/{stats.Tint}/{stats.Blast is not null}";
        if (!Dressed.TryGetValue(key, out var made))
        {
            const Surface G = Surface.Weapon;
            Color paint = Color.FromString(stats.Tint, new("4f5a3c")) with { A = 0 }, steel = new("55565a"), dark = new("37383a"), band = new(stats.Blast is not null ? "a58a3a00" : "b9bcb600");
            var s = new Shapes();
            void Turned(Color tint, params (float R, float Y)[] line) => s.Tube(G, [.. line.Select(p => new Vector3(0, p.Y, 0))], [.. line.Select(p => p.R)], tint, 24);
            if (stats.Blast is not null)
            {
                // A squat body, cut round with shallow grooves so that it does not slip, with a seam at its waist.
                Turned(paint, (0.012f, -0.0425f), (0.02f, -0.041f), (0.0275f, -0.036f), (0.0325f, -0.028f), (0.0352f, -0.0185f), (0.0338f, -0.0175f), (0.0338f, -0.0155f), (0.0358f, -0.0145f), (0.0365f, -0.004f), (0.0352f, -0.003f), (0.0352f, -0.001f), (0.0365f, 0),
                    (0.0355f, 0.01f), (0.0335f, 0.011f), (0.0335f, 0.013f), (0.0342f, 0.014f), (0.0305f, 0.0225f), (0.025f, 0.029f), (0.018f, 0.033f), (0.0145f, 0.0345f));
                Turned(band, (0.0316f, 0.0195f), (0.0322f, 0.0198f), (0.0303f, 0.0238f), (0.0296f, 0.0238f));
            }
            else
            {
                // A tall can with rolled rims and a painted band.
                Turned(paint, (0.022f, -0.092f), (0.0295f, -0.092f), (0.0312f, -0.0905f), (0.0312f, -0.088f), (0.0298f, -0.0865f), (0.0298f, 0.0245f), (0.0312f, 0.026f), (0.0312f, 0.0285f), (0.0295f, 0.03f), (0.016f, 0.0325f));
                Turned(band, (0.0298f, -0.03f), (0.0302f, -0.0299f), (0.0302f, -0.0141f), (0.0298f, -0.014f));
                foreach (float a in new[] { 0.6f, 1.7f, 2.9f, 4.1f, 5.3f }) s.Rod(G, new(0.022f * Mathf.Cos(a), 0.029f, 0.022f * Mathf.Sin(a)), new(0.022f * Mathf.Cos(a), 0.0318f, 0.022f * Mathf.Sin(a)), 0.0028f, new("0b0c0d00"), 8);
            }
            // The fuse: a hexagon collar, a body, and a head with the ears that the pin goes through.
            s.Tube(G, [new(0, 0.032f, 0), new(0, 0.0385f, 0)], [0.0135f], steel, 6);
            Turned(dark, (0.0105f, 0.038f), (0.0105f, 0.049f), (0.0092f, 0.0505f));
            s.Box(G, new(0.001f, 0.0535f, 0), new(0.023f, 0.0085f, 0.0165f), steel, 0.0016f);
            s.Rod(G, new(0, 0.05f, -0.0108f), new(0, 0.05f, 0.0108f), 0.0021f, new("8d9096"), 8);
            s.Rod(G, new(-0.017f, 0.05f, 0), new(-0.009f, 0.05f, 0), 0.0014f, new("8d9096"), 8);

            // The lever: a strip bent over the head and down the side, lying a little off the body.
            var lever = new Shapes();
            float side = stats.Blast is not null ? 0.0405f : 0.0345f;
            Vector3[] run = [new(-0.009f, 0.0585f, 0), new(0.011f, 0.0592f, 0), new(0.02f, 0.0555f, 0), new(side - 0.007f, 0.036f, 0), new(side, 0.018f, 0), new(side, -0.012f, 0), new(side - 0.003f, -0.03f, 0)];
            foreach (float z in new[] { -0.0045f, 0, 0.0045f }) lever.Tube(G, [.. run.Select(p => p + new Vector3(0, 0, z))], [0.0016f], stats.Blast is not null ? paint.Darkened(0.25f) with { A = 0.4f } : steel, 8);
            Dressed[key] = made = (s.Meshes(style, true).Single(), lever.Meshes(style, true).Single());
        }
        var whole = new MeshInstance3D { Mesh = made.Body };
        whole.AddChild(new MeshInstance3D { Mesh = made.Lever });
        return whole;
    }
}
