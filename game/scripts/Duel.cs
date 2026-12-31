using Godot;
using Resurgency.Net;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>Saves a picture of the menu.</summary>
public partial class MenuShot : Node
{
    public override async void _Ready()
    {
        for (int i = 0; i < 5; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var folder = OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("res://../shots") : Path.Combine(Main.ConfigFolder, "../shots");
        Directory.CreateDirectory(folder);
        GetViewport().GetTexture().GetImage().SavePng($"{folder}/0_menu.png");
        GetTree().Leave();
    }
}

/// <summary>A second player with its own network connection, run by a script. Everything it does goes through the server.</summary>
public sealed class Sparring : IDisposable
{
    readonly GameClient _client = new();
    readonly Main _game;
    readonly List<(Round Round, byte Me)> _rounds = [];
    PlayerState _player;
    Arms _arms;
    readonly Walker _walker = new();

    public Command Keys;
    /// <summary>Aim at the other player's chest, as seen on this player's own screen.</summary>
    public bool AimAtPlayer;
    public bool Alive => _client.Me is { Alive: true };
    public Vector3 Position => _player.Position.G();
    public GunState Gun => _arms.InHand;

    public Sparring(Main game, string name, string loadout)
    {
        _game = game;
        _client.Spawned += (p, at) => { if (p == _client.Me) Place(at.Position.G()); };
        _client.Connect("127.0.0.1", game.Server!.Port, name, "", loadout);
    }

    Kit Kit => _client.Rules!.KitOrFirst(_client.Me!.Loadout);

    public void Place(Vector3 at, Stance stance = Stance.Stand)
    {
        _player = PlayerState.Spawn(at.N(), Kit.Movement);
        if (stance == Stance.Crouch) _player.Height = Kit.Movement.CrouchHeight;
        _arms = Arms.Fresh(Kit);
    }

