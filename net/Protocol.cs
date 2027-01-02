using System.Numerics;
using System.Reflection;
using LiteNetLib.Utils;
using Resurgency.Sim;

namespace Resurgency.Net;

/// <summary>Shared message layout. Raise Version whenever it changes, so mismatched copies are told to update.</summary>
public static class Protocol
{
    public const int Version = 69;
    /// <summary>Ids from here on belong to bots.</summary>
    public const byte FirstBot = 100;
    public const string Magic = "RSG";
    public const int DefaultPort = 7777;
    public const float SendInterval = 1 / 30f;
    public const int MaxName = 24, MaxLine = 160;

    /// <summary>The version of the game people see, from Directory.Build.props. Version only says which copies can play together.</summary>
    public static readonly string Release = typeof(Protocol).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public enum ToServer : byte { Pose, Shot, Hit, Deploy, Throw, Burst, Vote, Say, Side }
    public enum ToClient : byte { Welcome, Settings, Joined, Left, Spawned, Poses, Shot, Damage, Round, Throw, Burst, Votes, Said }

    /// <summary>Text from a player with anything unprintable taken out.</summary>
    public static string Clean(string text, int most)
    {
        text = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text[..Math.Min(text.Length, most)];
    }

    public static NetDataWriter Hello(string name, string password, string loadout, int version = Version)
    {
        var w = new NetDataWriter();
        w.Put(Magic); w.Put(version); w.Put(password); w.Put(name); w.Put(loadout);
        return w;
    }

    public static void Put(this NetDataWriter w, Vector3 v) { w.Put(v.X); w.Put(v.Y); w.Put(v.Z); }

    /// <summary>Reads a position or direction, refusing anything that is not a real number.</summary>
    public static Vector3 GetVector(this NetDataReader r)
    {
        var v = new Vector3(r.GetFloat(), r.GetFloat(), r.GetFloat());
        return float.IsFinite(v.X + v.Y + v.Z) ? v : throw new InvalidDataException("bad vector");
    }

    public static float GetNumber(this NetDataReader r)
    {
        var v = r.GetFloat();
        return float.IsFinite(v) ? v : throw new InvalidDataException("bad number");
    }

    public const int MaxId = 80;

    static short Pack(float v, float scale) => (short)Math.Clamp(MathF.Round(v * scale), short.MinValue, short.MaxValue);

    /// <summary>A value from 0 to 1 in one byte. Anything above 0 stays above 0.</summary>
    static byte Share(float v) => (byte)Math.Clamp(MathF.Ceiling(v * 255 - 0.01f), 0, 255);

    const float AngleScale = 10000;

    public static void Put(this NetDataWriter w, in Pose p)
    {
        w.Put(p.Position);
        w.Put(Pack(p.Velocity.X, 500)); w.Put(Pack(p.Velocity.Y, 500)); w.Put(Pack(p.Velocity.Z, 500));
        w.Put(Pack(MathF.IEEERemainder(p.Yaw, MathF.Tau), AngleScale)); w.Put(Pack(p.Pitch, AngleScale));
        w.Put(Pack(p.Height, AngleScale)); w.Put(Pack(p.Lean, AngleScale));
        // Left over from a throw or a landing, which is seldom.
        bool after = p.Steps.Thrown > 0 || p.Steps.Bowed > 0 || p.Steps.Sunk > 0;
        bool tosses = p.Toss > 0 && (p.Throw > 0 || p.Steps.Bowed > 0);
        w.Put((byte)((tosses ? 128 : 0) | (after ? 64 : 0) | (p.Sprinting ? 1 : 0) | (p.Grounded ? 2 : 0) | (p.Sidearm ? 4 : 0) | (Math.Clamp(p.Grenade, 0, 7) << 3)));
        w.Put(Share(p.Aim)); w.Put(Share(p.Lowered)); w.Put(Share(p.Reload)); w.Put(Share(p.Stride / MathF.Tau));
        w.Put(Share(p.Away)); w.Put(Share(p.Throw));
        w.Put(Share(p.Vault));
        if (p.Vault > 0)
        {
            var at = p.VaultAt - p.Position;
            w.Put(Small(at.X, 40)); w.Put(Small(at.Y, 40)); w.Put(Small(at.Z, 40));
            w.Put((byte)Math.Clamp(MathF.Round(p.VaultRise * 100), 0, 255)); w.Put((byte)Math.Clamp(MathF.Round(p.VaultDrop * 75), 0, 255));
        }
        var s = p.Steps;
        w.PutFrame(s.First); w.PutFrame(s.Second); w.PutFrame(s.Third);
        w.Put(Share(s.SecondShare)); w.Put(Share(s.ThirdShare)); w.Put(Small(s.Yaw, 90));
        foreach (var foot in (ReadOnlySpan<Vector3>)[s.Right, s.Left]) { w.Put(Small(foot.X, 250)); w.Put(Small(foot.Y, 250)); w.Put(Small(foot.Z, 250)); }
        w.Put(Small(s.RightTurn, 80)); w.Put(Small(s.LeftTurn, 80));
        w.Put(Small(s.Push.X, 500)); w.Put(Small(s.Push.Y, 500)); w.Put(Small(s.Late.X, 12)); w.Put(Small(s.Late.Y, 12));
        if (after) { w.Put(Share(s.Thrown)); w.Put(Share(s.Bowed)); w.Put(Share(s.Sunk * 2)); }
        if (tosses) w.Put(Share(p.Toss));
    }

