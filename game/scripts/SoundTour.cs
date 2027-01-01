using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Plays every kind of sound in the test yard, one scene after another.
/// To record it:  godot --path game --fixed-fps 60 --write-movie out.avi -- --soundtour   (add --blind to record only the sound, quickly)
/// To compare recorded and made-up sounds, add --guns recorded or --guns made, or --rest for everything but loud shots
/// To check it:   godot --headless --path game --fixed-fps 60 -- --soundcheck
/// </summary>
public partial class SoundTour(Main game, bool check) : Node
{
    Vector2 _look;
    Command _keys;
    Sparring? _other;
    int _failed;
    Sounds Sounds => game.Sounds;

    public override async void _Ready()
    {
        // Joining takes real time, while a check runs through its frames much faster.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!game.Playing && clock.ElapsedMilliseconds < 20000) await Tick();
        game.ShowForShot(false);
        if (OS.GetCmdlineUserArgs().Contains("--blind")) GetViewport().Disable3D = true;
        game.Script = () =>
        {
            var c = _keys;
            var next = game.View + (_look - game.View) * 0.2f;
            (c.Yaw, c.Pitch) = (next.X, next.Y);
            return c;
        };
        var args = OS.GetCmdlineUserArgs();
        int guns = Array.IndexOf(args, "--guns"), rest = Array.IndexOf(args, "--rest");
        try { if (guns >= 0) await Guns(args.ElementAtOrDefault(guns + 1) != "made"); else if (rest >= 0) await Rest(args.ElementAtOrDefault(rest + 1) != "made"); else await Run(); if (check) await Crowd(); }
        catch (Exception e) { GD.PrintErr(e); _failed++; }
        _other?.Dispose();
        if (check) GD.Print(_failed == 0 ? "SOUNDCHECK PASSED" : $"SOUNDCHECK FAILED: {_failed}");
        GetTree().Leave(_failed == 0 ? 0 : 1);
    }

    public override void _PhysicsProcess(double delta) => _other?.Tick(game.Now, (float)delta);

    SignalAwaiter Tick() => ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

    async Task Do(float seconds, Command keys)
    {
        _keys = keys;
        for (int i = 0; i < seconds * 60; i++) await Tick();
    }

    void Cut(string caption, Vector3 at, float yaw = 0)
    {
        game.Caption = caption;
        (_keys, _look) = (default, new(yaw, 0));
        game.Teleport(at, yaw);
    }

