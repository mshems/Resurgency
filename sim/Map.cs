using System.Numerics;

namespace Resurgency.Sim;

public sealed class MapBox
{
    /// <summary>Two opposite corners.</summary>
    public required float[] From { get; init; }
    public required float[] To { get; init; }
    public required string Material { get; init; }
    public string Color { get; init; } = "";
    /// <summary>What it is, such as "stairs" or "car", for maps that say so. Only the picture depends on it.</summary>
    public string Look { get; init; } = "";

    public Vector3 Min => Vector3.Min(new(From), new(To));
    public Vector3 Max => Vector3.Max(new(From), new(To));
}

/// <summary>Something that is only there to be looked at, such as a wire or a palm.</summary>
public sealed class MapProp
{
    public required string Kind { get; init; }
    public required float[] At { get; init; }
    /// <summary>For things that reach from one place to another.</summary>
    public float[] To { get; init; } = [];
    /// <summary>Degrees around the upright axis. At 0 its front faces south, toward positive z.</summary>
    public float Turn { get; init; }
    public float Size { get; init; } = 1;
    public string Color { get; init; } = "";
}

public sealed class MapStats
{
    public required string Name { get; init; }
    public required MapBox[] Boxes { get; init; }
    public MapProp[] Props { get; init; } = [];
    /// <summary>How high people can walk. Above the usual 1.6 m the map has upper floors, and bots use them where stairs lead up.</summary>
    public float WalkTo { get; init; } = 1.6f;

    public MapStats With(IEnumerable<MapBox> more) => new() { Name = Name, Boxes = [.. Boxes, .. more], Props = Props, WalkTo = WalkTo };

    public BoxWorld World()
    {
        var world = new BoxWorld();
        foreach (var b in Boxes) world.Add(b.Min, b.Max, b.Material);
        return world;
    }
}

/// <summary>Where a person can walk on a map, as a grid, and the shortest way between two places. A square can have several floors above each other.</summary>
public sealed class NavGrid
{
    public const float Cell = 0.5f;
    /// <summary>Places further above each other than this are on different floors.</summary>
    const float Storey = 1.8f;
    static readonly (int X, int Z, float Cost)[] Ways =
        [(1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1), (1, 1, 1.414f), (1, -1, 1.414f), (-1, 1, 1.414f), (-1, -1, 1.414f)];

