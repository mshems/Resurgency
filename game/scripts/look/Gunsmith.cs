using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Shapes the long weapons that are not carbines. They all keep the same sight line, bore, grip and magazine well, so hands, reloads and recoil work on every one.
/// Outlines are given as (z, y): the muzzle is along -Z and heights are measured down from the sight line.
/// </summary>
sealed class Gunsmith(Shapes s, Shapes magazine, Shapes bolt, Shapes cover, float front, float barrel, float guard, float stock, float mag, Color fit, bool optic)
{
    const Surface G = Surface.Weapon;
    const float Bore = -0.058f;
    static readonly Color Steel = new("47484a"), Dark = new("37383a"), Worn = new("6c6c69"), Hole = new("0b0c0d00"), Rubber = new("17181900"), Brass = new("bd9c5e");
    readonly float _end = front - guard, _tip = front - barrel;
    static readonly int[] Sides = [-1, 1];

    public void Build(Make make)
    {
        switch (make)
        {
            case Make.Battle: Battle(); break;
            case Make.Marksman: Marksman(); break;
            case Make.Shotgun: Shotgun(); break;
            case Make.Compact: Compact(); break;
            default: Belt(); break;
        }
        Trigger();
    }

    // ---- Parts that several share ----

    void Rail(float from, float to, float y = -0.0292f)
    {
        s.Box(G, new(0, y - 0.0043f, (from + to) / 2), new(0.02f, 0.006f, from - to), Steel, 0.0015f);
        for (float z = from - 0.006f; z > to + 0.004f; z -= 0.0102f) s.Box(G, new(0, y, z), new(0.0215f, 0.0045f, 0.0056f), Dark, 0.0012f);
    }

    void Trigger()
    {
        s.Tube(G, [new(0, -0.1f, 0.066f), new(0, -0.126f, 0.058f), new(0, -0.133f, 0.04f), new(0, -0.131f, 0.012f), new(0, -0.112f, 0.002f)], [0.0036f], Dark, 8);
        s.Tube(G, [new(0, -0.1f, 0.032f), new(0, -0.112f, 0.027f), new(0, -0.122f, 0.031f)], [0.003f], Worn, 6);
        foreach (int e in Sides) s.Rod(G, new(0.016f * e, -0.091f, 0.04f), new(0.0212f * e, -0.091f, 0.04f), 0.003f, Worn, 8);
    }

    void Grip(Color color, float wide = 0.03f, bool ribbed = true)
    {
        s.Plate(G, [new(0.056f, -0.094f), new(0.063f, -0.13f), new(0.083f, -0.178f), new(0.089f, -0.186f), new(0.124f, -0.177f), new(0.122f, -0.168f), new(0.103f, -0.122f), new(0.106f, -0.104f), new(0.116f, -0.094f)], 0, wide, color, 0.008f);
        if (ribbed) foreach (int e in Sides) for (int i = 0; i < 6; i++) s.Box(G, new(wide / 2 * e, -0.124f - i * 0.0085f, 0.0865f + i * 0.0036f), new(0.0016f, 0.0036f, 0.026f), color.Darkened(0.3f), 0.0006f);
        else foreach (int e in Sides) s.Rod(G, new((wide / 2 - 0.001f) * e, -0.145f, 0.094f), new((wide / 2 + 0.0012f) * e, -0.145f, 0.094f), 0.0045f, Worn, 14);
    }

    void Muzzle(float radius, float flash, int slots)
    {
        s.Rod(G, new(0, Bore, _tip - 0.0006f), new(0, Bore, _tip + 0.002f), radius * 0.66f, Hole, 14);
        if (flash <= 0) return;
        s.Tube(G, [new(0, Bore, _tip + flash), new(0, Bore, _tip + flash - 0.004f), new(0, Bore, _tip + 0.002f), new(0, Bore, _tip)], [radius, radius * 1.5f, radius * 1.45f, radius * 1.3f], Dark, 18);
        for (int i = 0; i < slots; i++) { float a = (i + 0.5f) * Mathf.Tau / slots; s.Box(G, new(Mathf.Cos(a) * radius * 1.42f, Bore + Mathf.Sin(a) * radius * 1.42f, _tip + flash * 0.45f), new(0.0018f, 0.0032f, flash * 0.6f), Hole, 0.0004f, 0, false, 0, new Basis(Vector3.Back, a)); }
    }

