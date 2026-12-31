using System.Numerics;

namespace Resurgency.Sim;

public enum Phase : byte { None, Live, Won, Lost, Ready }

/// <summary>Where a co-op round stands. Sent to everyone.</summary>
/// <param name="NextIn">Seconds until it starts, or until the next one after it has ended.</param>
public readonly record struct RoundState(Phase Phase, int Point, float Progress, bool Contested, float TimeLeft, int Respawns, int BotsLeft, float NextIn);

/// <summary>
/// The rules of a co-op round, apart from any networking: take each point in turn by holding it with no defender inside.
/// The round is lost when time runs out, or when everyone is down with no respawns left.
/// </summary>
/// <param name="bots">How many bots to keep alive at once, whatever the match file says. 0 leaves it to the file. Reinforcements grow to match.</param>
public sealed class Assault(AssaultStats stats, int bots = 0)
{
    public Phase Phase { get; private set; } = Phase.None;
    public int Point { get; private set; }
    public float Progress { get; private set; }
    public bool Contested { get; private set; }
    public float TimeLeft { get; private set; }
    public int Respawns { get; private set; }
    public int Reinforcements { get; private set; }
    /// <summary>Seconds until the round starts, or after it, until the next one.</summary>
    public float NextIn { get; private set; }
    public bool Over => Phase is Phase.Won or Phase.Lost;
    public PointStats Current => stats.Points[Math.Min(Point, stats.Points.Length - 1)];

    public const int MostBots = 64;
    public int Bots(int players) => Math.Clamp(bots > 0 ? bots : (int)(stats.Bots + stats.BotsPerExtraPlayer * Math.Max(0, players - 1)), 0, MostBots);

    public void Start(int players)
    {
        (Phase, Point, Progress, Contested, TimeLeft, NextIn) = (Phase.Ready, 0, 0, false, stats.TimeLimitS, stats.StartS);
        Supply(players);
        if (NextIn <= 0) Phase = Phase.Live;
    }

    void Supply(int players)
    {
        Respawns = (int)(stats.Respawns + stats.RespawnsPerPlayer * players);
        // More bots than the file is tuned for bring more respawns, so that each one still buys as many kills.
        Respawns = (int)MathF.Round(Respawns * Crowd(players));
        Refill(players);
    }

    /// <summary>How many times more bots there are than the match file would send against this many players.</summary>
    float Crowd(int players)
    {
        var usual = stats.Bots + stats.BotsPerExtraPlayer * Math.Max(0, players - 1);
        return bots > 0 && usual > 0 ? MathF.Max(1, bots / usual) : 1;
    }

    /// <summary>Everyone has chosen the next match, so there is no need to wait.</summary>
    public void Hurry(float seconds) { if (Over) NextIn = MathF.Min(NextIn, seconds); }

    public void Stop() => Phase = Phase.None;

    void Refill(int players) => Reinforcements = bots > 0 && stats.Bots > 0
        ? (int)(bots * stats.Reinforcements / stats.Bots) : (int)(stats.Reinforcements + stats.ReinforcementsPerExtraPlayer * Math.Max(0, players - 1));

    public bool UseRespawn() { if (Respawns <= 0) return false; Respawns--; return true; }
    public bool UseReinforcement() { if (Reinforcements <= 0) return false; Reinforcements--; return true; }

    public static bool Inside(PointStats point, Vector3 at) =>
        new Vector2(at.X - point.At[0], at.Z - point.At[2]).Length() <= point.RadiusM && MathF.Abs(at.Y - point.At[1]) < 2.5f;

    /// <summary>Returns true when a point was just taken.</summary>
    public bool Step(float dt, int players, IEnumerable<Vector3> alive, IEnumerable<Vector3> defenders)
    {
        if (Over) { NextIn -= dt; return false; }
        if (Phase == Phase.Ready)
        {
            // Counted again here, so friends who arrive during the countdown bring their share.
            if ((NextIn -= dt) <= 0) { Phase = Phase.Live; Supply(players); }
            return false;
        }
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
            Respawns += (int)MathF.Round(stats.RespawnsPerPoint * Crowd(players));
            Refill(players);
            if (Point >= stats.Points.Length) End(Phase.Won);
            return true;
        }
        if (TimeLeft <= 0 || (standing == 0 && Respawns == 0)) End(Phase.Lost);
        return false;
    }

    void End(Phase how) => (Phase, NextIn) = (how, stats.RestartS);
}
