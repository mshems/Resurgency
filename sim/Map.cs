using System.Numerics;

namespace Resurgency.Sim;

public sealed class MapBox
{
    /// <summary>Two opposite corners.</summary>
    public required float[] From { get; init; }
    public required float[] To { get; init; }
    public required string Material { get; init; }
    public string Color { get; init; } = "";

    public Vector3 Min => Vector3.Min(new(From), new(To));
    public Vector3 Max => Vector3.Max(new(From), new(To));
}

public sealed class MapStats
{
    public required string Name { get; init; }
    public required MapBox[] Boxes { get; init; }

    public MapStats With(IEnumerable<MapBox> more) => new() { Name = Name, Boxes = [.. Boxes, .. more] };

    public BoxWorld World()
    {
        var world = new BoxWorld();
        foreach (var b in Boxes) world.Add(b.Min, b.Max, b.Material);
        return world;
    }
}

/// <summary>Where a person can walk on a map, as a grid, and the shortest way between two places.</summary>
public sealed class NavGrid
{
    public const float Cell = 0.5f;
    const float Highest = 1.6f;
    static readonly (int X, int Z, float Cost)[] Ways =
        [(1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1), (1, 1, 1.414f), (1, -1, 1.414f), (-1, 1, 1.414f), (-1, -1, 1.414f)];

    readonly int _wide, _deep;
    readonly Vector2 _corner;
    readonly float[] _height;       // floor height, NaN where nobody can stand
    readonly bool[] _near;          // next to something solid, so a poor place to walk in the open but a good one to hide
    readonly float _step;
    readonly int[] _region;         // cells with the same number can reach each other
    // Working space for Path, kept between searches. One grid must not be searched from two threads at once.
    readonly float[] _cost;
    readonly int[] _back, _reached, _done;
    readonly PriorityQueue<int, float> _open = new();
    int _search;

    public NavGrid(BoxWorld world, MapStats map, MovementStats m)
    {
        var min = map.Boxes.Aggregate(new Vector3(float.MaxValue), (a, b) => Vector3.Min(a, b.Min));
        var max = map.Boxes.Aggregate(new Vector3(float.MinValue), (a, b) => Vector3.Max(a, b.Max));
        _corner = new(min.X, min.Z);
        _wide = (int)MathF.Ceiling((max.X - min.X) / Cell);
        _deep = (int)MathF.Ceiling((max.Z - min.Z) / Cell);
        _step = m.StepHeight + 0.02f;
        _height = new float[_wide * _deep];
        _near = new bool[_height.Length];
        for (int i = 0; i < _height.Length; i++)
        {
            var at = Flat(i);
            var floor = world.Ray(new(at.X, Highest, at.Y), new(at.X, -3, at.Y));
            // A little wider than a body, so nobody scrapes along walls.
            _height[i] = floor.Hit && world.Fits(floor.Point + new Vector3(0, m.StepHeight, 0), m.HullHalfWidth + 0.06f, m.StandHeight - m.StepHeight)
                && world.Fits(floor.Point + new Vector3(0, 0.02f, 0), 0.05f, 1) ? floor.Point.Y : float.NaN;
        }
        for (int i = 0; i < _height.Length; i++) _near[i] = Walkable(i) && Ways.Any(w => Next(i, w.X, w.Z) is not (>= 0 and var n) || !Walkable(n));
        (_region, _cost, _back, _reached, _done) = (new int[_height.Length], new float[_height.Length], new int[_height.Length], new int[_height.Length], new int[_height.Length]);
        var spread = new Stack<int>();
        for (int i = 0, regions = 0; i < _height.Length; i++)
        {
            if (!Walkable(i) || _region[i] != 0) continue;
            _region[i] = ++regions;
            spread.Push(i);
            while (spread.TryPop(out var at))
                foreach (var (dx, dz, _) in Ways)
                    if (Joined(at, dx, dz, out var next) && _region[next] == 0) { _region[next] = regions; spread.Push(next); }
        }
    }

    public int Count => _height.Count(h => !float.IsNaN(h));
    bool Walkable(int i) => !float.IsNaN(_height[i]);
    Vector2 Flat(int i) => _corner + new Vector2(i % _wide + 0.5f, i / _wide + 0.5f) * Cell;
    Vector3 Place(int i) { var f = Flat(i); return new(f.X, _height[i], f.Y); }

    int Next(int i, int dx, int dz)
    {
        int x = i % _wide + dx, z = i / _wide + dz;
        return x < 0 || z < 0 || x >= _wide || z >= _deep ? -1 : z * _wide + x;
    }

