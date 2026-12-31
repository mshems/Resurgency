using System.Numerics;

namespace Resurgency.Sim;

public enum Phase : byte { None, Live, Won, Lost, Ready }

/// <summary>Where a co-op round stands. Sent to everyone.</summary>
/// <param name="NextIn">Seconds until it starts, or until the next one after it has ended. While holding, how long the point must still be held.</param>
/// <param name="Holding">The point in play has been taken, and the bots are trying to take it back. Progress is then theirs.</param>
/// <param name="Wave">In a holdout, the wave that is coming or being fought, from 1.</param>
public readonly record struct RoundState(Phase Phase, int Point, float Progress, bool Contested, float TimeLeft, int Respawns, int BotsLeft, float NextIn, SkirmishState? Skirmish = null, bool Holding = false, int Wave = 0)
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
/// The bots may come back for a point once, and players hold it until they are beaten or give up.
/// In a holdout players have the point from the start and keep it against one wave after another; losing it loses the round.
/// The round is lost when time runs out, or when everyone is down with no respawns left.
/// </summary>
/// <param name="bots">How many bots to keep alive at once, whatever the match file says. 0 leaves it to the file. Reinforcements grow to match.</param>
/// <param name="random">Decides whether the bots come back for a point. Without it they never do.</param>
public sealed class Assault(AssaultStats stats, int bots = 0, Random? random = null) : Contest(stats.TimeLimitS, stats.StartS, stats.RestartS)
{
    public int Point { get; private set; }
    public float Progress { get; private set; }
    public bool Contested { get; private set; }
    public int Respawns { get; private set; }
    public int Reinforcements { get; private set; }
    /// <summary>The bots are trying to take the current point back, and for how much longer.</summary>
    public bool Holding { get; private set; }
    public float HoldLeft { get; private set; }
    /// <summary>Those who take part in a counter-attack have set out.</summary>
    public bool Coming => Holding && HoldLeft <= stats.CounterS;
    int _countered = -1;
    bool _blown;
    /// <summary>In a holdout, the wave that is coming or being fought, from 1. Otherwise 0.</summary>
    public int Wave { get; private set; }
    bool Holdout => stats.Waves > 0;
    public PointStats Current => stats.Points[Math.Min(Point, stats.Points.Length - 1)];

    public const int MostBots = 64;
    public int Bots(int players) => Math.Clamp(bots > 0 ? bots : (int)(stats.Bots + stats.BotsPerExtraPlayer * Math.Max(0, players - 1)), 0, MostBots);

    public void Start(int players)
    {
        (Point, Progress, Contested, Holding, _countered, Wave, _blown) = (0, 0, false, false, -1, 0, false);
        Supply(players);
        Ready();
    }

    /// <summary>How many bots to have in the field now.</summary>
    public int Wanted(int players) => !Holding && !Holdout ? Bots(players) : Coming ? Math.Min(MostBots, (int)MathF.Ceiling(Bots(players) * (stats.CounterShare + stats.WaveGrowth * Math.Max(0, Wave - 1)))) : 0;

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

    /// <summary>Returns true when a point was just taken by either side, or a counter-attack was beaten.</summary>
    public bool Step(float dt, int players, IEnumerable<Vector3> alive, IEnumerable<Vector3> defenders)
    {
        if (Over) { NextIn -= dt; return false; }
        if (Phase == Phase.Ready)
        {
            // Counted again here, so friends who arrive during the countdown bring their share.
            if ((NextIn -= dt) <= 0) { Phase = Phase.Live; Supply(players); if (Holdout) NextWave(); }
            return false;
        }
        if (Phase != Phase.Live) return false;
        TimeLeft = MathF.Max(0, TimeLeft - dt);
        if (Holding) return Hold(dt, players, alive.ToList(), defenders.ToList());
        var point = Current;
        int standing = alive.Count(), inside = alive.Count(p => Inside(point, p));
        Contested = inside > 0 && defenders.Any(p => Inside(point, p));
        if (inside > 0 && !Contested) Progress += dt / point.TakeS * (1 + 0.5f * (inside - 1));
        else if (inside == 0) Progress = MathF.Max(0, Progress - dt / point.TakeS / 2);
        if (_blown) Progress = 1;
        if (Progress >= 1)
        {
            (Progress, Contested, _blown) = (0, false, false);
            // Each point pays once, and is fought over again once at most.
            if (_countered < Point) Respawns += (int)MathF.Round(stats.RespawnsPerPoint * Crowd(players));
            if (!point.IsSupplies && Point < stats.Points.Length - 1 && _countered < Point && stats.CounterS > 0 && (random?.NextSingle() ?? 1) < stats.CounterChance)
            {
                (_countered, Holding, HoldLeft, Reinforcements) = (Point, true, stats.CounterDelayS + stats.CounterS, 0);
                return true;
            }
            Advance(players);
            return true;
        }
        if (TimeLeft <= 0 || (standing == 0 && Respawns == 0)) End(Phase.Lost);
        return false;
    }

    /// <summary>A frag from the players' side went off here. Returns true when it destroys the supplies in play.</summary>
    public bool Blast(Vector3 at, IWorld world)
    {
        if (Phase != Phase.Live || Holding || _blown || !Current.IsSupplies) return false;
        var crate = Current.OnSupplies(at);
        if (Vector3.Distance(at, crate) > Current.BlastM) return false;
        // A wall in between saves them.
        var hit = world.Ray(at + new Vector3(0, 0.1f, 0), crate);
        return _blown = !hit.Hit || Vector3.Distance(hit.Point, Current.OnSupplies(hit.Point)) < 0.1f;
    }

    void NextWave() => (Wave, Holding, HoldLeft, Reinforcements, Progress, Contested) = (Wave + 1, true, stats.CounterDelayS + stats.CounterS, 0, 0, false);

    void Advance(int players)
    {
        (Progress, Contested, Holding) = (0, false, false);
        Point++;
        Refill(players);
        if (Point >= stats.Points.Length) End(Phase.Won);
    }

    /// <summary>The bots come for a point they have lost. Beating them all, or keeping them out until time is up, wins it for good.</summary>
    bool Hold(float dt, int players, List<Vector3> alive, List<Vector3> attackers)
    {
        bool begun = Coming;
        HoldLeft = MathF.Max(0, HoldLeft - dt);
        int inside = attackers.Count(p => Inside(Current, p));
        bool kept = alive.Any(p => Inside(Current, p));
        Contested = inside > 0 && kept;
        if (inside > 0 && !kept) Progress += dt / Current.TakeS * (1 + 0.5f * (inside - 1));
        else if (inside == 0) Progress = MathF.Max(0, Progress - dt / Current.TakeS / 2);
        if (Progress >= 1)
        {
            (Progress, Contested, Holding) = (0, false, false);
            if (Holdout) End(Phase.Lost);
            return true;
        }
        if (Holdout && begun && attackers.Count == 0)
        {
            Respawns += (int)stats.RespawnsPerHold;
            if (Wave >= stats.Waves) End(Phase.Won); else NextWave();
            return true;
        }
        if (!Holdout && begun && inside == 0 && (HoldLeft <= 0 || attackers.Count == 0)) { Respawns += (int)stats.RespawnsPerHold; Advance(players); return true; }
        if (TimeLeft <= 0 || (alive.Count == 0 && Respawns == 0)) End(Phase.Lost);
        return false;
    }
}
