using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// People: a body, face and clothes from people.bin, with gear built on top. Every point follows the hit boxes, so what shows is what can be hit, give or take a strap.
/// </summary>
public static class People
{
    static readonly Dictionary<string, (ArrayMesh Mesh, Skin Skin)> Made = [];

    /// <summary>
    /// How the body stands when nobody moves it: arms hanging and legs straight, which bends best both ways.
    /// The joints are the ones tools/make_people.py fits the body to.
    /// </summary>
    static Transform3D[] Rest(MovementStats m, out Sim.Part[] parts)
    {
        parts = Hitbox.Parts(new Pose { Height = m.StandHeight, Grounded = true }, m);
        var rest = new Transform3D[parts.Length + 2];
        for (int i = 0; i < 4; i++) rest[i] = new(Basis.Identity, new[] { new Vector3(0, 1.6275f, -0.02f), new(0, 1.3125f, 0), new(0, 1.0175f, 0), new(0, 0.8475f, 0) }[i]);
        for (int k = 0; k < 2; k++)
        {
            float side = k == 0 ? 1 : -1;
            Vector3 shoulder = new(0.215f * side, 1.4175f, 0), elbow = shoulder + new Vector3(0.09f * side, -0.262f, 0.02f).Normalized() * 0.28f, wrist = elbow + new Vector3(0.045f * side, -0.26f, -0.08f).Normalized() * 0.28f;
            Vector3 hip = new(0.095f * side, 0.91f, 0), knee = new(0.1f * side, 0.491f, -0.006f), ankle = new(0.105f * side, 0.072f, 0.012f), cap = shoulder.Lerp(elbow, 0.42f);
            foreach (var (n, a, b) in new[] { (4 + k * 3, shoulder, cap), (5 + k * 3, cap, elbow), (6 + k * 3, elbow, wrist), (10 + k * 3, hip, knee), (11 + k * 3, knee, ankle) })
            {
                var q = Limb.Along(a.N(), b.N(), System.Numerics.Vector3.UnitX);
                rest[n] = new(new Basis(new Quaternion(q.X, q.Y, q.Z, q.W)), (a + b) / 2);
            }
            rest[12 + k * 3] = new(Basis.Identity, new(0.105f * side, 0.045f, -0.045f));
            // Hands come last. They hold the weapon, so they are bones of their own.
            rest[parts.Length + k] = new(new Basis(Vector3.Right, -Mathf.Pi / 2), wrist);
        }
        return rest;
    }

    /// <summary>The bone a pack hangs on: after the hit boxes and the two hands.</summary>
    public const int Pack = 18;
    /// <summary>The short weapon in the holster on the right thigh, which is not there while it is in hand.</summary>
    public const int Holstered = 19;
    /// <summary>The front of the right boot, and after it the left.</summary>
    public const int Toes = 20;
    /// <summary>Where a boot creases, at rest in the middle of the body, and the same from the middle of the boot.</summary>
    public static readonly Vector3 Crease = new(0, 0.012f, -0.11f), Hinge = Crease - new Vector3(0, 0.045f, -0.045f);

    /// <summary>The toes of a boot: flat on the ground while the heel is up, and in line with the sole once the foot is off it.</summary>
    /// <param name="up">How high the ground is under it.</param>
    public static Transform3D Bent(Transform3D boot, float up)
    {
        var turn = boot.Basis.Orthonormalized();
        float down = Mathf.Asin(Mathf.Clamp(turn.Z.Y, 0, 1)), off = (boot * Hinge).Y - up;
        float bend = Mathf.Min(down, 0.9f) * (1 - Mathf.SmoothStep(0.05f, 0.11f, off));
        return boot * new Transform3D(new Basis(Vector3.Right, bend), Hinge) * new Transform3D(Basis.Identity, -Hinge);
    }

    /// <summary>A person as one skinned mesh, so a crowd stays cheap to draw. Bones are the hit boxes, in their usual order, then the right and left hand.</summary>
    public static Skeleton3D Person(int id, bool foe, Color team, Color? uniform, Armor armor, MovementStats m, Style style)
    {
        var look = Outfit.Of(id, foe, uniform);
        var key = $"{style.Name}/{foe}/{id % 4}/{(foe ? "" : team.ToHtml())}/{uniform?.ToHtml()}/{armor.Name}";
        var rest = Rest(m, out var parts);
        if (!Made.TryGetValue(key, out var made))
        {
            var s = new Shapes();
            for (int i = 0; i < parts.Length; i++)
            {
                int bone = i;
                s.Follow = _ => (bone, bone, 0);
                s.Place = rest[i];
                Gear(s, i, look, team, armor.Over(parts[i].Zone) is not null);
            }
            s.Place = Transform3D.Identity;
            s.Follow = _ => (1, 1, 0);
            Body(s, look, rest);
            var skin = new Skin();
            for (int i = 0; i < rest.Length; i++) skin.AddBind(i, rest[i].AffineInverse());
            skin.AddBind(Pack, rest[1].AffineInverse());
            skin.AddBind(Holstered, rest[10].AffineInverse());
            for (int i = 0; i < 2; i++) skin.AddBind(Toes + i, rest[12 + i * 3].AffineInverse());
            Made[key] = made = (s.Meshes(style, true).Single(), skin);
        }
        var bones = new Skeleton3D();
        for (int i = 0; i < rest.Length; i++) { bones.AddBone($"part{i}"); bones.SetBoneRest(i, rest[i]); }
        // What is carried on the back hangs from the chest and has a weight of its own.
        bones.AddBone("pack");
        bones.SetBoneRest(Pack, rest[1]);
        bones.AddBone("holstered");
        bones.SetBoneRest(Holstered, rest[10]);
        for (int i = 0; i < 2; i++) { bones.AddBone($"toes{i}"); bones.SetBoneRest(Toes + i, rest[12 + i * 3]); }
        bones.AddChild(new MeshInstance3D { Mesh = made.Mesh, Skin = made.Skin, Skeleton = new NodePath(".."), CustomAabb = new(new(-2.2f, -0.4f, -2.2f), new(4.4f, 3, 4.4f)) });
        return bones;
    }

