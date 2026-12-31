using Godot;

namespace Resurgency.Game;

/// <summary>Values at chosen moments, with a smooth way between them, for hand-made animation.</summary>
public sealed class Track(params (float At, Vector3 Value)[] keys)
{
    public Vector3 this[float t]
    {
        get
        {
            if (t <= keys[0].At) return keys[0].Value;
            if (t >= keys[^1].At) return keys[^1].Value;
            int i = 1;
            while (keys[i].At < t) i++;
            var (from, a) = keys[i - 1];
            var (to, b) = keys[i];
            float long_ = to - from, s = (t - from) / long_;
            // Each key is passed at the speed between its neighbours, and stops where the motion turns round.
            var one = Speed(i - 1) * long_;
            var two = Speed(i) * long_;
            float s2 = s * s, s3 = s2 * s;
            return a * (2 * s3 - 3 * s2 + 1) + one * (s3 - 2 * s2 + s) + b * (3 * s2 - 2 * s3) + two * (s3 - s2);
        }
    }

    Vector3 Speed(int i)
    {
        if (i == 0 || i == keys.Length - 1) return Vector3.Zero;
        var before = (keys[i].Value - keys[i - 1].Value) / (keys[i].At - keys[i - 1].At);
        var after = (keys[i + 1].Value - keys[i].Value) / (keys[i + 1].At - keys[i].At);
        static float Between(float a, float b) => a * b <= 0 ? 0 : 2 * a * b / (a + b);
        return new(Between(before.X, after.X), Between(before.Y, after.Y), Between(before.Z, after.Z));
    }
}
