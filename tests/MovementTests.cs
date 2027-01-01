using System.Numerics;
using Resurgency.Sim;
using Xunit;

public class MovementTests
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

    /// <summary>The targets written in the plan.</summary>
    [Theory]
    [InlineData("Run speed", 4.2, 0.1)]
    [InlineData("Sprint speed", 6.0, 0.15)]
    [InlineData("Aimed walk speed", 2.0, 0.1)]
    [InlineData("Crouch speed", 1.8, 0.1)]
    [InlineData("Prone speed", 0.7, 0.05)]
    [InlineData("Time to full run", 0.25, 0.05)]
    [InlineData("Stop from a run", 0.20, 0.05)]
    [InlineData("Full lean", 0.2, 0.034)]
    [InlineData("Stand to crouch", 0.3, 0.034)]
    [InlineData("Stand to prone", 0.9, 0.05)]
    public void MatchesThePlan(string name, double want, double slack)
    {
        var row = FeelReport.Measure(_kit).Single(r => r.Name == name);
        Assert.InRange(row.Value, want - slack, want + slack);
    }

    [Fact]
    public void WalksUpAStepButNotAWall()
    {
        var step = BoxWorld.Flat().Add(new(-5, 0, -10), new(5, 0.3f, -2));
        var up = Run(step, new() { Forward = 1 }, 1.5f);
        Assert.InRange(up.Position.Y, 0.29f, 0.32f);
        var wall = BoxWorld.Flat().Add(new(-5, 0, -10), new(5, 0.6f, -2));
        var stopped = Run(wall, new() { Forward = 1 }, 1.5f);
        Assert.InRange(stopped.Position.Z, -1.71f, -1.69f);
        Assert.True(stopped.Speed < 0.1f);
    }

    [Fact]
    public void WalkingDownAStepKeepsFeetOnTheGround()
    {
        var world = new BoxWorld().Add(new(-5, -1, -3), new(5, 0, 5)).Add(new(-5, -2, -50), new(5, -0.3f, -3));
        var s = PlayerState.Spawn(default, M);
        for (int i = 0; i < 90; i++)
        {
            Movement.Step(ref s, new() { Forward = 1 }, M, _kit.CarriedKg, world, Dt);
            Assert.True(s.Grounded || i == 0);
        }
        Assert.InRange(s.Position.Y, -0.31f, -0.29f);
    }

    [Fact]
    public void SlidesAlongAWall()
    {
        var world = BoxWorld.Flat().Add(new(-50, 0, -10), new(50, 3, -2));
        var s = Run(world, new() { Forward = 1, Right = 1 }, 2);
        Assert.True(s.Position.X > 3);
        Assert.InRange(s.Position.Z, -1.71f, -1.69f);
    }

    [Fact]
    public void CannotStandUpUnderALowRoof()
    {
        var world = BoxWorld.Flat().Add(new(-5, 1.3f, -5), new(5, 2, 5));
        var s = PlayerState.Spawn(default, M) with { Height = M.CrouchHeight };
        s = Run(world, new() { Stance = Stance.Stand }, 1, s);
        Assert.InRange(s.Height, M.CrouchHeight, 1.3f);
    }

    /// <summary>People rise a little to walk crouched, go no faster for it, and are down again soon after stopping.</summary>
    [Fact]
    public void WalkingCrouchedIsHigherThanKneeling()
    {
        var world = BoxWorld.Flat();
        var s = Run(world, new() { Stance = Stance.Crouch }, 1);
        Assert.Equal(M.CrouchHeight, s.Height, 3);
        s = Run(world, new() { Stance = Stance.Crouch, Forward = 1 }, 1, s);
        Assert.Equal(M.CrouchWalkHeight, s.Height, 3);
        Assert.InRange(s.Speed, 0, M.CrouchSpeed + 0.01f);
        s = Run(world, new() { Stance = Stance.Crouch }, 0.5f, s);
        Assert.Equal(M.CrouchHeight, s.Height, 3);
    }

    /// <summary>Where there is no room to rise, people still get through, as low as they were.</summary>
    [Fact]
    public void CrouchedPeopleStillFitUnderALowRoof()
    {
        var world = BoxWorld.Flat().Add(new(-5, 1.2f, -5), new(5, 2, 5));
        var s = PlayerState.Spawn(default, M) with { Height = M.CrouchHeight };
        s = Run(world, new() { Stance = Stance.Crouch, Forward = 1 }, 1.5f, s);
        Assert.InRange(s.Height, M.CrouchHeight, 1.2f);
        Assert.True(s.Position.Length() > 1.5f);
    }

    [Fact]
    public void JumpReachesItsHeightAndLandingCostsSpeed()
    {
        var world = BoxWorld.Flat();
        var s = Run(world, new() { Forward = 1 }, 1);
        float before = s.Speed, peak = 0, slowest = before;
        for (int i = 0; i < 70; i++)
        {
            Movement.Step(ref s, new() { Forward = 1, Jump = i == 0 }, M, _kit.CarriedKg, world, Dt);
            peak = MathF.Max(peak, s.Position.Y);
            slowest = MathF.Min(slowest, s.Speed);
        }
        Assert.InRange(peak, M.JumpHeight - 0.02f, M.JumpHeight + 0.02f);
        Assert.InRange(slowest, before * 0.5f, before * 0.7f);
    }

    [Fact]
    public void HoldingJumpDoesNotBounce()
    {
        var s = Run(BoxWorld.Flat(), new() { Jump = true }, 2);
        Assert.True(s.Grounded);
    }

    [Fact]
    public void LeanStopsAtAWall()
    {
        var world = BoxWorld.Flat().Add(new(0.35f, 0, -5), new(1, 3, 5));
        var s = Run(world, new() { Lean = 1 }, 1);
        Assert.True(s.Lean < 0.7f);
        Assert.Equal(-1, Run(world, new() { Lean = -1 }, 1).Lean);
    }

    [Fact]
    public void SprintingDrainsStaminaThenStops()
    {
        var c = new Command { Forward = 1, Sprint = true };
        var full = M.SprintSeconds * (1 - M.HeavyStaminaLoss * Movement.Load(M, _kit.CarriedKg));
        Assert.True(Run(BoxWorld.Flat(), c, full - 0.5f).Sprinting);
        var s = Run(BoxWorld.Flat(), c, full + 0.5f);
        Assert.True(s.Stamina < 0.2f);
        Assert.False(s.Sprinting);
        Assert.InRange(Run(BoxWorld.Flat(), default, 12, s).Stamina, 0.99f, 1);
    }

    [Fact]
    public void HeavyKitIsSlower()
    {
        var light = PlayerState.Spawn(default, M);
        var heavy = light;
        for (int i = 0; i < 120; i++)
        {
            Movement.Step(ref light, new() { Forward = 1 }, M, 0, BoxWorld.Flat(), Dt);
            Movement.Step(ref heavy, new() { Forward = 1 }, M, 40, BoxWorld.Flat(), Dt);
        }
        Assert.Equal(0.8f, heavy.Speed / light.Speed, 2);
    }
}

