using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Plays the course with scripted input inside the real engine.
/// Run: godot --headless --path game -- --selftest   (or --shots, with a display, to save pictures)
/// </summary>
public partial class SelfTest(Main game, bool shots) : Node
{
    int _failed;

    public override async void _Ready()
    {
        for (int i = 0; i < 300 && !game.Playing; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        try { await (shots ? Pictures() : Checks()); }
        catch (Exception e) { GD.PrintErr(e); _failed++; }
        GetTree().Leave(_failed == 0 ? 0 : 1);
    }

    async Task Play(float seconds, Command c)
    {
        game.Script = () => c;
        for (int i = 0; i < seconds * 60; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    void Expect(string what, bool ok)
    {
        var p = game.Player;
        GD.Print($"{(ok ? "ok  " : "FAIL")} {what}   at {p.Position.X:0.00} {p.Position.Y:0.00} {p.Position.Z:0.00}, {p.Speed:0.00} m/s");
        if (!ok) _failed++;
    }

    async Task Checks()
    {
        await Play(0.1f, default);
        var go = new Command { Forward = 1 };

        game.Teleport(new(0, 0, 4), 0);
        await Play(2, go);
        var want = FeelReport.Measure(game.Kit).First(r => r.Name == "Run speed").Value;
        Expect("runs down the lane at the measured speed", Math.Abs(game.Player.Speed - want) < 0.05f && Math.Abs(game.Player.Position.X) < 0.01f);
        await Play(0.4f, default);
        Expect("stops", game.Player.Speed < 0.05f && game.Player.Grounded);

        game.Teleport(new(-8, 0, -2.5f), 0);
        await Play(1.6f, go);
        Expect("climbs the stairs", game.Player.Position.Y is > 1.55f and < 1.65f);
        await Play(1.9f, go);
        Expect("walks down the ramp to the floor", game.Player.Position.Y < 0.05f && game.Player.Grounded && game.Player.Position.Z < -16);
        game.Teleport(new(-8, 0, -18), Mathf.Pi);
        await Play(1.9f, go with { Yaw = Mathf.Pi });
        Expect("walks up the ramp", game.Player.Position.Y > 1.5f);

        game.Teleport(new(-13, 0, -3), 0);
        await Play(0.8f, go);
        Expect("steps onto a 0.35 m ledge", Math.Abs(game.Player.Position.Y - 0.35f) < 0.03f);
        game.Teleport(new(-16, 0, -3), 0);
        await Play(1, go);
        Expect("is stopped by a 0.5 m ledge", game.Player.Position.Y < 0.03f && game.Player.Speed < 0.1f);

        game.Teleport(new(8.5f, 0, -3), 0);
        await Play(1.5f, go);
        Expect("is too tall for the crouch passage", game.Player.Position.Z > -5);
        game.Teleport(new(8.5f, 0, -3), 0, Stance.Crouch);
        await Play(2.5f, go with { Stance = Stance.Crouch });
        await Play(0.5f, default);
        Expect("fits when crouched and cannot stand inside", game.Player.Position.Z < -6 && game.Player.Height < 1.31f);
        game.Teleport(new(12, 0, -3), 0, Stance.Prone);
        await Play(6, go with { Stance = Stance.Prone });
        Expect("crawls through the prone passage", game.Player.Position.Z < -6 && game.Player.Height < 0.6f);

        game.Teleport(new(9.6f, 0, -18.5f), 0);
        await Play(0.5f, new() { Lean = 1 });
        Expect("leans fully in the open", game.Player.Lean > 0.99f);
        game.Teleport(new(5.65f, 0, -25), 0);
        await Play(0.5f, new() { Lean = 1 });
        Expect("leans less beside a wall", game.Player.Lean < 0.7f);

        game.Teleport(new(-3, 0, 4), 0);
        await Play(0.5f, go with { Yaw = 0.6f });
        game.Teleport(new(-20, 0, 11), 0);
        await Play(1.5f, new() { Forward = 1, Yaw = Mathf.Pi - 0.8f });
        Expect("slides along a wall", game.Player.Speed > 1.5f && game.Player.Position.Z < 11.71f);

        foreach (var (x, metres) in new[] { (27.5f, 10), (30.5f, 25), (33.5f, 50), (36.5f, 100) })
        {
            game.Teleport(new(x, 0, 0), 0);
            // Aim from standing eye height at the middle of the plate, slightly over it for drop.
            var pitch = Mathf.Atan2(1.3f - 1.63f + metres * metres * 0.0000095f, metres);
            await Play(0.6f, new() { Aim = true, Pitch = pitch });
            int before = game.TargetsStruck;
            await Play(0.05f, new() { Aim = true, Fire = true, Pitch = pitch });
            await Play(0.4f, new() { Aim = true, Pitch = pitch });
            Expect($"an aimed shot hits the {metres} m plate", game.TargetsStruck > before);
        }
        // Ball from a carbine, against each cover panel. The plate behind only rings if the round got through.
        foreach (var (i, name, through) in new[] { (0, "plasterboard", true), (1, "10 cm timber", true), (2, "20 cm timber", true), (3, "sandbags", false), (4, "thin steel", true), (5, "concrete", false) })
        {
            game.Teleport(new(-30 - i * 2.8f, 0, 0), 0);
            var aim = new Command { Aim = true, Pitch = Mathf.Atan2(1.35f - 1.63f, 13) };
            await Play(0.6f, aim);
            int before = game.TargetsStruck;
            await Play(0.05f, aim with { Fire = true });
            await Play(0.3f, aim);
            Expect($"{name} {(through ? "lets a round through" : "stops a round")}", game.TargetsStruck > before == through);
        }

        // The practice dummies, one per armor level, with armor-piercing and hollow-point.
        await Dummies("loadout.breacher", ["Dummy (none)", "Dummy (soft)", "Dummy (plate)"], hurt: true);
        await Dummies("loadout.scout", ["Dummy (soft)", "Dummy (plate)", "Dummy (heavy)"], hurt: false);

        // Changing the look in the middle of a match swaps the whole place out underfoot.
        foreach (var look in new[] { "day", "dusk", "plain" })
        {
            game.Teleport(new(-8, 1.6f, -9.2f), 0);
            await Play(0.2f, default);
            game.ChangeLook(look, high: look == "day");
            float lowest = 9;
            for (int i = 0; i < 5; i++) { await Play(0.1f, default); lowest = Math.Min(lowest, game.Player.Position.Y); }
            Expect($"stays standing when the look changes to {look}", lowest > 1.55f && (Style.Now?.Name ?? "plain") == look);
        }
        GD.Print(_failed == 0 ? "SELFTEST PASSED" : $"SELFTEST FAILED: {_failed}");
    }

    /// <summary>Waits for the server in real time, because this test runs the game faster than that.</summary>
    async Task Hear(Func<bool> news)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!news() && clock.ElapsedMilliseconds < 1500) await Play(0.02f, new() { Aim = true });
    }

    async Task Dummies(string loadout, string[] names, bool hurt)
    {
        var client = game.Client!;
        byte life = client.Me!.Life;
        client.Deploy(loadout);
        await Hear(() => client.Me.Life != life);
        foreach (var name in names)
        {
            var dummy = client.Players.Values.First(p => p.Name == name);
            var chest = Hitbox.Parts(dummy.Track.At(game.Now), game.Kit.Movement)[1].Centre.G();
            game.Teleport(new(chest.X, 0, -3), 0);
            var aim = new Command { Aim = true, Pitch = Mathf.Atan2(chest.Y - 1.63f, 12) };
            await Play(0.6f, aim);
            float before = dummy.Health;
            await Play(0.05f, aim with { Fire = true });
            await Play(0.3f, aim);
            await Hear(() => dummy.Health < before);
            float lost = before - dummy.Health;
            Expect($"{game.Kit.Name} hits {name} for {lost:0}", hurt ? lost > 20 : lost is > 1 and < 15);
        }
    }

    async Task Pictures()
    {
        var folder = ProjectSettings.GlobalizePath("res://../shots");
        Directory.CreateDirectory(folder);
        async Task Snap(string name)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{name}.png");
        }
        await Play(0.3f, default);
        await Snap("1_start");
        game.ShowForShot(false);
        game.Teleport(new(0, 0, 9), 0);
        await Play(0.3f, new() { Pitch = -0.05f });
        await Snap("2_yard");
        game.Teleport(new(0, 0, 4), 0);
        await Play(1, new() { Forward = 1, Sprint = true });
        await Snap("3_sprint");
        game.Teleport(new(32, 0, 0.5f), 0);
        await Play(0.7f, new() { Aim = true, Pitch = -0.01f, Yaw = -0.02f });
        await Snap("4_aim");
        await Play(0.1f, new() { Aim = true, Fire = true, Pitch = -0.01f, Yaw = -0.02f });
        await Snap("5_fire");
        game.Teleport(new(-36, 0, -4), 0);
        await Play(0.4f, default);
        await Snap("6_cover");
        game.Teleport(new(43, 0, -9), 0);
        await Play(0.4f, new() { Pitch = -0.08f });
        await Snap("7_dummies");
        game.ShowForShot(true);
        game.Teleport(new(43.8f, 0, -11.5f), 0);
        await Play(0.4f, new() { Aim = true, Pitch = -0.06f });
        await Play(0.1f, new() { Aim = true, Fire = true, Pitch = -0.06f });
        await Play(0.1f, new() { Aim = true, Pitch = -0.06f });
        await Snap("8_details");
    }
}
