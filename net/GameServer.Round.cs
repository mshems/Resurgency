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
    /// <summary>Which group on its side it belongs to.</summary>
    public int Group { get; init; }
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

/// <summary>Rounds: co-op against bots, or two sides. Everything here is idle in practice matches.</summary>
public sealed partial class GameServer
{
    const float Dt = 1 / 60f, Gravity = 9.81f;
    static readonly string[] BotNames = ["Aster", "Brant", "Corin", "Dorrin", "Ellis", "Farrow", "Garrick", "Hale", "Ivers", "Joss", "Kestrel", "Lorne", "Marrow", "Nyle", "Orrin", "Pike",
        "Quill", "Rusk", "Sorrel", "Tamsin", "Ulric", "Varr", "Wick", "Yarrow", "Alder", "Birch", "Calder", "Dunn", "Esker", "Flint", "Gorse", "Hollis"];

    Contest? _round;
    Assault? _assault;
    Skirmish? _skirmish;
    /// <summary>Bots that act together: one squad in co-op, several on each side of a skirmish.</summary>
    readonly Dictionary<(int Side, int Group), Squad> _squads = [];
    Commander[] _commanders = [];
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

    public Assault? CurrentRound => _assault;
    public Skirmish? CurrentSkirmish => _skirmish;

    IEnumerable<Player> Humans => _players.Values.Where(p => p.Peer is not null);
    IEnumerable<Player> Bots => _players.Values.Where(p => p.Bot is not null);
    /// <summary>The bots that co-op players fight.</summary>
    IEnumerable<Player> Foes => Bots.Where(b => b.Team == 2);
    /// <summary>Bots that fill empty places on the players' side in co-op.</summary>
    IEnumerable<Player> Mates => _assault is null ? [] : Bots.Where(b => b.Team == 1);
    BotStats? _mateStats;
    /// <summary>How strong the players' side is, in players. Three bots count for one.</summary>
    int Strength => Humans.Count() + Mates.Count() / 3;

    /// <summary>Sets the map up for a new round. Called at the start and when the files change.</summary>
    void PrepareRound()
    {
        foreach (var bot in Bots.ToList()) Remove(bot);
        _botRounds.Clear();
        _passing.Clear();
        _flying.Clear();
        _squads.Clear();
        (_round, _assault, _skirmish) = (null, null, null);
        if (!Rules.Match.HasRounds) { foreach (var p in Humans.ToList()) { p.Team = 0; Describe(p); SendAll(); } return; }
        _world = Rules.Map!.World();
        _nav = new NavGrid(_world, Rules.Map, Rules.Kits.Values.First().Movement);
        BotStats = Chosen(Rules);
        if (Rules.Match.Assault is { } assault) _round = _assault = new Assault(assault, _options.Bots, _random);
        else _round = _skirmish = new Skirmish(Rules.Match.Skirmish!, _options.Bots);
        _mateStats = Rules.Match.Assault is { } co && TeamSize > 0 ? Rules.Store.Build<BotStats>(co.TeamBot) : null;
        _commanders = [new Commander(1), new Commander(2)];
        if (_assault is not null) foreach (var p in Humans) p.Team = 1;
        else if (Humans.Any(p => p.Team == 0) || Humans.Count() > 1 && Humans.All(p => p.Team == Humans.First().Team))
            foreach (var (p, i) in Humans.Select((p, i) => (p, i)).ToList()) p.Team = (byte)(1 + i % 2);
        foreach (var p in Humans.ToList()) { Describe(p); SendAll(); }
        _options.Log($"{Rules.Match.Name}: {Rules.Match.Points.Length} points, {_nav.Count} places to stand");
    }

