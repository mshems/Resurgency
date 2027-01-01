using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;
using Resurgency.Sim;
using static Resurgency.Net.Protocol;

namespace Resurgency.Net;

public sealed record ServerOptions
{
    public int Port { get; init; } = DefaultPort;
    public string Password { get; init; } = "";
    public int MaxPlayers { get; init; } = 16;
    public required string ConfigFolder { get; init; }
    public bool Dummies { get; init; } = true;
    /// <summary>Which match file to play, such as "depot". Empty is the test yard.</summary>
    public string Match { get; init; } = "";
    /// <summary>A bot difficulty, such as "hard". Empty leaves it to the match file.</summary>
    public string Level { get; init; } = "";
    /// <summary>How many bots to keep alive at once in a round. 0 leaves it to the match file.</summary>
    public int Bots { get; init; }
    /// <summary>People on the players' side in co-op, with bots in the empty places. Below 0 leaves it to the match file.</summary>
    public int Team { get; init; } = -1;
    /// <summary>Report how busy the server is every ten seconds.</summary>
    public bool Report { get; init; }
    public Action<string> Log { get; init; } = _ => { };
}

/// <summary>
/// The match. Clients are trusted to move themselves and report hits. The server owns the settings,
/// health, spawning and score, and passes everything else along.
/// It uses no engine code and takes its time from the caller, so it runs the same on a Linux box, inside the game or in a test.
/// </summary>
public sealed partial class GameServer : IDisposable
{
    public sealed class Player
    {
        public required byte Id { get; init; }
        public required string Name { get; init; }
        public NetPeer? Peer { get; init; }
        public DummyStats? Dummy { get; init; }
        public Soldier? Bot { get; init; }
        /// <summary>1 for players on the same side, 2 for bots, 0 when everyone is on their own.</summary>
        public byte Team { get; set; }
        public string NextLoadout { get; set; } = "";
        public double SpawnedAt { get; set; }
        public Vector3 SpawnedFrom { get; set; }
        public required string Loadout { get; set; }
        public float Health { get; set; }
        public byte Life { get; set; }
        public bool Alive { get; set; }
        public double RespawnAt { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        /// <summary>Points this player stood in when they were taken.</summary>
        public int Taken { get; set; }
        public double ChangedSide { get; set; } = -100;
        public string Vote { get; set; } = "";
        public string LevelVote { get; set; } = "";
        public Pose Pose { get; set; }
        public uint PoseTime { get; set; }
        /// <summary>Moves the legs of bots and dummies. Players send their own.</summary>
        public Walker Walker { get; } = new();
        public bool PoseFresh { get; set; }
    }

    const int FirstBot = Protocol.FirstBot, FirstDummy = 200;
    readonly ServerOptions _options;
    readonly EventBasedNetListener _listener = new();
    readonly NetManager _net;
    readonly Dictionary<byte, Player> _players = [];
    readonly NetDataWriter _out = new();
    readonly Random _random = new();
    string _match, _level;
    double _now, _nextSend, _nextCheck;
    long _stamp;

    public Rules Rules { get; private set; }
    public string Problem { get; private set; } = "";
    public IReadOnlyCollection<Player> Players => _players.Values;
    public int Port => _net.LocalPort;

    public GameServer(ServerOptions options)
    {
        _options = options;
        (_match, _level) = (options.Match, options.Level);
        _stamp = ConfigStore.Stamp(options.ConfigFolder);
        Rules = Rules.Build(ConfigStore.Load(options.ConfigFolder), _match);
        _net = new NetManager(_listener) { AutoRecycle = true, DisconnectTimeout = 8000, EnableStatistics = options.Report };
        _listener.ConnectionRequestEvent += OnRequest;
        _listener.PeerDisconnectedEvent += (peer, info) => Leave(peer, info.Reason.ToString());
        _listener.NetworkReceiveEvent += OnMessage;
        if (!_net.Start(options.Port)) throw new IOException($"UDP port {options.Port} is already in use");
        AddDummies();
        PrepareRound();
    }

    /// <summary>The difficulty in play.</summary>
    public BotStats? BotStats { get; private set; }

    public void Dispose() => _net.Stop(true);

    readonly System.Diagnostics.Stopwatch _busy = new();
    double _reportAt = 10, _spent, _worst;
    long _sentBytes;
    int _ticks;

    /// <summary>Average and longest milliseconds of a tick since the last report.</summary>
    public (double Average, double Worst) Load => (_spent / Math.Max(1, _ticks), _worst);