    /// <summary>The walkable cell closest to a place, or -1 when there is none within about 2 m.</summary>
    int Closest(Vector3 at)
    {
        int cx = (int)MathF.Floor((at.X - _corner.X) / Cell), cz = (int)MathF.Floor((at.Z - _corner.Y) / Cell), best = -1;
        var nearest = float.MaxValue;
        for (int z = cz - 4; z <= cz + 4; z++)
            for (int x = cx - 4; x <= cx + 4; x++)
            {
                if (x < 0 || z < 0 || x >= _wide || z >= _deep || !Walkable(z * _wide + x)) continue;
                var far = Vector3.DistanceSquared(Place(z * _wide + x), at);
                if (far < nearest) (nearest, best) = (far, z * _wide + x);
            }
        return best;
    }

    bool Joined(int a, int dx, int dz, out int b)
    {
        b = Next(a, dx, dz);
        if (b < 0 || !Walkable(b) || MathF.Abs(_height[a] - _height[b]) > _step) return false;
        if (dx == 0 || dz == 0) return true;
        // No cutting corners.
        int p = Next(a, dx, 0), q = Next(a, 0, dz);
        return Walkable(p) && Walkable(q) && MathF.Abs(_height[a] - _height[p]) <= _step && MathF.Abs(_height[a] - _height[q]) <= _step;
    }

    /// <summary>Corner points from one place to another, or null when there is no way.</summary>
    /// <param name="watched">Places to stay out of where possible; they count as much further to walk.</param>
    public List<Vector3>? Path(Vector3 from, Vector3 to, Func<Vector3, bool>? watched = null)
    {
        int start = Closest(from), goal = Closest(to);
        if (start < 0 || goal < 0) return null;
        if (_region[start] != _region[goal]) return null;
        // Marks from earlier searches are told apart by their number, so nothing needs clearing.
        _search++;
        var (cost, back, open) = (_cost, _back, _open);
        open.Clear();
        (cost[start], _reached[start], back[start]) = (0, _search, -1);
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var at, out _))
        {
            if (at == goal) break;
            if (_done[at] == _search) continue;
            _done[at] = _search;
            foreach (var (dx, dz, far) in Ways)
            {
                if (!Joined(at, dx, dz, out var next) || _done[next] == _search) continue;
                var total = cost[at] + far * (_near[next] ? 1.5f : 1);
                if (watched is not null && watched(Place(next))) total += far * 4;
                if (_reached[next] == _search && cost[next] <= total) continue;
                (cost[next], back[next], _reached[next]) = (total, at, _search);
                open.Enqueue(next, total + Vector2.Distance(Flat(next), Flat(goal)) / Cell);
            }
        }
        if (_reached[goal] != _search) return null;
        var cells = new List<int> { goal };
        while (cells[^1] != start) cells.Add(back[cells[^1]]);
        cells.Reverse();
        // Keep only the corners: skip ahead as long as the straight line stays walkable.
        var path = new List<Vector3>();
        for (int i = 0; i < cells.Count - 1;)
        {
            int j = Math.Min(cells.Count - 1, i + 40);
            while (j > i + 1 && !(Straight(cells[i], cells[j]) && (watched is null || j - i <= 6 || !watched(Place(cells[(i + j) / 2]))))) j--;
            path.Add(Place(cells[j]));
            i = j;
        }
        if (path.Count == 0) path.Add(Place(goal));
        return path;
    }

    public static float Length(Vector3 from, List<Vector3> path)
    {
        float far = 0;
        foreach (var p in path) (far, from) = (far + Vector3.Distance(from, p), p);
        return far;
    }

    bool Straight(int a, int b)
    {
        Vector2 from = Flat(a), to = Flat(b);
        var steps = (int)MathF.Ceiling(Vector2.Distance(from, to) / (Cell * 0.4f));
        var last = a;
        for (int i = 1; i <= steps; i++)
        {
            var at = (Vector2.Lerp(from, to, i / (float)steps) - _corner) / Cell;
            var cell = (int)at.Y * _wide + (int)at.X;
            if (cell == last) continue;
            int dx = cell % _wide - last % _wide, dz = cell / _wide - last / _wide;
            if (!Joined(last, dx, dz, out _)) return false;
            last = cell;
        }
        return true;
    }

    /// <summary>A few random places to stand within a distance, nearest first. Can be limited to spots beside something solid.</summary>
    public List<Vector3> Around(Vector3 at, float radius, int count, Random random, bool besideCover)
    {
        var found = new List<Vector3>();
        for (int i = 0; i < count * 6 && found.Count < count; i++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            var far = MathF.Sqrt(random.NextSingle()) * radius;
            var p = (new Vector2(at.X + MathF.Cos(angle) * far, at.Z + MathF.Sin(angle) * far) - _corner) / Cell;
            if (p.X < 0 || p.Y < 0 || p.X >= _wide || p.Y >= _deep) continue;
            var cell = (int)p.Y * _wide + (int)p.X;
            if (Walkable(cell) && _height[cell] < Highest - 0.05f && (!besideCover || _near[cell])) found.Add(Place(cell));
        }
        found.Sort((a, b) => Vector3.DistanceSquared(a, at).CompareTo(Vector3.DistanceSquared(b, at)));
        return found;
    }
}
