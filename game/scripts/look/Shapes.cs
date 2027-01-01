using Godot;

namespace Resurgency.Game;

public enum Surface { Plaster, Concrete, Brick, Planks, Ground, Dirt, Cloth, Metal, Gear, Glass, Glow, Leaf, Weapon, Garment, Face0, Face1, Face2, Face3,
    // For the district, which paints with photographs.
    Render, Khan, Cement, Panel, Tin, Roller, Board, Flaky, Slats, Heap, Junk, Reed, Trunk, Ware, Front, Sign, Pane, Sail, Frond, Terrain, Earth,
    // Glass that mirrors the sky under a film of dust.
    Screen }

/// <summary>
/// Collects triangles for many simple shapes and turns them into a few meshes, one for each surface and patch of the map.
/// That keeps the number of things the graphics card is asked to draw small however much detail there is.
/// </summary>
public sealed class Shapes
{
    sealed class Lump { public readonly List<Vector3> At = [], Out = []; public readonly List<Color> Paint = []; public readonly List<Vector2> Lay = []; public readonly List<int> Order = [], Bones = []; public readonly List<float> Weights = [], Rest = [], RestOut = [], Along = []; }
    readonly Dictionary<(Surface, int, int), Lump> _lumps = [];
    readonly float _patch;
    Lump _to = new();
    Color _paint;
    Vector2 _lay;

    /// <summary>Moves everything added after it is set.</summary>
    public Transform3D Place = Transform3D.Identity;
    /// <summary>For a model that is set down many times: what is added next takes the color each copy is given.</summary>
    public bool Dyed;
    /// <summary>For people: says which two bones a point follows, and the share of the second.</summary>
    public Func<Vector3, (int First, int Second, float Share)>? Follow;

    /// <param name="patch">Size in metres of the squares the map is cut into, or 0 to keep one mesh.</param>
    public Shapes(float patch = 0) => _patch = patch;

    void Use(Surface surface, Vector3 middle, Color tint, float wear, bool turned, float shift)
    {
        middle = Place * middle;
        var key = (surface, _patch > 0 ? Mathf.FloorToInt(middle.X / _patch) : 0, _patch > 0 ? Mathf.FloorToInt(middle.Z / _patch) : 0);
        if (!_lumps.TryGetValue(key, out _to!)) _lumps[key] = _to = new();
        // On weapons alpha says how much of a part is metal, and comes with its color.
        _paint = tint.SrgbToLinear() with { A = surface == Surface.Weapon ? tint.A : wear };
        _lay = new((turned ? 1 : 0) + (Dyed ? 2 : 0), shift);
    }

