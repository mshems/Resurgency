using System.Numerics;

namespace Resurgency.Sim;

public enum Phase : byte { None, Live, Won, Lost, Ready }

/// <summary>Where a co-op round stands. Sent to everyone.</summary>
/// <param name="NextIn">Seconds until it starts, or until the next one after it has ended.</param>
public readonly record struct RoundState(Phase Phase, int Point, float Progress, bool Contested, float TimeLeft, int Respawns, int BotsLeft, float NextIn, SkirmishState? Skirmish = null)
{
    public bool Over => Phase is Phase.Won or Phase.Lost;
    /// <summary>Won and Lost are told from side 1.</summary>
    public bool WonBy(int side) => Phase == (side == 2 ? Phase.Lost : Phase.Won);
}

/// <summary>The rest of what there is to know in a round between two sides.</summary>
public sealed record SkirmishState(PointState[] Points, int Waves1, int Waves2, float WaveIn1, float WaveIn2)
{
    public int Waves(int side) => side == 2 ? Waves2 : Waves1;
    public float WaveIn(int side) => side == 2 ? WaveIn2 : WaveIn1;
}

/// <summary>
/// The rules of a co-op round, apart from any networking: take each point in turn by holding it with no defender inside.
/// The round is lost when time runs out, or when everyone is down with no respawns left.
/// </summary>
/// <param name="bots">How many bots to keep alive at once, whatever the match file says. 0 leaves it to the file. Reinforcements grow to match.</param>
public sealed class Assault(AssaultStats stats, int bots = 0) : Contest(stats.TimeLimitS, stats.StartS, stats.RestartS)
{
    public int Point { get; private set; }
    public float Progress { get; private set; }
    public bool Contested { get; private set; }
    public int Respawns { get; private set; }
    public int Reinforcements { get; private set; }
    public PointStats Current => stats.Points[Math.Min(Point, stats.Points.Length - 1)];

    public const int MostBots = 64;
    public int Bots(int players) => Math.Clamp(bots > 0 ? bots : (int)(stats.Bots + stats.BotsPerExtraPlayer * Math.Max(0, players - 1)), 0, MostBots);

    public void Start(int players)
    {
        (Point, Progress, Contested) = (0, 0, false);
        Supply(players);
        Ready();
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

    void Refill(int players) => Reinforcements = bots > 0 && stats.Bots > 0
        ? (int)(bots * stats.Reinforcements / stats.Bots) : (int)(stats.Reinforcements + stats.ReinforcementsPerExtraPlayer * Math.Max(0, players - 1));

    public bool UseRespawn() { if (Respawns <= 0) return false; Respawns--; return true; }
    public bool UseReinforcement() { if (Reinforcements <= 0) return false; Reinforcements--; return true; }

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
}
