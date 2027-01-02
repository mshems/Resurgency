using System.Numerics;
using System.Runtime.InteropServices;

namespace Resurgency.Sim;

/// <summary>How a body stands at one moment, in its own space: hips facing -Z, with feet around the origin.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Stand
{
    /// <summary>The hips' way from where they are when standing straight.</summary>
    public Vector3 Hips;
    /// <summary>From the hips to the neck, one long.</summary>
    public Vector3 Spine;
    public Quaternion Chest, Pelvis;
    public Leg Right, Left;
    /// <summary>How fast the recorded person was going, to the right and ahead, and how fast they were turning.</summary>
    public Vector2 Going;
    public float Turning;
    /// <summary>Share of a stride: half way through one, the right foot is on the ground passing under the body.</summary>
    public float Phase;
    /// <summary>1 with the foot on the ground.</summary>
    public float RightDown, LeftDown;

    public static Stand Mix(in Stand a, in Stand b, float t) => t <= 0 ? a : t >= 1 ? b : new()
    {
        Hips = Vector3.Lerp(a.Hips, b.Hips, t), Spine = Vector3.Normalize(Vector3.Lerp(a.Spine, b.Spine, t)), Chest = Quaternion.Lerp(a.Chest, b.Chest, t),
        Pelvis = Quaternion.Lerp(a.Pelvis, b.Pelvis, t), Right = Leg.Mix(a.Right, b.Right, t), Left = Leg.Mix(a.Left, b.Left, t),
        Going = Vector2.Lerp(a.Going, b.Going, t), Turning = float.Lerp(a.Turning, b.Turning, t), Phase = t < 0.5f ? a.Phase : b.Phase,
        RightDown = float.Lerp(a.RightDown, b.RightDown, t), LeftDown = float.Lerp(a.LeftDown, b.LeftDown, t),
    };

    /// <summary>The same with left and right swapped.</summary>
    public readonly Stand Mirrored() => new()
    {
        Hips = Flip(Hips), Spine = Flip(Spine), Chest = Flip(Chest), Pelvis = Flip(Pelvis), Right = Flip(Left), Left = Flip(Right),
        Going = Going with { X = -Going.X }, Turning = -Turning, Phase = Phase, RightDown = LeftDown, LeftDown = RightDown,
    };

    static Vector3 Flip(Vector3 v) => v with { X = -v.X };
    static Quaternion Flip(Quaternion q) => new(q.X, -q.Y, -q.Z, q.W);
    static Leg Flip(Leg l) => new(Flip(l.Ankle), Flip(l.Knee), Flip(l.Foot));

    /// <summary>Turned about the vertical, all but how it was going.</summary>
    public readonly Stand Turned(Quaternion by)
    {
        var back = Quaternion.Conjugate(by);
        Leg Round(Leg l) => new(Vector3.Transform(l.Ankle, by), Vector3.Transform(l.Knee, by), by * l.Foot);
        return this with { Hips = Vector3.Transform(Hips, by), Spine = Vector3.Transform(Spine, by), Chest = by * Chest * back, Pelvis = by * Pelvis, Right = Round(Right), Left = Round(Left) };
    }
}

/// <param name="Ankle">Across and ahead from the middle of the body, and up from where it is with the foot flat.</param>
/// <param name="Knee">The way the knee points.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct Leg(Vector3 Ankle, Vector3 Knee, Quaternion Foot)
{
    public static Leg Mix(in Leg a, in Leg b, float t) => new(Vector3.Lerp(a.Ankle, b.Ankle, t), Vector3.Lerp(a.Knee, b.Knee, t), Quaternion.Lerp(a.Foot, b.Foot, t));
}

/// <summary>
/// Recordings of real people moving, written by tools/make_moves.py, each also kept mirrored.
/// The server, the bots and every screen read the same ones, so rounds hit people where they are drawn.
/// </summary>
public static class Moves
{
    /// <summary>Recorded frames a second.</summary>
    public const float Rate = 100 / 3f;
    /// <summary>What is compared to find a fitting moment: where feet are and how they move, how the body goes and will go, whether it is speeding up, and how it leans.</summary>
    public const int Traits = 32;

