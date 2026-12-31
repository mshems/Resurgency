using System.Numerics;
using LiteNetLib;
using Resurgency.Sim;
using static Resurgency.Net.Protocol;

namespace Resurgency.Net;

/// <summary>A bot's body: the same movement and weapon simulation a player's own game runs, but on the server.</summary>
public sealed class Soldier(Bot brain)
{
    public Bot Brain { get; } = brain;
    public PlayerState State;
    public Arms Arms;
    /// <summary>How rounds passing close by have unsettled it.</summary>
    public Suppression Nerves;
    /// <summary>Seconds spent guarding undisturbed.</summary>
    public float Quiet;

    public void Spawn(GameServer.Player p, Kit kit, double now)
    {
        State = PlayerState.Spawn(p.Pose.Position, kit.Movement);
        Arms = Arms.Fresh(kit);
        Nerves = default;
        Brain.Spawn(p.Pose.Position, p.Pose.Yaw, now);
    }
}

/// <summary>Co-op rounds against bots. Everything here is idle in matches without an assault.</summary>
public sealed partial class GameServer
{
    const float Dt = 1 / 60f, Gravity = 9.81f;
    static readonly string[] BotNames = ["Aster", "Brant", "Corin", "Dorrin", "Ellis", "Farrow", "Garrick", "Hale", "Ivers", "Joss", "Kestrel", "Lorne", "Marrow", "Nyle", "Orrin", "Pike"];

    Assault? _round;
    Squad? _squad;
    BoxWorld? _world;
    NavGrid? _nav;
    readonly List<(Round Round, Player From)> _botRounds = [];
    /// <summary>Copies of what players fire, only to tell which bots they pass close to. The players' own games report the hits.</summary>
    readonly List<(Round Round, Player From)> _passing = [];
    sealed record Flying(Grenade Grenade, Player From, byte Key) { public HashSet<byte> Noticed { get; } = []; }
    /// <summary>Grenades in the air during a round. Those of bots are the real thing; those of players are copies, for bots to run from.</summary>
    readonly List<Flying> _flying = [];
    byte _throws;
    double _botClock, _nextRound;
    RoundState _sent;

    public Assault? CurrentRound => _round;

    IEnumerable<Player> Humans => _players.Values.Where(p => p.Peer is not null);
    IEnumerable<Player> Bots => _players.Values.Where(p => p.Bot is not null);

    /// <summary>Sets the map up for a new round. Called at the start and when the files change.</summary>
    void PrepareRound()
    {
        foreach (var bot in Bots.ToList()) Remove(bot);
        _botRounds.Clear();
        _passing.Clear();
        _flying.Clear();
        _round = null;
        if (Rules.Match.Assault is not { } assault) { foreach (var p in Humans.ToList()) { p.Team = 0; Describe(p); SendAll(); } return; }
        _world = Rules.Map!.World();
        _nav = new NavGrid(_world, Rules.Map, Rules.Kits.Values.First().Movement);
        BotStats = Chosen(Rules);
        _round = new Assault(assault, _options.Bots);
        _squad = new Squad(BotStats!, _nav, _world, _random);
        foreach (var p in Humans) p.Team = 1;
        foreach (var p in Humans.ToList()) { Describe(p); SendAll(); }
        _options.Log($"{Rules.Match.Name}: {assault.Points.Length} points, {_nav.Count} places to stand");
    }

    /// <summary>The difficulty asked for, or the one the match file names.</summary>
    BotStats? Chosen(Rules rules) => rules.Bot is null || _level == "" ? rules.Bot
        : rules.Store.Build<BotStats>(_level.StartsWith("bot.") ? _level : "bot." + _level);

    void Remove(Player p)
    {
        _players.Remove(p.Id);
        Begin(ToClient.Left);
        _out.Put(p.Id);
        SendAll();
    }

