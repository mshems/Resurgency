using System.Numerics;

namespace Resurgency.Sim;

/// <summary>Which recorded movements a body follows at one moment. It travels with the pose, so every screen and every round sees the same legs.</summary>
public struct Steps
{
    /// <summary>Up to three moments, each laid over the one before by its share: a new one fades in over what was there. 0 is none.</summary>
    public float First, Second, Third;
    public float SecondShare, ThirdShare;
    /// <summary>Where the hips face, from where the body looks.</summary>
    public float Yaw;
    /// <summary>How far each foot is moved from where the recording has it, in the world, to stay where it was put down.</summary>
    public Vector3 Right, Left;
    /// <summary>How far each foot is turned from how the recording has it: one on the ground does not swivel with the hips.</summary>
    public float RightTurn, LeftTurn;
    /// <summary>How far the body leans into gathering speed, braking and turning: east and south, in radians.</summary>
    public Vector2 Push;
    /// <summary>How far the legs are behind the body's speed, east and south. The game's people stop and turn back within a few frames, and a stride that changed as fast would throw the feet about.</summary>
    public Vector2 Late;

    /// <summary>1 to 0 while the right hand leaves the weapon it hung up to throw, for somebody who wants the other one straight after.</summary>
    public float Thrown;
    /// <summary>How far a body still hangs over after a throw.</summary>
    public float Bowed;
    /// <summary>The same while throwing: up again as the weapon comes back, and not before it.</summary>
    public static float Bow(in Pose p) => 1 - Smooth(Math.Clamp((p.Throw * 2 - 1.5f) / 0.5f, 0, 1)) * (0.2f + 0.8f * (1 - p.Away));

    /// <summary>How far the body has sunk onto its knees to take a landing, in metres.</summary>
    public float Sunk;

    public readonly bool Any => First > 0;

    public readonly Stand Stand
    {
        get
        {
            var stand = Moves.At(First);
            if (Second > 0) stand = Stand.Mix(stand, Moves.At(Second), Smooth(SecondShare));
            if (Third > 0) stand = Stand.Mix(stand, Moves.At(Third), Smooth(ThirdShare));
            return stand;
        }
    }

    /// <summary>The body in the middle of steady steps, for people nobody walks: the recorded moment nearest to going like this at this point of a stride.</summary>
    public static Steps Steady(in Pose p)
    {
        var walker = new Walker();
        var pose = p;
        return walker.Steady(ref pose);
    }

