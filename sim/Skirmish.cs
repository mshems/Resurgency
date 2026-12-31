using System.Numerics;

namespace Resurgency.Sim;

/// <summary>What the server needs from any kind of round. Side 1 and side 2 are the two teams.</summary>
public abstract class Contest(float timeLimitS, float startS, float restartS)
{
    public Phase Phase { get; protected set; } = Phase.None;
    public float TimeLeft { get; protected set; }
    /// <summary>Seconds until the round starts, or after it, until the next one.</summary>
    public float NextIn { get; protected set; }
    public bool Over => Phase is Phase.Won or Phase.Lost;

    protected void Ready()
    {
        (Phase, TimeLeft, NextIn) = (Phase.Ready, timeLimitS, startS);
        if (NextIn <= 0) Phase = Phase.Live;
    }

    protected void End(Phase how) => (Phase, NextIn) = (how, restartS);

    /// <summary>Everyone has chosen the next match, so there is no need to wait.</summary>
    public void Hurry(float seconds) { if (Over) NextIn = MathF.Min(NextIn, seconds); }

    public void Stop() => Phase = Phase.None;

    public static bool Inside(PointStats point, Vector3 at) =>
        new Vector2(at.X - point.At[0], at.Z - point.At[2]).Length() <= point.RadiusM && MathF.Abs(at.Y - point.At[1]) < 2.5f;
}

/// <summary>One of the points both sides fight over.</summary>
/// <param name="Owner">The side that holds it, or 0.</param>
/// <param name="Taking">The side that is taking it, or 0, and how far along it is.</param>
public readonly record struct PointState(byte Owner, byte Taking, float Progress, bool Contested);

/// <summary>What happened in a tick: a point that changed hands, and the sides whose fallen come back now.</summary>
public readonly record struct SkirmishNews(int Taken, int By, bool Wave1, bool Wave2)
{
    public bool Wave(int side) => side == 1 ? Wave1 : Wave2;
}

/// <summary>
/// The rules of a round between two sides, apart from any networking. Both fight over the same points at once.
/// The fallen come back together in waves, and each side has only so many. A side wins by holding every point,
/// or when the other has nobody standing and no waves left.
/// </summary>
/// <param name="total">How many people to have on the field altogether, or 0 for what the match file says.</param>
public sealed class Skirmish(SkirmishStats stats, int total = 0) : Contest(stats.TimeLimitS, stats.StartS, stats.RestartS)
{
    readonly PointState[] _points = new PointState[stats.Points.Length];
    readonly int[] _waves = new int[3];
    readonly float[] _waveIn = new float[3];

    public IReadOnlyList<PointState> Points => _points;
    public int Waves(int side) => _waves[side];
    /// <summary>Seconds until the fallen of a side come back. 0 when nobody waits.</summary>
    public float WaveIn(int side) => MathF.Max(0, _waveIn[side]);
    public int Held(int side) => _points.Count(p => p.Owner == side);

    /// <summary>Whether a side could take this point now, when points have to be taken in line.</summary>
    public static bool Open(SkirmishStats stats, IReadOnlyList<PointState> points, int i, int side)
    {
        if (!stats.InOrder) return true;
        for (int n = side == 1 ? 0 : points.Count - 1; n != i; n += side == 1 ? 1 : -1) if (points[n].Owner != side) return false;
        return true;
    }
    public bool Open(int i, int side) => Open(stats, _points, i, side);

    /// <summary>How many each side has, bots included, when this many people are on the fuller one.</summary>
    public int SideSize(int most) => Math.Clamp(Math.Max(total > 0 ? (total + 1) / 2 : (int)stats.SideSize, most), 1, Assault.MostBots / 2);

    public void Start()
    {
        for (int i = 0; i < _points.Length; i++) _points[i] = new((byte)stats.Points[i].Owner, 0, 0, false);
        _waves[1] = _waves[2] = (int)stats.Waves;
        _waveIn[1] = _waveIn[2] = 0;
        Ready();
    }

