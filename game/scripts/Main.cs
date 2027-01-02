using System.Text;
using Godot;
using Resurgency.Net;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

/// <summary>
/// Reads input, runs the local player at 60 ticks a second and draws everyone smoothly.
/// Playing alone uses a private server inside the game, so there is only one way for a match to work.
/// </summary>
public partial class Main : Node3D
{
    const float FieldOfView = 60;       // vertical degrees, about 91 horizontal at 16:9
    const float MouseTurn = 0.0022f;
    const float Gravity = 9.81f;        // for rounds; players use their own, snappier value

    readonly Camera3D _camera = new() { Near = 0.02f, Far = 300, Fov = FieldOfView };
    readonly GunView _gunView = new();
    readonly Hud _hud = new();
    readonly Menu _menu = new();
    readonly Sounds _sounds = new();
    readonly Trails _trails = new();
    readonly Objective[] _objectives = [.. Enumerable.Range(0, 8).Select(_ => new Objective())];
    readonly Thrown _thrown = new();
    Node3D _place = new();
    string? _built;
    readonly List<(Round Round, MeshInstance3D Mesh, bool Mine, int From)> _rounds = [];
    readonly Queue<MeshInstance3D> _marks = new();
    readonly Dictionary<byte, (Figure Figure, string Loadout)> _figures = [];
    readonly List<Body> _bodies = [];
    GodotWorld _world = null!;
    GameServer? _server;
    GameClient? _client;
    Overhead? _overhead;

    /// <summary>Switches the bird's-eye test view on or off.</summary>
    public void LookDown(bool on)
    {
        if (on == _overhead is not null) return;
        Trails.Thick = on ? 0.05f : 0.01f;
        DrawTrails = on;
        if (on) AddChild(_overhead = new Overhead(this));
        else { _overhead!.QueueFree(); _overhead = null; _camera.Current = true; }
        ShowRoofs();
    }

    double _now, _tickTime, _respawnAt;
    bool _out;
    string _feelText = "", _originText = "", _hitText = "none yet", _wanted = "", _killedBy = "";

    PlayerState _player, _before;
    Arms _arms, _armsBefore;
    // How much of the thickest smoke lies between the eye and the hands, and how much lies before everything else.
    const float Veil = 0.45f, Thickest = 0.97f;
    static readonly Color Smoky = new(0.73f, 0.75f, 0.76f);
    MeshInstance3D _smoke = null!;
    StandardMaterial3D _smokePaint = null!;
    readonly Walker _walker = new();
    Kit _kit = null!;
    int _shownWeapon;
    Stance _stance;
    float _yaw, _pitch, _eyeY;
    Vector2 _pendingKick;
    Suppression _nerves;
    int _weaponPressed;
    Carried? _inHand;
    bool _reloadPressed, _drawTrails;
    int _startTicks = -1, _stopTicks = -1;
    float _startTime, _stopTime;

    /// <summary>When set, a script plays instead of the keyboard. Used by the self-tests.</summary>
    public Func<Command>? Script;
    /// <summary>The kit with the weapon that is in hand now.</summary>
    public Kit Kit => _kit?.Held(_arms.Held)!;
    public PlayerState Player => _player;
    public GunState Gun => _arms.InHand;
    public int Held => _arms.Held;
    public Arms Arms => _arms;
    public Kit WholeKit => _kit;
    public GameClient? Client => _client;
    public Menu Menu => _menu;
    public GameServer? Server => _server;
    public IWorld World => _world;
    public double Now => _now;
    /// <summary>How shaken the local player is by near misses, 0 to 1.</summary>
    public float Shaken => _nerves.Level;
    public int TargetsStruck { get; private set; }
    public WallHit? LastWall { get; private set; }
    /// <summary>Current yaw and pitch, recoil included.</summary>
    public Vector2 View => new(_yaw, _pitch);
    public string Caption { set => _hud.Caption = value; }
    /// <summary>Shows the path of every round. F1 turns it on with the numbers, F2 on its own.</summary>
    public bool DrawTrails { get => _drawTrails; set { _drawTrails = value; if (!value) _trails.Wipe(); } }
    public int TrailCount => _trails.Count;
    public Thrown Thrown => _thrown;
    public Sounds Sounds => _sounds;
    public bool Playing => _client is { Joined: true, Me.Alive: true } && Kit is not null;

