using System.Numerics;

using LiteNetLib;
using LiteNetLib.Utils;
using Resurgency.Sim;
using static Resurgency.Net.Protocol;

namespace Resurgency.Net;

/// <summary>What this client knows about a player, itself included.</summary>
public sealed class Peer
{
    public required byte Id { get; init; }
    public string Name { get; set; } = "";
    public byte Team { get; set; }
    public bool IsBot => Id is >= 100 and < 200;
    public string Loadout { get; set; } = "";
    public byte Life { get; set; }
    public bool Alive { get; set; }
    public float Health { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    /// <summary>Points this player stood in when they were taken.</summary>
    public int Taken { get; set; }
    public Track Track { get; } = new();
}

public readonly record struct RemoteShot(byte From, int Slot, Vector3 At, Vector3 Direction);

public readonly record struct DamageNews(Peer Victim, Peer? From, Zone Zone, float Amount, bool Stopped, bool Died, bool Blast = false);

/// <param name="Key">Tells one thrower's grenades apart.</param>
public readonly record struct ThrowNews(byte From, byte Key, string Id, Vector3 At, Vector3 Velocity);

/// <param name="Age">Seconds since it went off, for smoke that was already there.</param>
public readonly record struct BurstNews(byte From, byte Key, string Id, Vector3 At, float Age);

/// <summary>One player's connection to a server. Has no engine code; the game and the tests use the same one.</summary>
public sealed class GameClient : IDisposable
{
    readonly EventBasedNetListener _listener = new();
    readonly NetManager _net;
    readonly NetDataWriter _out = new();
    readonly Dictionary<byte, Peer> _players = [];
    readonly List<(double At, RemoteShot Shot)> _waiting = [];
    NetPeer? _server;
    byte _id;
    double _now, _nextPose;

    public Rules? Rules { get; private set; }
    public Peer? Me => _players.GetValueOrDefault(_id);
    public IReadOnlyDictionary<byte, Peer> Players => _players;
    public bool Joined => Rules is not null && Me is not null;
    public int PingMs { get; private set; }
    public RoundState Round { get; private set; }
    /// <summary>The name of the bot difficulty the server plays.</summary>
    public string Level { get; private set; } = "";
    readonly Dictionary<byte, (string Match, string Level)> _votes = [];
    /// <summary>Who wants to play which match next, and against which bots. Empty where they have not chosen.</summary>
    public IReadOnlyDictionary<byte, (string Match, string Level)> Votes => _votes;
    /// <summary>The co-op round moved on. Gives the state before and after.</summary>
    public event Action<RoundState, RoundState>? RoundChanged;

    public event Action<string>? Disconnected;
    /// <summary>New settings arrived. The text is a problem with the server's files, or empty.</summary>
    public event Action<string>? SettingsChanged;
    public event Action<Peer, Pose>? Spawned;
    public event Action<Peer>? PlayerLeft;
    public event Action<RemoteShot>? ShotSeen;
    public event Action<DamageNews>? Damaged;
    public event Action<ThrowNews>? ThrowSeen;
    public event Action<BurstNews>? BurstSeen;
    /// <summary>Someone typed a line. True when only their side can read it.</summary>
    public event Action<Peer, string, bool>? Said;

    public GameClient()
    {
        _net = new NetManager(_listener) { AutoRecycle = true, DisconnectTimeout = 8000 };
        _listener.NetworkReceiveEvent += (_, r, _, _) => Handle(r);
        _listener.NetworkLatencyUpdateEvent += (_, ms) => PingMs = ms * 2;
        _listener.PeerDisconnectedEvent += (_, info) =>
        {
            _server = null;
            var why = info.AdditionalData is { AvailableBytes: > 0 } r ? r.GetString(300) : "";
            Disconnected?.Invoke(why.Length > 0 ? why : info.Reason switch
            {
                DisconnectReason.ConnectionFailed => "No answer from the server. Check the address, and that UDP port is open.",
                DisconnectReason.Timeout => "The connection was lost.",
                DisconnectReason.UnknownHost => "That address was not found.",
                DisconnectReason.RemoteConnectionClose => "The server closed the connection.",
                _ => $"Disconnected ({info.Reason}).",
            });
        };
    }