    /// <summary>How much of what shows is a jump.</summary>
    public readonly float Leaping
    {
        get
        {
            float share = First > 0 && Moves.IsJump((int)First) ? 1 : 0;
            if (Second > 0) share = float.Lerp(share, Moves.IsJump((int)Second) ? 1 : 0, Smooth(SecondShare));
            if (Third > 0) share = float.Lerp(share, Moves.IsJump((int)Third) ? 1 : 0, Smooth(ThirdShare));
            return share;
        }
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>How much faster than recorded steps are taken. People who go faster mostly take longer steps, and only a little quicker ones: hurrying a slow recording along turns it into a shuffle.
    /// Walking sideways or back is the exception: nobody strides where they are not looking, so those steps are short and quick.</summary>
    /// <param name="ahead">1 going forward, 0 sideways, -1 backward.</param>
    public static float Quicker(float speed, float recorded, float ahead) =>
        recorded < 0.2f ? 1.1f : Math.Clamp(1.07f * MathF.Pow(speed / recorded, 0.2f) * (1 + 0.24f * Smooth(Math.Clamp(1 - ahead, 0, 1)) * (1 - Smooth(Math.Clamp((speed - 2.2f) / 0.9f, 0, 1)))), 0.9f, 1.5f);

    /// <summary>Whether a foot came down since the walk cycle stood at <paramref name="before"/>, as seen from outside.</summary>
    public static bool Landed(float before, in Pose now)
    {
        // About a quarter of a cycle after it passes under the body. Later going forward, where the heel reaches out, and earlier going back.
        var going = now.Velocity with { Y = 0 };
        // Ahead of the hips, that is: someone hurrying sideways has turned them that way and runs.
        float lands = MathF.PI * (0.5f + 0.15f * Movement.Ahead(going, now.Yaw + now.Steps.Yaw) * MathF.Min(1, going.Length() / 4));
        // The cycle starts over at a full turn, which is no step of its own.
        float from = before - lands, by = MathF.IEEERemainder(now.Stride - before, MathF.Tau);
        return by > 0 && MathF.Floor(from / MathF.PI) != MathF.Floor((from + by) / MathF.PI);
    }

    public static Steps Lerp(in Pose a, in Pose b, float t)
    {
        Steps from = a.Steps, to = b.Steps;
        if (!from.Any || !to.Any) return t < 0.5f ? from : to;
        var mixed = to with { Bowed = float.Lerp(from.Bowed, to.Bowed, t), Right = Vector3.Lerp(from.Right, to.Right, t), Left = Vector3.Lerp(from.Left, to.Left, t), Push = Vector2.Lerp(from.Push, to.Push, t), Late = Vector2.Lerp(from.Late, to.Late, t), RightTurn = float.Lerp(from.RightTurn, to.RightTurn, t), LeftTurn = float.Lerp(from.LeftTurn, to.LeftTurn, t), Thrown = float.Lerp(from.Thrown, to.Thrown, t), Sunk = float.Lerp(from.Sunk, to.Sunk, t) };
        // Yaw is told from the view, which turns too.
        mixed.Yaw = from.Yaw + MathF.IEEERemainder(to.Yaw - from.Yaw, MathF.Tau) * t;
        // The same moment is a little earlier, and one that was not there before is only starting.
        // Moments only ever move down a place as the one under them fades out: what is third now was third, and never first, even if it is the same stride come round again.
        (float Frame, float Share) Was(float frame, int place)
        {
            ReadOnlySpan<(float, float)> were = [(from.Third, from.ThirdShare), (from.Second, from.SecondShare), (from.First, 1)];
            foreach (var (f, share) in were[..(4 - place)])
                if (f > 0 && Moves.Between(f, frame) is >= -0.01f and < 8) return (f, share);
            return (0, 0);
        }
        float Between(float frame, int place) => Was(frame, place).Frame is > 0 and var was ? Moves.On(was, Moves.Between(was, frame)!.Value * t) : frame;
        mixed.First = Between(to.First, 1);
        if (to.Second > 0) (mixed.Second, mixed.SecondShare) = (Between(to.Second, 2), float.Lerp(Was(to.Second, 2).Share, to.SecondShare, t));
        if (to.Third > 0) (mixed.Third, mixed.ThirdShare) = (Between(to.Third, 3), float.Lerp(Was(to.Third, 3).Share, to.ThirdShare, t));
        return mixed;
    }
}

/// <summary>
/// Moves one person's legs. A few times a second it looks for the recorded moment that best carries on from how they stand
/// and leads where they want to go, and fades over to it; feet on the ground stay where they were put.
/// Whoever moves the person keeps one of these and puts what it says in the pose.
/// </summary>
public sealed class Walker
{
    const float Fade = 0.26f, Look = 0.1f;
    /// <summary>How quickly legs take up a new speed, a second.</summary>
    const float Catch = 10;
    /// <summary>Standing, the hips let the chest turn this far before the feet follow.</summary>
    const float Twist = 0.85f;
    /// <summary>To the left it is less, since the hips already stand turned the other way.</summary>
    const float TwistLeft = 0.55f;
    /// <summary>A rifle is held with the right foot back.</summary>
    const float Bladed = -0.7f;

    /// <summary>The height where standing becomes crouching.</summary>
    static float Between(MovementStats m) => (m.StandHeight + m.CrouchHeight) / 2;

    struct Foot
    {
        public Vector3 Put, Off;
        public bool Held;
        public float Faces, Turn;     // where the hips faced when it was put down, and how far it is turned from them now
        public float Aims;            // where the hips will face when it comes down, in a step
        public float Step;            // 1 to 0 while it is set right with the body standing still
        public float Loose;           // seconds since it was let go
    }

    Steps _steps;
    Foot _right, _left;
    float _falling, _sinking;
    float _hips, _cycle, _look, _quiet, _spin, _stuck, _air, _fade = Fade, _tuckRight, _tuckLeft, _flown;
    Moves.Take? _jump;
    bool _moves, _turning, _started, _low, _sinks, _rises;
    float _tall;                      // how tall the body was a moment ago
    float _rest;                      // how far the hips still have to go in a turn on the spot
    int _lead;                        // which foot goes first in one
    Vector3 _was, _went, _pace, _meant;
    float _stood = 9;                 // how long since they last went anywhere
    bool _sets;                       // off, and has not taken a step yet
    float _first;                     // how long the first step still has
    Vector2 _push;