    int Dot(Vector3 at, Vector3 facing)
    {
        _to.At.Add(Place * at);
        _to.Out.Add((Place.Basis * facing).Normalized());
        _to.Paint.Add(_paint);
        _to.Lay.Add(_lay);
        if (Follow is not null)
        {
            Vector3 p = _to.At[^1], n = _to.Out[^1], t = n.Cross(Mathf.Abs(n.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            var (a, b, share) = Follow(p);
            _to.Bones.AddRange([a, b, 0, 0]);
            _to.Weights.AddRange([1 - share, share, 0, 0]);
            // The shader lays textures on by where a point is at rest, so they do not slide as the body moves.
            _to.Rest.AddRange([p.X, p.Y, p.Z]);
            _to.RestOut.AddRange([n.X, n.Y, n.Z]);
            _to.Along.AddRange([t.X, t.Y, t.Z, 1]);
        }
        return _to.At.Count - 1;
    }

    /// <summary>Adds a ready-made mesh, already placed at rest. Keep says which points count, and out swells it by that many metres.</summary>
    /// <param name="fit">Moves its points, for reuse at another size.</param>
    public void Ready(Surface surface, Model m, Color tint, Func<Vector3, bool>? keep = null, float swell = 0, Func<Vector3, Vector3>? fit = null, bool skinned = true, int bone = -1)
    {
        // Alpha tells the cloth it is a loose sleeve, which has no height above the ground to be dirty by.
        Use(surface, Vector3.Zero, tint, skinned ? 0 : 1, false, 0);
        // A mesh that follows one bone is given in that bone's space, and Place says where that is.
        int first = _to.At.Count;
        for (int i = 0; i < m.At.Length; i++)
        {
            Vector3 p = m.At[i] + m.Out[i] * swell, n = m.Out[i];
            if (fit is not null) p = fit(p);
            if (bone >= 0) (p, n) = (Place * p, Place.Basis * n);
            _to.At.Add(p);
            _to.Out.Add(n);
            _to.Paint.Add(_paint);
            _to.Lay.Add(surface >= Surface.Garment ? m.Lay[i] : default);
            _to.Rest.AddRange([p.X, p.Y, p.Z]);
            _to.RestOut.AddRange([n.X, n.Y, n.Z]);
            if (!skinned) continue;
            var t = n.Cross(Mathf.Abs(n.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            if (bone >= 0) { _to.Bones.AddRange([bone, 0, 0, 0]); _to.Weights.AddRange([1, 0, 0, 0]); }
            else for (int k = 0; k < 4; k++) { _to.Bones.Add(m.Bones[i * 4 + k]); _to.Weights.Add(m.Shares[i * 4 + k] / 255f); }
            _to.Along.AddRange([t.X, t.Y, t.Z, 1]);
        }
        for (int i = 0; i < m.Order.Length; i += 3)
            if (keep is null || keep(m.At[m.Order[i]]) && keep(m.At[m.Order[i + 1]]) && keep(m.At[m.Order[i + 2]]))
                _to.Order.AddRange([first + m.Order[i], first + m.Order[i + 1], first + m.Order[i + 2]]);
    }

    /// <summary>Adds a triangle the right way round for the normals of its corners.</summary>
    void Tri(int a, int b, int c)
    {
        var turn = (_to.At[b] - _to.At[a]).Cross(_to.At[c] - _to.At[a]);
        if (turn.LengthSquared() < 1e-14f) return;
        if (turn.Dot(_to.Out[a] + _to.Out[b] + _to.Out[c]) > 0) (b, c) = (c, b);
        _to.Order.AddRange([a, b, c]);
    }

    void Quad(int a, int b, int c, int d) { Tri(a, b, c); Tri(a, c, d); }

    /// <summary>A box with softened edges, which catch the light.</summary>
    public void Box(Surface s, Vector3 centre, Vector3 size, Color tint, float bevel = 0.01f, float wear = 0, bool turned = false, float shift = 0, Basis? turn = null, float topX = 1, float topZ = 1)
    {
        Use(s, centre, tint, wear, turned, shift);
        var half = size / 2;
        bevel = Mathf.Min(bevel, Mathf.Min(half.X, Mathf.Min(half.Y, half.Z)) * 0.6f);
        var spin = turn ?? Basis.Identity;
        var ids = new int[8, 3];
        for (int i = 0; i < 8; i++)
        {
            var sign = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
            for (int axis = 0; axis < 3; axis++)
            {
                var at = sign * (half - Vector3.One * bevel);
                at[axis] = sign[axis] * half[axis];
                if (sign.Y > 0) { at.X *= topX; at.Z *= topZ; }
                var way = Vector3.Zero;
                way[axis] = sign[axis];
                ids[i, axis] = Dot(centre + spin * at, spin * way);
            }
        }
        for (int axis = 0; axis < 3; axis++)
        {
            int u = 1 << ((axis + 1) % 3), v = 1 << ((axis + 2) % 3), w = 1 << axis;
            foreach (int side in new[] { 0, w }) Quad(ids[side, axis], ids[side | u, axis], ids[side | u | v, axis], ids[side | v, axis]);
            // The four edges that run along this axis join the two other faces.
            int p = (axis + 1) % 3, q = (axis + 2) % 3;
            foreach (int e in new[] { 0, u, v, u | v }) Quad(ids[e, p], ids[e | w, p], ids[e | w, q], ids[e, q]);
        }
        for (int i = 0; i < 8; i++) Tri(ids[i, 0], ids[i, 1], ids[i, 2]);
    }

    /// <summary>A flat piece from a corner, with how worn each corner is: at a, a + u, a + u + v and a + v.</summary>
    public void Face(Surface s, Vector3 a, Vector3 u, Vector3 v, Vector3 facing, Color tint, Vector4 wear)
    {
        Use(s, a + (u + v) / 2, tint, 0, false, 0);
        int P(Vector3 at, float w) { _paint.A = w; return Dot(at, facing); }
        Quad(P(a, wear.X), P(a + u, wear.Y), P(a + u + v, wear.Z), P(a + v, wear.W));
    }

    /// <summary>A flat piece that shows part of a picture. The picture's upper edge is at a + v.</summary>
    public void Card(Surface s, Vector3 a, Vector3 u, Vector3 v, Vector3 facing, Rect2 part, Color tint, float wear = 0)
    {
        Use(s, a + (u + v) / 2, tint, wear, false, 0);
        int P(float x, float y) { _lay = new(part.Position.X + part.Size.X * x, part.Position.Y + part.Size.Y * (1 - y)); return Dot(a + u * x + v * y, facing); }
        Quad(P(0, 0), P(1, 0), P(1, 1), P(0, 1));
    }

    /// <summary>One narrow leaf, from its foot to its tip, with half its width to each side. Free says how much its tip moves in the wind.</summary>
    public void Leaf(Vector3 foot, Vector3 tip, Vector3 side, Vector3 facing, Color tint, float free)
    {
        Use(Surface.Frond, foot, tint, free * 0.5f, false, 0);
        var mid = foot.Lerp(tip, 0.4f);
        int a = Dot(foot, facing), b = Dot(mid + side, facing), c = Dot(mid - side, facing);
        _paint.A = free;
        int d = Dot(tip, facing);
        Tri(a, b, c); Tri(b, d, c);
    }

    /// <summary>A curved surface through rows of points. A row or column given twice makes a crease.</summary>
    public void Skin(Surface s, Vector3[][] rows, Color tint, Vector3 middle, float wear = 0, Func<int, int, Color>? color = null)
    {
        Use(s, rows[rows.Length / 2][rows[0].Length / 2], tint, wear, false, 0);
        int n = rows.Length, m = rows[0].Length;
        var ids = new int[n, m];
        for (int i = 0; i < n; i++)
            for (int k = 0; k < m; k++)
            {
                var p = rows[i][k];
                // Looks along each direction for a neighbour that is not in the same spot, on this side of a crease.
                Vector3 Along(Func<int, Vector3?> at)
                {
                    Vector3? a = at(-1), b = at(1);
                    bool same0 = a is { } x && x.DistanceSquaredTo(p) < 1e-8f, same1 = b is { } y && y.DistanceSquaredTo(p) < 1e-8f;
                    return (same1 || b is null ? p : b.Value) - (same0 || a is null ? p : a.Value);
                }
                var d = Along(o => i + o >= 0 && i + o < n ? rows[i + o][k] : null).Cross(Along(o => k + o >= 0 && k + o < m ? rows[i][k + o] : null));
                if (d.LengthSquared() < 1e-12f) d = p - middle;
                if (d.Dot(p - middle) < 0) d = -d;
                if (color is not null) _paint = color(i, k).SrgbToLinear() with { A = wear };
                ids[i, k] = Dot(p, d.Normalized());
            }
        for (int i = 0; i + 1 < n; i++) for (int k = 0; k + 1 < m; k++) Quad(ids[i, k], ids[i + 1, k], ids[i + 1, k + 1], ids[i, k + 1]);
    }

    /// <summary>A grid of points that each say what they are made of.</summary>
    public void Grid(Surface s, int nx, int nz, Func<int, int, (Vector3 At, Vector3 Facing, Color Mix, Vector2 Lay)> point, Func<int, int, bool> keep)
    {
        Use(s, point(nx / 2, nz / 2).At, Colors.White, 0, false, 0);
        var ids = new int[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++) for (int k = 0; k <= nz; k++) { var (at, facing, mix, lay) = point(i, k); _paint = mix; _lay = lay; ids[i, k] = Dot(at, facing); }
        for (int i = 0; i < nx; i++) for (int k = 0; k < nz; k++) if (keep(i, k)) Quad(ids[i, k], ids[i, k + 1], ids[i + 1, k + 1], ids[i + 1, k]);
    }

    /// <summary>A box given by two corners.</summary>
    public void Block(Surface s, Vector3 min, Vector3 max, Color tint, float bevel = 0.01f, float wear = 0, bool turned = false, float shift = 0) =>
        Box(s, (min + max) / 2, max - min, tint, bevel, wear, turned, shift);

    /// <summary>A round tube through points, with a radius at each. Good for barrels, cables, fingers and limbs.</summary>
    public void Tube(Surface s, Vector3[] path, float[] radius, Color tint, int around = 10, bool round = false, float flat = 1, float wear = 0, bool closed = true)
    {
        Use(s, path[path.Length / 2], tint, wear, false, 0);
        var points = path.ToList();
        var radii = radius.Length == path.Length ? radius.ToList() : [.. Enumerable.Repeat(radius[0], path.Length)];
        if (round)
        {
            // Round the ends off.
            Vector3 a = (path[0] - path[1]).Normalized(), b = (path[^1] - path[^2]).Normalized();
            float ra = radii[0], rb = radii[^1];
            points.Insert(0, path[0] + a * ra * 0.6f); radii.Insert(0, ra * 0.8f);
            points.Insert(0, path[0] + a * ra * 0.95f); radii.Insert(0, ra * 0.3f);
            points.Add(path[^1] + b * rb * 0.6f); radii.Add(rb * 0.8f);
            points.Add(path[^1] + b * rb * 0.95f); radii.Add(rb * 0.3f);
        }
        var up = Vector3.Up;
        var rings = new int[points.Count, around + 1];
        for (int i = 0; i < points.Count; i++)
        {
            // Points may repeat, for a sharp step in width, so look past any in the same spot.
            int before = i, after = i;
            while (before > 0 && points[before].DistanceSquaredTo(points[i]) < 1e-9f) before--;
            while (after < points.Count - 1 && points[after].DistanceSquaredTo(points[i]) < 1e-9f) after++;
            var way = (points[after] - points[before]).Normalized();
            if (Mathf.Abs(way.Dot(up)) > 0.95f) up = Vector3.Forward;
            var x = up.Cross(way).Normalized();
            var y = way.Cross(x);
            int i0 = Math.Max(i - 1, 0), i1 = Math.Min(i + 1, points.Count - 1);
            var slope = (radii[i0] - radii[i1]) / Mathf.Max(1e-5f, points[i0].DistanceTo(points[i1]));
            for (int k = 0; k <= around; k++)
            {
                var angle = k * Mathf.Tau / around;
                var o = x * Mathf.Cos(angle) + y * Mathf.Sin(angle) * flat;
                rings[i, k] = Dot(points[i] + o * radii[i], (x * Mathf.Cos(angle) * flat + y * Mathf.Sin(angle)).Normalized() + way * Mathf.Clamp(slope, -3, 3));
            }
        }
        for (int i = 0; i + 1 < points.Count; i++)
            for (int k = 0; k < around; k++) Quad(rings[i, k], rings[i, k + 1], rings[i + 1, k + 1], rings[i + 1, k]);
        if (!closed) return;
        foreach (var (end, next) in new[] { (0, 1), (points.Count - 1, points.Count - 2) })
        {
            var way = (points[end] - points[next]).Normalized();
            int middle = Dot(points[end], way), first = -1, last = -1;
            for (int k = 0; k <= around; k++)
            {
                int d = Dot(_corner(rings[end, k]), way);
                if (last >= 0) Tri(middle, last, d);
                (first, last) = (first < 0 ? d : first, d);
            }
        }
        Vector3 _corner(int id) => Place.AffineInverse() * _to.At[id];
    }

    public void Rod(Surface s, Vector3 from, Vector3 to, float r, Color tint, int around = 10, float r2 = -1) => Tube(s, [from, to], [r, r2 < 0 ? r : r2], tint, around);

    /// <summary>Anything from a ball to a pillow: higher square makes it boxier.</summary>
    public void Blob(Surface s, Vector3 centre, Vector3 half, Color tint, float square = 0, int around = 14, int rings = 9, Basis? turn = null, float top = 1, float bottom = 1, float wear = 0, float from = 0, float to = 1)
    {
        Use(s, centre, tint, wear, false, centre.X * 0.13f + centre.Y * 0.31f);
        var spin = turn ?? Basis.Identity;
        float e = 1 - square;
        static float Pow(float v, float p) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), p);
        var ids = new int[rings + 1, around + 1];
        for (int i = 0; i <= rings; i++)
        {
            float lat = Mathf.Lerp(from, to, i / (float)rings) * Mathf.Pi - Mathf.Pi / 2;
            for (int k = 0; k <= around; k++)
            {
                float lon = k * Mathf.Tau / around, cl = Mathf.Cos(lat), sl = Mathf.Sin(lat);
                var p = new Vector3(Pow(cl, e) * Pow(Mathf.Cos(lon), e), Pow(sl, e), Pow(cl, e) * Pow(Mathf.Sin(lon), e));
                var n = new Vector3(Pow(cl, 2 - e) * Pow(Mathf.Cos(lon), 2 - e), Pow(sl, 2 - e), Pow(cl, 2 - e) * Pow(Mathf.Sin(lon), 2 - e)) / half;
                float w = Mathf.Lerp(bottom, top, p.Y * 0.5f + 0.5f);
                n.Y += (bottom - top) * 0.5f / half.Y;
                ids[i, k] = Dot(centre + spin * (p * half * new Vector3(w, 1, w)), spin * n.Normalized());
            }
        }
        for (int i = 0; i < rings; i++)
            for (int k = 0; k < around; k++) Quad(ids[i, k], ids[i, k + 1], ids[i + 1, k + 1], ids[i + 1, k]);
    }

    /// <summary>A flat outline, given as (z, y) points, made as thick as wanted across x. For gun parts.</summary>
    public void Plate(Surface s, Vector2[] outline, float x, float thick, Color tint, float bevel = 0.0025f)
    {
        Use(s, new(x, outline[0].Y, outline[0].X), tint, 0, false, 0);
        int n = outline.Length;
        float area = 0;
        for (int i = 0; i < n; i++) area += outline[i].Cross(outline[(i + 1) % n]);
        float way = area > 0 ? 1 : -1;
        Vector2 Out(Vector2 a, Vector2 b) { var d = (b - a).Normalized(); return new Vector2(d.Y, -d.X) * way; }
        var inner = new Vector2[n];
        int[] tris;
        // Where points lie close together a wide bevel would fold the face over itself, so it is made narrower until it fits.
        for (; ; bevel *= 0.6f)
        {
            for (int i = 0; i < n; i++)
            {
                Vector2 p = Out(outline[(i + n - 1) % n], outline[i]), q = Out(outline[i], outline[(i + 1) % n]);
                var mid = (p + q).Normalized();
                inner[i] = outline[i] - mid * bevel / Mathf.Max(0.5f, mid.Dot(q));
            }
            tris = Geometry2D.TriangulatePolygon(inner);
            bool folded = Enumerable.Range(0, n).Any(i => (inner[(i + 1) % n] - inner[i]).Dot(outline[(i + 1) % n] - outline[i]) <= 0);
            if (tris.Length > 0 && !folded || bevel < 0.0002f) break;
        }
        float h = thick / 2;
        foreach (int side in new[] { -1, 1 })
        {
            var ids = inner.Select(p => Dot(new(x + h * side, p.Y, p.X), new(side, 0, 0))).ToArray();
            for (int i = 0; i + 2 < tris.Length; i += 3) Tri(ids[tris[i]], ids[tris[i + 1]], ids[tris[i + 2]]);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                var o = Out(outline[i], outline[j]);
                var facing = new Vector3(0, o.Y, o.X);
                int a = Dot(new(x + (h - bevel) * side, outline[i].Y, outline[i].X), facing), b = Dot(new(x + (h - bevel) * side, outline[j].Y, outline[j].X), facing);
                Quad(ids[i], ids[j], b, a);
                if (side < 0) continue;
                int c = Dot(new(x - (h - bevel), outline[i].Y, outline[i].X), facing), d = Dot(new(x - (h - bevel), outline[j].Y, outline[j].X), facing);
                Quad(a, b, d, c);
            }
        }
    }

    /// <summary>A flat strap round something, through points on its upper and lower edge.</summary>
    public void Band(Surface s, Vector3[] top, Vector3[] low, Vector3 middle, float thick, Color tint)
    {
        Use(s, top[0], tint, 0, false, 0);
        int n = top.Length;
        var ids = new int[n + 1, 4];
        for (int i = 0; i <= n; i++)
        {
            Vector3 a = top[i % n], b = low[i % n], up = (a - b).Normalized(), out_ = (a - middle);
            out_ = (out_ - up * out_.Dot(up)).Normalized();
            ids[i, 0] = Dot(a - out_ * thick, (out_ * 0.2f + up).Normalized());
            ids[i, 1] = Dot(a, (out_ + up * 0.4f).Normalized());
            ids[i, 2] = Dot(b, (out_ - up * 0.4f).Normalized());
            ids[i, 3] = Dot(b - out_ * thick, (out_ * 0.2f - up).Normalized());
        }
        for (int i = 0; i < n; i++) for (int k = 0; k < 3; k++) Quad(ids[i, k], ids[i + 1, k], ids[i + 1, k + 1], ids[i, k + 1]);
    }

    /// <summary>A sheet over a rectangle, with its height and color given at each point from 0 to 1 across and along.</summary>
    public void Sheet(Surface s, Vector3 corner, Vector3 across, Vector3 along, int nx, int nz, Func<float, float, float> height, Func<float, float, Color> color, float wear = 0)
    {
        Use(s, corner + (across + along) / 2, Colors.White, wear, false, 0);
        Vector3 At(float u, float v) => corner + across * u + along * v + Vector3.Up * height(u, v);
        var ids = new int[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++)
            for (int k = 0; k <= nz; k++)
            {
                float u = i / (float)nx, v = k / (float)nz, d = 0.01f;
                var n = (At(u, v + d) - At(u, v - d)).Cross(At(u + d, v) - At(u - d, v)).Normalized();
                if (n.Y < 0) n = -n;
                _paint = color(u, v).SrgbToLinear() with { A = wear };
                ids[i, k] = Dot(At(u, v), n);
            }
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++) Quad(ids[i, k], ids[i, k + 1], ids[i + 1, k + 1], ids[i + 1, k]);
    }