    public void Tick(double now)
    {
        _busy.Restart();
        Run(now);
        var ms = _busy.Elapsed.TotalMilliseconds;
        (_spent, _worst, _ticks) = (_spent + ms, Math.Max(_worst, ms), _ticks + 1);
        if (now < _reportAt) return;
        if (_options.Report)
        {
            var bytes = _net.Statistics.BytesSent;
            _options.Log($"Load: {_spent / 100:0.0}% of one core, longest tick {_worst:0.0} ms, {Humans.Count()} players, {Bots.Count(b => b.Alive)} bots alive, sending {(bytes - _sentBytes) * 8 / 1e7:0.00} Mbit/s");
            _sentBytes = bytes;
        }
        (_reportAt, _spent, _worst, _ticks) = (now + 10, 0, 0, 0);
    }

    void Run(double now)
    {
        _now = now;
        _net.PollEvents();
        CheckSettings();
        foreach (var p in _players.Values.ToList())
        {
            if (!p.Alive && now >= p.RespawnAt && MayReturn(p)) Spawn(p);
            if (p.Dummy is not null && p.Alive) MoveDummy(p);
        }
        _smoke.Step(now);
        RunRound(now);
        if (now < _nextSend) return;
        _nextSend = Math.Max(_nextSend + SendInterval, now);
        SendPoses();
    }

    // ---- Joining and leaving ----

    void OnRequest(ConnectionRequest request)
    {
        try
        {
            var r = request.Data;
            if (r.GetString(8) != Magic) { request.RejectForce(); return; }
            var version = r.GetInt();
            if (version != Protocol.Version) { Refuse($"This server runs version {Protocol.Release}, which your copy cannot join. Use the same build. (Network version {Protocol.Version}, yours is {version}.)"); return; }
            if (r.GetString(100) != _options.Password) { Refuse("Wrong password."); return; }
            var name = Clean(r.GetString(100));
            var loadout = r.GetString(Pick.MaxLength);
            var id = Enumerable.Range(1, FirstBot - 1).First(i => !_players.ContainsKey((byte)i));
            if (_players.Values.Count(p => p.Peer is not null) >= _options.MaxPlayers) { Refuse("The server is full."); return; }
            var peer = request.Accept();
            if (peer is null) return;
            Join(new Player { Id = (byte)id, Name = name, Peer = peer, Loadout = Rules.KitOrFirst(loadout).Id, Team = SideFor() });
        }
        catch (Exception e) when (e is not ConfigException) { request.RejectForce(); }

        void Refuse(string why)
        {
            var w = new NetDataWriter();
            w.Put(why);
            request.Reject(w);
        }
    }

    static string Clean(string name)
    {
        name = Protocol.Clean(name, MaxName);
        return name.Length == 0 ? "Player" : name;
    }

    void Join(Player player)
    {
        _players[player.Id] = player;
        player.Peer!.Tag = player;
        Begin(ToClient.Welcome);
        _out.Put(player.Id);
        Send(player.Peer);
        SendSettings(player.Peer);
        foreach (var other in _players.Values)
        {
            Describe(other);
            if (other == player) SendAll(); else Send(player.Peer);
        }
        foreach (var other in _players.Values.Where(p => p.Alive))
        {
            WriteSpawn(other, other.Pose);
            Send(player.Peer);
        }
        _options.Log($"{player.Name} joined ({_players.Values.Count(p => p.Peer is not null)} online)");
        foreach (var cloud in _smoke.Clouds)
        {
            WriteBurst(0, 0, _smokeIds[cloud], cloud.Centre - new Vector3(0, cloud.Stats.RadiusM * 0.35f, 0), cloud.Age(_now));
            Send(player.Peer);
        }
        SendRound(player.Peer);
        SendVotes();
        Spawn(player);
        Balance();
    }

    void Leave(NetPeer peer, string why)
    {
        if (peer.Tag is not Player player || !_players.Remove(player.Id)) return;
        Begin(ToClient.Left);
        _out.Put(player.Id);
        SendAll();
        _options.Log($"{player.Name} left ({why})");
        SendVotes();
        if (Humans.Any()) Balance();
    }

    // ---- Messages ----

    void OnMessage(NetPeer peer, NetPacketReader r, byte channel, DeliveryMethod method)
    {
        if (peer.Tag is not Player from) return;
        try { Handle(from, r); }
        catch (Exception e) when (e is not ConfigException)
        {
            _options.Log($"Dropping {from.Name}: unreadable message ({e.Message})");
            peer.Disconnect();
        }
    }

