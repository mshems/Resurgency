using System.Numerics;
using Resurgency.Sim;
using Xunit;

public class VaultTests
{
    const float Dt = 1 / 60f;
    readonly Kit _kit = Shipped.Kit();
    MovementStats M => _kit.Movement;

    PlayerState Run(IWorld world, Command c, float seconds, PlayerState? from = null)
    {
        var s = from ?? PlayerState.Spawn(default, M);
        for (int i = 0; i < seconds * 60; i++) Movement.Step(ref s, c, M, _kit.CarriedKg, world, Dt);
        return s;
    }

    static BoxWorld Yard(params (Vector3 Min, Vector3 Max)[] boxes)
    {
        var world = BoxWorld.Flat();
        foreach (var (min, max) in boxes) world.Add(min, max);
        return world;
    }

    PlayerState JumpAt(IWorld world, float seconds = 2, Vector3 from = default, bool sprint = false)
    {
        var s = Run(world, new() { Forward = 1, Sprint = sprint }, 1, PlayerState.Spawn(from, M));
        s = Run(world, new() { Forward = 1, Jump = true }, 0.05f, s);
        return Run(world, new() { Forward = 1 }, seconds, s);
    }

    [Theory]
    [InlineData(0.6f)]
    [InlineData(1.0f)]
    [InlineData(1.2f)]
    public void JumpingAtALowWallGoesOverIt(float high)
    {
        var world = Yard((new(-5, 0, -3.3f), new(5, high, -3)));
        var walked = Run(world, new() { Forward = 1 }, 3);
        Assert.True(walked.Position.Z > -3, "walking into it gets nowhere");
        var s = JumpAt(world);
        Assert.True(s.Position.Z < -3.6f && s.Grounded && s.Vault == 0 && MathF.Abs(s.Position.Y) < 0.01f, $"ended at {s.Position}");
        Assert.Equal(M.StandHeight, s.Height, 2);
    }

    [Fact]
    public void AVaultTakesTheTimeInTheConfigAndNeverPassesThroughTheWall()
    {
        var world = Yard((new(-5, 0, -3.3f), new(5, 1, -3)));
        var s = Run(world, new() { Forward = 1 }, 1);
        Movement.Step(ref s, new() { Forward = 1, Jump = true }, M, _kit.CarriedKg, world, Dt);
        Assert.True(s.Vault > 0);
        int ticks = 1;
        for (; s.Vault > 0 && ticks < 600; ticks++)
        {
            Movement.Step(ref s, new() { Forward = 1 }, M, _kit.CarriedKg, world, Dt);
            // The eyes never go through anything.
            Assert.True(world.Fits(Movement.Eye(s, M, 0) - new Vector3(0, 0.1f, 0), 0.1f, 0.2f), $"inside the wall at {s.Position}");
            Assert.True(s.Velocity.Length() < 8, $"thrown at {s.Velocity.Length()} m/s");
        }
        Assert.InRange(ticks * Dt, M.VaultTimeS - 0.04f, M.VaultTimeS + 0.04f);
    }

    [Fact]
    public void ACrateTooDeepToVaultIsClimbedOnto()
    {
        var world = Yard((new(-1, 0, -6), new(1, 1, -3)));
        var s = JumpAt(world, 0.9f);
        Assert.True(s.Grounded && MathF.Abs(s.Position.Y - 1) < 0.01f && s.Position.Z < -3.2f, $"ended at {s.Position}");
    }

    [Fact]
    public void NobodyVaultsWhatIsTooTallOrHasNoRoomOverItOrNowhereToLand()
    {
        foreach (var world in new[]
        {
            Yard((new(-5, 0, -3.3f), new(5, 1.4f, -3))),
            Yard((new(-5, 0, -3.3f), new(5, 1, -3)), (new(-5, 1.5f, -3.3f), new(5, 3, -3))),
            Yard((new(-5, 0, -3.3f), new(5, 1, -3)), (new(-5, 0, -3.8f), new(5, 3, -3.3f))),
        })
        {
            var s = JumpAt(world);
            Assert.True(s.Position.Z > -3 && s.Vault == 0, $"ended at {s.Position}");
        }
    }

    [Fact]
    public void AVaultThroughAWindowFitsUnderItsLintel()
    {
        var world = Yard((new(-5, 0, -3.3f), new(5, 1, -3)), (new(-5, 2.2f, -3.3f), new(5, 3, -3)));
        var s = JumpAt(world);
        Assert.True(s.Position.Z < -3.6f && s.Grounded, $"ended at {s.Position}");
    }

    [Fact]
    public void JumpingInTheOpenIsStillAJump()
    {
        var s = Run(Yard(), new() { Forward = 1 }, 1);
        Movement.Step(ref s, new() { Forward = 1, Jump = true }, M, _kit.CarriedKg, Yard(), Dt);
        Assert.True(s.Vault == 0 && !s.Grounded && s.Velocity.Y > 2);
    }

    [Fact]
    public void NobodyShootsOnTheWayOverAWall()
    {
        var world = Yard((new(-5, 0, -3.3f), new(5, 1, -3)));
        var s = Run(world, new() { Forward = 1 }, 1);
        var arms = GunState.Fresh(_kit);
        int shots = 0;
        Movement.Step(ref s, new() { Forward = 1, Jump = true }, M, _kit.CarriedKg, world, Dt);
        for (int i = 0; i < 600 && s.Vault > 0; i++)
        {
            var c = new Command { Forward = 1, Fire = i > 8 };
            Movement.Step(ref s, c, M, _kit.CarriedKg, world, Dt);
            if (i > 8 && s.Vault > 0) shots += Gun.Step(ref arms, c, s, _kit, world, Dt).Fired ? 1 : 0;
            else Gun.Step(ref arms, c with { Fire = false }, s, _kit, world, Dt);
        }
        Assert.Equal(0, shots);
    }

    [Fact]
    public void OnTheWayOverNoPartOfAnyoneIsInsideTheWallAndAHandIsOnTopOfIt()
    {
        var world = Yard((new(-5, 0, -3.3f), new(5, 1, -3)));
        var s = Run(world, new() { Forward = 1 }, 1);
        var walker = new Walker();
        bool held = false;
        Movement.Step(ref s, new() { Forward = 1, Jump = true }, M, _kit.CarriedKg, world, Dt);
        for (int i = 0; i < 600 && s.Vault > 0; i++)
        {
            Movement.Step(ref s, new() { Forward = 1 }, M, _kit.CarriedKg, world, Dt);
            if (s.Vault == 0) break;
            var pose = Pose.Of(s, GunState.Fresh(_kit), 0, 0);
            walker.Step(ref pose, s.Wish, M, Dt);
            foreach (var part in Hitbox.Parts(pose, M))
                Assert.False(part.Centre.Z is < -3.02f and > -3.28f && part.Centre.Y < 0.98f, $"{part.Zone} at {part.Centre}, {s.Vault:0.00} of the way");
            var palm = Hitbox.Hands(pose, M).Left.Palm;
            held |= palm.Z is < -2.95f and > -3.35f && MathF.Abs(palm.Y - 1.03f) < 0.06f;
        }
        Assert.True(held, "the left hand never reached the top of the wall");
    }
}
