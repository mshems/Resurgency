using System.Numerics;

namespace Resurgency.Sim;

/// <summary>What a bot may know about someone else: only what it could see or hear is used.</summary>
public readonly record struct Contact(int Id, Pose Pose, Vector3 Head, Vector3 Chest);

/// <summary>
/// Plays a soldier by producing the same input a person does. It sees through a view cone with a delay, hears shots,
/// aims with an error that settles, and walks on the map's grid. All of its limits come from a bot file.
/// </summary>
public sealed class Bot(BotStats stats, NavGrid nav, IWorld world, Random random, Smoke? smoke = null)
{
    public enum Doing { Guard, Fight, Hide, Search, Pin, Flank, Throw, Withdraw }

    const float Think = 0.1f;
    sealed class Memory { public float Noticed; public double SeenAt = -100; public Vector3 At, Going; public bool Visible; }

    readonly Dictionary<int, Memory> _known = [];
    List<Vector3> _path = [];
    Vector3 _asked;
    bool _landing;
    float? _over;
    double _roundUntil;               // until then, walk round walls: going over one did not work
    Vector3 _going, _lookAt, _stuckAt, _eye, _aimedAt;
    double _now, _nextThink, _nextLook, _nextWander, _nextPath, _stuckSince, _hideUntil, _searchUntil, _nextErrorAt, _burstAt, _strafeAt, _duckAt;
    float _yaw, _pitch, _onTarget, _strafe;
    Vector2 _error, _wantedError;
    int _target = -1, _burst;
    bool _crouch, _pinClear;
    Vector3 _pinAt;
    double _pinUntil, _flankUntil, _fleeUntil, _throwUntil;
    Vector3 _fleeFrom;
    bool _fled, _held;
    int _throw;
    Toss.Plan _plan;

    public Doing State { get; private set; }
    /// <summary>The place to hold, and how far it may wander from there.</summary>
    public Vector3 Post { get; set; }
    public float PostRadius { get; set; } = 6;
    public int Target => _target;
    /// <summary>On its way back to a new post: it keeps moving, and fires at whoever it sees without stopping.</summary>
    public bool Withdrawing { get; set; }
    /// <summary>Who it is looking at right now.</summary>
    public (int Id, Vector3 At)? Sees => _target >= 0 && _known.TryGetValue(_target, out var m) && m is { Visible: true, Noticed: >= 1 } ? (_target, m.At) : null;
    /// <summary>Has a recent idea of where this person is.</summary>
    public bool Knows(int id) => _known.TryGetValue(id, out var m) && _now - m.SeenAt < 6;
    public bool GoingAround => State == Doing.Flank;
    public bool CanTakeOrders => State is Doing.Guard or Doing.Search or Doing.Fight && _now > _fleeUntil && _now > _throwUntil && _now > _hideUntil && _now > _flankUntil && _now > _pinUntil;

    public bool CanThrow => _now > _fleeUntil && _now > _throwUntil && _now > _hideUntil && State is not (Doing.Hide or Doing.Flank);
    /// <summary>A frag grenade it could throw now, and where from.</summary>
    public (int Slot, GrenadeStats Stats, Vector3 Eye)? Frag { get; private set; }
    /// <summary>The same for smoke.</summary>
    public (int Slot, GrenadeStats Stats, Vector3 Eye)? Screen { get; private set; }
    /// <summary>Hurt and falling back, or safe behind something afterwards.</summary>
    public bool Hiding => State == Doing.Hide && _now > _fleeUntil;

    /// <summary>Throw a carried grenade like this. Only accurate from where the plan was made, so it stands still for it.</summary>
    public void Throw(int slot, Toss.Plan plan) => (_throw, _plan, _throwUntil, _held) = (slot, plan, _now + 3, false);

    /// <summary>A live grenade is close: get something solid in between, or at least run.</summary>
    public void Avoid(Vector3 grenade, float seconds)
    {
        if (_now < _fleeUntil && Vector3.Distance(grenade, _fleeFrom) < 3) return;
        (_fleeFrom, _fleeUntil, _fled, _throwUntil, _nextThink) = (grenade, _now + seconds, false, 0, _now);
    }

    /// <summary>A friend called out where someone is.</summary>
    public void Told(int who, Vector3 at) => Suspect(who, at);

