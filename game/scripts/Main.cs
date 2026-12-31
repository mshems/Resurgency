using System.Text;
using Godot;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

/// <summary>Reads input, runs the simulation at 60 ticks a second and draws the result smoothly.</summary>
public partial class Main : Node3D
{
    const string Loadout = "loadout.rifleman";
    const float FieldOfView = 60;       // vertical degrees, about 91 horizontal at 16:9
    const float MouseTurn = 0.0022f;

    readonly Camera3D _camera = new() { Near = 0.02f, Far = 300, Fov = FieldOfView };
    readonly GunView _gunView = new();
    readonly Hud _hud = new();
    readonly Sounds _sounds = new();
    readonly List<(Projectile Shot, MeshInstance3D Mesh)> _shots = [];
    readonly Queue<MeshInstance3D> _marks = new();
    GodotWorld _world = null!;
    string _configFolder = "";
    long _configStamp;
    double _configCheck;
    string _feelText = "", _originText = "", _hitText = "none yet";

    PlayerState _player, _before;
    GunState _gun;
    Stance _stance;
    float _yaw, _pitch, _stride;
    Vector2 _pendingKick;
    bool _reloadPressed;
    int _startTicks = -1, _stopTicks = -1;
    float _startTime, _stopTime;

    /// <summary>When set, a script plays instead of the keyboard. Used by the self-test.</summary>
    public Func<Command>? Script;
    public Kit Kit { get; private set; } = null!;
    public PlayerState Player => _player;
    public GunState Gun => _gun;
    public int TargetsStruck { get; private set; }
    /// <summary>Current yaw and pitch, recoil included.</summary>
    public Vector2 View => new(_yaw, _pitch);
    public string Caption { set => _hud.Caption = value; }