    void BeginRound()
    {
        var players = Humans.Count();
        foreach (var p in Humans.ToList())
        {
            (p.Kills, p.Deaths, p.Taken, p.Vote, p.LevelVote) = (0, 0, 0, "", "");
            Describe(p);
            SendAll();
        }
        SendVotes();
        _smoke.Clear();
        _round!.Start(players);
        _botRounds.Clear();
        _passing.Clear();
        _flying.Clear();
        foreach (var bot in Bots.ToList()) Remove(bot);
        FillBots();
        foreach (var p in Humans.ToList()) if (_now - p.SpawnedAt > 0.5 || !p.Alive) Spawn(p);
        _options.Log($"Round set up for {players} {(players == 1 ? "player" : "players")} and {Bots.Count()} bots");
    }

    void FillBots()
    {
        var want = _round!.Bots(Humans.Count());
        for (int i = Bots.Count(); i < want; i++)
        {
            var id = (byte)Enumerable.Range(FirstBot, 100).First(n => !_players.ContainsKey((byte)n));
            var kits = BotStats!.Loadouts;
            var bot = new Player
            {
                Id = id, Name = BotNames[(id - FirstBot) % BotNames.Length], Team = 2, Loadout = kits[_random.Next(kits.Length)],
                Bot = new Soldier(new Bot(BotStats, _nav!, _world!, _random, _smoke)),
            };
            _players[id] = bot;
            Describe(bot);
            SendAll();
            Spawn(bot);
        }
    }

    bool MayReturn(Player p)
    {
        if (_round is null || p.Dummy is not null) return true;
        if (_round.Phase != Phase.Live) return !_round.Over;
        return p.Bot is null ? _round.UseRespawn() : _round.UseReinforcement();
    }

    float[]? RoundSpawn(Player p)
    {
        if (_round is null) return null;
        var points = Rules.Match.Assault!.Points;
        if (p.Bot is null)
        {
            var last = _round.Phase == Phase.None ? 0 : Math.Min(_round.Point, points.Length);
            var list = last == 0 ? Rules.Match.SpawnPoints : points[last - 1].Spawn;
            // Avoid standing inside a friend.
            return list.MaxBy(at => Humans.Where(o => o != p && o.Alive).Select(o => Vector3.Distance(o.Pose.Position, new(at[0], at[1], at[2]))).DefaultIfEmpty(_random.NextSingle() * 0.01f).Min());
        }
        // Defenders arrive where nobody is looking, if there is such a place, and never on top of each other.
        var from = _round.Current.From;
        bool Seen(float[] at) => Humans.Any(h => h.Alive && !_world!.Ray(h.Pose.Position + new Vector3(0, 1.6f, 0), new Vector3(at[0], at[1] + 1.3f, at[2])).Hit);
        bool Free(Vector3 at) => Bots.All(b => b == p || !b.Alive || Vector3.Distance(b.Pose.Position, at) > 1);
        var ways = from.OrderBy(_ => _random.Next()).OrderBy(at => Seen(at) ? 1 : 0).ToArray();
        foreach (var way in ways) if (Free(new(way[0], way[1], way[2]))) return way;
        foreach (var way in ways)
            foreach (var spot in _nav!.Around(new(way[0], way[1], way[2]), 6, 16, _random, besideCover: false))
                if (Free(spot) && _nav.Path(spot, new(way[0], way[1], way[2])) is not null) return [spot.X, spot.Y, spot.Z, way[3]];
        return ways[0];
    }

    void Redeploy(Player p, string loadout)
    {
        // During a round a new kit waits for the next life, unless the player has only just arrived.
        bool fresh = p.Alive && _now - p.SpawnedAt < 15 && Vector3.Distance(p.Pose.Position, p.SpawnedFrom) < 5;
        p.NextLoadout = loadout;
        if (_round is null || _round.Phase == Phase.Ready || (fresh && !_round.Over)) Spawn(p);
    }