    /// <param name="wanted">The velocity asked for, which the body is on its way to.</param>
    public void Step(ref Pose p, Vector3 wanted, MovementStats m, float dt)
    {
        var going = p.Velocity with { Y = 0 };
        float speed = going.Length();
        if (!_started || Vector3.DistanceSquared(p.Position, _was) > 4)
        {
            (_steps, _right, _left, _started) = (new() { First = (p.Height < Between(m) ? Moves.Kneel : Moves.Ready).From + 0.001f }, default, default, true);
            (_hips, _cycle, _look, _spin, _turning, _air, _jump, _tuckRight, _tuckLeft) = (p.Yaw + Bladed, p.Stride, 0, 0, false, 0, null, 0, 0);
            (_went, _pace, _push, _tall, _low) = (going, going, default, p.Height, p.Height < Between(m));
        }
        _was = p.Position;
        if (dt <= 0) { Write(ref p); return; }
        Lean(going, p.Grounded, dt);
        _pace = going + (_pace - going) * MathF.Exp(-Catch * dt);
        _steps.Late = new(_pace.X - going.X, _pace.Z - going.Z);
        Soak(p, going, dt);
        // Somebody who wants something else in the middle of it still takes this long. A throw that was called off leaves nothing.
        _steps.Bowed = p.Throw > 0.5f ? Steps.Bow(p) : MathF.Max(0, _steps.Bowed - dt / 0.6f);
        _steps.Thrown = p.Throw > 0 ? p.Sidearm ? 0 : Math.Clamp((p.Away - 0.45f) * 2, 0, 1) : MathF.Max(0, _steps.Thrown - dt / 0.2f);

        // Walking into a wall gets nobody anywhere, and looks like it.
        _stuck = speed < wanted.Length() * 0.3f ? _stuck + dt : 0;
        if (_stuck > 0.2f) wanted = going;
        bool moving = speed > 0.35f || wanted.LengthSquared() > 0.1f;
        _rises = p.Height > _tall + 0.001f;
        _sinks = p.Height < _tall - 0.001f && p.Height < m.StandHeight - 0.02f;
        _tall = p.Height;
        TurnHips(p, going, wanted, moving, dt);
        Play(speed, Movement.Ahead(going, p.Yaw), p.Grounded ? 0 : _air, dt);
        Fly(p, m, going, dt);
        _look -= dt;
        bool free = _steps.Second <= 0 || _steps.SecondShare >= 1 || _steps.Third <= 0;
        // On the way down from standing still the legs go low from the start: standing ones would bend their knees wide and only then gather them in.
        bool low = p.Height < Between(m) || _sinks && speed < 1;
        if (low != _low) (_low, _look) = (low, 0);
        // Nobody waits to set off.
        if (moving && !_moves) (_look, _sets) = (0, true);
        if (!moving) _sets = false;
        // The first step is seen through, unless they think better of it: another recording half way has the other foot in the air, and the step would hang between the two.
        if (_first > 0 && ((_first -= dt) <= 0 || Vector3.DistanceSquared(wanted, _meant) > 1)) (_first, _look) = (0, 0);
        _moves = moving;
        _stood = moving ? 0 : _stood + dt;
        if (_look <= 0 && free && _jump is null) { _look = Look; Choose(going, wanted, moving, low, p.Grounded && p.Vault <= 0 && wanted.LengthSquared() > 0.1f); }

        float bent = Math.Clamp((m.StandHeight - p.Height) / (m.StandHeight - m.CrouchHeight), 0, 1);
        if (p.Grounded) _cycle += Movement.StrideRate(speed, Movement.Ahead(going, p.Yaw)) * dt;
        if (speed > 0.4f && p.Height > m.CrouchHeight - 0.05f)
        {
            float top = _steps.Third > 0 ? _steps.Third : _steps.Second > 0 ? _steps.Second : _steps.First;
            if (!Moves.IsJump((int)top)) _cycle += MathF.IEEERemainder(Moves.At(top).Phase * MathF.Tau - _cycle, MathF.Tau) * (1 - MathF.Exp(-14 * dt));
        }
        _cycle -= MathF.Floor(_cycle / MathF.Tau) * MathF.Tau;

        Write(ref p);
        _quiet = moving || _turning || bent is > 0.02f and < 0.98f ? 0 : _quiet + dt;
        Plant(ref _right, p, m, 1, speed, _left, dt);
        Plant(ref _left, p, m, -1, speed, _right, dt);
        p.Steps = Now;
    }

