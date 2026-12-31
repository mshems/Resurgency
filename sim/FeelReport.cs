using System.Numerics;

namespace Resurgency.Sim;

public sealed record FeelRow(string Name, float Value, string Unit);

/// <summary>Plays short scripted moves and times them, to compare against recordings of a reference game.</summary>
public static class FeelReport
{
    const float Dt = 1 / 60f;

    public static List<FeelRow> Measure(Kit kit)
    {
        var m = kit.Movement;
        var world = BoxWorld.Flat();
        var go = new Command { Forward = 1 };
        var top = Hold(go, 3).Speed;
        var sprint = go with { Sprint = true };
        var sprintTop = Hold(sprint, 3).Speed;
        PlayerState Hold(Command c, float seconds)
        {
            var s = PlayerState.Spawn(default, m);
            for (float t = 0; t < seconds; t += Dt) Movement.Step(ref s, c, m, kit.CarriedKg, world, Dt);
            return s;
        }
        float Until(PlayerState s, Command c, Func<PlayerState, bool> done)
        {
            int n = 0;
            for (; n < 1200 && !done(s); n++) Movement.Step(ref s, c, m, kit.CarriedKg, world, Dt);
            return n * Dt;
        }
        var still = PlayerState.Spawn(default, m);
        still.Grounded = true;
        var aim = new Command { Aim = true };
        float AimTime()
        {
            var g = GunState.Fresh(kit.Weapon);
            int n = 0;
            for (; n < 600 && g.Aim < 1; n++) Gun.Step(ref g, aim, still, kit, world, Dt);
            return n * Dt;
        }
        float AimFromSprint()
        {
            var g = GunState.Fresh(kit.Weapon);
            g.Lowered = 1;
            int n = 0;
            for (; n < 600 && g.Aim < 1; n++) Gun.Step(ref g, aim, still, kit, world, Dt);
            return n * Dt;
        }
        return
        [
            new("Run speed", top, "m/s"),
            new("Sprint speed", sprintTop, "m/s"),
            new("Aimed walk speed", Hold(go with { Aim = true }, 2).Speed, "m/s"),
            new("Crouch speed", Hold(go with { Stance = Stance.Crouch }, 3).Speed, "m/s"),
            new("Prone speed", Hold(go with { Stance = Stance.Prone }, 4).Speed, "m/s"),
            new("Time to full run", Until(still, go, s => s.Speed >= top * 0.99f), "s"),
            new("Stop from a run", Until(Hold(go, 3), default, s => s.Speed < 0.05f), "s"),
            new("Stop from a sprint", Until(Hold(sprint, 3), default, s => s.Speed < 0.05f), "s"),
            new("Full lean", Until(still, new() { Lean = 1 }, s => s.Lean >= 1), "s"),
            new("Stand to crouch", Until(still, new() { Stance = Stance.Crouch }, s => s.Height <= m.CrouchHeight), "s"),
            new("Stand to prone", Until(still, new() { Stance = Stance.Prone }, s => s.Height <= m.ProneHeight), "s"),
            new("Aim down sights", AimTime(), "s"),
            new("Aim out of a sprint", AimFromSprint(), "s"),
        ];
    }
}