    /// <summary>A stretch of frames that follow each other.</summary>
    public readonly record struct Take(int From, int Count)
    {
        public int End => From + Count;
    }

    public static readonly Stand[] Frames;
    public static readonly Take[] Takes;
    /// <summary>Loops made by hand: standing ready, and kneeling.</summary>
    public static readonly Take Ready, Kneel;
    static readonly Take[] Tall, Low;
    /// <summary>Jumps. Their phase is the share of the flight that has passed: below 0 before it and above 1 after.</summary>
    static readonly Take[] Jumps;
    /// <summary>The one on the spot with a rifle in the hands.</summary>
    static readonly Take Hop;
    static readonly int[] TakeOf;
    /// <summary>For each frame, whether its take starts over when it ends.</summary>
    static readonly bool[] Round;
    static readonly float[] Known, Scale;

    static Moves()
    {
        using var file = new BinaryReader(typeof(Moves).Assembly.GetManifestResourceStream("moves.bin")!);
        int count = file.ReadInt32(), low = file.ReadInt32(), jumps = file.ReadInt32(), tallLoops = file.ReadInt32(), lowLoops = file.ReadInt32(), wide = file.ReadInt32();
        var lengths = new int[count];
        for (int i = 0; i < count; i++) lengths[i] = file.ReadInt32();
        int half = lengths.Sum();
        var numbers = new float[half * wide];
        for (int i = 0; i < numbers.Length; i++) numbers[i] = file.ReadInt16() / 4000f;
        Frames = new Stand[half * 2];
        MemoryMarshal.Cast<float, Stand>(numbers).CopyTo(Frames);
        for (int i = 0; i < half; i++) Frames[half + i] = Frames[i].Mirrored();
        Takes = new Take[count * 2];
        TakeOf = new int[Frames.Length];
        for (int i = 0, at = 0; i < count * 2; at += lengths[i % count], i++)
        {
            Takes[i] = new(at, lengths[i % count]);
            Array.Fill(TakeOf, i, at, Takes[i].Count);
        }
        (Ready, Kneel) = (Takes[0], Takes[1]);
        int loops = 2 + tallLoops + lowLoops;
        Round = new bool[Frames.Length];
        for (int i = 0; i < Frames.Length; i++) Round[i] = TakeOf[i] % count < loops;
        // The other foot is half a stride on, but a jump is a jump.
        for (int i = half; i < Frames.Length; i++) if (!IsJumpTake(TakeOf[i], count, low, jumps)) Frames[i].Phase = (Frames[i].Phase + 0.5f) % 1;
        // Nobody stands ready left-handed, or carries a rifle that way: the loops were all recorded with one, and are not used in a mirror.
        int lows = 2 + tallLoops;
        Tall = [Ready, .. Takes[2..lows], .. Takes[loops..(count - low - jumps)], .. Takes[(count + loops)..^(low + jumps)]];
        Jumps = [.. Takes[(count - low - jumps)..(count - low)], .. Takes[^(low + jumps)..^low]];
        Hop = Takes[count - low - 1];
        Low = [Kneel, .. Takes[lows..loops], .. Takes[(count - low)..count], .. Takes[^low..]];

        Settle();

        Known = new float[Frames.Length * Traits];
        for (int i = 0; i < Frames.Length; i++) Describe(i, Known.AsSpan(i * Traits, Traits));
        // Each kind of trait counts by how much it varies over all recordings.
        Scale = new float[Traits];
        (int From, int Count, float Weight)[] kinds = [(0, 6, 0.9f), (6, 6, 0.8f), (12, 2, 1.3f), (14, 1, 0.4f), (15, 3, 1.7f), (18, 3, 1.4f), (21, 3, 1.1f), (24, 2, 1.2f), (26, 2, 0.8f), (28, 1, 0.5f), (29, 3, 0)];
        foreach (var (from, n, weight) in kinds)
        {
            double sum = 0;
            for (int i = 0; i < Frames.Length; i++) for (int k = from; k < from + n; k++) sum += Known[i * Traits + k] * Known[i * Traits + k];
            for (int k = from; k < from + n; k++) Scale[k] = weight / (float)Math.Sqrt(sum / (Frames.Length * n) + 1e-9);
        }
        for (int i = 0; i < Known.Length; i++) Known[i] *= Scale[i % Traits];
    }

