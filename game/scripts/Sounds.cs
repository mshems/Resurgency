using Godot;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

/// <summary>
/// Everything that is heard. The files in res://sounds are made by tools/make_sounds.py, and config/sound/mix.json says how loud each is.
/// Sounds in the world take time to arrive, get duller behind walls, and share a limited number of voices.
/// </summary>
public partial class Sounds : Node
{
    const uint Solid = 1;
    // Each bus sends to an earlier one, as the engine requires.
    const string World = "World", Loud = "Shots", Soft = "Soft", Corner = "Corner", Behind = "Behind", Signals = "Signals";

    sealed class Voice
    {
        public required AudioStreamPlayer3D Player;
        public double At = double.MaxValue;     // when a sound still on its way arrives
    }

    /// <summary>What was last heard from one person.</summary>
    sealed class Person { public float Reload, Height, Vault, Top = float.NaN; public bool Alive = true; public double Echoed; }

    readonly Dictionary<string, AudioStream[]> _files = [];
    readonly Dictionary<string, int> _last = [];
    /// <summary>
    /// Plays any number of the same sound at once. The engine objects are kept here for good: fetching them anew for every shot
    /// leaves .NET's clean-up thread to let go of them while the game is using them, and that has crashed exported builds.
    /// </summary>
    sealed class Hand { public required AudioStreamPlayer Player; public required AudioStreamPolyphonic Stream; public AudioStreamPlaybackPolyphonic? Playback; }
    readonly Dictionary<string, Hand> _own = [];
    World3D? _world;
    PhysicsDirectSpaceState3D? _space;
    readonly Dictionary<int, Person> _people = [];
    readonly HashSet<Round> _passed = [];
    readonly List<(double At, Action Play)> _later = [];
    readonly Random _random = new(7);
    readonly AudioStreamPlayer _wind = new() { Bus = World };
    readonly PhysicsRayQueryParameters3D _ray = new() { CollisionMask = Solid };
    readonly float[] _walls = new float[8], _roofs = new float[5];
    AudioEffectReverb _reverb = null!;
    AudioEffectLowPassFilter _dullness = null!, _corner = null!, _behind = null!;
    SoundStats _mix = new();
    Voices _book = new(48);
    Voice[] _voices = [];
    double _now;
    Vector3 _ear;
    (float Open, float Street, float Room) _around = (1, 0, 0);
    int _probe;
    float _dull, _aim, _volume = 1;
    bool _listening;
    ulong _lastFrame;

    /// <summary>Counts for the tests: sounds started, by file name.</summary>
    public Dictionary<string, int> Heard { get; } = [];
    public (float Open, float Street, float Room) Around => _around;
    public int Playing => _book.Playing(_now);
    public int Dropped => _book.Taken + _book.Refused;
    public float Dull => _dull;
    public static float PeakDb => Mathf.Max(AudioServer.GetBusPeakVolumeLeftDb(0, 0), AudioServer.GetBusPeakVolumeRightDb(0, 0));

    /// <summary>The player's own volume, 0 to 1, on top of what the mix says.</summary>
    public float Volume { set { _volume = value; SetMaster(); } }

    public override void _Ready()
    {
        ProcessPriority = 100;  // after the camera has moved
        BuildBuses();
        foreach (var file in ResourceLoader.ListDirectory("res://sounds"))
        {
            // drops _1.wav
            if (file.LastIndexOf('_') is not (> 0 and var cut)) continue;
            var name = file[..cut];
            if (_files.ContainsKey(name)) continue;
            var all = new List<AudioStream>();
            for (int i = 1; ; i++)
            {
                var path = $"res://sounds/{name}_{i}{Path.GetExtension(file)}";
                if (!ResourceLoader.Exists(path)) break;
                if (GD.Load<AudioStream>(path) is { } stream) all.Add(stream);
            }
            if (all.Count > 0) _files[name] = [.. all];
        }
        if (_files.Count == 0) GD.PrintErr("No sounds found. Run: godot --headless --path game --import");
        if (_files.TryGetValue("wind", out var wind))
        {
            if (wind[0] is AudioStreamOggVorbis ogg) ogg.Loop = true;
            _wind.Stream = wind[0];
        }
        AddChild(_wind);
        Use(_mix);
    }

