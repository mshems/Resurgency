using System.Numerics;

namespace Resurgency.Sim;

/// <summary>How loud one sound is and how far it carries. Anything left out keeps the value here.</summary>
public sealed class SoundLevel
{
    /// <summary>Loudness when heard from within reach, in decibels. 0 is as loud as the file.</summary>
    public float Db { get; init; } = -14;
    /// <summary>Full loudness up to this many metres, then it falls with distance.</summary>
    public float ReachM { get; init; } = 3;
    /// <summary>How much the pitch varies from one time to the next. 0.05 is five percent either way.</summary>
    public float Vary { get; init; } = 0.05f;
    /// <summary>Added when choosing which sounds to keep because too many play at once.</summary>
    public float Priority { get; init; }
}

/// <summary>What one caliber sounds like.</summary>
public sealed class GunSound
{
    /// <summary>Which files to use: light_rifle means light_rifle_near_1.wav and so on.</summary>
    public string Sample { get; init; } = "light_rifle";
    public float Db { get; init; }
    /// <summary>1 is the file as it is, lower is deeper.</summary>
    public float Pitch { get; init; } = 1;
}

public sealed class ShotStats
{
    /// <summary>Uses recordings of real guns for loud shots, otherwise the made-up ones.</summary>
    public bool Recorded { get; init; } = true;
    /// <summary>Your own weapon, and everyone else's heard from within reach.</summary>
    [Limits(-60, 12)] public float OwnDb { get; init; } = -5;
    [Limits(-60, 12)] public float OthersDb { get; init; } = -2;
    [Limits(1, 100)] public float ReachM { get; init; } = 9;
    /// <summary>Up to near_m only the sharp close sound is heard, from far_m only the rolling distant one, and a blend between.</summary>
    [Limits(0, 500)] public float NearM { get; init; } = 25;
    [Limits(1, 1000)] public float FarM { get; init; } = 110;
    /// <summary>The echo after a shot, compared with the shot itself.</summary>
    [Limits(-60, 12)] public float TailDb { get; init; } = -9;
    /// <summary>Weapons with less loudness than this use the suppressed sound, this much quieter on top of what loudness takes away.</summary>
    [Limits(0, 2)] public float QuietBelow { get; init; } = 0.6f;
    [Limits(-60, 12)] public float QuietDb { get; init; } = -3;
    /// <summary>Cases of others are heard hitting the ground from this close.</summary>
    [Limits(0, 50)] public float CasingsM { get; init; } = 8;
}

public sealed class CrackStats
{
    /// <summary>Rounds that pass within this many metres of the head are heard. Faster than sound they crack, slower they whiz.</summary>
    [Limits(0, 100)] public float HearM { get; init; } = 15;
    /// <summary>A shooter closer than this is heard only as a shot.</summary>
    [Limits(0, 100)] public float FromM { get; init; } = 6;
    /// <summary>How often a round that grazes something hard whirrs away, and how flat the angle must be.</summary>
    [Limits(0, 1)] public float RicochetChance { get; init; } = 0.6f;
    [Limits(0, 90)] public float RicochetBelowDeg { get; init; } = 28;
}

public sealed class RoomStats
{
    /// <summary>Reverb in the open, between walls and under a roof. 0 is none, 1 is all.</summary>
    [Limits(0, 1)] public float OpenWet { get; init; } = 0.02f;
    [Limits(0, 1)] public float StreetWet { get; init; } = 0.07f;
    [Limits(0, 1)] public float RoomWet { get; init; } = 0.2f;
    /// <summary>What walls take away: from sounds just around a corner or over a wall, and from those fully behind one.</summary>
    [Limits(-60, 0)] public float CornerDb { get; init; } = -3;
    [Limits(100, 20000)] public float CornerHz { get; init; } = 2800;
    [Limits(-60, 0)] public float BehindDb { get; init; } = -7;
    [Limits(100, 20000)] public float BehindHz { get; init; } = 850;
}

public sealed class EarStats
{
    /// <summary>A blast within this many times its reach dulls the ears, more the closer it is.</summary>
    [Limits(0, 10)] public float BlastReach { get; init; } = 1.5f;
    [Limits(0.1, 30)] public float RecoverS { get; init; } = 4;
    /// <summary>The highest pitch still heard when fully deafened.</summary>
    [Limits(100, 20000)] public float DullHz { get; init; } = 600;
    /// <summary>How dull hearing gets from near misses alone, 0 to 1.</summary>
    [Limits(0, 1)] public float Shaken { get; init; } = 0.25f;
}

/// <summary>Everything about how the game sounds: config/sound/mix.json. Players hear what their server's file says.</summary>
public sealed class SoundStats
{
    [Limits(-60, 12)] public float MasterDb { get; init; }
    /// <summary>How many sounds in the world can play at once. The least noticeable make room.</summary>
    [Limits(8, 128)] public float Voices { get; init; } = 48;
    /// <summary>Metres per second, so distant shots are seen before they are heard. 0 makes sound arrive at once.</summary>
    [Limits(0, 5000)] public float SpeedOfSound { get; init; } = 343;
    /// <summary>How much quieter for each doubling of distance. 6 is what happens in open air.</summary>
    [Limits(0, 24)] public float FallDb { get; init; } = 6;
    /// <summary>Sounds that would be quieter than this are left out.</summary>
    [Limits(-120, 0)] public float SilentDb { get; init; } = -58;
    /// <summary>Uses recordings for everything else that has any: suppressed shots, blasts, steps, reloads and impacts.</summary>
    public bool Recorded { get; init; } = true;
    public ShotStats Shots { get; init; } = new();
    public CrackStats Crack { get; init; } = new();
    public RoomStats Room { get; init; } = new();
    public EarStats Ears { get; init; } = new();
    /// <summary>By caliber, such as cal.light_rifle.</summary>
    public Dictionary<string, GunSound> Guns { get; init; } = [];
    /// <summary>Which footstep each material makes: concrete, wood, sand or steel.</summary>
    public Dictionary<string, string> Steps { get; init; } = [];
    public Dictionary<string, SoundLevel> Sounds { get; init; } = [];

