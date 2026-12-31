using System.Numerics;
using System.Runtime.InteropServices;

namespace Resurgency.Sim;

/// <summary>How a body stands at one moment of a clip, in its own space: facing -Z, with feet around the origin.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Stand
{
    /// <summary>The hips' way from where they are when standing straight.</summary>
    public Vector3 Hips;
    /// <summary>From the hips to the neck, one long.</summary>
    public Vector3 Spine;
    /// <summary>How far the chest is turned.</summary>
    public float Chest;
    public Quaternion Pelvis;
    public Leg Right, Left;

    public static Stand Mix(in Stand a, in Stand b, float t) => new()
    {
        Hips = Vector3.Lerp(a.Hips, b.Hips, t), Spine = Vector3.Normalize(Vector3.Lerp(a.Spine, b.Spine, t)), Chest = float.Lerp(a.Chest, b.Chest, t),
        Pelvis = Quaternion.Lerp(a.Pelvis, b.Pelvis, t), Right = Leg.Mix(a.Right, b.Right, t), Left = Leg.Mix(a.Left, b.Left, t),
    };
}

/// <param name="Ankle">Across and ahead from the hips, and up from where it is with the foot flat.</param>
/// <param name="Knee">The way the knee points.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct Leg(Vector3 Ankle, Vector3 Knee, Quaternion Foot)
{
    public static Leg Mix(in Leg a, in Leg b, float t) => new(Vector3.Lerp(a.Ankle, b.Ankle, t), Vector3.Lerp(a.Knee, b.Knee, t), Quaternion.Lerp(a.Foot, b.Foot, t));
}

/// <summary>Animated clips, written by tools/make_moves.py. The server, the bots and every screen read the same ones, so rounds hit people where they are drawn.</summary>
public static class Moves
{
    /// <param name="Pace">How far a foot on the ground goes back per radian of the walk cycle.</param>
    public sealed record Clip(float Pace, Stand[] Frames)
    {
        public Stand At(float cycle)
        {
            float at = cycle / MathF.Tau * Frames.Length;
            float whole = MathF.Floor(at);
            int n = Frames.Length, i = (((int)whole % n) + n) % n;
            return Stand.Mix(Frames[i], Frames[(i + 1) % n], at - whole);
        }
    }

    public static readonly Clip Idle, Walk, Jog, Sprint, Kneel, Sneak;

    static Moves()
    {
        using var file = new BinaryReader(typeof(Moves).Assembly.GetManifestResourceStream("moves.bin")!);
        var clips = new Clip[file.ReadInt32()];
        int frames = file.ReadInt32();
        for (int i = 0; i < clips.Length; i++)
            clips[i] = new(file.ReadSingle(), MemoryMarshal.Cast<byte, Stand>(file.ReadBytes(frames * Marshal.SizeOf<Stand>())).ToArray());
        (Idle, Walk, Jog, Sprint, Kneel, Sneak) = (clips[0], clips[1], clips[2], clips[3], clips[4], clips[5]);
    }
}
