using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// One half of a two-player test against a real server. Start one copy as "runner" and one as "hunter":
/// godot --headless --path game -- --connect 127.0.0.1:7777 --name Hunter --netcheck hunter
/// The hunter must see the runner move, hit them, and win three times; the runner must die and come back.
/// </summary>
public partial class NetCheck(Main game, string role) : Node
{
    const int Wins = 3;
    int _ticks, _lives, _life = -1, _shots, _rounds;
    double _started = -1;

    public override void _PhysicsProcess(double delta)
    {
        if (_ticks++ > 60 * 60) { Finish(false, "ran out of time"); return; }
        if (game.Client is not { Joined: true, Me: { } me } client) return;
        var other = client.Players.Values.FirstOrDefault(p => p != me && p.Id < 200);
        if (me.Alive && me.Life != _life)
        {
            _life = me.Life;
            _lives++;
            game.Teleport(role == "runner" ? new(0, 0, -20) : new(0, 0, -2), role == "runner" ? Mathf.Pi / 2 : 0);
        }
        if (other is null)
        {
            // The hunter leaves first, once it has won.
            if (role == "runner" && _lives > Wins) Finish(true, $"died {me.Deaths} times and came back");
            return;
        }
        if (_started < 0) _started = game.Now;
        if (role == "runner") game.Script = () => new() { Yaw = Mathf.Pi / 2, Forward = _ticks / 45 % 2 == 0 ? 1 : -1 };
        else
        {
            game.Script = Hunt;
            if (me.Kills >= Wins) Finish(true, $"{me.Kills} wins with {_shots} rounds, ping {client.PingMs} ms");
        }
    }

    Command Hunt()
    {
        var c = new Command { Aim = true, Yaw = game.View.X, Pitch = game.View.Y };
        var target = game.Client!.Players.Values.FirstOrDefault(p => p != game.Client.Me && p.Id < 200 && p.Alive && p.Track.Ready);
        if (target is null) return c;
        // Aim where a person would: at the figure on screen, leading it by the round's flight time.
        var pose = target.Track.At(game.Now);
        var head = Hitbox.Parts(pose, game.Kit.Movement)[0].Centre.G();
        var eye = Movement.Eye(game.Player, game.Kit.Movement, game.View.X).G();
        var flight = eye.DistanceTo(head) / game.Kit.Ammo.MuzzleSpeed(game.Kit.Weapon.BarrelMm);
        var to = head + pose.Velocity.G() * (flight + 1 / 60f) - eye;
        c.Yaw = Mathf.Atan2(-to.X, -to.Z) - game.Gun.Sway.X;
        c.Pitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()) - game.Gun.Sway.Y;
        c.Fire = game.Gun.Aim >= 1 && _ticks % 20 < 2;
        c.Reload = game.Gun.Rounds == 0;
        if (game.Gun.Rounds < _rounds) _shots += _rounds - game.Gun.Rounds;
        _rounds = game.Gun.Rounds;
        return c;
    }

    void Finish(bool passed, string detail)
    {
        GD.Print($"NETCHECK {role} {(passed ? "PASSED" : "FAILED")}: {detail}");
        SetPhysicsProcess(false);
        GetTree().Leave(passed ? 0 : 1);
    }
}
