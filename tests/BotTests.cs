using System.Numerics;
using Resurgency.Sim;
using Xunit;

public class BotTests
{
    const float Dt = 1 / 60f;
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "depot");
    static readonly BoxWorld World = Rules.Map!.World();
    static readonly Kit Kit = Rules.Kits["loadout.rifleman"];
    static readonly NavGrid Nav = new(World, Rules.Map!, Kit.Movement);
    static AssaultStats Assault => Rules.Match.Assault!;
    static Vector3 V(float[] a) => new(a[0], a[1], a[2]);

    [Fact]
    public void EverySpawnAndPointCanBeWalkedTo()
    {
        var start = V(Rules.Match.SpawnPoints[0]);
        foreach (var to in Rules.Match.SpawnPoints.Concat(Assault.Points.SelectMany(p => p.From.Concat(p.Spawn).Append([.. p.At, 0]))))
        {
            Assert.True(World.Fits(V(to) + new Vector3(0, 0.02f, 0), Kit.Movement.HullHalfWidth, Kit.Movement.StandHeight), $"no room at {V(to)}");
            var path = Nav.Path(start, V(to));
            Assert.True(path is not null && Vector3.Distance(path[^1], V(to)) < 1, $"no way to {V(to)}");
        }
    }

    sealed class Fighter(string bot = "bot.regular", int seed = 1)
    {
        public readonly Bot Brain = new(Rules.Store.Build<BotStats>(bot), Nav, World, new Random(seed));
        public PlayerState State;
        public Arms Arms;
        public Command Last;
        public Fighter At(Vector3 at, float yaw) { State = PlayerState.Spawn(at, Kit.Movement); Arms = Arms.Fresh(Kit); Brain.Spawn(at, yaw, 0); Brain.Post = at; return this; }
        public GunResult Tick(double now, params Contact[] seen)
        {
            Last = Brain.Tick(State, Arms, Kit, 100, seen, now, Dt);
            Movement.Step(ref State, Last, Kit.Movement, Kit.CarriedKg, World, Dt);
            var r = Arms.Step(ref Arms, Last, State, Kit, World, Dt);
            Brain.Kick(r.ViewKick);
            return r;
        }
    }

    static Contact Someone(Vector3 at)
    {
        var pose = new Pose { Position = at, Height = 1.75f, Grounded = true };
        var parts = Hitbox.Parts(pose, Kit.Movement);
        return new(1, pose, parts[0].Centre, parts[1].Centre);
    }

    /// <summary>Walks the whole map using nothing but movement keys.</summary>
    [Fact]
    public void ABotReachesEveryPoint()
    {
        var f = new Fighter().At(V(Rules.Match.SpawnPoints[0]), 0);
        double now = 0;
        foreach (var point in Assault.Points)
        {
            (f.Brain.Post, f.Brain.PostRadius) = (V(point.At), point.RadiusM);
            var end = now + 40;
            while (Vector3.Distance(f.State.Position, V(point.At)) > point.RadiusM + 1) { now += Dt; f.Tick(now); Assert.True(now < end, $"stuck at {f.State.Position} on the way to {point.Name}"); }
        }
    }

    [Fact]
    public void ItTakesTimeToNoticeAndCannotSeeThroughWallsOrBehind()
    {
        var facing = new Fighter().At(new(0, 0, 41), 0);
        double now = 0, first = 0;
        while (first == 0 && now < 5) { now += Dt; if (facing.Tick(now, Someone(new(0, 0, 20))).Fired) first = now; }
        Assert.InRange(first, 0.4, 2.5);

        var behind = new Fighter().At(new(0, 0, 20), 0);
        for (now = 0; now < 0.5; now += Dt) Assert.False(behind.Tick(now, Someone(new(0, 0, 41))).Fired);

        // The gate wall is between them.
        var walled = new Fighter().At(new(-15, 0, 20), 0);
        walled.Brain.PostRadius = 1;
        for (now = 0; now < 3; now += Dt) { walled.Tick(now, Someone(new(-15, 0, 3))); Assert.Equal(-1, walled.Brain.Target); }
    }

    /// <summary>Hits on a person standing in the open, over many tries. Bots should be dangerous but beatable.</summary>
    [Theory]
    [InlineData(10, 0.4f, 0.95f)]
    [InlineData(22, 0.2f, 0.75f)]
    [InlineData(34, 0.08f, 0.6f)]
    public void AimIsHumanNotPerfect(float metres, float least, float most)
    {
        int shots = 0, hits = 0;
        for (int seed = 0; seed < 25; seed++)
        {
            var f = new Fighter(seed: seed).At(new(0, 0, 41), 0);
            var target = Someone(new(0, 0, 41 - metres));
            for (double now = 0; now < 3; now += Dt)
            {
                var r = f.Tick(now, target);
                if (!r.Fired) continue;
                shots++;
                var eye = Movement.Eye(f.State, Kit.Movement, f.Last.Yaw);
                if (Hitbox.Ray(target.Pose, Kit.Movement, eye, eye + r.Direction * 80, Rules.Body) is not null) hits++;
            }
        }
        Assert.True(shots > 60, $"{shots} shots");
        Assert.InRange(hits / (float)shots, least, most);
    }

    [Fact]
    public void ItLooksTowardAShotItHears()
    {
        var f = new Fighter().At(new(0, 0, 25), 0);
        double now = 0;
        for (; now < 0.3; now += Dt) f.Tick(now);
        f.Brain.Hear(1, new(0, 1.5f, 41), 1, f.State.Position);
        for (; now < 1.5; now += Dt) f.Tick(now, Someone(new(0, 0, 200)));
        Assert.True(MathF.Abs(MathF.IEEERemainder(f.Brain.View.X - MathF.PI, MathF.Tau)) < 0.8f, $"facing {f.Brain.View.X}");
    }

    /// <summary>A target can die or leave between two looks. This once stopped the server.</summary>
    [Fact]
    public void ATargetThatVanishesIsForgotten()
    {
        var f = new Fighter().At(new(0, 0, 41), 0);
        double now = 0;
        while (f.Brain.Target < 0) f.Tick(now += Dt, Someone(new(0, 0, 30)));
        for (int i = 0; i < 10; i++) f.Tick(now += Dt, Someone(new(0, 0, 30)));
        for (int i = 0; i < 30; i++) f.Tick(now += Dt);
        Assert.Equal(-1, f.Brain.Target);
    }

    [Fact]
    public void ARoundIsWonByTakingEveryPointAndLostWithNobodyLeft()
    {
        var round = new Assault(Assault);
        round.Start(1);
        var spare = round.Respawns;
        for (int n = 0; n < Assault.Points.Length; n++)
        {
            var here = new[] { V(Assault.Points[n].At) };
            // A defender inside stops the count.
            for (int i = 0; i < 120; i++) round.Step(Dt, 1, here, here);
            Assert.True(round.Contested && round.Progress == 0);
            int ticks = 0;
            while (!round.Step(Dt, 1, here, [])) ticks++;
            Assert.Equal(Assault.Points[n].TakeS, ticks * Dt, 0.1f);
        }
        Assert.Equal(Phase.Won, round.Phase);
        Assert.True(round.Respawns > spare);

        round.Start(1);
        while (round.UseRespawn()) { }
        round.Step(Dt, 1, [], []);
        Assert.Equal(Phase.Lost, round.Phase);
    }
}