    /// <summary>A box magazine: how far its foot swings forward, how deep it is front to back, and how wide.</summary>
    void Box(float curve, float deep, float wide, Color color, int ribs, float z = -0.036f)
    {
        var line = Enumerable.Range(0, 8).Select(i => { float t = i / 7f; return new Vector2(z - curve * t * t - 0.004f * t, -0.094f - (mag - 0.02f) * t); }).ToArray();
        magazine.Plate(G, [.. line.Select(p => p + new Vector2(deep / 2, 0)), .. line.Reverse().Select(p => p + new Vector2(-deep / 2, 0.004f))], 0, wide, color, 0.003f);
        foreach (int e in Sides)
            for (int i = 0; i < ribs; i++)
                magazine.Tube(G, [.. line.Skip(2).Take(5).Select(p => new Vector3((wide / 2 - 0.0006f) * e, p.Y, p.X + (i - (ribs - 1) / 2f) * deep / (ribs + 0.6f)))], [0.0023f], color, 6);
        magazine.Box(G, new(0, line[^1].Y - 0.003f, line[^1].X), new(wide + 0.005f, 0.01f, deep + 0.007f), Dark, 0.003f, 0, false, 0, new Basis(Vector3.Right, curve * 4));
        Round(z + 0.022f, -0.089f, 0.0048f, 0.046f);
    }

    void Round(float back, float y, float r, float length) =>
        magazine.Tube(Surface.Metal, [new(0, y, back), new(0, y, back - length * 0.62f), new(0, y, back - length * 0.72f), new(0, y, back - length)], [r, r, r * 0.66f, r * 0.2f], Brass, 12);

    void Port(float z, float length)
    {
        s.Box(G, new(0.0205f, -0.055f, z), new(0.003f, 0.026f, length + 0.01f), Dark, 0.0015f);
        s.Box(G, new(0.0215f, -0.055f, z), new(0.002f, 0.018f, length), Hole, 0.0005f);
        bolt.Box(G, new(0.0208f, -0.055f, z - 0.002f), new(0.004f, 0.016f, length - 0.006f), Worn, 0.0015f);
    }

    /// <summary>A handle that runs with the bolt, on one side.</summary>
    void Handle(float z, int side, float y = -0.05f)
    {
        bolt.Rod(G, new(0.019f * side, y, z), new(0.036f * side, y, z), 0.0038f, Worn, 10);
        bolt.Rod(G, new(0.034f * side, y, z), new(0.05f * side, y, z), 0.0068f, Dark, 16);
    }

    void Sights(float post, Shapes? rear = null) { if (!optic) GunModel.IronSights(s, post, rear); }

    /// <summary>Two legs folded forward under the barrel.</summary>
    void Bipod(float z, float length, float y)
    {
        s.Box(G, new(0, y + 0.006f, z), new(0.03f, 0.014f, 0.026f), Dark, 0.003f);
        foreach (int e in Sides)
        {
            s.Rod(G, new(0.013f * e, y, z), new(0.017f * e, y - 0.004f, z - length * 0.6f), 0.0052f, Steel, 12);
            s.Rod(G, new(0.017f * e, y - 0.004f, z - length * 0.6f), new(0.0185f * e, y - 0.006f, z - length), 0.0036f, Worn, 10);
            s.Box(G, new(0.019f * e, y - 0.0065f, z - length - 0.004f), new(0.011f, 0.008f, 0.014f), Rubber, 0.003f);
        }
    }

    // ---- One each ----

