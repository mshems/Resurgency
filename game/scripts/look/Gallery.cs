using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Poses the same scenes in whichever look is chosen and saves pictures, to compare looks fairly:
/// godot --path game -- --gallery --look day --out /tmp/shots [--only street]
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
        new("postoffice", new(-9.6f, 1.6f, -19.2f), new(2.5f, 1.2f, -29.5f), 0,
            [new(new(-2.2f, 0, -25.6f), 2.4f, true, 1), new(new(-6.9f, 0, -21.6f), -0.7f, false, 1, Stance.Crouch)]),
        new("aim", new(-3.2f, 1.6f, 21.5f), new(3.2f, 1.25f, 9.5f), 1, [new(new(3.2f, 0, 9.5f), Mathf.Pi - 0.4f, true, 1, Stance.Stand, 2, 2)]),
        // A blast, rounds landing and the weapon firing.
        new("fight", new(-0.4f, 1.6f, 13.8f), new(3.4f, 1.3f, 2), 0.0f,
            [new(new(8.8f, 0, 5.4f), Mathf.Pi - 1.1f + Mathf.Pi / 2, true, 1), new(new(1.9f, 0, 9.7f), 0.1f, false, 1, Stance.Crouch), new(new(-3.4f, 0, 3.6f), Mathf.Pi + 0.2f, true, 1)]),
        // Only for counting: everyone on the map at once, all in view.
        new("depot", new(-15, 1.6f, 37), new(4, 1.3f, 8), 0, [new(new(-9.5f, 0, 31), 0.2f, false, 1), new(new(-2, 0, 17), Mathf.Pi, true, 1)]),
        new("crowd", new(4, 1.6f, 13.2f), new(4, 1, 0), 0,
            [.. Enumerable.Range(0, 32).Select(i => new Person(new(-5 + i % 8 * 2.6f, 0, 9.5f - i / 8 * 4.3f), i, i % 4 != 0, 1, Stance.Stand, i, 2))]),
        new("harbor", new(0.6f, 1.6f, 59), new(-3, 2.6f, 10), 0, [new(new(-5.5f, 0, 45.5f), 0.2f, false, 1), new(new(3.4f, 0, 37), Mathf.Pi, true, 1)], 70),
        new("harbor_crane", new(-10.5f, 1.6f, 10.8f), new(3, 3.2f, -4), 0, [new(new(-4.4f, 0, 5), 0.6f, false, 1, Stance.Crouch), new(new(8.4f, 0, -1.5f), 2, true, 1)], 70),
        new("harbor_lorry", new(7.6f, 1.6f, 36.5f), new(15, 1, 41.5f), 0, [], 60),
        new("harbor_shed", new(-30.5f, 1.6f, 28.4f), new(-14, 1.5f, 15), 0, [new(new(-23, 0, 21), 2, true, 1)], 65),
    ];

    public override async void _Ready()
    {
        try { await Run(); } catch (Exception e) { GD.PrintErr(e); }
        GetTree().Quit();
    }

    /// <summary>A walk from the street, across the square and into the post office, for --write-movie.</summary>
    async Task Tour(Camera3D eye, Node3D place, Kit kit, Rules rules)
    {
        game.ShowPlace(rules.Map);
        int id = 1;
        foreach (var p in new Person[]
        {
            new(new(3.9f, 0, 24.5f), 0.2f, false), new(new(-4.2f, 0, 14.8f), 0.4f, false, 1, Stance.Crouch), new(new(-3.2f, 0, 3.6f), Mathf.Pi - 0.5f, true), new(new(6, 0, 3.4f), 2.6f, true, 1, Stance.Crouch),
            new(new(13.2f, 0, -0.5f), 2.1f, true), new(new(11.5f, 0, -13.6f), 2.9f, true, 0.3f), new(new(-5.5f, 0, -25.2f), 3.9f, true), new(new(1.4f, 0, -26.8f), 3.4f, true, 0.2f),
        })
        {
            var figure = new Figure(id++, kit, p.Foe ? 2 : 0);
            place.AddChild(figure);
            figure.Show(new Pose { Position = p.At.N(), Yaw = p.Facing, Height = p.Stance == Stance.Crouch ? kit.Movement.CrouchHeight : kit.Movement.StandHeight, Aim = p.Aim, Grounded = true }, true, kit, 0.016f);
        }
        var path = new Curve3D();
        Vector3[] stops = [new(-1.5f, 1.7f, 30.5f), new(1.3f, 1.7f, 25), new(1.8f, 1.7f, 19), new(3.05f, 1.7f, 12), new(3, 1.7f, 6), new(4.4f, 1.7f, 0), new(6.4f, 1.7f, -5.5f), new(7.5f, 1.65f, -11.5f), new(7.9f, 1.6f, -17.8f), new(6, 1.6f, -22), new(2.6f, 1.6f, -22.2f), new(0.4f, 1.6f, -22.4f), new(-0.6f, 1.6f, -22.6f), new(-6, 1.3f, -28)];
        for (int i = 0; i < stops.Length; i++)
        {
            var way = (stops[Math.Min(i + 1, stops.Length - 1)] - stops[Math.Max(i - 1, 0)]) / 6;
            path.AddPoint(stops[i], -way, way);
        }
        const float seconds = 15;
        float all = path.GetBakedLength() - 7;
        var look = path.SampleBaked(5);
        double time = 0;
        foreach (var child in eye.GetChildren()) ((Node3D)child).Visible = false;
        while (time < seconds)
        {
            float t = (float)(time / seconds), at = all * (t < 0.08f ? t * t / 0.16f : t > 0.92f ? 0.92f - (1 - t) * (1 - t) / 0.16f + 0.0f : t - 0.04f) / 0.92f;
            eye.Position = path.SampleBaked(at);
            look = look.Lerp(path.SampleBaked(at + 6), 0.12f);
            eye.LookAt(look);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            time += GetProcessDeltaTime();
        }
    }

    async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string Value(string key, string other) => Array.IndexOf(args, key) is >= 0 and var i ? args[i + 1] : other;
        string look = Style.Now?.Name ?? "now", folder = Value("--out", "/tmp"), only = Value("--only", "");
        var rules = Rules.Build(ConfigStore.Load(Main.ConfigFolder), "match.market");
        var kit = rules.KitOrFirst("loadout.rifleman");
        game.SetProcess(false);
        foreach (var child in game.GetChildren()) if (child is CanvasLayer layer) layer.Visible = false; else if (child is CanvasItem item) item.Visible = false;
        var place = new Node3D();
        string shown = "";
        AddChild(place);
        var eye = new Camera3D { Near = 0.02f, Far = 300 };
        AddChild(eye);
        eye.Current = true;
        var gun = new GunView();
        eye.AddChild(gun);
        gun.Rebuild(kit, Figure.Cloth(1));
        if (args.Contains("--tour")) { await Tour(eye, place, kit, rules); return; }
        foreach (var scene in Scenes)
        {
            if (only == "" && scene.Name == "crowd") continue;
            if (only != "" && !only.Split(',').Contains(scene.Name)) continue;
            var map = scene.Name == "depot" ? "match.depot" : scene.Name.StartsWith("harbor") ? "match.harbor_skirmish" : "match.market";
            if (map != shown) { game.ShowPlace(Rules.Build(rules.Store, shown = map).Map); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            foreach (var old in place.GetChildren()) old.QueueFree();
            int id = 1;
            foreach (var p in scene.People)
            {
                var m = kit.Movement;
                var figure = new Figure(id++, kit, p.Foe ? 2 : 0, "", rules.Store is { } store && Rules.Build(store, map).Match.Skirmish is { } two ? two.Sides[p.Foe ? 1 : 0].Color : null);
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
            arms.Primary.Aim = scene.Aim;
            for (int i = 0; i < 40; i++) gun.Show(arms.Primary, state, kit, default, 0.05f);
            if (scene.Name == "fight" && Style.Now is { } style)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Effects.Blast(place, new(4.4f, 0.1f, 2.2f), style);
                for (int i = 0; i < 7; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                foreach (var hit in new Vector3[] { new(0.4f, 0.8f, 12.5f), new(1.3f, 1.0f, 12.5f), new(2.1f, 0.55f, 12.5f) }) Effects.Impact(place, hit, Vector3.Back, "material.wood", style);
                gun.Fired(kit);
                Effects.Case(place, gun.Gun, style);
                gun.Show(arms.Primary, state, kit, default, 0.012f);
            }
            for (int i = 0; i < (scene.Name == "fight" ? 3 : 6); i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{scene.Name}_{look}.png");
            GD.Print($"GALLERY {scene.Name} {look} draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} triangles {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}");
        }
    }
}