public class GunTests
{
    const float Dt = 1 / 60f;
    readonly Kit _kit = Shipped.Kit();

    [Fact]
    public void RateOfFireIsRightAtSixtyTicks()
    {
        var g = GunState.Fresh(_kit.Weapon) with { Rounds = 1000 };
        var p = PlayerState.Spawn(default, _kit.Movement);
        int shots = 0;
        for (int i = 0; i < 600; i++) if (Gun.Step(ref g, new() { Fire = true }, p, _kit, new BoxWorld(), Dt).Fired) shots++;
        Assert.InRange(shots, 116, 118); // 700 a minute for 10 seconds
    }

    /// <summary>The reference game takes about a third of a second from a sprint to the sights, and half that to drop them.</summary>
    [Fact]
    public void AimingFromASprintOverlapsRaisingTheWeapon()
    {
        var p = PlayerState.Spawn(default, _kit.Movement);
        var world = new BoxWorld();
        var g = GunState.Fresh(_kit.Weapon) with { Lowered = 1 };
        int up = 0, down = 0, firstShot = -1;
        for (; g.Aim < 1 && up < 600; up++)
            if (Gun.Step(ref g, new() { Aim = true, Fire = true }, p, _kit, world, Dt).Fired && firstShot < 0) firstShot = up;
        for (; g.Aim > 0 && down < 600; down++) Gun.Step(ref g, default, p, _kit, world, Dt);
        Assert.InRange(up * Dt, 0.27f, 0.36f);
        Assert.InRange(firstShot * Dt, 0.12f, 0.2f);
        Assert.InRange(down * Dt, 0.13f, 0.18f);
    }