    void HeardShot(Player from, int slot, Vector3 at, Vector3 direction)
    {
        if (_round is null) return;
        if (_round.Phase == Phase.Live && direction.LengthSquared() > 0.5f) _passing.Add((new Round(at, direction, Rules.KitOrFirst(from.Loadout).Held(slot)), from));
        var loudness = Rules.KitOrFirst(from.Loadout).Held(slot).Weapon.Loudness;
        foreach (var bot in Bots.Where(b => b.Alive)) bot.Bot!.Brain.Hear(from.Id, at, loudness, bot.Pose.Position);
    }

    void RunRound(double now)
    {
        if (_round is null) return;
        if (!Humans.Any())
        {
            if (_round.Phase != Phase.None) { _round.Stop(); foreach (var bot in Bots.ToList()) Remove(bot); _botRounds.Clear(); }
            _botClock = now;
            return;
        }
        if (_round.Phase == Phase.None || (_round.Over && _round.NextIn <= 0))
        {
            NextMatch();
            if (_round is null) return;
            BeginRound();
        }
        if (now - _botClock > 0.25) _botClock = now - 0.25;
        while (_botClock + Dt <= now)
        {
            _botClock += Dt;
            StepRound();
        }
        var state = new RoundState(_round.Phase, _round.Point, _round.Progress, _round.Contested, _round.TimeLeft, _round.Respawns, Bots.Count(b => b.Alive) + _round.Reinforcements, _round.NextIn);
        bool changed = state.Phase != _sent.Phase || state.Point != _sent.Point || state.Respawns != _sent.Respawns || state.BotsLeft != _sent.BotsLeft;
        if (!changed && now < _nextRound) return;
        (_sent, _nextRound) = (state, now + 0.2);
        SendRound(null);
    }

    void SendRound(NetPeer? to)
    {
        if (_round is null) return;
        Begin(ToClient.Round);
        _out.Put((byte)_sent.Phase); _out.Put((byte)_sent.Point); _out.Put(_sent.Progress); _out.Put(_sent.Contested);
        _out.Put(_sent.TimeLeft); _out.Put((ushort)_sent.Respawns); _out.Put((byte)Math.Min(255, _sent.BotsLeft)); _out.Put(_sent.NextIn);
        if (to is null) SendAll(); else Send(to);
    }

    // ---- The next match ----

    void Voted(Player from, string match)
    {
        if (_round is not { Over: true }) return;
        if (Rules.Rounds.Any(m => m.Id == match)) from.Vote = match;
        else if (Rules.Levels(Rules.Store).Any(l => l.Id == match)) from.LevelVote = match;
        else return;
        SendVotes();
        if (Humans.All(p => p.Vote != "")) _round.Hurry(3);
    }

    void SendVotes()
    {
        var votes = Humans.Where(p => p.Vote != "" || p.LevelVote != "").ToList();
        Begin(ToClient.Votes);
        _out.Put((byte)votes.Count);
        foreach (var p in votes) { _out.Put(p.Id); _out.Put(p.Vote); _out.Put(p.LevelVote); }
        SendAll();
    }

    /// <summary>Moves to the match with the most votes. A tie is drawn by lot, and with no votes the same one is played again.</summary>
    void NextMatch()
    {
        var next = Winner(p => p.Vote) ?? Rules.MatchId;
        var level = Winner(p => p.LevelVote);
        bool changed = level is not null && Rules.Store.Build<BotStats>(level).Name != BotStats?.Name;
        if (level is not null) _level = level;
        if (next == Rules.MatchId)
        {
            if (!changed) return;
            PrepareRound();
            SendSettings(null);
            return;
        }
        try { Rules = Rules.Build(Rules.Store, next); }
        catch (ConfigException e) { _options.Log($"Cannot play {next}: {e.Message}"); return; }
        _match = next;
        BotStats = Chosen(Rules);
        SendSettings(null);
        AddDummies();
        PrepareRound();
    }