    void Handle(Player from, NetDataReader r)
    {
        switch ((ToServer)r.GetByte())
        {
            case ToServer.Pose:
            {
                var life = r.GetByte();
                var time = r.GetUInt();
                var pose = r.GetPose();
                if (!from.Alive || life != from.Life) return;
                (from.Pose, from.PoseTime, from.PoseFresh) = (pose, time, true);
                break;
            }
            case ToServer.Shot:
            {
                var time = r.GetUInt();
                var slot = r.GetByte();
                Vector3 at = r.GetVector(), direction = r.GetVector();
                Begin(ToClient.Shot);
                _out.Put(from.Id); _out.Put(time); _out.Put(slot); _out.Put(at); _out.Put(direction);
                SendAll(except: from);
                HeardShot(from, slot, at, direction);
                break;
            }
            case ToServer.Hit:
            {
                byte id = r.GetByte(), life = r.GetByte(), slot = r.GetByte();
                var zone = (Zone)r.GetByte();
                var speed = r.GetNumber();
                if (!Enum.IsDefined(zone) || speed < 0 || speed > 3000) return;
                if (_players.TryGetValue(id, out var victim) && victim.Alive && victim.Life == life) Hurt(victim, from, slot, zone, speed);
                break;
            }
            case ToServer.Throw:
            {
                var key = r.GetByte();
                var id = r.GetString(MaxId);
                Vector3 at = r.GetVector(), velocity = r.GetVector();
                if (Rules.Catalog.Grenades.TryGetValue(id, out var stats)) Threw(from, key, id, stats, at, velocity);
                break;
            }
            case ToServer.Burst:
            {
                var key = r.GetByte();
                var id = r.GetString(MaxId);
                var at = r.GetVector();
                var hits = new List<(byte Id, byte Life, float Share)>();
                for (int n = r.GetByte(); n > 0; n--) hits.Add((r.GetByte(), r.GetByte(), Math.Clamp(r.GetNumber(), 0, 1)));
                if (Rules.Catalog.Grenades.TryGetValue(id, out var stats)) Went(from, key, id, stats, at, hits);
                break;
            }
            case ToServer.Vote:
                Voted(from, r.GetString(MaxId));
                break;
            case ToServer.Side:
                ChangeSide(from);
                break;
            case ToServer.Say:
            {
                bool team = r.GetBool();
                var line = Protocol.Clean(r.GetString(1000), MaxLine);
                if (line == "") return;
                Begin(ToClient.Said);
                _out.Put(from.Id); _out.Put(team); _out.Put(line);
                if (!team || from.Team == 0) SendAll();
                else foreach (var p in Humans.Where(p => p.Team == from.Team).ToList()) Send(p.Peer!);
                break;
            }
            case ToServer.Deploy:
                Redeploy(from, Rules.KitOrFirst(r.GetString(Pick.MaxLength)).Id);
                break;
        }
    }

    /// <summary>The client says what was hit and how fast. The damage comes from the server's own files.</summary>
    void Hurt(Player victim, Player from, int slot, Zone zone, float speed)
    {
        if (victim.Team != 0 && victim.Team == from.Team && victim != from) return;
        Hurt(victim, from, zone, Ballistics.Hit(Rules.KitOrFirst(from.Loadout).Held(slot).Ammo, Rules.KitOrFirst(victim.Loadout).Armor, Rules.Body, zone, speed), blast: false);
    }

    // ---- Grenades ----

    readonly Smoke _smoke = new();
    readonly Dictionary<Cloud, string> _smokeIds = [];

    void WriteBurst(byte from, byte key, string id, Vector3 at, float age)
    {
        Begin(ToClient.Burst);
        _out.Put(from); _out.Put(key); _out.Put(id); _out.Put(at); _out.Put(age);
    }

    /// <summary>A grenade left someone's hand. Everyone else shows its flight for themselves.</summary>
    void Threw(Player from, byte key, string id, GrenadeStats stats, Vector3 at, Vector3 velocity)
    {
        Begin(ToClient.Throw);
        _out.Put(from.Id); _out.Put(key); _out.Put(id); _out.Put(at); _out.Put(velocity);
        SendAll(except: from);
        if (_round is not null) _flying.Add(new(new Grenade(id, stats, at, velocity), from, key));
    }

