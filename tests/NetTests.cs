using System.Diagnostics;
using System.Numerics;
using Resurgency.Net;
using Resurgency.Sim;
using Xunit;

/// <summary>A real server and real clients talking over UDP on this machine.</summary>
public sealed class Session : IDisposable
{
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly List<IDisposable> _open = [];
    public readonly List<GameClient> Clients = [];
    public GameServer Server { get; }
    public BadLine? Line { get; }
    public double Now => _clock.Elapsed.TotalSeconds;

    public Session(int oneWayMs = 0, int jitterMs = 0, double loss = 0, string password = "", string? config = null, int max = 16, string match = "", int team = -1)
    {
        Server = new GameServer(new() { Port = 0, Password = password, ConfigFolder = config ?? Shipped.Folder, Dummies = false, MaxPlayers = max, Match = match, Team = team });
        _open.Add(Server);
        if (oneWayMs > 0 || loss > 0) _open.Add(Line = new BadLine(Server.Port, oneWayMs, jitterMs, loss));
    }

    public GameClient Join(string name, string password = "", string loadout = "loadout.rifleman", int version = Protocol.Version)
    {
        var client = new GameClient();
        _open.Add(client);
        Clients.Add(client);
        client.Connect("127.0.0.1", Line?.Port ?? Server.Port, name, password, loadout, version);
        return client;
    }

    /// <summary>Runs everything until the condition holds, or fails.</summary>
    public void Until(Func<bool> done, double seconds = 5, Action? each = null)
    {
        var end = Now + seconds;
        while (!done())
        {
            Assert.True(Now < end, "Timed out");
            Tick(each);
        }
    }

    public void For(double seconds, Action? each = null) { for (var end = Now + seconds; Now < end;) Tick(each); }

    void Tick(Action? each)
    {
        Server.Tick(Now);
        foreach (var c in Clients) c.Poll(Now);
        each?.Invoke();
        Thread.Sleep(2);
    }

    public void Dispose() { for (int i = _open.Count - 1; i >= 0; i--) _open[i].Dispose(); }
}

public class NetTests
{
    static Pose At(float x, float z, float speed = 0) =>
        new() { Position = new(x, 0, z), Velocity = new(speed, 0, 0), Height = 1.75f, Grounded = true };