    /// <summary>A long milled receiver, a rounded fore-end with the gas tube above it, and a solid stock.</summary>
    void Battle()
    {
        s.Plate(G, [new(0.14f, -0.045f), new(0.145f, -0.06f), new(0.145f, -0.096f), new(0.03f, -0.1f), new(0.004f, -0.1f), new(0.0f, -0.118f), new(-0.075f, -0.116f), new(front - 0.004f, -0.095f), new(front - 0.004f, -0.042f), new(front + 0.006f, -0.0355f), new(0.12f, -0.0355f)], 0, 0.041f, Steel, 0.0045f);
        // The long cut and raised edge that lighten the side.
        foreach (int e in Sides)
        {
            s.Box(G, new(0.0206f * e, -0.083f, 0.06f), new(0.0016f, 0.007f, 0.14f), Dark, 0.0006f);
            s.Rod(G, new(0.019f * e, -0.084f, 0.132f), new(0.0222f * e, -0.084f, 0.132f), 0.0055f, Worn, 14);
            s.Rod(G, new(0.019f * e, -0.1f, -0.066f), new(0.0222f * e, -0.1f, -0.066f), 0.0042f, Worn, 14);
        }
        s.Box(G, new(-0.0228f, -0.087f, 0.062f), new(0.005f, 0.007f, 0.026f), Worn, 0.0015f, 0, false, 0, new Basis(Vector3.Right, 0.5f));
        Port(-0.004f, 0.086f);
        Handle(-0.05f, -1, -0.046f);
        Rail(0.118f, front + 0.004f);
        // Fore-end, deeper at the back, with finger grooves; the gas tube runs to a block with the front sight on it.
        s.Plate(G, [new(front, -0.04f), new(front, -0.092f), new(front - 0.03f, -0.095f), new(_end + 0.03f, -0.086f), new(_end, -0.08f), new(_end, -0.046f), new(_end + 0.01f, -0.04f)], 0, 0.049f, fit, 0.011f);
        foreach (int e in Sides)
        {
            s.Box(G, new(0.0248f * e, -0.07f, (front + _end) / 2), new(0.0022f, 0.007f, guard * 0.72f), fit.Darkened(0.35f), 0.001f);
            for (int i = 0; i < 4; i++) s.Box(G, new(0.0242f * e, -0.052f, front - 0.045f - i * 0.042f), new(0.0024f, 0.007f, 0.026f), Hole, 0.0008f);
        }
        float gas = _end - 0.045f;
        s.Rod(G, new(0, -0.0375f, front), new(0, -0.0375f, gas - 0.02f), 0.0085f, Dark, 16);
        s.Rod(G, new(0, Bore, front), new(0, Bore, _tip + 0.03f), 0.0092f, Steel, 18);
        s.Plate(G, [new(gas + 0.018f, -0.029f), new(gas + 0.018f, -0.07f), new(gas - 0.014f, -0.07f), new(gas - 0.022f, -0.046f), new(gas - 0.022f, -0.029f)], 0, 0.025f, Dark, 0.003f);
        s.Rod(G, new(0, -0.0375f, gas - 0.024f), new(0, -0.0375f, gas - 0.032f), 0.0068f, Worn, 8);
        Muzzle(0.0092f, 0.062f, 5);
        Sights(gas);
        Grip(fit, 0.031f, false);
        float b = 0.12f + stock;
        s.Plate(G, [new(0.134f, -0.05f), new(0.19f, -0.053f), new(b + 0.006f, -0.061f), new(b + 0.012f, -0.067f), new(b + 0.016f, -0.152f), new(b + 0.004f, -0.158f), new(b - 0.05f, -0.135f), new(0.16f, -0.1f), new(0.134f, -0.097f)], 0, 0.036f, fit, 0.01f);
        s.Plate(G, [new(b + 0.004f, -0.0615f), new(b + 0.02f, -0.064f), new(b + 0.026f, -0.074f), new(b + 0.026f, -0.146f), new(b + 0.014f, -0.157f), new(b + 0.006f, -0.157f)], 0, 0.038f, Rubber, 0.005f);
        foreach (int e in Sides) s.Rod(G, new(0.0165f * e, -0.11f, b - 0.045f), new(0.0192f * e, -0.11f, b - 0.045f), 0.006f, Worn, 14);
        Box(0.008f, 0.074f, 0.0275f, Steel.Darkened(0.12f), 2);
    }