    void BuildBuses()
    {
        static int Bus(string name, string to)
        {
            int at = AudioServer.GetBusIndex(name);
            if (at >= 0) return at;
            AudioServer.AddBus();
            at = AudioServer.BusCount - 1;
            AudioServer.SetBusName(at, name);
            AudioServer.SetBusSend(at, to);
            return at;
        }
        int world = Bus(World, "Master"), soft = Bus(Loud, World) + 1;
        Bus(Soft, World);
        int corner = Bus(Corner, World), behind = Bus(Behind, World);
        Bus(Signals, "Master");
        AudioServer.AddBusEffect(world, _dullness = new() { CutoffHz = 20000, Resonance = 0.3f });
        AudioServer.AddBusEffect(world, _reverb = new() { RoomSize = 0.3f, Damping = 0.6f, Dry = 1, Wet = 0, Hipass = 0.15f, PredelayMsec = 12, PredelayFeedback = 0.1f });
        // Shots push small sounds down for a moment, as ears do.
        AudioServer.AddBusEffect(soft, new AudioEffectCompressor { Sidechain = Loud, Threshold = -22, Ratio = 5, AttackUs = 800, ReleaseMs = 220 });
        AudioServer.AddBusEffect(corner, _corner = new() { Resonance = 0.3f });
        AudioServer.AddBusEffect(behind, _behind = new() { Resonance = 0.3f });
        // Many guns at once must not crackle.
        AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.8f, Release = 0.12f });
    }

    /// <summary>Takes new settings, also in the middle of a match.</summary>
    public void Use(SoundStats mix)
    {
        _mix = mix;
        (_corner.CutoffHz, _behind.CutoffHz) = (mix.Room.CornerHz, mix.Room.BehindHz);
        SetMaster();
        if (_voices.Length != (int)mix.Voices)
        {
            foreach (var v in _voices) v.Player.QueueFree();
            _book = new((int)mix.Voices);
            _voices = new Voice[(int)mix.Voices];
            for (int i = 0; i < _voices.Length; i++)
            {
                // Loudness over distance is worked out here, so the engine only does left and right.
                var player = new AudioStreamPlayer3D { AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, AttenuationFilterCutoffHz = 20500, MaxDb = 6, PanningStrength = 1.1f };
                AddChild(player);
                _voices[i] = new() { Player = player };
            }
        }
        foreach (var name in mix.Sounds.Keys)
            if (name != "own_step" && _files.Count > 0 && !_files.ContainsKey(name)) GD.PrintErr($"config/sound/mix.json: there is no sound called \"{name}\"");
    }

    void SetMaster()
    {
        AudioServer.SetBusVolumeDb(0, _mix.MasterDb + Hearing.Db(_volume * _volume));
        AudioServer.SetBusMute(0, _volume <= 0.001f);
    }

    /// <summary>Sounds in the mix that have no file, as when new ones came in and Godot has not imported them yet. own_step only sets a level.</summary>
    public IEnumerable<string> Silent => _mix.Sounds.Keys.Where(name => name != "own_step" && !_files.ContainsKey(name));

    /// <summary>For comparing: recordings or not, whatever the config says.</summary>
    public bool? Recorded { get; set; }

    AudioStream? Pick(string name)
    {
        if (!((Recorded ?? _mix.Real(name)) && _files.TryGetValue("real_" + name, out var all)) && !_files.TryGetValue(name, out all)) return null;
        // Never the same one twice in a row.
        int i = _random.Next(all.Length);
        if (all.Length > 1 && _last.TryGetValue(name, out var last) && last == i) i = (i + 1) % all.Length;
        _last[name] = i;
        Heard[name] = Heard.GetValueOrDefault(name) + 1;
        return all[i];
    }

    float Vary(float amount) => 1 + ((float)_random.NextDouble() * 2 - 1) * amount;

    // ---- Sounds that are not at a place ----

    /// <summary>Plays for the player alone: their own hands, or a signal.</summary>
    public void Play(string name) => Mine(name, _mix.Level(name).Db, 1, name is "hit" or "blocked" or "beep" or "chat" or "horn" or "ringing" ? Signals : Soft);

    void Mine(string name, float db, float pitch, string bus)
    {
        if (Pick(name) is not { } stream) return;
        if (!_own.TryGetValue(name, out var hand))
        {
            var many = new AudioStreamPolyphonic { Polyphony = 8 };
            _own[name] = hand = new() { Stream = many, Player = new() { MaxPolyphony = 1, Stream = many, Bus = bus } };
            AddChild(hand.Player);
        }
        if (hand.Playback is null || !hand.Player.Playing)
        {
            hand.Player.Play();
            hand.Playback = hand.Player.GetStreamPlayback() as AudioStreamPlaybackPolyphonic;
        }
        hand.Playback?.PlayStream(stream, 0, db, pitch * Vary(_mix.Level(name).Vary));
    }

    // ---- Sounds in the world ----

    public void PlayAt(string name, Vector3 at)
    {
        if (name == "blast") Blast(at);
        else if (name == "hiss") { At("smoke_pop", at); At("hiss", at); }
        else At(name, at);
    }

    int At(string name, Vector3 at, float extraDb = 0, float pitch = 1, string bus = World)
    {
        var level = _mix.Level(name);
        return Send(name, at, level.Db + extraDb, level.ReachM, pitch * Vary(level.Vary), level.Priority, bus);
    }

    /// <summary>Works out how a sound reaches the ear, and starts it if it is worth a voice. Returns which voice, or -1.</summary>
    int Send(string name, Vector3 at, float db, float reach, float pitch, float priority, string bus, float? delay = null)
    {
        if (!_listening) return -1;
        float distance = _ear.DistanceTo(at);
        db = Hearing.Loudness(db, distance, reach, _mix.FallDb);
        if (db < _mix.SilentDb) return -1;
        var wall = Wall(at);
        if (wall > 0) (db, bus) = wall == 1 ? (db + _mix.Room.CornerDb, Corner) : (db + _mix.Room.BehindDb, Behind);
        if (db < _mix.SilentDb || Pick(name) is not { } stream) return -1;
        var wait = delay ?? Hearing.Delay(distance, _mix.SpeedOfSound);
        int i = _book.Take(_now, wait + stream.GetLength() / pitch, db + priority);
        if (i < 0) return -1;
        var voice = _voices[i];
        voice.Player.Stop();
        (voice.Player.Stream, voice.Player.VolumeDb, voice.Player.PitchScale, voice.Player.Bus) = (stream, db, pitch, bus);
        voice.Player.GlobalPosition = distance < 0.3f ? _ear + Vector3.Down * 0.3f : at;
        if (wait < 0.012f) { voice.At = double.MaxValue; voice.Player.Play(); }
        else voice.At = _now + wait;
        return i;
    }

    /// <summary>0 when nothing is in the way, 1 when the sound comes over the wall, 2 when it is fully behind one.</summary>
    int Wall(Vector3 at)
    {
        // Stop short of the source, which may itself be a mark on a wall.
        var to = at.MoveToward(_ear, 0.25f);
        if (!Blocked(_ear, to)) return 0;
        var over = Vector3.Up * 2.4f;
        return Blocked(_ear, _ear + over) || Blocked(at, at + over) || Blocked(_ear + over, to + over) ? 2 : 1;
    }

    bool Blocked(Vector3 from, Vector3 to)
    {
        using var hit = Look(from, to);
        return hit is not null;
    }

    Godot.Collections.Dictionary? Look(Vector3 from, Vector3 to)
    {
        (_ray.From, _ray.To) = (from, to);
        _space ??= (_world = GetViewport().World3D).DirectSpaceState;
        var hit = _space.IntersectRay(_ray);
        if (hit.Count > 0) return hit;
        hit.Dispose();
        return null;
    }

    /// <summary>What someone standing here has under their boots.</summary>
    string Ground(Vector3 feet)
    {
        using var hit = Look(feet + Vector3.Up * 0.3f, feet + Vector3.Down * 0.5f);
        if (hit is null) return "concrete";
        var node = hit["collider"].As<Node>();
        var material = node.HasMeta("material") ? node.GetMeta("material").AsString() : "material.steel";
        var step = _mix.Steps.GetValueOrDefault(material, "concrete");
        return _files.ContainsKey("step_" + step) ? step : "concrete";
    }

    // ---- Guns ----

    static bool Quiet(Kit kit, ShotStats s) => kit.Weapon.Loudness < s.QuietBelow;

    (string Sample, float Db, float Pitch) Voiced(Kit kit)
    {
        var gun = _mix.Gun(kit.Weapon.Caliber);
        var sample = _files.ContainsKey(gun.Sample + "_near") ? gun.Sample : "light_rifle";
        // A short barrel lets the powder out while it still burns: sharper and a little louder.
        var barrel = kit.Weapon.Look.Shape == Shape.Pistol ? 1 : Mathf.Clamp(kit.Weapon.BarrelMm / 460, 0.6f, 1.5f);
        return (sample, gun.Db + Hearing.Db(kit.Weapon.Loudness) - Hearing.Db(barrel) * 0.25f, gun.Pitch * Mathf.Pow(barrel, -0.12f));
    }

    string QuietName(string sample) => _files.ContainsKey(sample + "_quiet") ? sample + "_quiet" : "light_rifle_quiet";

    /// <summary>The local player's own shot. With a case that is seen to fall, <see cref="CaseLanded"/> is what makes it ring.</summary>
    public void FiredByMe(Kit kit, Vector3 eye, float yaw, bool caseShown = false)
    {
        var (sample, db, pitch) = Voiced(kit);
        var s = _mix.Shots;
        if (Quiet(kit, s)) Mine(QuietName(sample), s.OwnDb + s.QuietDb + db, pitch, Loud);
        else
        {
            Mine(sample + "_own", s.OwnDb + db, pitch, Loud);
            Echo(s.OwnDb + db + s.TailDb, pitch);
        }
        if (caseShown) return;
        var side = eye + new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw)) * 1.3f;
        Casing(side);
    }

    /// <summary>What the surroundings answer to one's own shot. A new shot takes over from the last echo.</summary>
    void Echo(float db, float pitch)
    {
        foreach (var (name, share) in new[] { ("tail_open", _around.Open), ("tail_street", _around.Street), ("tail_room", _around.Room) })
            if (share > 0.15f) Mine(name, db + Hearing.Db(Mathf.Sqrt(share)), pitch, Loud);
    }

    /// <summary>Someone else's shot.</summary>
    public void FiredBy(int who, Kit kit, Vector3 at)
    {
        if (!_listening) return;
        var (sample, db, pitch) = Voiced(kit);
        var s = _mix.Shots;
        float distance = _ear.DistanceTo(at);
        if (distance < s.CasingsM) Casing(at + Vector3.Right * 0.5f);
        pitch *= Vary(0.03f);
        db += s.OthersDb;
        if (Quiet(kit, s)) { Send(QuietName(sample), at, db + s.QuietDb, s.ReachM * 0.6f, pitch, 6, Loud); return; }
        var (near, far) = Hearing.Blend(distance, s.NearM, s.FarM);
        if (near > 0.05f) Send(sample + "_near", at, db + Hearing.Db(near), s.ReachM, pitch, 10, Loud);
        // Close by, the shot also rolls away over the surroundings. In a burst that is heard as one roll, so a few are enough.
        var person = Of(who);
        if (far < 0.4f && _now < person.Echoed + 0.25) return;
        person.Echoed = _now;
        Send(sample + "_far", at, db + Hearing.Db(Mathf.Max(far, 0.4f)), s.ReachM, pitch, 2, Loud);
    }

    /// <summary>A case that nobody sees fall: it rings about when it would land.</summary>
    void Casing(Vector3 from) => _later.Add((_now + 0.38 + _random.NextDouble() * 0.2, () => CaseLanded(from + Vector3.Down * 1.5f)));

    /// <summary>A spent case met the ground here. Sand swallows most of it.</summary>
    public void CaseLanded(Vector3 at)
    {
        var ground = Ground(at + Vector3.Up * 0.2f);
        At("casing", at, ground == "sand" ? -14 : ground == "wood" ? -4 : 0, 1, Soft);
    }

    /// <summary>A round flew from one place to another in this tick: it may have gone past the ear.</summary>
    public void Flew(Round round, Num.Vector3 from)
    {
        if (!_listening || !round.Lead || _passed.Contains(round)) return;
        if (Hearing.Passes(from, round.Position, round.Velocity.Length(), _ear.N(), _mix.Crack.HearM) is { } pass && round.Travelled >= _mix.Crack.FromM)
        {
            _passed.Add(round);
            var name = pass.Supersonic ? "crack" : "whiz";
            var level = _mix.Level(name);
            // The file's own swell peaks a tenth of a second in, so a whiz starts at once.
            Send(name, pass.From.G(), level.Db, level.ReachM * Mathf.Max(1, _ear.DistanceTo(pass.From.G()) / Mathf.Max(0.3f, pass.Miss)), Vary(level.Vary), level.Priority, Loud, pass.AfterS);
        }
        if (round.Done) _passed.Remove(round);
    }

    /// <summary>A round struck a wall.</summary>
    public void Struck(WallHit hit, Round round)
    {
        // A few of the pellets of one shot are enough to hear them all.
        if (!round.Lead && _random.Next(4) > 0) return;
        var kind = hit.Material.Split('.')[^1];
        var name = _files.ContainsKey("impact_" + kind) ? "impact_" + kind : "impact_steel";
        var force = Hearing.Db(Mathf.Clamp(hit.SpeedIn / 700, 0.2f, 1.2f));
        At(name, hit.Point.G(), force);
        if (hit.SpeedOut > 0 || kind is not ("concrete" or "steel")) return;
        var steep = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(Mathf.Abs(Num.Vector3.Dot(Num.Vector3.Normalize(round.Velocity), hit.Normal)), 0, 1)));
        if (steep < _mix.Crack.RicochetBelowDeg && _random.NextDouble() < _mix.Crack.RicochetChance) At("ricochet", hit.Point.G(), force);
    }

    double _entered;

    /// <summary>A round went into someone. Pellets that arrive together make one sound.</summary>
    public void Entered(Vector3 at)
    {
        if (_now < _entered + 0.04) return;
        _entered = _now;
        At("impact_flesh", at);
    }

    void Blast(Vector3 at)
    {
        var (near, far) = Hearing.Blend(_ear.DistanceTo(at), 15, 70);
        if (near > 0.05f) At("blast_near", at, Hearing.Db(near), 1, Loud);
        At("blast_far", at, Hearing.Db(Mathf.Max(far, 0.35f)), 1, Loud);
    }

    /// <summary>A blast at this distance leaves the ears ringing.</summary>
    public void Stun(Vector3 at, float radius)
    {
        var amount = 1 - _ear.DistanceTo(at) / Mathf.Max(0.1f, radius * _mix.Ears.BlastReach);
        if (Wall(at + Vector3.Up * 0.3f) == 2) amount *= 0.4f;
        if (amount <= 0.05f) return;
        _dull = Mathf.Max(_dull, Mathf.Min(1, amount * 1.3f));
        Mine("ringing", _mix.Level("ringing").Db + Hearing.Db(_dull), 1, Signals);
    }

    // ---- People ----

    Person Of(int who) => _people.TryGetValue(who, out var p) ? p : _people[who] = new();

    /// <summary>Call every frame for everyone else: steps, reloads and falls.</summary>
    public void Other(int who, in Pose pose, bool alive, bool stepped, MovementStats movement)
    {
        var p = Of(who);
        var at = pose.Position.G();
        if (p.Alive && !alive) At("fall", at + Vector3.Up * 0.2f);
        p.Alive = alive;
        if (!alive) { p.Reload = p.Vault = 0; p.Top = float.NaN; return; }
        Over(p.Vault, pose.Vault, pose.VaultAt.G(), at, mine: false);
        // Coming down from a jump or a ledge is as loud as for oneself. How far they fell is surer than their speed, which news of them may miss.
        float hard = movement.LandingMinFallSpeed * movement.LandingMinFallSpeed / (2 * movement.Gravity);
        if (pose.Grounded && p.Top - at.Y > hard) Land(at, mine: false);
        p.Top = pose.Grounded || pose.Vault > 0 ? float.NaN : float.IsNaN(p.Top) ? at.Y : Mathf.Max(p.Top, at.Y);
        p.Vault = pose.Vault;
        if (stepped) Step(at, new Vector2(pose.Velocity.X, pose.Velocity.Z).Length(), pose.Sprinting, mine: false);
        var hands = at + Vector3.Up * (pose.Height * 0.75f);
        if (p.Reload < 0.2f && pose.Reload is >= 0.2f and < 0.6f) At("magout", hands);
        if (p.Reload is > 0 and < 0.6f && pose.Reload >= 0.6f) At("magin", hands);
        p.Reload = pose.Reload;
    }

    public void Forget(int who) => _people.Remove(who);

    void Step(Vector3 feet, float speed, bool sprinting, bool mine)
    {
        // Slow steps are soft: half the speed is a quarter as loud.
        var force = Mathf.Clamp(40 * Mathf.Log(Mathf.Max(speed, 0.3f) / 4) / Mathf.Log(10), -20, 5);
        var name = "step_" + Ground(feet);
        if (mine) Mine(name, _mix.Level(name).Db + _mix.Level("own_step").Db + force, 1, Soft);
        else At(name, feet + Vector3.Up * 0.05f, force, 1, Soft);
        if (!sprinting && _random.NextDouble() > 0.35) return;
        if (mine) Mine("gear", _mix.Level("gear").Db + force, 1, Soft);
        else At("gear", feet + Vector3.Up, force + 4, 1, Soft);
    }

    /// <summary>Both feet coming down hard.</summary>
    void Land(Vector3 feet, bool mine)
    {
        Step(feet, 7, true, mine);
        Step(feet, 6, false, mine);
    }

    /// <summary>Going over a low wall: gear swings as the legs leave the ground, a hand comes down on top, and the feet land beyond it.</summary>
    /// <param name="was">How far over it was last time, and now: 0 is not at all.</param>
    void Over(float was, float now, Vector3 wall, Vector3 feet, bool mine)
    {
        const float hand = 0.15f, clear = 0.5f, lands = 0.9f;
        bool Passed(float at) => was < at && now >= at;
        void Rustle(float db) { if (mine) Mine("gear", _mix.Level("gear").Db + db, 1, Soft); else At("gear", feet + Vector3.Up, db, 1, Soft); }
        if (Passed(hand))
        {
            if (mine) Play("palm"); else At("palm", wall, 0, 1, Soft);
            Rustle(4);
        }
        if (Passed(clear)) Rustle(2);
        // The last stretch may pass between two looks.
        if (Passed(lands) || was > hand && was < lands && now == 0) { Step(feet, 5, true, mine); Step(feet, 4, false, mine); }
    }

    /// <summary>Call every tick for the local player: steps, landings, stances and the weapon coming up.</summary>
    public void Me(in PlayerState before, in PlayerState now, in GunState gun)
    {
        var feet = now.Position.G();
        if (now.LandingPenalty == 1 && before.LandingPenalty < 1)
            Land(feet, mine: true);
        else if (now.Grounded && now.Speed > 0.5f && Figure.StepBetween(before.Stride, now.Stride)) Step(feet, now.Speed, now.Sprinting, mine: true);
        Over(before.Vault, now.Vault, now.VaultAt.G(), feet, mine: true);
        var me = Of(-1);
        // Halfway through standing up or getting down.
        if (Mathf.Abs(now.Height - me.Height) > 0.3f)
        {
            if (me.Height > 0) Play("gear");
            me.Height = now.Height;
        }
        if (_aim < 0.1f && gun.Aim >= 0.1f) Play("raise");
        _aim = gun.Aim;
    }

    // ---- Listening ----

    /// <summary>Call every frame while in a match, with where the ear is.</summary>
    public void Listen(Vector3 ear, float shaken, float dt)
    {
        _ear = ear;
        if (!_listening)
        {
            _listening = true;
            _wind.Play();
        }
        _wind.VolumeDb = _mix.Level("wind").Db - 5 * _around.Room;
        LookAround();
        if (_passed.Count > 300) _passed.Clear();
        _dull = Mathf.Max(0, _dull - dt / _mix.Ears.RecoverS);
        var dull = Mathf.Clamp(Mathf.Max(_dull, shaken * _mix.Ears.Shaken), 0, 1);
        // Even steps to the ear: from 20 kHz down to the dull limit.
        _dullness.CutoffHz = 20000 * Mathf.Pow(_mix.Ears.DullHz / 20000, dull);
        AudioServer.SetBusVolumeDb(AudioServer.GetBusIndex(World), -7 * _dull);
        var r = _mix.Room;
        _reverb.Wet = _around.Open * r.OpenWet + _around.Street * r.StreetWet + _around.Room * r.RoomWet;
        _reverb.RoomSize = 0.75f - 0.45f * _around.Room;
    }

    /// <summary>Feels out the surroundings with a few looks a frame.</summary>
    void LookAround()
    {
        const float most = 60;
        for (int n = 0; n < 2; n++)
        {
            int i = _probe = (_probe + 1) % 13;
            var way = i < 8 ? new Vector3(Mathf.Cos(i * Mathf.Pi / 4), 0.02f, Mathf.Sin(i * Mathf.Pi / 4))
                : i == 12 ? Vector3.Up : new Vector3(Mathf.Cos(i * Mathf.Pi / 2), 1.6f, Mathf.Sin(i * Mathf.Pi / 2)).Normalized();
            using var hit = Look(_ear, _ear + way * most);
            var far = hit is null ? float.PositiveInfinity : _ear.DistanceTo(hit["position"].AsVector3());
            if (i < 8) _walls[i] = far; else _roofs[i - 8] = far;
        }
        var (_, street, room) = Hearing.Around(_walls, _roofs);
        _around.Street = Mathf.Lerp(_around.Street, street, 0.06f);
        _around.Room = Mathf.Lerp(_around.Room, room, 0.06f);
        _around.Open = Mathf.Max(0, 1 - _around.Street - _around.Room);
    }

    /// <summary>Stops everything in the world, for leaving a match.</summary>
    public void Hush()
    {
        _listening = false;
        _wind.Stop();
        _later.Clear();
        _passed.Clear();
        _people.Clear();
        _dull = 0;
        for (int i = 0; i < _voices.Length; i++) { _voices[i].Player.Stop(); _voices[i].At = double.MaxValue; _book.Free(i); }
    }

    public override void _Process(double delta)
    {
        _now += delta;
        // The engine frees a sound's old volumes two frames after a change, even if its audio thread is still reading them.
        // That needs frames shorter than a mix, as in fast-forward test runs, so there wait for the mix to finish.
        var clock = Time.GetTicksUsec();
        if (clock < _lastFrame + 4000) { AudioServer.Lock(); AudioServer.Unlock(); }
        _lastFrame = clock;
        foreach (var v in _voices)
            if (v.At <= _now) { v.At = double.MaxValue; v.Player.Play(); }
        for (int i = _later.Count - 1; i >= 0; i--)
        {
            if (_later[i].At > _now) continue;
            var play = _later[i].Play;
            _later.RemoveAt(i);
            play();
        }
    }
}