    static readonly SoundLevel Plain = new();
    static readonly GunSound PlainGun = new();
    /// <summary>Whether this sound should come from a recording, a file that starts with real_, if there is one.</summary>
    public bool Real(string name) => Guns.Values.Any(g => name == g.Sample + "_own" || name == g.Sample + "_near" || name == g.Sample + "_far") ? Shots.Recorded : Recorded;
    public SoundLevel Level(string name) => Sounds.GetValueOrDefault(name) ?? Plain;
    public GunSound Gun(string caliber) => Guns.GetValueOrDefault(caliber) ?? PlainGun;

    public const string Id = "sound.mix";

    /// <summary>A config folder without a sound file, such as an older server's, gets the plain values.</summary>
    public static SoundStats Of(ConfigStore store) => store.Ids("sound").Contains(Id) ? store.Build<SoundStats>(Id) : new();
}

/// <summary>What a supersonic round sounds like from where the listener stands.</summary>
/// <param name="From">Where on its path the crack comes from.</param>
/// <param name="Miss">How far the path is from the ear.</param>
/// <param name="AfterS">How long after passing its closest point the crack is heard.</param>
public readonly record struct Pass(Vector3 From, float Miss, bool Supersonic, float AfterS);

/// <summary>The rules of hearing, apart from any engine.</summary>
public static class Hearing
{
    public const float OpenAir = 343;

    public static float Loudness(float db, float distance, float reach, float fallDb) =>
        db - fallDb * MathF.Log2(MathF.Max(1, distance / MathF.Max(reach, 0.1f)));

    public static float Delay(float distance, float speed) => speed <= 0 ? 0 : distance / speed;

    /// <summary>How much of the close and of the distant sound to play. Together they stay equally loud.</summary>
    public static (float Near, float Far) Blend(float distance, float near, float far)
    {
        var share = Math.Clamp((distance - near) / MathF.Max(1, far - near), 0, 1);
        return (MathF.Cos(share * MathF.PI / 2), MathF.Sin(share * MathF.PI / 2));
    }

    public static float Db(float amount) => amount <= 1e-6f ? -120 : 20 * MathF.Log10(amount);

    /// <summary>
    /// Tells when a round goes past an ear during one tick of flight, or null when it does not.
    /// The crack of a supersonic round spreads as a cone, so what reaches the ear left the round a little before its closest point.
    /// </summary>
    public static Pass? Passes(Vector3 start, Vector3 end, float speed, Vector3 ear, float hearM)
    {
        var way = end - start;
        var length = way.Length();
        if (length < 1e-4f) return null;
        var along = way / length;
        var at = Vector3.Dot(ear - start, along);
        // Exactly one tick holds the closest point: from the start of the step up to, but not including, its end.
        if (at < 0 || at >= length) return null;
        var closest = start + along * at;
        var miss = Vector3.Distance(ear, closest);
        if (miss > hearM) return null;
        if (speed <= OpenAir) return new(closest, miss, false, 0);
        var sin = OpenAir / speed;
        var cos = MathF.Sqrt(1 - sin * sin);
        return new(closest - along * (miss * sin / cos), miss, true, miss * cos / OpenAir);
    }

    /// <summary>How open the surroundings are, from what is seen around the head. The three always add up to 1.</summary>
    /// <param name="walls">Distances to the sides, infinity for nothing.</param>
    /// <param name="roofs">Distances upward, straight and slanted.</param>
    public static (float Open, float Street, float Room) Around(ReadOnlySpan<float> walls, ReadOnlySpan<float> roofs)
    {
        static float Share(ReadOnlySpan<float> all, float full, float none)
        {
            float sum = 0;
            foreach (var d in all) sum += Math.Clamp((none - d) / (none - full), 0, 1);
            return all.Length == 0 ? 0 : sum / all.Length;
        }
        var roof = Share(roofs, 5, 10);
        // Close walls all around sound like a room even without a roof.
        var tight = Share(walls, 4, 12);
        var room = MathF.Max(roof * roof, 0.7f * tight * tight * tight);
        var street = (1 - room) * Share(walls, 10, 30);
        return (1 - room - street, street, room);
    }
}

/// <summary>Decides which sounds get to play when there are more than can play at once.</summary>
public sealed class Voices(int count)
{
    readonly (double Start, double End, float Weight)[] _all = new (double, double, float)[count];
    public int Count => _all.Length;
    public int Taken { get; private set; }
    public int Refused { get; private set; }

    /// <summary>Finds a place for a sound, or -1 when everything playing matters more. A sound matters less as it runs out.</summary>
    public int Take(double now, double seconds, float weight)
    {
        int worst = 0;
        float least = float.MaxValue;
        for (int i = 0; i < _all.Length; i++)
        {
            var (start, end, w) = _all[i];
            var left = end <= now ? float.MinValue : w - 24 * (float)((now - start) / Math.Max(0.01, end - start));
            if (left < least) (least, worst) = (left, i);
            if (left == float.MinValue) break;
        }
        if (least > weight) { Refused++; return -1; }
        if (least > float.MinValue) Taken++;
        _all[worst] = (now, now + seconds, weight);
        return worst;
    }

    public void Free(int i) => _all[i] = default;
    public int Playing(double now) => _all.Count(v => v.End > now);
}
