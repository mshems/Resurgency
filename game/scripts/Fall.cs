using System.Runtime.InteropServices;
using Godot;

namespace Resurgency.Game;

/// <summary>A recording of somebody shot and going down, written by tools/make_falls.py. Ragdoll.cs follows one until the body is on the ground.</summary>
public sealed class Fall
{
    /// <summary>Recorded frames a second.</summary>
    const float Rate = 30;
    const int Pieces = 14, Wide = 3 + Pieces * 4;
    // Which piece is which with left and right swapped.
    static readonly int[] Other = [0, 1, 2, 3, 6, 7, 4, 5, 11, 12, 13, 8, 9, 10];
    static readonly Fall[] All = Read();

    readonly float[] _frames;
    readonly int _count;
    /// <summary>The second by which the body is down.</summary>
    public float Down { get; }

    Fall(float[] frames, int count, float down) => (_frames, _count, Down) = (frames, count, down);

    static Fall[] Read()
    {
        using var file = new BinaryReader(typeof(Fall).Assembly.GetManifestResourceStream("falls.bin")!);
        var all = new Fall[file.ReadInt32()];
        for (int i = 0; i < all.Length; i++)
        {
            int count = file.ReadInt32(), down = file.ReadInt32();
            all[i] = new(MemoryMarshal.Cast<byte, float>(file.ReadBytes(count * Wide * 4)).ToArray(), count, down / Rate);
        }
        return all;
    }

    /// <summary>One that suits a hit, and whether to see it mirrored.</summary>
    /// <param name="push">Which way the round shoves, to the right and to the back of whoever it hit.</param>
    /// <param name="chance">From 0 to 1.</param>
    public static (Fall Fall, bool Mirrored) For(Vector2 push, bool low, bool running, float chance)
    {
        bool second = chance > 0.5f, mirrored = chance * 4 % 1 > 0.5f;
        // Whoever runs goes down the way they were running.
        if (running) return (All[2], mirrored);
        if (low) return (All[5], mirrored);
        // Shot from the right, a body goes to its left.
        if (Mathf.Abs(push.X) > Mathf.Abs(push.Y) * 1.2f) return (All[4], push.X > 0);
        return (All[push.Y >= 0 ? second ? 1 : 0 : second ? 3 : 2], mirrored);
    }

    /// <summary>How far the hips have gone by a moment, and how every piece is turned, for somebody whose hips faced -Z.</summary>
    public Vector3 At(float time, bool mirrored, Quaternion[] turns)
    {
        float at = Mathf.Clamp(time * Rate, 0, _count - 1.001f), t = at - (int)at;
        ReadOnlySpan<float> a = _frames.AsSpan((int)at * Wide, Wide), b = _frames.AsSpan(((int)at + 1) * Wide, Wide);
        for (int i = 0; i < Pieces; i++)
        {
            int k = 3 + i * 4;
            var q = new Quaternion(a[k], a[k + 1], a[k + 2], a[k + 3]).Normalized().Slerp(new Quaternion(b[k], b[k + 1], b[k + 2], b[k + 3]).Normalized(), t);
            turns[mirrored ? Other[i] : i] = mirrored ? new(q.X, -q.Y, -q.Z, q.W) : q;
        }
        return new((mirrored ? -1 : 1) * Mathf.Lerp(a[0], b[0], t), Mathf.Lerp(a[1], b[1], t), Mathf.Lerp(a[2], b[2], t));
    }
}