    /// <summary>
    /// The view keeps the head higher than most recorded people carried theirs, so how low they went on the whole only counts in part. Much of how far each step lifts and drops them is kept:
    /// without it a body glides along on top of its legs. People going low are measured from <see cref="Lowness"/>.
    /// </summary>
    static void Settle()
    {
        const float most = 0.07f, bounce = 0.045f;
        const int half = (int)(Rate / 2);
        var high = Array.ConvertAll(Frames, f => f.Hips.Y);
        foreach (var take in Takes)
        {
            bool low = IsLow(take.From), jump = IsJump(take.From);
            for (int i = take.From; i < take.End; i++)
            {
                // A loop is one stride long. In anything else, a stride is about a second.
                int from = Loops(take) ? take.From : Math.Max(take.From, i - half), to = Loops(take) ? take.End : Math.Min(take.End, i + half + 1);
                var near = high[from..to];
                float mean = jump ? high[i] : near.Average(), level = low ? -Lowness : mean > 0 ? mean : -most * MathF.Tanh(-mean / most);
                // On screen, all that real people rise and fall looks like bounding.
                float kept = Math.Min(0.8f, bounce / MathF.Max(near.Max() - near.Min(), 0.01f));
                Frames[i].Hips.Y = level + kept * (high[i] - mean);
            }
        }
    }

    /// <summary>How far below standing straight the hips of somebody going low are, on average.</summary>
    public const float Lowness = 0.11f;

    static bool IsJumpTake(int take, int count, int low, int jumps) => take % count >= count - low - jumps && take % count < count - low;

    public static Take Of(int frame) => Takes[TakeOf[frame]];

    public static bool IsLow(int frame) => Array.IndexOf(Low, Of(frame)) >= 0;

    /// <summary>Asked for every person drawn or shot at, so it only compares numbers.</summary>
    public static bool IsJump(int frame) => Jumps[0].From <= frame && frame < Jumps[Jumps.Length / 2 - 1].End || Jumps[Jumps.Length / 2].From <= frame && frame < Jumps[^1].End;

    /// <summary>The moment of this take's flight, by the share of it that has passed.</summary>
    public static float Aloft(in Take jump, float share)
    {
        int from = jump.From, to = jump.End - 1;
        while (from < to && Frames[from].Phase < 0) from++;
        while (to > from && Frames[to].Phase > 1) to--;
        return from + Math.Clamp(share, 0, 1) * (to - from) + 0.001f;
    }

    /// <summary>The jump that starts most like this: going this way, with feet as they are in this frame.</summary>
    public static Take Jump(int feet, Vector2 going)
    {
        if (going.Length() < 1.3f) return Hop;
        var best = Jumps[0];
        float least = float.PositiveInfinity;
        foreach (var jump in Jumps)
        {
            int at = (int)Aloft(jump, 0);
            var off = Vector2.DistanceSquared(Frames[(int)Aloft(jump, 0.5f)].Going, going) * 0.3f;
            for (int k = 0; k < 6; k++) off += MathF.Pow((Known[at * Traits + k] - Known[feet * Traits + k]) / Scale[k], 2) * 3;
            if (off < least) (best, least) = (jump, off);
        }
        return best;
    }

    static bool Loops(in Take take) => Round[take.From];

    /// <summary>Whether this frame is part of somebody going on and on the same way.</summary>
    public static bool IsSteady(int frame) => Round[frame] && frame >= Kneel.End;

