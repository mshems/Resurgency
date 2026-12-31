using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Poses the same scenes in whichever look is chosen and saves pictures, to compare looks fairly:
/// godot --path game -- --gallery --look dusty --out /tmp/shots [--only street]
/// </summary>
public partial class Gallery(Main game) : Node
{
    sealed record Person(Vector3 At, float Facing, bool Foe, float Aim = 1, Stance Stance = Stance.Stand, float Stride = 0, float Pace = 0);
    sealed record Scene(string Name, Vector3 Eye, Vector3 Target, float Aim, Person[] People, float Fov = 60, bool Gun = true);

    static readonly Scene[] Scenes =
    [
        new("street", new(-1.5f, 1.62f, 30.5f), new(1.2f, 1.55f, 0), 0,
            [new(new(1.9f, 0, 26.5f), 0.1f, false, 0.4f, Stance.Stand, 1, 2.5f), new(new(-4.4f, 0, 15.6f), Mathf.Pi - 0.15f, true), new(new(3.2f, 0, 9.5f), Mathf.Pi, true, 0, Stance.Stand, 2, 3)]),
        new("square", new(-3.6f, 1.6f, 7.6f), new(9, 1.15f, -4), 0,
            [new(new(3.1f, 0, 1.2f), 2.2f, true, 1, Stance.Stand, 2, 1), new(new(11.6f, 0, -2.6f), 1.9f, true, 1, Stance.Crouch), new(new(-0.5f, 0, 4.9f), -0.7f, false, 1, Stance.Crouch)]),
        new("teahouse", new(-18.6f, 1.6f, 24.6f), new(-9.4f, 1.3f, 16.5f), 0,
            [new(new(-9.5f, 0, 18.8f), 2.1f, true, 1, Stance.Stand, 1, 1), new(new(-15.4f, 0, 23.4f), -0.85f, false, 1, Stance.Crouch)]),
        new("people", new(-4.3f, 1.5f, 30.6f), new(-4.75f, 1.02f, 27), 0,
            [new(new(-4.15f, 0, 27.5f), Mathf.Pi + 0.3f, false, 0.15f), new(new(-5.75f, 0, 27.3f), Mathf.Pi - 0.45f, true, 0.2f)], 45, false),
        // Only for counting: everyone on the map at once, all in view.
        new("crowd", new(4, 1.6f, 13.2f), new(4, 1, 0), 0,
            [.. Enumerable.Range(0, 32).Select(i => new Person(new(-5 + i % 8 * 2.6f, 0, 9.5f - i / 8 * 4.3f), i, i % 4 != 0, 1, Stance.Stand, i, 2))]),
    ];

    public override async void _Ready()
    {
        try { await Run(); } catch (Exception e) { GD.PrintErr(e); }
        GetTree().Quit();
    }

    async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string Value(string key, string other) => Array.IndexOf(args, key) is >= 0 and var i ? args[i + 1] : other;
        string look = Style.Now?.Name ?? "now", folder = Value("--out", "/tmp"), only = Value("--only", "");
        var rules = Rules.Build(ConfigStore.Load(ProjectSettings.GlobalizePath("res://config")), "match.market");
        var kit = rules.KitOrFirst("loadout.rifleman");
        game.SetProcess(false);
        foreach (var child in game.GetChildren()) if (child is CanvasLayer layer) layer.Visible = false; else if (child is CanvasItem item) item.Visible = false;
        var place = new Node3D();
        game.ShowPlace(rules.Map);
        AddChild(place);
        var eye = new Camera3D { Near = 0.02f, Far = 300 };
        AddChild(eye);
        eye.Current = true;
        var gun = new GunView();
        eye.AddChild(gun);
        gun.Rebuild(kit, Figure.Cloth(1));
        foreach (var scene in Scenes)
        {
            if (only == "" && scene.Name == "crowd") continue;
            if (only != "" && !only.Split(',').Contains(scene.Name)) continue;
            foreach (var old in place.GetChildren()) old.QueueFree();
            int id = 1;
            foreach (var p in scene.People)
            {
                var m = kit.Movement;
                var figure = new Figure(id++, kit, p.Foe ? 2 : 0);
                place.AddChild(figure);
                figure.Show(new Pose
                {
                    Position = p.At.N(), Yaw = p.Facing, Height = p.Stance == Stance.Crouch ? m.CrouchHeight : m.StandHeight, Aim = p.Aim, Lowered = 0, Stride = p.Stride, Grounded = true,
                    Velocity = (new Vector3(-Mathf.Sin(p.Facing), 0, -Mathf.Cos(p.Facing)) * p.Pace).N(),
                }, true, kit, 0.016f);
            }
            eye.Position = scene.Eye;
            eye.LookAt(scene.Target);
            eye.Fov = scene.Fov;
            gun.Visible = scene.Gun;
            var state = PlayerState.Spawn(default, kit.Movement);
            state.Grounded = true;
            var arms = Arms.Fresh(kit);
            for (int i = 0; i < 40; i++) gun.Show(arms.Primary, state, kit, default, 0.05f);
            for (int i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{scene.Name}_{look}.png");
            GD.Print($"GALLERY {scene.Name} {look} draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} triangles {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}");
        }
    }
}