    enum Hat { Helmet, Wrap, Mask, Bare, Cap }

    /// <summary>One set of clothes. Soldiers share a uniform and differ in face; the others each dress their own way.</summary>
    sealed record Outfit(bool Foe, int Face, Hat Hat, Color Shirt, Color Trousers, Color Gear, Color Scarf)
    {
        static readonly string[] Shirts = ["7d5f4c", "55606b", "857252", "5f5a50"], Pants = ["55565a", "6d6250", "4a4c46", "5c5145"], Scarves = ["b5a688", "3f3d3a", "8f5a48", "7d7c66"], Rigs = ["5a4c38", "3d3b37", "6b5c42", "4d4a3c"];
        public static readonly Color Dark = new("2b2a28");

        public static Outfit Of(int id, bool foe, Color? side)
        {
            int kind = id % 4;
            Color shirt = new(foe ? Shirts[kind] : "85826a"), trousers = foe ? new(Pants[kind]) : shirt.Darkened(0.08f);
            // With two sides, each leans toward its own color, enough to tell them apart across a street.
            if (side is { } c) (shirt, trousers) = (shirt.Lerp(c, 0.55f), trousers.Lerp(c.Darkened(0.3f), 0.3f));
            return foe ? new(true, kind, (Hat)(kind + 1), shirt, trousers, new(Rigs[kind]), new(Scarves[kind])) : new(false, kind, Hat.Helmet, shirt, trousers, new("6a6750"), new("7d775c"));
        }
    }

    static readonly Color Gloves = new("6a624f");

    static void Body(Shapes s, Outfit o, Transform3D[] rest)
    {
        var head = rest[0].Origin;
        s.Ready(Surface.Garment, Model.Of("jacket"), o.Shirt);
        s.Ready(Surface.Garment, Model.Of("trousers"), o.Trousers);
        var skin = Surface.Face0 + o.Face;
        // Out in the sun all day.
        Color tone = o.Face == 1 ? new("f0e6dc") : new("d2bba6");
        s.Ready(skin, Model.Of($"head{o.Face}"), tone);
        s.Ready(skin, Model.Of($"eyes{o.Face}"), Colors.White);
        foreach (int bone in new[] { rest.Length - 2, rest.Length - 1 })
        {
            s.Place = rest[bone];
            s.Ready(o.Foe ? skin : Surface.Cloth, Model.Of(bone == rest.Length - 2 ? "gripR" : "gripL"), o.Foe ? tone : Gloves, bone: bone);
        }
        s.Place = Transform3D.Identity;
        s.Ready(skin, Model.Of("boots"), o.Foe ? new("c8b8a4") : new("e0cfae"));
        // Cloth worn close to the skin is the head itself, a little larger.
        var face = Model.Of($"head{o.Face}");
        bool Eyes(Vector3 p) { var q = p - head; return q.Z < -0.035f && q.Y is > -0.022f and < 0.03f && Mathf.Abs(q.X) < 0.068f; }
        if (o.Hat == Hat.Mask) s.Ready(Surface.Cloth, face, o.Scarf, p => !Eyes(p), 0.0045f);
        if (o.Hat == Hat.Wrap) s.Ready(Surface.Cloth, face, o.Scarf, p => p.Y < head.Y - 0.02f && !Eyes(p), 0.009f);
    }

    static void Ring(Shapes s, Surface f, Vector3 at, float rx, float rz, float thick, Color c, float tilt, float roll)
    {
        var turn = new Basis(Vector3.Right, tilt) * new Basis(Vector3.Back, roll);
        s.Tube(f, [.. Enumerable.Range(0, 25).Select(i => { var a = i * Mathf.Tau / 24; return at + turn * new Vector3(Mathf.Cos(a) * rx, 0, Mathf.Sin(a) * rz); })], [thick], c, 7, false, 1, 0, false);
    }