    readonly int _wide, _deep;
    readonly Vector2 _corner;
    readonly float _highest;
    readonly bool _tall;
    // Places to stand are numbered square by square, lowest floor first. Those of square s are _first[s] up to _first[s + 1].
    readonly int[] _first;
    readonly int[] _square;
    readonly float[] _height;
    readonly bool[] _near;          // next to something solid, so a poor place to walk in the open but a good one to hide
    readonly float _step;
    readonly int[] _region;         // places with the same number can reach each other
    readonly int _main;             // the largest of them
    // Low walls to go over: from a place, where it comes down and how much further than a step that counts as.
    readonly Dictionary<int, (int To, float Cost)[]> _over = [];
    readonly HashSet<int> _landings = [];
    /// <summary>How many metres of walking going over a wall is worth: nobody climbs one to save a few steps.</summary>
    const float OverCost = 7;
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
        _highest = map.WalkTo;
        _tall = _highest > 1.7f;
        _first = new int[_wide * _deep + 1];
        List<float> heights = [];
        List<int> squares = [];
        List<float> floors = [];
        // Right at the edge of a stair the next one is already in the way, which is no reason not to stand there.
        var clear = _tall ? 0.002f : 0.05f;
        for (int i = 0; i < _wide * _deep; i++)
        {
            _first[i] = heights.Count;
            var at = Flat(i);
            // A hair to one side, so as not to fall through the seam where two steps meet.
            if (_tall) at += new Vector2(0.0037f, 0.0023f);
            floors.Clear();
            // Down through the floors. A ray that starts inside a box leaves it without noticing, so each one finds the next top below.
            for (var from = _highest; from > -3;)
            {
                var floor = world.Ray(new(at.X, from, at.Y), new(at.X, -3, at.Y));
                if (!floor.Hit) break;
                // A little wider than a body, so nobody scrapes along walls.
                if (world.Fits(floor.Point + new Vector3(0, m.StepHeight, 0), m.HullHalfWidth + 0.06f, m.StandHeight - m.StepHeight) && world.Fits(floor.Point + new Vector3(0, 0.02f, 0), clear, 1))
                    floors.Add(floor.Point.Y);
                if (!_tall) break;
                from = floor.Point.Y - 0.05f;
            }
            for (int k = floors.Count - 1; k >= 0; k--) { heights.Add(floors[k]); squares.Add(i); }
        }
        _first[^1] = heights.Count;
        (_height, _square) = ([.. heights], [.. squares]);
        int count = _height.Length;
        _near = new bool[count];
        for (int i = 0; i < count; i++) _near[i] = Ways.Any(w => !SameFloor(i, w.X, w.Z));
        (_region, _cost, _back, _reached, _done) = (new int[count], new float[count], new int[count], new int[count], new int[count]);
        var spread = new Stack<int>();
        int most = 0;
        for (int i = 0, regions = 0; i < count; i++)
        {
            if (_region[i] != 0) continue;
            _region[i] = ++regions;
            spread.Push(i);
            int size = 0;
            while (spread.TryPop(out var at))
            {
                size++;
                foreach (var (dx, dz, _) in Ways)
                    if (Joined(at, dx, dz, out var next) && _region[next] == 0) { _region[next] = regions; spread.Push(next); }
            }
            if (size > most) (most, _main) = (size, regions);
        }
        // A wall someone can go over is a way through, where it joins places that could be walked between anyway: it only ever saves the walk round.
        var found = new List<(int, float)>();
        for (int i = 0; i < count; i++)
        {
            found.Clear();
            for (int k = 0; k < 4; k++)
            {
                var (dx, dz, _) = Ways[k];
                if (Next(i, dx, dz) >= 0 || !Movement.VaultFrom(Place(i) + new Vector3(0, 0.02f, 0), MathF.Atan2(-dx, -dz), m, world, out var to, out _)) continue;
                int down = Closest(to);
                if (down < 0 || _region[down] != _region[i] || MathF.Abs(_height[down] - to.Y) > 0.3f || Vector2.Distance(FlatOf(down), new(to.X, to.Z)) > 0.6f) continue;
                found.Add((down, Vector2.Distance(FlatOf(i), FlatOf(down)) / Cell + OverCost / Cell));
                _landings.Add(down);
            }
            if (found.Count > 0) _over[i] = [.. found];
        }
    }

    /// <summary>How many walls there are to go over, counted from each side.</summary>
    public int Walls => _over.Sum(o => o.Value.Length);

    /// <summary>Whether this place on a path is where someone comes down after going over a wall.</summary>
    public bool Landing(Vector3 at) => _landings.Count > 0 && Closest(at) is >= 0 and var place && _landings.Contains(place) && Vector3.DistanceSquared(Place(place), at) < 0.01f;

    public int Count => _height.Length;
    Vector2 Flat(int square) => _corner + new Vector2(square % _wide + 0.5f, square / _wide + 0.5f) * Cell;
    Vector2 FlatOf(int place) => Flat(_square[place]);
    Vector3 Place(int i) { var f = FlatOf(i); return new(f.X, _height[i], f.Y); }

    int Beside(int i, int dx, int dz)
    {
        int x = _square[i] % _wide + dx, z = _square[i] / _wide + dz;
        return x < 0 || z < 0 || x >= _wide || z >= _deep ? -1 : z * _wide + x;
    }

    bool SameFloor(int i, int dx, int dz)
    {
        var s = Beside(i, dx, dz);
        if (s < 0) return false;
        for (int n = _first[s]; n < _first[s + 1]; n++) if (MathF.Abs(_height[n] - _height[i]) < Storey) return true;
        return false;
    }

    /// <summary>The place one step away that a person can walk to without climbing, or -1.</summary>
    int Next(int i, int dx, int dz)
    {
        var s = Beside(i, dx, dz);
        if (s < 0) return -1;
        for (int n = _first[s]; n < _first[s + 1]; n++) if (MathF.Abs(_height[n] - _height[i]) <= _step) return n;
        return -1;
    }

    /// <summary>The place to stand closest to a point, or -1 when there is none within about 2 m.</summary>
    int Closest(Vector3 at)
    {
        int cx = (int)MathF.Floor((at.X - _corner.X) / Cell), cz = (int)MathF.Floor((at.Z - _corner.Y) / Cell), best = -1;
        var nearest = float.MaxValue;
        for (int z = Math.Max(0, cz - 4); z <= Math.Min(_deep - 1, cz + 4); z++)
            for (int x = Math.Max(0, cx - 4); x <= Math.Min(_wide - 1, cx + 4); x++)
                for (int n = _first[z * _wide + x]; n < _first[z * _wide + x + 1]; n++)
                {
                    var way = Place(n) - at;
                    // On a map with floors, being on the wrong one is worse than being a few steps away.
                    if (_tall) way.Y *= 3;
                    if (way.LengthSquared() < nearest) (nearest, best) = (way.LengthSquared(), n);
                }
        return best;
    }

    bool Joined(int a, int dx, int dz, out int b)
    {
        b = Next(a, dx, dz);
        if (b < 0) return false;
        // No cutting corners.
        return dx == 0 || dz == 0 || Next(a, dx, 0) >= 0 && Next(a, 0, dz) >= 0;
    }

    /// <summary>Corner points from one place to another, or null when there is no way.</summary>
    /// <param name="watched">Places to stay out of where possible; they count as much further to walk.</param>
    /// <param name="over">Whether the way may go over low walls.</param>
    public List<Vector3>? Path(Vector3 from, Vector3 to, Func<Vector3, bool>? watched = null, bool over = true)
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
        var end = FlatOf(goal);
        // Across a whole district a way that is nearly the shortest is found many times sooner.
        var hurry = Vector2.Distance(FlatOf(start), end) > 45 ? 1.3f : 1;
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
                open.Enqueue(next, total + Vector2.Distance(FlatOf(next), end) / Cell * hurry);
            }
            if (!over || !_over.TryGetValue(at, out var walls)) continue;
            foreach (var (next, far) in walls)
            {
                if (_done[next] == _search || _reached[next] == _search && cost[next] <= cost[at] + far) continue;
                (cost[next], back[next], _reached[next]) = (cost[at] + far, at, _search);
                open.Enqueue(next, cost[at] + far + Vector2.Distance(FlatOf(next), end) / Cell * hurry);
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
            // Up to a wall and no further: the place before it and the place beyond it both stay on the path.
            for (int k = i; k < j; k++) if (!Adjacent(cells[k], cells[k + 1])) { j = k > i ? k : k + 1; break; }
            while (j > i + 1 && !(Straight(cells[i], cells[j]) && (watched is null || j - i <= 6 || !watched(Place(cells[(i + j) / 2]))))) j--;
            path.Add(Place(cells[j]));
            i = j;
        }
        if (path.Count == 0) path.Add(Place(goal));
        return path;
    }

    bool Adjacent(int a, int b) => Math.Abs(_square[a] % _wide - _square[b] % _wide) <= 1 && Math.Abs(_square[a] / _wide - _square[b] / _wide) <= 1;

    public static float Length(Vector3 from, List<Vector3> path)
    {
        float far = 0;
        foreach (var p in path) (far, from) = (far + Vector3.Distance(from, p), p);
        return far;
    }

    bool Straight(int a, int b)
    {
        Vector2 from = FlatOf(a), to = FlatOf(b);
        var steps = (int)MathF.Ceiling(Vector2.Distance(from, to) / (Cell * 0.4f));
        var last = a;
        for (int i = 1; i <= steps; i++)
        {
            var at = (Vector2.Lerp(from, to, i / (float)steps) - _corner) / Cell;
            int dx = (int)at.X - _square[last] % _wide, dz = (int)at.Y - _square[last] / _wide;
            if (dx == 0 && dz == 0) continue;
            if (!Joined(last, dx, dz, out var next)) return false;
            last = next;
        }
        return last == b;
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
            var s = (int)p.Y * _wide + (int)p.X;
            int floors = _first[s + 1] - _first[s];
            if (floors == 0) continue;
            var n = _first[s] + (floors > 1 ? random.Next(floors) : 0);
            // A floor up or down is still around here, and places nobody can walk to are not.
            if (_tall && (MathF.Abs(_height[n] - at.Y) > 4.5f || _region[n] != _main)) continue;
            if (_height[n] < _highest - 0.05f && (!besideCover || _near[n])) found.Add(Place(n));
        }
        found.Sort((a, b) => Vector3.DistanceSquared(a, at).CompareTo(Vector3.DistanceSquared(b, at)));
        return found;
    }
}