    void Aim(Vector3 point)
    {
        var to = point - Movement.Eye(game.Player, game.Kit.Movement, game.View.X).G();
        _look = new(Mathf.Atan2(-to.X, -to.Z), Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
    }

    async Task Loadout(string id)
    {
        var life = game.Client!.Me!.Life;
        game.Client.Deploy("loadout." + id);
        for (int i = 0; i < 6000 && game.Client.Me.Life == life; i++) await Tick();
        await Tick();
    }

    /// <summary>In a check, the scene must have started all of these sounds.</summary>
    async Task Expect(string scene, params string[] names)
    {
        if (!check) return;
        List<string> Missing() => names.Where(n => n.Split('|').All(one => Sounds.Heard.GetValueOrDefault(one) == 0)).ToList();
        // A check runs faster than real time, but news of the other player still takes real time to arrive.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Missing().Count > 0 && clock.ElapsedMilliseconds < 1500) await Tick();
        var missing = Missing();
        Note(missing.Count == 0, $"{scene}{(missing.Count == 0 ? "" : ", but never heard: " + string.Join(", ", missing))}");
        Sounds.Heard.Clear();
    }

    void Note(bool ok, string what)
    {
        if (!check) return;
        GD.Print($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failed++;
    }

    async Task Single(int times, float gap, Command keys)
    {
        for (int i = 0; i < times; i++) { await Do(0.05f, keys with { Fire = true }); await Do(gap, keys); }
    }

    /// <summary>The same shots with either set of gun sounds.</summary>
    async Task Guns(bool recorded)
    {
        Sounds.Recorded = recorded;
        var set = recorded ? "RECORDED" : "MADE UP";
        var aim = new Command { Aim = true };
        foreach (var (loadout, what, burst) in new[] { ("rifleman", "carbine", 0.7f), ("marksman", "marksman rifle", 0f), ("pointman", "shotgun", 0f), ("raider", "submachine gun", 0.6f), ("gunner", "machine gun", 0.9f) })
        {
            await Loadout(loadout);
            Cut($"{set}: {what}", new(0, 0, 4));
            await Do(0.7f, aim);
            await Single(2, 0.6f, aim);
            if (burst > 0) await Do(burst, aim with { Fire = true });
            await Do(0.9f, aim);
        }
        await Loadout("rifleman");
        _other = new Sparring(game, "Sparring partner", "loadout.rifleman");
        for (int i = 0; i < 6000 && !_other.Alive; i++) await Tick();
        foreach (var metres in new[] { 10, 45, 98 })
        {
            Cut($"{set}: a carbine {metres} m away", new(32, 0, 0.8f));
            _other.Place(new(33.2f, 0, 0.8f - metres));
            _other.Keys = new() { Yaw = Mathf.Pi / 2, Aim = true };
            Aim(new(33.2f, 1.4f, 0.8f - metres));
            await Do(0.6f, default);
            for (int n = 0; n < 4; n++) { _other.Keys.Fire = n != 1; await Do(n == 3 ? 0.35f : n == 1 ? 0.55f : 0.05f, aim); }
            _other.Keys.Fire = false;
            await Do(1.2f, aim);
        }
    }

    /// <summary>The same steps, reloads, suppressed shots, impacts and blasts with either set of sounds.</summary>
    async Task Rest(bool recorded)
    {
        Sounds.Recorded = recorded;
        var set = recorded ? "RECORDED" : "MADE UP";
        var aim = new Command { Aim = true };
        Cut($"{set}: steps on concrete, then wood", new(-8, 0, 0.5f));
        await Do(0.3f, default);
        await Do(2.6f, new() { Forward = 1 });
        await Do(0.4f, default);
        await Loadout("quiet");
        Cut($"{set}: suppressed carbine and reload", new(0, 0, 4));
        await Do(0.7f, aim);
        await Single(3, 0.4f, aim);
        await Do(0.5f, aim with { Fire = true });
        await Do(0.6f, aim);
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.2f, default);
        Cut($"{set}: hits on plasterboard, timber, sandbags, steel and concrete", new(-37, 0, -5));
        foreach (var i in new[] { 0, 1, 3, 4, 5 })
        {
            Aim(new(-30 - i * 2.8f, 1.35f, -12));
            await Do(0.55f, aim);
            await Single(2, 0.3f, aim);
        }
        var frag = game.Client!.Rules!.Catalog.Grenades.Values.First(g => g.Blast is not null);
        foreach (var metres in new[] { 45f, 14f })
        {
            Cut($"{set}: a frag {metres} m away", new(0, 0, 4));
            await Do(0.5f, default);
            game.Thrown.Burst(frag, new(0.6f, 0.04f, 4 - metres), game.Now);
            await Do(2.4f, default);
        }
    }

    async Task Run()
    {
        var aim = new Command { Aim = true };
        Sounds.Heard.Clear();
        var silent = string.Join(", ", Sounds.Silent);
        Note(silent == "", silent == "" ? "every sound has a file" : $"no file for {silent}. Run: godot --headless --path game --import");

        // Your own weapons.
        await Loadout("rifleman");
        Cut("Your own carbine, single shots and a burst", new(0, 0, 4));
        await Do(0.8f, aim);
        await Single(3, 0.55f, aim);
        await Do(0.75f, aim with { Fire = true });
        await Do(1.6f, aim);
        await Expect("own rifle, echo and cases", "light_rifle_own", "tail_open", "casing", "raise", "impact_concrete");
        game.Caption = "Reload";
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.2f, default);
        await Expect("reload", "magout", "magin");

        await Loadout("marksman");
        Cut("Marksman rifle", new(0, 0, 4));
        await Do(0.8f, aim);
        await Single(3, 0.7f, aim);
        await Do(0.8f, aim);
        await Expect("own marksman rifle", "heavy_rifle_own");
        game.Caption = "Pistol";
        await Do(0.1f, new() { Weapon = 2 });
        await Do(1.1f, default);
        await Single(4, 0.28f, default);
        await Do(0.8f, default);
        await Expect("own pistol", "pistol_own", "draw");

        await Loadout("pointman");
        Cut("Shotgun", new(0, 0, 4));
        await Do(0.8f, aim);
        await Single(3, 0.6f, aim);
        await Do(0.7f, aim);
        await Expect("own shotgun", "shotgun_own");
        await Loadout("raider");
        Cut("Submachine gun", new(0, 0, 4));
        await Do(0.8f, aim);
        await Do(0.6f, aim with { Fire = true });
        await Do(0.8f, aim);
        await Expect("own submachine gun", "pistol_own");
        await Loadout("gunner");
        Cut("Machine gun", new(0, 0, 4));
        await Do(1f, aim);
        await Do(1.2f, aim with { Fire = true });
        await Do(1f, aim);
        await Expect("own machine gun", "light_rifle_own|heavy_rifle_own");

        await Loadout("quiet");
        Cut("Suppressed carbine", new(0, 0, 4));
        await Do(0.8f, aim);
        await Single(3, 0.4f, aim);
        await Do(0.6f, aim with { Fire = true });
        await Do(0.8f, aim);
        await Expect("own suppressed rifle", "light_rifle_quiet");
        Note(Sounds.Heard.GetValueOrDefault("light_rifle_own") == 0, "a suppressor replaces the loud shot");

        // Someone else, at growing distances.
        await Loadout("rifleman");
        _other = new Sparring(game, "Sparring partner", "loadout.rifleman");
        for (int i = 0; i < 6000 && !_other.Alive; i++) await Tick();
        foreach (var metres in new[] { 10, 45, 98 })
        {
            Cut(metres == 10 ? "Someone firing 10 m away" : $"{metres} m away: you see it before you hear it", new(32, 0, 0.8f));
            _other.Place(new(33.2f, 0, 0.8f - metres));
            _other.Keys = new() { Yaw = Mathf.Pi / 2, Aim = true };
            Aim(new(33.2f, 1.4f, 0.8f - metres));
            await Do(0.8f, default);
            for (int n = 0; n < 6; n++) { _other.Keys.Fire = n != 1 && n != 3; await Do(n == 5 ? 0.35f : n is 1 or 3 ? 0.55f : 0.05f, aim); }
            _other.Keys.Fire = false;
            await Do(1.3f, aim);
            await Expect($"a shot from {metres} m", "light_rifle_near", "light_rifle_far");
        }

        // Rounds going past: the shooter aims a little to one side.
        Cut("Rounds passing close: the crack comes first, then the shot", new(32, 0, 0.8f));
        _other.Place(new(32, 0, -70));
        await Do(0.6f, default);
        foreach (var side in new[] { -1.6f, 1.6f, -2.5f })
        {
            var to = new Vector3(32 + side, 1.75f, 0.8f) - new Vector3(32, 1.63f, -70);
            _other.Keys = new() { Aim = true, Yaw = Mathf.Atan2(-to.X, -to.Z), Pitch = Mathf.Atan2(to.Y + 0.03f, to.Z) };
            await Do(0.5f, default);
            for (int n = 0; n < 4; n++) { _other.Keys.Fire = true; await Do(0.05f, default); _other.Keys.Fire = false; await Do(0.16f, default); }
            await Do(0.7f, default);
        }
        await Expect("rounds passing close", "crack");
        Note(game.Client!.Me!.Health > 99, "the passing rounds missed");

        // Walls.
        Cut("The same shots from behind a wall", new(8, 0, -21.2f), Mathf.Pi);
        _other.Place(new(8, 0, -11));
        _other.Keys = new() { Yaw = -Mathf.Pi / 2, Aim = true };
        await Do(0.7f, default);
        for (int k = 0; k < 2; k++)
        {
            for (int n = 0; n < 4; n++) { _other.Keys.Fire = true; await Do(0.05f, default); _other.Keys.Fire = false; await Do(0.22f, default); }
            if (k == 1) break;
            game.Caption = "Stepping out from behind it";
            await Do(0.95f, new() { Right = -1 });
            await Do(0.3f, default);
        }
        await Do(0.8f, default);
        await Expect("shots around a wall", "light_rifle_near");

        // Feet.
        Cut("Footsteps: concrete, then wood", new(-8, 0, 0.5f));
        _other.Place(new(-30, 0, -60));
        _other.Keys = default;
        await Do(0.3f, default);
        await Do(2.6f, new() { Forward = 1 });
        await Do(0.5f, default);
        await Expect("own steps", "step_concrete", "step_wood");
        Cut("Someone running past", new(0, 0, 4));
        _other.Place(new(-9, 0, 1.5f));
        await Do(0.4f, default);
        _other.Keys = new() { Yaw = -Mathf.Pi / 2, Forward = 1, Sprint = true };
        await Do(3.2f, default);
        // Runs up and down in a check until the steps have arrived.
        for (int n = 0; check && n < 400 && !(Sounds.Heard.ContainsKey("step_concrete") && Sounds.Heard.ContainsKey("gear")); n++)
        {
            _other.Keys.Yaw = -_other.Keys.Yaw;
            await Do(2, default);
        }
        _other.Keys = default;
        await Expect("someone's steps", "step_concrete", "gear");

        // Over a low wall: a hand on top, gear, and two feet beyond it.
        Cut("Going over a low wall, then someone else doing it, then jumping", new(30, 0, 1));
        _other.Place(new(31.8f, 0, 1));
        await Do(0.4f, default);
        await Do(0.7f, new() { Forward = 1 });
        await Do(0.1f, new() { Forward = 1, Jump = true });
        await Do(1.3f, default);
        await Expect("going over a wall", "palm", "gear", "step_concrete");
        // News of the other player arrives in real time, so a check that runs fast may miss a short move. It goes again then, each time from the other side.
        bool Heard(params string[] names) => names.All(Sounds.Heard.ContainsKey);
        for (int n = 0; n == 0 || check && n < 20 && !Heard("palm", "gear", "step_concrete"); n++)
        {
            _other.Keys = new() { Forward = 1, Yaw = n % 2 == 0 ? 0 : Mathf.Pi };
            await Do(0.7f, default);
            _other.Keys.Jump = true;
            await Do(0.1f, default);
            _other.Keys = default;
            await Do(1.3f, default);
        }
        await Expect("someone going over a wall", "palm", "gear", "step_concrete");
        for (int n = 0; n == 0 || check && n < 20 && !Heard("step_concrete", "gear"); n++)
        {
            _other.Keys.Jump = true;
            await Do(0.1f, default);
            _other.Keys = default;
            await Do(1.2f, default);
        }
        await Expect("someone landing from a jump", "step_concrete", "gear");

        // What rounds hit.
        Cut("What rounds hit: plasterboard, timber, sandbags, steel, concrete", new(-37, 0, -5));
        foreach (var i in new[] { 0, 1, 3, 4, 5 })
        {
            Aim(new(-30 - i * 2.8f, 1.35f, -12));
            await Do(0.55f, aim);
            await Single(2, 0.3f, aim);
        }
        await Do(0.8f, aim);
        await Expect("walls of every material", "impact_plaster", "impact_wood", "impact_sand", "impact_steel", "impact_concrete");
        game.Caption = "Ricochets";
        // Whether a round whirrs away is chance, so a check keeps firing until one does.
        for (int n = 0; n < 4 || check && n < 20 && !Sounds.Heard.ContainsKey("ricochet"); n++) { Aim(new(-49.9f, 1.4f, -40 - n % 4)); await Do(0.25f, aim); await Single(1, 0.5f, aim); }
        await Expect("ricochets", "ricochet");

        // Grenades, drawn and heard but harmless.
        var frag = game.Client!.Rules!.Catalog.Grenades.Values.First(g => g.Blast is not null);
        var smoke = game.Client.Rules.Catalog.Grenades.Values.First(g => g.Smoke is not null);
        foreach (var (caption, metres) in new[] { ("A frag 45 m away", 45f), ("A frag 4 m away: your ears ring and everything goes dull", 4f) })
        {
            Cut(caption, new(0, 0, 4));
            await Do(0.6f, default);
            game.Thrown.Burst(frag, new(0.6f, 0.04f, 4 - metres), game.Now);
            await Do(0.9f, default);
            if (metres > 10) { await Do(1, default); Note(Sounds.Dull < 0.05f, "a distant blast leaves the ears alone"); continue; }
            Note(Sounds.Dull > 0.3f, $"a close blast dulls the ears ({Sounds.Dull:0.00})");
            for (int n = 0; n < 4; n++) { await Single(3, 0.06f, aim); await Do(0.7f, aim); }
        }
        await Expect("blasts", "blast_near", "blast_far", "ringing");
        await Do(1, default);
        Cut("Smoke", new(0, 0, 4));
        game.Thrown.Burst(smoke, new(1, 0.04f, -4), game.Now);
        await Do(2.5f, default);
        await Expect("smoke", "smoke_pop", "hiss");
    }