    /// <summary>Keep firing at where someone was last seen, so that they stay down.</summary>
    public void Pin(int who, Vector3 at, float seconds)
    {
        Suspect(who, at);
        (_pinAt, _pinUntil) = (at, _now + seconds);
    }

    /// <summary>Go around by this way and look for them from the side.</summary>
    public void GoAround(int who, Vector3 at, List<Vector3> way)
    {
        Suspect(who, at);
        (_path, _going, _flankUntil, _pinUntil, State) = (way, way[^1], _now + 16, 0, Doing.Flank);
        (_stuckAt, _stuckSince) = (_eye, _now);
    }

    /// <summary>How shaken it is by near misses, 0 to 1. Past its limit it ducks behind something for a moment.</summary>
    public float Shaken
    {
        get => _shaken;
        set
        {
            _shaken = value;
            if (value >= stats.DuckWhenShaken && _now > _hideUntil + 4) _hideUntil = _now + 1.5 + random.NextSingle() * 1.5;
        }
    }
    float _shaken;

    public Vector2 View => new(_yaw, _pitch);

    public void Spawn(Vector3 at, float yaw, double now)
    {
        _known.Clear();
        _path.Clear();
        (_yaw, _pitch, _target, _burst, _onTarget, _crouch, State) = (yaw, 0, -1, 0, 0, false, Doing.Guard);
        (_going, _stuckAt, _stuckSince, _hideUntil, _searchUntil, _nextWander, _nextThink) = (at, at, now, 0, 0, 0, now + random.NextSingle() * Think);
        (_pinUntil, _flankUntil, _fleeUntil, _throwUntil, _shaken, Frag, Screen, Withdrawing) = (0, 0, 0, 0, 0, null, null, false);
        _lookAt = at + Movement.Forward(yaw) * 10;
        _now = now;
    }

    /// <summary>Recoil moves the view, as it does for a person.</summary>
    public void Kick(Vector2 kick) { _yaw += kick.X; _pitch = Math.Clamp(_pitch + kick.Y, -1.4f, 1.4f); }

    /// <summary>Tells it where the view really is, when something else applies recoil.</summary>
    public void Look(Vector2 view) => (_yaw, _pitch) = (view.X, view.Y);

    /// <summary>A shot was heard. Louder weapons carry further, and the bot only learns roughly where it came from.</summary>
    public void Hear(int who, Vector3 at, float loudness, Vector3 self)
    {
        var far = Vector3.Distance(at, self);
        if (far > stats.HearingM * loudness) return;
        Suspect(who, at + new Vector3(random.NextSingle() - 0.5f, 0, random.NextSingle() - 0.5f) * (far * 0.2f));
    }

    /// <summary>Being hit tells it where to look, and that standing there was a mistake.</summary>
    public void Hurt(int by, Vector3 from, float health)
    {
        Suspect(by, from);
        if (health < stats.CarefulBelowHealth && _now > _hideUntil + 4) _hideUntil = _now + 2.5 + random.NextSingle() * 2;
    }

    void Suspect(int who, Vector3 at)
    {
        var m = Know(who);
        if (m.Visible) return;
        (m.At, m.Going, m.SeenAt) = (at, default, _now);
        m.Noticed = MathF.Max(m.Noticed, 0.5f);
        if (_target < 0) _target = who;
    }

    public void Forget(int who) { _known.Remove(who); if (_target == who) _target = -1; }

    Memory Know(int id) => _known.TryGetValue(id, out var m) ? m : _known[id] = new();

