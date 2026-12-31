using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>The detailed rifle. It keeps the plain model's measurements, so sights, hands, recoil and reloads all still line up.</summary>
public partial class GunModel
{
    static readonly Dictionary<string, ArrayMesh[]> Made = [];

    void Assemble(ArrayMesh[] made)
    {
        Shapes.Show(this, made[0]);
        Shapes.Show(Magazine, made[1]);
        Shapes.Show(_bolt, made[2], shadow: false);
    }

    float DressedRifle(WeaponStats w, Color tint, bool optic, Style style)
    {
        float barrel = w.BarrelMm / 1000, guard = w.Look.GuardMm / 1000, stock = w.Look.StockMm / 1000, mag = w.Look.MagazineMm / 1000;
        const float front = -0.085f, bore = -0.058f;
        Color metal = style.Pick("3a4450", "3f4145"), dark = style.Pick("2a313a", "2c2e30"), fit = style.Pick(tint.Lightened(0.12f).ToHtml(false), tint.Darkened(0.02f).ToHtml(false)), worn = style.Pick("8f9aa5", "7d7d7a");
        const Surface G = Surface.Gear;
        var key = $"{style.Name}/{w.BarrelMm}/{w.Look.GuardMm}/{w.Look.StockMm}/{w.Look.MagazineMm}/{w.Look.Tint}/{optic}";
        Guard = Guard with { Z = front - guard * 0.55f };
        (Muzzle, Butt) = (front - barrel, 0.14f + stock);
        if (Made.TryGetValue(key, out var made)) { Assemble(made); return bore; }
        var s = new Shapes();

        // Upper receiver and the toothed rail along its top.
        s.Plate(G, [new(0.125f, -0.036f), new(0.13f, -0.05f), new(0.13f, -0.075f), new(front, -0.075f), new(front, -0.036f)], 0, 0.04f, metal, 0.005f);
        s.Box(G, new(0, -0.0335f, (0.12f + front - guard) / 2), new(0.02f, 0.006f, 0.12f - front + guard), metal, 0.0015f);
        for (float z = 0.112f; z > front - guard + 0.006f; z -= 0.0102f) s.Box(G, new(0, -0.0292f, z), new(0.0215f, 0.0045f, 0.0056f), dark, 0.0012f);
        // Lower receiver, magazine well, trigger guard and trigger.
        s.Plate(G, [new(0.13f, -0.074f), new(0.13f, -0.092f), new(0.1f, -0.1f), new(0.03f, -0.1f), new(0.0f, -0.116f), new(-0.072f, -0.113f), new(-0.08f, -0.09f), new(-0.082f, -0.074f)], 0, 0.036f, dark, 0.004f);
        s.Plate(G, [new(-0.001f, -0.1f), new(-0.004f, -0.122f), new(-0.069f, -0.119f), new(-0.074f, -0.098f)], 0, 0.042f, dark, 0.004f);
        s.Tube(G, [new(0, -0.1f, 0.066f), new(0, -0.126f, 0.058f), new(0, -0.133f, 0.04f), new(0, -0.131f, 0.012f), new(0, -0.114f, 0.002f)], [0.0035f], dark, 7);
        s.Tube(G, [new(0, -0.1f, 0.032f), new(0, -0.112f, 0.027f), new(0, -0.122f, 0.031f)], [0.003f], worn, 6);
        // Pins, selector, catch and the frame round the ejection port.
        foreach (var (y, z, r) in new[] { (-0.086f, -0.068f, 0.004f), (-0.088f, 0.112f, 0.004f), (-0.09f, 0.045f, 0.0028f), (-0.09f, 0.066f, 0.0028f) }) s.Rod(G, new(-0.0195f, y, z), new(0.0195f, y, z), r, worn, 10);
        s.Rod(G, new(-0.022f, -0.09f, 0.08f), new(0.022f, -0.09f, 0.08f), 0.0065f, dark, 12);
        foreach (int side in new[] { -1, 1 }) s.Box(G, new(0.0225f * side, -0.09f, 0.071f), new(0.004f, 0.006f, 0.02f), worn, 0.001f);
        s.Box(G, new(0.0205f, -0.055f, -0.002f), new(0.003f, 0.026f, 0.082f), dark, 0.0015f);
        s.Box(G, new(0.0215f, -0.055f, -0.002f), new(0.002f, 0.018f, 0.072f), new("141516"), 0.0005f);
        s.Rod(G, new(0.02f, -0.058f, 0.06f), new(0.03f, -0.057f, 0.07f), 0.0055f, metal, 10);
        s.Box(G, new(0, -0.0395f, 0.127f), new(0.05f, 0.008f, 0.012f), dark, 0.002f);

        // Handguard: eight-sided, with long slots showing the barrel shadow.
        float end = front - guard, mid = front - guard / 2;
        s.Tube(G, [new(0, bore, front), new(0, bore, front - 0.006f), new(0, bore, end + 0.004f), new(0, bore, end)], [0.026f, 0.0278f, 0.0265f, 0.0245f], fit, 8);
        foreach (int side in new[] { -1, 1 })
            for (float z = front - 0.03f; z > end + 0.045f; z -= 0.05f)
            {
                s.Box(G, new(0.0255f * side, bore, z - 0.016f), new(0.0014f, 0.0085f, 0.034f), new("17181a"), 0.0004f);
                s.Box(G, new(0.0178f * side, bore - 0.0178f, z - 0.016f), new(0.0014f, 0.0085f, 0.034f), new("17181a"), 0.0004f, 0, false, 0, new Basis(Vector3.Back, -0.785f * side));
            }
        s.Rod(G, new(0, bore, front + 0.006f), new(0, bore, front - 0.012f), 0.0288f, dark, 24);
        // Barrel, gas block and a slotted muzzle.
        float tip = front - barrel;
        s.Tube(G, [new(0, bore, front), new(0, bore, end - 0.03f), new(0, bore, end - 0.032f), new(0, bore, tip + 0.045f)], [0.0095f, 0.0095f, 0.0078f, 0.0075f], metal, 14);
        s.Tube(G, [new(0, bore, tip + 0.05f), new(0, bore, tip + 0.046f), new(0, bore, tip + 0.002f), new(0, bore, tip)], [0.0095f, 0.011f, 0.0108f, 0.0095f], dark, 14);
        for (int i = 0; i < 6; i++) { var a = i * Mathf.Tau / 6 + 0.5f; s.Box(G, new(Mathf.Cos(a) * 0.0106f, bore + Mathf.Sin(a) * 0.0106f, tip + 0.022f), new(0.0015f, 0.003f, 0.026f), new("111213"), 0.0004f, 0, false, 0, new Basis(Vector3.Back, a)); }
        s.Rod(G, new(0, bore, tip - 0.0006f), new(0, bore, tip + 0.002f), 0.0052f, new("0b0b0c"), 12);

        // Grip, raked back, with a textured panel each side.
        s.Plate(G, [new(0.058f, -0.096f), new(0.066f, -0.13f), new(0.086f, -0.178f), new(0.092f, -0.186f), new(0.126f, -0.176f), new(0.124f, -0.168f), new(0.104f, -0.122f), new(0.106f, -0.104f), new(0.115f, -0.096f)], 0, 0.029f, fit, 0.007f);
        foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 7; i++) s.Box(G, new(0.0147f * side, -0.121f - i * 0.0075f, 0.0855f + i * 0.0033f), new(0.0016f, 0.0032f, 0.024f), dark, 0.0006f);
        if (stock > 0)
        {
            // Buffer tube and a sliding stock with a rubber pad.
            float b = 0.12f + stock;
            s.Rod(G, new(0, -0.063f, 0.12f), new(0, -0.063f, b), 0.0145f, metal, 16);
            s.Rod(G, new(0, -0.057f, 0.128f), new(0, -0.057f, 0.138f), 0.019f, dark, 16);
            s.Plate(G, [new(b - 0.105f, -0.044f), new(b + 0.012f, -0.05f), new(b + 0.018f, -0.056f), new(b + 0.02f, -0.142f), new(b + 0.004f, -0.148f), new(b - 0.018f, -0.118f), new(b - 0.07f, -0.08f), new(b - 0.105f, -0.075f)], 0, 0.034f, fit, 0.006f);
            s.Plate(G, [new(b + 0.012f, -0.051f), new(b + 0.027f, -0.054f), new(b + 0.03f, -0.144f), new(b + 0.012f, -0.147f)], 0, 0.036f, new("1c1d1e"), 0.004f);
            foreach (int side in new[] { -1, 1 }) s.Box(G, new(0.017f * side, -0.094f, b - 0.012f), new(0.0014f, 0.007f, 0.034f), new("17181a"), 0.0004f, 0, false, 0, new Basis(Vector3.Right, -0.5f));
        }
        if (!optic)
        {
            // Same sight picture as the plain rifle, with protecting ears set wide of it.
            float post = end + 0.02f;
            s.Box(G, new(0, -0.025f, 0.062f), new(0.028f, 0.008f, 0.024f), dark, 0.002f);
            foreach (int side in new[] { -1, 1 })
            {
                s.Box(G, new(0.010f * side, -0.0115f, 0.06f), new(0.006f, 0.027f, 0.01f), dark, 0.0014f);
                s.Box(G, new(0.0135f * side, -0.013f, post), new(0.0028f, 0.026f, 0.013f), dark, 0.001f, 0, false, 0, new Basis(Vector3.Back, -0.22f * side));
            }
            s.Box(G, new(0, -0.025f, post), new(0.026f, 0.008f, 0.022f), dark, 0.002f);
            s.Box(G, new(0, -0.0155f, post), new(0.0032f, 0.031f, 0.0036f), metal, 0.0006f);
            s.Box(Surface.Glow, new(0, -0.003f, post + 0.002f), new(0.0026f, 0.0045f, 0.001f), Mark.Darkened(0.2f), 0.0003f);
        }

