using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Clothes, gear and hands. Each piece follows one hit box, so what shows is still what can be hit, give or take a strap.</summary>
public static class People
{
    /// <param name="index">Which of <see cref="Hitbox.Parts"/> this is.</param>
    public static Node3D Part(int index, Vector3 half, bool foe, Color team, Armor armor, Zone zone, Style style)
    {
        var node = new Node3D();
        var s = new Shapes();
        const Surface F = Surface.Cloth, G = Surface.Gear;
        // Friends wear a uniform, a helmet and a team color on the arms. Foes wear mixed clothes, a wrapped head and no color.
        Color skin = style.Pick("d9a27a", "a87a5c"), shirt = foe ? style.Pick("8a4f42", "6b5247") : style.Pick("8f9f78", "8b8c70"), trousers = foe ? style.Pick("5d6470", "5a5852") : shirt.Darkened(0.12f),
            gear = foe ? style.Pick("5a4a36", "4a4234") : style.Pick("5f6b4a", "62634c"), dark = style.Pick("33363a", "2b2a28"), scarf = style.Pick("e8d9b8", "b5a688");
        bool worn = armor.Over(zone) is not null;
        float hx = half.X, hy = half.Y, hz = half.Z;
        switch (index)
        {
            case 0:
                s.Rod(F, new(0, -hy * 1.55f, 0.015f), new(0, -hy * 0.5f, 0.01f), 0.052f, foe ? scarf : skin, 12);
                s.Blob(G, new(0, -0.005f, -0.002f), new(0.076f, hy * 1.02f, 0.097f), skin, 0.1f, 18, 14, null, 1.04f, 0.8f);
                s.Tube(G, [new(0, 0.014f, -0.094f), new(0, -0.014f, -0.113f), new(0, -0.022f, -0.098f)], [0.007f, 0.012f, 0.009f], skin, 8, true);
                foreach (int e in new[] { -1, 1 }) { s.Blob(G, new(0.031f * e, 0.012f, -0.086f), new(0.013f, 0.007f, 0.008f), new("1a1614"), 0, 8, 6); s.Blob(G, new(0.032f * e, 0.029f, -0.09f), new(0.018f, 0.005f, 0.007f), new("2c211b"), 0, 8, 5); }
                if (foe || !worn)
                {
                    // A scarf wound round the head and lower face.
                    s.Blob(F, new(0, 0.045f, 0.008f), new(0.094f, 0.078f, 0.114f), scarf, 0.05f, 18, 10, new Basis(Vector3.Right, 0.18f));
                    for (int i = 0; i < 3; i++) Ring(s, F, new(0, 0.036f + i * 0.021f, 0.006f), 0.09f - i * 0.004f, 0.112f - i * 0.006f, 0.015f, scarf.Darkened(0.05f * i), 0.16f + i * 0.08f, 0.1f * (i - 1));
                    s.Blob(F, new(0, -0.057f, -0.018f), new(0.084f, 0.055f, 0.1f), scarf.Darkened(0.08f), 0.1f, 16, 9);
                    for (int i = 0; i < 2; i++) Ring(s, F, new(0, -0.098f - i * 0.022f, 0), 0.083f + i * 0.012f, 0.095f + i * 0.01f, 0.021f, scarf.Darkened(0.12f), 0.1f, 0.08f);
                }
                else
                {
                    s.Blob(G, new(0, 0.018f, 0.012f), new(0.112f, 0.118f, 0.134f), gear, 0.12f, 24, 12, new Basis(Vector3.Right, 0.06f), 1, 1.02f, 0, 0.44f);
                    Ring(s, G, new(0, 0.02f, 0.012f), 0.11f, 0.132f, 0.006f, gear.Darkened(0.25f), 0.06f, 0);
                    s.Box(G, new(0, 0.075f, -0.118f), new(0.044f, 0.038f, 0.016f), dark, 0.005f);
                    foreach (int e in new[] { -1, 1 })
                    {
                        s.Box(G, new(0.111f * e, 0.028f, 0.01f), new(0.012f, 0.016f, 0.1f), dark, 0.003f);
                        s.Blob(G, new(0.083f * e, -0.012f, 0.012f), new(0.02f, 0.042f, 0.034f), dark, 0.25f, 12, 8);
                        s.Tube(F, [new(0.084f * e, 0.01f, -0.03f), new(0.062f * e, -0.075f, -0.05f), new(0, -0.112f, -0.056f)], [0.0055f], dark, 5);
                    }
                    // Goggles pushed up over the rim.
                    s.Blob(Surface.Glass, new(0, 0.052f, -0.117f), new(0.07f, 0.025f, 0.03f), new("2a2620"), 0.3f, 14, 8);
                    Ring(s, F, new(0, 0.055f, 0.012f), 0.114f, 0.136f, 0.011f, dark, 0.1f, 0);
                }
                break;
            case 1:
                s.Blob(F, new(0, -0.005f, 0), new(hx * 1.06f, hy * 1.12f, hz * 1.0f), shirt, 0.3f, 22, 14, null, 0.86f, 0.94f);
                s.Blob(F, new(0, hy * 0.9f, 0.01f), new(0.105f, 0.055f, 0.085f), foe ? scarf.Darkened(0.1f) : shirt.Darkened(0.1f), 0.1f, 16, 8);
                s.Blob(F, new(0, hy * 0.66f, 0), new(0.205f, 0.085f, 0.09f), shirt, 0.12f, 18, 9);
                Vest(s, half, gear, dark, worn, foe);
                break;
            case 2:
                s.Blob(F, default, new(hx * 1.06f, hy * 1.55f, hz * 1.04f), shirt.Darkened(0.05f), 0.45f, 20, 10);
                if (worn) s.Box(F, new(0, 0.02f, 0), new(hx * 2.12f, hy * 1.75f, hz * 2.16f), gear.Darkened(0.04f), 0.05f);
                break;
            case 3:
                s.Blob(F, new(0, -0.02f, 0), new(hx * 1.04f, hy * 2.3f, hz * 1.08f), trousers, 0.4f, 18, 9, null, 1, 0.85f);
                Ring(s, F, new(0, hy * 0.75f, 0), hx * 1.07f, hz * 1.13f, 0.02f, dark, 0, 0);
                foreach (int e in new[] { -1, 1 }) { s.Box(F, new(0.12f * e, 0.02f, -hz - 0.025f), new(0.075f, 0.1f, 0.05f), gear, 0.012f); s.Box(F, new((hx + 0.03f) * e, -0.01f, 0.02f), new(0.055f, 0.14f, 0.11f), gear.Darkened(0.1f), 0.014f); }
                s.Box(G, new(0, hy * 0.75f, -hz * 1.18f), new(0.05f, 0.036f, 0.014f), dark.Lightened(0.15f), 0.004f);
                break;
            case 4 or 7:
                s.Blob(F, default, new(hx * 1.08f, hy * 1.4f, hz * 1.08f), shirt, 0.05f, 16, 10, null, 1, 0.94f);
                if (!foe) Ring(s, F, new(0, -hy * 0.7f, 0), hx * 1.13f, hz * 1.13f, 0.017f, team, 0, 0);
                if (worn) s.Blob(F, new(0, 0.01f, 0), new(hx * 1.3f, hy * 1.1f, hz * 1.28f), gear, 0.3f, 14, 9);
                break;
            case 5 or 8:
                Limb(s, F, hx * 1.02f, hz * 0.98f, hy, 0.86f, shirt);
                break;
            case 6 or 9:
                bool rolled = foe;
                Limb(s, F, hx * 1.16f, hz * 1.16f, hy, 0.78f, rolled ? shirt : shirt.Darkened(0.04f));
                Ring(s, F, new(0, -hy * 0.72f, 0), hx * 0.96f, hz * 0.96f, 0.009f, dark, 0, 0);
                // A gloved fist closed round whatever it holds.
                var glove = foe ? skin : dark.Lightened(0.08f);
                float side = index == 6 ? 1 : -1;
                s.Blob(G, new(0, -hy - 0.028f, -0.004f), new(0.036f, 0.05f, 0.042f), glove, 0.3f, 14, 9);
                for (int i = 0; i < 4; i++) s.Tube(G, [new(0.02f * side, -hy - 0.012f - i * 0.019f, -0.036f), new(-0.008f * side, -hy - 0.014f - i * 0.019f, -0.052f), new(-0.034f * side, -hy - 0.016f - i * 0.019f, -0.034f)], [0.0098f], glove, 7, true);
                break;
            case 10 or 13:
                Limb(s, F, hx * 1.06f, hz * 1.06f, hy, 0.8f, trousers);
                float o = index == 10 ? 1 : -1;
                s.Box(F, new(hx * 1.02f * o, -0.02f, 0), new(0.04f, 0.17f, 0.12f), trousers.Darkened(0.12f), 0.014f);
                s.Box(F, new(hx * 1.04f * o, 0.05f, 0), new(0.042f, 0.05f, 0.125f), trousers.Darkened(0.06f), 0.01f);
                break;
            case 11 or 14:
                Limb(s, F, hx * 1.1f, hz * 1.1f, hy, 0.76f, trousers);
                s.Blob(foe ? F : G, new(0, hy * 0.86f, -hz * 0.75f), new(0.056f, 0.075f, 0.04f), foe ? trousers.Darkened(0.12f) : dark, 0.35f, 14, 9);
                s.Rod(F, new(0, -hy, 0), new(0, -hy + 0.16f, 0), hx * 0.92f, foe ? style.Pick("7a5a3c", "5f4a38") : style.Pick("9a7a52", "82694c"), 14, hx * 0.98f);
                break;
            default:
                var boot = foe ? style.Pick("7a5a3c", "5f4a38") : style.Pick("9a7a52", "82694c");
                s.Blob(G, new(0, 0.004f, -0.005f), new(hx * 0.98f, hy * 1.05f, hz * 1.02f), boot, 0.35f, 16, 9, null, 0.86f, 1);
                s.Blob(G, new(0, 0.045f, 0.055f), new(hx * 0.98f, 0.065f, 0.064f), boot, 0.3f, 14, 8);
                s.Box(G, new(0, -hy + 0.008f, 0), new(hx * 1.86f, 0.022f, hz * 1.9f), new("231f1c"), 0.01f);
                for (int i = 0; i < 4; i++) s.Rod(F, new(-0.026f, 0.05f - i * 0.004f, -0.005f - i * 0.022f), new(0.026f, 0.05f - i * 0.004f, -0.005f - i * 0.022f), 0.0035f, dark, 5);
                break;
        }
        s.AddTo(node, style, moves: true);
        return node;
    }