    public override void _Ready()
    {
        AddLight();
        Course.Build(this);
        AddChild(_camera);
        _camera.AddChild(_gunView);
        AddChild(_hud);
        AddChild(_sounds);
        _world = new GodotWorld(GetWorld3D());

        // In an exported build the config folder sits beside the game, so it stays editable.
        _configFolder = OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("res://config")
            : Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "config");
        _configStamp = Stamp();
        if (!LoadConfig()) { SetProcess(false); SetPhysicsProcess(false); return; }
        Respawn();

        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--selftest") || args.Contains("--shots")) AddChild(new SelfTest(this, args.Contains("--shots")));
        if (args.Contains("--demo")) AddChild(new Demo(this));
    }

    public override void _ExitTree() => _world.Dispose();

    void AddLight()
    {
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-52, 38, 0), ShadowEnabled = true, LightEnergy = 0.62f, LightColor = new("fff3e0"),
            DirectionalShadowMaxDistance = 60,
        });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new("bcc9d1"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new("c3d0dc"), AmbientLightEnergy = 0.42f,
            },
        });
    }

    public void Respawn() => Teleport(Course.Spawn, 0);

    public void Teleport(Vector3 at, float yaw, Stance stance = Stance.Stand)
    {
        _player = PlayerState.Spawn(at.N(), Kit.Movement);
        _stance = stance;
        _player.Height = stance switch { Stance.Prone => Kit.Movement.ProneHeight, Stance.Crouch => Kit.Movement.CrouchHeight, _ => Kit.Movement.StandHeight };
        _before = _player;
        _gun = GunState.Fresh(Kit.Weapon);
        (_yaw, _pitch, _pendingKick) = (yaw, 0, default);
    }

    // ---- Config files ----

    long Stamp()
    {
        try
        {
            return Directory.EnumerateFiles(_configFolder, "*.json", SearchOption.AllDirectories)
                .Aggregate(17L, (sum, f) => unchecked(sum * 31 + File.GetLastWriteTimeUtc(f).Ticks + f.GetHashCode()));
        }
        catch (IOException) { return 0; }
    }

    bool LoadConfig()
    {
        try
        {
            var kit = ConfigStore.Load(_configFolder).BuildKit(Loadout, out var origins);
            Kit = kit;
            _feelText = string.Join("\n", FeelReport.Measure(kit).Select(r => $"{r.Name,-20}{r.Value,6:0.00} {r.Unit}"));
            string[] shown = ["aim_time_s", "weight_kg", "recoil.pitch_deg"];
            _originText = string.Join("\n", shown.Select(k => $"{k}\n" + string.Join("\n", origins[k].Select(o => "    " + o))));
            _gunView.Rebuild(kit);
            _gun.Rounds = Math.Min(_gun.Rounds, (int)kit.Weapon.MagazineRounds);
            return true;
        }
        catch (Exception e) when (e is ConfigException or IOException)
        {
            GD.PrintErr(e.Message);
            _hud.Say("Config problem, keeping the last good values:\n" + e.Message, problem: true);
            return false;
        }
    }

    // ---- Input ----

    public override void _UnhandledInput(InputEvent e)
    {
        if (Script is not null) return;
        bool playing = Input.MouseMode == Input.MouseModeEnum.Captured;
        switch (e)
        {
            case InputEventMouseMotion move when playing:
                var scale = MouseTurn / float.Lerp(1, Kit.Weapon.Zoom * 1.3f, _gun.Aim);
                _yaw -= move.ScreenRelative.X * scale;
                _pitch = Mathf.Clamp(_pitch - move.ScreenRelative.Y * scale, -1.5f, 1.5f);
                break;
            case InputEventMouseButton { Pressed: true } when !playing:
                Input.MouseMode = Input.MouseModeEnum.Captured;
                _hud.HelpVisible = false;
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                switch (key.PhysicalKeycode)
                {
                    case Key.Escape: Input.MouseMode = Input.MouseModeEnum.Visible; _hud.HelpVisible = true; break;
                    case Key.C or Key.Ctrl: _stance = _stance == Stance.Crouch ? Stance.Stand : Stance.Crouch; break;
                    case Key.Z: _stance = _stance == Stance.Prone ? Stance.Stand : Stance.Prone; break;
                    case Key.Shift or Key.Space: _stance = Stance.Stand; break;
                    case Key.R: _reloadPressed = true; break;
                    case Key.T: Respawn(); break;
                    case Key.F1: _hud.DetailsVisible = !_hud.DetailsVisible; break;
                }
                break;
        }
    }

    Command ReadInput()
    {
        var c = new Command { Yaw = _yaw, Pitch = _pitch, Stance = _stance };
        if (Input.MouseMode != Input.MouseModeEnum.Captured) return c;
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
        _reloadPressed = false;
        return c;
    }

    // ---- Fixed tick ----

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        Command c;
        if (Script is not null) { c = Script(); (_yaw, _pitch, _stance) = (c.Yaw, c.Pitch, c.Stance); }
        else c = ReadInput();

        _before = _player;
        Movement.Step(ref _player, c, Kit.Movement, Kit.CarriedKg, _world, dt);
        if (_player.LandingPenalty == 1 && _before.LandingPenalty < 1) _sounds.Play("land");
        if (_player.Grounded && (_stride += _player.Speed * dt) > (_player.Sprinting ? 2.1f : 1.5f)) { _stride = 0; _sounds.Play("step"); }
        TimeStartsAndStops(c, dt);

        var result = Sim.Gun.Step(ref _gun, c, _player, Kit, _world, dt);
        _pendingKick += new Vector2(result.ViewKick.X, result.ViewKick.Y);
        if (result.DryFired || result.ReloadStarted || result.ReloadDone) _sounds.Play("click");
        if (result.Fired)
        {
            _sounds.Play("shot");
            _gunView.Fired(Kit);
            Launch(Projectile.Fire(Movement.Eye(_player, Kit.Movement, c.Yaw), result.Direction, Kit));
        }
        FlyShots(dt);
        if (_player.Position.Y < -20) Respawn();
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

    void Launch(Projectile shot)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new(0.02f, 0.02f, 1.2f) }, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("ffd98a"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        AddChild(mesh);
        _shots.Add((shot, mesh));
    }

    void FlyShots(float dt)
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var (shot, mesh) = _shots[i];
            var hit = shot.Step(_world, 9.81f, dt);
            if (hit.Hit)
            {
                Mark(hit.Point.G(), hit.Normal.G());
                var what = "surface";
                if (_world.LastRayNode is Target target)
                {
                    target.Strike();
                    TargetsStruck++;
                    _sounds.Play("steel");
                    what = "TARGET";
                }
                _hitText = $"{what} at {shot.Travelled:0} m, {shot.Velocity.Length():0} m/s";
            }
            if (shot.Done) { mesh.QueueFree(); _shots.RemoveAt(i); continue; }
            if (shot.Travelled > 6)
            {
                mesh.Visible = true;
                mesh.LookAtFromPosition(shot.Position.G(), (shot.Position + shot.Velocity).G());
            }
            _shots[i] = (shot, mesh);
        }
    }

    void Mark(Vector3 at, Vector3 normal)
    {
        var mark = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new(0.045f, 0.045f, 0.045f) }, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("23272b"), Roughness = 1 },
        };
        AddChild(mark);
        _marks.Enqueue(mark);
        if (_marks.Count > 80) _marks.Dequeue().QueueFree();
    }

    // ---- Drawing ----

    public override void _Process(double delta)
    {
        float dt = (float)delta;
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
        // Smooth out the pop of climbing a step.
        var eye = Movement.Eye(shown, Kit.Movement, _yaw).G();
        _eyeY = Mathf.Abs(_eyeY - eye.Y) > 1 ? eye.Y : Mathf.Lerp(_eyeY, eye.Y, 1 - Mathf.Exp(-dt * 30));
        eye.Y = _eyeY;
        _camera.Position = eye;
        _camera.Rotation = new(_pitch, _yaw, -shown.Lean * Mathf.DegToRad(Kit.Movement.LeanDeg));
        float zoom = float.Lerp(1, Kit.Weapon.Zoom, _gun.Aim);
        _camera.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(FieldOfView / 2)) / zoom));

        _gunView.Show(_gun, _player, Kit, new(_yaw, _pitch), dt);
        _hud.Show(_player, _gun, Kit, _stance, dt);
        if (_hud.DetailsVisible) _hud.Details = DetailText();

        if ((_configCheck += delta) > 0.4)
        {
            _configCheck = 0;
            var stamp = Stamp();
            if (stamp != _configStamp)
            {
                _configStamp = stamp;
                if (LoadConfig()) _hud.Say("Config reloaded");
            }
        }
    }

    float _eyeY;

    public void ShowForShot(bool help, bool details)
    {
        _hud.HelpVisible = help;
        _hud.DetailsVisible = details;
    }

    string DetailText() => new StringBuilder()
        .AppendLine($"YOUR LAST MOVE\nTo full speed       {_startTime,6:0.00} s\nTo a stop           {_stopTime,6:0.00} s\nLast round: {_hitText}\n")
        .AppendLine($"SCRIPTED TIMINGS\n{_feelText}\n")
        .Append($"WHERE NUMBERS COME FROM\n{_originText}")
        .ToString();
}
