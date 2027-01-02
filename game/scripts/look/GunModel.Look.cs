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
        if (made.Length > 3) Shapes.Show(Cover, made[3]);
    }

    float DressedRifle(WeaponStats w, Color tint, bool optic, Style style)
    {
        float barrel = w.BarrelMm / 1000, guard = w.Look.GuardMm / 1000, stock = w.Look.StockMm / 1000, mag = w.Look.MagazineMm / 1000;
        const float front = -0.085f, bore = -0.058f;
        Color metal = Steel, dark = DarkSteel, fit = tint.Darkened(0.12f) with { A = 0 }, worn = Worn;
        const Surface G = Surface.Weapon;
        var key = $"{style.Name}/{w.BarrelMm}/{w.Look.GuardMm}/{w.Look.StockMm}/{w.Look.MagazineMm}/{w.Look.Tint}/{w.Look.Make}/{optic}";
        Guard = new(0.01f, w.Look.Make == Make.Belt ? -0.094f : -0.084f, front - guard * 0.55f);
        (Muzzle, Butt) = (front - barrel, 0.14f + stock);
        // A box of belt is taken by its side.
        if (w.Look.Make == Make.Belt) Well = new(-0.056f, -0.175f, -0.03f);
        if (Made.TryGetValue(key, out var made)) { Assemble(made); return bore; }
        if (w.Look.Make != Make.Carbine)
        {
            var (frame, magazine, slide, cover) = (new Shapes(), new Shapes(), new Shapes(), new Shapes());
            new Gunsmith(frame, magazine, slide, cover, front, barrel, guard, stock, mag, fit, optic).Build(w.Look.Make);
            Assemble(Made[key] = w.Look.Make == Make.Belt ? [frame.Meshes(style, true).Single(), magazine.Meshes(style, true).Single(), slide.Meshes(style, true).Single(), cover.Meshes(style, true).Single()] : [frame.Meshes(style, true).Single(), magazine.Meshes(style, true).Single(), slide.Meshes(style, true).Single()]);
            return bore;
        }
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
        s.Box(G, new(0.0215f, -0.055f, -0.002f), new(0.002f, 0.018f, 0.072f), Hole, 0.0005f);
        s.Rod(G, new(0.02f, -0.058f, 0.06f), new(0.03f, -0.057f, 0.07f), 0.0055f, metal, 10);
        s.Box(G, new(0, -0.0395f, 0.127f), new(0.05f, 0.008f, 0.012f), dark, 0.002f);

        // Handguard: eight-sided, with long slots showing the barrel shadow.
        float end = front - guard, mid = front - guard / 2;
        s.Tube(G, [new(0, bore, front), new(0, bore, front - 0.006f), new(0, bore, end + 0.004f), new(0, bore, end)], [0.026f, 0.0278f, 0.0265f, 0.0245f], fit, 8);
        foreach (int side in new[] { -1, 1 })
            for (float z = front - 0.03f; z > end + 0.045f; z -= 0.05f)
            {
                s.Box(G, new(0.0255f * side, bore, z - 0.016f), new(0.0014f, 0.0085f, 0.034f), Hole, 0.0004f);
                s.Box(G, new(0.0178f * side, bore - 0.0178f, z - 0.016f), new(0.0014f, 0.0085f, 0.034f), Hole, 0.0004f, 0, false, 0, new Basis(Vector3.Back, -0.785f * side));
            }
        s.Rod(G, new(0, bore, front + 0.006f), new(0, bore, front - 0.012f), 0.0288f, dark, 24);
        // Barrel, gas block and a slotted muzzle.
        float tip = front - barrel;
        s.Tube(G, [new(0, bore, front), new(0, bore, end - 0.03f), new(0, bore, end - 0.032f), new(0, bore, tip + 0.045f)], [0.0095f, 0.0095f, 0.0078f, 0.0075f], metal, 14);
        s.Tube(G, [new(0, bore, tip + 0.05f), new(0, bore, tip + 0.046f), new(0, bore, tip + 0.002f), new(0, bore, tip)], [0.0095f, 0.011f, 0.0108f, 0.0095f], dark, 14);
        for (int i = 0; i < 6; i++) { var a = i * Mathf.Tau / 6 + 0.5f; s.Box(G, new(Mathf.Cos(a) * 0.0106f, bore + Mathf.Sin(a) * 0.0106f, tip + 0.022f), new(0.0015f, 0.003f, 0.026f), Hole, 0.0004f, 0, false, 0, new Basis(Vector3.Back, a)); }
        s.Rod(G, new(0, bore, tip - 0.0006f), new(0, bore, tip + 0.002f), 0.0052f, Hole, 12);

        // Grip, raked back, with a textured panel each side.
        s.Plate(G, [new(0.058f, -0.096f), new(0.066f, -0.13f), new(0.086f, -0.178f), new(0.092f, -0.186f), new(0.126f, -0.176f), new(0.124f, -0.168f), new(0.104f, -0.122f), new(0.106f, -0.104f), new(0.115f, -0.096f)], 0, 0.029f, fit, 0.007f);
        foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 7; i++) s.Box(G, new(0.0147f * side, -0.121f - i * 0.0075f, 0.0855f + i * 0.0033f), new(0.0016f, 0.0032f, 0.024f), dark, 0.0006f);
        if (stock > 0)
        {
            // Buffer tube with its notches, and a sliding stock with a rubber pad. Its comb is narrow where the cheek goes.
            float b = 0.12f + stock;
            s.Rod(G, new(0, -0.063f, 0.12f), new(0, -0.063f, b), 0.0145f, metal, 24);
            s.Rod(G, new(0, -0.057f, 0.128f), new(0, -0.057f, 0.138f), 0.019f, dark, 24);
            for (int i = 0; i < 9; i++) { float a = i * Mathf.Tau / 9; s.Box(G, new(Mathf.Cos(a) * 0.019f, -0.057f + Mathf.Sin(a) * 0.019f, 0.133f), new(0.0016f, 0.004f, 0.0104f), Hole, 0.0004f, 0, false, 0, new Basis(Vector3.Back, a)); }
            s.Plate(G, [new(b - 0.085f, -0.0465f), new(b + 0.004f, -0.0475f), new(b + 0.012f, -0.053f), new(b + 0.012f, -0.064f), new(b - 0.09f, -0.064f), new(b - 0.09f, -0.05f)], 0, 0.021f, fit, 0.006f);
            s.Plate(G, [new(b - 0.09f, -0.057f), new(b + 0.014f, -0.057f), new(b + 0.018f, -0.142f), new(b + 0.004f, -0.147f), new(b - 0.014f, -0.12f), new(b - 0.062f, -0.086f), new(b - 0.09f, -0.08f)], 0, 0.033f, fit, 0.005f);
            s.Plate(G, [new(b - 0.001f, -0.0485f), new(b + 0.022f, -0.052f), new(b + 0.027f, -0.06f), new(b + 0.029f, -0.136f), new(b + 0.024f, -0.146f), new(b + 0.006f, -0.147f)], 0, 0.0365f, Rubber, 0.005f);
            for (int i = 0; i < 7; i++) s.Box(G, new(0, -0.066f - i * 0.0105f, b + 0.0265f + i * 0.0003f), new(0.03f, 0.0035f, 0.005f), Hole, 0.001f);
            foreach (int side in new[] { -1, 1 })
            {
                s.Box(G, new(0.0165f * side, -0.094f, b - 0.012f), new(0.0014f, 0.007f, 0.034f), Hole, 0.0004f, 0, false, 0, new Basis(Vector3.Right, -0.5f));
                s.Box(G, new(0.0165f * side, -0.07f, b - 0.03f), new(0.002f, 0.004f, 0.07f), fit.Darkened(0.15f), 0.001f);
                s.Rod(G, new(0.0155f * side, -0.07f, b - 0.076f), new(0.018f * side, -0.07f, b - 0.076f), 0.0055f, worn, 14);
            }
            s.Plate(G, [new(b - 0.088f, -0.079f), new(b - 0.03f, -0.1f), new(b - 0.033f, -0.106f), new(b - 0.088f, -0.088f)], 0, 0.012f, dark, 0.002f);
        }
        // What makes it a real machine: bolt catch, magazine button, nut and bolt heads, sling points and cut lines.
        s.Box(G, new(-0.0195f, -0.083f, -0.012f), new(0.004f, 0.018f, 0.011f), worn.Darkened(0.35f), 0.0012f);
        s.Box(G, new(-0.0215f, -0.076f, -0.012f), new(0.004f, 0.006f, 0.014f), worn.Darkened(0.35f), 0.0012f);
        s.Rod(G, new(0.018f, -0.092f, 0.004f), new(0.0215f, -0.092f, 0.004f), 0.0048f, worn.Darkened(0.3f), 14);
        s.Box(G, new(0.0195f, -0.0925f, 0.0045f), new(0.003f, 0.0165f, 0.019f), dark, 0.001f);
        s.Box(G, new(0.0215f, -0.0735f, -0.002f), new(0.0016f, 0.008f, 0.078f), metal, 0.0006f, 0, false, 0, new Basis(Vector3.Back, 0.35f));
        s.Plate(G, [new(0.062f, -0.0425f), new(0.072f, -0.048f), new(0.07f, -0.068f), new(0.046f, -0.07f), new(0.05f, -0.05f)], 0.0195f, 0.008f, metal, 0.0025f);
        foreach (int side in new[] { -1, 1 })
        {
            s.Box(G, new(0.0202f * side, -0.0744f, 0.03f), new(0.0008f, 0.0008f, 0.17f), Hole, 0.0002f);
            s.Rod(G, new(0.0175f * side, -0.094f, 0.094f), new(0.0195f * side, -0.094f, 0.094f), 0.0035f, worn.Darkened(0.3f), 6);
            foreach (float z in new[] { front - 0.012f, end + 0.014f }) s.Rod(G, new(0.0235f * side, bore - 0.012f, z), new(0.0262f * side, bore - 0.0125f, z), 0.0026f, worn.Darkened(0.2f), 6);
            s.Rod(G, new(0.024f * side, bore, end + 0.026f), new(0.0278f * side, bore, end + 0.026f), 0.0062f, dark, 16);
            s.Rod(G, new(0.0278f * side, bore, end + 0.026f), new(0.0281f * side, bore, end + 0.026f), 0.0042f, Hole, 16);
        }
        // A short rail under the guard, and the gas tube inside its slots.
        for (float z = end + 0.016f; z < front - guard * 0.6f; z += 0.0102f) s.Box(G, new(0, bore - 0.029f, z), new(0.02f, 0.004f, 0.0056f), dark, 0.001f);
        s.Box(G, new(0, bore - 0.0265f, (end + 0.012f + front - guard * 0.6f) / 2), new(0.016f, 0.004f, guard * 0.4f - 0.012f), dark, 0.001f);
        if (!optic)
        {
            IronSights(s, end + 0.02f);
        }

        // Curved magazine with pressed ribs, and the top round.
        var m = new Shapes();
        var line = Enumerable.Range(0, 7).Select(i => { float t = i / 6f; return new Vector2(-0.036f - 0.030f * t * t, -0.094f - (mag - 0.02f) * t); }).ToArray();
        Vector2[] outline = [.. line.Select(p => p + new Vector2(0.027f, 0)), .. line.Reverse().Select(p => p + new Vector2(-0.027f, 0.004f))];
        m.Plate(G, outline, 0, 0.0235f, new Color("3a3b3d"), 0.003f);
        foreach (int side in new[] { -1, 1 })
            foreach (float off in new[] { -0.013f, 0.0f, 0.013f })
                m.Tube(G, [.. line.Skip(2).Take(4).Select(p => new Vector3(0.0112f * side, p.Y, p.X + off))], [0.0022f], new Color("3a3b3d"), 6);
        m.Box(G, new(0, line[^1].Y - 0.003f, line[^1].X), new(0.028f, 0.009f, 0.062f), dark, 0.003f, 0, false, 0, new Basis(Vector3.Right, 0.12f));
        m.Tube(Surface.Metal, [new(0, -0.089f, -0.012f), new(0, -0.089f, -0.042f), new(0, -0.089f, -0.047f), new(0, -0.089f, -0.06f)], [0.0046f, 0.0046f, 0.003f, 0.0008f], Brass, 10);

        var bolt = new Shapes();
        bolt.Box(G, new(0.0208f, -0.055f, -0.004f), new(0.004f, 0.016f, 0.066f), worn, 0.0015f);
        Assemble(Made[key] = [s.Meshes(style, true).Single(), m.Meshes(style, true).Single(), bolt.Meshes(style, true).Single()]);
        return bore;
    }

    // Alpha says how much of it is metal.
    static readonly Color Steel = new("47484a"), DarkSteel = new("37383a"), Worn = new("6c6c69"), Hole = new("0b0c0d00"), Rubber = new("17181900");

    /// <summary>A short open pipe round the sight line.</summary>
    static void Ring(Shapes s, Vector3 at, float radius, float thick, float deep, Color tint, int around = 28)
    {
        Vector3[] path = [.. Enumerable.Range(0, around + 1).Select(i => at + new Vector3(Mathf.Cos(i * Mathf.Tau / around), Mathf.Sin(i * Mathf.Tau / around), 0) * (radius + thick / 2))];
        foreach (int z in new[] { -1, 0, 1 }) s.Tube(Surface.Weapon, [.. path.Select(p => p + new Vector3(0, 0, z * (deep - thick) / 2))], [thick / 2], tint, 8);
    }

    internal static void IronSights(Shapes front, float post, Shapes? rear = null)
    {
        var s = rear ?? front;
        // Flip-up sights: a ring close to the eye, and a post between ears with its top on the sight line.
        s.Box(Surface.Weapon, new(0, -0.0235f, 0.062f), new(0.027f, 0.009f, 0.026f), DarkSteel, 0.002f);
        Ring(s, new(0, 0, 0.056f), 0.0068f, 0.0017f, 0.0045f, DarkSteel);
        foreach (int side in new[] { -1, 1 })
        {
            s.Plate(Surface.Weapon, [new(0.05f, -0.021f), new(0.051f, -0.007f), new(0.054f, -0.003f), new(0.061f, -0.003f), new(0.066f, -0.021f)], 0.0098f * side, 0.0032f, DarkSteel, 0.0008f);
            front.Plate(Surface.Weapon, [new(post - 0.008f, -0.022f), new(post - 0.005f, 0.0005f), new(post + 0.004f, 0.0005f), new(post + 0.009f, -0.022f)], 0.0112f * side, 0.0024f, DarkSteel, 0.0007f);
            s.Rod(Surface.Weapon, new(0.0115f * side, -0.0225f, 0.067f), new(0.0155f * side, -0.0225f, 0.067f), 0.0042f, Worn.Darkened(0.3f), 12);
        }
        s.Box(Surface.Weapon, new(0, -0.0105f, 0.056f), new(0.006f, 0.0055f, 0.004f), DarkSteel, 0.0008f);
        s = front;
        s.Box(Surface.Weapon, new(0, -0.0235f, post), new(0.025f, 0.009f, 0.024f), DarkSteel, 0.002f);
        s.Rod(Surface.Weapon, new(0, -0.019f, post), new(0, -0.009f, post), 0.0021f, Steel, 10);
        s.Rod(Surface.Weapon, new(0, -0.009f, post), new(0, 0, post), 0.0011f, Hole, 8);
        s.Box(Surface.Glow, new(0, -0.0022f, post + 0.0012f), new(0.0012f, 0.0026f, 0.0004f), Mark.Darkened(0.2f), 0.0001f);
    }

    float DressedPistol(WeaponStats w, Color tint, bool optic, Style style)
    {
        float barrel = w.BarrelMm / 1000, mag = w.Look.MagazineMm / 1000, slide = barrel + 0.065f;
        const float back = 0.045f, bore = -0.0265f;
        const Surface G = Surface.Weapon;
        (Grip, Guard) = (new(0, -0.085f, 0.03f), new(-0.014f, -0.1f, 0.012f));
        (Well, Handle, Middle) = (new(0, -0.145f, 0.042f), new(0, -0.02f, 0.03f), new(0, -0.02f, -0.13f));
        (Muzzle, Butt) = (back - slide, back);
        var key = $"{style.Name}/pistol/{w.BarrelMm}/{w.Look.MagazineMm}/{w.Look.Tint}/{optic}";
        if (Made.TryGetValue(key, out var made)) { Assemble(made); return bore; }
        var fit = tint.Darkened(0.35f) with { A = 0 };
        float tip = back - slide;
        // Frame: dust cover with a rail, guard, trigger, grip with a swell for the palm.
        var s = new Shapes();
        s.Plate(G, [new(back - 0.002f, -0.0425f), new(back + 0.006f, -0.047f), new(back + 0.002f, -0.056f), new(tip + 0.012f, -0.061f), new(tip + 0.007f, -0.056f), new(tip + 0.007f, -0.0425f)], 0, 0.0245f, fit, 0.003f);
        s.Plate(G, [new(0.052f, -0.048f), new(0.039f, -0.064f), new(0.045f, -0.088f), new(0.055f, -0.112f), new(0.057f, -0.133f), new(0.02f, -0.14f), new(0.015f, -0.118f), new(0.006f, -0.088f), new(0.004f, -0.055f)], 0, 0.029f, fit, 0.0055f);
        s.Tube(G, [new(0, -0.088f, 0.007f), new(0, -0.091f, -0.01f), new(0, -0.088f, -0.032f), new(0, -0.076f, -0.039f), new(0, -0.058f, -0.041f)], [0.0042f], fit, 10);
        s.Tube(G, [new(0, -0.056f, -0.012f), new(0, -0.067f, -0.016f), new(0, -0.079f, -0.012f)], [0.0032f], Hole, 8);
        foreach (int side in new[] { -1, 1 })
        {
            // Stippled panel, slide catch and pins.
            for (int i = 0; i < 6; i++) for (int k = 0; k < 4; k++) s.Box(G, new(0.0146f * side, -0.084f - i * 0.0078f, 0.0205f + k * 0.0068f + i * 0.0026f), new(0.0014f, 0.0042f, 0.0038f), fit.Darkened(0.2f), 0.0006f, 0, false, 0, new Basis(Vector3.Right, 0.78f));
            s.Rod(G, new(0.011f * side, -0.05f, 0.014f), new(0.0135f * side, -0.05f, 0.014f), 0.002f, Worn, 8);
            s.Rod(G, new(0.011f * side, -0.052f, -0.024f), new(0.0135f * side, -0.052f, -0.024f), 0.002f, Worn, 8);
        }
        s.Box(G, new(-0.0135f, -0.046f, -0.006f), new(0.003f, 0.005f, 0.026f), DarkSteel, 0.001f);
        s.Box(G, new(-0.0145f, -0.072f, 0.006f), new(0.003f, 0.007f, 0.007f), DarkSteel, 0.0015f);
        for (int i = 0; i < 3; i++) s.Box(G, new(0, -0.0615f, tip + 0.022f + i * 0.0102f), new(0.02f, 0.004f, 0.0055f), fit, 0.001f);
        s.Rod(G, new(0, bore, back - 0.05f), new(0, bore, tip - 0.0015f), 0.0066f, Worn, 20);
        s.Rod(G, new(0, bore, tip - 0.0018f), new(0, bore, tip), 0.0046f, Hole, 16);
        // Slide with a flat top, serrations front and back, and the port.
        var b = new Shapes();
        b.Plate(G, [new(back, -0.0135f), new(back + 0.001f, -0.041f), new(tip, -0.0415f), new(tip, -0.016f), new(tip + 0.006f, -0.012f), new(back - 0.004f, -0.0115f)], 0, 0.0258f, Steel, 0.0042f);
        foreach (int side in new[] { -1, 1 })
        {
            for (int i = 0; i < 8; i++) b.Box(G, new(0.0128f * side, -0.0285f, back - 0.006f - i * 0.0036f), new(0.0009f, 0.02f, 0.0014f), Hole, 0.0002f, 0, false, 0, new Basis(Vector3.Right, 0.12f));
            for (int i = 0; i < 5; i++) b.Box(G, new(0.0128f * side, -0.0285f, tip + 0.012f + i * 0.0036f), new(0.0009f, 0.018f, 0.0014f), Hole, 0.0002f, 0, false, 0, new Basis(Vector3.Right, 0.12f));
        }
        b.Box(G, new(0.0085f, -0.0155f, -0.03f), new(0.0095f, 0.0085f, 0.032f), Hole, 0.0005f);
        b.Box(G, new(0.0064f, -0.0165f, -0.03f), new(0.0095f, 0.0085f, 0.029f), Worn, 0.0015f);
        b.Box(G, new(0.0128f, -0.0225f, -0.01f), new(0.002f, 0.004f, 0.012f), DarkSteel, 0.0008f);
        b.Rod(G, new(0, -0.0345f, tip - 0.0006f), new(0, -0.0345f, tip + 0.001f), 0.0036f, DarkSteel, 12);
        if (!optic)
        {
            foreach (int side in new[] { -1, 1 })
            {
                b.Box(G, new(0.0062f * side, -0.0065f, 0.035f), new(0.0072f, 0.013f, 0.0085f), DarkSteel, 0.001f);
                b.Box(Surface.Glow, new(0.0058f * side, -0.0042f, 0.0394f), new(0.0019f, 0.0019f, 0.0004f), new("c9cbb8"), 0.0002f);
            }
            b.Box(G, new(0, -0.0065f, tip + 0.012f), new(0.0036f, 0.013f, 0.007f), DarkSteel, 0.0006f);
            b.Box(Surface.Glow, new(0, -0.0026f, tip + 0.0157f), new(0.002f, 0.002f, 0.0004f), new("c9cbb8"), 0.0002f);
        }
        // Magazine, leaning with the grip, with its floor plate.
        var m = new Shapes();
        Vector2 top = new(0.028f, -0.05f), low = top + new Vector2(0.18f, -1).Normalized() * (mag - 0.008f), half = new(0.0155f, 0);
        m.Plate(G, [top - half, top + half, low + half, low - half], 0, 0.0205f, Steel, 0.002f);
        m.Box(G, new(0, low.Y - 0.003f, low.X), new(0.0265f, 0.0085f, 0.04f), fit, 0.003f, 0, false, 0, new Basis(Vector3.Right, 0.2f));
        m.Tube(Surface.Metal, [new(0, -0.0475f, 0.041f), new(0, -0.0475f, 0.025f), new(0, -0.046f, 0.019f), new(0, -0.045f, 0.0155f)], [0.0048f, 0.0048f, 0.0044f, 0.0015f], Brass, 12);
        Assemble(Made[key] = [s.Meshes(style, true).Single(), m.Meshes(style, true).Single(), b.Meshes(style, true).Single()]);
        return bore;
    }

    /// <summary>Something fitted to the weapon. The same one is only made once.</summary>
    static void Fit(Node3D on, string name, Style style, Action<Shapes> make)
    {
        var key = $"{style.Name}/{name}";
        if (!Made.TryGetValue(key, out var made))
        {
            var s = new Shapes();
            make(s);
            Made[key] = made = [s.Meshes(style, true).Single()];
        }
        Shapes.Show(on, made[0]);
    }

    void DressedEnds(HashSet<Fitting> fitted, float bore, Style style)
    {
        const Surface G = Surface.Weapon;
        float m = Muzzle;
        if (fitted.Contains(Fitting.Suppressor))
        {
            Fit(this, $"suppressor/{m}/{bore}", style, s =>
            {
                s.Tube(G, [new(0, bore, m + 0.012f), new(0, bore, m + 0.008f), new(0, bore, m - 0.006f), new(0, bore, m - 0.01f), new(0, bore, m - 0.155f), new(0, bore, m - 0.16f)], [0.014f, 0.0165f, 0.0165f, 0.0195f, 0.0195f, 0.017f], DarkSteel, 28);
                for (int i = 0; i < 3; i++) s.Rod(G, new(0, bore, m - 0.02f - i * 0.006f), new(0, bore, m - 0.0225f - i * 0.006f), 0.0199f, Hole, 28);
                for (int i = 0; i < 12; i++) { float a = i * Mathf.Tau / 12; s.Box(G, new(Mathf.Cos(a) * 0.0165f, bore + Mathf.Sin(a) * 0.0165f, m + 0.001f), new(0.0018f, 0.0025f, 0.012f), Steel, 0.0005f, 0, false, 0, new Basis(Vector3.Back, a)); }
                s.Rod(G, new(0, bore, m - 0.1606f), new(0, bore, m - 0.158f), 0.006f, Hole, 16);
            });
            Muzzle -= 0.16f;
        }
        if (fitted.Contains(Fitting.Brake))
        {
            Fit(this, $"brake/{m}/{bore}", style, s =>
            {
                s.Tube(G, [new(0, bore, m + 0.01f), new(0, bore, m + 0.006f), new(0, bore, m - 0.046f), new(0, bore, m - 0.05f)], [0.011f, 0.0135f, 0.0135f, 0.0115f], Steel, 20);
                for (int i = 0; i < 3; i++) foreach (int side in new[] { -1, 1 }) s.Box(G, new(0.0115f * side, bore + 0.001f, m - 0.008f - i * 0.0135f), new(0.0052f, 0.0125f, 0.0075f), Hole, 0.0008f);
                s.Rod(G, new(0, bore, m - 0.0506f), new(0, bore, m - 0.049f), 0.0055f, Hole, 14);
            });
            Muzzle -= 0.05f;
        }
        if (fitted.Contains(Fitting.Grip))
        {
            float z = Guard.Z - 0.03f;
            Fit(this, $"grip/{z}", style, s =>
            {
                s.Box(G, new(0, -0.0905f, z), new(0.026f, 0.01f, 0.044f), DarkSteel, 0.002f);
                s.Tube(G, [new(0, -0.093f, z), new(0, -0.1f, z), new(0, -0.125f, z + 0.002f), new(0, -0.15f, z + 0.003f), new(0, -0.162f, z + 0.003f), new(0, -0.165f, z + 0.003f)], [0.0155f, 0.0135f, 0.0145f, 0.0135f, 0.0145f, 0.012f], Rubber.Lightened(0.03f) with { A = 0 }, 18);
                for (int i = 0; i < 5; i++) s.Rod(G, new(0, -0.112f - i * 0.0085f, z + 0.002f), new(0, -0.1145f - i * 0.0085f, z + 0.002f), 0.0153f, Hole, 18);
            });
        }
    }

    void DressedDot(Style style)
    {
        const Surface G = Surface.Weapon;
        Fit(this, "dot", style, s =>
        {
            s.Box(G, new(0, -0.0255f, 0.002f), new(0.0285f, 0.0085f, 0.056f), DarkSteel, 0.002f);
            s.Plate(G, [new(-0.026f, -0.0215f), new(-0.02f, -0.0165f), new(0.022f, -0.0165f), new(0.03f, -0.0215f)], 0, 0.034f, Steel, 0.0025f);
            // A hooded window: thin posts, a heavier roof, the lens frame leaning forward.
            foreach (int side in new[] { -1, 1 })
            {
                s.Plate(G, [new(-0.024f, -0.018f), new(-0.021f, 0.021f), new(-0.016f, 0.0245f), new(0.0f, 0.0225f), new(0.006f, 0.008f), new(0.016f, -0.006f), new(0.018f, -0.018f)], 0.0198f * side, 0.0032f, DarkSteel, 0.001f);
                s.Rod(G, new(0.0205f * side, -0.0105f, 0.006f), new(0.0232f * side, -0.0105f, 0.006f), 0.0046f, Steel, 16);
                s.Rod(G, new(0.012f * side, -0.0268f, 0.02f), new(0.0165f * side, -0.0268f, 0.02f), 0.0042f, Worn.Darkened(0.2f), 6);
            }
            s.Plate(G, [new(-0.022f, 0.0205f), new(-0.017f, 0.0245f), new(0.0f, 0.0235f), new(0.001f, 0.0212f)], 0, 0.0425f, DarkSteel, 0.001f);
            s.Box(G, new(0, -0.0155f, -0.012f), new(0.03f, 0.003f, 0.012f), Hole, 0.0008f);
        });
        AddChild(new MeshInstance3D
        {
            Position = new(0, 0.002f, -0.016f), Mesh = new BoxMesh { Size = new(0.0365f, 0.039f, 0.0006f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new(0.35f, 0.55f, 0.62f, 0.07f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.05f, MetallicSpecular = 0.5f },
        });
        AddChild(new MeshInstance3D
        {
            Position = new(0, 0.002f, -0.0155f), Mesh = new QuadMesh { Size = new(0.0365f, 0.039f), CenterOffset = new(0, 0, 0) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/dot.gdshader") },
        });
    }

    void DressedScope(Style style)
    {
        const Surface G = Surface.Weapon;
        Fit(_tube, "scope", style, s =>
        {
            s.Tube(G, [new(0, 0, 0.06f), new(0, 0, 0.045f), new(0, 0, -0.055f), new(0, 0, -0.075f), new(0, 0, -0.11f), new(0, 0, -0.113f)], [0.021f, 0.0162f, 0.0162f, 0.0245f, 0.0255f, 0.0235f], DarkSteel, 32);
            foreach (int z in new[] { -1, 1 })
            {
                float at = 0.002f + 0.034f * z;
                s.Rod(G, new(0, 0, at - 0.007f), new(0, 0, at + 0.007f), 0.0195f, Steel, 24);
                s.Box(G, new(0, -0.022f, at), new(0.021f, 0.014f, 0.015f), Steel, 0.002f);
                foreach (int side in new[] { -1, 1 }) s.Box(G, new(0.0195f * side, 0, at), new(0.006f, 0.0125f, 0.0125f), Steel, 0.0015f);
                foreach (int side in new[] { -1, 1 }) s.Rod(G, new(0.0195f * side, 0.006f, at), new(0.0195f * side, 0.0075f, at), 0.0028f, Worn, 6);
            }
            s.Box(G, new(0, 0.0165f, 0.002f), new(0.02f, 0.006f, 0.022f), DarkSteel, 0.002f);
            foreach (var way in new[] { Vector3.Up, Vector3.Right })
            {
                s.Rod(G, way * 0.014f + new Vector3(0, 0, 0.002f), way * 0.031f + new Vector3(0, 0, 0.002f), 0.0098f, Steel, 24);
                for (int i = 0; i < 16; i++) { float a = i * Mathf.Tau / 16; var side = way == Vector3.Up ? new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) : new Vector3(0, Mathf.Cos(a), Mathf.Sin(a)); s.Box(G, way * 0.025f + side * 0.0098f + new Vector3(0, 0, 0.002f), way == Vector3.Up ? new(0.0014f, 0.01f, 0.0014f) : new(0.01f, 0.0014f, 0.0014f), Hole, 0.0003f); }
            }
            s.Rod(Surface.Glass, new(0, 0, 0.0602f), new(0, 0, 0.0608f), 0.0195f, new("1c2530"), 32);
            s.Rod(Surface.Glass, new(0, 0, -0.1132f), new(0, 0, -0.1125f), 0.0228f, new("2c3a52"), 32);
        });
        // The eyepiece, which stays when looking through.
        Fit(this, "eyepiece", style, s =>
        {
            s.Tube(G, [new(0, 0, 0.06f), new(0, 0, 0.064f), new(0, 0, Eyepiece - 0.004f), new(0, 0, Eyepiece)], [0.0235f, 0.0262f, 0.0272f, 0.0262f], DarkSteel, 40, false, 1, 0, false);
            for (int i = 0; i < 24; i++) { float a = i * Mathf.Tau / 24; s.Box(G, new(Mathf.Cos(a) * 0.0268f, Mathf.Sin(a) * 0.0268f, 0.075f), new(0.0016f, 0.003f, 0.013f), Rubber, 0.0006f, 0, false, 0, new Basis(Vector3.Back, a)); }
            Ring(s, new(0, 0, Eyepiece - 0.001f), LensRadius, 0.0038f, 0.006f, Rubber, 40);
        });
        _view = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/scope.gdshader"), RenderPriority = 100 };
        _view.SetShaderParameter("radius", LensRadius);
        _reticle.AddChild(new MeshInstance3D { Position = new(0, 0, Eyepiece), Mesh = new QuadMesh { Size = Vector2.One * (LensRadius * 2.2f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = _view, CustomAabb = new(Vector3.One * -3, Vector3.One * 6) });
    }

    /// <summary>Where a scope ends toward the eye, and how wide its glass is.</summary>
    public const float Eyepiece = 0.09f;
    const float LensRadius = 0.0225f;
    static readonly Dictionary<Shader, Shader> SeenThrough = [];
    ShaderMaterial? _view, _around;
    CanvasLayer? _edge;
    readonly List<ShaderMaterial> _cut = [];

    /// <summary>For the weapon in the player's own hands: what is between a scope's glass and the target is left out while looking through it, the weapon and the arms alike.</summary>
    public void SeeThrough(IEnumerable<Node3D> arms)
    {
        if (_view is null) return;
        _around = new ShaderMaterial { Shader = GD.Load<Shader>("res://look/around.gdshader") };
        var sheet = new ColorRect { Material = _around, MouseFilter = Control.MouseFilterEnum.Ignore };
        sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // Over the view and under everything written on it.
        AddChild(_edge = new CanvasLayer { Layer = -1, Visible = false });
        _edge.AddChild(sheet);
        var done = new Dictionary<ShaderMaterial, ShaderMaterial>();
        foreach (var node in arms.Append(this).SelectMany(n => n.FindChildren("*", nameof(MeshInstance3D), true, false)).Cast<MeshInstance3D>())
            for (int i = 0; i < node.Mesh.GetSurfaceCount(); i++)
            {
                if (node.MaterialOverride is not null || node.Mesh.SurfaceGetMaterial(i) is not ShaderMaterial plain) continue;
                if (!done.TryGetValue(plain, out var cut))
                {
                    done[plain] = cut = (ShaderMaterial)plain.Duplicate();
                    if (!SeenThrough.TryGetValue(plain.Shader, out var shader)) SeenThrough[plain.Shader] = shader = new Shader { Code = plain.Shader.Code.Replace("void fragment() {", """
                        uniform vec3 lens_at;
                        uniform vec3 lens_way;
                        uniform float lens_wide = 0.0;
                        void fragment() {
                            if (lens_wide > 0.0) {
                                vec3 ray = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD;
                                float share = dot(lens_at - CAMERA_POSITION_WORLD, lens_way) / dot(ray, lens_way);
                                if (share > 0.0 && share < 1.0 && length(CAMERA_POSITION_WORLD + ray * share - lens_at) < lens_wide) discard;
                            }
                        """) };
                    cut.Shader = shader;
                    _cut.Add(cut);
                }
                node.SetSurfaceOverrideMaterial(i, cut);
            }
    }

    /// <summary>Keeps the soft edge round the glass once the camera is where it will be for this frame.</summary>
    public override void _Process(double delta)
    {
        if (_edge is null || _around is null) return;
        _edge.Visible = _reticle.IsVisibleInTree();
        if (!_edge.Visible || GetViewport().GetCamera3D() is not { } camera) return;
        var screen = GetViewport().GetVisibleRect().Size;
        var middle = camera.UnprojectPosition(GlobalTransform * new Vector3(0, 0, Eyepiece));
        _around.SetShaderParameter("centre", middle / screen);
        _around.SetShaderParameter("radius", camera.UnprojectPosition(GlobalTransform * new Vector3(0, LensRadius, Eyepiece)).DistanceTo(middle) / screen.Y);
    }

    /// <summary>How settled the eye is behind the glass, and how far a shot has thrown it off, in lens widths.</summary>
    public void Look(float aim, Vector2 slip)
    {
        _view?.SetShaderParameter("aim", aim);
        _around?.SetShaderParameter("aim", aim);
        _view?.SetShaderParameter("slip", slip);
        foreach (var cut in _cut)
        {
            cut.SetShaderParameter("lens_wide", _reticle.Visible ? LensRadius : 0);
            if (!_reticle.Visible) continue;
            cut.SetShaderParameter("lens_at", GlobalTransform * new Vector3(0, 0, Eyepiece));
            cut.SetShaderParameter("lens_way", -GlobalBasis.Z);
        }
    }
}
