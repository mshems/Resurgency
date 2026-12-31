using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Clothes, gear and hands. Each piece follows one hit box, so what shows is still what can be hit, give or take a strap.</summary>
public static class People
{
    static readonly Dictionary<string, (ArrayMesh Mesh, Skin Skin)> Made = [];

    /// <summary>How the body stands when nobody moves it: the usual hit boxes, but with the arms hanging, which bends best both ways.</summary>
    static Transform3D[] Rest(MovementStats m, out Sim.Part[] parts, out Vector3[] joints)
    {
        parts = Hitbox.Parts(new Pose { Height = m.StandHeight, Grounded = true }, m);
        var rest = parts.Select(p => new Transform3D(new Basis(new Quaternion(p.Turn.X, p.Turn.Y, p.Turn.Z, p.Turn.W)), p.Centre.G())).ToArray();
        joints = new Vector3[10];
        for (int k = 0; k < 2; k++)
        {
            float side = k == 0 ? 1 : -1;
            Vector3 shoulder = new(0.215f * side, 0.81f * 1.75f, 0), elbow = shoulder + new Vector3(0.09f * side, -0.262f, 0.02f).Normalized() * 0.28f, wrist = elbow + new Vector3(0.045f * side, -0.26f, -0.08f).Normalized() * 0.28f;
            (joints[k * 3], joints[k * 3 + 1], joints[k * 3 + 2]) = (shoulder, elbow, wrist);
            var cap = shoulder.Lerp(elbow, 0.42f);
            foreach (var (n, a, b) in new[] { (4 + k * 3, shoulder, cap), (5 + k * 3, cap, elbow), (6 + k * 3, elbow, wrist) })
            {
                var q = Sim.Limb.Along(a.N(), b.N(), System.Numerics.Vector3.UnitX);
                rest[n] = new(new Basis(new Quaternion(q.X, q.Y, q.Z, q.W)), (a + b) / 2);
            }
            // The thigh box reaches 2 cm past the joint at each end.
            var thigh = rest[10 + k * 3];
            joints[6 + k * 2] = thigh * new Vector3(0, parts[10 + k * 3].Half.Y - 0.02f, 0);
            joints[7 + k * 2] = thigh * new Vector3(0, -parts[10 + k * 3].Half.Y + 0.02f, 0);
        }
        return rest;
    }

    /// <summary>A person as one skinned mesh, so a crowd stays cheap to draw. Bones are the hit boxes, in their usual order.</summary>
    public static Skeleton3D Person(int id, bool foe, Color team, Armor armor, MovementStats m, Style style)
    {
        int kind = foe ? id % 4 : 0;
        var key = $"{style.Name}/{foe}/{kind}/{(foe ? "" : team.ToHtml())}/{armor.Name}";
        var rest = Rest(m, out var parts, out var j);
        if (!Made.TryGetValue(key, out var made))
        {
            var s = new Shapes();
            for (int i = 0; i < parts.Length; i++)
            {
                int bone = i;
                s.Follow = _ => (bone, bone, 0);
                s.Place = rest[i];
                Part(s, i, parts[i].Half.G(), foe, kind, team, armor, parts[i].Zone, style);
            }
            s.Place = Transform3D.Identity;
            Body(s, foe, kind, style, j);
            var skin = new Skin();
            for (int i = 0; i < rest.Length; i++) skin.AddBind(i, rest[i].AffineInverse());
            Made[key] = made = (s.Meshes(style, true).Single(), skin);
        }
        var bones = new Skeleton3D();
        for (int i = 0; i < rest.Length; i++) { bones.AddBone($"part{i}"); bones.SetBoneRest(i, rest[i]); }
        bones.AddChild(new MeshInstance3D { Mesh = made.Mesh, Skin = made.Skin, Skeleton = new NodePath(".."), CustomAabb = new(new(-2.2f, -0.4f, -2.2f), new(4.4f, 3, 4.4f)) });
        return bones;
    }

    static readonly string[][] Shirts = [["a5523c", "7a5648"], ["4f6478", "5c6670"], ["8a6a3f", "7d6a4c"], ["6a4f63", "5d5350"]], Pants = [["4f5866", "55565a"], ["7a6a4f", "6d6250"], ["3f4a45", "4a4c46"], ["6b5a48", "5c5145"]];