    /// <param name="fallen">How many of each side are waiting to come back.</param>
    public SkirmishNews Step(float dt, IReadOnlyList<(int Side, Vector3 At)> standing, int fallen1, int fallen2)
    {
        if (Over) { NextIn -= dt; return new(-1, 0, false, false); }
        if (Phase == Phase.Ready) { if ((NextIn -= dt) <= 0) Phase = Phase.Live; return new(-1, 0, false, false); }
        if (Phase != Phase.Live) return new(-1, 0, false, false);
        TimeLeft = MathF.Max(0, TimeLeft - dt);
        int taken = -1, by = 0;
        for (int i = 0; i < _points.Length; i++)
            if (Hold(ref _points[i], stats.Points[i], standing, Open(i, 1), Open(i, 2), dt) is > 0 and var side)
            {
                (taken, by) = (i, side);
                _waves[side] += (int)stats.WavesPerPoint;
            }
        bool one = Wave(1, fallen1, dt), two = Wave(2, fallen2, dt);
        if (Held(1) == _points.Length) End(Phase.Won);
        else if (Held(2) == _points.Length) End(Phase.Lost);
        else if (Out(1, fallen1)) End(Phase.Lost);
        else if (Out(2, fallen2)) End(Phase.Won);
        // At the end of the clock the side with more points wins, then the one with more waves. Dead level plays on.
        else if (TimeLeft <= 0 && (Held(1) - Held(2), _waves[1] - _waves[2]) is var (points, waves) && (points != 0 || waves != 0))
            End((points != 0 ? points : waves) > 0 ? Phase.Won : Phase.Lost);
        return new(taken, by, one && !Over, two && !Over);

        bool Out(int side, int fallen) => fallen > 0 && _waves[side] == 0 && _waveIn[side] <= 0 && !(side == 1 ? one : two) && standing.All(s => s.Side != side);
    }

    /// <summary>The first to fall starts the clock, and everyone down when it ends returns together for one wave.</summary>
    bool Wave(int side, int fallen, float dt)
    {
        if (fallen == 0) { _waveIn[side] = 0; return false; }
        if (_waveIn[side] <= 0)
        {
            if (_waves[side] > 0) _waveIn[side] = stats.WaveS;
            return false;
        }
        if ((_waveIn[side] -= dt) > 0) return false;
        _waves[side]--;
        _waveIn[side] = 0;
        return true;
    }

    /// <summary>Returns the side that has just taken the point.</summary>
    static int Hold(ref PointState p, PointStats point, IReadOnlyList<(int Side, Vector3 At)> standing, bool open1, bool open2, float dt)
    {
        int one = 0, two = 0;
        foreach (var (side, at) in standing) if (Inside(point, at)) { if (side == 1) one++; else two++; }
        if (one > 0 && two > 0) { p = p with { Contested = true }; return 0; }
        // Standing in a point that cannot be taken yet does nothing, though it still blocks the other side.
        if (!open1 && p.Owner != 1) one = 0;
        if (!open2 && p.Owner != 2) two = 0;
        byte here = (byte)(one > 0 ? 1 : two > 0 ? 2 : 0);
        var step = dt / point.TakeS * (1 + 0.5f * (Math.Min(4, one + two) - 1));
        // What the other side has begun, or left unfinished, has to be undone first.
        if (here == 0 || p.Taking != 0 && p.Taking != here)
        {
            var left = MathF.Max(0, p.Progress - (here == 0 ? dt / point.TakeS / 2 : step * 2));
            p = p with { Contested = false, Progress = left, Taking = left > 0 ? p.Taking : (byte)0 };
            return 0;
        }
        if (here == p.Owner) { p = p with { Contested = false }; return 0; }
        var now = p.Progress + step;
        p = now >= 1 ? new(here, 0, 0, false) : new(p.Owner, here, now, false);
        return now >= 1 ? here : 0;
    }
}

/// <summary>
/// Decides which point each group of bots goes for. Points that are not held come first, then held ones the enemy is in,
/// and a group keeps its point unless another is clearly more pressing.
/// </summary>
public sealed class Commander(int side)
{
    readonly Dictionary<int, int> _orders = [];

    /// <param name="groups">Each group's number and where its middle is.</param>
    public IReadOnlyDictionary<int, int> Decide(IReadOnlyList<PointStats> points, IReadOnlyList<PointState> state, IReadOnlyList<(int Group, Vector3 At)> groups, Func<int, int, bool> open)
    {
        foreach (var gone in _orders.Keys.Where(k => groups.All(g => g.Group != k)).ToList()) _orders.Remove(gone);
        foreach (var (group, at) in groups)
        {
            var had = _orders.GetValueOrDefault(group, -1);
            _orders[group] = Enumerable.Range(0, points.Count).MaxBy(i =>
            {
                var (p, s) = (points[i], state[i]);
                bool ours = s.Owner == side, pressed = s.Contested || s.Taking != 0 && s.Taking != side;
                var worth = ours ? pressed ? 1.35f : 0.35f : s.Taking == side || s.Contested ? 1.25f : 1;
                // No use at a point that neither side can take yet.
                if (!open(i, ours ? 3 - side : side)) worth = ours ? 0.1f : -1;
                worth -= 0.45f * _orders.Count(o => o.Key != group && o.Value == i);
                worth -= Vector3.Distance(at, new(p.At[0], p.At[1], p.At[2])) * 0.008f;
                return worth + (i == had ? 0.25f : 0);
            });
        }
        return _orders;
    }
}