    public void Tick(double now, float dt)
    {
        _client.Poll(now);
        if (!_client.Joined || !Alive) return;
        var target = _client.Players.Values.FirstOrDefault(p => p != _client.Me && p.Id < 200 && p.Alive && p.Track.Ready);
        if (AimAtPlayer && target is not null)
        {
            var to = Hitbox.Parts(target.Track.At(now), Kit.Movement)[1].Centre.G() - Movement.Eye(_player, Kit.Movement, Keys.Yaw).G();
            (Keys.Yaw, Keys.Pitch) = (Mathf.Atan2(-to.X, -to.Z), Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
        }
        Movement.Step(ref _player, Keys, Kit.Movement, Kit.CarriedKg, _game.World, dt);
        var result = Arms.Step(ref _arms, Keys, _player, Kit, _game.World, dt);
        if (result.Fired)
        {
            var from = Movement.Eye(_player, Kit.Movement, Keys.Yaw);
            foreach (var r in Round.Shot(from, result.Direction, Kit.Held(_arms.Held))) _rounds.Add((r, _client.Me!.Id));
            _client.SendShot(_arms.Held, from, result.Direction, now);
        }
        var pose = Pose.Of(_player, _arms, Keys.Yaw, Keys.Pitch);
        _walker.Step(ref pose, _player.Wish, Kit.Movement, dt);
        _client.SendPose(pose, now);
        var bodies = _client.Players.Values.Where(p => p != _client.Me && p.Alive && p.Track.Ready)
            .Select(p => new Body(p.Id, p.Track.At(now), _client.Rules!.KitOrFirst(p.Loadout))).ToList();
        foreach (var (round, _) in _rounds)
            round.Step(_game.World, _client.Rules!, bodies, 9.81f, dt, null, b => _client.SendHit((byte)b.Id, _client.Players[(byte)b.Id].Life, b.Zone, b.Speed, round.Kit.Weapon.Sidearm ? 1 : 0));
        _rounds.RemoveAll(r => r.Round.Done);
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>
/// A scripted tour of the online and gunplay features, for recording.
/// Run: godot --path game --fixed-fps 60 --write-movie out.avi -- --duel
/// </summary>
public partial class Duel(Main game) : Node
{
    Vector2 _look;
    Func<Vector3>? _follow;
    Command _keys;
    Sparring? _other;

    public override async void _Ready()
    {
        for (int i = 0; i < 300 && !game.Playing; i++) await Tick();
        game.ShowForShot(false);
        game.Script = Steer;
        try { await Run(); }
        catch (Exception e) { GD.PrintErr(e); GetTree().Leave(1); return; }
        _other?.Dispose();
        GetTree().Leave();
    }

    public override void _PhysicsProcess(double delta) => _other?.Tick(game.Now, (float)delta);

    SignalAwaiter Tick() => ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

    Command Steer()
    {
        if (_follow is not null) Aim(_follow());
        var c = _keys;
        var now = game.View;
        var next = now + (_look - now) * (_follow is null ? 0.13f : 0.45f);
        (c.Yaw, c.Pitch) = (next.X, next.Y);
        return c;
    }

    void Aim(Vector3 point)
    {
        var to = point - Movement.Eye(game.Player, game.Kit.Movement, game.View.X).G();
        _look = new(Mathf.Atan2(-to.X, -to.Z), Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
    }

    void Cut(string caption, Vector3 at, float yaw = 0)
    {
        game.Caption = caption;
        (_keys, _look, _follow) = (default, new(yaw, 0), null);
        game.Teleport(at, yaw);
    }

    async Task Do(float seconds, Command keys)
    {
        _keys = keys;
        for (int i = 0; i < seconds * 60; i++) await Tick();
    }

    async Task Loadout(string id)
    {
        var life = game.Client!.Me!.Life;
        game.Client.Deploy(id);
        for (int i = 0; i < 120 && game.Client.Me.Life == life; i++) await Tick();
        await Tick();
    }

    Vector3 _seen;

    /// <summary>Middle of the figure on screen, or where it last was while it is respawning.</summary>
    Vector3 Chest(Net.Peer p) => !p.Track.Ready ? _seen : _seen = Hitbox.Parts(p.Track.At(game.Now), game.Kit.Movement)[1].Centre.G();

    async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        var part = Array.IndexOf(args, "--part") is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : "all";
        if (part is "self" or "all") await OwnHands();
        if (part is "others" or "all") await OthersMoving();
        if (part is "trails" or "all") await BulletTrails();
        if (part is "range") await Range();
        if (part is "fight" or "all") await Fight();
        if (part is "loadouts") await Loadouts();
        if (part is "grenades") await Grenades();
        if (part is "weapons") await Weapons();
        if (part is "misses") await Misses();
    }

    /// <summary>First-person animation: carrying, running, aiming, stances, lean and both reloads.</summary>
    async Task OwnHands()
    {
        Command walk = new() { Forward = 1 }, run = new() { Forward = 1, Sprint = true }, aim = new() { Aim = true };
        Cut("Walk, sprint, then straight to the sights", new(0, 0, 9));
        await Do(1.4f, walk);
        await Do(2.2f, run);
        await Do(0.8f, aim with { Forward = 1 });
        for (int n = 0; n < 3; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.3f, aim); }
        await Do(0.4f, default);
        Cut("Crouch, prone, stand, jump and land", new(0, 0, 6));
        await Do(0.3f, default);
        await Do(0.7f, new() { Stance = Stance.Crouch });
        await Do(1.0f, new() { Stance = Stance.Prone });
        await Do(1.2f, default);
        await Do(0.05f, new() { Jump = true });
        await Do(1.1f, default);
        Cut("Lean, at the hip and aimed", new(0, 0, 6));
        await Do(0.3f, default);
        await Do(0.7f, new() { Lean = -1 });
        await Do(0.8f, new() { Lean = 1 });
        await Do(0.8f, aim with { Lean = 1 });
        await Do(0.7f, aim with { Lean = -1 });
        await Do(0.4f, default);
        Cut("Firing from the hip, then reloading with rounds left", new(0, 0, 6));
        await Do(0.4f, default);
        await Do(0.75f, new() { Fire = true });
        await Do(0.4f, default);
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.4f, default);
        Cut("Emptying it, then a reload with the bolt", new(0, 0, 6));
        await Do(0.4f, aim);
        await Do(2.7f, aim with { Fire = true });
        await Do(0.3f, default);
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.4f, default);
    }