    public Command Tick(in PlayerState p, in Arms arms, Kit kit, float health, IReadOnlyList<Contact> others, double now, float dt)
    {
        _now = now;
        var eye = _eye = Movement.Eye(p, kit.Movement, _yaw);
        // Someone who died or left since the last look is gone at once.
        if (_target >= 0 && !others.Any(o => o.Id == Target)) Forget(_target);
        (Frag, Screen) = (null, null);
        for (int i = kit.Grenades.Count; i > 0; i--)
        {
            if (!arms.Has(kit, i)) continue;
            var carried = (i, kit.Grenades[i - 1].Stats, eye);
            if (carried.Stats.Blast is not null) Frag = carried;
            else if (carried.Stats.Smoke is not null) Screen = carried;
        }
        if (now >= _nextThink)
        {
            _nextThink = now + Think;
            Look(eye, others);
            Choose(p, arms, kit, health, eye, others);
        }
        var c = new Command { Stance = _crouch ? Stance.Crouch : Stance.Stand };
        var gun = arms.InHand;
        var held = kit.Held(arms.Held);
        var seen = _target >= 0 && _known.TryGetValue(_target, out var m) ? m : null;
        bool visible = seen is { Visible: true, Noticed: >= 1 };

        Walk(ref c, p, kit.Movement, visible && now >= _fleeUntil, now);
        Face(ref c, p, kit, held, eye, seen, visible, others, now, dt);
        // Over the wall: facing it, upright, and nothing else on the way.
        if (_over is { } wall) (c.Yaw, c.Jump, c.Stance, c.Forward, c.Right) = (MathF.Abs(MathF.IEEERemainder(wall - _yaw, MathF.Tau)) < 0.5f ? _yaw : wall, true, Stance.Stand, 1, 0);

        bool blocked = (visible || State == Doing.Pin && _pinClear) && State != Doing.Throw && FriendInTheWay(ref c, p, eye);
        if (State != Doing.Throw) MakeRoom(ref c, p);

        if (State == Doing.Throw)
        {
            // Hold it ready until the view has settled on the throw, then let go.
            _held |= arms.Ready == _throw;
            bool lined = MathF.Abs(MathF.IEEERemainder(_plan.Yaw - _yaw, MathF.Tau)) < 0.03f && MathF.Abs(_plan.Pitch - _pitch) < 0.03f;
            if (_held && arms.Ready == 0) _throwUntil = 0;
            else if (_held && lined && p.Speed < 0.2f && arms.ReadyTime >= kit.Grenades[_throw - 1].Stats.ReadyTimeS) (c.Yaw, c.Pitch) = (_plan.Yaw, _plan.Pitch);
            else c.Grenade = _throw;
            c.Aim = _plan.Short;
            return c;
        }

        // Weapons: reload when it is quiet or empty; draw the sidearm if caught empty up close.
        if (seen is not null && visible && arms.Primary.Rounds == 0 && Vector3.Distance(eye, seen.At) < 14 && kit.Sidearm is not null && arms.Sidearm.Rounds > 0) c.Weapon = 2;
        else if (arms.Primary.Dry && kit.Sidearm is not null && !arms.Sidearm.Dry) c.Weapon = 2;
        else if (!visible && now - (seen?.SeenAt ?? -100) > 1.5) c.Weapon = 1;
        bool low = gun.Rounds < held.Weapon.MagazineRounds * 0.4f;
        if (gun.Rounds == 0 || (low && !visible && now - (seen?.SeenAt ?? -100) > 2)) c.Reload = true;
        if (blocked) _burst = 0;
        else if (visible) Shoot(ref c, gun, held, now);
        else if (State == Doing.Pin && _pinClear)
        {
            // Keep enough in the magazine to answer someone who does show up.
            c.Reload = gun.Rounds == 0;
            if (gun.Rounds > held.Weapon.MagazineRounds / 4 && (gun.Spare.Count > 1 || kit.Spares < 2)) Shoot(ref c, gun, held, now);
        }
        else _burst = 0;
        return c;
    }

    // ---- Noticing ----

    void Look(Vector3 eye, IReadOnlyList<Contact> others)
    {
        var ahead = Gun.Aim(_yaw, _pitch);
        var edge = MathF.Cos(stats.ViewDeg / 2 * MathF.PI / 180);
        foreach (var id in _known.Keys.ToList()) if (others.All(o => o.Id != id)) Forget(id);
        foreach (var other in others)
        {
            var way = other.Chest - eye;
            var far = way.Length();
            bool inView = far < stats.SightM && Vector3.Dot(way / MathF.Max(far, 0.01f), ahead) > edge;
            bool clear = inView && (Clear(eye, other.Chest) || Clear(eye, other.Head)) && !(smoke?.Hides(eye, other.Chest) ?? false);
            var m = Know(other.Id);
            m.Visible = clear;
            if (clear)
            {
                // Near and moving people are noticed soonest; someone far off, low and still takes several times longer.
                var obvious = Math.Clamp(1.6f - far / stats.SightM * 1.3f, 0.3f, 1.6f) * (other.Pose.Velocity.Length() > 2 ? 1.25f : 0.85f) * (other.Pose.Height < 1.3f ? 0.75f : 1);
                m.Noticed = MathF.Min(1, m.Noticed + Think / stats.ReactionS * obvious);
                (m.At, m.Going) = (other.Chest, other.Pose.Velocity);
                if (m.Noticed >= 1) m.SeenAt = _now;
            }
            else m.Noticed = MathF.Max(0, m.Noticed - Think / 6);
        }
    }