    /// <summary>A long slim guard under an unbroken rail, a heavy fluted barrel, a raised cheek rest and folded legs.</summary>
    void Marksman()
    {
        s.Plate(G, [new(0.13f, -0.036f), new(0.136f, -0.05f), new(0.136f, -0.088f), new(0.1f, -0.1f), new(0.03f, -0.1f), new(0.002f, -0.1f), new(-0.002f, -0.12f), new(-0.073f, -0.118f), new(front, -0.09f), new(front, -0.036f)], 0, 0.041f, fit, 0.006f);
        s.Plate(G, [new(0.122f, -0.0345f), new(0.126f, -0.042f), new(0.126f, -0.074f), new(front + 0.002f, -0.074f), new(front + 0.002f, -0.0345f)], 0, 0.0425f, Steel, 0.005f);
        Port(0.0f, 0.084f);
        Handle(0.052f, 1, -0.052f);
        Rail(0.118f, _end + 0.004f);
        // The guard: a flat-sided tube cut with long windows.
        s.Plate(G, [new(front, -0.035f), new(front, -0.085f), new(_end + 0.012f, -0.081f), new(_end, -0.074f), new(_end, -0.042f), new(_end + 0.01f, -0.035f)], 0, 0.043f, fit, 0.009f);
        foreach (int e in Sides)
            for (float z = front - 0.03f; z > _end + 0.04f; z -= 0.052f)
            {
                s.Box(G, new(0.0212f * e, -0.0515f, z - 0.016f), new(0.0024f, 0.0085f, 0.038f), Hole, 0.0011f, 0, false, 0, new Basis(Vector3.Right, 0.0f));
                s.Box(G, new(0.0212f * e, -0.0675f, z - 0.03f), new(0.0024f, 0.0065f, 0.03f), Hole, 0.0011f);
            }
        // Barrel with flutes, and a brake with open ports.
        s.Tube(G, [new(0, Bore, front), new(0, Bore, _end - 0.01f), new(0, Bore, _tip + 0.05f)], [0.0125f, 0.0122f, 0.0098f], Steel, 24);
        for (int i = 0; i < 6; i++) { float a = i * Mathf.Tau / 6; s.Box(G, new(Mathf.Cos(a) * 0.0108f, Bore + Mathf.Sin(a) * 0.0108f, (_end + _tip) / 2 + 0.014f), new(0.0024f, 0.0034f, (_end - _tip) * 0.62f), Hole, 0.0008f, 0, false, 0, new Basis(Vector3.Back, a)); }
        s.Tube(G, [new(0, Bore, _tip + 0.056f), new(0, Bore, _tip + 0.052f), new(0, Bore, _tip + 0.003f), new(0, Bore, _tip)], [0.0115f, 0.0145f, 0.0145f, 0.0125f], Dark, 24);
        foreach (int e in Sides) for (int i = 0; i < 2; i++) s.Box(G, new(0.0125f * e, Bore, _tip + 0.014f + i * 0.019f), new(0.005f, 0.0155f, 0.0115f), Hole, 0.001f);
        s.Rod(G, new(0, Bore, _tip - 0.0006f), new(0, Bore, _tip + 0.002f), 0.0062f, Hole, 14);
        Bipod(_end + 0.022f, 0.16f, -0.086f);
        Sights(_end + 0.02f);
        Grip(Rubber, 0.03f);
        // Open stock with a cheek piece on two posts and a dial.
        float b = 0.12f + stock;
        s.Plate(G, [new(0.132f, -0.058f), new(b - 0.01f, -0.058f), new(b - 0.01f, -0.078f), new(0.19f, -0.082f), new(0.132f, -0.09f)], 0, 0.03f, fit, 0.006f);
        s.Plate(G, [new(b - 0.038f, -0.056f), new(b + 0.008f, -0.056f), new(b + 0.012f, -0.15f), new(b - 0.006f, -0.154f), new(b - 0.03f, -0.128f)], 0, 0.032f, fit, 0.005f);
        s.Plate(G, [new(0.19f, -0.086f), new(b - 0.02f, -0.128f), new(b - 0.02f, -0.142f), new(0.18f, -0.096f)], 0, 0.022f, fit, 0.005f);
        foreach (float z in new[] { 0.195f, b - 0.055f }) s.Rod(G, new(0, -0.06f, z), new(0, -0.05f, z), 0.0042f, Worn, 10);
        s.Plate(G, [new(0.172f, -0.0475f), new(0.18f, -0.0425f), new(b - 0.036f, -0.0425f), new(b - 0.03f, -0.048f), new(b - 0.034f, -0.0565f), new(0.176f, -0.0565f)], 0, 0.028f, Rubber.Lightened(0.05f) with { A = 0 }, 0.006f);
        s.Plate(G, [new(b + 0.006f, -0.053f), new(b + 0.022f, -0.055f), new(b + 0.028f, -0.066f), new(b + 0.028f, -0.144f), new(b + 0.016f, -0.153f), new(b + 0.008f, -0.153f)], 0, 0.035f, Rubber, 0.005f);
        foreach (int e in Sides) s.Rod(G, new(0.014f * e, -0.068f, b - 0.045f), new(0.021f * e, -0.068f, b - 0.045f), 0.0085f, Dark, 18);
        Box(0.006f, 0.076f, 0.0275f, Dark, 3);
    }