    async Task<Net.Peer> Partner(string loadout)
    {
        _other ??= new Sparring(game, "Sparring partner", loadout);
        for (int i = 0; i < 300 && !(_other.Alive && game.Client!.Players.Values.Any(p => p.Name == "Sparring partner" && p.Track.Ready)); i++) await Tick();
        return game.Client!.Players.Values.First(p => p.Name == "Sparring partner");
    }

    /// <summary>The other player up close, doing everything a player can do.</summary>
    async Task OthersMoving()
    {
        var them = await Partner("loadout.rifleman");
        float left = Mathf.Pi / 2, right = -Mathf.Pi / 2;
        Vector3 Waist() { var c = Chest(them); return c with { Y = game.Player.Position.Y + (c.Y - game.Player.Position.Y) * 0.72f }; }
        Cut("Another player: walking, running", new(0, 0, 1));
        _other!.Place(new(-4.5f, 0, -3.6f));
        _other.Keys = new() { Yaw = right, Forward = 1 };
        _follow = Waist;
        await Do(2.0f, default);
        _other.Keys = new() { Yaw = left, Forward = 1, Sprint = true };
        await Do(1.7f, default);
        game.Caption = "Aiming, firing, reloading";
        _other.Place(new(0.2f, 0, -2.4f));
        _other.Keys = new() { Yaw = left - 0.5f };
        await Do(0.4f, default);
        _other.Keys.Aim = true;
        await Do(0.6f, default);
        for (int n = 0; n < 4; n++) { _other.Keys.Fire = true; await Do(0.05f, default); _other.Keys.Fire = false; await Do(0.2f, default); }
        _other.Keys.Aim = false;
        await Do(0.2f, default);
        _other.Keys.Reload = true;
        await Do(0.05f, default);
        _other.Keys.Reload = false;
        await Do(game.Kit.Weapon.ReloadTimeS + 0.2f, default);
        game.Caption = "Crouching, crawling, leaning, jumping";
        _other.Keys = new() { Yaw = right + 0.3f, Stance = Stance.Crouch };
        await Do(0.5f, default);
        _other.Keys.Forward = 1;
        await Do(0.9f, default);
        _other.Keys = new() { Yaw = left, Stance = Stance.Prone };
        await Do(0.9f, default);
        _other.Keys.Forward = 1;
        await Do(1.8f, default);
        _other.Keys = new() { Yaw = Mathf.Pi };
        await Do(1.0f, default);
        _other.Keys.Lean = 1;
        await Do(0.5f, default);
        _other.Keys.Lean = -1;
        await Do(0.6f, default);
        _other.Keys = new() { Yaw = Mathf.Pi, Jump = true };
        await Do(0.05f, default);
        _other.Keys.Jump = false;
        await Do(0.9f, default);
        game.Caption = "Hit while running";
        _other.Place(new(-7, 0, -5.5f));
        _other.Keys = new() { Yaw = right, Forward = 1, Sprint = true };
        _follow = () => Chest(them) + them.Track.Latest.Velocity.G() * 0.03f;
        var aim = new Command { Aim = true };
        await Do(0.9f, aim);
        for (int n = 0; n < 10 && them.Alive; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.1f, aim); }
        _follow = Waist;
        await Do(1.8f, default);
        GD.Print($"Others: partner deaths {them.Deaths}");
    }