    bool Clear(Vector3 from, Vector3 to) => !world.Ray(from, to).Hit;

    // ---- Deciding ----

    void Choose(in PlayerState p, in Arms arms, Kit kit, float health, Vector3 eye, IReadOnlyList<Contact> others)
    {
        var before = _target;
        var from = eye;
        var best = _known.Where(k => k.Value.Noticed >= 1 && k.Value.Visible).OrderBy(k => Vector3.Distance(k.Value.At, from) - (k.Key == before ? 5 : 0)).FirstOrDefault();
        if (best.Value is not null) _target = best.Key;
        else if (_target >= 0 && _known.TryGetValue(_target, out var old) && _now - old.SeenAt > 12) _target = -1;
        if (_target != before) (_onTarget, _burst) = (0, 0);
        var seen = _target >= 0 ? _known.GetValueOrDefault(_target) : null;
        bool visible = seen is { Visible: true, Noticed: >= 1 };
        bool empty = arms.Primary.ReloadLeft > 0 || arms.Primary.Rounds == 0;

        if (_now < _fleeUntil)
        {
            if (!_fled) { _fled = true; TakeCover(p, _fleeFrom + new Vector3(0, 0.15f, 0), orRun: true); }
            (State, _crouch) = (Doing.Hide, Arrived(p));
            return;
        }
        if (_now < _throwUntil && arms.Has(kit, _throw))
        {
            (State, _crouch) = (Doing.Throw, false);
            _path.Clear();
            return;
        }
        if (Withdrawing)
        {
            if (Vector3.Distance(p.Position, Post) < PostRadius + 2) { Withdrawing = false; _path.Clear(); }
            else
            {
                if (State != Doing.Withdraw) _nextWander = 0;
                (State, _crouch, _flankUntil, _pinUntil, _hideUntil) = (Doing.Withdraw, false, 0, 0, 0);
                if ((Arrived(p) || Vector3.Distance(_going, Post) > PostRadius + 3) && _now > _nextWander) { _nextWander = _now + 1; Go(p, SpotNearPost(null)); }
                return;
            }
        }
        if (seen is not null && (_now < _hideUntil || (empty && visible && arms.Held == 0)))
        {
            if (State != Doing.Hide || Arrived(p)) { if (State != Doing.Hide) TakeCover(p, seen.At); }
            State = Doing.Hide;
            _crouch = Arrived(p) && !visible;
            return;
        }
        if (!visible && _now < _flankUntil)
        {
            (State, _crouch) = (Doing.Flank, false);
            if (!Arrived(p)) return;
            // In place: search from here rather than walking back at once.
            (_flankUntil, State, _searchUntil) = (0, Doing.Search, _now + 6);
            if (seen is not null) Go(p, seen.At);
            return;
        }
        if (!visible && _now < _pinUntil)
        {
            State = Doing.Pin;
            _path.Clear();
            _crouch = false;
            // Only when the shots would land near the place, not in the wall right in front.
            var hit = world.Ray(eye, _pinAt);
            _pinClear = !hit.Hit || Vector3.Distance(hit.Point, _pinAt) < 3;
            return;
        }
        if (visible)
        {
            (_flankUntil, _pinUntil) = (0, 0);
            if (State != Doing.Fight) { _path.Clear(); _strafeAt = 0; }
            State = Doing.Fight;
            var far = Vector3.Distance(eye, seen!.At);
            if (_now > _strafeAt)
            {
                // Far off it settles low and still; close up it keeps moving from side to side.
                _strafeAt = _now + 0.5 + random.NextSingle() * 0.9;
                _strafe = far < 22 && random.NextSingle() < 0.7f ? (random.Next(2) * 2 - 1) * (far < 10 ? 1 : 0.6f) : 0;
            }
            bool low = far > 15 && (_crouch || _now > _duckAt) && Clear(p.Position + new Vector3(0, kit.Movement.CrouchHeight - 0.12f, 0), seen.At);
            if (_now > _duckAt)
            {
                // Down on a knee or up, they stay that way for a few seconds.
                _duckAt = _now + 2.5 + random.NextSingle() * 3;
                _crouch = low && random.NextSingle() < 0.5f;
            }
            // Unless they cannot see over what is in front of them from down there.
            else if (_crouch && !low) (_crouch, _duckAt) = (false, _now + 2);
            return;
        }
        if (seen is not null)
        {
            var quiet = _now - seen.SeenAt;
            if (State is Doing.Fight or Doing.Guard or Doing.Hide or Doing.Pin or Doing.Flank or Doing.Throw or Doing.Withdraw)
            {
                // Lost sight: hold the angle for a moment, then maybe go and look.
                if (quiet < 1.6) { _path.Clear(); State = Doing.Fight; return; }
                bool near = Vector3.Distance(seen.At, Post) < PostRadius + 14;
                if (near && random.NextSingle() < stats.Bravery) { State = Doing.Search; _searchUntil = _now + 9; Go(p, seen.At); }
                else { State = Doing.Search; _searchUntil = _now + 5; Go(p, SpotNearPost(seen.At)); }
            }
            if (State == Doing.Search && _now < _searchUntil && !Arrived(p)) { _crouch = false; return; }
        }
        if (State != Doing.Guard) { State = Doing.Guard; _nextWander = 0; }

        // Guarding: stand somewhere useful near the post, and move now and then.
        if (_now > _nextWander || Vector3.Distance(_going, Post) > PostRadius + 3)
        {
            _nextWander = _now + 7 + random.NextSingle() * 9;
            Go(p, SpotNearPost(null));
        }
        _crouch = false;
    }

