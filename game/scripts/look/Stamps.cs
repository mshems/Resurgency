using Godot;

namespace Resurgency.Game;

/// <summary>
/// Sets one model down many times. Each copy has its own place, size and paint. Where a part of the map has many copies, or a detailed one, they are drawn
/// together from a single model; where it has few, they are melted into the meshes around them, because each thing drawn on its own costs time too.
/// </summary>
public sealed class Stamps(Style style, float patch = 32)
{
    sealed class Kind { public required Shapes Shapes; public required int Triangles; public ArrayMesh? Mesh; public float Near; public bool Shadow, Alone; }
    readonly Dictionary<string, Kind> _kinds = [];
    readonly Dictionary<(string, int, int), List<(Transform3D At, Color Paint)>> _sets = [];

    /// <param name="make">Builds the model the first time it is asked for. It stands on y = 0 and faces +z.</param>
    /// <param name="near">When above 0, only drawn within this many metres.</param>
    public void Add(string name, Action<Shapes> make, Transform3D at, Color? paint = null, float near = 0, bool shadow = true)
    {
        if (!_kinds.ContainsKey(name))
        {
            var s = new Shapes();
            make(s);
            // A window tells its room from others by where its copy stands.
            _kinds[name] = new() { Shapes = s, Triangles = s.Triangles, Near = near, Shadow = shadow, Alone = s.Has(Surface.Pane) };
        }
        var key = (name, Mathf.FloorToInt(at.Origin.X / patch), Mathf.FloorToInt(at.Origin.Z / patch));
        if (!_sets.TryGetValue(key, out var set)) _sets[key] = set = [];
        set.Add((at, (paint ?? Colors.White).SrgbToLinear()));
    }

    public void AddTo(Node3D root)
    {
        // Few or simple copies, by how far off they can be seen.
        Shapes always = new(patch), street = new(patch), close = new(patch / 2);
        foreach (var ((name, _, _), set) in _sets)
        {
            var kind = _kinds[name];
            if (!kind.Alone && set.Count * kind.Triangles < 4500)
            {
                var into = kind.Near == 0 ? always : kind.Near > 80 ? street : close;
                foreach (var (at, paint) in set) into.Copy(kind.Shapes, at, paint);
                continue;
            }
            kind.Mesh ??= kind.Shapes.Meshes(style).First();
            // Kept close to its middle, because distance is measured from there.
            var middle = set.Aggregate(Vector3.Zero, (sum, s) => sum + s.At.Origin) / set.Count;
            var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = kind.Mesh, InstanceCount = set.Count };
            for (int i = 0; i < set.Count; i++)
            {
                many.SetInstanceTransform(i, new(set[i].At.Basis, set[i].At.Origin - middle));
                many.SetInstanceCustomData(i, set[i].Paint);
            }
            root.AddChild(new MultiMeshInstance3D
            {
                Multimesh = many, Position = middle, CastShadow = kind.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = kind.Near > 0 ? kind.Near + patch * 0.6f : 0, VisibilityRangeEndMargin = kind.Near > 0 ? 4 : 0,
            });
        }
        always.AddTo(root, style);
        street.AddTo(root, style, near: 170);
        close.AddTo(root, style, shadow: false, near: 62);
    }
}