    // tools/make_moves.py keeps the loops of a gait together: ahead, ahead to the left and right, left, right, back, back to the left and right. Sprinting has only the first three.
    const int EachGait = 8, SprintsFrom = 2 + 2 * EachGait, Sprints = 3;
    static readonly int[] Ways = [0, 1, 3, 6, 5, 7, 4, 2];

    /// <summary>The same point of a stride in the loop recorded going this way, in eighths of a turn to the left. Seen from hips that are turned aside, two neighbours look alike.</summary>
    public static int Going(int frame, int eighth)
    {
        int take = TakeOf[frame], way = Ways[eighth];
        if (!IsSteady(frame) || take >= Takes.Length / 2) return frame;
        bool sprint = take >= SprintsFrom && take < SprintsFrom + Sprints;
        if (sprint && way >= Sprints) return frame;
        int first = sprint ? SprintsFrom : take < SprintsFrom ? take - (take - 2) % EachGait : SprintsFrom + Sprints;
        var to = Takes[first + way];
        if (first + way == take) return frame;
        int best = to.From;
        for (int i = to.From; i < to.End; i++)
            if (MathF.Abs(MathF.IEEERemainder(Frames[i].Phase - Frames[frame].Phase, 1)) < MathF.Abs(MathF.IEEERemainder(Frames[best].Phase - Frames[frame].Phase, 1))) best = i;
        return best;
    }

    /// <summary>The body part way between two frames.</summary>
    public static Stand At(float frame)
    {
        int i = Math.Clamp((int)frame, 0, Frames.Length - 1);
        var take = Of(i);
        int next = i + 1 < take.End ? i + 1 : Loops(take) ? take.From : i;
        return Stand.Mix(Frames[i], Frames[next], frame - i);
    }

    /// <summary>How many frames one moment is after another in the same take, past its end if it starts over, or null when they are in different ones.</summary>
    public static float? Between(float from, float to)
    {
        var take = Of((int)from);
        if (take != Of((int)to)) return null;
        return Loops(take) && to < from - take.Count / 2 ? to - from + take.Count : to - from;
    }

    /// <summary>The moment some frames on in the same take.</summary>
    public static float On(float frame, float by)
    {
        var take = Of((int)frame);
        return frame + by < take.End || !Loops(take) ? frame + by : frame + by - take.Count;
    }

    /// <summary>The frame some seconds on, or null when the recording has ended.</summary>
    public static float? After(float frame, float seconds)
    {
        var take = Of((int)frame);
        var next = frame + seconds * Rate;
        if (next < take.End - 1.01f) return next;
        return Loops(take) ? take.From + (next - take.From) % take.Count : null;
    }

    /// <summary>Fills in nine traits from 15 on: where the body will be and which way its hips will face after a fifth of a second, two and three.</summary>
    public static void Ahead(Span<float> traits, Func<float, (Vector2 Going, float Turning)> plan)
    {
        const float step = 0.05f;
        Vector2 at = default;
        float turn = 0;
        for (int i = 1; i <= 12; i++)
        {
            var (going, turning) = plan((i - 0.5f) * step);
            var (s, c) = MathF.SinCos(turn);
            // Turned to the left, ahead is partly to the left.
            at += new Vector2(going.X * c - going.Y * s, going.X * s + going.Y * c) * step;
            turn += turning * step;
            if (i % 4 != 0) continue;
            int k = 15 + (i / 4 - 1) * 3;
            (traits[k], traits[k + 1], traits[k + 2]) = (at.X, at.Y, turn * 0.5f);
        }
    }