    /// <summary>A place around the post, beside cover, that can see something: the threat if there is one, otherwise far.</summary>
    Vector3 SpotNearPost(Vector3? threat)
    {
        var best = Post;
        var score = float.MinValue;
        foreach (var spot in nav.Around(Post, PostRadius, 10, random, besideCover: true))
        {
            var eye = spot + new Vector3(0, 1.6f, 0);
            float worth = random.NextSingle() * 0.4f;
            if (threat is { } t) worth += Clear(eye, t) ? 1 : 0;
            else
                for (int i = 0; i < 6; i++)
                {
                    var angle = i * MathF.Tau / 6;
                    var hit = world.Ray(eye, eye + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * 25);
                    worth += (hit.Hit ? Vector3.Distance(eye, hit.Point) : 25) / 150;
                }
            // Not where somebody already stands.
            foreach (var other in Near) if (Vector3.DistanceSquared(other, spot) < 4) { worth -= 1; break; }
            if (worth > score) (score, best) = (worth, spot);
        }
        return best;
    }

    /// <summary>The nearest spot the threat cannot see.</summary>
    void TakeCover(in PlayerState p, Vector3 threat, bool orRun = false)
    {
        foreach (var spot in nav.Around(p.Position, 11, 26, random, besideCover: true))
        {
            if (Vector3.Distance(spot, threat) < 5) continue;
            if (Clear(threat, spot + new Vector3(0, 1.0f, 0)) || Clear(threat, spot + new Vector3(0, 0.4f, 0))) continue;
            Go(p, spot);
            if (_path.Count > 0) return;
        }
        _path.Clear();
        _going = p.Position;
        if (!orRun) return;
        var here = p.Position;
        foreach (var spot in nav.Around(here, 12, 20, random, besideCover: false).OrderByDescending(s => Vector3.Distance(s, threat) - Vector3.Distance(s, here) * 0.3f))
        {
            Go(p, spot);
            if (_path.Count > 0) return;
        }
    }

    // ---- Moving ----

    /// <summary>Where everyone else alive is standing. People do not walk through each other, so neither do bots.</summary>
    public IReadOnlyList<Vector3> Near { get; set; } = [];
    /// <summary>Friends close by: where their feet are, and how tall they are right now.</summary>
    public IReadOnlyList<(Vector3 At, float Height)> Friends { get; set; } = [];
    bool _makesRoom;
    int _clears;
    float? _apart;