    static (Color Shirt, Color Trousers) Clothes(bool foe, int kind, Style style)
    {
        if (foe) return (style.Pick(Shirts[kind][0], Shirts[kind][1]), style.Pick(Pants[kind][0], Pants[kind][1]));
        var uniform = style.Pick("8f9f78", "8f8f74");
        return (uniform, uniform.Darkened(0.1f));
    }

    /// <summary>Everything soft: one skin of cloth over trunk, arms and legs that bends at the joints.</summary>
    static void Body(Shapes s, bool foe, int kind, Style style, Vector3[] j)
    {
        const Surface F = Surface.Cloth;
        var (shirt, trousers) = Clothes(foe, kind, style);
        static float Blend(float v, float a, float b) { float t = Mathf.Clamp((v - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
        (int, int, float) Trunk(Vector3 p) => p.Y < 0.88f ? (3, 2, Blend(p.Y, 0.76f, 0.88f)) : p.Y < 1.3f ? (2, 1, Blend(p.Y, 1.04f, 1.2f)) : (1, 0, Blend(p.Y, 1.45f, 1.56f));
        s.Follow = Trunk;
        s.Loft(F, [(0.93f, 0.158f, 0.108f, 0), (0.86f, 0.166f, 0.113f, 0.004f), (0.79f, 0.17f, 0.116f, 0.008f), (0.72f, 0.155f, 0.105f, 0.008f), (0.67f, 0.09f, 0.07f, 0.006f), (0.655f, 0.02f, 0.02f, 0.005f)], trousers, 0.16f);
        s.Loft(F, [(0.83f, 0.176f, 0.122f, 0.003f), (0.87f, 0.172f, 0.118f, 0.002f), (0.96f, 0.158f, 0.108f, 0), (1.06f, 0.162f, 0.112f, 0), (1.18f, 0.183f, 0.124f, 0.002f), (1.3f, 0.197f, 0.126f, 0.004f), (1.38f, 0.19f, 0.112f, 0.008f), (1.435f, 0.15f, 0.088f, 0.012f), (1.475f, 0.09f, 0.07f, 0.012f), (1.5f, 0.066f, 0.066f, 0.008f)], shirt, 0.16f);
        for (int k = 0; k < 2; k++)
        {
            float side = k == 0 ? 1 : -1;
            Vector3 shoulder = j[k * 3], elbow = j[k * 3 + 1], wrist = j[k * 3 + 2], hip = j[6 + k * 2], knee = j[7 + k * 2];
            int arm = 4 + k * 3, leg = 10 + k * 3;
            var bend = ((elbow - shoulder).Normalized() + (wrist - elbow).Normalized()).Normalized();
            s.Follow = p =>
            {
                float past = (p - elbow).Dot(bend);
                if (past > -0.07f) return (arm + 1, arm + 2, Blend(past, -0.055f, 0.055f));
                float down = (p - shoulder).Dot((elbow - shoulder).Normalized());
                return down < 0.02f ? (1, arm, Blend(down, -0.07f, 0.02f)) : (arm, arm + 1, Blend(down, 0.05f, 0.18f));
            };
            Sleeve(s, F, [new(0.1f * side, 1.405f, 0.006f), new(0.165f * side, 1.418f, 0.003f), shoulder - new Vector3(0, 0.01f, 0), shoulder.Lerp(elbow, 0.3f), shoulder.Lerp(elbow, 0.65f), elbow, elbow.Lerp(wrist, 0.3f), elbow.Lerp(wrist, 0.7f), wrist],
                [0.05f, 0.068f, 0.07f, 0.064f, 0.056f, 0.052f, 0.051f, 0.044f, 0.037f], shirt, 0.022f);
            var foot = new Vector3(knee.X + 0.008f * side, 0.1f, 0);
            var ankle = new Vector3(j[7 + k * 2].X, 0.14f, 0.0f);
            s.Follow = p => p.Y > 0.7f ? (leg, 3, Blend(p.Y, 0.74f, 0.88f)) : p.Y > 0.25f ? (leg + 1, leg, Blend(p.Y, knee.Y - 0.06f, knee.Y + 0.06f)) : (leg + 1, leg + 1, 0);
            Sleeve(s, F, [hip + new Vector3(-0.005f * side, 0.05f, 0), hip - new Vector3(-0.002f * side, 0.04f, 0), hip.Lerp(knee, 0.35f), hip.Lerp(knee, 0.7f), knee, knee.Lerp(ankle, 0.3f), knee.Lerp(ankle, 0.65f), ankle + new Vector3(0, 0.04f, 0)],
                [0.076f, 0.09f, 0.088f, 0.075f, 0.066f, 0.068f, 0.062f, 0.056f], trousers, 0.02f);
        }
    }

    /// <summary>A cloth tube through points, with folds that gather at the joints.</summary>
    static void Sleeve(Shapes s, Surface f, Vector3[] key, float[] wide, Color c, float fold)
    {
        const int each = 5;
        List<Vector3> path = [];
        List<float> radii = [];
        for (int i = 0; i + 1 < key.Length; i++)
            for (int k = 0; k < each; k++)
            {
                float t = k / (float)each;
                path.Add(key[i].CubicInterpolate(key[i + 1], key[Math.Max(0, i - 1)], key[Math.Min(key.Length - 1, i + 2)], t));
                int n = path.Count;
                radii.Add(Mathf.Lerp(wide[i], wide[i + 1], t) * (1 + fold * (Mathf.Sin(n * 1.9f) + 0.6f * Mathf.Sin(n * 3.1f + 1))));
            }
        path.Add(key[^1]);
        radii.Add(wide[^1]);
        s.Tube(f, [.. path], [.. radii], c, 16, true, 1.04f);
    }

    /// <summary>Gear and hands that go with one hit box.</summary>
    static void Part(Shapes s, int index, Vector3 half, bool foe, int kind, Color team, Armor armor, Zone zone, Style style)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        // Friends wear a uniform, a helmet and a team color on the arms. Foes wear mixed clothes, a wrapped head and no color.
        var (shirt, trousers) = Clothes(foe, kind, style);
        Color skin = style.Pick("d9a27a", "a87a5c"),
            gear = foe ? style.Pick("5a4a36", "4a4234") : style.Pick("5f6b4a", "62634c"), dark = style.Pick("33363a", "2b2a28"), scarf = kind switch { 1 => style.Pick("4a4f55", "46443f"), 2 => style.Pick("c9563f", "8f5a48"), 3 => style.Pick("9aa08a", "85856f"), _ => style.Pick("e8d9b8", "b5a688") };
        bool worn = armor.Over(zone) is not null;
        float hx = half.X, hy = half.Y, hz = half.Z;
        switch (index)
        {
            case 0:
                s.Rod(F, new(0, -hy * 1.55f, 0.015f), new(0, -hy * 0.5f, 0.01f), 0.052f, foe ? scarf : skin, 12);
                s.Blob(G, new(0, -0.005f, -0.002f), new(0.076f, hy * 1.02f, 0.097f), skin, 0.1f, 18, 14, null, 1.04f, 0.8f);
                s.Tube(G, [new(0, 0.014f, -0.094f), new(0, -0.014f, -0.113f), new(0, -0.022f, -0.098f)], [0.007f, 0.012f, 0.009f], skin, 8, true);
                foreach (int e in new[] { -1, 1 }) { s.Blob(G, new(0.031f * e, 0.012f, -0.086f), new(0.013f, 0.007f, 0.008f), new("1a1614"), 0, 8, 6); s.Blob(G, new(0.032f * e, 0.029f, -0.09f), new(0.018f, 0.005f, 0.007f), new("2c211b"), 0, 8, 5); }
                if (foe && kind == 1)
                {
                    // A knitted hood that leaves only the eyes.
                    s.Blob(F, new(0, 0.006f, 0.006f), new(0.088f, hy * 1.12f, 0.108f), scarf, 0.06f, 20, 14, null, 1.03f, 0.86f);
                    s.Blob(G, new(0, 0.013f, -0.06f), new(0.056f, 0.017f, 0.052f), skin, 0.3f, 14, 7);
                    foreach (int e in new[] { -1, 1 }) s.Blob(G, new(0.029f * e, 0.013f, -0.107f), new(0.012f, 0.007f, 0.006f), new("1a1614"), 0, 8, 6);
                    Ring(s, F, new(0, -hy * 1.1f, 0.01f), 0.066f, 0.072f, 0.018f, scarf.Darkened(0.1f), 0.1f, 0);
                }
                else if (foe && kind == 3)
                {
                    // A peaked cap and a full beard.
                    s.Blob(F, new(0, 0.05f, 0.01f), new(0.087f, 0.07f, 0.108f), scarf, 0.12f, 20, 10, new Basis(Vector3.Right, 0.08f));
                    s.Blob(F, new(0, 0.044f, -0.115f), new(0.062f, 0.007f, 0.058f), scarf.Darkened(0.12f), 0.15f, 16, 6, new Basis(Vector3.Right, -0.12f));
                    s.Blob(F, new(0, -0.058f, -0.032f), new(0.07f, 0.052f, 0.074f), new("2c231d"), 0.12f, 16, 9);
                    s.Blob(F, new(0, 0.0f, 0.03f), new(0.08f, 0.055f, 0.078f), new("2c231d"), 0.1f, 14, 8);
                }
                else if (foe || !worn)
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
                Vest(s, half, gear, dark, worn, foe, kind);
                break;
            case 2:
                if (worn) s.Blob(F, new(0, 0.05f, 0), new(hx * 1.1f, hy * 0.95f, hz * 1.24f), gear.Darkened(0.05f), 0.5f, 22, 8);
                break;
            case 3:
                Ring(s, F, new(0, hy * 1.3f, 0), hx * 1.1f, hz * 1.18f, 0.017f, dark, 0, 0);
                foreach (int e in new[] { -1, 1 })
                {
                    s.Box(F, new(0.105f * e, 0.03f, -hz - 0.034f), new(0.07f, 0.095f, 0.04f), gear, 0.014f);
                    if (!foe || kind != 1) s.Box(F, new((hx + 0.034f) * e, 0.0f, 0.02f), new(0.045f, 0.13f, 0.105f), gear.Darkened(0.1f), 0.016f);
                }
                s.Box(G, new(0, hy * 1.3f, -hz * 1.24f), new(0.045f, 0.034f, 0.012f), dark.Lightened(0.15f), 0.004f);
                break;
            case 4 or 7:
                if (!foe) Ring(s, F, new(0, -hy * 0.45f, 0), 0.066f, 0.068f, 0.009f, team, 0, 0);
                if (worn) s.Blob(F, new(0.008f * (index == 4 ? 1 : -1), 0.015f, 0), new(hx * 1.36f, hy * 1.05f, hz * 1.34f), gear, 0.25f, 16, 9);
                break;
            case 6 or 9:
                // A fist closed round whatever it holds.
                var glove = foe ? skin : dark.Lightened(0.08f);
                float side = index == 6 ? 1 : -1;
                Ring(s, F, new(0, -hy + 0.035f, 0), 0.0375f, 0.039f, 0.007f, foe ? shirt.Darkened(0.2f) : dark, 0, 0);
                s.Blob(G, new(0, -hy - 0.024f, -0.002f), new(0.032f, 0.052f, 0.038f), glove, 0.25f, 14, 9);
                for (int i = 0; i < 4; i++) s.Tube(G, [new(0.02f * side, -hy - 0.01f - i * 0.018f, -0.03f), new(-0.006f * side, -hy - 0.012f - i * 0.018f, -0.046f), new(-0.03f * side, -hy - 0.014f - i * 0.018f, -0.03f)], [0.0095f], glove, 7, true);
                s.Tube(G, [new(-0.015f * side, -hy + 0.005f, 0.012f), new(-0.033f * side, -hy - 0.02f, 0.0f), new(-0.034f * side, -hy - 0.045f, -0.014f)], [0.012f, 0.011f, 0.009f], glove, 8, true);
                break;
            case 10 or 13:
                float o = index == 10 ? 1 : -1;
                s.Box(F, new(hx * 1.04f * o, -0.01f, 0.005f), new(0.03f, 0.16f, 0.115f), trousers.Darkened(0.1f), 0.014f);
                s.Box(F, new(hx * 1.07f * o, 0.055f, 0.005f), new(0.032f, 0.045f, 0.12f), trousers.Darkened(0.04f), 0.01f);
                break;
            case 11 or 14:
                if (!foe) { s.Blob(G, new(0, hy * 0.9f, -hz * 0.72f), new(0.053f, 0.07f, 0.036f), dark, 0.35f, 14, 9); Ring(s, F, new(0, hy * 0.72f, 0.004f), 0.07f, 0.072f, 0.006f, dark, 0, 0); }
                var leather = foe ? style.Pick("7a5a3c", "5f4a38") : style.Pick("9a7a52", "82694c");
                s.Tube(F, [new(0, -hy + 0.17f, 0.003f), new(0, -hy + 0.09f, 0.002f), new(0, -hy + 0.02f, 0), new(0, -hy - 0.02f, 0)], [0.058f, 0.053f, 0.05f, 0.05f], leather, 14);
                Ring(s, F, new(0, -hy + 0.165f, 0.003f), 0.057f, 0.058f, 0.007f, leather.Darkened(0.15f), 0, 0);
                break;
            case 12 or 15:
                var boot = foe ? style.Pick("7a5a3c", "5f4a38") : style.Pick("9a7a52", "82694c");
                s.Blob(G, new(0, 0.0f, -0.012f), new(hx * 0.94f, hy * 0.98f, hz * 0.98f), boot, 0.28f, 18, 10, null, 0.8f, 1.02f);
                s.Blob(G, new(0, 0.04f, 0.05f), new(hx * 0.93f, 0.06f, 0.062f), boot, 0.2f, 14, 8);
                s.Blob(G, new(0, -hy + 0.012f, -0.008f), new(hx * 1.0f, 0.016f, hz * 1.02f), new("231f1c"), 0.4f, 18, 5);
                for (int i = 0; i < 4; i++) s.Rod(F, new(-0.022f, 0.052f - i * 0.006f, -0.0f - i * 0.02f), new(0.022f, 0.052f - i * 0.006f, -0.0f - i * 0.02f), 0.003f, dark, 5);
                break;
        }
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

    static void Vest(Shapes s, Vector3 half, Color gear, Color dark, bool plates, bool foe, int kind)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        float hy = half.Y, hz = half.Z;
        foreach (int e in new[] { -1, 1 })
            s.Tube(F, [new(0.105f * e, hy * 0.35f, -hz * 0.98f), new(0.112f * e, hy * 0.98f, -hz * 0.62f), new(0.114f * e, hy * 1.07f, 0), new(0.112f * e, hy * 0.98f, hz * 0.62f), new(0.105f * e, hy * 0.35f, hz * 0.98f)], [0.024f], gear.Darkened(0.08f), 8, false, 0.8f);
        if (plates)
        {
            foreach (int z in new[] { -1, 1 }) s.Blob(F, new(0, -0.025f, (hz + 0.002f) * z), new(0.158f, hy * 0.92f, 0.036f), gear, 0.55f, 24, 12, new Basis(Vector3.Right, 0.04f * z), 0.84f, 1);
            foreach (int e in new[] { -1, 1 }) s.Blob(F, new((half.X - 0.006f) * e, -0.085f, 0), new(0.022f, 0.075f, hz * 1.02f), gear.Darkened(0.06f), 0.5f, 14, 8);
        }
        // Magazine pouches across the front, a radio and a pack.
        for (int i = 0; i < 3; i++)
        {
            float x = (i - 1) * 0.088f;
            s.Box(F, new(x, -0.085f, -hz - 0.052f), new(0.078f, 0.135f, 0.044f), gear.Darkened(0.05f * (i % 2)), 0.012f);
            s.Box(F, new(x, -0.03f, -hz - 0.057f), new(0.08f, 0.045f, 0.048f), gear.Darkened(0.14f), 0.01f);
        }
        if (foe && kind == 2)
        {
            // A rolled blanket slung across the back.
            s.Tube(F, [new(-0.17f, -0.1f, hz + 0.05f), new(0, 0, hz + 0.065f), new(0.17f, 0.1f, hz + 0.05f)], [0.052f, 0.056f, 0.052f], gear.Lightened(0.15f), 12, true);
        }
        if (!foe)
        {
            s.Box(G, new(0.1f, 0.075f, -hz - 0.04f), new(0.055f, 0.1f, 0.034f), dark, 0.008f);
            s.Rod(G, new(0.115f, 0.12f, -hz - 0.04f), new(0.13f, 0.29f, -hz - 0.01f), 0.004f, dark, 6);
            s.Box(F, new(-0.07f, 0.085f, -hz - 0.03f), new(0.09f, 0.05f, 0.02f), gear.Lightened(0.08f), 0.006f);
            s.Blob(F, new(0, 0.0f, hz + 0.085f), new(0.13f, 0.165f, 0.07f), gear.Darkened(0.05f), 0.5f, 20, 11, null, 0.92f);
            s.Blob(F, new(0, -0.055f, hz + 0.15f), new(0.092f, 0.072f, 0.028f), gear.Darkened(0.12f), 0.5f, 16, 8);
            foreach (int e in new[] { -1, 1 }) s.Tube(F, [new(0.075f * e, 0.15f, hz + 0.1f), new(0.075f * e, 0.02f, hz + 0.16f), new(0.075f * e, -0.15f, hz + 0.11f)], [0.007f], dark, 5);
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
