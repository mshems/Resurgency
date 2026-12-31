using Godot;

namespace Resurgency.Game;

/// <summary>
/// Draws the real path of every round for testing. Green is full muzzle speed, through yellow, to red when nearly spent,
/// so drag shows as a slow change and a wall or armor as a sudden one.
/// </summary>
public partial class Trails : Node3D
{
    /// <summary>Wider lines, to be seen from far above.</summary>
    public static float Thick = 0.01f;
    const float Life = 8, Clear = 1.2f;
    const int Most = 600;
    static readonly BoxMesh Unit = new() { Size = Vector3.One };
    readonly Queue<(MeshInstance3D Mesh, StandardMaterial3D Paint, float Born, float Length)> _lines = new();
    float _time;

    public int Count => _lines.Count;

    /// <summary>One straight piece of flight. Share is the speed left compared with the muzzle.</summary>
    public void Line(Vector3 from, Vector3 to, float share, float travelled)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 0.002f) return;
        way /= length;
        // Start past the shooter's face, so a trail does not cover their sights.
        var skip = Mathf.Max(0, Clear - travelled);
        if (skip >= length) return;
        from += way * skip;
        share = Mathf.Clamp(share, 0, 1);
        var color = share > 0.6f ? new Color("e8d23a").Lerp(new("35d07f"), (share - 0.6f) / 0.4f) : new Color("f0443a").Lerp(new("e8d23a"), share / 0.6f);
        var up = Mathf.Abs(way.Y) > 0.99f ? Vector3.Right : Vector3.Up;
        Add(new Transform3D(Basis.LookingAt(way, up).ScaledLocal(new(Thick, Thick, length - skip)), (from + to) / 2), color, length - skip);
    }

    /// <summary>Where the sights pointed, faintly, so drop shows as the gap between this and the trail.</summary>
    public void Pointing(Vector3 from, Vector3 way) => Add(new Transform3D(
        Basis.LookingAt(way, Mathf.Abs(way.Y) > 0.99f ? Vector3.Right : Vector3.Up).ScaledLocal(new(Thick, Thick, 120)), from + way * (60 + Clear)), new(1, 1, 1, 0.45f), 120);

    public void Dot(Vector3 at, Color color) => Add(new Transform3D(Basis.FromScale(Vector3.One * 0.07f), at), color, 0);

    void Add(Transform3D place, Color color, float length)
    {
        var paint = new StandardMaterial3D
        {
            AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        var mesh = new MeshInstance3D { Mesh = Unit, Transform = place, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(mesh);
        _lines.Enqueue((mesh, paint, _time, length));
        if (_lines.Count > Most) _lines.Dequeue().Mesh.QueueFree();
    }

    public void Wipe()
    {
        while (_lines.TryDequeue(out var line)) line.Mesh.QueueFree();
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        while (_lines.TryPeek(out var old) && _time - old.Born > Life) { _lines.Dequeue(); old.Mesh.QueueFree(); }
        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? default;
        foreach (var (mesh, paint, born, length) in _lines)
        {
            // Fade over the last two seconds.
            var left = Life - (_time - born);
            if (left < 2) paint.AlbedoColor = paint.AlbedoColor with { A = Mathf.Min(paint.AlbedoColor.A, left / 2) };
            if (length == 0) continue;
            // Keep about the same width on screen at any distance.
            var place = mesh.Transform;
            var way = place.Basis.Z.Normalized();
            var near = place.Origin + way * Mathf.Clamp((eye - place.Origin).Dot(way), -length / 2, length / 2);
            var wide = Mathf.Max(Thick, eye.DistanceTo(near) * 0.0028f);
            place.Basis = new(place.Basis.X.Normalized() * wide, place.Basis.Y.Normalized() * wide, place.Basis.Z);
            mesh.Transform = place;
        }
    }
}