    /// <summary>Steps aside for whoever is too close, and goes round people who are in the way.</summary>
    void MakeRoom(ref Command c, in PlayerState p)
    {
        if (p.Vault > 0 || _over is not null || !p.Grounded) return;
        var here = p.Position;
        Vector3 forward = new(-MathF.Sin(c.Yaw), 0, -MathF.Cos(c.Yaw)), right = new(-forward.Z, 0, forward.X);
        var way = forward * c.Forward + right * c.Right;
        bool going = way.LengthSquared() > 0.01f;
        Vector3 aside = default;
        float nearest = float.MaxValue;
        foreach (var other in Near)
        {
            var off = (here - other) with { Y = 0 };
            float far = off.Length();
            if (far > 0.9f || MathF.Abs(here.Y - other.Y) > 1.5f) continue;
            nearest = MathF.Min(nearest, far);
            // On the very same spot, each goes a way of their own.
            if (far < 0.02f) _apart ??= random.NextSingle() * MathF.Tau;
            off = far >= 0.02f ? off / far : new(MathF.Cos(_apart!.Value), 0, MathF.Sin(_apart.Value));
            aside += off * (1 - far / 0.9f) * 1.6f;
            // Someone dead ahead is passed on the right.
            if (going && Vector3.Dot(way, off) < 0) aside += new Vector3(-way.Z, 0, way.X) * 0.7f * (1 - far / 0.9f);
            // Somebody is already standing where this one was going: near them will do.
            if (_path.Count == 1 && Flat(_path[0] - other) < 0.7f && Flat(_path[0] - here) < 1.3f) _path.Clear();
        }
        // Standing still, people only move off when somebody is really on top of them, and then properly.
        _makesRoom = nearest < (_makesRoom ? 0.8f : 0.55f);
        if (nearest > 0.9f || !going && !_makesRoom) return;
        if (!going && aside.LengthSquared() > 1e-4f) aside = Vector3.Normalize(aside) * 0.5f;
        // Not off a ledge.
        if (aside.LengthSquared() > 1e-4f && !world.Ray(here + Vector3.Normalize(aside) * 0.5f + new Vector3(0, 0.5f, 0), here + Vector3.Normalize(aside) * 0.5f - new Vector3(0, 0.6f, 0)).Hit) return;
        way += aside;
        if (way.Length() is > 1 and var much) way /= much;
        (c.Forward, c.Right) = (Vector3.Dot(way, forward), Vector3.Dot(way, right));
        if (c.Forward < 0.7f) c.Sprint = false;
    }

    /// <summary>Whether a friend stands between the gun and what it points at. Whoever is stuck behind one holds fire and steps out to the side; over somebody who is down low, they shoot.</summary>
    bool FriendInTheWay(ref Command c, in PlayerState p, Vector3 eye)
    {
        var line = _aimedAt - eye;
        float far = Flat(line);
        if (far < 0.5f) return false;
        Vector3 ahead = new Vector3(line.X, 0, line.Z) / far, right = new(-ahead.Z, 0, ahead.X);
        int side = 0;
        float nearest = MathF.Min(9, far - 0.5f);
        foreach (var (at, height) in Friends)
        {
            var off = at - eye;
            float along = Vector3.Dot(off, ahead), aside = Vector3.Dot(off, right), passes = eye.Y + line.Y * along / far - at.Y;
            // Once stepping out, a little further than just past them.
            if (along < 0.2f || along > nearest || MathF.Abs(aside) > (_clears != 0 ? 0.55f : 0.4f) || passes < 0 || passes > height + 0.1f) continue;
            (nearest, side) = (along, aside > 0 ? -1 : 1);
        }
        if (side == 0) { _clears = 0; return false; }
        if (_clears == 0) _clears = side;
        if (!p.Grounded || p.Vault > 0 || _over is not null || _path.Count > 0) return true;
        var here = p.Position;
        bool Free(int way)
        {
            Vector3 there = here + right * (way * 0.7f), knee = new(0, 0.5f, 0);
            return !world.Ray(here + knee, there + knee).Hit && world.Ray(there + knee, there - new Vector3(0, 0.6f, 0)).Hit;
        }
        if (!Free(_clears)) { if (!Free(-_clears)) return true; _clears = -_clears; }
        var way = right * (_clears * 0.7f);
        (c.Forward, c.Right) = (Vector3.Dot(way, new(-MathF.Sin(c.Yaw), 0, -MathF.Cos(c.Yaw))), Vector3.Dot(way, new(MathF.Cos(c.Yaw), 0, -MathF.Sin(c.Yaw))));
        return true;
    }

