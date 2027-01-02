using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Plays a co-op round by itself, for recording and for checking that a round can be finished:
/// godot --path game -- --assault --match depot [--seconds 90] [--overhead] [--chase] [--then market]
/// With --chase the camera goes along with one person after another, to see how everyone moves in a real fight.
/// With --then it votes for that match when the round ends, and plays on. The local player is steered by the same bot code, so it gets shot, takes cover and reloads like anyone else.
/// </summary>
public partial class CoOp(Main game) : Node
{
    readonly Random _random = new(11);
    Bot? _brain;
    BoxWorld? _world;
    NavGrid? _nav;
    int _life = -1, _ticks, _most = 60 * 60 * 10, _taken;
    Phase _end;
    bool _heard;
    int _voteAt = -1;
    string _next = "";
    string _then = "", _playing = "";
    int _smokes, _threw, _caught;
    float _hurt, _shaken;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--seconds") is >= 0 and var i && i + 1 < args.Length) _most = int.Parse(args[i + 1]) * 60;
        if (Array.IndexOf(args, "--then") is >= 0 and var t && t + 1 < args.Length) _then = "match." + args[t + 1];
        game.Script = () => new();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (game.Kit is null || game.Client is not { Joined: true, Me: { } me } client || !client.Rules!.Match.HasRounds) return;
        if (_ticks == 0) { client.ThrowSeen += t => { if (t.From >= 100 && client.Rules.Catalog.Grenades[t.Id].Smoke is not null) _smokes++; else _threw++; }; client.Damaged += d => { if (d.Blast && d.Victim == client.Me) { _caught++; _hurt += d.Amount; } }; }
        if (_ticks == 0) game.Client.RoundChanged += (a, b) => { _taken = Math.Max(_taken, b.Point); if (b.Phase is Phase.Won or Phase.Lost && a.Phase == Phase.Live && _then != "") { GD.Print($"COOP {b.Phase.ToString().ToLowerInvariant()} {client.Rules.MatchId}, voting for {_then}"); _voteAt = _ticks + 300; _taken = 0; _next = _then; _then = ""; } else if (b.Phase is Phase.Won or Phase.Lost && a.Phase == Phase.Live && _end == Phase.None) { _end = b.Phase; _most = Math.Min(_most, _ticks + 240); } };
        if (_ticks++ > _most) { Finish(client); return; }
        if (_ticks == 2 && OS.GetCmdlineUserArgs().Contains("--overhead")) game.LookDown(true);
        if (_ticks == _voteAt) client.Vote(_next);
        if (OS.GetCmdlineUserArgs().Contains("--chase")) Chase(client);
        if (_playing != client.Rules.MatchId) { (_playing, _world, _nav, _brain, _life) = (client.Rules.MatchId, null, null, null, -1); game.Script = () => new() { Yaw = game.View.X }; }
        _world ??= client.Rules.Map!.World();
        _nav ??= new NavGrid(_world, client.Rules.Map!, game.Kit.Movement);
        if (!me.Alive || client.Round.Phase == Phase.Ready) return;
        if (_life != me.Life)
        {
            _life = me.Life;
            // A little sharper than the bots it faces, being alone.
            _brain = new Bot(client.Rules.Store.Build<BotStats>("bot.partner"), _nav, _world, _random, game.Thrown.Smoke);
            _brain.Spawn(game.Player.Position, game.View.X, game.Now);
            game.Script = () => Steer();
            if (_heard) return;
            _heard = true;
            client.Damaged += news => { if (news.Victim == client.Me && news.From is { } by) _brain?.Hurt(by.Id, by.Track.Ready ? by.Track.At(game.Now).Position + new System.Numerics.Vector3(0, 1.3f, 0) : default, news.Victim.Health); };
        }
    }

    Commander? _orders;
    int _side, _last;

    /// <summary>The point to go for: the one in play, or in a skirmish the one a group of bots here would choose.</summary>
    PointStats Goal(Net.GameClient client)
    {
        var points = client.Rules!.Match.Points;
        if (client.Round.Skirmish is not { } s) return points[Math.Min(client.Round.Point, points.Length - 1)];
        if (_orders is null || _side != client.Me!.Team) _orders = new Commander(_side = client.Me!.Team);
        if (_ticks % 30 == 0) _last = _orders.Decide(points, s.Points, [(0, game.Player.Position)], (i, side) => Skirmish.Open(client.Rules.Match.Skirmish!, s.Points, i, side))[0];
        return points[_last];
    }

    Command Steer()
    {
        var client = game.Client!;
        var point = Goal(client);
        // Once near the point, go right inside it.
        (_brain!.Post, _brain.PostRadius) = (new(point.At[0], point.At[1], point.At[2]), point.RadiusM * 0.7f);
        var seen = client.Players.Values.Where(p => p.Team != client.Me!.Team && p.Alive && p.Track.Ready).Select(p =>
        {
            var pose = p.Track.At(game.Now);
            var parts = Hitbox.Parts(pose, game.Kit.Movement);
            return new Contact(p.Id, pose, parts[0].Centre, parts[1].Centre);
        }).ToList();
        _brain.Look(game.View.N());
        _brain.Shaken = game.Shaken;
        _shaken += game.Shaken / 60;
        foreach (var g in game.Thrown.Flying)
            if (g.Stats.Blast is { } blast && g.Age > 1 && System.Numerics.Vector3.Distance(g.Position, game.Player.Position) < blast.RadiusM) _brain.Avoid(g.Position, g.Stats.FuseS - g.Age + 0.4f);
        return _brain.Tick(game.Player, game.Arms, game.WholeKit, client.Me!.Health, seen, game.Now, 1 / 60f);
    }

    Camera3D? _chaser;
    int _chased = -1;
    Vector3 _near;

    /// <summary>Films somebody else from beside and a little behind, and goes on to the next person every five seconds.</summary>
    void Chase(Net.GameClient client)
    {
        if (_chaser is null) AddChild(_chaser = new Camera3D { Fov = 50 });
        var all = client.Players.Values.Where(p => p.Id != client.Me!.Id && p.Alive && p.Track.Ready).OrderBy(p => p.Id).ToList();
        if (all.Count == 0) return;
        bool cut = _ticks % 300 == 0 || _chased < 0;
        if (cut) _chased = (all.Find(p => p.Id > _chased && p.Track.At(game.Now).Velocity.Length() > 1) ?? all[0]).Id;
        if (client.Players.Values.FirstOrDefault(p => p.Id == _chased) is not { Track.Ready: true } who) return;
        var pose = who.Track.At(game.Now);
        var at = pose.Position.G();
        _near = cut ? at : _near.Lerp(at, 0.12f);
        // The side with the most room round it.
        System.Numerics.Vector3 from = (_near + Vector3.Up).N(), best = from;
        float most = 0;
        foreach (float turn in new[] { 1.9f, -1.9f, 1.2f, -1.2f, 2.8f })
        {
            var way = new Basis(Vector3.Up, (_ticks / 300) * 0.7f + turn) * new Vector3(0, 0.1f, -3.2f);
            var hit = _world?.SweepBox(from, 0.15f, 0.3f, way.N()) ?? default;
            float room = _world is null ? 1 : hit.Travel.Length() / way.Length();
            if (room > most + 0.05f) (most, best) = (room, from + way.N() * room * 0.95f);
        }
        _chaser.Position = cut ? best.G() : _chaser.Position.Lerp(best.G(), 0.15f);
        _chaser.LookAt(_near + Vector3.Up * 0.9f);
        _chaser.Current = true;
    }

    void Finish(Net.GameClient client)
    {
        GD.Print($"COOP {client.Rules!.MatchId} {(_end == Phase.None ? "stopped" : _end.ToString().ToLowerInvariant())} after {_ticks / 60} s: {_taken} points taken{(client.Round.Skirmish is { } s ? $" ({(client.Round.WonBy(client.Me!.Team) ? "our" : "their")} side ahead, points {string.Join("", s.Points.Select(p => p.Owner))}, waves {s.Waves1} and {s.Waves2}, side {client.Me.Team})" : "")}, {client.Me!.Kills} kills, {client.Me.Deaths} deaths; {_threw} grenades thrown at us, {_caught} reached us for {_hurt:0} damage; {(_shaken * 6000 / Math.Max(1, _ticks)):0}% shaken on average; {_smokes} smokes from bots");
        SetPhysicsProcess(false);
        GetTree().Leave();
    }
}