    /// <summary>A plain heavy-walled action, a wooden fore-end, a fat barrel under a pierced heat guard.</summary>
    void Shotgun()
    {
        s.Plate(G, [new(0.136f, -0.046f), new(0.145f, -0.062f), new(0.14f, -0.098f), new(0.03f, -0.1f), new(0.002f, -0.1f), new(-0.002f, -0.114f), new(-0.08f, -0.112f), new(front, -0.092f), new(front, -0.04f), new(front + 0.012f, -0.0345f), new(0.1f, -0.0345f)], 0, 0.043f, Steel.Darkened(0.1f), 0.007f);
        for (int i = 0; i < 9; i++) s.Box(G, new(0, -0.0345f, 0.09f - i * 0.0095f), new(0.03f, 0.0018f, 0.0026f), Dark, 0.0005f);
        foreach (int e in Sides) foreach (float z in new[] { 0.116f, 0.056f, -0.07f }) s.Rod(G, new(0.02f * e, -0.084f, z), new(0.0228f * e, -0.084f, z), 0.0046f, Worn, 14);
        Port(0.002f, 0.078f);
        Handle(0.03f, 1, -0.053f);
        // Barrel, its guard with rows of holes, and a tube below for the action's spring.
        s.Rod(G, new(0, Bore, front), new(0, Bore, _tip), 0.0128f, Steel, 24);
        s.Rod(G, new(0, Bore, _tip + 0.014f), new(0, Bore, _tip - 0.001f), 0.0145f, Dark, 24);
        s.Rod(G, new(0, Bore, _tip - 0.0016f), new(0, Bore, _tip + 0.002f), 0.0098f, Hole, 20);
        float shield = _tip + 0.1f;
        s.Plate(G, [new(front, -0.0325f), new(front, -0.054f), new(shield, -0.054f), new(shield, -0.036f), new(shield + 0.006f, -0.0325f)], 0, 0.034f, Dark, 0.008f);
        for (float z = front - 0.028f; z > shield + 0.016f; z -= 0.0255f)
        {
            foreach (int e in Sides) s.Box(G, new(0.0168f * e, -0.045f, z), new(0.0016f, 0.0075f, 0.0155f), Hole, 0.0007f);
            s.Box(G, new(0, -0.0327f, z), new(0.009f, 0.0014f, 0.0155f), Hole, 0.0006f);
        }
        s.Rod(G, new(0, -0.083f, _end + 0.01f), new(0, -0.083f, _end - 0.055f), 0.0105f, Steel, 20);
        s.Rod(G, new(0, -0.083f, _end - 0.055f), new(0, -0.083f, _end - 0.066f), 0.0122f, Worn, 12);
        s.Box(G, new(0, -0.071f, _end - 0.046f), new(0.018f, 0.032f, 0.012f), Dark, 0.003f);
        // The fore-end swells for the hand, and is ribbed.
        s.Tube(G, [new(0, -0.078f, front - 0.002f), new(0, -0.078f, front - 0.008f), new(0, -0.0785f, front - guard * 0.5f), new(0, -0.078f, _end + 0.01f), new(0, -0.078f, _end)], [0.0215f, 0.0238f, 0.0252f, 0.0232f, 0.02f], fit, 22);
        for (float z = front - 0.05f; z > _end + 0.045f; z -= 0.0125f) s.Rod(G, new(0, -0.0785f, z), new(0, -0.0785f, z - 0.0045f), 0.0258f, fit.Darkened(0.28f), 22);
        Sights(shield + 0.02f);
        Grip(fit, 0.0315f, false);
        float b = 0.12f + stock;
        s.Plate(G, [new(0.13f, -0.052f), new(0.19f, -0.055f), new(b + 0.004f, -0.063f), new(b + 0.01f, -0.069f), new(b + 0.014f, -0.15f), new(b, -0.156f), new(b - 0.07f, -0.128f), new(0.165f, -0.095f), new(0.13f, -0.096f)], 0, 0.037f, fit, 0.012f);
        s.Plate(G, [new(b + 0.002f, -0.063f), new(b + 0.02f, -0.0655f), new(b + 0.027f, -0.077f), new(b + 0.027f, -0.145f), new(b + 0.014f, -0.156f), new(b + 0.004f, -0.156f)], 0, 0.039f, Rubber, 0.006f);
        // Wide and nearly straight, for shells.
        Box(0.02f, 0.066f, 0.0325f, Dark, 2);
        magazine.Rod(Surface.Metal, new(0, -0.087f, -0.008f), new(0, -0.087f, -0.018f), 0.0102f, Brass, 16);
        magazine.Rod(G, new(0, -0.087f, -0.018f), new(0, -0.087f, -0.06f), 0.0099f, new Color("7c2a22") with { A = 0 }, 16);
    }