    /// <summary>What the pose was last given.</summary>
    public Steps Now => _steps with { Right = _right.Off with { Y = _right.Off.Y + _tuckRight }, Left = _left.Off with { Y = _left.Off.Y + _tuckLeft }, RightTurn = _right.Turn, LeftTurn = _left.Turn };

    internal Steps Steady(ref Pose p)
    {
        var going = p.Velocity with { Y = 0 };
        bool moving = going.Length() > 0.35f;
        _hips = p.Yaw + (moving ? Toward(p, going) : Bladed);
        var (s, c) = MathF.SinCos(_hips);
        var way = new Vector2(going.X * c - going.Z * s, -going.X * s - going.Z * c);
        _steps.First = Moves.Steady(way / 1.2f, p.Stride / MathF.Tau, p.Height < 1.45f) + 0.001f;
        _steps.Yaw = MathF.IEEERemainder(_hips - p.Yaw, MathF.Tau);
        return _steps;
    }

    /// <summary>Coming down, the body goes on for a moment after the feet have stopped, as far as the speed it came down with takes it. Running on, much of that goes into the next step.</summary>
    void Soak(in Pose p, Vector3 going, float dt)
    {
        if (p.Vault > 0) _falling = 0;
        else if (!p.Grounded) _falling = MathF.Max(_falling, -p.Velocity.Y);
        else if (_falling > 0)
        {
            if (_falling > 1.5f) _sinking += 1.5f * MathF.Min(_falling, 5) * (1 - 0.5f * MathF.Min(1, going.Length() / 4));
            _falling = 0;
        }
        const float Stiff = 9.5f;
        _sinking -= (Stiff * Stiff * _steps.Sunk + 2 * Stiff * _sinking) * dt;
        _steps.Sunk = MathF.Max(0, _steps.Sunk + _sinking * dt);
    }

    /// <summary>A body leans the way its speed changes: forward to get going, back to stop, into a turn.</summary>
    void Lean(Vector3 going, bool grounded, float dt)
    {
        var gain = grounded ? (going - _went) / dt : default;
        _went = going;
        // The game's people stop and start harder than anyone could; they lean as far as someone would who meant it.
        const float most = 0.17f, each = 0.02f;
        var lean = new Vector2(gain.X, gain.Z) * each;
        if (lean.Length() is > 0.001f and var much) lean *= most * MathF.Tanh(much / most) / much;
        // Thrown into it at once, and a while getting back out of it: a body that has stopped is still settling when its feet are.
        _push += (lean - _push) * (1 - MathF.Exp(-dt / (lean.LengthSquared() < _push.LengthSquared() ? 0.3f : 0.11f)));
    }

    void Write(ref Pose p)
    {
        _steps.Push = _push;
        _steps.Yaw = MathF.IEEERemainder(_hips - p.Yaw, MathF.Tau);
        p.Steps = Now;
        p.Stride = _cycle;
    }

    /// <summary>Hips face the way the body goes, as far as looking elsewhere allows, or stay with the feet when standing.</summary>
    void TurnHips(in Pose p, Vector3 going, Vector3 wanted, bool moving, float dt)
    {
        float aim = p.Yaw, off = MathF.IEEERemainder(aim + Bladed - _hips, MathF.Tau), target;
        if (moving)
        {
            _turning = false;
            // Nobody goes over a wall sideways on.
            target = p.Vault > 0 ? aim : aim + Toward(p, wanted.LengthSquared() > 0.1f ? wanted : going);
        }
        else
        {
            if ((off is > TwistLeft or < -Twist || _rises && MathF.Abs(off) > 0.2f) && !_turning) (_turning, _lead) = (true, off > 0 ? 1 : -1);
            if (MathF.Abs(off) < 0.06f) _turning = false;
            target = _turning ? aim + Bladed : _hips;
        }
        // A spring without swing: quick when moving, at the pace of a few steps when turning on the spot.
        // Dropping onto a knee or getting up off it in the middle of a turn, they come round with that.
        float k = moving ? 11 : _sinks ? 16 : _rises ? 22 : 5.5f, x = MathF.IEEERemainder(_hips - target, MathF.Tau), decay = MathF.Exp(-k * dt), j = _spin + k * x;
        _hips = target + (x + j * dt) * decay;
        _spin = (_spin - j * k * dt) * decay;
        // Nobody's back twists further than this.
        float most = 1.35f, twist = MathF.IEEERemainder(_hips - aim, MathF.Tau);
        if (MathF.Abs(twist) > most) _hips = aim + MathF.Sign(twist) * most;
        _rest = _turning ? MathF.IEEERemainder(target - _hips, MathF.Tau) : 0;
    }

