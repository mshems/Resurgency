using System.Text;
using Godot;

namespace Resurgency.Game;

/// <summary>Two hands through an animator's clip, from clips.bin, which tools/make_clips.py writes.</summary>
public sealed class Clip
{
    /// <summary>How the right hand, with the weapon in it, has moved and turned since the start, and where the left is from it, as the weapon sees it.</summary>
    public readonly record struct Hands(Vector3 Moved, Quaternion Turned, Vector3 Left, Quaternion LeftTurned);

    static readonly Dictionary<string, Clip> All = Read();
    readonly Hands[] _hands;

    Clip(Hands[] hands) => _hands = hands;

    public static Clip? Named(string name) => All.GetValueOrDefault(name);

    /// <summary>The hands at this share of the clip.</summary>
    public Hands this[float share]
    {
        get
        {
            float at = Mathf.Clamp(share, 0, 1) * (_hands.Length - 1);
            int i = Mathf.Min((int)at, _hands.Length - 2);
            var (a, b, t) = (_hands[i], _hands[i + 1], at - i);
            return new(a.Moved.Lerp(b.Moved, t), a.Turned.Slerp(b.Turned, t), a.Left.Lerp(b.Left, t), a.LeftTurned.Slerp(b.LeftTurned, t));
        }
    }

    static Dictionary<string, Clip> Read()
    {
        var all = new Dictionary<string, Clip>();
        using var file = Godot.FileAccess.Open("res://look/clips.bin", Godot.FileAccess.ModeFlags.Read);
        if (file is null) return all;
        float Next() => file.GetFloat();
        Vector3 Place() => new(Next(), Next(), Next());
        Quaternion Turn() => new Quaternion(Next(), Next(), Next(), Next()).Normalized();
        for (uint left = file.Get32(); left > 0; left--)
        {
            var name = Encoding.ASCII.GetString(file.GetBuffer(file.Get8()));
            var hands = new Hands[file.Get32()];
            Next();
            for (int i = 0; i < hands.Length; i++) hands[i] = new(Place(), Turn(), Place(), Turn());
            all[name] = new(hands);
        }
        return all;
    }
}