        // Curved magazine with pressed ribs, and the top round.
        var m = new Shapes();
        var line = Enumerable.Range(0, 7).Select(i => { float t = i / 6f; return new Vector2(-0.036f - 0.030f * t * t, -0.094f - (mag - 0.02f) * t); }).ToArray();
        Vector2[] outline = [.. line.Select(p => p + new Vector2(0.027f, 0)), .. line.Reverse().Select(p => p + new Vector2(-0.027f, 0.004f))];
        m.Plate(G, outline, 0, 0.0235f, style.Pick("55606b", "47484a"), 0.003f);
        foreach (int side in new[] { -1, 1 })
            foreach (float off in new[] { -0.013f, 0.0f, 0.013f })
                m.Tube(G, [.. line.Skip(2).Take(4).Select(p => new Vector3(0.0112f * side, p.Y, p.X + off))], [0.0022f], style.Pick("55606b", "47484a"), 6);
        m.Box(G, new(0, line[^1].Y - 0.003f, line[^1].X), new(0.028f, 0.009f, 0.062f), dark, 0.003f, 0, false, 0, new Basis(Vector3.Right, 0.12f));
        m.Tube(Surface.Metal, [new(0, -0.089f, -0.012f), new(0, -0.089f, -0.042f), new(0, -0.089f, -0.047f), new(0, -0.089f, -0.06f)], [0.0046f, 0.0046f, 0.003f, 0.0008f], Brass, 10);

        var bolt = new Shapes();
        bolt.Box(G, new(0.0208f, -0.055f, -0.004f), new(0.004f, 0.016f, 0.066f), worn, 0.0015f);
        Assemble(Made[key] = [s.Meshes(style, true).Single(), m.Meshes(style, true).Single(), bolt.Meshes(style, true).Single()]);
        return bore;
    }
}