    // How far the hips of somebody with a rifle up are turned from where they look, in degrees to the left, for each of eight ways to go: ahead, then round by the left.
    // As recorded: tools/make_moves.py prints them.
    // Except bent low to the left and back left, recorded at -75 and -55: a chest that stays on its aim cannot follow hips that far round, and the knees would point away from where they go.
    static readonly float[]
        Walking = [-40, 6, -52, -57, -38, 5, -52, -42], Running = [-37, 11, -59, -55, -25, 21, -67, -45],
        Sprinting = [-1, 28, -59, -55, -25, 21, -67, -35], Crouching = [-27, 2, -42, -45, -29, 3, -74, -41];
    int _eighth;

    /// <summary>Where the hips face from the aim to go this way.</summary>
    float Toward(in Pose p, Vector3 way)
    {
        float speed = way.Length(), eighths = MathF.IEEERemainder(MathF.Atan2(-way.X, -way.Z) - p.Yaw, MathF.Tau) / (MathF.PI / 4);
        // The one they are in already holds on a little past its edge.
        if (MathF.Abs(MathF.IEEERemainder(eighths - _eighth, 8)) > 0.62f) _eighth = ((int)MathF.Round(eighths) + 8) % 8;
        float run = Math.Clamp((speed - 2.3f) / 0.8f, 0, 1), sprint = Math.Clamp((speed - 4.8f) / 0.7f, 0, 1);
        float turned = p.Height < 1.45f ? Crouching[_eighth] : float.Lerp(float.Lerp(Walking[_eighth], Running[_eighth], run), Sprinting[_eighth], sprint);
        // In between two of them, the whole body turns by the difference.
        return turned * MathF.PI / 180 + MathF.IEEERemainder(eighths - _eighth, 8) * MathF.PI / 4;
    }

    /// <summary>Time passes in every recording that still shows.</summary>
    /// <param name="ahead">1 going forward, 0 sideways, -1 backward.</param>
    /// <param name="air">How long there has been no ground under the feet.</param>
    void Play(float speed, float ahead, float air, float dt)
    {
        float On(float frame)
        {
            if (frame <= 0) return 0;
            var by = dt * Steps.Quicker(speed, Moves.Frames[(int)frame].Going.Length(), ahead);
            if (air > 0.05f && !Moves.IsJump((int)frame))
            {
                // Over a gap at a run, the stride stretches out and waits for the ground with one leg ahead.
                static bool Down(float at) { ref var f = ref Moves.Frames[(int)at]; return f.RightDown > 0.5f || f.LeftDown > 0.5f; }
                if (!Down(frame)) { if (Moves.After(frame, dt * 1.6f) is not { } later || Down(later)) return frame; by *= 0.55f; }
            }
            if (Moves.After(frame, by) is { } next) return next;
            _look = 0;
            return frame;
        }
        (_steps.First, _steps.Second, _steps.Third) = (On(_steps.First), On(_steps.Second), On(_steps.Third));
        if (_steps.Second > 0) _steps.SecondShare = MathF.Min(1, _steps.SecondShare + dt / _fade);
        if (_steps.Third > 0) _steps.ThirdShare = MathF.Min(1, _steps.ThirdShare + dt / _fade);
        if (_steps.Second > 0 && _steps.SecondShare >= 1)
            (_steps.First, _steps.Second, _steps.SecondShare, _steps.Third, _steps.ThirdShare) = (_steps.Second, _steps.Third, _steps.ThirdShare, 0, 0);
    }

