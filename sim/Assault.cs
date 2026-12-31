using System.Numerics;

namespace Resurgency.Sim;

public enum Phase : byte { None, Live, Won, Lost }

/// <summary>Where a co-op round stands. Sent to everyone.</summary>
public readonly record struct RoundState(Phase Phase, int Point, float Progress, bool Contested, float TimeLeft, int Respawns, int BotsLeft);

/// <summary>
/// The rules of a co-op round, apart from any networking: take each point in turn by holding it with no defender inside.
/// The round is lost when time runs out, or when everyone is down with no respawns left.
/// </summary>
public sealed class Assault(AssaultStats stats)
{
    public Phase Phase { get; private set; } = Phase.None;
    public int Point { get; private set; }
    public float Progress { get; private set; }
    public bool Contested { get; private set; }
    public float TimeLeft { get; private set; }
    public int Respawns { get; private set; }
    public int Reinforcements { get; private set; }
    public float RestartIn { get; private set; }
    public PointStats Current => stats.Points[Math.Min(Point, stats.Points.Length - 1)];

    public static int Bots(AssaultStats s, int players) => Math.Clamp((int)(s.Bots + s.BotsPerExtraPlayer * Math.Max(0, players - 1)), 0, 40);

    public void Start(int players)
    {
        (Phase, Point, Progress, Contested, TimeLeft) = (Phase.Live, 0, 0, false, stats.TimeLimitS);
        Respawns = (int)(stats.Respawns + stats.RespawnsPerPlayer * players);
        Refill(players);
    }

    public void Stop() => Phase = Phase.None;

    void Refill(int players) => Reinforcements = (int)(stats.Reinforcements + stats.ReinforcementsPerExtraPlayer * Math.Max(0, players - 1));

    public bool UseRespawn() { if (Respawns <= 0) return false; Respawns--; return true; }
    public bool UseReinforcement() { if (Reinforcements <= 0) return false; Reinforcements--; return true; }

    public static bool Inside(PointStats point, Vector3 at) =>
        new Vector2(at.X - point.At[0], at.Z - point.At[2]).Length() <= point.RadiusM && MathF.Abs(at.Y - point.At[1]) < 2.5f;

    /// <summary>Returns true when a point was just taken.</summary>
    public bool Step(float dt, int players, IEnumerable<Vector3> alive, IEnumerable<Vector3> defenders)
    {
        if (Phase is Phase.Won or Phase.Lost) { RestartIn -= dt; return false; }
        if (Phase != Phase.Live) return false;
        TimeLeft = MathF.Max(0, TimeLeft - dt);
        var point = Current;
        int standing = alive.Count(), inside = alive.Count(p => Inside(point, p));
        Contested = inside > 0 && defenders.Any(p => Inside(point, p));
        if (inside > 0 && !Contested) Progress += dt / point.TakeS * (1 + 0.5f * (inside - 1));
        else if (inside == 0) Progress = MathF.Max(0, Progress - dt / point.TakeS / 2);
        if (Progress >= 1)
        {
            (Progress, Contested) = (0, false);
            Point++;
            Respawns += (int)stats.RespawnsPerPoint;
            Refill(players);
            if (Point >= stats.Points.Length) End(Phase.Won);
            return true;
        }
        if (TimeLeft <= 0 || (standing == 0 && Respawns == 0)) End(Phase.Lost);
        return false;
    }

    void End(Phase how) => (Phase, RestartIn) = (how, stats.RestartS);
}