    string? Winner(Func<Player, string> vote)
    {
        var votes = Humans.Where(p => vote(p) != "").GroupBy(vote).ToList();
        if (votes.Count == 0) return null;
        var most = votes.Max(g => g.Count());
        var tied = votes.Where(g => g.Count() == most).ToList();
        return tied[_random.Next(tied.Count)].Key;
    }

    void StepRound()
    {
        var humans = Humans.Where(h => h.Alive).ToList();
        var bots = Bots.Where(b => b.Alive).ToList();
        bool waiting = _round!.Phase == Phase.Ready;
        var taken = _round.Step(Dt, Humans.Count(), humans.Select(h => h.Pose.Position), bots.Select(b => b.Pose.Position));
        if (waiting && _round.Phase == Phase.Live)
        {
            // Friends who joined during the countdown bring their share of bots.
            FillBots();
            _options.Log($"Round started with {Humans.Count()} {(Humans.Count() == 1 ? "player" : "players")} and {Bots.Count()} bots");
        }
        if (taken)
        {
            _options.Log($"Point {_round.Point} taken");
            var held = Rules.Match.Assault!.Points[_round.Point - 1];
            foreach (var p in humans.Where(h => Assault.Inside(held, h.Pose.Position))) { p.Taken++; Describe(p); SendAll(); }
            if (_round.Phase == Phase.Live)
            {
                foreach (var b in Bots.Where(b => b.Alive)) b.Bot!.Arms.Resupply(Rules.KitOrFirst(b.Loadout));
                FillBots();
                foreach (var p in Humans.Where(h => !h.Alive).ToList()) Spawn(p);
            }
        }
        if (_round.Over && _sent.Phase == Phase.Live && _round.NextIn == Rules.Match.Assault!.RestartS) _options.Log(_round.Phase == Phase.Won ? "Round won" : "Round lost");

        // Outside the fight itself bots only see each other, so they take their places and hold them.
        var contacts = (_round.Phase == Phase.Live ? humans : []).Select(h =>
        {
            var parts = Hitbox.Parts(h.Pose, Rules.KitOrFirst(h.Loadout).Movement);
            return new Contact(h.Id, h.Pose, parts[0].Centre, parts[1].Centre);
        }).ToList();
        var point = _round.Current;
        var entry = _round.Point == 0 ? Rules.Match.SpawnPoints[0] : Rules.Match.Assault!.Points[_round.Point - 1].Spawn[0];
        _squad!.Step(_now, bots.Select(b => new Squad.Member(b.Id, b.Bot!.Brain, b.Pose.Position)).ToList(), new(point.At[0], point.At[1], point.At[2]), point.RadiusM,
            new(entry[0], entry[1], entry[2]), _round.Contested || _round.Progress > 0);
        foreach (var p in bots)
        {
            var (soldier, kit) = (p.Bot!, Rules.KitOrFirst(p.Loadout));
            // Running feet can be heard close by.
            foreach (var h in _round.Phase == Phase.Live ? humans : [])
                if (h.Pose.Velocity.Length() > 5 && Vector3.Distance(h.Pose.Position, p.Pose.Position) < 12) soldier.Brain.Hear(h.Id, h.Pose.Position + new Vector3(0, 1.3f, 0), 10, p.Pose.Position);
            soldier.Nerves.Step(Rules.Body.Suppression, ref soldier.State, Dt);
            soldier.Brain.Shaken = soldier.Nerves.Level;
            // Defenders restock at their point once it has been quiet for a while.
            soldier.Quiet = soldier.Brain.State == Bot.Doing.Guard ? soldier.Quiet + Dt : 0;
            if (soldier.Quiet > 10) { soldier.Quiet = 0; soldier.Arms.Resupply(kit); }
            var c = soldier.Brain.Tick(soldier.State, soldier.Arms, kit, p.Health, contacts, _now, Dt);
            Movement.Step(ref soldier.State, c, kit.Movement, kit.CarriedKg, _world!, Dt);
            var shot = Arms.Step(ref soldier.Arms, c, soldier.State, kit, _world!, Dt);
            soldier.Brain.Kick(shot.ViewKick);
            var time = (uint)(_now * 1000);
            if (shot.Thrown > 0)
            {
                var (id, stats) = kit.Grenades[shot.Thrown - 1];
                Threw(p, ++_throws, id, stats, shot.ThrowFrom, shot.ThrowVelocity);
            }
            if (shot.Fired)
            {
                var eye = Movement.Eye(soldier.State, kit.Movement, c.Yaw);
                _botRounds.Add((new Round(eye, shot.Direction, kit.Held(soldier.Arms.Held)), p));
                Begin(ToClient.Shot);
                _out.Put(p.Id); _out.Put(time); _out.Put((byte)soldier.Arms.Held); _out.Put(eye); _out.Put(shot.Direction);
                SendAll();
            }
            (p.Pose, p.PoseTime, p.PoseFresh) = (Pose.Of(soldier.State, soldier.Arms, c.Yaw, c.Pitch), time, true);
        }

        FlyGrenades(bots);
        foreach (var (round, _) in _passing)
        {
            round.Step(_world!, Rules, [], Gravity, Dt);
            foreach (var b in bots)
                if (round.Passed(b.Id, Movement.Eye(b.Bot!.State, Rules.KitOrFirst(b.Loadout).Movement, b.Bot.Brain.View.X), Rules.Body.Suppression.NearM) is { } distance)
                    b.Bot.Brain.Kick(b.Bot.Nerves.Miss(Rules.Body.Suppression, distance));
        }
        _passing.RemoveAll(r => r.Round.Done);
        if (_botRounds.Count == 0) return;
        var bodies = _players.Values.Where(p => p.Alive).Select(p => new Body(p.Id, p.Pose, Rules.KitOrFirst(p.Loadout))).ToList();
        foreach (var (round, from) in _botRounds)
            round.Step(_world!, Rules, bodies.Where(b => b.Id != from.Id).ToList(), Gravity, Dt, null, hit =>
            {
                if (_players.TryGetValue((byte)hit.Id, out var victim) && victim.Alive) Hurt(victim, from, round.Kit.Weapon.Sidearm ? 1 : 0, hit.Zone, hit.Speed);
            });
        _botRounds.RemoveAll(r => r.Round.Done);
    }