    /// <summary>A body part whose outline changes along a path of upright slices: height, half width, half depth, and how far back it sits.</summary>
    public void Loft(Surface s, (float Y, float X, float Z, float Back)[] slices, Color tint, float square = 0.2f, int around = 20)
    {
        Use(s, new(0, slices[0].Y, 0), tint, 0, false, 0);
        // Smooth the outline by passing a curve through the slices.
        const int between = 3;
        var fine = new List<(float Y, float X, float Z, float Back)>();
        for (int i = 0; i + 1 < slices.Length; i++)
            for (int k = 0; k < between; k++)
            {
                var (a, b, c, d) = (slices[Math.Max(0, i - 1)], slices[i], slices[i + 1], slices[Math.Min(slices.Length - 1, i + 2)]);
                float t = k / (float)between;
                float Curve(float p0, float p1, float p2, float p3) => 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
                fine.Add((Mathf.Lerp(b.Y, c.Y, t), Curve(a.X, b.X, c.X, d.X), Curve(a.Z, b.Z, c.Z, d.Z), Curve(a.Back, b.Back, c.Back, d.Back)));
            }
        fine.Add(slices[^1]);
        float e = 1 - square;
        static float Pow(float v, float p) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), p);
        Vector3 At(int i, float a) { var f = fine[Math.Clamp(i, 0, fine.Count - 1)]; return new(Pow(Mathf.Cos(a), e) * f.X, f.Y, Pow(Mathf.Sin(a), e) * f.Z + f.Back); }
        var ids = new int[fine.Count, around + 1];
        for (int i = 0; i < fine.Count; i++)
            for (int k = 0; k <= around; k++)
            {
                float a = k * Mathf.Tau / around;
                var n = (At(i + 1, a) - At(i - 1, a)).Cross(At(i, a + 0.05f) - At(i, a - 0.05f)).Normalized();
                if (n.Dot(At(i, a) - new Vector3(0, fine[i].Y, fine[i].Back)) < 0) n = -n;
                ids[i, k] = Dot(At(i, a), n);
            }
        for (int i = 0; i + 1 < fine.Count; i++)
            for (int k = 0; k < around; k++) Quad(ids[i, k], ids[i, k + 1], ids[i + 1, k + 1], ids[i + 1, k]);
    }

    public bool Has(Surface surface) => _lumps.Keys.Any(k => k.Item1 == surface);
    public int Triangles => _lumps.Values.Sum(l => l.Order.Count) / 3;

    /// <summary>Adds everything another holds, moved, with the color a copy is given worked in.</summary>
    public void Copy(Shapes other, Transform3D at, Color paint)
    {
        var turn = at.Basis.Inverse().Transposed();
        foreach (var ((surface, _, _), l) in other._lumps)
        {
            Use(surface, at.Origin, Colors.White, 0, false, 0);
            int first = _to.At.Count;
            for (int i = 0; i < l.At.Count; i++)
            {
                var c = l.Paint[i]; var lay = l.Lay[i];
                if (surface is not (Surface.Front or Surface.Sign) && lay.X >= 1.5f) { c = new(c.R * paint.R, c.G * paint.G, c.B * paint.B, c.A); lay.X -= 2; }
                _to.At.Add(at * l.At[i]); _to.Out.Add((turn * l.Out[i]).Normalized()); _to.Paint.Add(c); _to.Lay.Add(lay);
            }
            foreach (int i in l.Order) _to.Order.Add(first + i);
        }
    }

    internal const ulong AtRest = ((ulong)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift) | ((ulong)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);

    /// <summary>One mesh for each patch, with simpler versions made for use further away.</summary>
    public IEnumerable<ArrayMesh> Meshes(Style style, bool moves = false)
    {
        foreach (var group in _lumps.Where(l => l.Value.Order.Count > 0).GroupBy(l => (l.Key.Item2, l.Key.Item3)))
        {
            var mesh = new ImporterMesh();
            foreach (var ((surface, _, _), l) in group)
            {
                var data = new Godot.Collections.Array();
                data.Resize((int)Mesh.ArrayType.Max);
                data[(int)Mesh.ArrayType.Vertex] = l.At.ToArray();
                data[(int)Mesh.ArrayType.Normal] = l.Out.ToArray();
                data[(int)Mesh.ArrayType.Color] = l.Paint.ToArray();
                data[(int)Mesh.ArrayType.TexUV] = l.Lay.ToArray();
                data[(int)Mesh.ArrayType.Index] = l.Order.ToArray();
                ulong format = 0;
                if (Follow is null && l.Rest.Count > 0)
                {
                    data[(int)Mesh.ArrayType.Custom0] = l.Rest.ToArray();
                    data[(int)Mesh.ArrayType.Custom1] = l.RestOut.ToArray();
                    format = AtRest;
                }
                if (Follow is not null)
                {
                    data[(int)Mesh.ArrayType.Bones] = l.Bones.ToArray();
                    data[(int)Mesh.ArrayType.Weights] = l.Weights.ToArray();
                    data[(int)Mesh.ArrayType.Tangent] = l.Along.ToArray();
                    data[(int)Mesh.ArrayType.Custom0] = l.Rest.ToArray();
                    data[(int)Mesh.ArrayType.Custom1] = l.RestOut.ToArray();
                    format = AtRest;
                }
                mesh.AddSurface(Mesh.PrimitiveType.Triangles, data, null, null, style.Paint(surface, moves, Follow is not null), "", format);
            }
            mesh.GenerateLods(60, 25, []);
            yield return mesh.GetMesh();
        }
    }

    /// <param name="near">When above 0, only drawn within this many metres.</param>
    public void AddTo(Node3D root, Style style, bool moves = false, bool shadow = true, float near = 0)
    {
        foreach (var mesh in Meshes(style, moves)) Show(root, mesh, shadow, near);
    }

    public static void Show(Node3D root, Mesh mesh, bool shadow = true, float near = 0) => root.AddChild(new MeshInstance3D
    {
        Mesh = mesh, CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        VisibilityRangeEnd = near, VisibilityRangeEndMargin = near > 0 ? 4 : 0,
    });
}