    static void Describe(int i, Span<float> to)
    {
        var take = Of(i);
        bool loops = Loops(take);
        int At(int frame) => loops ? take.From + (frame - take.From + take.Count * 9) % take.Count : Math.Clamp(frame, take.From, take.End - 1);
        int before = At(i - 1), after = At(i + 1);
        ref var now = ref Frames[i];
        var speed = Rate / (loops ? 2 : MathF.Max(1, after - before));
        now.Right.Ankle.CopyTo(to);
        now.Left.Ankle.CopyTo(to[3..]);
        ((Frames[after].Right.Ankle - Frames[before].Right.Ankle) * speed).CopyTo(to[6..]);
        ((Frames[after].Left.Ankle - Frames[before].Left.Ankle) * speed).CopyTo(to[9..]);
        (to[12], to[13], to[14]) = (now.Going.X, now.Going.Y, now.Turning);
        Ahead(to, t =>
        {
            var then = Frames[At(i + (int)(t * Rate))];
            return (then.Going, then.Turning);
        });
        // Someone braking leans back with their feet ahead, which looks wrong on someone running on.
        int early = At(i - 3), late = At(i + 3);
        ((Frames[late].Going - Frames[early].Going) * (Rate / (loops ? 6 : MathF.Max(1, late - early)))).CopyTo(to[24..]);
        (to[26], to[27], to[28]) = (now.Spine.X, now.Spine.Z, now.Hips.Y);
    }

    /// <summary>The frame of someone going steadily like this, at this share of a stride.</summary>
    /// <param name="round">Only among those who go on and on.</param>
    public static int Steady(Vector2 going, float phase, bool low, bool round = false)
    {
        int best = low ? Kneel.From : Ready.From;
        if (going.Length() < 0.3f) return best;
        float least = float.PositiveInfinity;
        foreach (var take in (low ? Low : Tall)[1..])
            for (int i = take.From; i < take.End; i++)
            {
                if (round && !IsSteady(i)) break;
                ref var f = ref Frames[i];
                var off = Vector2.DistanceSquared(f.Going, going) + 6 * MathF.Pow(MathF.IEEERemainder(f.Phase - phase, 1), 2) + 0.05f * f.Turning * f.Turning;
                if (off < least) (best, least) = (i, off);
            }
        return best;
    }

    /// <summary>The recorded moment whose traits are nearest.</summary>
    /// <param name="feet">The frame that shows how the feet are now, so that they carry on from there.</param>
    /// <param name="wanted">Traits from 12 to 25: how the body goes and will go, and how fast that changes.</param>
    /// <param name="low">Whether to look among crouched people.</param>
    /// <param name="steady">0 to 1: how much it counts against a recording that it will end. Someone who keeps going the same way needs one that does not.</param>
    /// <returns>The best frame, how far off it is, and how far off carrying on from <paramref name="feet"/> would be.</returns>
    public static (int Frame, float Off, float Stay) Find(int feet, ReadOnlySpan<float> wanted, bool low, float steady = 0)
    {
        Span<float> q = stackalloc float[Traits];
        for (int k = 0; k < Traits; k++) q[k] = k is < 12 or >= 26 ? Known[feet * Traits + k] : wanted[k] * Scale[k];
        ReadOnlySpan<Vector<float>> want = MemoryMarshal.Cast<float, Vector<float>>(q);
        static float Off(int i, ReadOnlySpan<Vector<float>> want, float limit)
        {
            var known = MemoryMarshal.Cast<float, Vector<float>>(Known.AsSpan(i * Traits, Traits));
            float sum = 0;
            for (int k = known.Length - 1; k >= 0 && sum < limit; k--)
            {
                var d = known[k] - want[k];
                sum += Vector.Dot(d, d);
            }
            return sum;
        }
        int best = feet;
        float least = float.PositiveInfinity;
        foreach (var take in low ? Low : Tall)
        {
            // The end of a recording leads nowhere.
            int end = Loops(take) ? take.End : take.End - 9;
            // Every other frame is near enough.
            float ends = Loops(take) ? 0 : 6 * steady;
            for (int i = take.From; i < end; i += 2)
            {
                var off = ends + Off(i, want, least - ends);
                if (off < least) (best, least) = (i, off);
            }
        }
        return (best, least, Off(feet, want, float.PositiveInfinity) + (Round[feet] ? 0 : 6 * steady));
    }
}
