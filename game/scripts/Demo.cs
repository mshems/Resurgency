using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// A scripted playthrough for recording, using the same input path as a player.
/// Run: godot --path game --fixed-fps 60 --write-movie out.avi -- --demo
/// </summary>
public partial class Demo(Main game) : Node
{
    Vector2 _look;          // where the player is trying to look
    Command _keys;

    public override async void _Ready()
    {
        for (int i = 0; i < 300 && !game.Playing; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        game.ShowForShot(false);
        game.Script = Steer;
        try { await Run(); }
        catch (Exception e) { GD.PrintErr(e); GetTree().Leave(1); return; }
        GetTree().Leave();
    }

    /// <summary>Turns toward the look target like a hand on a mouse, so recoil still shows.</summary>
    Command Steer()
    {
        var c = _keys;
        var now = game.View;
        var next = now + (_look - now) * 0.13f;
        (c.Yaw, c.Pitch) = (next.X, next.Y);
        return c;
    }

    void Cut(string caption, Vector3 at, float yaw = 0, Stance stance = Stance.Stand)
    {
        game.Caption = caption;
        _keys = new() { Stance = stance };
        _look = new(yaw, 0);
        game.Teleport(at, yaw, stance);
    }

    async Task Do(float seconds, Command keys)
    {
        _keys = keys;
        for (int i = 0; i < seconds * 60; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    async Task Until(Command keys, Func<PlayerState, bool> done)
    {
        _keys = keys;
        for (int i = 0; i < 480 && !done(game.Player); i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    void LookAt(Vector3 point)
    {
        var eye = Movement.Eye(game.Player, game.Kit.Movement, game.View.X).G();
        var to = point - eye;
        _look = new(Mathf.Atan2(-to.X, -to.Z), Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
    }

    async Task Run()
    {
        var go = new Command { Forward = 1 };

        Cut("Run, stop, sprint", new(0, 0, 9));
        await Do(1, default);
        await Do(1.6f, go);
        await Do(0.7f, default);
        await Do(0.8f, new() { Right = 1 });
        await Do(0.8f, new() { Right = -1 });
        await Do(3.2f, go with { Sprint = true });
        await Do(1, default);

        Cut("Stairs and ramp", new(-8, 0, -1.5f));
        await Do(0.4f, default);
        _look.Y = 0.05f;
        await Do(1.9f, go);
        _look.Y = -0.18f;
        await Do(2, go);

        Cut("Jumps", new(-14, 0, -17.5f));
        _look.Y = -0.12f;
        await Do(0.3f, default);
        foreach (var edge in new[] { -23f, -27f, -31.5f })
        {
            await Until(go, p => p.Position.Z < edge - 0.05f);
            await Do(0.1f, go with { Jump = true });
            await Until(go, p => p.Grounded);
        }
        await Do(0.8f, default);

        Cut("Crouch", new(8.5f, 0, -2.6f));
        await Do(0.5f, default);
        await Do(5, go with { Stance = Stance.Crouch });

        Cut("Prone", new(12, 0, -3.6f));
        await Do(0.4f, default);
        await Do(1, new() { Stance = Stance.Prone });
        await Do(3.2f, go with { Stance = Stance.Prone });

        Cut("Lean and shoot", new(11, 0, -18), 0.2f);
        await Until(go, p => p.Position.Z < -23.5f);
        LookAt(new(8.5f, 1.3f, -34));
        await Until(new() { Right = game.Player.Position.X > 9.75f ? -0.5f : 0.5f }, p => Math.Abs(p.Position.X - 9.75f) < 0.06f);
        await Do(0.4f, default);
        var peek = new Command { Lean = -1, Aim = true };
        await Do(0.3f, peek);
        LookAt(new(8.5f, 1.3f, -34));
        await Do(0.7f, peek);
        for (int i = 0; i < 2; i++) { await Do(0.05f, peek with { Fire = true }); await Do(0.45f, peek); }
        await Do(0.6f, default);

        Cut("Hip fire", new(32, 0, 0.4f));
        _look.Y = -0.05f;
        await Do(0.8f, default);
        await Do(0.7f, new() { Fire = true });
        await Do(0.4f, default);

        Cut("Aimed fire at 10, 25, 50 and 100 m", new(32, 0, 0.4f));
        var aim = new Command { Aim = true };
        foreach (var (x, metres) in new[] { (27.5f, 10), (30.5f, 25), (33.5f, 50), (36.5f, 100) })
        {
            LookAt(new(x, 1.3f + metres * metres * 0.0000095f, -metres));
            await Do(0.9f, aim);
            await Do(0.05f, aim with { Fire = true });
            await Do(0.35f, aim);
        }
        game.Caption = "Automatic fire and reload";
        LookAt(new(30.5f, 1.3f, -25));
        await Do(0.7f, aim);
        await Do(1.3f, aim with { Fire = true });
        await Do(0.5f, aim);
        await Do(0.1f, new() { Reload = true });
        await Do(3.2f, default);

        Cut("Live timings (F1)", new(0, 0, 9));
        game.ShowForShot(true);
        await Do(1.2f, go);
        await Do(1.8f, default);
    }
}