    /// <summary>The testing view that draws each round's real path.</summary>
    async Task BulletTrails()
    {
        var aim = new Command { Aim = true };
        await Loadout("loadout.rifleman");
        game.DrawTrails = true;
        Cut("Bullet trails (F2): green is full speed, red is nearly spent", new(-37, 0, -3));
        await Do(0.4f, default);
        for (int i = 0; i < 6; i++)
        {
            Aim(new(-30 - i * 2.8f, 1.35f, -12));
            await Do(0.45f, aim);
            await Do(0.05f, aim with { Fire = true });
        }
        await Do(0.4f, default);
        Cut("The same rounds from the side: what each wall takes away", new(-25, 0, -14.5f), 1.75f);
        await Do(2.8f, new() { });
        await Loadout("loadout.quiet");
        Cut("Slow subsonic rounds drop", new(32, 0, 0.5f));
        Aim(new(32, 1.7f, -70));
        await Do(0.6f, aim);
        for (int n = 0; n < 4; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.25f, aim); }
        Cut("Slow subsonic rounds drop: white is where the sights pointed", new(28.5f, 0, -58), -0.75f);
        await Do(2.2f, default);
        GD.Print($"Trails drawn: {game.TrailCount}");
        await Loadout("loadout.breacher");
        Cut("Pink marks a hit that got through, blue one that armor stopped", new(43, 0, -7));
        await Do(0.3f, default);
        foreach (var dummy in game.Client!.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id))
        {
            Aim(Chest(dummy));
            await Do(0.4f, aim);
            await Do(0.05f, aim with { Fire = true });
            await Do(0.15f, aim);
        }
        await Loadout("loadout.rifleman");
        Cut("Pink marks a hit that got through, blue one that armor stopped", new(43, 0, -7));
        foreach (var dummy in game.Client.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id))
        {
            Aim(Chest(dummy) + new Vector3(0.05f, 0.06f, 0));
            await Do(0.4f, aim);
            await Do(0.05f, aim with { Fire = true });
            await Do(0.15f, aim);
        }
        Cut("Pink marks a hit that got through, blue one that armor stopped", new(49.5f, 0, -12.5f), 1.1f);
        await Do(2, default);
        game.DrawTrails = false;
    }

    /// <summary>Building a kit on the loadout screen, then using it.</summary>
    async Task Loadouts()
    {
        var aim = new Command { Aim = true };
        var screen = game.Menu.Loadouts;
        async Task Wait(float seconds) { for (int i = 0; i < seconds * 60; i++) await Tick(); }
        GunChoice Gun(string weapon, string ammo, params string[] parts) =>
            new() { Weapon = "weapon." + weapon, Ammo = "ammo." + ammo, Attachments = [.. parts.Select(p => "attachment." + p)] };

        game.Caption = "";
        await Loadout("loadout.rifleman");
        game.Menu.Open(true);
        screen.Take("loadout.rifleman");
        await Wait(1.8f);
        var kit = screen.Current!;
        screen.Change(kit = kit with { Primary = Gun("harrow_carbine", "light_rifle_ball", "dot_sight") });
        await Wait(1.2f);
        screen.Change(kit = kit with { Primary = Gun("harrow_carbine", "light_rifle_ball", "dot_sight", "extended_magazine_light") });
        await Wait(1.2f);
        screen.Change(kit = kit with { Primary = Gun("harrow_carbine", "light_rifle_ap", "dot_sight", "extended_magazine_light", "foregrip") });
        await Wait(1.2f);
        screen.Change(kit = kit with { Armor = "armor.heavy_plate" });
        await Wait(2.2f);
        screen.Change(kit = kit with { Armor = "armor.soft" });
        await Wait(1.6f);
        game.Menu.Visible = false;
        await Loadout(kit.ToString());

        Cut("The kit in hand: dot sight, foregrip, 45 rounds", new(0, 0, 6));
        await Do(0.9f, default);
        Aim(new(0.5f, 1.4f, -20));
        await Do(1.0f, aim);
        for (int n = 0; n < 4; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.2f, aim); }
        await Do(0.5f, default);
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.3f, default);

        Cut("Switching to the sidearm and back", new(43, 0, -8));
        await Do(0.5f, default);
        await Do(0.05f, new() { Fire = true });
        await Do(0.4f, default);
        await Do(0.05f, new() { Weapon = 2 });
        await Do(0.9f, default);
        var bare = game.Client!.Players.Values.First(p => p.Id == 200);
        Aim(Chest(bare));
        await Do(0.6f, aim);
        for (int n = 0; n < 6 && bare.Alive; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.28f, aim); }
        await Do(0.4f, default);
        await Do(0.05f, new() { Reload = true });
        await Do(game.Kit.Weapon.ReloadTimeS + 0.2f, default);
        await Do(0.05f, new() { Weapon = 1 });
        await Do(1.2f, default);
        GD.Print($"Loadouts: bare dummy {(bare.Alive ? "standing" : "down")}, sidearm used, holding {game.Kit.Weapon.Name}");

        await Loadout("loadout.rifleman");
        Cut("Armor by body part: none, light, medium, heavy", new(43, 0, -10.6f));
        await Do(2.6f, new() { Weapon = 2 });
        game.Caption = "A pistol to the head: helmets stop it (o)";
        foreach (var dummy in game.Client!.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id))
        {
            Aim(Hitbox.Parts(dummy.Track.At(game.Now), game.Kit.Movement)[0].Centre.G());
            await Do(0.7f, aim);
            await Do(0.05f, aim with { Fire = true });
            await Do(0.45f, aim);
            GD.Print($"Loadouts: pistol to the head, {dummy.Name}: {dummy.Health:0} health left");
        }

        await Loadout("loadout.marksman");
        Cut("A second caliber: marksman rifle with a 3x scope", new(32, 0, 0.5f));
        await Do(0.9f, default);
        Aim(new(32, 1.35f, -40));
        await Do(1.3f, aim);
        for (int n = 0; n < 3; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.6f, aim); }
        await Do(0.4f, default);

        var them = await Partner("loadout.scout");
        Cut("How others see it", new(0, 0, 1));
        _other!.Place(new(0.2f, 0, -2.2f));
        _other.Keys = new() { Yaw = Mathf.Pi / 2 - 0.5f };
        _follow = () => Chest(them) - new Vector3(0, 0.25f, 0);
        await Do(0.8f, default);
        _other.Keys.Weapon = 2;
        await Do(1.0f, default);
        _other.Keys.Aim = true;
        await Do(0.6f, default);
        for (int n = 0; n < 3; n++) { _other.Keys.Fire = true; await Do(0.05f, default); _other.Keys.Fire = false; await Do(0.25f, default); }
        _other.Keys.Aim = false;
        _other.Keys.Reload = true;
        await Do(0.05f, default);
        _other.Keys.Reload = false;
        await Do(2.1f, default);
        _other.Keys.Weapon = 1;
        await Do(1.0f, default);
    }

    /// <summary>Frags and smoke against the practice dummies.</summary>
    async Task Grenades()
    {
        await Loadout("loadout.breacher");
        var lane = game.Client!.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id).ToList();
        Cut("Hold G to ready a frag, let go to throw", new(46, 0, 3));
        Aim(new(46, 0.6f, -14));
        await Do(1.0f, default);
        await Do(1.0f, new() { Grenade = game.Carrying(true) });
        await Do(4.6f, default);
        GD.Print("Grenades: frag at the armor lane, " + string.Join(", ", lane.Select(p => $"{p.Name} {(p.Alive ? $"{p.Health:0}" : "down")}")));

        await Loadout("loadout.breacher");
        Cut("With aim held it is a short toss, here over a wall", new(-37, 0, -8));
        Aim(new(-37, 3.0f, -14));
        await Do(0.8f, default);
        var aim = new Command { Aim = true };
        await Do(0.9f, aim with { Grenade = game.Carrying(true) });
        await Do(0.1f, aim);
        await Do(4.0f, default);

        await Loadout("loadout.quiet");
        Cut("F throws smoke", new(46, 0, 5));
        Aim(new(46, 0.2f, -9));
        await Do(0.8f, default);
        await Do(0.9f, new() { Grenade = game.Carrying(false) });
        await Do(5.5f, default);
        game.Caption = "Nobody sees through it, bots included, but rounds pass";
        await Do(2.0f, new() { Forward = 1 });
        await Do(1.6f, new() { Forward = 1, Sprint = true });
        await Do(1.5f, default);
        GD.Print($"Grenades: {game.Thrown.Bursts} went off, smoke clouds {game.Thrown.Smoke.Clouds.Count}");
    }

    /// <summary>Each of the newer weapons: raised, fired and reloaded, at the armor lane.</summary>
    async Task Weapons()
    {
        var done = new Dictionary<string, float>();
        game.Client!.Damaged += d => done[d.Victim.Name] = done.GetValueOrDefault(d.Victim.Name) + d.Amount;
        async Task Try(string kit, string caption, float from, int shots, float hold, float pause)
        {
            await Loadout(kit);
            var lane = game.Client!.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id).ToList();
            for (int i = 0; i < 400 && lane.Any(p => !p.Alive); i++) await Tick();
            Cut(caption, new(46, 0, from));
            done.Clear();
            await Do(1.0f, default);
            var aim = new Command { Aim = true };
            foreach (var p in lane.Take(3))
            {
                Aim(p.Track.At(game.Now).Position.G() + new Vector3(0, 1.25f, 0));
                await Do(0.8f, aim);
                for (int n = 0; n < shots && p.Alive; n++) { await Do(hold, aim with { Fire = true }); await Do(pause, aim); }
            }
            GD.Print($"Weapons: {game.Kit.Weapon.Name} at {from + 14:0} m: " + string.Join(", ", done.Select(d => $"{d.Key} {d.Value:0}")));
            await Do(0.2f, new() { Reload = true });
            await Do(Mathf.Min(3, game.Kit.Weapon.ReloadTimeS) - 0.2f, default);
        }
        await Try("loadout.pointman", "Shotgun: nine pellets a shot", -8, 3, 0.05f, 0.4f);
        await Try("loadout.raider", "Submachine gun: fast, light, beaten by plates", 0, 3, 0.45f, 0.25f);
        await Try("loadout.gunner", "Machine gun: a hundred rounds, slow to raise", 6, 2, 0.9f, 0.3f);
        await Try("my:weapon.brack_rifle,ammo.heavy_rifle_ball,attachment.scope_3x;weapon.wren_pistol,ammo.pistol_ball;armor.plate;", "Battle rifle: heavy rounds that go through plates", 10, 3, 0.15f, 0.35f);
    }

    /// <summary>Being shot at: rounds that pass close by, and what they do to aim.</summary>
    async Task Misses()
    {
        var them = await Partner("loadout.rifleman");
        await Loadout("loadout.rifleman");
        var aim = new Command { Aim = true };
        Cut("Aiming in peace", new(0, 0, 0));
        _other!.Place(new(1.5f, 0, -24));
        Aim(new(1.5f, 1.4f, -24));
        await Do(2.5f, aim);
        game.Caption = "Rounds going past: sway, slower aim, dark edges";
        // They aim beside the head, so everything misses.
        var from = new Vector3(1.5f, 1.65f, -24);
        async Task Burst(int rounds, Vector3 at)
        {
            var to = at - from;
            _other.Keys = new() { Aim = true, Yaw = Mathf.Atan2(-to.X, -to.Z), Pitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()) };
            await Do(0.5f, aim);
            for (int n = 0; n < rounds; n++) { _other.Keys.Fire = true; await Do(0.05f, aim); _other.Keys.Fire = false; await Do(0.1f, aim); }
        }
        await Burst(5, new(0.75f, 1.75f, 0));
        GD.Print($"Misses: {game.Shaken:0.00} shaken after 5");
        await Do(0.4f, aim);
        await Burst(8, new(-0.8f, 1.8f, 0));
        GD.Print($"Misses: {game.Shaken:0.00} shaken after 13, health {game.Client!.Me!.Health:0}");
        game.Caption = "It settles once the firing stops";
        await Do(4.0f, aim);
        GD.Print($"Misses: {game.Shaken:0.00} after four quiet seconds");
        _other.Keys = default;
        await Do(0.5f, default);
    }

    async Task Range()
    {
        var aim = new Command { Aim = true };
        Cut("Cover: ball rounds against each material", new(-37, 0, -3));
        await Do(0.8f, default);
        for (int i = 0; i < 6; i++)
        {
            Aim(new(-30 - i * 2.8f, 1.35f, -12));
            await Do(i == 0 ? 1 : 0.7f, aim);
            await Do(0.05f, aim with { Fire = true });
            await Do(0.4f, aim);
        }

        foreach (var (id, caption) in new[] { ("loadout.scout", "Hollow-point: deadly bare, stopped by armor (o)"), ("loadout.breacher", "Armor-piercing: gets through plates, but wounds less") })
        {
            await Loadout(id);
            Cut(caption, new(43, 0, -5));
            await Do(0.4f, default);
            foreach (var dummy in game.Client!.Players.Values.Where(p => p.Id is >= 200 and < 204).OrderBy(p => p.Id))
            {
                Aim(Chest(dummy) + new Vector3(0, 0.04f, 0));
                await Do(0.7f, aim);
                for (int n = 0; n < (id == "loadout.scout" ? 2 : 9) && dummy.Alive; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.22f, aim); }
                GD.Print($"{id} against {dummy.Name}: {(dummy.Alive ? "standing" : "down")}");
            }
        }

    }

    async Task Fight()
    {
        var aim = new Command { Aim = true };
        var them = await Partner("loadout.scout");
        await Loadout("loadout.rifleman");
        if (_other is null) return;

        Cut("A second player, connected through the server", new(0, 0, -4));
        _other.Place(new(-6, 0, -18));
        _other.Keys = new() { Yaw = -Mathf.Pi / 2, Forward = 1 };
        _follow = () => Chest(them);
        await Do(1.2f, default);
        _other.Keys.Sprint = true;
        await Do(0.9f, default);
        _other.Keys = new() { Yaw = Mathf.Pi, Stance = Stance.Crouch };
        await Do(0.8f, default);
        _other.Keys.Stance = Stance.Prone;
        await Do(1.3f, default);
        _other.Keys = new() { Yaw = Mathf.Pi };
        await Do(0.9f, default);
        _other.Keys = new() { Yaw = Mathf.Pi, Lean = 1 };
        await Do(0.5f, default);
        _other.Keys.Lean = -1;
        await Do(0.7f, default);

        game.Caption = "Hits, armor and health are shared";
        _other.Keys = new() { Yaw = Mathf.Pi / 2, Forward = 1 };
        _follow = () => Chest(them) + them.Track.Latest.Velocity.G() * 0.06f;
        await Do(0.8f, aim);
        for (int n = 0; n < 8 && them.Alive; n++) { await Do(0.05f, aim with { Fire = true }); await Do(0.25f, aim); }
        await Do(1.2f, default);

        for (int i = 0; i < 400 && !them.Alive; i++) await Tick();
        Cut("And they can shoot back", new(0, 0, -4));
        _other.Place(new(3, 0, -16));
        _other.Keys = new() { Yaw = Mathf.Pi };
        _follow = () => Chest(them);
        await Do(0.8f, default);
        _other.AimAtPlayer = true;
        _other.Keys.Aim = true;
        await Do(0.6f, default);
        for (int i = 0; i < 40 && game.Client!.Me!.Alive; i++)
        {
            _other.Keys.Fire = true;
            await Do(0.05f, new() { Right = i / 5 % 2 == 0 ? 1 : -1 });
            _other.Keys.Fire = false;
            await Do(0.12f, _keys);
        }
        _other.Keys.Fire = false;
        GD.Print($"Duel: partner deaths {them.Deaths}, player deaths {game.Client!.Me!.Deaths}");
        _follow = null;
        await Do(1, default);
        for (int i = 0; i < 300 && !game.Playing; i++) await Tick();
        game.Caption = "Back in after three seconds";
        await Do(1.5f, default);
    }
}