    /// <summary>Jumping and dropping from things: a recorded jump, as far along as the body is through its flight, and then its landing.</summary>
    void Fly(in Pose p, MovementStats m, Vector3 going, float dt)
    {
        // Over a wall the legs are told where to go; it is no jump, and ends in a step, not a landing.
        if (p.Vault > 0) { (_air, _tuckRight, _tuckLeft) = (0, 0, 0); return; }
        _air = p.Grounded ? 0 : _air + dt;
        // Running, people draw their legs up over the gap and put them down again in time.
        float leave = MathF.Max(2, MathF.Sqrt(2 * m.Gravity * m.JumpHeight));
        // It never goes back: touching down, the speed is gone a moment before the ground is there.
        _flown = p.Grounded ? 0 : MathF.Max(_flown, Math.Clamp((leave - p.Velocity.Y) / (2 * leave), 0, 1));
        float drawn = p.Grounded || _jump is not null || going.Length() <= 2.5f || _air < 0.05f ? 0 : MathF.Sin(MathF.PI * MathF.Min(1, _flown / 0.85f));
        if (drawn > 0 || _tuckRight > 0)
        {
            // The leading knee comes up high, and the other leg trails.
            var stand = Moves.At(Top);
            float lead = Math.Clamp(Vector2.Dot(new(stand.Right.Ankle.X - stand.Left.Ankle.X, stand.Left.Ankle.Z - stand.Right.Ankle.Z), Vector2.Normalize(stand.Going + new Vector2(0, 1e-4f))) * 3, -1, 1), close = 1 - MathF.Exp(-26 * dt);
            _tuckRight += (drawn * (0.21f + 0.09f * lead) - _tuckRight) * close;
            _tuckLeft += (drawn * (0.21f - 0.09f * lead) - _tuckLeft) * close;
            if (drawn <= 0 && _tuckRight + _tuckLeft < 0.002f) (_tuckRight, _tuckLeft) = (0, 0);
        }
        if (p.Grounded) { if (_jump is not null) (_jump, _look) = (null, 0); return; }
        float share = _flown;
        // The recorded people land to stop, with feet thrown ahead. Someone running on keeps them under the body.
        share = MathF.Min(share, float.Lerp(1, 0.55f, Math.Clamp((going.Length() - 1.5f) / 1.5f, 0, 1)));
        if (_jump is null)
        {
            // Steps and kerbs are not worth a jump.
            bool free = _steps.Second <= 0 || _steps.SecondShare >= 1 || _steps.Third <= 0;
            if (going.Length() > 2.5f) { _look = 0.03f; return; }
            if (!free || p.Velocity.Y < 1 && _air < 0.12f || p.Height < Between(m)) return;
            float now = Top;
            var (s, c) = MathF.SinCos(_hips);
            _jump = Moves.Jump((int)now, new Vector2(going.X * c - going.Z * s, -going.X * s - going.Z * c));
            // There is only half a second to do it in.
            Show(Moves.Aloft(_jump.Value, share), 0.13f);
        }
        var at = Moves.Aloft(_jump.Value, share);
        if (_steps.Third > 0) _steps.Third = at; else if (_steps.Second > 0) _steps.Second = at; else _steps.First = at;
    }

    float Top => _steps.Third > 0 ? _steps.Third : _steps.Second > 0 ? _steps.Second : _steps.First;