    public void Connect(string address, int port, string name, string password, string loadout, int version = Protocol.Version)
    {
        _net.Start();
        _server = _net.Connect(address, port, Hello(name, password, loadout, version));
    }

    public void Dispose() => _net.Stop(true);

    public void Poll(double now)
    {
        _now = now;
        _net.PollEvents();
        // Shots wait until the shooter, who is shown slightly late, reaches the moment of firing.
        for (int i = 0; i < _waiting.Count; i++)
        {
            var (at, shot) = _waiting[i];
            if (_players.TryGetValue(shot.From, out var from) && from.Track.Ready && from.Track.Showing(now) < at && at - from.Track.Showing(now) < 0.5) continue;
            _waiting.RemoveAt(i--);
            ShotSeen?.Invoke(shot);
        }
    }

    // ---- Sending ----

    static uint Clock(double now) => (uint)(now * 1000);

    /// <summary>Call every tick; it sends at the network rate.</summary>
    public void SendPose(in Pose pose, double now)
    {
        if (Me is not { Alive: true } me || now < _nextPose) return;
        _nextPose = Math.Max(_nextPose + SendInterval, now);
        Begin(ToServer.Pose);
        _out.Put(me.Life); _out.Put(Clock(now)); _out.Put(pose);
        _server?.Send(_out, DeliveryMethod.Unreliable);
    }

    /// <param name="slot">Which weapon fired: 0 primary, 1 sidearm.</param>
    public void SendShot(int slot, Vector3 at, Vector3 direction, double now)
    {
        Begin(ToServer.Shot);
        _out.Put(Clock(now)); _out.Put((byte)slot); _out.Put(at); _out.Put(direction);
        Send();
    }

    /// <param name="life">The victim's life when hit, so a late report cannot hurt them after they respawn.</param>
    public void SendHit(byte victim, byte life, Zone zone, float speed, int slot = 0)
    {
        Begin(ToServer.Hit);
        _out.Put(victim); _out.Put(life); _out.Put((byte)slot); _out.Put((byte)zone); _out.Put(speed);
        Send();
    }

    public void SendThrow(byte key, string id, Vector3 at, Vector3 velocity)
    {
        Begin(ToServer.Throw);
        _out.Put(key); _out.Put(id); _out.Put(at); _out.Put(velocity);
        Send();
    }

    /// <summary>One of your own grenades went off, and this is who it reached.</summary>
    public void SendBurst(byte key, string id, Vector3 at, IReadOnlyList<BlastHit> hits)
    {
        var known = hits.Where(h => _players.ContainsKey((byte)h.Id)).ToList();
        Begin(ToServer.Burst);
        _out.Put(key); _out.Put(id); _out.Put(at); _out.Put((byte)known.Count);
        foreach (var h in known) { _out.Put((byte)h.Id); _out.Put(_players[(byte)h.Id].Life); _out.Put(h.Share); }
        Send();
    }

    /// <summary>While the results are up: play this match, or this bot difficulty, next.</summary>
    public void Vote(string match)
    {
        Begin(ToServer.Vote);
        _out.Put(match);
        Send();
    }

    /// <summary>Text chat, to everyone or to your own side.</summary>
    public void Say(string line, bool team = false)
    {
        Begin(ToServer.Say);
        _out.Put(team); _out.Put(Clean(line, MaxLine));
        Send();
    }

    /// <summary>In a round between two sides, go over to the other one.</summary>
    public void ChangeSide()
    {
        Begin(ToServer.Side);
        Send();
    }

    /// <summary>Respawn now with this loadout.</summary>
    public void Deploy(string loadout)
    {
        Begin(ToServer.Deploy);
        _out.Put(loadout);
        Send();
    }

    void Begin(ToServer kind) { _out.Reset(); _out.Put((byte)kind); }
    void Send() => _server?.Send(_out, DeliveryMethod.ReliableOrdered);

    // ---- Receiving ----