    [Fact]
    public void TheReleaseIsASemanticVersion() =>
        Assert.Matches(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$", Protocol.Release);

    [Fact]
    public void WrongPasswordVersionAndFullServerAreExplained()
    {
        using var s = new Session(password: "tea", max: 1);
        string wrong = "", old = "", full = "";
        s.Join("a", "coffee").Disconnected += w => wrong = w;
        s.Join("b", "tea", version: 999).Disconnected += w => old = w;
        s.Until(() => wrong != "" && old != "");
        Assert.Contains("password", wrong);
        Assert.Contains($"version {Protocol.Release},", old);
        var ok = s.Join("c", "tea");
        s.Until(() => ok.Joined);
        s.Join("d", "tea").Disconnected += w => full = w;
        s.Until(() => full != "");
        Assert.Contains("full", full);
    }

    [Fact]
    public void PlayersSeeEachOtherJoinMoveAndLeave()
    {
        using var s = new Session();
        var a = s.Join("Ana");
        var b = s.Join("Ben", loadout: "loadout.breacher");
        s.Until(() => a.Players.Count == 2 && b.Players.Count == 2 && b.Joined);
        Assert.Equal("Ben", a.Players[b.Me!.Id].Name);
        Assert.Equal("loadout.breacher", a.Players[b.Me.Id].Loadout);
        s.Until(() => a.Players[b.Me.Id].Track is { Ready: true } t && Vector3.Distance(t.At(s.Now).Position, new(3, 0, -7)) < 0.01f, each: () => b.SendPose(At(3, -7), s.Now));
        byte gone = 0;
        a.PlayerLeft += p => gone = p.Id;
        var id = b.Me.Id;
        b.Dispose();
        s.Until(() => gone == id, 3);
        Assert.Single(a.Players);
    }

    [Fact]
    public void ChatReachesEveryoneCleaned()
    {
        using var s = new Session();
        var (a, b) = (s.Join("Ana"), s.Join("Ben"));
        var heard = new List<string>();
        b.Said += (who, line, team) => heard.Add($"{who.Name}|{line}|{team}");
        a.Said += (who, line, _) => heard.Add($"own {who.Name}|{line}");
        s.Until(() => a.Players.Count == 2 && b.Players.Count == 2 && b.Joined);
        a.Say("  \n\t ");
        a.Say("push\nnow " + new string('x', 400));
        s.Until(() => heard.Count == 2);
        s.For(0.2);
        Assert.Equal(2, heard.Count);
        var line = "pushnow " + new string('x', 152);
        Assert.Contains($"Ana|{line}|False", heard);
        Assert.Contains($"own Ana|{line}", heard);
    }

    [Fact]
    public void ServerFilesReplaceTheClients()
    {
        var folder = Directory.CreateTempSubdirectory("resurgency").FullName;
        foreach (var f in Directory.EnumerateFiles(Shipped.Folder, "*.json", SearchOption.AllDirectories))
        {
            var to = Path.Combine(folder, Path.GetRelativePath(Shipped.Folder, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        var movement = Path.Combine(folder, "movement", "infantry.json");
        var original = File.ReadAllText(movement);
        File.WriteAllText(movement, original.Replace("\"run_speed\": 4.6", "\"run_speed\": 5.5"));
        using var s = new Session(config: folder);
        var a = s.Join("Ana");
        s.Until(() => a.Joined);
        float Run() => a.Rules!.Kits["loadout.rifleman"].Movement.RunSpeed;
        Assert.Equal(5.5f, Run());

        // An edit reaches connected players; a mistake is reported and changes nothing.
        string problem = "";
        a.SettingsChanged += p => problem = p;
        File.WriteAllText(movement, original.Replace("\"run_speed\": 4.6", "\"run_speed\": 3.5"));
        s.Until(() => Run() == 3.5f);
        File.WriteAllText(movement, original.Replace("\"run_speed\"", "\"run_sped\""));
        s.Until(() => problem != "");
        Assert.Contains("movement/infantry.json:7", problem);
        Assert.Equal(3.5f, Run());
        Directory.Delete(folder, true);
    }

    [Fact]
    public void ShootingHurtsKillsScoresAndRespawns()
    {
        using var s = new Session();
        var a = s.Join("Ana");
        var b = s.Join("Ben", loadout: "loadout.breacher");
        s.Until(() => a.Players.Count == 2 && a.Joined && b.Me is { Alive: true });
        var victim = a.Players[b.Me!.Id];
        s.Until(() => victim.Alive);
        byte life = victim.Life;
        int spawns = 0;
        b.Spawned += (p, _) => { if (p == b.Me) spawns++; };

        a.SendHit(victim.Id, life, Zone.Chest, 796); // heavy plates stop ball from a carbine
        s.Until(() => b.Me.Health < 100);
        Assert.InRange(b.Me.Health, 94, 95.1f);
        a.SendHit(victim.Id, life, Zone.Head, 796);
        // The shooter may hear of it a moment after the victim does.
        s.Until(() => !b.Me.Alive && a.Me!.Kills > 0 && victim.Deaths > 0);
        Assert.Equal(1, a.Me!.Kills);
        Assert.Equal(1, victim.Deaths);

        a.SendHit(victim.Id, life, Zone.Head, 796); // late report for the old life
        s.Until(() => spawns == 1, 5);
        s.For(0.2);
        Assert.Equal(100, b.Me.Health);
        Assert.Equal(1, a.Me.Kills);
    }

    [Fact]
    public void ChangingLoadoutRedeploys()
    {
        using var s = new Session();
        var a = s.Join("Ana");
        s.Until(() => a.Me is { Alive: true } && a.Joined);
        a.Deploy("loadout.quiet");
        s.Until(() => a.Me!.Loadout == "loadout.quiet");
        a.Deploy("loadout.nonsense");
        s.Until(() => a.Me!.Life >= 3);
        Assert.Contains(a.Me!.Loadout, a.Rules!.Kits.Keys);
    }

    [Fact]
    public void ASelfMadeKitAndSidearmHitsGoThroughTheServer()
    {
        using var s = new Session();
        var a = s.Join("Ana");
        var mine = "my:weapon.corvane_marksman,ammo.heavy_rifle_ap,attachment.scope_3x;weapon.wren_pistol,ammo.pistol_hp;armor.none";
        var b = s.Join("Ben", loadout: mine);
        s.Until(() => a.Players.Count == 2 && a.Joined && b.Me is { Alive: true } && a.Players[b.Me.Id].Alive);
        var victim = a.Players[b.Me!.Id];
        Assert.Equal(mine, victim.Loadout);
        a.SendHit(victim.Id, victim.Life, Zone.Legs, 370, slot: 1); // the rifleman's pistol: 30 x 0.75
        s.Until(() => b.Me.Health < 100);
        Assert.Equal(77.5f, b.Me.Health, 1);
        RemoteShot? seen = null;
        a.ShotSeen += shot => seen = shot;
        b.SendShot(1, new(1, 2, 3), new(0, 0, -1), s.Now);
        s.Until(() => seen is not null);
        Assert.Equal(1, seen!.Value.Slot);
    }

    /// <summary>One player in a real co-op round: bots arrive on the other side, cannot be hurt by each other, and find an intruder.</summary>
    [Fact]
    public void BotsDefendAgainstAnIntruder()
    {
        using var s = new Session(match: "depot");
        var a = s.Join("Ana", loadout: "loadout.scout");
        s.Until(() => a.Joined && a.Me!.Alive && a.Round.Phase == Phase.Live && a.Players.Values.Count(p => p.IsBot && p.Alive) == 5, 12);
        Assert.Equal((1, 0, 6), (a.Me!.Team, a.Round.Point, a.Round.Respawns));
        var bots = a.Players.Values.Where(p => p.IsBot).ToList();
        Assert.All(bots, b => Assert.Equal(2, b.Team));
        // Stand in the open in front of the gatehouse until they deal with it.
        var pose = new Pose { Position = new(0, 0, 11), Yaw = 0, Height = 1.75f, Grounded = true };
        // A shot into the ground behind now and then makes sure they know: someone silent may go unseen for a long time.
        double fired = 0;
        s.Until(() => a.Me.Deaths > 0, 25, () =>
        {
            a.SendPose(pose, s.Now);
            if (s.Now - fired < 2) return;
            fired = s.Now;
            a.SendShot(0, pose.Position + new Vector3(0, 1.6f, 0), Vector3.Normalize(new(0, -1, 1)), s.Now);
        });
        Assert.Contains(bots, b => b.Kills > 0);
        s.Until(() => a.Me.Alive, 9);
        s.Until(() => a.Round.Respawns == 5, 2);

        // And they can be killed; a replacement uses up the reserve.
        var left = a.Round.BotsLeft;
        var victim = bots.First(b => b.Alive);
        // Bots pick their kits at random and some helmets stop this round, so keep hitting until it is down.
        for (int i = 0; i < 20; i++) a.SendHit(victim.Id, victim.Life, Zone.Head, 796);
        s.Until(() => a.Me.Kills == 1 && a.Round.BotsLeft == left - 1);
    }

    /// <summary>A frag beside the crates wins the point for everyone, wherever they stand.</summary>
    [Fact]
    public void AFragDestroysSuppliesInARaid()
    {
        using var s = new Session(match: "market_raid");
        var a = s.Join("Ana");
        var b = s.Join("Ben");
        s.Until(() => a.Round.Phase == Phase.Live && b.Round.Phase == Phase.Live, 12);
        var point = a.Rules!.Match.Assault!.Points[0];
        var beside = point.OnSupplies(new(point.At[0], 0.05f, point.At[2])) + new Vector3(0.5f, 0, 0);
        a.SendBurst(1, "grenade.smoke", beside, []);
        a.SendBurst(2, "grenade.frag", beside + new Vector3(0, 0, 9), []);
        var until = s.Now + 0.5;
        s.Until(() => s.Now > until);
        Assert.Equal(0, a.Round.Point);
        a.SendBurst(3, "grenade.frag", beside, []);
        s.Until(() => a.Round.Point == 1 && b.Round.Point == 1);
        Assert.False(a.Round.Holding);
    }

    [Fact]
    public void AFriendWhoJoinsDuringTheCountdownBringsMoreBots()
    {
        using var s = new Session(match: "depot");
        var a = s.Join("Ana");
        s.Until(() => a.Round.Phase == Phase.Ready && a.Players.Values.Count(p => p.IsBot) == 5);
        var b = s.Join("Ben");
        s.Until(() => b.Round.Phase == Phase.Live && b.Players.Values.Count(p => p.IsBot) == 7, 12);
        Assert.Equal(8, b.Round.Respawns);
    }

    [Fact]
    public void ARoundCanBeFilledWithManyBotsOfAChosenLevel()
    {
        Assert.Equal(["Easy", "Regular", "Hard", "Veteran"], Rules.Levels(ConfigStore.Load(Shipped.Folder)).Select(l => l.Name));
        using var server = new GameServer(new() { Port = 0, ConfigFolder = Shipped.Folder, Match = "market", Level = "hard", Bots = 32 });
        using var a = new GameClient();
        a.Connect("127.0.0.1", server.Port, "Ana", "", "loadout.rifleman");
        var clock = Stopwatch.StartNew();
        while (a.Players.Values.Count(p => p.IsBot && p.Alive) < 32)
        {
            Assert.True(clock.Elapsed.TotalSeconds < 10, "Timed out");
            server.Tick(clock.Elapsed.TotalSeconds);
            a.Poll(clock.Elapsed.TotalSeconds);
            Thread.Sleep(2);
        }
        Assert.Equal("Hard", a.Level);
        Assert.True(server.CurrentRound!.Reinforcements >= 24);
        // Each has room of its own.
        var at = server.Players.Where(p => p.Bot is not null).Select(p => p.SpawnedFrom).ToList();
        Assert.All(at, x => Assert.Equal(1, at.Count(y => Vector3.Distance(x, y) < 0.5f)));
    }

    /// <summary>A copy of the shipped files with quick rounds and no bots.</summary>
    static string QuickRounds(string counter = "0")
    {
        var folder = Directory.CreateTempSubdirectory("resurgency").FullName;
        foreach (var file in Directory.GetFiles(Shipped.Folder, "*.json", SearchOption.AllDirectories))
        {
            var to = Path.Combine(folder, Path.GetRelativePath(Shipped.Folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            var text = File.ReadAllText(file);
            if (text.Contains("\"assault\""))
                foreach (var (name, value) in new[] { ("bots", "0"), ("bots_per_extra_player", "0"), ("reinforcements", "0"), ("reinforcements_per_extra_player", "0"), ("start_s", "1"), ("take_s", "0.5"), ("counter_chance", counter), ("counter_delay_s", "0.5"), ("counter_s", "2") })
                    text = System.Text.RegularExpressions.Regex.Replace(text, $"\"{name}\": [0-9.]+", $"\"{name}\": {value}");
            File.WriteAllText(to, text);
        }
        return folder;
    }

    [Fact]
    public void ARoundEndsInAVoteForTheNextMatch()
    {
        var folder = QuickRounds();
        try
        {
            using var s = new Session(config: folder, match: "depot");
            var a = s.Join("Ana");
            var b = s.Join("Ben");
            s.Until(() => a.Joined && b.Joined && a.Players.Count == 2 && a.Round.Phase == Phase.Ready && a.Me!.Alive && b.Me!.Alive);
            // Nobody can be hurt before it starts.
            a.SendHit(a.Me!.Id, a.Me.Life, Zone.Head, 800);
            a.Vote("match.market");
            s.Until(() => a.Round.Phase == Phase.Live);
            Assert.True(a.Me.Alive && a.Votes.Count == 0);
            // One of them stands in each point until the round is won.
            s.Until(() => b.Round.Phase == Phase.Won, 15, () =>
            {
                var at = a.Rules!.Match.Assault!.Points[Math.Min(a.Round.Point, 2)].At;
                a.SendPose(new Pose { Position = new(at[0], at[1], at[2]), Height = 1.75f, Grounded = true }, s.Now);
            });
            s.Until(() => b.Players[a.Me!.Id].Taken == 3);
            Assert.Equal((3, 0), (b.Round.Point, b.Me!.Taken));

            a.Vote("match.nothing");
            a.Vote("match.yard");
            a.Vote("match.market");
            s.Until(() => b.Votes.Count == 1);
            Assert.Equal(("match.market", ""), b.Votes[a.Me!.Id]);
            a.Vote("bot.veteran");
            s.Until(() => b.Votes[a.Me.Id].Level == "bot.veteran");
            Assert.True(b.Round.NextIn > 10);
            // Once everyone has chosen, it does not wait.
            b.Vote("match.market");
            s.Until(() => b.Rules!.MatchId == "match.market" && b.Round.Phase == Phase.Ready && b.Me!.Alive);
            Assert.Equal((0, 0, 0), (b.Players[a.Me!.Id].Taken, b.Votes.Count, b.Round.Point));
            Assert.Equal((1, "Veteran"), (b.Me!.Team, b.Level));
            s.Until(() => a.Round.Phase == Phase.Live);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void BotsFillPlacesOnThePlayersSideAndAPointCanBeHeld()
    {
        var folder = QuickRounds(counter: "1");
        try
        {
            using var s = new Session(config: folder, match: "depot", team: 3);
            var a = s.Join("Ana");
            IEnumerable<Peer> Mates() => a.Players.Values.Where(p => p.Id >= 100 && p.Team == 1);
            s.Until(() => a.Joined && Mates().Count() == 2);
            var b = s.Join("Ben");
            s.Until(() => b.Joined && Mates().Count() == 1 && a.Round.Phase == Phase.Live);
            void Stand()
            {
                var at = a.Rules!.Match.Assault!.Points[0].At;
                a.SendPose(new Pose { Position = new(at[0], at[1], at[2]), Height = 1.75f, Grounded = true }, s.Now);
            }
            s.Until(() => a.Round.Holding, 5, Stand);
            Assert.Equal((0, 1), (a.Round.Point, a.Me!.Taken));
            // Nobody comes in this one, so the point is kept.
            s.Until(() => a.Round.Point == 1, 5, Stand);
            Assert.False(a.Round.Holding);
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>The gate for milestone 2: 100 ms round trip with 2% loss.</summary>
    [Fact]
    public void MovementStaysSmoothOnABadLine()
    {
        using var s = new Session(oneWayMs: 45, jitterMs: 10, loss: 0.02);
        var a = s.Join("Ana");
        var b = s.Join("Ben");
        s.Until(() => a.Players.Count == 2 && b.Joined && b.Me is { Alive: true }, 8);
        var kit = b.Rules!.Kits["loadout.rifleman"];
        var world = BoxWorld.Flat();
        PlayerState online = PlayerState.Spawn(default, kit.Movement), offline = online;
        var seen = a.Players[b.Me!.Id].Track;
        double start = s.Now, next = start;
        var path = new List<(double Time, float X)>();
        var shown = new List<(double Time, float X, float Real)>();
        int ticks = 0;
        s.For(5, () =>
        {
            while (next <= s.Now)
            {
                // Sprint one way, then the other, with a stop between.
                var c = new Command { Yaw = (ticks / 90) % 2 == 0 ? 0 : MathF.PI, Forward = ticks % 90 < 75 ? 1 : 0 };
                Movement.Step(ref online, c, kit.Movement, kit.CarriedKg, world, 1 / 60f);
                b.SendPose(Pose.Of(online, default(GunState), c.Yaw, 0), next);
                path.Add((next, online.Position.Z));
                ticks++;
                next += 1 / 60.0;
            }
            if (seen.Ready && s.Now - start > 1)
            {
                var at = seen.Showing(s.Now);
                var i = path.FindIndex(p => p.Time >= at);
                if (i > 0) shown.Add((s.Now, seen.At(s.Now).Position.Z, path[i].X));
            }
        });
        // The mover: identical to playing alone, because nothing online corrects it.
        for (int t = 0; t < ticks; t++)
            Movement.Step(ref offline, new Command { Yaw = (t / 90) % 2 == 0 ? 0 : MathF.PI, Forward = t % 90 < 75 ? 1 : 0 }, kit.Movement, kit.CarriedKg, world, 1 / 60f);
        Assert.Equal(offline.Position, online.Position);

        // The watcher: close to the true path, with no jumps.
        Assert.True(shown.Count > 500);
        Assert.True(s.Line!.Lost > 0);
        var worst = shown.Max(p => MathF.Abs(p.X - p.Real));
        Assert.True(worst < 0.35f, $"off the true path by {worst:0.00} m");
        // Judge speed over windows of at least 30 ms, so a busy test machine does not count as a jump.
        for (int i = 0, j = 0; i < shown.Count; i++)
        {
            while (shown[i].Time - shown[j].Time > 0.05) j++;
            var dt = shown[i].Time - shown[j].Time;
            if (dt > 0.03) Assert.True(Math.Abs(shown[i].X - shown[j].X) / dt < 9, $"jumped at {Math.Abs(shown[i].X - shown[j].X) / dt:0.0} m/s");
        }
    }

    [Fact]
    public void GarbageDoesNotStopTheServer()
    {
        using var s = new Session();
        using var raw = new System.Net.Sockets.UdpClient();
        var random = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            var junk = new byte[random.Next(1, 200)];
            random.NextBytes(junk);
            raw.Send(junk, "127.0.0.1", s.Server.Port);
        }
        var a = s.Join("Ana");
        s.Until(() => a.Joined);
    }
}
