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
        var folder = ProjectSettings.GlobalizePath("res://../shots");
        Directory.CreateDirectory(folder);
        GetViewport().GetTexture().GetImage().SavePng($"{folder}/0_menu.png");
        GetTree().Quit();
    }
}

/// <summary>A second player with its own network connection, run by a script. Everything it does goes through the server.</summary>
public sealed class Sparring : IDisposable
{
    readonly GameClient _client = new();
    readonly Main _game;
    readonly List<(Round Round, byte Me)> _rounds = [];
    PlayerState _player;
    GunState _gun;

    public Command Keys;
    /// <summary>Aim at the other player's chest, as seen on this player's own screen.</summary>
    public bool AimAtPlayer;
    public bool Alive => _client.Me is { Alive: true };
    public Vector3 Position => _player.Position.G();
    public GunState Gun => _gun;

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
        _gun = GunState.Fresh(Kit.Weapon);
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
        var result = Sim.Gun.Step(ref _gun, Keys, _player, Kit, _game.World, dt);
        if (result.Fired)
        {
            var from = Movement.Eye(_player, Kit.Movement, Keys.Yaw);
            _rounds.Add((new Round(from, result.Direction, Kit), _client.Me!.Id));
            _client.SendShot(from, result.Direction, now);
        }
        _client.SendPose(Pose.Of(_player, _gun, Keys.Yaw, Keys.Pitch), now);
        var bodies = _client.Players.Values.Where(p => p != _client.Me && p.Alive && p.Track.Ready)
            .Select(p => new Body(p.Id, p.Track.At(now), _client.Rules!.KitOrFirst(p.Loadout))).ToList();
        foreach (var (round, _) in _rounds)
            round.Step(_game.World, _client.Rules!, bodies, 9.81f, dt, null, b => _client.SendHit((byte)b.Id, _client.Players[(byte)b.Id].Life, b.Zone, b.Speed));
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
        catch (Exception e) { GD.PrintErr(e); GetTree().Quit(1); return; }
        _other?.Dispose();
        GetTree().Quit();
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
        if (!OS.GetCmdlineUserArgs().Contains("--second-half")) await Range();
        if (!OS.GetCmdlineUserArgs().Contains("--first-half")) await Fight();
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
        _other = new Sparring(game, "Sparring partner", "loadout.scout");
        for (int i = 0; i < 300 && !_other.Alive; i++) await Tick();
        await Loadout("loadout.rifleman");
        var them = game.Client!.Players.Values.First(p => p.Name == "Sparring partner");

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
        for (int i = 0; i < 40 && game.Client.Me!.Alive; i++)
        {
            _other.Keys.Fire = true;
            await Do(0.05f, new() { Right = i / 5 % 2 == 0 ? 1 : -1 });
            _other.Keys.Fire = false;
            await Do(0.12f, _keys);
        }
        _other.Keys.Fire = false;
        GD.Print($"Duel: partner deaths {them.Deaths}, player deaths {game.Client.Me!.Deaths}");
        _follow = null;
        await Do(1, default);
        for (int i = 0; i < 300 && !game.Playing; i++) await Tick();
        game.Caption = "Back in after three seconds";
        await Do(1.5f, default);
    }
}
