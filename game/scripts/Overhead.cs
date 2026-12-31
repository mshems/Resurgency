using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// For testing bots: looks down on the match and names what each bot is doing. Only works in a game this PC runs,
/// because the server never tells anyone what its bots are thinking.
/// </summary>
public partial class Overhead(Main game) : Node3D
{
    static readonly Dictionary<Bot.Doing, (string Text, Color Color)> Words = new()
    {
        [Bot.Doing.Guard] = ("holding", new("e8e8e8")), [Bot.Doing.Fight] = ("fighting", new("ff7a5c")), [Bot.Doing.Hide] = ("taking cover", new("c9a0ff")),
        [Bot.Doing.Search] = ("searching", new("8fc7ff")), [Bot.Doing.Pin] = ("pinning", new("ffd24f")), [Bot.Doing.Throw] = ("throwing", new("ff9ad5")), [Bot.Doing.Flank] = ("going around", new("7be08f")),
        [Bot.Doing.Withdraw] = ("falling back", new("b0b8c0")),
    };
    readonly Camera3D _eye = new() { Fov = 50, Far = 200 };
    readonly Dictionary<int, Label3D> _names = [];
    readonly Label3D _me = Name("You", new("7fd4ff"));
    readonly MeshInstance3D _spot = new()
    {
        Mesh = new CylinderMesh { TopRadius = 0.45f, BottomRadius = 0.45f, Height = 0.1f },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new("2fa8e8"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    };
    Vector3 _over;

    static Label3D Name(string text, Color color) => new()
    {
        Text = text, Modulate = color, OutlineModulate = new("23272b"), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0011f, FontSize = 30, OutlineSize = 10, NoDepthTest = true,
    };

    public override void _Ready()
    {
        AddChild(_eye);
        AddChild(_me);
        AddChild(_spot);
        _over = game.Player.Position.G();
        _eye.Current = true;
    }

    public override void _Process(double delta)
    {
        if (game.Server is not { } server || game.Client?.Me is not { } me) return;
        var at = game.Player.Position.G();
        _over = _over.Lerp(at + new Vector3(0, 0, -13), 1 - Mathf.Exp(-(float)delta * 1.5f));
        _eye.Position = _over + new Vector3(0, 42, 13);
        _eye.LookAt(_over);
        _me.Text = me.Alive ? "You" : "You (down)";
        (_spot.Position, _me.Position) = (at + new Vector3(0, 0.1f, 0), at + new Vector3(0, 2.6f, 0));
        var here = server.Players.Where(p => p.Bot is not null && p.Alive).ToDictionary(p => (int)p.Id);
        foreach (var id in _names.Keys.Where(id => !here.ContainsKey(id)).ToList()) { _names[id].QueueFree(); _names.Remove(id); }
        foreach (var (id, bot) in here)
        {
            var (text, color) = Words[bot.Bot!.Brain.State];
            if (!_names.TryGetValue(id, out var name)) AddChild(_names[id] = name = Name(text, color));
            if (bot.Team == me.Team) color = new("8fc7ff");
            (name.Text, name.Modulate, name.Position) = (text, color, bot.Pose.Position.G() + new Vector3(0, 2.6f, 0));
        }
    }
}