    /// <summary>It went off. The thrower's game says who was in reach and how much of it; the damage comes from the server's files.</summary>
    void Went(Player from, byte key, string id, GrenadeStats stats, Vector3 at, IEnumerable<(byte Id, byte Life, float Share)> hits)
    {
        _flying.RemoveAll(f => f.From == from && f.Key == key);
        WriteBurst(from.Id, key, id, at, 0);
        SendAll(except: from);
        if (stats.Smoke is { } smoke)
        {
            foreach (var old in _smokeIds.Keys.Except(_smoke.Clouds).ToList()) _smokeIds.Remove(old);
            _smokeIds[_smoke.Add(smoke, at, _now)] = id;
        }
        if (stats.Blast is not { } blast) return;
        if (from.Team == 1 && _assault?.Blast(at, _world!) == true) _options.Log($"{from.Name} blew up the supplies at point {_assault.Point + 1}");
        foreach (var b in Bots.Where(b => b.Team != from.Team)) b.Bot!.Nerves.Blast(Rules.Body.Suppression, Vector3.Distance(b.Pose.Position, at), blast.RadiusM);
        foreach (var hit in hits)
            if (_players.TryGetValue(hit.Id, out var victim) && victim.Alive && victim.Life == hit.Life)
                Hurt(victim, from, Zone.Chest, Blast.Wound(blast, Rules.KitOrFirst(victim.Loadout).Armor, hit.Share), blast: true);
    }

    void Hurt(Player victim, Player from, Zone zone, Wound wound, bool blast)
    {
        // Nobody is hurt before the round starts or while the results are up.
        if (_round is { Phase: not Phase.Live }) return;
        if (victim.Team != 0 && victim.Team == from.Team && victim != from) return;
        victim.Health = MathF.Max(0, victim.Health - wound.Damage);
        bool died = victim.Health < 0.5f;
        if (died)
        {
            victim.Alive = false;
            victim.Deaths++;
            if (victim != from) from.Kills++;
            victim.RespawnAt = _now + (victim.Bot is not null && Rules.Match.Assault is { } a ? victim.Team == 2 ? a.BotRespawnS : a.TeamRespawnS : Rules.Match.RespawnS);
        }
        victim.Bot?.Brain.Hurt(from.Id, from.Pose.Position + new Vector3(0, 1.3f, 0), victim.Health);
        Begin(ToClient.Damage);
        _out.Put(victim.Id); _out.Put(from.Id); _out.Put((byte)zone); _out.Put(blast); _out.Put(wound.Damage); _out.Put(wound.Stopped);
        _out.Put(victim.Health); _out.Put(died); _out.Put((ushort)from.Kills); _out.Put((ushort)victim.Deaths);
        SendAll();
    }

    // ---- Spawning ----

    void Spawn(Player p)
    {
        var at = p.Dummy?.At ?? RoundSpawn(p) ?? PickSpawn(p);
        if (p.NextLoadout != "") (p.Loadout, p.NextLoadout) = (p.NextLoadout, "");
        (p.SpawnedAt, p.SpawnedFrom) = (_now, new(at[0], at[1], at[2]));
        p.Health = Rules.Body.Health;
        p.Life++;
        p.Alive = true;
        p.PoseFresh = false;
        p.Pose = new Pose { Position = new(at[0], at[1], at[2]), Yaw = at[3] * MathF.PI / 180, Height = Rules.KitOrFirst(p.Loadout).Movement.StandHeight, Grounded = true };
        p.Bot?.Spawn(p, Rules.KitOrFirst(p.Loadout), _now);
        WriteSpawn(p, p.Pose);
        SendAll();
    }

    /// <summary>The spawn point furthest from anyone alive, with some variety among the good ones.</summary>
    float[] PickSpawn(Player p)
    {
        var others = _players.Values.Where(o => o != p && o.Alive && o.Dummy is null).ToList();
        var points = Rules.Match.SpawnPoints;
        if (others.Count == 0) return points[0];
        float Room(float[] at) => others.Min(o => Vector3.Distance(o.Pose.Position, new(at[0], at[1], at[2])));
        var good = points.OrderByDescending(Room).Take(Math.Max(1, points.Length / 3)).ToArray();
        return good[_random.Next(good.Length)];
    }

    void AddDummies()
    {
        foreach (var id in _players.Values.Where(p => p.Dummy is not null).Select(p => p.Id).ToList())
        {
            _players.Remove(id);
            Begin(ToClient.Left);
            _out.Put(id);
            SendAll();
        }
        if (!_options.Dummies) return;
        foreach (var (dummy, i) in Rules.Match.Dummies.Take(40).Select((d, i) => (d, i)))
        {
            var p = new Player { Id = (byte)(FirstDummy + i), Name = dummy.Name, Dummy = dummy, Loadout = dummy.Loadout };
            _players[p.Id] = p;
            Describe(p);
            SendAll();
            Spawn(p);
        }
    }