    [Fact]
    public void MagazineEmptiesAndReloads()
    {
        var g = GunState.Fresh(_kit.Weapon);
        var p = PlayerState.Spawn(default, _kit.Movement);
        for (int i = 0; i < 240; i++) Gun.Step(ref g, new() { Fire = true }, p, _kit, new BoxWorld(), Dt);
        Assert.Equal(0, g.Rounds);
        for (int i = 0; i < 180; i++) Gun.Step(ref g, new() { Reload = i == 0 }, p, _kit, new BoxWorld(), Dt);
        Assert.Equal((30, 5), (g.Rounds, g.Spare.Count));
    }

    [Fact]
    public void HalfFullMagazinesAreKeptAndRunOut()
    {
        var p = PlayerState.Spawn(default, _kit.Movement);
        var a = Arms.Fresh(_kit);
        Assert.Equal((6, 2), (a.Primary.Spare.Count, a.Sidearm.Spare.Count));
        void Do(Command c, int ticks) { for (int i = 0; i < ticks; i++) Arms.Step(ref a, c, p, _kit, new BoxWorld(), Dt); }
        // Some fired, then changed: the old one goes back in the pouch.
        Do(new() { Fire = true }, 60);
        var left = a.Primary.Rounds;
        Assert.InRange(left, 15, 22);
        Do(new() { Reload = true }, 1);
        Do(default, 180);
        Assert.Equal((30, 6), (a.Primary.Rounds, a.Primary.Spare.Count));
        int all = 0;
        for (int i = 0; i < 20 && !a.Primary.Dry; i++)
        {
            all += a.Primary.Rounds;
            Do(new() { Fire = true }, 190);
            Do(default, 2);
            Do(new() { Reload = true }, 1);
            Do(default, 180);
        }
        Assert.Equal(6 * 30 + left, all);
        Do(new() { Reload = true }, 5);
        Assert.True(a.Primary.ReloadLeft <= 0);
        a.Resupply(_kit);
        Assert.Equal((0, 6), (a.Primary.Rounds, a.Primary.Spare.Count));
    }

    [Fact]
    public void CannotFireWhileSprintingOrAgainstAWall()
    {
        var p = PlayerState.Spawn(default, _kit.Movement) with { Sprinting = true };
        var g = GunState.Fresh(_kit.Weapon);
        for (int i = 0; i < 30; i++) Gun.Step(ref g, default, p, _kit, new BoxWorld(), Dt);
        Assert.False(Gun.Step(ref g, new() { Fire = true }, p, _kit, new BoxWorld(), Dt).Fired);

        p.Sprinting = false;
        var wall = new BoxWorld().Add(new(-5, 0, -3), new(5, 3, -0.3f));
        g = GunState.Fresh(_kit.Weapon);
        for (int i = 0; i < 30; i++) Gun.Step(ref g, default, p, _kit, wall, Dt);
        Assert.False(Gun.Step(ref g, new() { Fire = true }, p, _kit, wall, Dt).Fired);
    }

    [Fact]
    public void SwitchingWeaponsTakesTimeAndKeepsEachMagazine()
    {
        var p = PlayerState.Spawn(default, _kit.Movement);
        var a = Arms.Fresh(_kit);
        var world = new BoxWorld();
        GunResult Tick(Command c) => Arms.Step(ref a, c, p, _kit, world, Dt);
        Tick(new() { Fire = true });
        Tick(default);
        Assert.Equal(29, a.Primary.Rounds);
        Tick(new() { Reload = true });
        Tick(default);
        Assert.True(a.Primary.ReloadLeft > 0);

        int ticks = 1, shots = 0;
        Tick(new() { Weapon = 2 });
        while (a.Held == 0 || a.InHand.Away > 0) { shots += Tick(new() { Fire = true }).Fired ? 1 : 0; Assert.True(++ticks < 200); }
        Assert.Equal(_kit.Weapon.DrawTimeS * 0.6f + _kit.Sidearm!.Weapon.DrawTimeS, ticks * Dt, 0.05f);
        Assert.InRange(shots, 0, 1); // nothing leaves the barrel until the weapon is up
        Assert.Equal((29, 0f), (a.Primary.Rounds, a.Primary.ReloadLeft));
        for (int i = 0; i < 30; i++) Tick(default);
        Tick(new() { Fire = true });
        Assert.True(a.Sidearm.Rounds < 15);

        Tick(new() { Weapon = 1 });
        for (int i = 0; i < 90; i++) Tick(default);
        Assert.Equal((0, 0f, 29), (a.Held, a.Primary.Away, a.InHand.Rounds));
    }
}