    static void Limb(Shapes s, Surface f, float x, float z, float hy, float end, Color c)
    {
        // Ridges in the sleeve read as folds.
        const int n = 11;
        var path = Enumerable.Range(0, n).Select(i => new Vector3(0, Mathf.Lerp(hy, -hy, i / (n - 1f)), 0)).ToArray();
        var radii = Enumerable.Range(0, n).Select(i => x * Mathf.Lerp(1, end, i / (n - 1f)) * (1 + 0.045f * Mathf.Sin(i * 2.3f))).ToArray();
        s.Tube(f, path, radii, c, 14, true, z / x);
    }

    static void Ring(Shapes s, Surface f, Vector3 at, float rx, float rz, float thick, Color c, float tilt, float roll)
    {
        var turn = new Basis(Vector3.Right, tilt) * new Basis(Vector3.Back, roll);
        s.Tube(f, [.. Enumerable.Range(0, 25).Select(i => { var a = i * Mathf.Tau / 24; return at + turn * new Vector3(Mathf.Cos(a) * rx, 0, Mathf.Sin(a) * rz); })], [thick], c, 7, false, 1, 0, false);
    }

    static void Vest(Shapes s, Vector3 half, Color gear, Color dark, bool plates, bool foe)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        float hy = half.Y, hz = half.Z;
        foreach (int e in new[] { -1, 1 })
            s.Tube(F, [new(0.105f * e, hy * 0.35f, -hz * 0.98f), new(0.112f * e, hy * 0.98f, -hz * 0.62f), new(0.114f * e, hy * 1.07f, 0), new(0.112f * e, hy * 0.98f, hz * 0.62f), new(0.105f * e, hy * 0.35f, hz * 0.98f)], [0.024f], gear.Darkened(0.08f), 8, false, 0.8f);
        if (plates)
        {
            foreach (int z in new[] { -1, 1 }) s.Box(F, new(0, -0.02f, (hz + 0.008f) * z), new(0.29f, hy * 1.72f, 0.05f), gear, 0.02f, 0, false, 0, new Basis(Vector3.Right, 0.05f * z), 0.86f);
            foreach (int e in new[] { -1, 1 }) s.Box(F, new((half.X + 0.004f) * e, -0.08f, 0), new(0.035f, 0.14f, hz * 1.9f), gear.Darkened(0.06f), 0.014f);
        }
        // Magazine pouches across the front, a radio and a pack.
        for (int i = 0; i < 3; i++)
        {
            float x = (i - 1) * 0.088f;
            s.Box(F, new(x, -0.085f, -hz - 0.052f), new(0.078f, 0.135f, 0.044f), gear.Darkened(0.05f * (i % 2)), 0.012f);
            s.Box(F, new(x, -0.03f, -hz - 0.057f), new(0.08f, 0.045f, 0.048f), gear.Darkened(0.14f), 0.01f);
        }
        if (!foe)
        {
            s.Box(G, new(0.1f, 0.075f, -hz - 0.04f), new(0.055f, 0.1f, 0.034f), dark, 0.008f);
            s.Rod(G, new(0.115f, 0.12f, -hz - 0.04f), new(0.13f, 0.29f, -hz - 0.01f), 0.004f, dark, 6);
            s.Box(F, new(-0.07f, 0.085f, -hz - 0.03f), new(0.09f, 0.05f, 0.02f), gear.Lightened(0.08f), 0.006f);
            s.Box(F, new(0, 0.0f, hz + 0.085f), new(0.25f, 0.31f, 0.12f), gear.Darkened(0.05f), 0.04f);
            s.Box(F, new(0, -0.05f, hz + 0.15f), new(0.18f, 0.15f, 0.04f), gear.Darkened(0.12f), 0.018f);
        }
    }

    /// <summary>First-person arm pieces: upper arm, forearm and glove, right then left. Sizes match the plain boxes.</summary>
    public static Node3D Sleeve(int piece, Color team, Style style)
    {
        var node = new Node3D();
        var s = new Shapes();
        Color cloth = style.Pick("8f9f78", "85866a"), glove = style.Pick("4a4f55", "4a463e");
        const Surface F = Surface.Cloth, G = Surface.Gear;
        switch (piece % 3)
        {
            case 0: Limb(s, F, 0.052f, 0.055f, 0.15f, 0.85f, cloth); break;
            case 1:
                Limb(s, F, 0.044f, 0.045f, 0.135f, 0.74f, cloth);
                Ring(s, F, new(0, 0.07f, 0), 0.0435f, 0.045f, 0.004f, team, 0.06f, 0);
                Ring(s, F, new(0, -0.112f, 0), 0.034f, 0.035f, 0.0075f, glove, 0, 0);
                Ring(s, F, new(0, -0.126f, 0), 0.032f, 0.033f, 0.007f, glove, 0, 0);
                break;
            default:
                bool left = piece == 5;
                if (left)
                {
                    // Under the handguard, fingers coming up the far side and the thumb up the near one.
                    s.Blob(G, new(0.002f, 0.006f, 0.006f), new(0.034f, 0.017f, 0.05f), glove, 0.35f, 18, 10);
                    s.Blob(G, new(-0.004f, -0.006f, 0.008f), new(0.037f, 0.018f, 0.051f), glove, 0.35f, 18, 10);
                    for (int i = 0; i < 4; i++)
                    {
                        float z = -0.036f + i * 0.0215f, l = i == 3 ? 0.85f : 1;
                        s.Tube(G, [new(0.018f, 0.0f, z), new(0.036f, 0.014f, z - 0.003f), new(0.041f, 0.034f * l, z - 0.004f), new(0.033f, 0.054f * l, z - 0.005f)], [0.0112f, 0.0108f, 0.0098f, 0.0085f], glove, 10, true);
                        s.Blob(G, new(0.0375f, 0.011f, z - 0.003f), new(0.0118f, 0.0118f, 0.0108f), glove.Darkened(0.12f), 0.1f, 9, 6);
                    }
                    s.Tube(G, [new(-0.022f, -0.002f, 0.03f), new(-0.035f, 0.006f, 0.014f), new(-0.037f, 0.013f, -0.002f), new(-0.034f, 0.018f, -0.016f)], [0.0145f, 0.013f, 0.0112f, 0.009f], glove, 10, true);
                }
                else
                {
                    // Round the grip: the web behind it, three fingers in front and one along the trigger.
                    s.Blob(G, new(0.022f, 0.0f, 0.012f), new(0.017f, 0.043f, 0.034f), glove, 0.35f, 16, 10, new Basis(Vector3.Right, -0.35f));
                    s.Blob(G, new(0.004f, 0.012f, 0.036f), new(0.024f, 0.034f, 0.017f), glove, 0.3f, 14, 9, new Basis(Vector3.Right, -0.35f));
                    for (int i = 0; i < 3; i++)
                    {
                        float y = 0.0f - i * 0.0205f, z = i * 0.0075f;
                        s.Tube(G, [new(0.026f, y, z), new(0.025f, y, z - 0.026f), new(0.004f, y - 0.001f, z - 0.041f), new(-0.02f, y - 0.002f, z - 0.028f), new(-0.021f, y - 0.002f, z - 0.01f)], [0.0112f, 0.011f, 0.0105f, 0.0098f, 0.009f], glove, 10, true);
                    }
                    s.Tube(G, [new(0.028f, 0.02f, 0), new(0.027f, 0.029f, -0.032f), new(0.023f, 0.026f, -0.06f), new(0.012f, 0.018f, -0.07f)], [0.0112f, 0.0105f, 0.0095f, 0.0082f], glove, 10, true);
                    s.Tube(G, [new(0.006f, 0.03f, 0.038f), new(-0.018f, 0.034f, 0.022f), new(-0.026f, 0.03f, -0.004f), new(-0.025f, 0.024f, -0.022f)], [0.0135f, 0.0125f, 0.011f, 0.009f], glove, 10, true);
                }
                break;
        }
        s.AddTo(node, style, moves: true, shadow: false);
        return node;
    }
}
