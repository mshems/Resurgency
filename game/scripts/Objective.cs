using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Shows the point to take: a ring on the ground and a marker that can be seen through walls.</summary>
public partial class Objective : Node3D
{
    static readonly Color Open = new("f1c04f"), Taking = new("8fd3a6"), Fought = new("ff7a5c");
    readonly MeshInstance3D _ring = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly StandardMaterial3D _paint = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    readonly Label3D _name = new()
    {
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0009f, FontSize = 40, OutlineSize = 10, OutlineModulate = new("23272b"),
    };

    public override void _Ready()
    {
        _ring.MaterialOverride = _paint;
        AddChild(_ring);
        AddChild(_name);
        Visible = false;
    }

    public void Show(RoundState round, AssaultStats? assault, Vector3 eye)
    {
        Visible = assault is not null && round.Phase == Phase.Live && round.Point < assault.Points.Length;
        if (!Visible) return;
        var point = assault!.Points[round.Point];
        Position = new(point.At[0], point.At[1], point.At[2]);
        if (_ring.Mesh is not TorusMesh ring || ring.OuterRadius != point.RadiusM)
            _ring.Mesh = new TorusMesh { OuterRadius = point.RadiusM, InnerRadius = point.RadiusM - 0.09f, Rings = 48, RingSegments = 4 };
        var far = eye.DistanceTo(Position);
        _paint.AlbedoColor = _name.Modulate = round.Contested ? Fought : round.Progress > 0 ? Taking : Open;
        _name.Position = new(0, 2.6f, 0);
        _name.Text = far < point.RadiusM ? point.Name : $"{point.Name}\n{far:0} m";
    }
}