    /// <summary>A strap pulled tight round the clothes at a height in the box's own space, lying on them wherever they bulge.</summary>
    static void Belt(Shapes s, Surface f, float y, float wide, Color c, float thick = 0.004f, float reach = 0.2f, float near_ = 0.05f)
    {
        const int n = 28;
        var back = s.Place.AffineInverse();
        float limb = Mathf.Abs(s.Place.Origin.X) > 0.05f ? Mathf.Sign(s.Place.Origin.X) : 0;
        var near = Model.Of("jacket").At.Concat(Model.Of("trousers").At).Where(p => limb * p.X >= 0).Select(p => back * p).Where(p => Mathf.Abs(p.Y - y) < near_ + wide / 2 && new Vector2(p.X, p.Z).Length() < reach && Mathf.Abs(p.X) < reach).ToArray();
        var middle = near.Aggregate(Vector3.Zero, (a, b) => a + b) / near.Length;
        var far = new float[n];
        for (int i = 0; i < n; i++)
        {
            var way = Vector2.FromAngle(i * Mathf.Tau / n);
            // How far the clothes reach that way.
            far[i] = near.Max(p => { var q = new Vector2(p.X - middle.X, p.Z - middle.Z); return Mathf.Abs(way.AngleTo(q)) < 0.5f ? q.Dot(way) : 0; });
        }
        Vector3 At(int i, float up) { float r = (far[(i + n - 1) % n] + 2 * far[i] + far[(i + 1) % n]) / 4 + thick; var w = Vector2.FromAngle(i * Mathf.Tau / n); return new(middle.X + w.X * r, y + up, middle.Z + w.Y * r); }
        s.Band(f, [.. Enumerable.Range(0, n).Select(i => At(i, wide / 2))], [.. Enumerable.Range(0, n).Select(i => At(i, -wide / 2))], middle with { Y = y }, 0.012f, c);
    }

    /// <summary>A patch sewn on the outside of a sleeve, half sunk in it so that its edges lie on the cloth as well as its middle.</summary>
    static void Badge(Shapes s, float side, Color c)
    {
        var back = s.Place.AffineInverse();
        float sleeve = Model.Of("jacket").At.Select(p => back * p).Where(p => Mathf.Abs(p.Y) < 0.03f && Mathf.Abs(p.Z) < 0.02f && p.X * side is > 0 and < 0.11f).Max(p => p.X * side);
        s.Box(Surface.Cloth, new((sleeve - 0.0045f) * side, 0, 0), new(0.014f, 0.055f, 0.05f), c, 0.004f);
    }

    /// <summary>A padded plate over the outside of a shoulder. It is the sleeve itself, thicker, so it bends with the arm, and its edges sink into the cloth.</summary>
    static void ShoulderPad(Shapes s, float side, Color c)
    {
        var (to, back) = (s.Place, s.Place.AffineInverse());
        // 1 in the middle of the pad, 0 at its edges.
        float Part(Vector3 q) => Mathf.SmoothStep(-0.095f, -0.075f, q.Y) * Mathf.SmoothStep(-0.02f, 0.005f, q.X * side) * (1 - Mathf.SmoothStep(0.085f, 0.11f, q.Y));
        s.Ready(Surface.Cloth, Model.Of("jacket"), c, p => { var q = back * p; return q.Length() < 0.16f && q.X * side > -0.045f && q.Y is > -0.12f and < 0.13f; }, 0, p =>
        {
            var q = back * p;
            var away = (q - new Vector3(0, Mathf.Min(q.Y, 0), 0)).Normalized();
            return to * (q + away * (0.021f * Part(q) - 0.006f));
        });
    }

    /// <summary>A strap over a line of points, flat against the body.</summary>
    static void Strap(Shapes s, Color c, float wide, params Vector3[] path) => s.Tube(Surface.Cloth, path, [wide], c, 8, false, 0.35f);

    /// <summary>A pouch with a flap and a pull tab. Way is -1 on the front, 1 on the back.</summary>
    static void Pouch(Shapes s, Vector3 at, Vector3 size, Color c, int way = -1)
    {
        const Surface F = Surface.Cloth;
        s.Box(F, at, size, c, 0.011f, 0, false, at.X * 3, null, 0.94f, 0.9f);
        s.Box(F, at + new Vector3(0, size.Y * 0.36f, way * 0.004f), new(size.X * 1.04f, size.Y * 0.32f, size.Z * 1.08f), c.Darkened(0.1f), 0.008f);
        s.Box(F, at + new Vector3(0, size.Y * 0.2f, way * (size.Z / 2 + 0.006f)), new(size.X * 0.28f, size.Y * 0.3f, 0.005f), c.Darkened(0.3f), 0.002f);
    }

    /// <summary>Rows of webbing.</summary>
    static void Webbing(Shapes s, Vector3 at, float wide, int rows, float apart, Color c)
    {
        for (int i = 0; i < rows; i++) s.Box(Surface.Cloth, at - Vector3.Up * i * apart, new(wide, 0.022f, 0.006f), c, 0.002f);
    }