    void Choose(Vector3 going, Vector3 wanted, bool moving, bool low, bool leaves)
    {
        float now = _steps.Third > 0 ? _steps.Third : _steps.Second > 0 ? _steps.Second : _steps.First;
        var take = Moves.Of((int)now);
        // Turning on the spot, people keep their stance and step their feet round under it: no recording of a turn ends with the feet where a stance wants them.
        if (!moving && take == (low ? Moves.Kneel : Moves.Ready)) return;

        // The game's people stop dead, in less than a step. No recording of someone slowing down over three fits that: they go straight to their stance, and bring their feet up after.
        if (!moving && (going.Length() < 0.3f || Moves.Frames[(int)now].Going.Length() < 0.7f))
        {
            // Come to a stop, people settle into their stance, once their knees have taken a landing.
            if (Moves.IsJump((int)now) && Moves.Frames[(int)now].Phase < 1.7f && Moves.After(now, 0.05f) is not null) return;
            Show((low ? Moves.Kneel : Moves.Ready).From + 0.001f);
            return;
        }
        Span<float> traits = stackalloc float[Moves.Traits];
        // Seen from the hips, and as fast as the recorded people would have gone.
        var (s, c) = MathF.SinCos(_hips);
        Vector2 Local(Vector3 v) => new Vector2(v.X * c - v.Z * s, -v.X * s - v.Z * c) / float.Lerp(1.1f, 1.35f, Math.Clamp(v.Length() / 6, 0, 1));
        Vector2 have = Local(going), want = Local(wanted);
        (traits[12], traits[13], traits[14]) = (have.X, have.Y, _spin);
        var gain = want - have;
        if (gain.Length() is > 0.05f and var much) gain *= MathF.Min(much * 4, 5) / much;
        (traits[24], traits[25]) = (gain.X, gain.Y);
        float spin = _spin;
        Moves.Ahead(traits, t => (Vector2.Lerp(want, have, MathF.Exp(-t * 7)), spin * MathF.Exp(-t * 5)));
        // Someone already going as they want to, straight on, keeps to one stride over and over.
        float steady = moving ? Math.Clamp(1.5f - (wanted - going).Length() * 1.5f, 0, 1) * Math.Clamp(1.5f - MathF.Abs(_spin), 0, 1) : 0;
        bool ended = Moves.After(now, 0.12f) is null || Moves.IsLow((int)now) != low;
        var (frame, off, stay) = Moves.Find((int)now, traits, low, steady);
        int meant = moving ? Moves.Going(frame, _eighth) : frame;
        // Already in a loop, but one that goes another way.
        if (meant != frame && Moves.IsSteady((int)now) && Moves.Of(meant) != take) off = 0;
        frame = meant;
        // Whatever they were finishing, be it a stop or a turn, whoever sets off now takes a first step.
        bool sets = leaves && _sets;
        _sets = false;
        if (!sets && Moves.Of(frame) == take && MathF.Abs(frame - now) < 7) return;
        if (!sets && !ended && off > stay * 0.82f - 0.05f) return;
        if (sets || leaves && (take == Moves.Ready || take == Moves.Kneel))
        {
            // From standing, recorded people shift their weight first. The game's are off at once, and the foot behind has to come along, or both would trail after the body.
            ref var stands = ref Moves.Frames[(int)now];
            bool right = Vector2.Dot(new(stands.Right.Ankle.X - stands.Left.Ankle.X, stands.Left.Ankle.Z - stands.Right.Ankle.Z), want) < 0;
            bool Lifts(float at) => (right ? Moves.Frames[(int)at].RightDown : Moves.Frames[(int)at].LeftDown) < 0.5f;
            // Some only shuffle about where they stand. They are no help to somebody who leaves: that one goes straight into the stride it is going to be.
            if ((Moves.After(frame, Through) is not { } then || Moves.Frames[(int)then].Going.Length() < 0.5f * want.Length()) && Moves.Going(Moves.Steady(want, 0, low, true), _eighth) is var loop && Moves.IsSteady(loop))
            {
                frame = loop;
                for (int i = 0; i < Moves.Of(loop).Count && !(Lifts(frame) && !Lifts(loop)); i++) (loop, frame) = (frame, (int)(Moves.After(frame + 0.001f, 1 / Moves.Rate) ?? frame));
            }
            for (float at = frame; at - frame < Early && Moves.After(at, 1 / 60f) is { } next && next > at; at = next)
                if (Lifts(at)) { frame = (int)at; break; }
            Show(frame + 0.001f, Hurry);
            (_first, _look, _meant) = (Through, Through, wanted);
            return;
        }
        Show(frame + 0.001f);
    }

    /// <summary>How many recorded moments the first step may skip, how soon it shows, and how long it is left alone.</summary>
    const float Early = 14, Hurry = 0.18f, Through = 0.3f;

    void Show(float frame, float fade = Fade)
    {
        _fade = fade;
        if (_steps.Second <= 0) (_steps.Second, _steps.SecondShare) = (frame, 0);
        else (_steps.Third, _steps.ThirdShare) = (frame, 0);
    }