    void Go(in PlayerState p, Vector3 to)
    {
        _path = nav.Path(p.Position, to, over: _now >= _roundUntil) ?? [];
        _going = _path.Count > 0 ? _path[^1] : p.Position;
        (_stuckAt, _stuckSince) = (p.Position, _now);
    }

    bool Arrived(in PlayerState p) => _path.Count == 0;

    void Walk(ref Command c, in PlayerState p, MovementStats m, bool visible, double now)
    {
        _over = null;
        if (State is Doing.Pin or Doing.Throw) return;
        // Nobody sidesteps on a knee: down there, they hold still and shoot.
        if (State == Doing.Fight) { c.Right = _crouch ? 0 : _strafe; return; }
        while (_path.Count > 0 && Flat(_path[0] - p.Position) < (_path.Count > 1 ? 0.45f : 0.3f)) _path.RemoveAt(0);
        if (_path.Count == 0) return;
        // Not getting anywhere: plan again from here.
        if (Vector3.Distance(p.Position, _stuckAt) > 0.5f) (_stuckAt, _stuckSince) = (p.Position, now);
        else if (now - _stuckSince > 1.2 && now > _nextPath) { if (_landing) _roundUntil = now + 20; _nextPath = now + 1; Go(p, now - _stuckSince > 4 ? Post : _going); if (_path.Count == 0) return; }

        var way = _path[0] - p.Position;
        var heading = MathF.Atan2(-way.X, -way.Z);
        var turn = MathF.IEEERemainder(heading - _yaw, MathF.Tau);
        (c.Forward, c.Right) = (MathF.Cos(turn), -MathF.Sin(turn));
        // The way goes over a low wall: stand up to it, and go over once it is within reach.
        if (_path[0] != _asked) (_asked, _landing) = (_path[0], nav.Landing(_path[0]));
        if (_landing && p.Grounded && Flat(way) < 2.5f)
        {
            c.Stance = Stance.Stand;
            if (Movement.VaultFrom(p.Position, heading, m, world, out var down, out _) && Flat(down - _path[0]) < 0.9f) _over = heading;
        }
        var left = Flat(way) + (_path.Count > 1 ? 5 : 0);
        c.Sprint = !visible && MathF.Abs(turn) < 0.5f && left > 4 && (State is Doing.Hide or Doing.Flank or Doing.Withdraw || Vector3.Distance(p.Position, Post) > PostRadius + 6) && p.Stamina > 0.3f;
    }

    static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    // ---- Aiming ----