    /// <summary>Small and round: a tube receiver, a stubby guard, a wire stock and a long thin magazine.</summary>
    void Compact()
    {
        s.Tube(G, [new(0, -0.056f, 0.128f), new(0, -0.056f, 0.122f), new(0, -0.056f, front + 0.004f), new(0, -0.056f, front)], [0.0185f, 0.0205f, 0.0205f, 0.0195f], Steel, 26);
        s.Plate(G, [new(0.124f, -0.066f), new(0.122f, -0.096f), new(0.04f, -0.101f), new(0.002f, -0.1f), new(-0.002f, -0.116f), new(-0.062f, -0.114f), new(-0.072f, -0.07f)], 0, 0.0355f, fit, 0.006f);
        s.Rod(G, new(0, -0.056f, 0.124f), new(0, -0.056f, 0.136f), 0.0218f, Dark, 26);
        Port(-0.006f, 0.05f);
        // The handle lies folded along a tube above the barrel.
        float slot = front - guard * 0.25f;
        s.Rod(G, new(0, -0.0335f, front + 0.01f), new(0, -0.0335f, _end + 0.006f), 0.0092f, Dark, 18);
        s.Box(G, new(-0.0085f, -0.0335f, slot - 0.01f), new(0.004f, 0.004f, guard * 0.55f), Hole, 0.0008f);
        bolt.Rod(G, new(-0.007f, -0.0335f, slot), new(-0.032f, -0.03f, slot), 0.0044f, Worn, 12);
        Rail(0.11f, front + 0.02f);
        // Guard with ribs to hold, and a lip that keeps fingers off the muzzle.
        s.Plate(G, [new(front + 0.002f, -0.042f), new(front + 0.002f, -0.09f), new(front - 0.02f, -0.092f), new(_end + 0.012f, -0.088f), new(_end, -0.094f), new(_end, -0.044f)], 0, 0.041f, fit, 0.008f);
        foreach (int e in Sides) for (int i = 0; i < 5; i++) s.Box(G, new(0.0205f * e, -0.07f, front - 0.022f - i * 0.0165f), new(0.0026f, 0.026f, 0.0052f), fit.Darkened(0.28f), 0.0012f);
        s.Rod(G, new(0, Bore, front), new(0, Bore, _tip + 0.002f), 0.0078f, Steel, 20);
        for (int i = 0; i < 3; i++) { float a = i * Mathf.Tau / 3 + 0.5f; s.Box(G, new(Mathf.Cos(a) * 0.0085f, Bore + Mathf.Sin(a) * 0.0085f, _tip + 0.026f), new(0.004f, 0.0055f, 0.007f), Worn, 0.001f, 0, false, 0, new Basis(Vector3.Back, a)); }
        s.Rod(G, new(0, Bore, _tip + 0.002f), new(0, Bore, _tip), 0.0084f, Dark, 20);
        Muzzle(0.0078f, 0, 0);
        // The ring round the front post.
        s.Box(G, new(0, -0.03f, _end + 0.014f), new(0.022f, 0.012f, 0.022f), Dark, 0.002f);
        Sights(_end + 0.014f);
        Grip(fit, 0.0295f);
        foreach (int e in Sides) s.Rod(G, new(0.017f * e, -0.09f, 0.07f), new(0.022f * e, -0.09f, 0.07f), 0.006f, Worn, 14);
        // Two rods and a bent pad.
        float b = 0.12f + stock;
        foreach (int e in Sides) s.Tube(G, [new(0.0165f * e, -0.06f, 0.11f), new(0.0165f * e, -0.06f, b - 0.02f), new(0.0155f * e, -0.062f, b + 0.004f), new(0.01f * e, -0.07f, b + 0.014f)], [0.0036f], Worn.Darkened(0.25f), 10);
        s.Plate(G, [new(b + 0.006f, -0.05f), new(b + 0.02f, -0.053f), new(b + 0.027f, -0.066f), new(b + 0.027f, -0.128f), new(b + 0.018f, -0.139f), new(b + 0.01f, -0.136f), new(b + 0.016f, -0.12f), new(b + 0.016f, -0.074f), new(b + 0.006f, -0.062f)], 0, 0.034f, Rubber, 0.004f);
        Box(0.03f, 0.032f, 0.0205f, Steel.Darkened(0.1f), 1, -0.03f);
    }