    /// <summary>Thirty-two people firing on automatic at once, which is more than ever happens in a round.</summary>
    async Task Crowd()
    {
        Cut("", new(0, 0, -40));
        await Do(0.5f, default);
        var kits = game.Client!.Rules!.Kits.Values.ToList();
        var clock = new System.Diagnostics.Stopwatch();
        int most = 0, shots = 0, before = Sounds.Dropped;
        double worst = 0;
        for (int tick = 0; tick < 240; tick++)
        {
            var from = clock.Elapsed.TotalMilliseconds;
            clock.Start();
            for (int who = 0; who < 32; who++)
                if ((tick + who) % 5 == 0)
                {
                    var angle = who * Mathf.Tau / 32;
                    Sounds.FiredBy(300 + who, kits[who % kits.Count], new(Mathf.Cos(angle) * (6 + who), 1.4f, -40 + Mathf.Sin(angle) * (6 + who)));
                    shots++;
                }
            clock.Stop();
            worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - from);
            most = Math.Max(most, Sounds.Playing);
            await Tick();
        }
        var each = clock.Elapsed.TotalMilliseconds / 240;
        Note(most <= 48, $"32 people firing: {shots} shots in 4 s, at most {most} voices, {Sounds.Dropped - before} left out");
        Note(each < 2, $"32 people firing cost {each:0.00} ms a tick on average, {worst:0.0} ms at worst");
    }
}