    void FlyGrenades(List<Player> bots)
    {
        foreach (var f in _flying.ToList())
        {
            var g = f.Grenade;
            g.Step(_world!, Dt);
            if (g.Burst)
            {
                _flying.Remove(f);
                if (f.From.Bot is null) continue;
                var bodies = _players.Values.Where(p => p.Alive).Select(p => new Body(p.Id, p.Pose, Rules.KitOrFirst(p.Loadout)));
                var hits = g.Stats.Blast is { } blast ? Blast.Hits(_world!, blast, g.Position, bodies) : [];
                Went(f.From, f.Key, g.Id, g.Stats, g.Position, hits.Select(h => ((byte)h.Id, _players[(byte)h.Id].Life, h.Share)).ToList());
                continue;
            }
            // Bots that can see it land near them notice after a moment, and move.
            if (g.Stats.Blast is not { } danger || g.Age < 0.5f + BotStats!.ReactionS) continue;
            foreach (var b in bots)
            {
                if (!b.Alive || f.Noticed.Contains(b.Id) || Vector3.Distance(b.Pose.Position, g.Position) > danger.RadiusM) continue;
                if (_world!.Ray(g.Position + new Vector3(0, 0.1f, 0), b.Pose.Position + new Vector3(0, 1.2f, 0)).Hit) continue;
                f.Noticed.Add(b.Id);
                b.Bot!.Brain.Avoid(g.Position, g.Stats.FuseS - g.Age + 0.4f);
            }
        }
    }
}
