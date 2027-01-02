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

    /// <summary>Every co-op match that ships: all spawns have room and can be walked to.</summary>
    [Theory]
    [InlineData("depot")]
    [InlineData("market")]
    [InlineData("harbor")]
    [InlineData("market_holdout")]
    [InlineData("harbor_holdout")]
    [InlineData("market_raid")]
    [InlineData("depot_raid")]
    [InlineData("harbor_raid")]
    [InlineData("district")]
    [InlineData("district_holdout")]
    [InlineData("district_raid")]
    public void EverySpawnAndPointCanBeWalkedTo(string match)
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder), match);
        var world = rules.Map!.World();
        var nav = new NavGrid(world, rules.Map!, Kit.Movement);
        var start = V(rules.Match.SpawnPoints[0]);
        foreach (var to in rules.Match.SpawnPoints.Concat(rules.Match.Assault!.Points.SelectMany(p => p.From.Concat(p.Spawn).Append([.. p.At, 0]))))
        {
            Assert.True(world.Fits(V(to) + new Vector3(0, 0.02f, 0), Kit.Movement.HullHalfWidth, Kit.Movement.StandHeight), $"no room at {V(to)}");
            var path = nav.Path(start, V(to));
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
    [Theory]
    [InlineData("depot")]
    [InlineData("market")]
    [InlineData("harbor")]
    [InlineData("market_holdout")]
    [InlineData("harbor_holdout")]
    [InlineData("market_raid")]
    [InlineData("depot_raid")]
    [InlineData("harbor_raid")]
    [InlineData("district")]
    [InlineData("district_holdout")]
    [InlineData("district_raid")]
    public void ABotReachesEveryPoint(string match)
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder), match);
        var world = rules.Map!.World();
        var brain = new Bot(rules.Bot!, new NavGrid(world, rules.Map!, Kit.Movement), world, new Random(1));
        var at = rules.Match.SpawnPoints[0];
        var state = PlayerState.Spawn(V(at), Kit.Movement);
        var arms = Arms.Fresh(Kit);
        brain.Spawn(V(at), 0, 0);
        double now = 0;
        foreach (var point in rules.Match.Assault!.Points)
        {
            (brain.Post, brain.PostRadius) = (V(point.At), point.RadiusM);
            var end = now + MathF.Max(40, Vector3.Distance(state.Position, V(point.At)) / 2);
            while (Vector3.Distance(state.Position, V(point.At)) > point.RadiusM + 1)
            {
                now += Dt;
                Movement.Step(ref state, brain.Tick(state, arms, Kit, 100, [], now, Dt), Kit.Movement, Kit.CarriedKg, world, Dt);
                Assert.True(now < end, $"stuck at {state.Position} on the way to {point.Name}");
            }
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

    /// <summary>Three bots, one contact behind a low wall: one holds it there with fire while another arrives from the side.</summary>
    [Fact]
    public void AGroupPinsSomeoneDownAndGoesAround()
    {
        var stats = Rules.Store.Build<BotStats>("bot.regular");
        int around = 0, pinned = 0, came = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var random = new Random(seed);
            var squad = new Squad(stats, Nav, World, random);
            var bots = new[] { new Vector3(0, 0, 8), new Vector3(8, 0, 12), new Vector3(-6, 0, 11) }.Select((at, i) => (Id: 100 + i, Who: new Fighter(seed: seed * 10 + i).At(at, MathF.PI))).ToList();
            var stood = new Vector3(0, 0, 29);
            // Shows themselves for two seconds, then lies down behind the sandbags.
            var up = Someone(stood);
            var pose = new Pose { Position = stood, Height = 0.45f, Grounded = true };
            var parts = Hitbox.Parts(pose, Kit.Movement);
            var down = new Contact(1, pose, parts[0].Centre, parts[1].Centre);
            bool wentAround = false, didPin = false, arrived = false;
            for (double now = Dt; now < 16; now += Dt)
            {
                squad.Step(now, bots.Select(b => new Squad.Member(b.Id, b.Who.Brain, b.Who.State.Position)).ToList(), V(Assault.Points[0].At), 3.4f, stood, false);
                foreach (var (_, who) in bots)
                {
                    var shot = who.Tick(now, now < 2 ? up : down);
                    wentAround |= who.Brain.State == Bot.Doing.Flank;
                    didPin |= shot.Fired && who.Brain.State == Bot.Doing.Pin;
                    arrived |= now > 3 && who.State.Position.Z > 18 && who.Brain.Sees is not null;
                }
            }
            if (wentAround) around++;
            if (didPin) pinned++;
            if (arrived) came++;
        }
        Assert.True(around >= 6, $"went around {around} of 8");
        Assert.True(pinned >= 5, $"pinned {pinned} of 8");
        Assert.True(came >= 4, $"found them from the side {came} of 8");
    }

    [Fact]
    public void DefendersSpreadOutAndComeBackWhenThePointIsPressed()
    {
        var bots = Enumerable.Range(0, 5).Select(i => (Id: 100 + i, Who: new Fighter(seed: i).At(V(Assault.Points[1].From[i % 5]), 0))).ToList();
        var squad = new Squad(Rules.Store.Build<BotStats>("bot.regular"), Nav, World, new Random(3));
        var at = V(Assault.Points[1].At);
        void Play(double from, double to, bool pressed)
        {
            for (var now = from; now < to; now += Dt)
            {
                squad.Step(now, bots.Select(b => new Squad.Member(b.Id, b.Who.Brain, b.Who.State.Position)).ToList(), at, 5, V(Assault.Points[0].Spawn[0]), pressed);
                foreach (var (_, who) in bots) who.Tick(now);
            }
        }
        Play(Dt, 14, false);
        var places = bots.Select(b => b.Who.State.Position).ToList();
        var closest = places.Select(a => places.Where(b => b != a).Min(b => Vector3.Distance(a, b))).Average();
        Assert.True(closest > 4, $"only {closest:0.0} m apart");
        Play(14, 26, true);
        Assert.All(bots, b => Assert.True(Vector3.Distance(b.Who.State.Position, at) < 6.5f, $"still {Vector3.Distance(b.Who.State.Position, at):0.0} m away"));
    }

    /// <summary>Bots sent to the same spot stand beside each other there, not inside one another, and then keep still.</summary>
    [Fact]
    public void BotsDoNotStandInsideEachOther()
    {
        var post = V(Assault.Points[0].At);
        var bots = Nav.Around(post, 9, 6, new Random(3), besideCover: false).Select((at, i) => new Fighter(seed: i).At(at, i)).ToList();
        foreach (var b in bots) (b.Brain.Post, b.Brain.PostRadius) = (post, 0.5f);
        int inside = 0, looked = 0, stepping = 0;
        for (double now = Dt; now < 30; now += Dt)
        {
            foreach (var b in bots)
            {
                b.Brain.Near = [.. bots.Where(o => o != b).Select(o => o.State.Position)];
                b.Tick(now);
            }
            if (now < 8) continue;
            looked += bots.Count;
            inside += bots.Count(b => bots.Any(o => o != b && Vector3.Distance(o.State.Position, b.State.Position) < 0.45f));
            stepping += bots.Count(b => b.State.Speed > 0.3f);
        }
        Assert.Equal(6, bots.Count);
        Assert.All(bots, b => Assert.InRange(Vector3.Distance(b.State.Position, post), 0, 4));
        Assert.True(inside < looked * 0.02f, $"{100f * inside / looked:0.0}% of the time somebody stands inside somebody else");
        Assert.True(stepping < looked * 0.3f, $"they shuffle about {100f * stepping / looked:0.0}% of the time");
    }

    /// <summary>People who go down on a knee in a fight stay there for a while. They do not bob up and down, or sidestep down there.</summary>
    [Fact]
    public void BotsDoNotBobUpAndDownInAFight()
    {
        int changes = 0, quick = 0, low = 0, sidling = 0, ticks = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var bot = new Fighter(seed: seed).At(new Vector3(0, 0, 8), MathF.PI);
            var (stance, since) = (Stance.Stand, 0.0);
            for (double now = Dt; now < 30; now += Dt)
            {
                // Someone who is out of sight now and then, as in any real fight.
                bot.Tick(now, now % 5 < 4.4 ? [Someone(new Vector3(0, 0, 29))] : [Someone(new Vector3(0, -40, 29))]);
                ticks++;
                if (bot.Last.Stance == Stance.Crouch) low++;
                if (bot.Last.Stance == Stance.Crouch && bot.Brain.State == Bot.Doing.Fight && bot.Last.Right != 0) sidling++;
                if (bot.Last.Stance == stance) continue;
                changes++;
                if (now - since < 1.2) quick++;
                (stance, since) = (bot.Last.Stance, now);
            }
        }
        Assert.True(sidling == 0, $"sidestepping {100f * sidling / low:0}% of the time on a knee");
        Assert.True(low > ticks * 0.1f, $"low only {100f * low / ticks:0}% of the time");
        // Now and then there is a reason to get up at once: to run for cover, or to see over something.
        Assert.True(quick < 6 && changes < 8 * 4.5f, $"{changes / 4f:0.0} changes a minute each, {quick} of {changes} within 1.2 s of the last, low {100f * low / ticks:0}% of the time");
    }

    /// <summary>Somebody right behind a friend steps out before firing, and shoots over one who is down low.</summary>
    [Theory]
    [InlineData(1.75f)]
    [InlineData(1.0f)]
    public void BotsDoNotShootThroughAFriend(float height)
    {
        int shots = 0, through = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var bot = new Fighter(seed: seed).At(new Vector3(0, 0, 8), MathF.PI);
            var (friend, enemy) = (new Vector3(0, 0, 9.2f), Someone(new Vector3(0, 0, 29)));
            (bot.Brain.Near, bot.Brain.Friends) = ([friend], [(friend, height)]);
            for (double now = Dt; now < 8; now += Dt)
            {
                var eye = Movement.Eye(bot.State, Kit.Movement, bot.Last.Yaw);
                var shot = bot.Tick(now, enemy);
                if (!shot.Fired) continue;
                shots++;
                var at = eye + shot.Direction * ((friend.Z - eye.Z) / shot.Direction.Z);
                if (MathF.Abs(at.X - friend.X) < 0.25f && at.Y < height) through++;
            }
        }
        Assert.True(shots > 20, $"only {shots} shots");
        Assert.True(through <= shots * 0.02f, $"{through} of {shots} shots go through the friend");
    }

    [Fact]
    public void DefendersFallBackToTheNextPointFiringAsTheyGo()
    {
        int moving = 0, still = 0;
        for (int seed = 0; seed < 4; seed++)
        {
            var bots = new[] { new Vector3(-6, 0, 11), new Vector3(0, 0, 8), new Vector3(8, 0, 12) }.Select((at, i) => (Id: 100 + i, Who: new Fighter(seed: seed * 10 + i).At(at, MathF.PI))).ToList();
            var squad = new Squad(Rules.Store.Build<BotStats>("bot.regular"), Nav, World, new Random(seed));
            List<Squad.Member> Members() => bots.Select(b => new Squad.Member(b.Id, b.Who.Brain, b.Who.State.Position)).ToList();
            var enemy = Someone(new Vector3(0, 0, 29));
            var (here, next) = (V(Assault.Points[0].At), V(Assault.Points[1].At));
            for (double now = Dt; now < 30; now += Dt)
            {
                if (now < 3) squad.Step(now, Members(), here, 3.4f, new Vector3(0, 0, 29), false);
                else squad.Withdraw(now, Members(), next, 5);
                foreach (var (_, who) in bots)
                {
                    var shot = who.Tick(now, enemy);
                    if (now > 4 && shot.Fired && who.Brain.State == Bot.Doing.Withdraw) { if (who.State.Speed > 0.5f) moving++; else still++; }
                }
            }
            Assert.All(bots, b => Assert.True(Vector3.Distance(b.Who.State.Position, next) < 9, $"still {Vector3.Distance(b.Who.State.Position, next):0.0} m away"));
            // Called back to the first point, they return.
            for (double now = 30; now < 50; now += Dt)
            {
                squad.Step(now, Members(), here, 3.4f, new Vector3(0, 0, 29), true);
                foreach (var (_, who) in bots) who.Tick(now);
            }
            Assert.All(bots, b => Assert.True(Vector3.Distance(b.Who.State.Position, here) < 6, $"still {Vector3.Distance(b.Who.State.Position, here):0.0} m from the first point"));
        }
        Assert.True(moving > still && moving > 0, $"{moving} shots moving, {still} standing");
    }

    [Fact]
    public void ARoundIsWonByTakingEveryPointAndLostWithNobodyLeft()
    {
        var round = new Assault(Assault);
        round.Start(1);
        // Nothing counts until the countdown ends, and friends who arrive during it bring their respawns.
        Assert.Equal((Phase.Ready, Assault.StartS), (round.Phase, round.NextIn));
        var alone = round.Respawns;
        while (round.Phase == Phase.Ready) round.Step(Dt, 3, [V(Assault.Points[0].At)], []);
        Assert.Equal((Phase.Live, 0f, Assault.TimeLimitS), (round.Phase, round.Progress, round.TimeLeft));
        Assert.Equal(alone + 2 * (int)Assault.RespawnsPerPlayer, round.Respawns);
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
        while (round.Phase == Phase.Ready) round.Step(Dt, 1, [], []);
        while (round.UseRespawn()) { }
        round.Step(Dt, 1, [], []);
        Assert.Equal(Phase.Lost, round.Phase);
    }

    sealed class Certain : Random { public override float NextSingle() => 0; }

    [Fact]
    public void BotsComeBackOnceForAPointAndMayRetakeIt()
    {
        var at = new[] { V(Assault.Points[0].At) };
        Assault Taken()
        {
            var round = new Assault(Assault, random: new Certain());
            round.Start(1);
            while (round.Phase == Phase.Ready) round.Step(Dt, 1, [], []);
            while (!round.Step(Dt, 1, at, [])) { }
            Assert.Equal((0, true, 0), (round.Point, round.Holding, round.Wanted(1)));
            return round;
        }

        // Kept: the attackers are all beaten, which ends it early and pays.
        var held = Taken();
        var before = held.Respawns;
        for (var t = 0f; t < Assault.CounterDelayS + 1; t += Dt) held.Step(Dt, 1, at, at);
        Assert.True(held is { Coming: true, Contested: true, Progress: 0 } && held.Wanted(1) > 0);
        Assert.True(held.Step(Dt, 1, at, []));
        Assert.Equal((1, false, before + (int)Assault.RespawnsPerHold), (held.Point, held.Holding, held.Respawns));

        // Time alone does not save a point with an attacker in it.
        var late = Taken();
        for (var t = 0f; t < Assault.CounterDelayS + Assault.CounterS + 5; t += Dt) late.Step(Dt, 1, at, at);
        Assert.True(late is { Holding: true, HoldLeft: 0, Point: 0 });

        // Lost: they stand in it alone. Taking it again pays nothing and brings no second attempt.
        var lost = Taken();
        before = lost.Respawns;
        while (!lost.Step(Dt, 1, [], at)) { }
        Assert.Equal((0, false), (lost.Point, lost.Holding));
        while (!lost.Step(Dt, 1, at, [])) { }
        Assert.Equal((1, false, before), (lost.Point, lost.Holding, lost.Respawns));
    }

    [Fact]
    public void AHoldoutIsWonByBeatingEveryWaveAndLostWithThePlace()
    {
        var stats = Rules.Build(ConfigStore.Load(Shipped.Folder), "market_holdout").Match.Assault!;
        var at = new[] { V(stats.Points[0].At) };
        var round = new Assault(stats);
        void Begin()
        {
            round.Start(1);
            Assert.Equal(0, round.Wanted(1));
            while (round.Phase == Phase.Ready) round.Step(Dt, 1, at, []);
        }
        Begin();
        int smallest = 0, largest = 0;
        for (int wave = 1; wave <= stats.Waves; wave++)
        {
            Assert.Equal((wave, true, 0), (round.Wave, round.Holding, round.Wanted(1)));
            while (!round.Coming) Assert.False(round.Step(Dt, 1, at, []));
            (smallest, largest) = (wave == 1 ? round.Wanted(1) : smallest, round.Wanted(1));
            // However long it takes, a wave is over only when nobody is left of it.
            for (var t = 0f; t < stats.CounterS + 5; t += Dt) Assert.False(round.Step(Dt, 1, at, at));
            Assert.True(round.Step(Dt, 1, at, []));
        }
        Assert.Equal(Phase.Won, round.Phase);
        Assert.True(smallest > 0 && largest > smallest);

        Begin();
        while (!round.Step(Dt, 1, [], at)) { }
        Assert.Equal(Phase.Lost, round.Phase);
    }

    [Fact]
    public void SuppliesAreDestroyedByAFragNearbyOrACharge()
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "market_raid");
        var (stats, world) = (rules.Match.Assault!, rules.Map!.World());
        var round = new Assault(stats, 0, new Certain());
        round.Start(1);
        var (first, second) = (stats.Points[0], stats.Points[1]);
        var crate = (first.Supplies[0].Min + first.Supplies[0].Max) / 2;
        // The side of the crates that faces the ring.
        var beside = first.OnSupplies(V(first.At)) + Vector3.Normalize(V(first.At) - crate) with { Y = 0 } * 1.2f + new Vector3(0, 0.05f, 0);
        Assert.False(round.Blast(beside, world), "nothing counts before the start");
        while (round.Phase == Phase.Ready) round.Step(Dt, 1, [V(first.At)], []);
        Assert.False(round.Blast(beside + new Vector3(0, 0, 9), world), "too far away");
        Assert.True(round.Blast(beside, world));
        Assert.False(round.Blast(beside, world), "only once");
        // It counts whoever stands there, and the bots do not come back for a burnt stack.
        Assert.True(round.Step(Dt, 1, [], [V(first.At)]) || round.Over);
        Assert.Equal((1, false, Phase.Live), (round.Point, round.Holding, round.Phase));
        // The other way: a charge, with no bot near.
        int ticks = 0;
        while (!round.Step(Dt, 1, [V(second.At)], [])) ticks++;
        Assert.Equal(second.TakeS, ticks * Dt, 0.1f);
        Assert.Equal((2, false), (round.Point, round.Holding));
        // A wall between them saves the last one: the post office wall is just east of these crates.
        var last = stats.Points[2];
        var outside = new Vector3(last.Supplies[0].Max.X + 1.2f, 0.05f, last.Supplies[0].Min.Z + 1);
        Assert.True(Vector3.Distance(outside, last.OnSupplies(outside)) < last.BlastM);
        Assert.False(round.Blast(outside, world), "through a wall");
    }

    /// <summary>How attackers reach a held point: how far apart the directions are that they come from, and the seconds between the first and the fourth.</summary>
    static (float Spread, double Between) Attack(string level, int seed)
    {
        var bots = Enumerable.Range(0, 6).Select(i => (Id: 100 + i, Who: new Fighter(level, seed * 10 + i).At(V(Assault.Points[1].From[i % 5]), 0))).ToList();
        var squad = new Squad(Rules.Store.Build<BotStats>(level), Nav, World, new Random(seed));
        var (at, radius) = (V(Assault.Points[1].At), Assault.Points[1].RadiusM);
        var came = new Dictionary<int, (double When, Vector3 From)>();
        for (double now = 0; now < 45 && came.Count < 4; now += Dt)
        {
            squad.Step(now, bots.Select(b => new Squad.Member(b.Id, b.Who.Brain, b.Who.State.Position)).ToList(), at, radius, V(Assault.Points[0].Spawn[0]), false, 4, storm: 1);
            foreach (var (id, who) in bots)
            {
                who.Tick(now);
                if (Vector3.Distance(who.State.Position, at) < radius + 3 && !came.ContainsKey(id)) came[id] = (now, Vector3.Normalize((who.State.Position - at) with { Y = 0 }));
            }
        }
        Assert.True(came.Count >= 4, $"only {came.Count} got there");
        var ways = came.Values.Select(c => c.From).ToList();
        return (ways.Max(a => ways.Max(b => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)))) * 180 / MathF.PI, came.Values.Max(c => c.When) - came.Values.Min(c => c.When));
    }

    [Fact]
    public void AttackersGatherAndComeFromSeveralSidesTogether()
    {
        var straight = Enumerable.Range(1, 8).Select(i => Attack("bot.easy", i)).ToList();
        var together = Enumerable.Range(1, 8).Select(i => Attack("bot.hard", i)).ToList();
        var said = $"straight in: {straight.Average(a => a.Spread):0} degrees apart over {straight.Average(a => a.Between):0.0} s; gathered: {together.Average(a => a.Spread):0} degrees over {together.Average(a => a.Between):0.0} s";
        Assert.True(together.Average(a => a.Spread) > straight.Average(a => a.Spread) + 25, said);
        Assert.True(together.Average(a => a.Between) < 6, said);
    }
}
