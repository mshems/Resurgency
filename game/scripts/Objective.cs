using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Shows a point to fight for: a ring on the ground and a marker that can be seen through walls.</summary>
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

    static readonly Color Ours = new("7fb8ff"), Theirs = new("ff8f6b"), Nobody = new("e8e8e8");

    /// <summary>In co-op there is one point at a time.</summary>
    public void Show(RoundState round, AssaultStats? assault, Vector3 eye)
    {
        Visible = assault is not null && round.Phase == Phase.Live && round.Point < assault.Points.Length;
        if (Visible && round.Holding) Show(assault!.Points[round.Point], round.Contested ? Fought : round.Progress > 0 ? Theirs : Ours, "hold", eye);
        else if (Visible) Show(assault!.Points[round.Point], round.Contested ? Fought : round.Progress > 0 ? Taking : Open, assault.Points[round.Point].IsSupplies ? "supplies" : "", eye);
    }

    /// <summary>In a skirmish every point counts, colored by who holds it from your side.</summary>
    public void Show(PointStats point, PointState state, int side, bool locked, Vector3 eye)
    {
        Visible = true;
        bool blink = state.Contested || state.Taking != 0;
        var owner = state.Owner == 0 ? Nobody : state.Owner == side ? Ours : Theirs;
        var taker = state.Taking == side ? Ours : Theirs;
        Show(point, blink && Time.GetTicksMsec() / 350 % 2 == 0 ? state.Contested ? Fought : taker : owner, state.Contested ? "contested" : state.Taking != 0 ? $"{state.Progress * 100:0}%" : locked ? "locked" : "", eye);
    }

    void Show(PointStats point, Color color, string note, Vector3 eye)
    {
        Position = new(point.At[0], point.At[1], point.At[2]);
        if (_ring.Mesh is not TorusMesh ring || ring.OuterRadius != point.RadiusM)
            _ring.Mesh = new TorusMesh { OuterRadius = point.RadiusM, InnerRadius = point.RadiusM - 0.09f, Rings = 48, RingSegments = 4 };
        var far = eye.DistanceTo(Position);
        _paint.AlbedoColor = _name.Modulate = color;
        _name.Position = new(0, 2.6f, 0);
        _name.Text = far < point.RadiusM ? point.Name : $"{point.Name}\n{far:0} m";
        if (note != "") _name.Text += "\n" + note;
    }
}