    void MoveDummy(Player p)
    {
        var d = p.Dummy!;
        var yaw = d.At[3] * MathF.PI / 180;
        var pose = p.Pose;
        // Back and forth at a walking pace.
        var pace = d.WalkM > 0 ? 1.8f / d.WalkM : 0;
        var side = Movement.Right(yaw);
        pose.Position = new Vector3(d.At[0], d.At[1], d.At[2]) + side * (d.WalkM * MathF.Sin((float)(_now * pace % Math.Tau)));
        pose.Velocity = side * (d.WalkM * pace * MathF.Cos((float)(_now * pace % Math.Tau)));
        p.Walker.Step(ref pose, pose.Velocity, Rules.KitOrFirst(p.Loadout).Movement, Dt);
        (p.Pose, p.PoseTime, p.PoseFresh) = (pose, (uint)(_now * 1000), true);
    }

    // ---- Settings ----

    /// <summary>Picks up edited files while running. A broken file is reported and the old settings stay.</summary>
    void CheckSettings()
    {
        if (_now < _nextCheck) return;
        _nextCheck = _now + 0.5;
        var stamp = ConfigStore.Stamp(_options.ConfigFolder);
        if (stamp == _stamp) return;
        _stamp = stamp;
        try
        {
            var next = Rules.Build(ConfigStore.Load(_options.ConfigFolder), _match);
            static string Text(object? o) => System.Text.Json.JsonSerializer.Serialize(o);
            bool roundChanged = Text(next.Match.Assault) + Text(next.Match.Skirmish) != Text(Rules.Match.Assault) + Text(Rules.Match.Skirmish) || Text(next.Map) != Text(Rules.Map) || Text(Chosen(next)) != Text(BotStats);
            var dummiesChanged = System.Text.Json.JsonSerializer.Serialize(next.Match.Dummies) != System.Text.Json.JsonSerializer.Serialize(Rules.Match.Dummies);
            Rules = next;
            Problem = "";
            _options.Log("Settings reloaded");
            SendSettings(null);
            if (dummiesChanged) AddDummies();
            if (roundChanged) PrepareRound();
        }
        catch (Exception e) when (e is ConfigException or IOException)
        {
            Problem = e.Message;
            _options.Log("Settings problem, keeping the old ones: " + e.Message);
            SendSettings(null);
        }
    }

    void SendSettings(NetPeer? to)
    {
        Begin(ToClient.Settings);
        _out.Put(Problem);
        _out.Put(Rules.MatchId);
        _out.Put(BotStats?.Name ?? "");
        var pack = Rules.Store.Pack();
        _out.Put(pack.Length);
        _out.Put(pack);
        if (to is null) SendAll(); else Send(to);
    }

    // ---- Writing ----

    void Begin(ToClient kind) { _out.Reset(); _out.Put((byte)kind); }

    void Describe(Player p)
    {
        Begin(ToClient.Joined);
        _out.Put(p.Id); _out.Put(p.Name); _out.Put(p.Team); _out.Put(p.Loadout); _out.Put((ushort)p.Kills); _out.Put((ushort)p.Deaths); _out.Put((byte)p.Taken);
    }

    void WriteSpawn(Player p, in Pose at)
    {
        Begin(ToClient.Spawned);
        _out.Put(p.Id); _out.Put(p.Life); _out.Put(p.Loadout); _out.Put(p.Health); _out.Put(at);
    }

    /// <summary>How many people go in one packet: as many as fit in what a line surely carries whole, all of them on top of a wall, where a pose takes the most.</summary>
    public const int PosesTogether = 13;

    void SendPoses()
    {
        var fresh = _players.Values.Where(p => p.Alive && p.PoseFresh).ToList();
        foreach (var group in fresh.Chunk(PosesTogether))
        {
            Begin(ToClient.Poses);
            _out.Put((byte)group.Length);
            foreach (var p in group)
            {
                _out.Put(p.Id); _out.Put(p.Life); _out.Put(p.PoseTime); _out.Put(p.Pose);
                p.PoseFresh = false;
            }
            _net.SendToAll(_out, DeliveryMethod.Unreliable);
        }
    }

    void Send(NetPeer to) => to.Send(_out, DeliveryMethod.ReliableOrdered);

    void SendAll(Player? except = null)
    {
        foreach (var p in _players.Values)
            if (p.Peer is not null && p != except) Send(p.Peer);
    }
}