    static sbyte Small(float v, float scale) => (sbyte)Math.Clamp(MathF.Round(v * scale), -127, 127);

    /// <summary>A recorded frame, and how far it is to the next.</summary>
    static void PutFrame(this NetDataWriter w, float frame) { w.Put((ushort)frame); w.Put((byte)((frame - MathF.Floor(frame)) * 256)); }

    static float GetFrame(this NetDataReader r)
    {
        var frame = r.GetUShort() + r.GetByte() / 256f;
        return frame < Moves.Frames.Length ? frame : throw new InvalidDataException("no such frame");
    }

    public static Pose GetPose(this NetDataReader r)
    {
        var p = new Pose
        {
            Position = r.GetVector(),
            Velocity = new Vector3(r.GetShort(), r.GetShort(), r.GetShort()) / 500,
            Yaw = r.GetShort() / AngleScale, Pitch = r.GetShort() / AngleScale,
            Height = r.GetShort() / AngleScale, Lean = r.GetShort() / AngleScale,
        };
        var flags = r.GetByte();
        (p.Sprinting, p.Grounded, p.Sidearm, p.Grenade) = ((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, flags >> 3 & 7);
        (p.Aim, p.Lowered, p.Reload, p.Stride) = (r.GetByte() / 255f, r.GetByte() / 255f, r.GetByte() / 255f, r.GetByte() / 255f * MathF.Tau);
        (p.Away, p.Throw) = (r.GetByte() / 255f, r.GetByte() / 255f);
        p.Vault = r.GetByte() / 255f;
        if (p.Vault > 0) (p.VaultAt, p.VaultRise, p.VaultDrop) = (p.Position + new Vector3(r.GetSByte(), r.GetSByte(), r.GetSByte()) / 40, r.GetByte() / 100f, r.GetByte() / 75f);
        Vector3 Foot() => new Vector3(r.GetSByte(), r.GetSByte(), r.GetSByte()) / 250;
        p.Steps = new() { First = r.GetFrame(), Second = r.GetFrame(), Third = r.GetFrame(), SecondShare = r.GetByte() / 255f, ThirdShare = r.GetByte() / 255f, Yaw = r.GetSByte() / 90f, Right = Foot(), Left = Foot(), RightTurn = r.GetSByte() / 80f, LeftTurn = r.GetSByte() / 80f, Push = new(r.GetSByte() / 500f, r.GetSByte() / 500f), Late = new(r.GetSByte() / 12f, r.GetSByte() / 12f) };
        if ((flags & 64) != 0) (p.Steps.Thrown, p.Steps.Bowed, p.Steps.Sunk) = (r.GetByte() / 255f, r.GetByte() / 255f, r.GetByte() / 510f);
        if ((flags & 128) != 0) p.Toss = r.GetByte() / 255f;
        return p;
    }
}

/// <summary>
/// Smooths another player's movement. Updates arrive unevenly, so they are played back slightly late,
/// on the sender's own clock, and blended.
/// </summary>
public sealed class Track
{
    /// <summary>How far behind to play. Covers a lost update and normal jitter.</summary>
    public const double Delay = 0.1;
    const float MaxGuess = 0.12f;
    readonly List<(double Time, Pose Pose)> _updates = [];
    double _offset;
    bool _started;

    public bool Ready => _updates.Count > 0;
    public Pose Latest => _updates[^1].Pose;

    public void Clear() { _updates.Clear(); _started = false; }

    public void Add(double sent, in Pose pose, double now)
    {
        var offset = now - sent;
        if (!_started || Math.Abs(offset - _offset) > 0.5) (_offset, _started) = (offset, true);
        else _offset += (offset - _offset) * 0.05;
        if (_updates.Count > 0 && sent <= _updates[^1].Time) return;
        _updates.Add((sent, pose));
        if (_updates.Count > 40) _updates.RemoveAt(0);
    }

    /// <summary>The moment on the sender's clock that is on screen now.</summary>
    public double Showing(double now) => now - _offset - Delay;

    public Pose At(double now)
    {
        var time = Showing(now);
        if (time <= _updates[0].Time) return _updates[0].Pose;
        for (int i = _updates.Count - 1; i >= 0; i--)
        {
            if (_updates[i].Time > time) continue;
            var a = _updates[i];
            if (i + 1 < _updates.Count)
            {
                var b = _updates[i + 1];
                return Pose.Lerp(a.Pose, b.Pose, (float)((time - a.Time) / (b.Time - a.Time)));
            }
            // Nothing newer has arrived: carry on briefly, then wait.
            var guess = a.Pose;
            guess.Position += guess.Velocity with { Y = 0 } * MathF.Min(MaxGuess, (float)(time - a.Time));
            return guess;
        }
        return _updates[0].Pose;
    }
}