    // In an exported build the config folder sits beside the game, so it stays editable. On a Mac it is inside the app, which macOS may run from a place of its own.
    public static string ConfigFolder => OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("res://config")
        : Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, OS.HasFeature("macos") ? "../Resources/config" : "config");

    public override void _Ready()
    {
        GetTree().AutoAcceptQuit = false;
        ChooseLook();
        AddChild(_place);
        BuildPlace(Backdrop());
        AddChild(_camera);
        _camera.Position = _map is null ? new(-6, 5, 10) : new(-2.5f, 2.1f, 29);
        _camera.LookAt(_map is null ? new(4, 0, -14) : new(1.2f, 2.3f, 0));
        _camera.AddChild(_gunView);
        _smokePaint = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = Smoky, DisableFog = true, RenderPriority = 20 };
        _camera.AddChild(_smoke = new MeshInstance3D { Mesh = new QuadMesh { Size = new(14, 9) }, MaterialOverride = _smokePaint, Position = new(0, 0, -1.2f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        _gunView.Visible = false;
        _gunView.Cue += _sounds.Play;
        AddChild(_hud);
        AddChild(_menu);
        AddChild(_sounds);
        AddChild(_trails);
        foreach (var o in _objectives) AddChild(o);
        AddChild(_thrown);
        _thrown.Heard += _sounds.PlayAt;
        _thrown.Left += _gunView.Empty;
        _thrown.Shook += Shake;
        _thrown.HandOf = id => _figures.TryGetValue(id, out var shown) ? shown.Figure.Holding : null;
        _thrown.MineWent += (g, key) =>
        {
            _thrown.Burst(g.Stats, g.Position, _now);
            FindBodies();
            _client?.SendBurst(key, g.Id, g.Position, g.Stats.Blast is { } blast ? Blast.Hits(_world, blast, g.Position, _bodies) : []);
        };
        _hud.Typed += (line, team) => _client?.Say(line, team);
        _hud.Visible = false;
        _gunView.Ground = _world = new GodotWorld(GetWorld3D());

        _menu.Solo += () => { (_match, _level, _bots, _team) = (_menu.Match, _menu.Level, _menu.Bots, _menu.Team); Start(hosting: false); };
        _menu.Host += () => { (_match, _level, _bots, _team) = (_menu.Match, _menu.Level, _menu.Bots, _menu.Team); Start(hosting: true); };
        _menu.OfferMatches(ConfigFolder);
        _menu.Join += () => { var (host, port) = _menu.Address; Connect(host, port, _menu.PlayerName, _menu.Password); };
        _menu.LookChanged += ChangeLook;
        _menu.Resume += Resume;
        _menu.Leave += () => Leave("");
        _menu.VolumeChanged += v => _sounds.Volume = v;
        _sounds.Volume = _menu.Volume;
        _menu.Deploy += id => { Choose(id); Resume(); };

        var args = OS.GetCmdlineUserArgs();
        string Value(string option) => Array.IndexOf(args, option) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : "";
        if (Value("--connect") is { Length: > 0 } to)
        {
            var parts = to.Split(':');
            var name = Value("--name");
            Connect(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : Protocol.DefaultPort, name == "" ? "Player" : name, Value("--password"));
        }
        _match = Value("--match");
        _level = Value("--level");
        int.TryParse(Value("--bots"), out _bots);
        if (int.TryParse(Value("--team"), out var team)) _team = team;
        if (OS.GetCmdlineUserArgs().Length == 0) _wanted = _menu.SavedKit;
        if (args.Contains("--selftest") || args.Contains("--shots") || args.Contains("--demo") || args.Contains("--duel") || args.Contains("--soundtour") || args.Contains("--soundcheck") || args.Contains("--assault") && !args.Contains("--connect")) Start(hosting: false);
        if (args.Contains("--selftest") || args.Contains("--shots")) AddChild(new SelfTest(this, args.Contains("--shots")));
        if (args.Contains("--demo")) AddChild(new Demo(this));
        if (args.Contains("--duel")) AddChild(new Duel(this));
        if (args.Contains("--soundtour") || args.Contains("--soundcheck")) AddChild(new SoundTour(this, args.Contains("--soundcheck")));
        if (args.Contains("--assault")) AddChild(new CoOp(this));
        if (Array.IndexOf(args, "--bake") is >= 0 and var bake) { SkyLight.Bake(Rules.Build(ConfigStore.Load(ConfigFolder), "match." + args[bake + 1]).Map!, args[bake + 1]); GetTree().Quit(); return; }
        if (args.Contains("--gallery")) AddChild(new Gallery(this));
        if (args.Contains("--menushot")) AddChild(new MenuShot());
        if (Value("--netcheck") is { Length: > 0 } role) AddChild(new NetCheck(this, role));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) GetTree().Leave();
    }

    public override void _ExitTree()
    {
        HangUp();
        _world.Dispose();
    }

    public void HangUp()
    {
        _client?.Dispose();
        _server?.Dispose();
    }

    /// <summary>Puts up the map the server is playing, or the test yard when it names none.</summary>
    bool BuildPlace(MapStats? map)
    {
        _map = map;
        var plan = map is null ? "" : System.Text.Json.JsonSerializer.Serialize(map);
        if (plan == _built) return false;
        _built = plan;
        RemoveChild(_place);
        _place.QueueFree();
        AddChild(_place = new Node3D());
        if (map is null) Course.Build(_place); else Course.Build(_place, map);
        ShowRoofs();
        return true;
    }

    // ---- How the game looks ----

    MapStats? _map;
    Node3D? _light;

    /// <summary>What --look asks for, else what the menu remembers. Without a screen there is nothing to dress up.</summary>
    void ChooseLook()
    {
        var args = OS.GetCmdlineUserArgs();
        var (look, high) = Menu.SavedLook();
        if (Array.IndexOf(args, "--look") is >= 0 and var i && i + 1 < args.Length) (look, high) = (args[i + 1], !args.Contains("--low"));
        else if (DisplayServer.GetName() == "headless") look = "plain";
        Style.Choose(look, high);
        Relight();
    }

    void Relight()
    {
        _light?.QueueFree();
        AddChild(_light = Style.Now?.Light() ?? PlainLight());
        Style.Tune(GetViewport());
    }

    public void ChangeLook(string look, bool high)
    {
        var before = Style.Now;
        Style.Choose(look, high);
        Relight();
        if (Style.Now == before) return;
        // The old place stays solid, unseen, until the new one has taken its place in the physics.
        var old = _place;
        old.Visible = false;
        AddChild(_place = new Node3D());
        if (_map is null) Course.Build(_place); else Course.Build(_place, _map);
        ShowRoofs();
        GetTree().CreateTimer(0.2).Timeout += old.QueueFree;
        ClearRounds();
        foreach (var id in _figures.Keys.ToList()) RemoveFigure(id);
        if (_client?.Me is not null && _kit is not null) ShowWeapon();
    }

    /// <summary>Something better than the test yard to look at behind the menu.</summary>
    static MapStats? Backdrop()
    {
        if (Style.Now is null || OS.GetCmdlineUserArgs() is { Length: > 0 } args && !args.Contains("--menushot")) return null;
        try { return Rules.Build(ConfigStore.Load(ConfigFolder), "match.market").Map; }
        catch (ConfigException) { return null; }
    }

    void ShowRoofs() => GetTree().CallGroup(Course.Roof, Node3D.MethodName.SetVisible, _overhead is null);

    /// <summary>Puts up a map without a match, for pictures.</summary>
    public void ShowPlace(MapStats? map) => BuildPlace(map);

    static Node3D PlainLight()
    {
        var root = new Node3D();
        root.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-52, 38, 0), ShadowEnabled = true, LightEnergy = 0.62f, LightColor = new("fff3e0"),
            DirectionalShadowMaxDistance = 60,
        });
        root.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new("bcc9d1"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new("c3d0dc"), AmbientLightEnergy = 0.42f,
            },
        });
        return root;
    }

    // ---- Starting and leaving a match ----

    string _match = "", _level = "";
    int _bots, _team = -1;

    void Start(bool hosting)
    {
        try
        {
            _server = new GameServer(new()
            {
                Port = hosting ? Protocol.DefaultPort : 0, Password = hosting ? _menu.Password : "", MaxPlayers = hosting ? 16 : 2,
                ConfigFolder = ConfigFolder, Match = _match, Level = _level, Bots = _bots, Team = _team, Report = OS.GetCmdlineUserArgs().Contains("--report"), Log = line => GD.Print(line),
            });
        }
        catch (Exception e) when (e is ConfigException or IOException)
        {
            GD.PrintErr(e.Message);
            _menu.Open(false, e.Message);
            return;
        }
        Connect("127.0.0.1", _server.Port, _menu.PlayerName, hosting ? _menu.Password : "");
    }

    void Connect(string host, int port, string name, string password)
    {
        _client?.Dispose();
        var client = _client = new GameClient();
        client.Disconnected += why => { GD.Print($"Disconnected: {why}"); Leave(why); };
        client.SettingsChanged += OnSettings;
        client.Spawned += OnSpawned;
        client.PlayerLeft += p => { RemoveFigure(p.Id); if (!p.IsBot) _hud.Feed($"{p.Name} left"); };
        client.ShotSeen += OnShotSeen;
        client.Damaged += OnDamaged;
        client.RoundChanged += OnRound;
        client.Said += (who, line, team) => { _hud.Talk($"{(team ? "[team] " : "")}{who.Name}: {line}"); _sounds.Play("chat"); };
        client.ThrowSeen += t => { if (client.Rules!.Catalog.Grenades.TryGetValue(t.Id, out var stats)) _thrown.Show(t, stats); };
        client.BurstSeen += b =>
        {
            _thrown.Went(b);
            if (client.Rules!.Catalog.Grenades.TryGetValue(b.Id, out var stats)) _thrown.Burst(stats, b.At, _now, b.Age);
        };
        _menu.Note = $"Connecting to {host}...";
        client.Connect(host, port, name, password, _wanted);
    }

    void Leave(string why)
    {
        // Called from inside the connection's own events, so let those finish first.
        Callable.From(() =>
        {
            _client?.Dispose();
            _server?.Dispose();
            (_client, _server) = (null, null);
            foreach (var id in _figures.Keys.ToList()) RemoveFigure(id);
            ClearRounds();
            _sounds.Hush();
            _hud.Results = null;
            _hud.StopTyping();
            _hud.Visible = _gunView.Visible = false;
            Input.MouseMode = Input.MouseModeEnum.Visible;
            _menu.Open(false, why);
        }).CallDeferred();
    }

    /// <summary>Takes away flying rounds, grenades, smoke and bullet marks.</summary>
    void ClearRounds()
    {
        foreach (var r in _rounds) r.Mesh.QueueFree();
        _rounds.Clear();
        foreach (var m in _marks) m.QueueFree();
        _marks.Clear();
        _trails.Wipe();
        _thrown.Clear();
    }

    void Resume()
    {
        _menu.Visible = false;
        if (Script is null && DisplayServer.GetName() != "headless") Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    void Choose(string loadout)
    {
        _wanted = loadout;
        if (_client?.Rules?.Match.HasRounds == true) _hud.Say("You get this kit now if you have just arrived, or otherwise when you come back");
        if (Script is null) _menu.SavedKit = loadout;
        _client?.Deploy(loadout);
    }

    // ---- News from the server ----

    string _playing = "";

    void OnSettings(string problem)
    {
        var rules = _client!.Rules!;
        if (BuildPlace(rules.Map)) ClearRounds();
        _sounds.Use(rules.Sound);
        _menu.Offer(rules, _wanted);
        foreach (var id in _figures.Keys.ToList()) RemoveFigure(id);
        if (_client.Me is { } me && Kit is not null) UseKit(me.Loadout);
        if (problem != "") _hud.Say("Config problem, keeping the last good values:\n" + problem, problem: true);
        else if (_hud.Visible && rules.MatchId == _playing && !Over) _hud.Say("Config reloaded");
        _playing = rules.MatchId;
        _levels = Rules.Levels(rules.Store);
    }

    void UseKit(string loadout)
    {
        var rules = _client!.Rules!;
        _kit = rules.KitOrFirst(loadout);
        if (_kit.Sidearm is null) (_arms.Held, _arms.Wanted) = (0, 0);
        var origins = rules.Origins(_kit.Id);
        _feelText = string.Join("\n", FeelReport.Measure(Kit).Select(r => $"{r.Name,-20}{r.Value,6:0.00} {r.Unit}"));
        string[] shown = ["aim_time_s", "weight_kg", "recoil.pitch_deg"];
        _originText = string.Join("\n", shown.Select(k => $"{k}\n" + string.Join("\n", origins[k].Select(o => "    " + o))));
        ShowWeapon();
        _arms.Primary.Rounds = Math.Min(_arms.Primary.Rounds, (int)_kit.Weapon.MagazineRounds);
        if (_kit.Sidearm is { } second) _arms.Sidearm.Rounds = Math.Min(_arms.Sidearm.Rounds, (int)second.Weapon.MagazineRounds);
    }

    void ShowWeapon()
    {
        _shownWeapon = _arms.Held;
        _gunView.Rebuild(Kit, Uniform(_client!.Me!.Team) is { } color ? new Color(color) : Figure.Cloth(_client.Me.Id));
    }

    void OnSpawned(Net.Peer who, Pose at)
    {
        if (who != _client!.Me) { RemoveFigure(who.Id); return; }
        bool first = !_hud.Visible;
        UseKit(who.Loadout);
        Teleport(at.Position.G(), at.Yaw);
        _hud.Visible = _gunView.Visible = true;
        _hud.Big = "";
        if (first) Resume();
    }

    void OnShotSeen(RemoteShot shot)
    {
        if (!_client!.Players.TryGetValue(shot.From, out var from)) return;
        var kit = _client.Rules!.KitOrFirst(from.Loadout).Held(shot.Slot);
        _sounds.FiredBy(shot.From, kit, shot.At.G());
        if (_figures.TryGetValue(shot.From, out var figure)) figure.Figure.Fired(kit);
        foreach (var round in Round.Shot(shot.At, shot.Direction, kit)) Launch(round, mine: false, shot.From);
    }

    /// <summary>What a side wears in a skirmish. Otherwise null.</summary>
    string? Uniform(int side) => _client?.Rules?.Match.Skirmish is { } s && side is 1 or 2 ? s.Sides[side - 1].Color : null;

    void OnRound(RoundState before, RoundState now)
    {
        if (_client!.Rules!.Match.Skirmish is { } skirmish) { OnSkirmish(skirmish, before, now); return; }
        var points = _client!.Rules!.Match.Assault!.Points;
        if (before.Phase == Phase.Live && now.Phase is Phase.Live or Phase.Won && now.Point > before.Point && points[before.Point].IsSupplies) BlowUp(points[before.Point]);
        if (now.Phase == Phase.Ready && before.Phase != Phase.Ready) { ClearRounds(); _hud.Announce("", 0); }
        // One beep for each of the last three seconds.
        if (now.Phase == Phase.Ready && now.NextIn <= 3 && Math.Ceiling(now.NextIn) < Math.Ceiling(before.NextIn)) _sounds.Play("beep");
        if (now.Phase == Phase.Live && before.Phase == Phase.Ready) _sounds.Play("horn");
        if (now.Phase == Phase.Live && now.Wave > 0)
        {
            if (now.Wave == before.Wave) return;
            _hud.Announce(now.Wave == 1 ? $"Hold {points[0].Title}. The first wave is on its way" : $"Wave {now.Wave - 1} beaten. {(now.Wave == (int)_client.Rules.Match.Assault!.Waves ? "The last one is" : "The next one is")} on its way");
            if (now.Wave > 1) _sounds.Play("horn");
            if (now.Wave > 1 && Playing) { _arms.Resupply(_kit); _hud.Say("Magazines and grenades restocked"); }
        }
        else if (now.Phase == Phase.Live && before.Phase != Phase.Live) _hud.Announce(points[0].IsSupplies ? $"Destroy the supplies: {points[0].Title}" : $"Take point {points[0].Name}: {points[0].Title}");
        else if (now.Phase == Phase.Live && now.Holding && !before.Holding)
        {
            _hud.Announce($"{points[now.Point].Title} taken. Hold it, they are coming back!");
            _sounds.Play("horn");
            if (Playing) { _arms.Resupply(_kit); _hud.Say("Magazines and grenades restocked"); }
        }
        else if (now.Phase == Phase.Live && before.Holding && !now.Holding && now.Point == before.Point)
        {
            _hud.Announce($"{points[now.Point].Title} is lost. Take it again");
            _sounds.Play("horn");
        }
        else if (now.Phase == Phase.Live && now.Point > before.Point)
        {
            _hud.Announce($"{points[before.Point].Title} {(before.Holding ? "held" : points[before.Point].IsSupplies ? "destroyed" : "taken")}. Next: {points[now.Point].Name}, {points[now.Point].Title}");
            _sounds.Play("horn");
            if (Playing) { _arms.Resupply(_kit); _hud.Say("Magazines and grenades restocked"); }
        }
        else if (now.Phase is Phase.Won or Phase.Lost && before.Phase == Phase.Live) { _hud.Announce("", 0); _hud.Big = ""; _sounds.Play("horn"); }
    }

    /// <summary>The supplies go up: a blast at each stack that looks and sounds like a frag but hurts nobody.</summary>
    void BlowUp(PointStats point)
    {
        if (_client!.Rules!.Catalog.Grenades.Values.FirstOrDefault(g => g.Blast is not null) is not { } frag) return;
        foreach (var box in point.Supplies) _thrown.Burst(frag, ((box.Min + box.Max) / 2) with { Y = box.Max.Y + 0.04f }, _now);
    }

    static readonly StandardMaterial3D Char = new()
    {
        AlbedoColor = new("14100e"), Roughness = 1, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Uv1Triplanar = true, Uv1Scale = Vector3.One * 0.7f,
        AlbedoTexture = new NoiseTexture2D { Seamless = true, Noise = new FastNoiseLite { Frequency = 0.03f }, ColorRamp = new Gradient { Offsets = [0, 0.55f, 1], Colors = [new("ffffff66"), new("ffffffb8"), new("fffffff0")] } },
    };
    readonly List<MeshInstance3D> _burnt = [];

    /// <summary>Puts a charred shell around the crates that have been destroyed. Worked out from the round, so latecomers see it too.</summary>
    void ShowBurnt(MapBox[] boxes)
    {
        if (_burnt.Count == boxes.Length) return;
        foreach (var old in _burnt) old.QueueFree();
        _burnt.Clear();
        foreach (var b in boxes)
        {
            var shell = new MeshInstance3D { Mesh = new BoxMesh { Size = (b.Max - b.Min).G() + Vector3.One * 0.09f }, Position = ((b.Min + b.Max) / 2).G(), MaterialOverride = Char };
            AddChild(shell);
            _burnt.Add(shell);
        }
    }

    void OnSkirmish(SkirmishStats stats, RoundState before, RoundState now)
    {
        if (now.Phase == Phase.Ready && before.Phase != Phase.Ready) { ClearRounds(); _hud.Announce("", 0); }
        if (now.Phase == Phase.Ready && now.NextIn <= 3 && Math.Ceiling(now.NextIn) < Math.Ceiling(before.NextIn)) _sounds.Play("beep");
        if (now.Phase == Phase.Live && before.Phase == Phase.Ready) { _sounds.Play("horn"); _hud.Announce("Hold every point, or outlast the other side"); }
        if (now.Over && before.Phase == Phase.Live) { _hud.Announce("", 0); _hud.Big = ""; _sounds.Play("horn"); }
        if (now.Phase != Phase.Live || before.Skirmish is not { } old || now.Skirmish is not { } s || old.Points.Length != s.Points.Length) return;
        for (int i = 0; i < s.Points.Length; i++)
        {
            if (s.Points[i].Owner == old.Points[i].Owner || before.Phase != Phase.Live) continue;
            bool ours = s.Points[i].Owner == _client!.Me?.Team;
            _hud.Announce($"{(ours ? "Your side has" : $"The {stats.Sides[s.Points[i].Owner - 1].Name} have")} taken {stats.Points[i].Name}: {stats.Points[i].Title}");
            _sounds.Play("horn");
            if (ours && Playing) { _arms.Resupply(_kit); _hud.Say("Magazines and grenades restocked"); }
        }
    }

    void Shake(Vector3 at, BlastStats blast)
    {
        // Everybody near enough to feel it ducks, whoever threw it. Further off than that it is only loud.
        foreach (var (figure, _) in _figures.Values)
            figure.Passed(figure.Middle - at, Mathf.Clamp(1.5f - figure.Middle.DistanceTo(at) / (blast.RadiusM * 1.5f), 0, 1), 0.5f);
        var near = 1 - Mathf.Clamp(_camera.GlobalPosition.DistanceTo(at) / (blast.RadiusM * 2.2f), 0, 1);
        if (!Playing) return;
        _sounds.Stun(at, blast.RadiusM);
        _pendingKick += new Vector2(0.03f * near, 0.05f * near);
        _gunView.Knock(3 * near);
        _nerves.Blast(_client!.Rules!.Body.Suppression, _camera.GlobalPosition.DistanceTo(at), blast.RadiusM);
    }

    double _lastHit;

    void OnDamaged(DamageNews news)
    {
        var me = _client!.Me;
        var by = news.From?.Name ?? "Someone";
        if (news.Victim == me)
        {
            _hud.Hurt(news.Amount);
            _sounds.Play("hurt");
            _pendingKick += new Vector2(news.Amount % 2 < 1 ? 0.012f : -0.012f, 0.012f);
            if (news.Died)
            {
                (_diedAt, _watching) = (_now, 0);
                _respawnAt = _now + _client.Rules!.Match.RespawnS;
                _out = _client.Rules.Match.Assault is not null && _client.Round.Respawns == 0;
                _killedBy = news.From == me ? news.Blast ? "Your own grenade got you" : "You died" : news.Blast ? $"{by} got you with a grenade" : $"{by} got you";
            }
        }
        else if (_figures.TryGetValue(news.Victim.Id, out var figure)) 
        {
            // Bodies fall away from whoever hit them, and grenades lift them.
            var from = news.From == me ? _camera.GlobalPosition : news.From is { Track.Ready: true } other ? other.Track.At(_now).Position.G() : default;
            var away = from == default ? default : ((figure.Figure.Stands - from) with { Y = 0 }).Normalized();
            figure.Figure.Struck(news.Blast ? new Vector3(GD.Randf() - 0.5f, 1, GD.Randf() - 0.5f) * 3 : away * (news.Zone == Zone.Head ? 1.9f : 1.3f), news.Blast ? Zone.Chest : news.Zone);
        }
        if (news.From == me && news.Victim != me)
        {
            _hud.Connected(news.Stopped, news.Died);
            // Pellets that arrive together make one sound.
            if (_now > _lastHit + 0.04) _sounds.Play(news.Stopped ? "blocked" : "hit");
            _lastHit = _now;
            _hitText = $"{news.Victim.Name}, {(news.Blast ? "blast" : news.Zone.ToString().ToLowerInvariant())}: {news.Amount:0} damage{(news.Stopped ? ", stopped by armor" : "")}";
        }
        if (news.Died) _hud.Feed($"{by}  >  {news.Victim.Name}{(news.Blast ? "  (grenade)" : news.Zone == Zone.Head ? "  (head)" : "")}");
    }

    // ---- The local player ----

    /// <summary>Puts the local player somewhere, fresh. Also used by the scripted tests.</summary>
    public void Teleport(Vector3 at, float yaw, Stance stance = Stance.Stand)
    {
        var m = Kit.Movement;
        _player = PlayerState.Spawn(at.N(), m);
        _stance = stance;
        _player.Height = stance switch { Stance.Prone => m.ProneHeight, Stance.Crouch => m.CrouchHeight, _ => m.StandHeight };
        _before = _player;
        _arms = Arms.Fresh(_kit);
        if (_shownWeapon != 0) ShowWeapon();
        _gunView.Settle(_player);
        _nerves = default;
        (_yaw, _pitch, _pendingKick) = (yaw, 0, default);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Script is not null || _client is not { Joined: true }) return;
        bool playing = Input.MouseMode == Input.MouseModeEnum.Captured;
        switch (e)
        {
            case InputEventMouseMotion move when playing && Playing:
                var scale = MouseTurn / float.Lerp(1, Kit.Weapon.Zoom * 1.3f, Gun.Aim);
                _yaw -= move.ScreenRelative.X * scale;
                _pitch = Mathf.Clamp(_pitch - move.ScreenRelative.Y * scale, -1.5f, 1.5f);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } when playing && !Playing:
                WatchNext();
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } when playing:
                _weaponPressed = _arms.Wanted == 0 ? 2 : 1;
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                switch (key.PhysicalKeycode)
                {
                    case Key.Escape when playing: Input.MouseMode = Input.MouseModeEnum.Visible; _menu.Open(true); break;
                    case Key.Escape: Resume(); break;
                    case Key.Y or Key.U or Key.Enter when playing: _hud.StartTyping(toTeam: key.PhysicalKeycode == Key.U); GetViewport().SetInputAsHandled(); break;
                    case Key.C or Key.Ctrl: _stance = _stance == Stance.Crouch ? Stance.Stand : Stance.Crouch; break;
                    case Key.Z: _stance = _stance == Stance.Prone ? Stance.Stand : Stance.Prone; break;
                    case Key.Shift or Key.Space: _stance = Stance.Stand; break;
                    case Key.R: _reloadPressed = true; break;
                    case Key.T when playing: Choose(_wanted); break;
                    case Key.F1: _hud.DetailsVisible = !_hud.DetailsVisible; DrawTrails = _hud.DetailsVisible; break;
                    case Key.F3 when _server is not null: LookDown(_overhead is null); break;
                    case Key.F2: DrawTrails = !DrawTrails; break;
                    case >= Key.Key1 and <= Key.Key9 when Over: Vote(_client!.Rules!.Rounds, key.PhysicalKeycode - Key.Key1); break;
                    case Key.Key0 when Over: Vote(_client!.Rules!.Rounds, 9); break;
                    case Key.Minus when Over: Vote(_client!.Rules!.Rounds, 10); break;
                    case Key.Equal when Over: Vote(_client!.Rules!.Rounds, 11); break;
                    case >= Key.F5 and <= Key.F12 when Over: Vote(_levels, key.PhysicalKeycode - Key.F5); break;
                    case Key.Key1: _weaponPressed = 1; break;
                    case Key.Key2: _weaponPressed = 2; break;
                    case Key.J when playing: _client.ChangeSide(); break;
                    case Key.L when playing: Input.MouseMode = Input.MouseModeEnum.Visible; _menu.Open(true); break;
                }
                break;
        }
    }

    bool Over => _client is { Round.Phase: Phase.Won or Phase.Lost };

    IReadOnlyList<(string Id, string Name)> _levels = [];

    /// <summary>Asks for the next match or difficulty, by its place in the list on the results screen.</summary>
    void Vote(IReadOnlyList<(string Id, string Name)> choices, long choice)
    {
        if (choice < choices.Count) _client!.Vote(choices[(int)choice].Id);
    }

    Command ReadInput()
    {
        var c = new Command { Yaw = _yaw, Pitch = _pitch, Stance = _stance };
        if (Input.MouseMode != Input.MouseModeEnum.Captured || _hud.Typing) return c;
        static float Axis(Key plus, Key minus) =>
            (Input.IsPhysicalKeyPressed(plus) ? 1 : 0) - (Input.IsPhysicalKeyPressed(minus) ? 1 : 0);
        c.Forward = Axis(Key.W, Key.S);
        c.Right = Axis(Key.D, Key.A);
        c.Lean = Axis(Key.E, Key.Q);
        c.Sprint = Input.IsPhysicalKeyPressed(Key.Shift);
        c.Jump = Input.IsPhysicalKeyPressed(Key.Space);
        c.Aim = Input.IsMouseButtonPressed(MouseButton.Right);
        c.Fire = Input.IsMouseButtonPressed(MouseButton.Left);
        c.Reload = _reloadPressed;
        c.Weapon = _weaponPressed;
        // Hold to keep one ready, let go to throw. Keep holding the same one once it is in hand.
        if (Input.IsPhysicalKeyPressed(Key.G)) c.Grenade = Carrying(blast: true);
        else if (Input.IsPhysicalKeyPressed(Key.F)) c.Grenade = Carrying(blast: false);
        (_reloadPressed, _weaponPressed) = (false, 0);
        return c;
    }

    /// <summary>The next frag, or the next smoke, this kit still has. 0 when there is none.</summary>
    public int Carrying(bool blast)
    {
        for (int i = 1; i <= _kit.Grenades.Count; i++) if (_kit.Grenades[i - 1].Stats.Blast is not null == blast && _arms.Has(_kit, i)) return i;
        return 0;
    }

    int Left(bool blast) => Enumerable.Range(1, _kit.Grenades.Count).Count(i => _kit.Grenades[i - 1].Stats.Blast is not null == blast && _arms.Has(_kit, i));

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _tickTime += delta;
        if (_client?.Rules is null) return;
        FindBodies();
        if (Playing) TickPlayer(dt);
        else (_before, _armsBefore) = (_player, _arms);
        FlyRounds(dt);
        _thrown.Fly(_world, dt);
    }

    void TickPlayer(float dt)
    {
        Command c;
        if (Script is not null) { c = Script(); (_yaw, _pitch, _stance) = (c.Yaw, c.Pitch, c.Stance); }
        else c = ReadInput();

        // Before the round starts players may look, aim, crouch and reload, but not leave or fire.
        if (_client!.Round.Phase == Phase.Ready) (c.Forward, c.Right, c.Jump, c.Sprint, c.Fire, c.Grenade) = (0, 0, false, false, false, 0);

        (_before, _armsBefore) = (_player, _arms);
        // Practice does not run out of magazines.
        if (_client.Rules!.Match.HasRounds == false && Gun.Spare.Count == 0) _arms.Resupply(_kit);
        _nerves.Step(_client.Rules!.Body.Suppression, ref _player, dt);
        Movement.Step(ref _player, c, Kit.Movement, Kit.CarriedKg, _world, dt);
        TimeStartsAndStops(c, dt);

        var result = Arms.Step(ref _arms, c, _player, _kit, _world, dt);
        _sounds.Me(_before, _player, _arms.InHand);
        if (_arms.Held != _shownWeapon) { ShowWeapon(); _sounds.Play("draw"); }
        _pendingKick += new Vector2(result.ViewKick.X, result.ViewKick.Y);
        if (result.DryFired) { _sounds.Play("dry"); _gunView.Clicked(); }
        var ready = _arms.Ready > 0 ? _kit.Grenades[_arms.Ready - 1] : null;
        if (ready is not null && _inHand is null) _sounds.Play("pin");
        _inHand = ready;
        if (ready is not null) _gunView.Toss = c.Aim;
        if (result.Thrown > 0)
        {
            var (id, stats) = _kit.Grenades[result.Thrown - 1];
            _client!.SendThrow(_thrown.Throw(id, stats, result.ThrowFrom, result.ThrowVelocity), id, result.ThrowFrom, result.ThrowVelocity);
            _sounds.Play("throw");
        }
        if (result.Fired)
        {
            _gunView.Fired(Kit);
            if (Style.Now is { } style) Effects.Case(this, _gunView.Gun, style, Kit.Weapon.Look.Shape == Shape.Pistol, _sounds.CaseLanded);
            var from = Movement.Eye(_player, Kit.Movement, c.Yaw);
            _sounds.FiredByMe(Kit, from.G(), c.Yaw, caseShown: Style.Now is not null);
            if (_drawTrails) _trails.Pointing(from.G(), result.Direction.G());
            foreach (var round in Round.Shot(from, result.Direction, Kit)) Launch(round, mine: true, _client!.Me!.Id);
            _client.SendShot(_arms.Held, from, result.Direction, _tickTime);
        }
        var pose = Pose.Of(_player, _arms, c.Yaw, c.Pitch);
        _walker.Step(ref pose, _player.Wish, Kit.Movement, dt);
        _client!.SendPose(pose, _tickTime);
        if (_player.Position.Y < -20) Choose(_wanted);
    }

    void TimeStartsAndStops(in Command c, float dt)
    {
        bool moving = c.Forward != 0 || c.Right != 0;
        if (moving && _before.Speed < 0.05f) _startTicks = 0;
        if (!moving && _startTicks < 0 && _stopTicks < 0 && _before.Speed > 1) _stopTicks = 0;
        if (!moving) _startTicks = -1;
        if (moving) _stopTicks = -1;
        if (_startTicks >= 0 && ++_startTicks > 0 && _player.Speed - _before.Speed < 0.02f && _player.Speed > 0.5f)
        {
            _startTime = _startTicks * dt;
            _startTicks = -1;
        }
        if (_stopTicks >= 0 && ++_stopTicks > 0 && _player.Speed < 0.05f)
        {
            _stopTime = _stopTicks * dt;
            _stopTicks = -1;
        }
    }

    // ---- Rounds ----

    /// <summary>Everyone who can be hit, exactly where this screen shows them.</summary>
    void FindBodies()
    {
        _bodies.Clear();
        foreach (var p in _client!.Players.Values)
        {
            if (!p.Alive) continue;
            if (p == _client.Me) { if (Kit is not null) _bodies.Add(new(p.Id, Pose.Of(_player, _arms, _yaw, _pitch) with { Steps = _walker.Now }, Kit)); }
            else if (p.Track.Ready) _bodies.Add(new(p.Id, _figures.TryGetValue(p.Id, out var shown) ? shown.Figure.Felt(p.Track.At(_now)) : p.Track.At(_now), _client.Rules!.KitOrFirst(p.Loadout)));
        }
    }

    void Launch(Round round, bool mine, int from)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new(0.02f, 0.02f, 1.2f) }, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("ffd98a"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        AddChild(mesh);
        _rounds.Add((round, mesh, mine, from));
    }

    void FlyRounds(float dt)
    {
        for (int i = _rounds.Count - 1; i >= 0; i--)
        {
            var (round, mesh, mine, from) = _rounds[i];
            var others = _bodies.Where(b => b.Id != from).ToList();
            var start = round.Position;
            // Only the shooter's own game reports hits; copies of other people's rounds are for show.
            var muzzle = round.Kit.MuzzleSpeed;
            var (last, speed, gone) = (round.Position.G(), round.Velocity.Length(), round.Travelled);
            void Trail(Vector3 to, float next, Color? dot = null)
            {
                if (!_drawTrails) return;
                _trails.Line(last, to, speed / muzzle, gone);
                if (dot is { } color) _trails.Dot(to, color);
                gone += last.DistanceTo(to);
                (last, speed) = (to, next);
            }
            round.Step(_world, _client!.Rules!, others, Gravity, dt, w =>
            {
                HitWall(w, round, mine);
                Trail(w.Point.G(), w.SpeedOut, new("ffffff"));
                if (w.SpeedOut > 0) Trail(w.Exit.G(), w.SpeedOut, new("ffffff"));
            }, b =>
            {
                if (b.Id != _client.Me!.Id) _sounds.Entered(b.Point.G());
                Trail(b.Point.G(), b.Wound.SpeedAfter, b.Wound.Stopped ? new("4aa3ff") : new("ff3ad0"));
                if (mine && _client.Players.TryGetValue((byte)b.Id, out var victim)) _client.SendHit(victim.Id, victim.Life, b.Zone, b.Speed, round.Kit.Weapon.Sidearm ? 1 : 0);
            });
            Trail(round.Position.G(), 0);
            Alarm(round, from, others);
            if (!mine) { NearMiss(round, from); _sounds.Flew(round, start); }
            if (round.Done) { mesh.QueueFree(); _rounds.RemoveAt(i); continue; }
            if (round.Travelled > 6)
            {
                mesh.Visible = true;
                mesh.LookAtFromPosition(round.Position.G(), (round.Position + round.Velocity).G());
            }
        }
    }

    /// <summary>Others duck from an enemy round that goes past close by. Hits are tested against bodies as they are drawn here, so nobody is hit where they no longer are.</summary>
    void Alarm(Round round, int from, List<Body> others)
    {
        if (!round.Lead) return;
        int team = _client!.Players.TryGetValue((byte)from, out var who) ? who.Team : 0;
        float near = _client.Rules!.Body.Suppression.NearM;
        foreach (var b in others)
        {
            if (b.Id == _client.Me!.Id || !_figures.TryGetValue((byte)b.Id, out var shown)) continue;
            if (team != 0 && _client.Players.TryGetValue((byte)b.Id, out var it) && it.Team == team) continue;
            var head = b.Pose.Position + new Num.Vector3(0, b.Pose.Height - 0.12f, 0);
            if (round.Passed(b.Id, head, near) is { } distance) shown.Figure.Passed((head - round.Position).G(), 1 - 0.7f * distance / near);
        }
    }

    /// <summary>An enemy round that goes past close by knocks the view and spoils the aim for a moment.</summary>
    void NearMiss(Round round, int from)
    {
        if (!Playing || !round.Lead || from == _client!.Me!.Id) return;
        if (_client.Players.TryGetValue((byte)from, out var who) && who.Team != 0 && who.Team == _client.Me.Team) return;
        var stats = _client.Rules!.Body.Suppression;
        if (round.Passed(_client.Me.Id, Movement.Eye(_player, Kit.Movement, _yaw), stats.NearM) is not { } distance) return;
        var flinch = _nerves.Miss(stats, distance);
        _pendingKick += new Vector2(flinch.X, flinch.Y);
        _gunView.Knock(1);
    }

    void HitWall(WallHit wall, Round round, bool mine)
    {
        var node = _world.LastRayNode;
        Mark(wall.Point.G(), wall.Normal.G(), wall.Material);
        if (wall.SpeedOut > 0) Mark(wall.Exit.G(), -wall.Normal.G(), wall.Material);
        if (node is Target target) target.Strike();
        _sounds.Struck(wall, round);
        if (!mine) return;
        LastWall = wall;
        if (node is Target) { TargetsStruck++; _hitText = $"plate at {Num.Vector3.Distance(Movement.Eye(_player, Kit.Movement, _yaw), wall.Point):0} m, {wall.SpeedIn:0} m/s"; return; }
        var name = _client!.Rules!.Materials.TryGetValue(wall.Material, out var m) ? m.Name : "Surface";
        _hitText = wall.SpeedOut > 0 ? $"through {name.ToLowerInvariant()}, {wall.SpeedIn:0} to {wall.SpeedOut:0} m/s" : $"stopped by {name.ToLowerInvariant()} at {wall.SpeedIn:0} m/s";
    }

    void Mark(Vector3 at, Vector3 normal, string material)
    {
        if (Style.Now is { } style) { Keep(Effects.Impact(this, at, normal, material, style)); return; }
        var mark = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new(0.045f, 0.045f, 0.045f) }, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("23272b"), Roughness = 1 },
        };
        AddChild(mark);
        Keep(mark);
    }

    void Keep(MeshInstance3D mark)
    {
        _marks.Enqueue(mark);
        if (_marks.Count > 120) _marks.Dequeue().QueueFree();
    }

    // ---- Drawing ----

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _now += delta;
        _server?.Tick(_now);
        _client?.Poll(_now);
        if (_client is not { Joined: true } || Kit is null) return;
        ShowOthers(dt);
        ShowSelf(dt);
        var match = _client.Rules!.Match;
        var skirmish = _client.Round is { Phase: Phase.Live or Phase.Ready } && _client.Round.Skirmish is { } sk && match.Skirmish?.Points.Length == sk.Points.Length ? sk : null;
        for (int i = 0; i < _objectives.Length; i++)
        {
            if (skirmish is null) _objectives[i].Show(_client.Round, i == 0 ? match.Assault : null, _camera.GlobalPosition);
            else if (i < skirmish.Points.Length) _objectives[i].Show(match.Skirmish!.Points[i], skirmish.Points[i], _client.Me!.Team, skirmish.Points[i].Owner != _client.Me.Team && !Skirmish.Open(match.Skirmish, skirmish.Points, i, _client.Me.Team), _camera.GlobalPosition);
            else _objectives[i].Visible = false;
        }
        ShowBurnt(match.Assault?.Points.Take(_client.Round.Phase is Phase.Ready or Phase.None ? 0 : _client.Round.Point).Where(p => p.IsSupplies).SelectMany(p => p.Supplies).ToArray() ?? []);
        _hud.Round = match.Assault is { } assault ? RoundText(_client.Round, assault) : skirmish is not null && _client.Round.Phase == Phase.Live ? SkirmishText(_client.Round, skirmish, match.Skirmish!) : "";
        _hud.Results = match.HasRounds && Over ? ResultText(_client.Round, match) : null;
        bool scores = !Over && Script is null && Input.IsPhysicalKeyPressed(Key.Tab);
        _hud.Scores = scores ? ScoreText() : null;
        if (_hud.DetailsVisible) _hud.Details = DetailText();
    }

    int _shownTeam;

    void ShowOthers(float dt)
    {
        // Friend and foe look different, so changing sides dresses everyone again.
        if (_shownTeam != _client!.Me!.Team) { _shownTeam = _client.Me.Team; foreach (var id in _figures.Keys.ToList()) RemoveFigure(id); }
        foreach (var p in _client!.Players.Values)
        {
            if (p == _client.Me || !p.Track.Ready) continue;
            var kit = _client.Rules!.KitOrFirst(p.Loadout);
            if (!_figures.TryGetValue(p.Id, out var entry))
            {
                entry = (new Figure(p.Id, kit, p.Team, p.Team != 0 && p.Team == _client.Me!.Team ? p.Name : "", Uniform(p.Team) ?? (p.Team == 1 && p.Id >= Protocol.FirstBot ? "4a6f8a" : null)), p.Loadout);
                AddChild(entry.Figure);
                entry.Figure.Ground = _world;
                _figures[p.Id] = entry;
            }
            var pose = p.Track.At(_now);
            _sounds.Other(p.Id, pose, p.Alive, entry.Figure.Show(pose, p.Alive, kit, dt), kit.Movement);
        }
    }

    void RemoveFigure(byte id)
    {
        if (_figures.Remove(id, out var entry)) entry.Figure.QueueFree();
        _sounds.Forget(id);
    }

    void ShowSelf(float dt)
    {
        var alive = _client!.Me!.Alive;
        // Spread recoil over a few frames so the view is pushed rather than teleported.
        var kick = _pendingKick * (1 - Mathf.Exp(-dt * 35));
        _pendingKick -= kick;
        _yaw += kick.X;
        _pitch = Mathf.Clamp(_pitch + kick.Y, -1.5f, 1.5f);

        float t = (float)Engine.GetPhysicsInterpolationFraction();
        var shown = _player;
        shown.Position = Num.Vector3.Lerp(_before.Position, _player.Position, t);
        shown.Height = float.Lerp(_before.Height, _player.Height, t);
        shown.Lean = float.Lerp(_before.Lean, _player.Lean, t);
        shown.Velocity = Num.Vector3.Lerp(_before.Velocity, _player.Velocity, t);
        shown.Vault = GunView.Onward(_before.Vault, _player.Vault, t);
        var gun = _arms.Held == _armsBefore.Held ? GunView.Between(_armsBefore.InHand, Gun, t) : Gun;
        var eye = Movement.Eye(shown, Kit.Movement, _yaw).G();
        if (!alive) eye.Y = shown.Position.Y + 0.25f;
        // Smooth out the pop of climbing a step, and the fall when dying.
        _eyeY = Mathf.Abs(_eyeY - eye.Y) > 2 ? eye.Y : Mathf.Lerp(_eyeY, eye.Y, 1 - Mathf.Exp(-dt * (alive ? 30 : 7)));
        eye.Y = _eyeY;
        _camera.Position = eye;
        _camera.Rotation = new(_pitch, _yaw, -shown.Lean * Mathf.DegToRad(Kit.Movement.LeanDeg) + (alive ? 0 : 0.5f));
        var watched = alive ? null : Watched();
        if (watched is not null) WatchFrom(watched);
        _sounds.Listen(_camera.GlobalPosition, alive ? _nerves.Level : 0, dt);
        float zoom = float.Lerp(1, Kit.Weapon.Zoom, alive ? gun.Aim : 0);
        _camera.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(FieldOfView / 2)) / zoom));

        _gunView.Visible = alive;
        shown.Stride = _before.Stride + Mathf.AngleDifference(_before.Stride, _player.Stride) * t;
        _gunView.Holding = _inHand?.Stats;
        _gunView.Throw = GunView.Onward(_armsBefore.Throw, _arms.Throw, t);
        _gunView.Body = _walker.Now;
        _gunView.Show(gun, shown, Kit, new(_yaw, _pitch), dt);
        if (alive)
        {
            _camera.Position += new Basis(Vector3.Up, _yaw) * _gunView.Head;
            _camera.Basis *= Basis.FromEuler(_gunView.Nod);
            _camera.Fov *= 1 + _gunView.Widen;
        }
        _thrown.Hand = (alive && _gunView.InHand, _gunView.Palm);
        _hud.Shaken = alive ? _nerves.Level : 0;
        // Standing in smoke, the hands and the weapon show through a thin veil, and nothing beyond them does.
        float smoke = _thrown.Draw(_camera.GlobalPosition, _now);
        _hud.Fog = smoke * Veil;
        _smoke.Visible = smoke > 0.005f;
        _smokePaint.AlbedoColor = Smoky with { A = 1 - (1 - smoke * Thickest) / (1 - smoke * Veil) };
        string Kind(bool blast, string key) => Left(blast) is > 0 and var n ? $"{key}  {n} {(blast ? "frag" : "smoke")}     " : "";
        _hud.Grenades = _inHand is null ? (Kind(true, "G") + Kind(false, "F")).TrimEnd() : $"{_inHand.Stats.Name}: let go to throw";
        _hud.Show(_player, Gun, Kit, _stance, _client.Me.Health, dt);
        if (_client.Round is { Phase: Phase.Ready } r) _hud.Big = $"{_client.Rules!.Match.Name}\n" + (_client.Rules.Match.Skirmish is { } sides ? $"You are with the {sides.Sides[_client.Me.Team == 2 ? 1 : 0].Name}. {_client.Level} bots fill both sides" : _client.Rules.Match.Assault is { Waves: > 0 } ? $"{_client.Level} bots will come in waves. Keep them out of the ring" : $"{_client.Level} bots, {_client.Round.BotsLeft} to beat at the first point")
            + $"\nStarts in {Math.Ceiling(r.NextIn):0}\n\nL  change your loadout" + (r.Skirmish is null ? "" : "     J  change sides");
        else if (_client.Round.Phase == Phase.Live && alive) _hud.Big = "";
        if (_client.Round.Phase is not (Phase.Live or Phase.None)) return;
        var watching = watched is null ? "" : $"\nWatching {watched.Name}" + (Mates.Count() > 1 ? ", click for the next" : "");
        if (!alive && _client.Round.Skirmish is { } s)
        {
            var back = s.WaveIn(_client.Me.Team);
            _hud.Big = $"{_killedBy}\n{(back > 0 ? $"Your side returns in {Math.Ceiling(back):0}" : s.Waves(_client.Me.Team) > 0 ? "Your side returns soon" : "No waves left for your side")}{watching}";
        }
        else if (!alive && _out) _hud.Big = $"{_killedBy}\nNo respawns left. You return when a point is taken{watching}";
        else if (!alive && _respawnAt > _now) _hud.Big = $"{_killedBy}\nBack in {Math.Ceiling(_respawnAt - _now):0}{watching}";
    }

    // ---- Watching friends while down ----

    double _diedAt;
    byte _watching;

    IEnumerable<Net.Peer> Mates => _client!.Players.Values.Where(p => p != _client.Me && p.Alive && p.Team != 0 && p.Team == _client.Me!.Team && p.Track.Ready).OrderBy(p => p.Id);

    /// <summary>Who the camera follows while the player is down: someone on the same side, the nearest at first.</summary>
    public Net.Peer? Watched()
    {
        if (_now < _diedAt + 1.5) return null;
        var mates = Mates.ToList();
        var who = mates.Find(p => p.Id == _watching) ?? mates.MinBy(p => Num.Vector3.Distance(p.Track.Latest.Position, _player.Position));
        _watching = who?.Id ?? 0;
        return who;
    }

    void WatchNext()
    {
        var mates = Mates.ToList();
        if (mates.Count > 0) _watching = (mates.Find(p => p.Id > _watching) ?? mates[0]).Id;
    }

    /// <summary>Over their shoulder, closer when a wall is in the way.</summary>
    void WatchFrom(Net.Peer who)
    {
        var pose = who.Track.At(_now);
        var turn = Basis.FromEuler(new(pose.Pitch, pose.Yaw, 0));
        var head = pose.Position.G() + new Vector3(0, pose.Height - 0.05f, 0);
        var to = head + turn * new Vector3(0.45f, 0.25f, 1.9f);
        var wall = _world.Ray(head.N(), to.N());
        if (wall.Hit) to = head.Lerp(wall.Point.G(), 0.85f);
        _camera.Position = to;
        _camera.Basis = turn;
    }

    public void ShowForShot(bool details) => _hud.DetailsVisible = details;

    static string RoundText(RoundState round, AssaultStats assault)
    {
        if (round.Phase != Phase.Live || round.Point >= assault.Points.Length) return "";
        var point = assault.Points[round.Point];
        if (round.Holding)
        {
            var threat = round.Contested ? "they are inside, clear them out" : round.Progress > 0 ? $"they are taking it back, {round.Progress * 100:0}%" : round.BotsLeft == 0 ? "hold it, they are on their way" : "hold it";
            var left = $"Respawns {round.Respawns}{(round.BotsLeft > 0 ? $"     Bots {round.BotsLeft}" : "")}";
            if (round.Wave > 0) return $"{point.Title}: {threat}\nWave {round.Wave} of {assault.Waves:0}     {left}";
            return $"{point.Name}  {point.Title}: {threat}\nHold for {Math.Ceiling(round.NextIn):0} s     {left}";
        }
        var state = point.IsSupplies ? round.Contested ? "a bot is too close to set a charge" : round.Progress > 0 ? $"setting a charge, {round.Progress * 100:0}%" : "blow up the supplies with a frag, or set a charge beside them" : round.Contested ? "contested, clear the bots out" : round.Progress > 0 ? $"taking, {round.Progress * 100:0}%" : "get inside the ring";
        return $"{point.Name}  {point.Title}: {state}\n{(int)round.TimeLeft / 60}:{(int)round.TimeLeft % 60:00}     Respawns {round.Respawns}     Bots {round.BotsLeft}";
    }

    string SkirmishText(RoundState round, SkirmishState s, SkirmishStats stats)
    {
        int us = _client!.Me!.Team == 2 ? 2 : 1, them = 3 - us;
        var points = stats.Points.Select((p, i) => $"{p.Name} {(s.Points[i].Owner == 0 ? "open" : s.Points[i].Owner == us ? "yours" : "theirs")}{(s.Points[i].Contested ? " (contested)" : s.Points[i].Taking != 0 ? $" ({s.Points[i].Progress * 100:0}% {(s.Points[i].Taking == us ? "yours" : "theirs")})" : "")}");
        return $"{string.Join("     ", points)}\n{(int)round.TimeLeft / 60}:{(int)round.TimeLeft % 60:00}     {stats.Sides[us - 1].Name} (you) waves {s.Waves(us)}     {stats.Sides[them - 1].Name} waves {s.Waves(them)}";
    }

    /// <summary>How the round went, who did what, and the matches to choose from.</summary>
    string ResultText(RoundState round, MatchStats played)
    {
        int us = _client!.Me!.Team == 2 ? 2 : 1;
        bool won = round.WonBy(us);
        var why = round.Skirmish is { } s
            ? s.Points.All(p => p.Owner == s.Points[0].Owner) ? $"The {played.Skirmish!.Sides[won ? us - 1 : 2 - us].Name} held every point" : round.TimeLeft <= 0 ? "Decided when time ran out" : $"The {played.Skirmish!.Sides[won ? 2 - us : us - 1].Name} had nobody left"
            : won ? round.Wave > 0 ? "Every wave beaten" : played.Points.All(p => p.IsSupplies) ? "All their supplies destroyed" : "Every point taken" : round.TimeLeft <= 0 ? "Out of time" : round.Wave > 0 && round.Progress == 0 && round.Holding == false ? $"They took {played.Points[0].Title}" : "Everyone was down with no respawns left";
        var took = (int)((played.Assault?.TimeLimitS ?? played.Skirmish!.TimeLimitS) - round.TimeLeft);
        var count = round.Skirmish is { } k ? $"Points {k.Points.Count(p => p.Owner == us)} of {k.Points.Length}     Waves left {k.Waves(us)}, theirs {k.Waves(3 - us)}" : $"{(round.Wave > 0 ? $"Wave {round.Wave} of {played.Assault!.Waves:0}" : $"Points {round.Point} of {played.Points.Length}")}     Respawns left {round.Respawns}";
        var text = new StringBuilder()
            .AppendLine($"{(won ? "ROUND WON" : "ROUND LOST")}   {_client!.Rules!.Match.Name}")
            .AppendLine($"{why}\n")
            .AppendLine($"Time {took / 60}:{took % 60:00}     {count}\n")
            .AppendLine(Table())
            .AppendLine();
        var rounds = _client.Rules.Rounds;
        string Choices(string title, IReadOnlyList<(string Id, string Name)> list, string key, int first, int most, string now)
        {
            var text = new StringBuilder().AppendLine(title);
            foreach (var (i, (id, name)) in list.Take(most).Index())
            {
                var votes = _client.Votes.Values.Count(v => v.Match == id || v.Level == id);
                var (match, level) = _client.Votes.GetValueOrDefault(_client.Me!.Id);
                text.AppendLine($"{(match == id || level == id ? ">" : " ")} {key}{(first + i) switch { 10 => "0", 11 => "-", 12 => "=", var n => $"{n}" },-2}  {name + (now == name ? "  (now)" : ""),-40}{(votes == 0 ? "" : votes == 1 ? "1 vote" : $"{votes} votes")}");
            }
            return text.ToString();
        }
        text.AppendLine(Beside([Choices("NEXT MATCH   press its key to vote", rounds, "", 1, 12, _client.Rules.Match.Name), Choices("BOTS   F5 and up", _levels, "F", 5, 8, _client.Level)]));
        return text.Append($"\nStarts in {Math.Max(0, Math.Ceiling(round.NextIn)):0}. Without votes nothing changes.").ToString();
    }

    string ScoreText() => Table() + $"\n\nPing {_client!.PingMs} ms";

    string Table()
    {
        bool points = _client!.Rules!.Match.HasRounds;
        if (_client.Rules.Match.Skirmish is not { } sides) return Rows("", _client.Players.Values.Where(p => p.Id < 200 && !p.IsBot), points);
        // Two lists, yours first. Bots are named while there is room, and otherwise only count in the total.
        return Beside(new[] { _client.Me!.Team, 3 - _client.Me.Team }.Select(side =>
        {
            var all = _client.Players.Values.Where(p => p.Team == side).ToList();
            var list = Rows(sides.Sides[side - 1].Name.ToUpperInvariant(), all.Where(p => !p.IsBot || all.Count <= 8), points);
            return list + $"\n{$"  All {all.Count}",-26}{all.Sum(p => p.Kills),6}{all.Sum(p => p.Deaths),8}";
        }));
    }

    /// <summary>Blocks of text next to each other, to keep the screens between rounds low enough to fit.</summary>
    static string Beside(IEnumerable<string> blocks)
    {
        var all = blocks.Select(b => b.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray()).ToList();
        var wide = all.Select(b => b.Max(l => l.Length)).ToList();
        return string.Join("\n", Enumerable.Range(0, all.Max(b => b.Length)).Select(i => string.Join("     ", all.Select((b, n) => (i < b.Length ? b[i] : "").PadRight(wide[n]))).TrimEnd()));
    }

    string Rows(string title, IEnumerable<Net.Peer> who, bool points)
    {
        var rows = who.OrderByDescending(p => p.Kills).ThenBy(p => p.Deaths).ToList();
        return $"{title,-26}{"Kills",6}{"Deaths",8}{(points ? $"{"Points",8}" : "")}\n" + string.Join("\n", rows.Select(p => $"{(p == _client!.Me ? "> " : "  ") + p.Name,-26}{p.Kills,6}{p.Deaths,8}{(points ? $"{p.Taken,8}" : "")}"));
    }

    string DetailText() => new StringBuilder()
        .AppendLine($"PICTURE\n{Engine.GetFramesPerSecond():0} frames a second, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draws, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame) / 1e6:0.0} M triangles\n{Style.Now?.Name ?? "plain"}, {(Style.High ? "high" : "low")}, {RenderingServer.GetCurrentRenderingMethod()}\n")
        .AppendLine($"YOUR LAST MOVE\nTo full speed       {_startTime,6:0.00} s\nTo a stop           {_stopTime,6:0.00} s\n")
        .AppendLine($"YOUR LAST ROUND\n{_hitText}\nMuzzle {Kit.Ammo.MuzzleSpeed(Kit.Weapon.BarrelMm):0} m/s   Ping {_client!.PingMs} ms\n")
        .AppendLine($"SCRIPTED TIMINGS\n{_feelText}\n")
        .Append($"WHERE NUMBERS COME FROM\n{_originText}")
        .ToString();
}