    /// <summary>Gear that goes with one hit box, in that box's own space.</summary>
    static void Gear(Shapes s, int index, Outfit o, Color team, bool worn)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        Color gear = o.Gear, dark = Outfit.Dark;
        switch (index)
        {
            case 0: Head(s, o, worn); break;
            case 1: if (o.Foe) Rig(s, o, worn); else Carrier(s, o, worn); break;
            case 2:
                // The band that ties front and back together.
                // It hangs from the plates and goes with the chest as much as with the belly.
                s.Follow = _ => (2, 1, 0.55f);
                if (worn && !o.Foe) for (int i = 0; i < 2; i++) Belt(s, F, 0.168f - i * 0.06f, 0.064f, gear.Darkened(0.06f + 0.05f * i), 0.011f, 0.2f, 0.02f);
                break;
            case 3:
                Belt(s, F, 0.166f, 0.046f, o.Foe ? new("4a3a2a") : dark.Lightened(0.06f), 0.006f, 0.2f, 0.015f);
                s.Box(G, new(0, 0.166f, -0.138f), new(0.052f, 0.038f, 0.012f), new("5b564a"), 0.004f);
                if (o.Foe) { Pouch(s, new(-0.168f, 0.12f, 0.01f), new(0.05f, 0.12f, 0.1f), gear); break; }
                Pouch(s, new(-0.172f, 0.115f, -0.02f), new(0.052f, 0.13f, 0.11f), gear.Darkened(0.06f));
                Pouch(s, new(-0.09f, 0.12f, 0.115f), new(0.13f, 0.13f, 0.055f), gear, 1);
                Pouch(s, new(0.07f, 0.125f, 0.11f), new(0.09f, 0.1f, 0.05f), gear.Darkened(0.05f), 1);
                break;
            case 4 or 7:
                float arm = index == 4 ? 1 : -1;
                if (!o.Foe) Badge(s, arm, gear.Lightened(0.05f));
                if (worn && !o.Foe) ShoulderPad(s, arm, gear.Darkened(0.14f));
                break;
            case 5 or 8:
                // The armband goes round the middle of the arm, clear of the folds that come and go by the shoulder.
                if (!o.Foe) Belt(s, F, 0.015f, 0.035f, team.Darkened(0.12f), 0.003f, 0.11f);
                break;
            case 6 or 9:
                // Cuffs, and a watch on the left.
                Ring(s, F, new(0.002f, -0.06f, -0.002f), 0.036f, 0.04f, 0.0065f, o.Foe ? o.Shirt.Darkened(0.15f) : new("4a463e"), 0, 0);
                if (index == 9) s.Rod(G, new(-0.036f, -0.082f, 0), new(-0.046f, -0.082f, 0), 0.016f, dark, 14);
                break;
            case 10:
                if (o.Foe) break;
                // A holster low on the right thigh.
                s.Box(F, new(0.086f, 0.05f, -0.01f), new(0.02f, 0.13f, 0.09f), dark.Lightened(0.05f), 0.007f);
                s.Box(G, new(0.103f, 0.045f, -0.005f), new(0.03f, 0.15f, 0.06f), dark, 0.009f, 0, false, 0, new Basis(Vector3.Right, 0.12f));
                foreach (float y in new[] { 0.085f, 0.01f }) Belt(s, F, y, 0.026f, dark, 0.003f, 0.14f);
                s.Follow = _ => (Holstered, Holstered, 0);
                s.Box(G, new(0.103f, 0.13f, 0.022f), new(0.026f, 0.07f, 0.04f), new("38383a"), 0.008f, 0, false, 0, new Basis(Vector3.Right, -0.25f));
                break;
            case 11 or 14:
                if (o.Foe) break;
                // Knee pads.
                s.Blob(G, new(0, 0.19f, -0.078f), new(0.054f, 0.075f, 0.032f), new("4b4a3e"), 0.35f, 18, 11);
                s.Blob(G, new(0, 0.19f, -0.1f), new(0.036f, 0.045f, 0.016f), new("3a3930"), 0.4f, 14, 8);
                foreach (float y in new[] { 0.225f, 0.145f }) Belt(s, F, y, 0.02f, dark, 0.003f, 0.12f);
                break;
            case 13:
                if (o.Foe && o.Face != 2) break;
                Pouch(s, new(-0.09f, 0.05f, -0.01f), new(0.035f, 0.14f, 0.11f), o.Trousers.Darkened(0.12f));
                break;
        }
    }

    /// <summary>What goes on the head. The eyes are level with the middle of the box and 9 cm in front of it.</summary>
    static void Head(Shapes s, Outfit o, bool worn)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        Color gear = o.Gear, dark = Outfit.Dark, scarf = o.Scarf;
        switch (o.Hat)
        {
            case Hat.Helmet when worn:
                var tip = new Basis(Vector3.Right, 0.1f);
                s.Blob(F, new(0, 0.034f, 0.0f), new(0.107f, 0.112f, 0.137f), gear, 0.1f, 32, 14, tip, 1, 1.0f, 0, 0.5f);
                // The rim, higher over the brow than round the back, and the sides that come down over the ears.
                Ring(s, G, new(0, 0.036f, 0.0f), 0.106f, 0.136f, 0.0055f, gear.Darkened(0.35f), 0.1f, 0);
                s.Blob(F, new(0, 0.012f, 0.052f), new(0.104f, 0.052f, 0.086f), gear.Darkened(0.04f), 0.2f, 22, 9);
                s.Box(G, new(0, 0.088f, -0.122f), new(0.042f, 0.045f, 0.016f), dark, 0.005f, 0, false, 0, new Basis(Vector3.Right, -0.35f));
                foreach (int e in new[] { -1, 1 })
                {
                    s.Box(G, new(0.108f * e, 0.042f, 0.004f), new(0.011f, 0.017f, 0.11f), dark, 0.003f, 0, false, 0, tip);
                    s.Blob(G, new(0.091f * e, -0.012f, 0.022f), new(0.022f, 0.04f, 0.033f), dark.Lightened(0.05f), 0.4f, 16, 9);
                    s.Tube(F, [new(0.09f * e, 0.015f, -0.03f), new(0.074f * e, -0.05f, -0.045f), new(0.04f * e, -0.098f, -0.07f), new(0, -0.113f, -0.085f)], [0.005f], dark, 6);
                    s.Tube(F, [new(0.092f * e, 0.0f, 0.055f), new(0.078f * e, -0.055f, 0.0f), new(0.05f * e, -0.095f, -0.06f)], [0.0045f], dark, 6);
                }
                // A microphone at the left cheek.
                s.Tube(G, [new(-0.095f, -0.03f, 0.005f), new(-0.088f, -0.06f, -0.05f), new(-0.05f, -0.07f, -0.1f)], [0.003f], dark, 6);
                s.Blob(G, new(-0.046f, -0.07f, -0.103f), new(0.009f, 0.006f, 0.007f), dark, 0, 8, 6);
                if (o.Face % 2 == 0)
                {
                    // Goggles pushed up over the rim.
                    s.Blob(Surface.Glass, new(0, 0.072f, -0.122f), new(0.07f, 0.027f, 0.028f), new("2a2620"), 0.35f, 18, 9);
                    Ring(s, F, new(0, 0.075f, 0.002f), 0.108f, 0.135f, 0.01f, dark, 0.1f, 0);
                }
                else
                {
                    // Ballistic glasses.
                    foreach (int e in new[] { -1, 1 }) { s.Blob(Surface.Glass, new(0.032f * e, 0.0f, -0.106f), new(0.032f, 0.019f, 0.012f), new("1d1b18"), 0.45f, 14, 8, new Basis(Vector3.Up, -0.3f * e)); s.Rod(G, new(0.064f * e, 0.008f, -0.095f), new(0.086f * e, 0.0f, 0.0f), 0.0025f, dark, 5); }
                    s.Box(F, new(0, 0.1f, 0.118f), new(0.06f, 0.035f, 0.02f), dark, 0.006f, 0, false, 0, new Basis(Vector3.Right, -0.6f));
                }
                break;
            case Hat.Wrap or Hat.Helmet:
                // A scarf wound round the head, with its folds, and its tail round the neck.
                s.Blob(F, new(0, 0.052f, 0.006f), new(0.097f, 0.084f, 0.126f), scarf, 0.05f, 26, 13, new Basis(Vector3.Right, 0.14f));
                for (int i = 0; i < 5; i++) Ring(s, F, new(0, 0.042f + i * 0.015f, 0.006f), 0.094f - i * 0.003f, 0.12f - i * 0.005f, 0.013f, scarf.Darkened(0.05f * (i % 3)), 0.14f + i * 0.05f, 0.11f * (i % 3 - 1));
                Neck(s, scarf);
                break;
            case Hat.Bare:
                Neck(s, scarf);
                break;
            case Hat.Cap:
                s.Blob(F, new(0, 0.05f, 0.004f), new(0.092f, 0.09f, 0.121f), scarf, 0.12f, 28, 12, new Basis(Vector3.Right, 0.08f), 1, 1, 0, 0.5f);
                s.Blob(F, new(0, 0.056f, -0.138f), new(0.07f, 0.007f, 0.066f), scarf.Darkened(0.1f), 0.2f, 22, 6, new Basis(Vector3.Right, -0.2f));
                Ring(s, F, new(0, 0.052f, 0.004f), 0.092f, 0.12f, 0.005f, scarf.Darkened(0.25f), 0.08f, 0);
                break;
        }
    }

    static void Neck(Shapes s, Color scarf)
    {
        // Its top turns with the head and the rest lies on the shoulders, or a bent neck would lift it off them.
        var (was, back) = (s.Follow, s.Place.AffineInverse());
        s.Follow = p => (1, 0, 0.55f * Mathf.SmoothStep(-0.18f, -0.1f, (back * p).Y));
        for (int i = 0; i < 5; i++) Ring(s, Surface.Cloth, new(0.004f * (i % 2 * 2 - 1), -0.112f - i * 0.017f, 0.006f - i * 0.002f), 0.078f + i * 0.0095f, 0.088f + i * 0.008f, 0.0185f, scarf.Darkened(0.04f + 0.05f * (i % 3)), 0.16f - 0.03f * i, 0.09f * (i % 3 - 1));
        s.Follow = was;
    }

    /// <summary>A soldier's plate carrier with pouches, radio and a pack.</summary>
    static void Carrier(Shapes s, Outfit o, bool plates)
    {
        const Surface F = Surface.Cloth, G = Surface.Gear;
        Color gear = o.Gear, dark = Outfit.Dark, web = gear.Darkened(0.16f);
        s.Follow = Worn();
        const float front = -0.142f, back = 0.122f;
        foreach (int e in new[] { -1, 1 })
        {
            s.Tube(F, [new(0.085f * e, 0.03f, front), new(0.092f * e, 0.115f, front + 0.028f), new(0.098f * e, 0.158f, -0.03f), new(0.1f * e, 0.162f, 0.03f), new(0.095f * e, 0.12f, back - 0.012f), new(0.088f * e, 0.03f, back)], [0.03f], gear.Darkened(0.06f), 10, false, 0.45f);
            s.Box(G, new(0.088f * e, 0.085f, front - 0.004f), new(0.045f, 0.022f, 0.012f), dark, 0.004f);
        }
        float thick = plates ? 0.03f : 0.016f;
        s.Box(F, new(0, -0.045f, front - thick / 2), new(0.27f, 0.27f, thick), gear, 0.022f, 0, false, 0, null, 0.76f, 0.9f);
        var chest = s.Place;
        s.Place = chest * OnBack(back);
        s.Box(F, new(0, -0.03f, back + thick / 2), new(0.27f, 0.3f, thick), gear, 0.022f, 0, false, 0, null, 0.76f, 0.9f);
        s.Place = chest;
        float face = front - thick;
        Webbing(s, new(0, 0.055f, face - 0.002f), 0.19f, 3, 0.034f, web);
        for (int i = 0; i < 3; i++) Pouch(s, new((i - 1) * 0.084f, -0.105f, face - 0.021f), new(0.076f, 0.135f, 0.04f), i % 2 == 0 ? gear : gear.Darkened(0.05f));
        // Magazine tops show in the open pouches.
        for (int i = 0; i < 3; i++) s.Box(G, new((i - 1) * 0.084f, -0.03f, face - 0.02f), new(0.058f, 0.02f, 0.022f), new("2f3032"), 0.004f);
        s.Box(G, new(0.092f, 0.035f, face - 0.016f), new(0.05f, 0.095f, 0.032f), dark, 0.007f);
        s.Rod(G, new(0.108f, 0.08f, face - 0.014f), new(0.125f, 0.27f, face + 0.02f), 0.0035f, dark, 6);
        s.Tube(G, [new(0.085f, 0.085f, face - 0.016f), new(0.05f, 0.13f, face + 0.02f), new(-0.04f, 0.15f, front + 0.02f)], [0.003f], dark, 6);
        s.Box(F, new(-0.055f, 0.05f, face - 0.01f), new(0.1f, 0.06f, 0.018f), gear.Lightened(0.05f), 0.006f);
        s.Box(F, new(-0.055f, 0.058f, face - 0.021f), new(0.07f, 0.026f, 0.003f), new("8d8a78"), 0.001f);
        var hung = s.Follow;
        s.Follow = _ => (Pack, Pack, 0);
        s.Place = chest * OnBack(back);
        // Pack: body, pocket, straps.
        float b = back + thick - 0.014f;
        s.Box(F, new(0, 0.005f, b + 0.05f), new(0.25f, 0.31f, 0.1f), gear.Darkened(0.05f), 0.034f, 0, false, 0.3f, null, 0.86f, 0.75f);
        s.Box(F, new(0, -0.065f, b + 0.112f), new(0.18f, 0.14f, 0.04f), gear.Darkened(0.1f), 0.016f, 0, false, 0.6f, null, 0.94f, 0.8f);
        Webbing(s, new(0, 0.1f, b + 0.094f), 0.17f, 2, 0.034f, web);
        foreach (int e in new[] { -1, 1 }) Strap(s, dark, 0.009f, new(0.078f * e, 0.16f, b + 0.04f), new(0.08f * e, 0.12f, b + 0.092f), new(0.08f * e, -0.02f, b + 0.108f), new(0.08f * e, -0.14f, b + 0.1f), new(0.078f * e, -0.155f, b + 0.03f));
        (s.Follow, s.Place) = (hung, chest);
    }

    /// <summary>Plates and pouches go with the chest at the top and more and more with the belly further down, just as the jacket under them does.</summary>
    static Func<Vector3, (int, int, float)> Worn()
    {
        var jacket = Model.Of("jacket");
        var (sum, count) = (new float[24], new float[24]);
        static int Row(float y) => Mathf.Clamp(Mathf.RoundToInt((y - 1.02f) / 0.02f), 0, 23);
        for (int i = 0; i < jacket.At.Length; i++)
        {
            var p = jacket.At[i];
            if (Mathf.Abs(p.X) > 0.15f || p.Y < 1.01f || p.Y > 1.49f) continue;
            float low = 0;
            for (int k = 0; k < 4; k++) if (jacket.Bones[i * 4 + k] is 2 or 3) low += jacket.Shares[i * 4 + k] / 255f;
            for (int row = Row(p.Y) - 1; row <= Row(p.Y) + 1; row++) if (row is >= 0 and < 24) { sum[row] += low; count[row]++; }
        }
        return p => (1, 2, p.Y > 1.48f ? 0 : sum[Row(p.Y)] / Mathf.Max(1, count[Row(p.Y)]));
    }

    /// <summary>A back is hollow below the shoulder blades, so what lies on it leans in toward the waist.</summary>
    static Transform3D OnBack(float back) => new Transform3D(new Basis(Vector3.Right, 0.13f), new Vector3(0, 0.1f, back)) * new Transform3D(Basis.Identity, new Vector3(0, -0.1f, -back));

    /// <summary>A chest rig over a shirt, for people who bought their own.</summary>
    static void Rig(Shapes s, Outfit o, bool plates)
    {
        const Surface F = Surface.Cloth;
        Color gear = o.Gear;
        const float front = -0.138f, back = 0.118f;
        s.Follow = Worn();
        var chest = s.Place;
        if (plates)
        {
            foreach (int z in new[] { -1, 1 }) { s.Place = z > 0 ? chest * OnBack(back) : chest; s.Box(F, new(0, -0.03f, z < 0 ? front - 0.012f : back + 0.012f), new(0.28f, 0.29f, 0.028f), gear.Darkened(0.15f), 0.02f, 0, false, 0, null, 0.78f, 0.9f); }
            s.Place = chest;
        }
        float face = plates ? front - 0.026f : front;
        for (int i = 0; i < 4; i++) Pouch(s, new((i - 1.5f) * 0.07f, -0.115f, face - 0.02f + 0.008f * Mathf.Abs(i - 1.5f)), new(0.063f, 0.16f, 0.038f), i % 2 == 0 ? gear : gear.Darkened(0.07f));
        s.Box(F, new(0, -0.115f, face - 0.002f), new(0.3f, 0.13f, 0.012f), gear.Darkened(0.12f), 0.006f);
        foreach (int e in new[] { -1, 1 })
            Strap(s, gear.Darkened(0.2f), 0.017f, new(0.11f * e, -0.05f, face), new(0.112f * e, 0.07f, front + 0.008f), new(0.108f * e, 0.15f, -0.045f), new(0.095f * e, 0.158f, 0.03f), new(0.05f * e, 0.08f, back), new(-0.07f * e, -0.08f, back - 0.004f), new(-0.15f * e, -0.13f, back - 0.045f));
        s.Place = chest * OnBack(back);
        if (o.Face == 2) s.Tube(F, [new(-0.17f, -0.1f, back + 0.045f), new(0, 0, back + 0.06f), new(0.17f, 0.1f, back + 0.045f)], [0.05f, 0.056f, 0.05f], new("8d7c5c"), 16, true);
        if (o.Face is 0 or 3)
        {
            s.Box(F, new(0, -0.01f, back + 0.055f), new(0.24f, 0.28f, 0.1f), gear.Darkened(0.1f), 0.036f, 0, false, 0.4f, null, 0.8f, 0.7f);
            foreach (int e in new[] { -1, 1 }) Strap(s, Outfit.Dark, 0.008f, new(0.07f * e, 0.13f, back + 0.07f), new(0.072f * e, 0, back + 0.11f), new(0.07f * e, -0.14f, back + 0.1f));
        }
        s.Place = chest;
    }

    /// <summary>The close-fitting end of a glove.</summary>
    static readonly Color Knit = new("37332b");

    /// <summary>A gloved hand that can go from the first shape to the others.</summary>
    static ArrayMesh Hand(Style style, string[] shapes)
    {
        var first = Model.Of(shapes[0]);
        static float[] Flat(Vector3[] all) => [.. all.SelectMany(v => new[] { v.X, v.Y, v.Z })];
        var data = new Godot.Collections.Array();
        data.Resize((int)Mesh.ArrayType.Max);
        data[(int)Mesh.ArrayType.Vertex] = first.At;
        data[(int)Mesh.ArrayType.Normal] = first.Out;
        // Seen this close, a glove is not one cloth: a leather palm, a dark cuff and a pad over the knuckles, found on the open hand where the palm is flat.
        bool right = shapes[0].EndsWith('R');
        var flat = Model.Of(right ? "openR" : "openL");
        var (ahead, palm) = right ? (new Vector3(-0.05f, -0.12f, -1).Normalized(), new Vector3(-1, 0, 0.1f).Normalized()) : (new Vector3(0.62f, 0.1f, -0.8f).Normalized(), new Vector3(0.05f, 1, 0.05f).Normalized());
        Color cloth = Gloves.SrgbToLinear(), leather = new Color("4b4233").SrgbToLinear(), dark = new Color("2f2c26").SrgbToLinear();
        data[(int)Mesh.ArrayType.Color] = flat.At.Select((at, i) =>
        {
            float along = at.Dot(ahead), inner = Mathf.SmoothStep(0.05f, 0.45f, flat.Out[i].Dot(palm)), outer = Mathf.SmoothStep(0.35f, 0.7f, -flat.Out[i].Dot(palm));
            var c = cloth.Lerp(leather, inner);
            c = c.Lerp(dark, 0.75f * outer * Mathf.SmoothStep(0.012f, 0.02f, along) * (1 - Mathf.SmoothStep(0.034f, 0.042f, along)));
            return c.Lerp(dark, Mathf.SmoothStep(-0.05f, -0.058f, along) * 0.85f);
        }).ToArray();
        data[(int)Mesh.ArrayType.TexUV] = first.Lay;
        data[(int)Mesh.ArrayType.Custom0] = Flat(first.At);
        data[(int)Mesh.ArrayType.Custom1] = Flat(first.Out);
        data[(int)Mesh.ArrayType.Index] = first.Order;
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
        var others = new Godot.Collections.Array<Godot.Collections.Array>();
        foreach (var name in shapes[1..])
        {
            mesh.AddBlendShape(name);
            var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = Model.Of(name).At;
            shape[(int)Mesh.ArrayType.Normal] = Model.Of(name).Out;
            others.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data, others, null, (Mesh.ArrayFormat)Shapes.AtRest);
        mesh.SurfaceSetMaterial(0, style.Paint(Surface.Cloth, true));
        return mesh;
    }

    /// <summary>A watch worn over the sleeve, its strap following the cloth.</summary>
    static void Watch(Shapes s, Vector3[] sleeve, float y)
    {
        var near = sleeve.Where(p => Mathf.Abs(p.Y - y) < 0.011f).ToArray();
        var middle = near.Aggregate(Vector3.Zero, (a, b) => a + b) / near.Length;
        const int around = 26;
        Vector3 Way(float a) => new(Mathf.Sin(a), 0, -Mathf.Cos(a));
        float Far(float a) => near.Max(p => (p - middle).Dot(Way(a))) * 1.03f;
        Vector3 At(int i) => middle with { Y = y } + Way(i * Mathf.Tau / around) * Far(i * Mathf.Tau / around);
        for (int i = 0; i < around; i++)
        {
            Vector3 a = At(i), b = At(i + 1), x = (b - a).Normalized();
            s.Box(Surface.Weapon, (a + b) / 2, new(a.DistanceTo(b) * 1.12f, 0.019f, 0.0036f), new("23241f00"), 0.001f, 0, false, 0, new Basis(x, Vector3.Up, x.Cross(Vector3.Up)));
        }
        var face = At(0) with { X = middle.X };
        void Disc(float from, float to, float r, Color c, Surface on = Surface.Weapon) => s.Rod(on, face + new Vector3(0, 0, -from), face + new Vector3(0, 0, -to), r, c, 28);
        Disc(-0.002f, 0.006f, 0.0165f, new("2b2c2d"));
        Disc(0.006f, 0.008f, 0.0155f, new("3c3d3e"));
        Disc(0.008f, 0.0084f, 0.0128f, new("0d100f"), Surface.Glass);
        for (int i = 0; i < 12; i++) { float a = i * Mathf.Tau / 12; s.Box(Surface.Weapon, face + new Vector3(Mathf.Sin(a) * 0.0108f, Mathf.Cos(a) * 0.0108f, -0.0085f), new(0.0009f, i % 3 == 0 ? 0.0034f : 0.002f, 0.0004f), new("b9bda400"), 0.0001f, 0, false, 0, new Basis(Vector3.Back, -a)); }
        foreach (var (a, far) in new[] { (0.9f, 0.006f), (4.2f, 0.0092f) }) s.Box(Surface.Weapon, face + new Vector3(Mathf.Sin(a) * far / 2, Mathf.Cos(a) * far / 2, -0.0087f), new(0.0011f, far, 0.0004f), new("c9ccb400"), 0.0001f, 0, false, 0, new Basis(Vector3.Back, -a));
        s.Rod(Surface.Weapon, face + new Vector3(0.016f, 0, -0.004f), face + new Vector3(0.0195f, 0, -0.004f), 0.0026f, new("4a4a49"), 10);
    }

    /// <summary>First-person arm pieces: upper arm, forearm and hand, right then left. Sizes match the plain boxes.</summary>
    public static Node3D Sleeve(int piece, Color team, Style style)
    {
        var node = new Node3D();
        var s = new Shapes();
        var side = piece < 3 ? "R" : "L";
        Color cloth = new("85826a");
        switch (piece % 3)
        {
            case 0: s.Ready(Surface.Garment, Model.Of("upper" + side), cloth, null, 0, p => p with { Y = p.Y * 1.07f }, false); break;
            case 1:
                // The model's sleeve stops short of its own hand, and here the hand is a separate piece further on.
                // Its cuff draws in round the wrist.
                static Vector3 Worn(Vector3 p)
                {
                    float y = 0.135f - (0.14f - p.Y) * 1.25f, close = 1 - 0.08f * Mathf.SmoothStep(-0.1f, -0.145f, y);
                    return new(p.X * close, y, p.Z * close);
                }
                s.Ready(Surface.Garment, Model.Of("fore" + side), cloth, null, 0, Worn, false);
                // The glove goes on up the arm, so that a bent wrist shows more glove and never an empty sleeve.
                s.Tube(Surface.Cloth, [new(0, -0.05f, 0), new(0, -0.1f, 0), new(0, -0.135f, 0)], [0.02f, 0.025f, 0.0255f], Knit, 18);
                if (side == "L") Watch(s, [.. Model.Of("foreL").At.Select(Worn)], -0.098f);
                break;
            default:
                // The right hand can pull the trigger or open; the left can close round a magazine, open, or pinch.
                var wrist = side == "R" ? new Vector3(0.026f, 0.0083f, 0.066f) : new Vector3(-0.0405f, -0.0295f, 0.0495f);
                var ahead = (side == "R" ? new Vector3(-0.05f, -0.12f, -1) : new Vector3(0.62f, 0.1f, -0.8f)).Normalized();
                var across = ahead.Cross(Vector3.Up).Normalized();
                s.Blob(Surface.Cloth, wrist, side == "R" ? new(0.0225f, 0.0315f, 0.026f) : new(0.0315f, 0.0225f, 0.026f), Knit, 0, 20, 12, new Basis(across, across.Cross(ahead), -ahead));
                node.AddChild(new MeshInstance3D { Mesh = Hand(style, side == "R" ? ["gripR", "pullR", "openR", "holdR"] : ["gripL", "holdL", "openL", "pinchL", "flatL"]), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                break;
        }
        s.AddTo(node, style, moves: true, shadow: false);
        return node;
    }
}