    /// <summary>A foot that comes down stays there until the recording lifts it.</summary>
    void Plant(ref Foot foot, in Pose p, MovementStats m, int side, float speed, in Foot other, float dt)
    {
        if (!p.Grounded || p.Height < m.CrouchHeight - 0.02f) { foot = foot with { Held = false, Step = 0, Off = foot.Off * MathF.Exp(-12 * dt), Turn = foot.Turn * MathF.Exp(-12 * dt) }; return; }
        var (ball, down) = Hitbox.Foot(p with { Throw = 0, Steps = p.Steps with { Bowed = 0 } }, m, side);
        var bare = ball - foot.Off;
        if (speed < 0.15f && !_turning) down = true;
        if (foot.Step > 0)
        {
            // Setting a foot right: up, round the body and down where the stance will want it once the hips are there too.
            foot.Step = MathF.Max(0, foot.Step - dt / (_rises ? 0.24f : _turning ? 0.36f : 0.29f));
            float t = 1 - foot.Step, over = t * t * (3 - 2 * t), from = MathF.IEEERemainder(foot.Faces - _hips, MathF.Tau);
            // A turn that starts half way through a step bends it, without a jump.
            foot.Aims += MathF.IEEERemainder(_hips + _rest - foot.Aims, MathF.Tau) * (1 - MathF.Exp(-(14 + 30 * t) * dt));
            foot.Turn = from + (MathF.IEEERemainder(foot.Aims - _hips, MathF.Tau) - from) * over;
            var stands = p.Position;
            Vector3 Round(float by) => stands + Vector3.Transform(bare - stands, Quaternion.CreateFromAxisAngle(Vector3.UnitY, by));
            foot.Off = (Round(foot.Turn) - bare + (foot.Put - Round(from)) * (1 - over)) with { Y = (0.045f + 0.03f * MathF.Min(1, MathF.Abs(_rest - from))) * MathF.Sin(t * MathF.PI) };
            foot.Held = false;
            if (foot.Step <= 0) (foot.Held, foot.Put, foot.Faces) = (true, (bare + foot.Off) with { Y = 0 }, _hips + foot.Turn);
            return;
        }
        if (!down)
        {
            foot.Held = false;
            // Let go gently at first: a boot that was held back does not snap away.
            foot.Loose += dt;
            foot.Off *= MathF.Exp(-10 * MathF.Min(1, foot.Loose / 0.07f) * dt);
            foot.Turn *= MathF.Exp(-12 * dt);
            return;
        }
        if (!foot.Held) (foot.Held, foot.Put, foot.Faces) = (true, ball with { Y = 0 }, _hips + foot.Turn);
        // Going down on a knee and getting up, feet slip to where they will be.
        if (speed < 0.3f && p.Height < m.StandHeight - 0.02f && p.Height > m.CrouchHeight + 0.01f) foot.Put = Vector3.Lerp(foot.Put, bare with { Y = 0 }, 1 - MathF.Exp(-13 * dt));
        var off = (foot.Put - bare) with { Y = 0 };
        // Setting off, a foot left behind comes along sooner than one that stands its ground: nobody starts a run with a split.
        float drags = 0, most = float.Lerp(0.4f, 0.25f, Math.Clamp((speed - 0.5f) / 2, 0, 1));
        if (off.Length() > most)
        {
            // It cannot reach any more, so it comes along, and hauled fast it is picked up a little rather than dragged over the
            // ground. Only a little: both feet up is a run that floats.
            drags = (off.Length() - most) / dt;
            off *= most / off.Length();
            foot.Put = (bare + off) with { Y = 0 };
        }
        float up = foot.Off.Y;
        up += (0.03f * Math.Clamp((drags - 2) / 2, 0, 1) - up) * (1 - MathF.Exp(-(drags > 2 ? 30 : 14) * dt));
        foot.Off = off with { Y = up };
        foot.Loose = 0;
        // An ankle and a hip together give this much, and then the sole slips round.
        float least = MathF.IEEERemainder(foot.Faces - _hips, MathF.Tau), give = float.Lerp(1.5f, 0.45f, Math.Clamp((speed - 0.3f) / 1.5f, 0, 1));
        foot.Turn = Math.Clamp(least, -give, give);
        if (foot.Turn != least) foot.Faces = _hips + foot.Turn;
        // Turning round on the spot is done in steps, one foot and then the other, rather than by twisting the legs until the turn is over.
        // The foot on the outside goes first, as people do, and the other once it is down.
        bool Behind(in Foot f) => MathF.Abs(MathF.IEEERemainder(f.Faces - _hips - _rest, MathF.Tau)) > 0.35f;
        bool turns = _turning && speed < 0.3f && Behind(foot) && (side == _lead || !Behind(other)) && (_stood > 0.5f || off.Length() > 0.15f || (other.Off with { Y = 0 }).Length() < 0.15f);
        // A foot that was left far off when they stopped goes first, and does not wait for the hips to finish turning: they would stand there with both boots on one spot.
        bool astray = _stood < 0.5f && speed < 0.3f && _turning && off.Length() > 0.15f;
        // Pulling up, the feet come straight into the stance; small things are set right once all is quiet.
        if ((turns || astray || _quiet > (off.Length() > 0.15f ? 0 : 0.1f) && (off.Length() > (p.Height < Between(m) ? 0.15f : 0.1f) || MathF.Abs(foot.Turn) > 0.12f)) && other.Step <= 0) (foot.Step, foot.Aims) = (1, _hips + _rest);
    }
}