    void Handle(NetDataReader r)
    {
        switch ((ToClient)r.GetByte())
        {
            case ToClient.Welcome:
                _id = r.GetByte();
                break;
            case ToClient.Settings:
            {
                var problem = r.GetString();
                var match = r.GetString();
                Level = r.GetString();
                var pack = new byte[r.GetInt()];
                r.GetBytes(pack, pack.Length);
                Rules = Rules.Build(ConfigStore.Unpack(pack), match);
                SettingsChanged?.Invoke(problem);
                break;
            }
            case ToClient.Joined:
            {
                var id = r.GetByte();
                if (!_players.TryGetValue(id, out var p)) _players[id] = p = new Peer { Id = id };
                (p.Name, p.Team, p.Loadout, p.Kills, p.Deaths, p.Taken) = (r.GetString(), r.GetByte(), r.GetString(), r.GetUShort(), r.GetUShort(), r.GetByte());
                break;
            }
            case ToClient.Left:
                if (_players.Remove(r.GetByte(), out var gone)) PlayerLeft?.Invoke(gone);
                break;
            case ToClient.Spawned:
            {
                if (!_players.TryGetValue(r.GetByte(), out var p)) return;
                p.Life = r.GetByte();
                p.Loadout = r.GetString();
                p.Health = r.GetFloat();
                p.Alive = true;
                p.Track.Clear();
                Spawned?.Invoke(p, r.GetPose());
                break;
            }
            case ToClient.Poses:
                for (int n = r.GetByte(); n > 0; n--)
                {
                    byte id = r.GetByte(), life = r.GetByte();
                    var time = r.GetUInt();
                    var pose = r.GetPose();
                    if (id != _id && _players.TryGetValue(id, out var p) && p.Life == life) p.Track.Add(time / 1000.0, pose, _now);
                }
                break;
            case ToClient.Shot:
            {
                var from = r.GetByte();
                var time = r.GetUInt() / 1000.0;
                _waiting.Add((time, new(from, r.GetByte(), r.GetVector(), r.GetVector())));
                break;
            }
            case ToClient.Throw:
                ThrowSeen?.Invoke(new(r.GetByte(), r.GetByte(), r.GetString(), r.GetVector(), r.GetVector()));
                break;
            case ToClient.Burst:
                BurstSeen?.Invoke(new(r.GetByte(), r.GetByte(), r.GetString(), r.GetVector(), r.GetFloat()));
                break;
            case ToClient.Round:
            {
                var before = Round;
                Round = new((Phase)r.GetByte(), r.GetByte(), r.GetFloat(), r.GetBool(), r.GetFloat(), r.GetUShort(), r.GetByte(), r.GetFloat(), Holding: r.GetBool(), Wave: r.GetByte());
                if (r.GetByte() is > 0 and var points)
                {
                    var held = new PointState[points];
                    for (int i = 0; i < points; i++) held[i] = new(r.GetByte(), r.GetByte(), r.GetFloat(), r.GetBool());
                    Round = Round with { Skirmish = new(held, r.GetByte(), r.GetByte(), r.GetFloat(), r.GetFloat()) };
                }
                RoundChanged?.Invoke(before, Round);
                break;
            }
            case ToClient.Said:
            {
                var who = _players.GetValueOrDefault(r.GetByte());
                bool team = r.GetBool();
                var line = r.GetString();
                if (who is not null) Said?.Invoke(who, line, team);
                break;
            }
            case ToClient.Votes:
                _votes.Clear();
                for (int n = r.GetByte(); n > 0; n--) _votes[r.GetByte()] = (r.GetString(), r.GetString());
                break;
            case ToClient.Damage:
            {
                byte victimId = r.GetByte(), fromId = r.GetByte();
                var zone = (Zone)r.GetByte();
                bool blast = r.GetBool();
                float amount = r.GetFloat();
                bool stopped = r.GetBool();
                float health = r.GetFloat();
                bool died = r.GetBool();
                int kills = r.GetUShort(), deaths = r.GetUShort();
                if (!_players.TryGetValue(victimId, out var victim)) return;
                var from = _players.GetValueOrDefault(fromId);
                (victim.Health, victim.Deaths) = (health, deaths);
                if (from is not null) from.Kills = kills;
                if (died) victim.Alive = false;
                Damaged?.Invoke(new(victim, from, zone, amount, stopped, died, blast));
                break;
            }
        }
    }
}