    /// <summary>A feed cover on top, a box of belt below, a thick barrel over a gas tube, a carrying handle and folded legs.</summary>
    void Belt()
    {
        s.Plate(G, [new(0.14f, -0.056f), new(0.145f, -0.07f), new(0.14f, -0.098f), new(0.03f, -0.101f), new(-0.02f, -0.105f), new(front - 0.012f, -0.105f), new(front - 0.012f, -0.056f)], 0, 0.046f, Steel, 0.0045f);
        // The cover: higher over the feed, hinged at the front.
        cover.Plate(G, [new(0.132f, -0.044f), new(0.136f, -0.054f), new(0.136f, -0.059f), new(front + 0.006f, -0.059f), new(front + 0.002f, -0.042f), new(front + 0.014f, -0.0345f), new(0.1f, -0.0345f)], 0, 0.05f, Dark, 0.005f);
        // Under it, the tray the belt lies in, seen only while the cover is up.
        s.Box(G, new(0, -0.0585f, 0.03f), new(0.04f, 0.003f, 0.19f), Worn.Darkened(0.2f), 0.001f);
        s.Box(G, new(-0.004f, -0.056f, -0.03f), new(0.034f, 0.003f, 0.05f), Hole, 0.0008f);
        s.Rod(G, new(-0.027f, -0.053f, front + 0.008f), new(0.027f, -0.053f, front + 0.008f), 0.0055f, Worn, 14);
        foreach (int e in Sides)
        {
            s.Box(G, new(0.0255f * e, -0.05f, 0.118f), new(0.006f, 0.011f, 0.018f), Worn, 0.002f);
            for (int i = 0; i < 5; i++) s.Rod(G, new(0.0215f * e, -0.084f, 0.12f - i * 0.04f), new(0.0242f * e, -0.084f, 0.12f - i * 0.04f), 0.0032f, Worn, 10);
            s.Box(G, new(0.0235f * e, -0.073f, 0.02f), new(0.002f, 0.004f, 0.2f), Dark, 0.0008f);
        }
        (s, var frame) = (cover, s);
        Rail(0.116f, front + 0.018f);
        s = frame;
        // The belt goes in on the left and links leave on the right.
        s.Box(G, new(-0.0265f, -0.066f, -0.03f), new(0.012f, 0.02f, 0.062f), Dark, 0.002f);
        s.Box(G, new(0.0235f, -0.069f, -0.03f), new(0.004f, 0.015f, 0.05f), Hole, 0.001f);
        bolt.Rod(G, new(0.023f, -0.088f, 0.03f), new(0.046f, -0.088f, 0.03f), 0.0052f, Worn, 14);
        // Guard with cooling slots, gas tube, barrel with its handle.
        s.Plate(G, [new(front - 0.01f, -0.064f), new(front - 0.01f, -0.098f), new(front - 0.03f, -0.1f), new(_end + 0.02f, -0.095f), new(_end, -0.088f), new(_end, -0.064f)], 0, 0.05f, fit, 0.009f);
        foreach (int e in Sides) for (float z = front - 0.035f; z > _end + 0.03f; z -= 0.024f) s.Box(G, new(0.0248f * e, -0.08f, z), new(0.0026f, 0.02f, 0.0085f), fit.Darkened(0.4f), 0.0012f);
        for (float z = front - 0.03f; z > _end + 0.03f; z -= 0.0195f) s.Box(G, new(0, -0.0418f, z), new(0.02f, 0.0016f, 0.0105f), Hole, 0.0006f);
        s.Plate(G, [new(front - 0.01f, -0.043f), new(front - 0.01f, -0.06f), new(_end + 0.012f, -0.06f), new(_end + 0.012f, -0.046f), new(_end + 0.018f, -0.0425f)], 0, 0.034f, Dark, 0.006f);
        s.Rod(G, new(0, -0.08f, _end + 0.01f), new(0, -0.08f, _tip + 0.11f), 0.0088f, Dark, 18);
        s.Tube(G, [new(0, Bore, front), new(0, Bore, _end - 0.02f), new(0, Bore, _end - 0.022f), new(0, Bore, _tip + 0.04f)], [0.0135f, 0.0135f, 0.0112f, 0.0105f], Steel, 22);
        s.Plate(G, [new(_tip + 0.128f, -0.045f), new(_tip + 0.128f, -0.09f), new(_tip + 0.098f, -0.09f), new(_tip + 0.092f, -0.07f), new(_tip + 0.092f, -0.045f)], 0, 0.026f, Dark, 0.003f);
        s.Box(G, new(0, -0.036f, _tip + 0.11f), new(0.012f, 0.022f, 0.016f), Dark, 0.002f);
        Muzzle(0.0105f, 0.06f, 6);
        // Folded to the right so it stays out of the sights.
        s.Tube(G, [new(0.012f, -0.052f, _end + 0.05f), new(0.034f, -0.045f, _end + 0.05f), new(0.046f, -0.046f, _end + 0.046f)], [0.0042f], Steel, 10);
        s.Rod(G, new(0.047f, -0.046f, _end + 0.052f), new(0.047f, -0.046f, _end - 0.046f), 0.0098f, Rubber, 16);
        Bipod(_tip + 0.14f, 0.11f, -0.092f);
        Sights(_tip + 0.11f, cover);
        Grip(Rubber, 0.032f);
        float b = 0.12f + stock;
        s.Plate(G, [new(0.136f, -0.06f), new(0.19f, -0.057f), new(b + 0.004f, -0.061f), new(b + 0.01f, -0.067f), new(b + 0.014f, -0.15f), new(b - 0.004f, -0.158f), new(b - 0.05f, -0.15f), new(b - 0.085f, -0.11f), new(0.136f, -0.097f)], 0, 0.04f, fit, 0.009f);
        foreach (int e in Sides) s.Box(G, new(0.0195f * e, -0.083f, b - 0.05f), new(0.0022f, 0.006f, 0.1f), fit.Darkened(0.35f), 0.001f);
        s.Plate(G, [new(b + 0.002f, -0.0615f), new(b + 0.02f, -0.064f), new(b + 0.027f, -0.076f), new(b + 0.027f, -0.145f), new(b + 0.014f, -0.157f), new(b + 0.004f, -0.157f)], 0, 0.042f, Rubber, 0.005f);
        // A soft box hung under the feed, with the belt climbing out of it on the left.
        float low = -0.107f - mag;
        var bag = new Color("5d5841") with { A = 0 };
        magazine.Box(G, new(-0.012f, (low - 0.107f) / 2, -0.04f), new(0.082f, mag, 0.132f), bag, 0.014f, 0, false, 0, null, 0.86f, 0.94f);
        magazine.Box(G, new(-0.012f, -0.113f, -0.04f), new(0.074f, 0.012f, 0.126f), Dark, 0.003f);
        foreach (float z in new[] { -0.075f, -0.005f }) magazine.Box(G, new(-0.0535f, (low - 0.107f) / 2 + 0.01f, z), new(0.004f, mag * 0.7f, 0.02f), bag.Darkened(0.3f), 0.0015f);
        for (int i = 0; i < 7; i++)
        {
            float t = i / 6f;
            var at = new Vector3(-0.046f + 0.022f * t * t, -0.112f + 0.046f * t, 0);
            magazine.Tube(Surface.Metal, [at + new Vector3(0, 0, -0.008f), at + new Vector3(0, 0, -0.038f), at + new Vector3(0, 0, -0.043f), at + new Vector3(0, 0, -0.06f)], [0.0046f, 0.0046f, 0.003f, 0.0008f], Brass, 10);
            magazine.Box(G, at + new Vector3(0, 0, -0.026f), new(0.0105f, 0.0068f, 0.008f), Dark, 0.001f);
        }
    }
}