    void Face(ref Command c, in PlayerState p, Kit kit, Kit held, Vector3 eye, Memory? seen, bool visible, IReadOnlyList<Contact> others, double now, float dt)
    {
        Vector3 at;
        if (visible)
        {
            var target = others.First(o => o.Id == _target);
            // Prefer the chest; take the head when that is all that shows.
            at = Clear(eye, target.Chest) ? target.Chest : target.Head;
            var flight = Vector3.Distance(eye, at) / held.MuzzleSpeed;
            at += target.Pose.Velocity * flight + new Vector3(0, 4.9f * flight * flight, 0);
            _onTarget += dt;
        }
        else
        {
            _onTarget = MathF.Max(0, _onTarget - dt * 0.7f);
            if (State == Doing.Pin) at = _pinAt;
            else if (State == Doing.Withdraw && _path.Count > 0) at = Ahead(p, eye);
            else if (State == Doing.Flank && _path.Count > 0 && NavGrid.Length(p.Position, _path) > 5) at = Ahead(p, eye);
            else if (seen is not null && now - seen.SeenAt < 6) at = seen.At;
            else if (_path.Count > 0) at = _landing && Flat(_path[0] - p.Position) < 2.5f ? _path[0] + new Vector3(0, kit.Movement.StandHeight - 0.2f, 0) : Ahead(p, eye);
            else
            {
                if (now > _nextLook) { _nextLook = now + 1.5 + random.NextSingle() * 2.5; _lookAt = Scan(eye); }
                at = _lookAt;
            }
        }
        if (State == Doing.Throw) at = eye + Gun.Aim(_plan.Yaw, _plan.Pitch) * 20;
        // The error drifts between random points, starts large on a new target and settles with time.
        if (now > _nextErrorAt)
        {
            _nextErrorAt = now + 0.25 + random.NextSingle() * 0.25;
            var angle = random.NextSingle() * MathF.Tau;
            _wantedError = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * MathF.Sqrt(random.NextSingle());
        }
        _error = Vector2.Lerp(_error, _wantedError, 1 - MathF.Exp(-dt * 7));
        var size = stats.AimErrorDeg * MathF.PI / 180 * (1 + (stats.FirstShotError - 1) * MathF.Exp(-_onTarget / stats.SettleS)) * (p.Speed > 1 ? 1.4f : 1) * (1 + stats.ShakenError * _shaken) * (State == Doing.Throw ? 0 : 1);
        var way = at - eye;
        var (yaw, pitch) = (MathF.Atan2(-way.X, -way.Z) + _error.X * size, MathF.Atan2(way.Y, Flat(way)) + _error.Y * size);

        // Turn quickly at first and ease in, no faster than a wrist can.
        var most = stats.TurnDegS * MathF.PI / 180 * dt;
        var share = 1 - MathF.Exp(-dt * 12);
        _yaw += Math.Clamp(MathF.IEEERemainder(yaw - _yaw, MathF.Tau) * share, -most, most);
        _pitch += Math.Clamp((pitch - _pitch) * share, -most, most);
        _yaw = MathF.IEEERemainder(_yaw, MathF.Tau);
        (c.Yaw, c.Pitch) = (_yaw, _pitch);
        c.Aim = (visible && Vector3.Distance(eye, at) > 5) || State == Doing.Pin || (State == Doing.Fight && seen is not null);
        _aimedAt = at;
    }

    Vector3 Ahead(in PlayerState p, Vector3 eye)
    {
        var next = _path[Math.Min(_path.Count - 1, Flat(_path[0] - p.Position) < 2 ? 1 : 0)];
        return next with { Y = next.Y + (eye.Y - p.Position.Y) };
    }

    /// <summary>Somewhere worth watching: a random direction, but rarely a nearby wall.</summary>
    Vector3 Scan(Vector3 eye)
    {
        var best = _lookAt;
        float most = 0;
        for (int i = 0; i < 5; i++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            var way = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
            var hit = world.Ray(eye, eye + way * 40);
            var far = hit.Hit ? Vector3.Distance(eye, hit.Point) : 40;
            if (far > most) (most, best) = (far, eye + way * far);
        }
        return best;
    }

    void Shoot(ref Command c, in GunState gun, Kit held, double now)
    {
        if (now < _burstAt) return;
        var off = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(-(_aimedAt.X - _eye.X), -(_aimedAt.Z - _eye.Z)) - _yaw, MathF.Tau));
        var far = Vector3.Distance(_aimedAt, _eye);
        // Pull the trigger once roughly lined up, as a person would, not only when it is perfect.
        if (off > MathF.Max(0.035f, 0.5f / MathF.Max(far, 1)) || (far > 9 && gun.Aim < 0.9f)) return;
        if (!held.Weapon.Automatic && gun.TriggerHeld) return;
        c.Fire = true;
        if (gun.Shots != _lastShots) { _lastShots = gun.Shots; _burst++; }
        var length = held.Weapon.Automatic ? stats.BurstRounds * (held.Weapon.MagazineRounds >= 60 ? 2 : 1) * (far < 10 ? 2.5f : far > 35 ? 0.6f : 1) : 1;
        if (_burst < length) return;
        c.Fire = false;
        _burst = 0;
        _burstAt = now + stats.BurstPauseS * (0.6 + random.NextSingle() * 0.8) * (held.Weapon.Automatic ? 1 : 0.5);
    }

    int _lastShots;
}