    int TeamSize => Rules.Match.Assault is { } a ? _options.Team >= 0 ? _options.Team : (int)a.TeamSize : 0;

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
        _skirmish?.Start();
        _botRounds.Clear();
        _passing.Clear();
        _flying.Clear();
        foreach (var bot in Bots.ToList()) Remove(bot);
        _assault?.Start(Humans.Count());
        _leaving = -1;
        FillTeam();
        FillBots();
        Balance();
        foreach (var p in Humans.ToList()) if (_now - p.SpawnedAt > 0.5 || !p.Alive) Spawn(p);
        _options.Log($"Round set up for {players} {(players == 1 ? "player" : "players")} and {Bots.Count()} bots");
    }

    void FillBots()
    {
        if (_assault is null) return;
        var want = _assault.Wanted(Strength);
        for (int i = Foes.Count(); i < want; i++) AddBot(2, 0);
    }

    /// <summary>Bots take the places on the players' side that nobody has, and give them up when someone comes.</summary>
    void FillTeam()
    {
        if (_assault is null || _round!.Over) return;
        var want = Math.Max(0, TeamSize - Humans.Count());
        foreach (var extra in Mates.OrderBy(b => b.Alive).ThenByDescending(b => b.Id).Take(Mates.Count() - want).ToList()) Remove(extra);
        for (int i = Mates.Count(); i < want; i++) AddBot(1, 0);
    }

    // ---- Two sides ----

    /// <summary>The side a newcomer joins: the one with fewer people in it.</summary>
    byte SideFor() => (byte)(_round is null ? 0 : _skirmish is null || Humans.Count(p => p.Team == 1) <= Humans.Count(p => p.Team == 2) ? 1 : 2);

    /// <summary>Adds or removes bots so that both sides of a skirmish have the same number.</summary>
    void Balance()
    {
        if (_skirmish is null || _round!.Over || _round.Phase == Phase.None) return;
        var size = _skirmish.SideSize(Math.Max(Humans.Count(p => p.Team == 1), Humans.Count(p => p.Team == 2)));
        var group = (int)Rules.Match.Skirmish!.GroupSize;
        for (int side = 1; side <= 2; side++)
        {
            var bots = Bots.Where(b => b.Team == side).ToList();
            var want = size - Humans.Count(p => p.Team == side);
            foreach (var extra in bots.OrderBy(b => b.Alive).ThenByDescending(b => b.Id).Take(bots.Count - want).ToList()) { Remove(extra); bots.Remove(extra); }
            for (int i = bots.Count; i < want; i++)
            {
                // Into the smallest group, or a new one while they are all full.
                var sizes = Enumerable.Range(0, (want + group - 1) / group).Select(g => (Group: g, Count: Bots.Count(b => b.Team == side && b.Bot!.Group == g))).ToList();
                AddBot((byte)side, sizes.Where(g => g.Count < group).Select(g => g.Group).FirstOrDefault());
            }
        }
    }

    void ChangeSide(Player p)
    {
        if (_skirmish is null || _round!.Over || _now - p.ChangedSide < 5) return;
        (p.Team, p.ChangedSide) = ((byte)(3 - p.Team), _now);
        Describe(p);
        SendAll();
        _options.Log($"{p.Name} joined the {Rules.Match.Skirmish!.Sides[p.Team - 1].Name}");
        Balance();
        Spawn(p);
    }

    void AddBot(byte side, int group)
    {
        {
            var id = (byte)Enumerable.Range(FirstBot, 100).First(n => !_players.ContainsKey((byte)n));
            var stats = _assault is not null && side == 1 ? _mateStats! : BotStats!;
            var kits = stats.Loadouts;
            var bot = new Player
            {
                Id = id, Name = BotNames[(id - FirstBot) % BotNames.Length], Team = side, Loadout = kits[_random.Next(kits.Length)],
                Bot = new Soldier(new Bot(stats, _nav!, _world!, _random, _smoke)) { Group = group },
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
        // In a skirmish the fallen come back in waves instead.
        return _assault is not null && (p.Bot is null ? _assault.UseRespawn() : p.Team == 1 || _assault.UseReinforcement());
    }

    float[]? RoundSpawn(Player p)
    {
        if (_round is null) return null;
        if (_skirmish is not null) return Apart(p, Rules.Match.Skirmish!.Sides[Math.Clamp(p.Team, (byte)1, (byte)2) - 1].Spawn);
        var points = Rules.Match.Assault!.Points;
        if (p.Team != 2)
        {
            // A point that is being held is theirs to come back to, unless there is fighting in it.
            var last = _round.Phase == Phase.None ? 0 : Math.Min(_assault!.Point + (_assault.Holding && !_assault.Contested && _assault.Progress == 0 ? 1 : 0), points.Length);
            var list = last == 0 ? Rules.Match.SpawnPoints : points[last - 1].Spawn;
            if (p.Bot is not null) return Apart(p, list);
            // Avoid standing inside a friend.
            return list.MaxBy(at => _players.Values.Where(o => o.Team == 1).Where(o => o != p && o.Alive).Select(o => Vector3.Distance(o.Pose.Position, new(at[0], at[1], at[2]))).DefaultIfEmpty(_random.NextSingle() * 0.01f).Min());
        }
        return Apart(p, _assault!.Current.From);
    }

    /// <summary>One of these places where no enemy is looking, if there is such a place, and never on top of a friend.</summary>
    float[] Apart(Player p, float[][] from)
    {
        bool Seen(float[] at) => _players.Values.Any(h => h.Alive && h.Dummy is null && h.Team != p.Team && !_world!.Ray(h.Pose.Position + new Vector3(0, 1.6f, 0), new Vector3(at[0], at[1] + 1.3f, at[2])).Hit);
        bool Free(Vector3 at) => _players.Values.All(b => b == p || !b.Alive || Vector3.Distance(b.Pose.Position, at) > 1);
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
        TellBots(from, slot, at);
    }

    void TellBots(Player from, int slot, Vector3 at)
    {
        var loudness = Rules.KitOrFirst(from.Loadout).Held(slot).Weapon.Loudness;
        foreach (var bot in Bots.Where(b => b.Alive && b.Team != from.Team)) bot.Bot!.Brain.Hear(from.Id, at, loudness, bot.Pose.Position);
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
        var state = _assault is { } a ? new RoundState(a.Phase, a.Point, a.Progress, a.Contested, a.TimeLeft, a.Respawns, Foes.Count(b => b.Alive) + a.Reinforcements, a.Holding ? a.HoldLeft : a.NextIn, Holding: a.Holding, Wave: a.Wave)
            : new RoundState(_round.Phase, 0, 0, false, _round.TimeLeft, 0, 0, _round.NextIn,
                new([.. _skirmish!.Points], _skirmish.Waves(1), _skirmish.Waves(2), _skirmish.WaveIn(1), _skirmish.WaveIn(2)));
        bool changed = state.Phase != _sent.Phase || state.Holding != _sent.Holding || state.Wave != _sent.Wave || state.Point != _sent.Point || state.Respawns != _sent.Respawns || state.BotsLeft != _sent.BotsLeft
            || state.Skirmish is { } now2 && (_sent.Skirmish is not { } then || now2.Waves1 != then.Waves1 || now2.Waves2 != then.Waves2 || !now2.Points.Select(x => x.Owner).SequenceEqual(then.Points.Select(x => x.Owner)));
        if (!changed && now < _nextRound) return;
        (_sent, _nextRound) = (state, now + 0.2);
        SendRound(null);
    }

    void SendRound(NetPeer? to)
    {
        if (_round is null) return;
        Begin(ToClient.Round);
        _out.Put((byte)_sent.Phase); _out.Put((byte)_sent.Point); _out.Put(_sent.Progress); _out.Put(_sent.Contested);
        _out.Put(_sent.TimeLeft); _out.Put((ushort)_sent.Respawns); _out.Put((byte)Math.Min(255, _sent.BotsLeft)); _out.Put(_sent.NextIn); _out.Put(_sent.Holding); _out.Put((byte)_sent.Wave);
        _out.Put((byte)(_sent.Skirmish?.Points.Length ?? 0));
        if (_sent.Skirmish is { } s)
        {
            foreach (var x in s.Points) { _out.Put(x.Owner); _out.Put(x.Taking); _out.Put(x.Progress); _out.Put(x.Contested); }
            _out.Put((byte)Math.Min(255, s.Waves1)); _out.Put((byte)Math.Min(255, s.Waves2)); _out.Put(s.WaveIn1); _out.Put(s.WaveIn2);
        }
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
        if (_assault is not null) StepAssault(); else StepSkirmish();
        if (_round!.Over && _sent.Phase == Phase.Live && !_told) { _told = true; _options.Log(Ending()); }
        else if (!_round.Over) _told = false;
        StepBots(Bots.Where(b => b.Alive).ToList());
    }

    bool _told;
    /// <summary>What the bots on the players' side did.</summary>
    string Help => Mates.Any() ? $", their bots with {Mates.Sum(m => m.Kills)} kills and {Mates.Sum(m => m.Deaths)} deaths" : "";
    string Ending() => _assault is not null ? _round!.Phase == Phase.Won ? $"Round won{Help}" : $"Round lost{Help}"
        : $"The {Rules.Match.Skirmish!.Sides[_round!.Phase == Phase.Won ? 0 : 1].Name} won, {_skirmish!.Held(1)} points to {_skirmish.Held(2)}, waves left {_skirmish.Waves(1)} and {_skirmish.Waves(2)}";

    void StepSkirmish()
    {
        bool waiting = _round!.Phase == Phase.Ready;
        var standing = _players.Values.Where(p => p.Alive && p.Dummy is null).Select(p => ((int)p.Team, p.Pose.Position)).ToList();
        int Fallen(int side) => _players.Values.Count(p => !p.Alive && p.Team == side);
        var news = _skirmish!.Step(Dt, standing, Fallen(1), Fallen(2));
        if (waiting && _round.Phase == Phase.Live) _options.Log($"Round started with {_skirmish.SideSize(0)} a side, {Humans.Count()} of them players");
        if (news.Taken >= 0)
        {
            var point = Rules.Match.Skirmish!.Points[news.Taken];
            _options.Log($"{point.Name} taken by the {Rules.Match.Skirmish.Sides[news.By - 1].Name}");
            foreach (var p in _players.Values.Where(p => p.Alive && p.Dummy is null && p.Team == news.By && Contest.Inside(point, p.Pose.Position)).ToList()) { p.Taken++; Describe(p); SendAll(); }
            foreach (var b in Bots.Where(b => b.Alive && b.Team == news.By)) b.Bot!.Arms.Resupply(Rules.KitOrFirst(b.Loadout));
        }
        for (int side = 1; side <= 2; side++)
            if (news.Wave(side)) foreach (var p in _players.Values.Where(p => !p.Alive && p.Team == side).ToList()) Spawn(p);
    }

    void StepAssault()
    {
        var ours = _players.Values.Where(h => h.Alive && h.Dummy is null && h.Team != 2).ToList();
        var bots = Foes.Where(b => b.Alive).ToList();
        bool waiting = _round!.Phase == Phase.Ready;
        var (point, holding, coming, wave) = (_assault!.Point, _assault.Holding, _assault.Coming, _assault.Wave);
        FillTeam();
        var taken = _assault.Step(Dt, Strength, ours.Select(h => h.Pose.Position), bots.Select(b => b.Pose.Position));
        if (_assault.Coming && !coming)
        {
            _storm++;
            // The fallen come first, as part of those who are wanted, then others.
            foreach (var b in Foes.Where(b => !b.Alive).Take(_assault.Wanted(Strength) - bots.Count).ToList()) Spawn(b);
            FillBots();
            _options.Log($"{Foes.Count(b => b.Alive)} bots come {(wave > 0 ? $"in wave {wave}" : $"back for point {point + 1}")}");
        }
        if (waiting && _round.Phase == Phase.Live)
        {
            // Friends who joined during the countdown bring their share of bots.
            FillBots();
            _options.Log($"Round started with {Humans.Count()} {(Humans.Count() == 1 ? "player" : "players")} and {Foes.Count()} bots{(Mates.Any() ? $", with {Mates.Count()} on their side" : "")}");
        }
        if (taken)
        {
            var held = Rules.Match.Assault!.Points[point];
            bool lost = holding && _assault.Point == point && !_assault.Holding && _round.Phase != Phase.Won;
            _options.Log(wave > 0 ? lost ? $"Overrun by wave {wave}" : $"Wave {wave} beaten" : $"Point {point + 1} {(lost ? "lost again" : holding ? "held" : held.IsSupplies ? "destroyed" : "taken")}");
            if (!holding) foreach (var p in ours.Where(h => Contest.Inside(held, h.Pose.Position))) { p.Taken++; Describe(p); SendAll(); }
            if (lost) _leaving = -1;
            if (_round.Phase == Phase.Live)
            {
                foreach (var b in Bots.Where(b => b.Alive)) b.Bot!.Arms.Resupply(Rules.KitOrFirst(b.Loadout));
                FillBots();
                if (!lost) foreach (var p in _players.Values.Where(h => !h.Alive && h.Dummy is null && h.Team != 2).ToList()) Spawn(p);
            }
        }
    }

    Vector3 Entry(float[] at) => new(at[0], at[1], at[2]);

    /// <summary>Gives every squad its ground.</summary>
    void Order(List<Player> bots)
    {
        Squad SquadOf(int side, int group) => _squads.TryGetValue((side, group), out var s) ? s : _squads[(side, group)] = new Squad(_assault is not null && side == 1 ? _mateStats! : BotStats!, _nav!, _world!, _random);
        static List<Squad.Member> Members(IEnumerable<Player> some) => some.Select(b => new Squad.Member(b.Id, b.Bot!.Brain, b.Pose.Position)).ToList();
        if (_assault is not null)
        {
            var point = _assault.Current;
            var entry = _assault.Point == 0 ? Rules.Match.SpawnPoints[0] : Rules.Match.Assault!.Points[_assault.Point - 1].Spawn[0];
            var foes = bots.Where(b => b.Team == 2).ToList();
            // A fight that is lost is not worth the last of them, and those who got away wait until it is time to come back.
            var next = _assault.Wave == 0 && _assault.Point + 1 < Rules.Match.Assault!.Points.Length ? Rules.Match.Assault.Points[_assault.Point + 1] : null;
            var enough = MathF.Floor(_assault.Bots(Strength) * BotStats!.FallBackShare);
            if (_round!.Phase == Phase.Live && next is not null && !_assault.Holding && _leaving != _assault.Point && _assault.Reinforcements == 0 && foes.Count > 0 && foes.Count <= enough)
            {
                _leaving = _assault.Point;
                _options.Log($"{foes.Count} bots fall back from point {_assault.Point + 1}");
            }
            if (next is not null && _leaving == _assault.Point && !_assault.Coming) SquadOf(2, 0).Withdraw(_now, Members(foes), Entry(next.At), next.RadiusM);
            // Coming back for a point, most go inside and the rest cover them.
            else if (_assault.Holding) SquadOf(2, 0).Step(_now, Members(foes), Entry(point.At), point.RadiusM, Entry(entry), false, Math.Max(1, foes.Count * 2 / 3), BotStats!.GatherS > 0 ? _storm : 0);
            else SquadOf(2, 0).Step(_now, Members(foes), Entry(point.At), point.RadiusM, Entry(entry), _assault.Contested || _assault.Progress > 0);
            var mates = bots.Where(b => b.Team == 1).ToList();
            if (mates.Count == 0) return;
            var from = Entry(point.From[0]);
            if (_assault.Holding) { SquadOf(1, 0).Step(_now, Members(mates), Entry(point.At), point.RadiusM, from, _assault.Contested || _assault.Progress > 0); return; }
            // They keep to the player nearest the point, and go for it together once that player is close or nobody is left to follow.
            var lead = Humans.Where(h => h.Alive).MinBy(h => Vector3.Distance(h.Pose.Position, Entry(point.At)));
            if (lead is null || Vector3.Distance(lead.Pose.Position, Entry(point.At)) < point.RadiusM + 16) SquadOf(1, 0).Step(_now, Members(mates), Entry(point.At), point.RadiusM, from, false, Math.Max(1, mates.Count - 1));
            else
            {
                if (Vector3.Distance(_gather, lead.Pose.Position) > 7) _gather = lead.Pose.Position;
                SquadOf(1, 0).Step(_now, Members(mates), _gather, 6, Entry(point.At), false, 0);
            }
            return;
        }
        if (_now < _nextOrders) return;
        _nextOrders = _now + 0.2;
        var points = Rules.Match.Skirmish!.Points;
        for (int side = 1; side <= 2; side++)
        {
            var groups = bots.Where(b => b.Team == side).GroupBy(b => b.Bot!.Group).ToList();
            var orders = _commanders[side - 1].Decide(points, _skirmish!.Points, groups.Select(g => (g.Key, g.Aggregate(Vector3.Zero, (sum, b) => sum + b.Pose.Position) / g.Count())).ToList(), _skirmish.Open);
            foreach (var g in groups)
            {
                var (point, state) = (points[orders[g.Key]], _skirmish.Points[orders[g.Key]]);
                // Everyone gets into the ring to keep a point; to take one, some stay around it and cover.
                bool pressed = state.Owner == side && (state.Contested || state.Taking != 0);
                SquadOf(side, g.Key).Step(_now, Members(g), Entry(point.At), point.RadiusM, Entry(Rules.Match.Skirmish.Sides[2 - side].Spawn[0]), pressed, state.Owner == side ? 1 : Math.Max(1, g.Count() - 1));
            }
        }
    }

    double _nextOrders;
    /// <summary>The point that the bots have given up, or -1.</summary>
    int _leaving = -1;
    /// <summary>Counts the attacks on held points, so that a squad knows when a new one begins.</summary>
    int _storm;
    /// <summary>Where the bots on the players' side stay close to.</summary>
    Vector3 _gather;

    void StepBots(List<Player> bots)
    {
        bool live = _round!.Phase == Phase.Live;
        // Outside the fight itself bots only see each other, so they take their places and hold them.
        var people = live ? _players.Values.Where(h => h.Alive && h.Dummy is null).ToList() : [];
        var all = people.Select(h =>
        {
            var parts = Hitbox.Parts(h.Pose, Rules.KitOrFirst(h.Loadout).Movement);
            return (h.Team, Contact: new Contact(h.Id, h.Pose, parts[0].Centre, parts[1].Centre));
        }).ToList();
        var foes = new[] { 0, 1, 2 }.Select(side => all.Where(c => c.Team != side).Select(c => c.Contact).ToList()).ToArray();
        // Running feet can be heard close by.
        var running = people.Where(h => h.Pose.Velocity.LengthSquared() > 25).ToList();
        // Before the start, only the defenders in co-op take their places.
        if (_skirmish is null || live) Order(live ? bots : bots.Where(b => b.Team == 2).ToList());
        foreach (var p in bots)
        {
            var (soldier, kit) = (p.Bot!, Rules.KitOrFirst(p.Loadout));
            foreach (var h in running)
                if (h.Team != p.Team && Vector3.Distance(h.Pose.Position, p.Pose.Position) < 12) soldier.Brain.Hear(h.Id, h.Pose.Position + new Vector3(0, 1.3f, 0), 10, p.Pose.Position);
            soldier.Nerves.Step(Rules.Body.Suppression, ref soldier.State, Dt);
            soldier.Brain.Shaken = soldier.Nerves.Level;
            // Defenders restock at their point once it has been quiet for a while.
            soldier.Quiet = soldier.Brain.State == Bot.Doing.Guard && Vector3.Distance(p.Pose.Position, soldier.Brain.Post) < soldier.Brain.PostRadius + 4 ? soldier.Quiet + Dt : 0;
            if (soldier.Quiet > 10) { soldier.Quiet = 0; soldier.Arms.Resupply(kit); }
            soldier.Brain.Near = [.. _players.Values.Where(h => h != p && h.Alive && Vector3.DistanceSquared(h.Pose.Position, p.Pose.Position) < 400).Select(h => h.Pose.Position)];
            soldier.Brain.Friends = [.. _players.Values.Where(h => h != p && h.Alive && h.Team == p.Team && Vector3.DistanceSquared(h.Pose.Position, p.Pose.Position) < 100).Select(h => (h.Pose.Position, h.Pose.Height))];
            var c = soldier.Brain.Tick(soldier.State, soldier.Arms, kit, p.Health, foes[p.Team], _now, Dt);
            if (!live && (_skirmish is not null || p.Team == 1)) (c.Forward, c.Right, c.Sprint) = (0, 0, false);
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
                foreach (var r in Round.Shot(eye, shot.Direction, kit.Held(soldier.Arms.Held))) _botRounds.Add((r, p));
                Begin(ToClient.Shot);
                _out.Put(p.Id); _out.Put(time); _out.Put((byte)soldier.Arms.Held); _out.Put(eye); _out.Put(shot.Direction);
                SendAll();
                if (_skirmish is not null || Mates.Any()) TellBots(p, soldier.Arms.Held, eye);
            }
            var pose = Pose.Of(soldier.State, soldier.Arms, c.Yaw, c.Pitch);
            p.Walker.Step(ref pose, soldier.State.Wish, kit.Movement, Dt);
            (p.Pose, p.PoseTime, p.PoseFresh) = (pose, time, true);
        }

        FlyGrenades(bots);
        void Unsettle(Round round, Player from)
        {
            foreach (var b in bots)
                if (round.Lead && b.Team != from.Team && round.Passed(b.Id, Movement.Eye(b.Bot!.State, Rules.KitOrFirst(b.Loadout).Movement, b.Bot.Brain.View.X), Rules.Body.Suppression.NearM) is { } distance)
                    b.Bot.Brain.Kick(b.Bot.Nerves.Miss(Rules.Body.Suppression, distance));
        }
        foreach (var (round, from) in _passing)
        {
            round.Step(_world!, Rules, [], Gravity, Dt);
            Unsettle(round, from);
        }
        _passing.RemoveAll(r => r.Round.Done);
        if (_botRounds.Count == 0) return;
        var bodies = _players.Values.Where(p => p.Alive).Select(p => new Body(p.Id, p.Pose, Rules.KitOrFirst(p.Loadout))).ToList();
        foreach (var (round, from) in _botRounds)
        {
            round.Step(_world!, Rules, bodies.Where(b => b.Id != from.Id).ToList(), Gravity, Dt, null, hit =>
            {
                if (_players.TryGetValue((byte)hit.Id, out var victim) && victim.Alive) Hurt(victim, from, round.Kit.Weapon.Sidearm ? 1 : 0, hit.Zone, hit.Speed);
            });
            if (_skirmish is not null || Mates.Any()) Unsettle(round, from);
        }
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
