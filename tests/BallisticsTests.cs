using System.Numerics;
using Resurgency.Sim;
using Xunit;

public class BallisticsTests
{
    const float Dt = 1 / 60f;
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder));
    static readonly AmmoStats Ball = Rules.Store.Build<AmmoStats>("ammo.light_rifle_ball");
    static readonly AmmoStats Ap = Rules.Store.Build<AmmoStats>("ammo.light_rifle_ap");
    /// <summary>The plate from the plan's worked example. The shipped one is tuned separately.</summary>
    static readonly Armor Plate = new("Example plate", [new() { Name = "Plate", Rating = 35, Covers = [Zone.Chest], WeightKg = 7.5f }]);
    static readonly Kit Rifleman = Rules.Kits["loadout.rifleman"];

    static (List<WallHit> Walls, List<BodyHit> Bodies, Round Round) Shoot(IWorld world, Kit kit, params Body[] bodies)
    {
        var walls = new List<WallHit>();
        var hits = new List<BodyHit>();
        var round = new Round(new(0, 1.35f, 0), new(0, 0, -1), kit);
        while (!round.Done) round.Step(world, Rules, bodies, 0, Dt, walls.Add, hits.Add);
        return (walls, hits, round);
    }

    static Body Standing(int id, float z, string loadout = "loadout.rifleman", float x = 0) =>
        new(id, new Pose { Position = new(x, 0, z), Height = 1.75f, Yaw = MathF.PI }, Rules.Kits[loadout]);

    /// <summary>The worked example in the plan.</summary>
    [Fact]
    public void MatchesThePlansExample()
    {
        Assert.Equal(311, Ballistics.SpeedAfter(Ball, 880, Plate.Rating(Zone.Chest)), 0);
        Assert.Equal(568, Ballistics.SpeedAfter(Ap, 880, Plate.Rating(Zone.Chest)), 0);
        Assert.Equal(32.7f, Ballistics.Penetration(Ball, 796), 1);
        Assert.Equal(0, Ballistics.SpeedAfter(Ball, 796, Plate.Rating(Zone.Chest)));
        var flat = new BodyStats { Suppression = null!, Health = 100, BluntFraction = 0.1f, RatingPerCm = 1, Zones = Enum.GetValues<Zone>().ToDictionary(z => z, _ => 1f) };
        Assert.Equal(17.7f, Ballistics.Hit(Ball, Plate, flat, Zone.Chest, 880).Damage, 1);
        Assert.Equal(27.1f, Ballistics.Hit(Ap, Plate, flat, Zone.Chest, 880).Damage, 1);
    }

    /// <summary>The default loadout has to be able to fight itself.</summary>
    [Fact]
    public void RiflemenDownEachOtherInAFewChestHits()
    {
        var hit = Assert.Single(Shoot(new BoxWorld(), Rifleman, Standing(1, -15)).Bodies);
        Assert.Equal(Zone.Chest, hit.Zone);
        Assert.False(hit.Wound.Stopped);
        Assert.Equal(4, MathF.Ceiling(Rules.Body.Health / hit.Wound.Damage));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(100)]
    public void SpeedAtRangeMatchesTheExactDragFormula(float metres)
    {
        var world = new BoxWorld().Add(new(-5, -5, -metres - 1), new(5, 5, -metres), "material.unknown");
        var hit = Assert.Single(Shoot(world, Rifleman).Walls);
        var want = 796 * MathF.Exp(-Ball.DragPerM * metres);
        Assert.InRange(hit.Point.Z, -metres - 0.01f, -metres + 0.01f);
        // Impact speed is read once a tick, so it may be up to one tick of drag off.
        Assert.InRange(hit.SpeedIn, want * 0.983f, want * 1.001f);
    }

    [Fact]
    public void DropAtRangeMatchesFreeFall()
    {
        var round = new Round(default, new(0, 0, -1), Rifleman);
        for (int i = 0; i < 20; i++) round.Step(new BoxWorld(), Rules, [], 9.81f, Dt);
        Assert.InRange(round.Position.Y, -0.5f * 9.81f * MathF.Pow(20 * Dt, 2) * 1.02f, -0.5f * 9.81f * MathF.Pow(20 * Dt, 2) * 0.85f);
    }

    [Fact]
    public void AFastRoundCannotSkipAThinWall()
    {
        var world = new BoxWorld().Add(new(-5, -5, -20.004f), new(5, 5, -20), "material.unknown");
        Assert.InRange(Assert.Single(Shoot(world, Rifleman).Walls).Point.Z, -20.01f, -19.99f);
    }

    [Theory]
    [InlineData("material.wood", 0.10f, true)]
    [InlineData("material.wood", 0.30f, false)]
    [InlineData("material.plaster", 0.12f, true)]
    [InlineData("material.concrete", 0.10f, false)]
    [InlineData("material.steel", 0.003f, true)]
    [InlineData("material.steel", 0.010f, false)]
    public void WallsStopRoundsByMaterialAndThickness(string material, float thick, bool through)
    {
        var world = new BoxWorld().Add(new(-5, -5, -10 - thick), new(5, 5, -10), material);
        var hit = Assert.Single(Shoot(world, Rifleman).Walls);
        Assert.Equal(through, hit.SpeedOut > 0);
        if (through) Assert.Equal(Ballistics.SpeedAfter(Ball, hit.SpeedIn, Rules.Rating(material, thick)), hit.SpeedOut, 0);
    }

    [Fact]
    public void TwoThinWallsCostTheSameAsOneThickOne()
    {
        // Energy accounting: splitting a barrier must not change the result.
        var once = Ballistics.SpeedAfter(Ball, 796, 20);
        var twice = Ballistics.SpeedAfter(Ball, Ballistics.SpeedAfter(Ball, 796, 10), 10);
        Assert.Equal(once, twice, 1);
    }

    [Fact]
    public void ARoundLosesPowerThroughCoverThenHitsWeaker()
    {
        var open = Shoot(new BoxWorld(), Rifleman, Standing(1, -10, "loadout.scout")).Bodies;
        var cover = new BoxWorld().Add(new(-5, -5, -5.1f), new(5, 5, -5), "material.wood");
        var hidden = Shoot(cover, Rifleman, Standing(1, -10, "loadout.scout")).Bodies;
        Assert.Equal(Zone.Chest, open[0].Zone);
        Assert.InRange(hidden[0].Wound.Damage, open[0].Wound.Damage * 0.6f, open[0].Wound.Damage * 0.85f);
    }

    [Fact]
    public void ArmorAndAmmoTradeOff()
    {
        float Chest(string shooter, string victim) => Shoot(new BoxWorld(), Rules.Kits[shooter], Standing(1, -10, victim)).Bodies[0].Wound.Damage;
        // Hollow-point is best on bare targets, armor-piercing on plates.
        Assert.True(Chest("loadout.scout", "loadout.scout") > Chest("loadout.rifleman", "loadout.scout"));
        Assert.True(Chest("loadout.rifleman", "loadout.scout") > Chest("loadout.breacher", "loadout.scout"));
        Assert.True(Chest("loadout.breacher", "loadout.rifleman") > 3 * Chest("loadout.scout", "loadout.rifleman"));
        Assert.True(Chest("loadout.breacher", "loadout.breacher") < Chest("loadout.breacher", "loadout.rifleman"));
    }

    /// <summary>Light covers the torso, medium adds a helmet, heavy adds pelvis and shoulders.</summary>
    [Fact]
    public void EachArmorCoversItsOwnParts()
    {
        Zone[] Covered(string id) => [.. Enum.GetValues<Zone>().Where(z => Rules.Catalog.Armor[id].Rating(z) > 0)];
        Assert.Empty(Covered("armor.none"));
        Assert.Equal([Zone.Chest, Zone.Stomach], Covered("armor.soft"));
        Assert.Equal([Zone.Head, Zone.Chest, Zone.Stomach], Covered("armor.plate"));
        Assert.Equal([Zone.Head, Zone.Chest, Zone.Stomach, Zone.Pelvis, Zone.Shoulders], Covered("armor.heavy_plate"));
        // The same round to the same place: a pelvis guard matters, and bare legs do not care.
        var pistol = Rules.Kits["loadout.rifleman"].Held(1).Ammo;
        Wound At(string id, Zone zone) => Ballistics.Hit(pistol, Rules.Catalog.Armor[id], Rules.Body, zone, 370);
        Assert.True(At("armor.heavy_plate", Zone.Pelvis).Stopped && !At("armor.plate", Zone.Pelvis).Stopped);
        Assert.True(At("armor.plate", Zone.Head).Stopped && !At("armor.soft", Zone.Head).Stopped);
        Assert.Equal(At("armor.none", Zone.Legs), At("armor.heavy_plate", Zone.Legs));
    }

    [Fact]
    public void ANewArmorNeedsOnlyFiles()
    {
        var store = ConfigStore.Load(Shipped.Folder);
        store.Add("p.json", "{\"id\": \"piece.greaves\", \"name\": \"Greaves\", \"covers\": [\"legs\"], \"rating\": 30, \"weight_kg\": 2}");
        store.Add("a.json", "{\"id\": \"armor.odd\", \"name\": \"Odd\", \"pieces\": [\"piece.greaves\", \"piece.soft_vest\", \"piece.plate_vest\"]}");
        var odd = Rules.Build(store).Catalog.Armor["armor.odd"];
        Assert.Equal((30f, 25f, 0f), (odd.Rating(Zone.Legs), odd.Rating(Zone.Chest), odd.Rating(Zone.Head)));
        Assert.Equal(11.3f, odd.WeightKg, 3);
        store.Add("b.json", "{\"id\": \"armor.bad\", \"name\": \"Bad\", \n\"pieces\": [\"piece.missing\"]}");
        Assert.StartsWith("b.json:2", Assert.Throws<ConfigException>(() => Rules.Build(store)).Message);
    }

    [Fact]
    public void ARoundCanPassThroughOnePersonIntoAnother()
    {
        var hits = Shoot(new BoxWorld(), Rules.Kits["loadout.breacher"], Standing(1, -10, "loadout.scout"), Standing(2, -12, "loadout.scout")).Bodies;
        Assert.Equal([1, 2], hits.Select(h => h.Id));
        Assert.True(hits[1].Speed < hits[0].Speed);
    }

    [Fact]
    public void AWallInFrontProtectsAndAWallBehindDoesNot()
    {
        var front = new BoxWorld().Add(new(-5, -5, -9), new(5, 5, -8), "material.concrete");
        Assert.Empty(Shoot(front, Rifleman, Standing(1, -10)).Bodies);
        var behind = new BoxWorld().Add(new(-5, -5, -12), new(5, 5, -11), "material.concrete");
        Assert.Single(Shoot(behind, Rifleman, Standing(1, -10)).Bodies);
    }

    [Theory]
    [InlineData(1.62f, 0, Zone.Head)]
    [InlineData(1.31f, 0, Zone.Chest)]
    [InlineData(0.98f, 0, Zone.Stomach)]
    [InlineData(0.78f, 0, Zone.Pelvis)]
    [InlineData(1.38f, -0.24f, Zone.Shoulders)]
    [InlineData(1.22f, -0.27f, Zone.Arms)]
    [InlineData(0.4f, 0.1f, Zone.Legs)]
    public void ZonesAreWhereTheyLook(float height, float x, Zone zone)
    {
        var pose = Standing(1, -5).Pose;
        var hit = Hitbox.Ray(pose, Rifleman.Movement, new(x, height, 0), new(x, height, -10), Rules.Body);
        Assert.Equal(zone, hit!.Value.Zone);
    }

    [Fact]
    public void TheHeadIsWhereTheCameraIs()
    {
        var m = Rifleman.Movement;
        foreach (var (height, lean) in new[] { (m.StandHeight, 0f), (m.StandHeight, 1f), (m.StandHeight, -1f), (m.CrouchHeight, 1f), (m.ProneHeight, 0f) })
        {
            var s = PlayerState.Spawn(new(3, 0, 2), m) with { Height = height, Lean = lean };
            var head = Hitbox.Parts(Pose.Of(s, default(GunState), 0.7f, 0), m).First(p => p.Zone == Zone.Head);
            Assert.True(Vector3.Distance(head.Centre, Movement.Eye(s, m, 0.7f)) < 0.13f, $"height {height}, lean {lean}");
        }
    }

    /// <summary>Someone doing as they are told for a while, tick by tick.</summary>
    static IEnumerable<Pose> Going(Func<float, Command> does, float seconds)
    {
        var m = Rifleman.Movement;
        var (s, world, walker) = (PlayerState.Spawn(default, m), BoxWorld.Flat(), new Walker());
        const float dt = 1 / 60f;
        for (float t = 0; t < seconds; t += dt)
        {
            var c = does(t);
            Movement.Step(ref s, c, m, Rifleman.CarriedKg, world, dt);
            var pose = Pose.Of(s, default(GunState) with { Aim = c.Aim ? 1 : 0 }, c.Yaw, 0);
            walker.Step(ref pose, s.Wish, m, dt);
            yield return pose;
        }
    }

    /// <summary>Legs swing with the steps, and rounds are tested against them where they are drawn.</summary>
    [Fact]
    public void SwingingLegsAreHitWhereTheyAre()
    {
        var m = Rifleman.Movement;
        var still = Hitbox.Parts(new Pose { Height = m.StandHeight, Grounded = true }, m);
        float widest = 0;
        foreach (var pose in Going(_ => new() { Forward = 1 }, 4))
        {
            var parts = Hitbox.Parts(pose, m);
            // Head, chest and stomach bob and lean with the steps, but never far, so aiming at the middle of a runner still works.
            for (int i = 0; i < 3; i++) Assert.True(Vector3.Distance(still[i].Centre + pose.Position, parts[i].Centre) < (i < 2 ? 0.16f : 0.25f), $"{still[i].Zone} moved {Vector3.Distance(still[i].Centre + pose.Position, parts[i].Centre):0.00}");
            var (right, left) = (parts[12].Centre, parts[15].Centre);
            if (MathF.Abs(right.Z - left.Z) < 0.4f) continue;
            widest = MathF.Max(widest, MathF.Abs(right.Z - left.Z));
            foreach (var boot in new[] { right, left })
                Assert.Equal(Zone.Legs, Hitbox.Ray(pose, m, boot + new Vector3(3, 0, 0), boot - new Vector3(3, 0, 0), Rules.Body)!.Value.Zone);
        }
        Assert.True(widest > 0.6f, $"feet never more than {widest:0.00} m apart");
    }

    /// <summary>A foot on the ground stays put while the body walks over it, whichever way that is.</summary>
    [Theory]
    [InlineData(1, 0, false, false)]
    [InlineData(1, 0, true, false)]
    [InlineData(-1, 0, true, false)]
    [InlineData(0, 1, true, false)]
    [InlineData(0, -1, true, false)]
    [InlineData(0, 1, false, false)]
    [InlineData(-1, 1, false, false)]
    [InlineData(1, 0, false, true)]
    [InlineData(-1, 0, false, true)]
    public void FeetDoNotSlide(float forward, float right, bool aim, bool crouched)
    {
        var m = Rifleman.Movement;
        // The ball of each foot, from the boots as they are hit and drawn.
        static Vector3 Ball(Part boot) => boot.Centre + Vector3.Transform(new(0, -0.045f, -0.065f), boot.Turn);
        var was = new Vector3?[2];
        float slid = 0, gone = 0;
        int steps = 0;
        foreach (var pose in Going(_ => new() { Forward = forward, Right = right, Aim = aim, Stance = crouched ? Stance.Crouch : Stance.Stand }, 5))
        {
            var parts = Hitbox.Parts(pose, m);
            for (int i = 0; i < 2; i++)
            {
                var ball = Ball(parts[12 + 3 * i]);
                if (!Hitbox.Foot(pose, m, i == 0 ? 1 : -1).Down) { was[i] = null; continue; }
                if (was[i] is { } last) { slid += Vector3.Distance(ball with { Y = 0 }, last with { Y = 0 }); gone += pose.Velocity.Length() / 60; }
                else steps++;
                was[i] = ball;
            }
        }
        Assert.True(steps >= 8 && gone > 2 && slid < 0.12f * gone, $"slid {slid:0.00} m of {gone:0.00} in {steps} steps");
    }

    /// <summary>Everyone else's footsteps are heard once for each foot that comes down, when it does.</summary>
    [Theory]
    [InlineData(1, 0, false, false)]
    [InlineData(1, 0, true, false)]
    [InlineData(-1, 0, false, false)]
    [InlineData(0, 1, false, false)]
    [InlineData(0, -1, false, false)]
    [InlineData(1, 0, false, true)]
    [InlineData(-1, 0, false, true)]
    [InlineData(0, 1, false, true)]
    public void StepsAreHeardWhenFeetLand(float forward, float right, bool sprint, bool crouched)
    {
        var m = Rifleman.Movement;
        const float dt = 1 / 60f;
        List<float> heard = [], landed = [];
        bool[] was = [true, true];
        float before = 0, turned = 0, t = 0;
        foreach (var pose in Going(_ => new() { Forward = forward, Right = right, Sprint = sprint, Stance = crouched ? Stance.Crouch : Stance.Stand }, 8))
        {
            t += dt;
            bool settled = t > 2;
            if (settled) turned += MathF.IEEERemainder(pose.Stride - before, MathF.Tau);
            if (settled && Steps.Landed(before, pose)) heard.Add(t);
            before = pose.Stride;
            for (int i = 0; i < 2; i++)
            {
                bool down = Hitbox.Foot(pose, m, i == 0 ? 1 : -1).Down;
                if (settled && down && !was[i]) landed.Add(t);
                was[i] = down;
            }
        }
        Assert.InRange(heard.Count, turned / MathF.PI - 1.1f, turned / MathF.PI + 1.1f);
        float late = landed.Average(l => heard.Min(h => MathF.Abs(h - l)));
        Assert.True(landed.Count > 10 && late < 0.07f, $"{late * 1000:0} ms off on average, {heard.Count} heard, {landed.Count} landed");
    }

    /// <summary>Standing still, the feet stay where they are while someone looks round a little, and follow when they turn away.</summary>
    [Fact]
    public void FeetStayUntilTheBodyTurnsAway()
    {
        var m = Rifleman.Movement;
        Vector3[] feet = [.. Going(t => new() { Yaw = t < 1 ? 0 : 0.35f }, 3).Select(p => Hitbox.Foot(p, m, 1).Ball)];
        Assert.True(feet.Max(f => Vector3.Distance(f, feet[0])) < 0.02f);
        var turned = Going(t => new() { Yaw = t < 1 ? 0 : 2 }, 5).Last();
        Assert.InRange(turned.Steps.Yaw, -0.9f, -0.5f);
        Assert.True(turned.Steps.Right.Length() < 0.1f && turned.Steps.Left.Length() < 0.1f, "feet end up under the body");
    }

    /// <summary>Turning a quarter round on the spot takes one step of each foot, the outside one first, and a sole on the ground does not swivel.</summary>
    [Theory, InlineData(1.57f, Stance.Stand), InlineData(-1.57f, Stance.Stand), InlineData(1.57f, Stance.Crouch), InlineData(-1.57f, Stance.Crouch)]
    public void AQuarterTurnIsTwoSteps(float yaw, Stance stance)
    {
        var lifts = new List<int>();
        bool[] up = [false, false];
        float[] faced = [0, 0];
        int n = 0;
        foreach (var p in Going(t => new() { Stance = stance, Yaw = t < 2 ? 0 : yaw * MathF.Min(1, (t - 2) * 2) }, 5))
        {
            for (int i = 0; i < 2; i++)
            {
                bool lifted = (i == 0 ? p.Steps.Right : p.Steps.Left).Y > 0.002f;
                float faces = p.Yaw + p.Steps.Yaw + (i == 0 ? p.Steps.RightTurn : p.Steps.LeftTurn);
                if (n > 120 && lifted && !up[i]) lifts.Add(i);
                if (n > 120 && !lifted && !up[i]) Assert.True(MathF.Abs(MathF.IEEERemainder(faces - faced[i], MathF.Tau)) < 0.03f, $"foot {i} swivels at step {n}");
                (up[i], faced[i]) = (lifted, faces);
            }
            n++;
        }
        Assert.Equal(yaw > 0 ? [0, 1] : [1, 0], lifts);
    }

    /// <summary>Whatever somebody does next, no part of them jumps: thighs do not flip over, hips do not snap to another lean and elbows do not change sides within a tick.</summary>
    [Fact]
    public void NoPartOfABodyJumps()
    {
        var m = Rifleman.Movement;
        string[] names = ["head", "chest", "stomach", "pelvis", "right shoulder", "right upper arm", "right forearm", "left shoulder", "left upper arm", "left forearm", "right thigh", "right shin", "right boot", "left thigh", "left shin", "left boot"];
        var worst = new (float By, string When)[16];
        for (int seed = 0; seed < 12; seed++)
        {
            var (r, world, s, arms, walker) = (new Random(seed), BoxWorld.Flat(), PlayerState.Spawn(default, m), Arms.Fresh(Rifleman), new Walker());
            const float dt = 1 / 60f;
            Command c = default;
            Vector3[] before = [], last = [];
            float next = 0;
            for (float t = 0; t < 60; t += dt)
            {
                if (t >= next)
                {
                    next = t + 0.25f + r.NextSingle() * 1.6f;
                    c = new() { Forward = r.Next(3) - 1, Right = r.Next(3) - 1, Sprint = r.NextSingle() < 0.3f, Aim = r.NextSingle() < 0.3f, Jump = r.NextSingle() < 0.1f, Reload = r.NextSingle() < 0.08f, Grenade = r.NextSingle() < 0.08f ? 1 : 0, Weapon = r.NextSingle() < 0.15f ? 1 + r.Next(2) : 0,
                        Stance = r.NextSingle() switch { < 0.55f => Stance.Stand, < 0.8f => Stance.Crouch, _ => Stance.Prone } };
                }
                Movement.Step(ref s, c, m, Rifleman.CarriedKg, world, dt);
                Arms.Step(ref arms, c, s, Rifleman, world, dt);
                var pose = Pose.Of(s, arms, 0, 0);
                walker.Step(ref pose, s.Wish, m, dt);
                var now = Hitbox.Parts(pose with { Position = default }, m).Select(part => part.Centre).ToArray();
                if (before.Length > 0 && t > 1)
                    for (int i = 0; i < 16; i++)
                        if ((now[i] - 2 * last[i] + before[i]).Length() is var by && by > worst[i].By) worst[i] = (by, $"{names[i]} by {by:0.00} m, seed {seed} at {t:0.00} s, to {c.Stance}, {s.Height:0.00} tall, reload {pose.Reload:0.00}, away {pose.Away:0.00}, throw {pose.Throw:0.00}");
                (before, last) = (last, now);
            }
        }
        // Hips, back and head keep steadier than limbs. Boots are left out: they really are that quick.
        for (int i = 0; i < 16; i++) if (i is not (12 or 15)) Assert.True(worst[i].By < (i < 4 ? 0.15f : 0.26f), worst[i].When);
    }

    /// <summary>A wrist bends about 85 degrees and no further: the hand on a rifle's grip carries on from the forearm.</summary>
    [Fact]
    public void WristsAreNotBentTooFar()
    {
        var m = Rifleman.Movement;
        foreach (float height in new[] { m.StandHeight, m.CrouchHeight, m.ProneHeight })
            foreach (bool sidearm in new[] { false, true })
                foreach (float pitch in new[] { 0.6f, 0, -0.6f })
                    Bends(new Pose { Height = height, Aim = 1, Grounded = true, Sidearm = sidearm, Pitch = pitch });
        foreach (bool sidearm in new[] { false, true })
            for (float stride = 0; stride < MathF.Tau; stride += 0.3f)
                Bends(new Pose { Height = m.StandHeight, Lowered = 1, Grounded = true, Sidearm = sidearm, Stride = stride, Velocity = new(0, 0, -6) });

        void Bends(Pose pose)
        {
            var (parts, hands) = (Hitbox.Parts(pose, m), Hitbox.Hands(pose, m));
            foreach (var (part, fingers, hand, side) in new[] { (6, new Vector3(-0.05f, -0.12f, -1), hands.Right.Turn, "right"), (9, new Vector3(0.62f, 0.1f, -0.8f), hands.Left.Turn, "left") })
            {
                float bend = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(-Vector3.UnitY, parts[part].Turn), Vector3.Transform(Vector3.Normalize(fingers), hand)), -1, 1)) * 180 / MathF.PI;
                Assert.True(bend < 86, $"{side} wrist {bend:0} degrees at {pose.Height:0.00} m, sidearm {pose.Sidearm}, pitch {pose.Pitch}, lowered {pose.Lowered}, stride {pose.Stride}");
            }
        }
    }

    /// <summary>Kneeling just after turning to aim somewhere else, a knee goes down more or less forward. It does not fly out behind and come round.</summary>
    [Theory, InlineData(-1.5f), InlineData(0f), InlineData(0.8f), InlineData(1.2f), InlineData(1.5f)]
    public void KneelingAfterATurnDropsTheKnee(float turn)
    {
        var m = Rifleman.Movement;
        for (float wait = -0.2f; wait < 0.25f; wait += 0.1f)
        {
            float sinks = 2 + MathF.Abs(turn) / 4 + wait;
            float Yaw(float t) => MathF.CopySign(MathF.Min(MathF.Abs(turn), MathF.Max(0, t - 2) * 4), turn);
            int i = 0;
            foreach (var p in Going(t => new() { Aim = true, Yaw = Yaw(t), Stance = t > sinks ? Stance.Crouch : Stance.Stand }, 4))
            {
                // The first moments have legs that are still straight.
                if (++i / 60f < sinks + 0.14f) continue;
                var parts = Hitbox.Parts(p, m);
                var aim = new Vector3(-MathF.Sin(p.Yaw), 0, -MathF.Cos(p.Yaw));
                foreach (int thigh in new[] { 10, 13 })
                {
                    var way = Vector3.Transform(-Vector3.UnitY, parts[thigh].Turn) with { Y = 0 };
                    if (way.Length() < 0.45f) continue;
                    float off = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(way), aim), -1, 1)) * 180 / MathF.PI;
                    Assert.True(off < 108, $"{off:0} degrees off the aim, {i / 60f - sinks:0.00} s into it, {wait:0.0} s after a turn");
                }
            }
        }
    }

    /// <summary>A throw comes from the ground up: a step back, a stride ahead, and then hips, chest and hand one after another, with the hand over the top as the grenade leaves it. Both boots end up where they were.</summary>
    [Fact]
    public void AThrowTakesTheWholeBody()
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new(), 2).Last();
        var start = Hitbox.Parts(still, m);
        static float Left(Quaternion turn) { var f = Vector3.Transform(-Vector3.UnitZ, turn); return MathF.Atan2(-f.X, -f.Z); }
        Pose At(float t, float away = 1) => still with { Throw = t, Away = away };
        var held = Hitbox.Parts(At(0.5f), m);
        Assert.True(held[1].Centre.Z - start[1].Centre.Z > 0.1f, $"winding up, the chest goes back {held[1].Centre.Z - start[1].Centre.Z:0.00} m");
        Assert.True(held[12].Centre.Z - start[12].Centre.Z > 0.12f, $"the right boot steps back {held[12].Centre.Z - start[12].Centre.Z:0.00} m");
        Assert.True(start[15].Centre.Z - held[15].Centre.Z > 0.12f, $"the left boot strides out {start[15].Centre.Z - held[15].Centre.Z:0.00} m");
        Assert.True(Left(held[1].Turn) < -1.1f, $"the chest turns to {Left(held[1].Turn):0.00}");

        // Each passes half way after the one before it.
        float Half(Func<Pose, float> what)
        {
            float from = what(At(0.5f)), to = what(At(0.8f));
            for (float t = 0.5f; t < 0.8f; t += 0.002f) if (MathF.Abs(what(At(t)) - from) > MathF.Abs(to - from) / 2) return t;
            return 1;
        }
        float hips = Half(p => Left(Hitbox.Parts(p, m)[3].Turn)), chest = Half(p => Left(Hitbox.Parts(p, m)[1].Turn)), hand = Half(p => Hitbox.Parts(p, m)[1] is var c ? Vector3.Transform(Hitbox.Hands(p, m).Right.Palm - c.Centre, Quaternion.Conjugate(c.Turn)).Z : 0);
        Assert.True(hips + 0.01f < chest && chest < hand, $"hips at {hips:0.00}, chest at {chest:0.00}, hand at {hand:0.00}");

        var (palm, head) = (Hitbox.Hands(At(Hitbox.LetsGo), m).Right.Palm, Hitbox.Parts(At(Hitbox.LetsGo), m)[0].Centre);
        Assert.True(palm.Y > head.Y + 0.1f && palm.Z < head.Z, $"it leaves the hand {palm.Y - head.Y:0.00} m above the head and {head.Z - palm.Z:0.00} m ahead of it");

        var after = Hitbox.Parts(At(0.95f), m);
        Assert.True(start[1].Centre.Z - after[1].Centre.Z > 0.15f, $"the chest follows through {start[1].Centre.Z - after[1].Centre.Z:0.00} m");
        Assert.True(held[12].Centre.Z - after[12].Centre.Z > 0.3f, $"the right boot comes through {held[12].Centre.Z - after[12].Centre.Z:0.00} m");
        var done = Hitbox.Parts(At(1, 0), m);
        foreach (int boot in new[] { 12, 15 }) Assert.True(Vector3.Distance(done[boot].Centre, start[boot].Centre) < 0.02f, $"boot {boot} ends {Vector3.Distance(done[boot].Centre, start[boot].Centre):0.00} m away");
    }

    /// <summary>A toss goes back past the hip and through from below, never over the shoulder, from a right boot that stays where it is. Other players are told which of the two it is.</summary>
    [Fact]
    public void ATossComesFromBelow()
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new(), 2).Last();
        var boot = Hitbox.Parts(still, m)[12].Centre;
        float back = 0;
        for (float t = 0.01f; t <= 1; t += 0.01f)
        {
            var p = still with { Throw = t, Away = 1, Toss = 1, Grenade = 1 };
            var (palm, neck) = (Hitbox.Hands(p, m).Right.Palm, Hitbox.Parts(p, m)[1].Centre.Y + 0.25f);
            Assert.True(palm.Y < neck + 0.03f, $"the hand is {palm.Y - neck:0.00} m above the shoulders at {t:0.00}");
            if (t <= 0.5f) back = MathF.Max(back, palm.Z);
            Assert.True(Vector3.Distance(Hitbox.Parts(p, m)[12].Centre with { Y = 0 }, boot with { Y = 0 }) < 0.06f, $"the right boot moves at {t:0.00}");
        }
        Assert.True(back > 0.3f, $"the hand goes back {back:0.00} m");
        Assert.True(Hitbox.Hands(still with { Throw = Hitbox.LetsGo, Away = 1, Toss = 1 }, m).Right.Palm.Z < -0.4f);

        // Aim is held for it, up to when the grenade goes.
        foreach (bool aim in new[] { false, true })
        {
            var (arms, p) = (Arms.Fresh(Rifleman), PlayerState.Spawn(default, m));
            for (float t = 0; t < 1.2f; t += 1 / 60f) Arms.Step(ref arms, new Command { Grenade = t < 0.8f ? 1 : 0, Aim = aim && t < 0.9f }, p, Rifleman, BoxWorld.Flat(), 1 / 60f);
            var w = new LiteNetLib.Utils.NetDataWriter();
            Resurgency.Net.Protocol.Put(w, Pose.Of(p, arms, 0, 0) with { Throw = 0.8f });
            Assert.Equal(aim ? 1 : 0, Resurgency.Net.Protocol.GetPose(new LiteNetLib.Utils.NetDataReader(w.CopyData())).Toss, 2);
        }
    }

    /// <summary>Setting off, the foot behind comes along at once: with both of them left standing, the body would run away from its own legs.</summary>
    [Fact]
    public void SettingOffTheBackFootComesAlong()
    {
        var m = Rifleman.Movement;
        foreach (bool sprint in new[] { false, true })
        {
            var poses = Going(t => new() { Forward = t > 2 ? 1 : 0, Sprint = sprint }, 2.38f).ToArray();
            // How far ahead of the hips the right boot is, which starts out behind them.
            float Ahead(Pose p) { var parts = Hitbox.Parts(p, m); return parts[3].Centre.Z - parts[12].Centre.Z; }
            Assert.True(Ahead(poses[110]) < -0.1f);
            float reached = poses.Skip(120).Max(Ahead);
            Assert.True(reached > 0.15f, $"within 0.38 s the back foot only got {reached:0.00} m ahead, sprint {sprint}");
        }
        // Whichever way they go, the hips never get far ahead of both feet.
        foreach (var (forward, right, aim, stance) in new[] { (1, -1, false, Stance.Stand), (1, 1, false, Stance.Stand), (-1, 0, false, Stance.Stand), (-1, 0, true, Stance.Stand), (-1, 0, false, Stance.Crouch), (0, 1, false, Stance.Crouch) })
            // From a fresh stance, and from having just stopped after a run ahead to the left.
            foreach (bool ran in new[] { false, true })
            foreach (var p in Going(t => t < 0.9f && ran ? new() { Forward = 1, Right = -1, Stance = stance } : new() { Forward = t > 2 ? forward : 0, Right = t > 2 ? right : 0, Aim = aim, Stance = stance }, 2.9f).Skip(122))
            {
                var parts = Hitbox.Parts(p, m);
                var way = Vector3.Normalize(new(right, 0, -forward));
                float behind = MathF.Min(Vector3.Dot(parts[3].Centre - parts[12].Centre, way), Vector3.Dot(parts[3].Centre - parts[15].Centre, way));
                Assert.True(behind < 0.24f, $"both feet trail by {behind:0.00} m, going {forward} ahead and {right} to the right, aiming {aim}, {stance}, after a run {ran}");
            }
    }

    /// <summary>Whoever stops after a run ahead to the left does not stand there with both boots on one spot until the hips have turned: the foot that is worst off steps first.</summary>
    [Fact]
    public void StoppingTheFeetDoNotStayTogether()
    {
        var m = Rifleman.Movement;
        float together = 0;
        for (int phase = 0; phase < 12; phase++)
        {
            float at = 2 + phase * 0.06f;
            foreach (var p in Going(t => t < at ? new() { Forward = 1, Right = -1 } : new(), at + 1.5f).Skip((int)(at * 60)))
            {
                var parts = Hitbox.Parts(p, m);
                var apart = parts[12].Centre - parts[15].Centre;
                if (MathF.Abs(apart.Y) < 0.1f && (apart with { Y = 0 }).Length() < 0.15f) together += 1 / 60f / 12;
            }
        }
        Assert.True(together < 0.12f, $"the boots are in each other for {together:0.00} s");
    }

    /// <summary>However far the arms go round in a throw or in a change of weapons, neither sleeve nor hand spins about itself on the way: taking hold, winding up, letting go and coming back to the rifle. A pistol is drawn and put away in a fifth of a second, so that is a little quicker.</summary>
    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void ArmsDoNotFlip(int how)
    {
        var (m, world) = (Rifleman.Movement, BoxWorld.Flat());
        foreach (string what in new[] { "throw", "toss", "change" })
        {
            var (s, arms, walker) = (PlayerState.Spawn(default, m), Arms.Fresh(Rifleman), new Walker());
            (Part[] Parts, (Vector3 Palm, Quaternion Turn)[] Hands)? was = null;
            for (float t = 0; t < 4.5f; t += 1 / 60f)
            {
                var c = new Command { Stance = how == 3 ? Stance.Prone : how == 2 ? Stance.Crouch : Stance.Stand, Forward = how == 1 ? 1 : 0, Grenade = what != "change" && t is > 2 and < 2.1f ? 1 : 0, Aim = what == "toss" && t is > 2 and < 2.7f, Weapon = what == "change" && t is > 2 and < 3.5f ? 2 : 1 };
                Movement.Step(ref s, c, m, 12, world, 1 / 60f);
                Arms.Step(ref arms, c, s, Rifleman, world, 1 / 60f);
                var p = Pose.Of(s, arms, 0, 0);
                walker.Step(ref p, s.Wish, m, 1 / 60f);
                var (right, left) = Hitbox.Hands(p, m);
                var now = (Parts: Hitbox.Parts(p, m).ToArray(), Hands: new[] { right, left });
                if (was is { } old && t > 1.9f)
                {
                    foreach (int i in new[] { 5, 6, 8, 9 })
                    {
                        // Only the part of the turn that is about the bone.
                        var turn = now.Parts[i].Turn * Quaternion.Conjugate(old.Parts[i].Turn);
                        float roll = MathF.Abs(2 * MathF.Atan2(Vector3.Dot(new(turn.X, turn.Y, turn.Z), Vector3.Transform(Vector3.UnitY, now.Parts[i].Turn)), turn.W));
                        roll = MathF.Min(roll, MathF.Tau - roll) * 180 / MathF.PI;
                        Assert.True(roll < (what == "change" ? 45 : 38), $"part {i} spins {roll:0} degrees in a tick at {t:0.00} s, {what}");
                    }
                    for (int i = 0; i < 2; i++)
                    {
                        float turned = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(now.Hands[i].Turn, old.Hands[i].Turn)))) * 180 / MathF.PI;
                        Assert.True(turned < (what == "change" ? 55 : 45), $"hand {i} turns {turned:0} degrees in a tick at {t:0.00} s, {what}");
                    }
                }
                was = now;
            }
        }
    }

    /// <summary>Changing a magazine is not done with one forearm: the shoulders go with the hand that fetches it, smoothly and on still boots.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void AReloadTakesTheWholeBody(bool sidearm)
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new(), 2).Last() with { Sidearm = sidearm };
        var before = Hitbox.Parts(still, m);
        var hand = Hitbox.Hands(still, m).Left.Palm;
        float turned = 0;
        for (float t = 1 / 120f; t <= 1; t += 1 / 120f)
        {
            var p = still with { Reload = MathF.Min(t, 1) };
            var parts = Hitbox.Parts(p, m);
            turned = MathF.Max(turned, 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(parts[1].Turn, before[1].Turn)), 0, 1)));
            foreach (int boot in new[] { 12, 15 }) Assert.True(Vector3.Distance(parts[boot].Centre, before[boot].Centre) < 0.03f, $"boot {boot} moves {Vector3.Distance(parts[boot].Centre, before[boot].Centre):0.00} m");
            var palm = Hitbox.Hands(p, m).Left.Palm;
            Assert.True(Vector3.Distance(palm, hand) < 0.06f, $"the left hand jumps {Vector3.Distance(palm, hand):0.00} m at {t:0.00}");
            hand = palm;
        }
        Assert.True(turned > 0.15f, $"the chest turns {turned:0.00}");
    }

    /// <summary>The shoulder goes down and back with the hand that reaches for the holster, and is there whichever weapon is counted as the one in hand.</summary>
    [Fact]
    public void ChangingWeaponsTakesTheShoulderAlong()
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new(), 2).Last();
        var (held, away, other) = (Hitbox.Parts(still, m), Hitbox.Parts(still with { Away = 1 }, m), Hitbox.Parts(still with { Away = 1, Sidearm = true }, m));
        Vector3 Shoulder(Part[] parts) => parts[4].Centre + Vector3.Transform(new(0, parts[4].Half.Y, 0), parts[4].Turn);
        var moved = Shoulder(away) - Shoulder(held);
        Assert.True(moved.Y < -0.03f && moved.Z > 0.01f, $"shoulder moves {moved}");
        Assert.True(Vector3.Distance(away[1].Centre, other[1].Centre) < 0.01f);
    }

    /// <summary>Coming down, the body goes on onto bent knees for a moment after the boots have stopped, and is back up within a second.</summary>
    [Fact]
    public void KneesTakeALanding()
    {
        var m = Rifleman.Movement;
        var all = Going(t => new() { Jump = t is > 1 and < 1.05f }, 3.5f).ToList();
        int lands = all.FindLastIndex(p => !p.Grounded) + 1;
        float Chest(Pose p) => Hitbox.Parts(p, m)[1].Centre.Y - p.Position.Y;
        float stands = Chest(all[50]), lowest = all.Skip(lands).Min(Chest);
        Assert.True(stands - lowest is > 0.12f and < 0.35f, $"sinks {stands - lowest:0.00} m");
        Assert.True(stands - Chest(all[lands + 60]) < 0.03f, $"still {stands - Chest(all[lands + 60]):0.00} m down after a second");
        foreach (var p in all.Skip(lands + 6).Take(20))
            foreach (int boot in new[] { 12, 15 }) Assert.True(Hitbox.Parts(p, m)[boot].Centre.Y - p.Position.Y < 0.13f);
    }

    /// <summary>Lying down, people roll up onto one arm to throw with the other one, and onto the other side to fetch a magazine.</summary>
    [Fact]
    public void LyingDownTheyRollOntoOneArm()
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new() { Stance = Stance.Prone }, 3).Last();
        // How much higher the right shoulder is than the left.
        float Rolled(Pose p) => (Vector3.Transform(Vector3.UnitX, Hitbox.Parts(p, m)[1].Turn)).Y;
        float flat = Rolled(still);
        Assert.True(Rolled(still with { Throw = 0.5f, Away = 1 }) - flat > 0.3f);
        Assert.True(Rolled(still with { Reload = 0.36f }) - flat < -0.15f);
        // The hips and the upper leg go along, over a left hand that stays flat on the ground, and the body lands on its chest again.
        var (before, wound) = (Hitbox.Parts(still, m), Hitbox.Parts(still with { Throw = 0.5f, Away = 1 }, m));
        Assert.True(Vector3.Transform(Vector3.UnitX, wound[3].Turn).Y - Vector3.Transform(Vector3.UnitX, before[3].Turn).Y > 0.25f);
        Assert.True(wound[10].Centre.Z < before[10].Centre.Z - 0.03f && wound[12].Centre.Z < before[12].Centre.Z - 0.15f, "the right knee does not come up");
        Assert.InRange(wound[0].Centre.Y - before[0].Centre.Y, 0.05f, 0.14f);
        var planted = Hitbox.Hands(still with { Throw = 0.5f, Away = 1 }, m).Left.Palm;
        for (float t = 0.5f; t <= 1; t += 0.02f)
        {
            var palm = Hitbox.Hands(still with { Throw = t, Away = 1 }, m).Left.Palm;
            Assert.True(Vector3.Distance(palm, planted) < 0.06f && palm.Y < 0.12f, $"the left hand is at {palm}, and was at {planted}, at {t:0.00}");
        }
        // With no rifle to hold, the shoulders lie square to begin with.
        float lands = Rolled(still with { Throw = 0.9f, Away = 1 }) - Rolled(still with { Away = 1 });
        Assert.True(MathF.Abs(lands) < 0.35f, $"it ends up rolled by {lands:0.00}");
    }

    /// <summary>Everything the legs and back remember reaches the other players: one that stays behind is a movement nobody else sees, and a body that is hit where it is not.</summary>
    [Fact]
    public void AllThatABodyRemembersIsSent()
    {
        foreach (var field in typeof(Steps).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
        {
            object steps = new Steps();
            field.SetValue(steps, field.FieldType == typeof(Vector3) ? new Vector3(0.2f) : field.FieldType == typeof(Vector2) ? new Vector2(0.2f) : 0.2f + (field.Name is "First" or "Second" or "Third" ? 3 : 0));
            var w = new LiteNetLib.Utils.NetDataWriter();
            Resurgency.Net.Protocol.Put(w, new Pose { Height = 1.75f, Steps = (Steps)steps });
            object back = Resurgency.Net.Protocol.GetPose(new LiteNetLib.Utils.NetDataReader(w.CopyData())).Steps;
            float Off(object a, object b) => a switch { Vector3 v => Vector3.Distance(v, (Vector3)b), Vector2 v => Vector2.Distance(v, (Vector2)b), _ => MathF.Abs((float)a - (float)b) };
            Assert.True(Off(field.GetValue(steps)!, field.GetValue(back)!) < 0.08f, $"{field.Name} is not sent: {field.GetValue(back)} instead of {field.GetValue(steps)}");
        }
    }

    /// <summary>With nothing going on, people look about and stand on one leg and then the other, slowly and on boots that stay put. Aiming, they hold still.</summary>
    [Fact]
    public void PeopleStandingAboutAreNotStatues()
    {
        var m = Rifleman.Movement;
        var stands = Going(_ => new(), 3).Last();
        (float Hips, float Looks, float Boots, float Fastest) Over(Pose pose)
        {
            var (hips, looks, boots, fastest) = (new List<float>(), new List<float>(), 0f, 0f);
            Part[]? first = null, last = null;
            for (float t = 0; t < 40; t += 1 / 60f)
            {
                var parts = Hitbox.Parts(pose with { Breath = 1 + t * 1.6f }, m);
                hips.Add(parts[3].Centre.X);
                var way = Vector3.Transform(-Vector3.UnitZ, parts[0].Turn);
                looks.Add(MathF.Atan2(way.X, -way.Z));
                first ??= parts;
                foreach (int boot in new[] { 12, 15 }) boots = MathF.Max(boots, Vector3.Distance(parts[boot].Centre, first[boot].Centre));
                if (last is not null) for (int i = 0; i < 16; i++) fastest = MathF.Max(fastest, Vector3.Distance(parts[i].Centre, last[i].Centre) * 60);
                last = parts;
            }
            return (hips.Max() - hips.Min(), looks.Max() - looks.Min(), boots, fastest);
        }
        var idle = Over(stands with { Ease = 1 });
        Assert.InRange(idle.Hips, 0.05f, 0.2f);
        Assert.InRange(idle.Looks, 0.6f, 2);
        Assert.True(idle.Boots < 0.01f, $"boots move {idle.Boots:0.000} m");
        Assert.True(idle.Fastest < 0.25f, $"{idle.Fastest:0.00} m/s");
        // Lying down there is only the head to turn, and the boots lie still as well.
        var lies = Going(_ => new() { Stance = Stance.Prone }, 3).Last();
        var down = Over(lies with { Ease = 1 });
        Assert.InRange(down.Looks, 0.4f, 1.4f);
        Assert.True(down.Boots < 0.01f && down.Fastest < 0.25f, $"lying: boots move {down.Boots:0.000} m, {down.Fastest:0.00} m/s");
        Assert.True(Over(lies with { Aim = 1 }).Looks < 0.1f);
        var aims = Over(stands with { Aim = 1 });
        Assert.True(aims.Hips < 0.06f && aims.Looks < 0.1f, $"aiming: hips {aims.Hips:0.000} m, head {aims.Looks:0.00}");
    }

    /// <summary>A round close by has people tuck their heads in, with both hands still on the weapon and both feet where they were.</summary>
    [Theory, InlineData(Stance.Stand, false), InlineData(Stance.Stand, true), InlineData(Stance.Crouch, true), InlineData(Stance.Prone, false)]
    public void ARoundCloseByHasPeopleDuck(Stance stance, bool aim)
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new() { Stance = stance, Aim = aim }, 3).Last();
        var ducks = still with { Duck = 1, Give = new(0, -0.085f, 0) };
        var (before, after) = (Hitbox.Parts(still, m), Hitbox.Parts(ducks, m));
        Assert.InRange(before[0].Centre.Y - after[0].Centre.Y, 0.03f, 0.2f);
        foreach (int boot in new[] { 12, 15 }) Assert.True(Vector3.Distance(before[boot].Centre, after[boot].Centre) < 0.03f);
        var (gun, turn) = Hitbox.Weapon(still, m);
        var (gun2, turn2) = Hitbox.Weapon(ducks, m);
        float Off(Vector3 a, Vector3 b) => Vector3.Distance(Vector3.Transform(a - gun, Quaternion.Conjugate(turn)), Vector3.Transform(b - gun2, Quaternion.Conjugate(turn2)));
        Assert.True(Off(Hitbox.Hands(still, m).Right.Palm, Hitbox.Hands(ducks, m).Right.Palm) < 0.02f);
        Assert.True(Off(Hitbox.Hands(still, m).Left.Palm, Hitbox.Hands(ducks, m).Left.Palm) < 0.02f);
    }

    /// <summary>After a throw, the body comes back up while the weapon does. It does not snap upright the moment the grenade is gone.</summary>
    [Theory, InlineData(Stance.Stand), InlineData(Stance.Crouch)]
    public void AThrowerComesBackUpSlowly(Stance stance)
    {
        var m = Rifleman.Movement;
        foreach (int then in new[] { 0, 2 })
        {
            var (s, world, arms, walker) = (PlayerState.Spawn(default, m), BoxWorld.Flat(), Arms.Fresh(Rifleman), new Walker());
            const float dt = 1 / 60f;
            Quaternion? last = null;
            float most = 0;
            bool threw = false;
            for (float t = 0; t < 5; t += dt)
            {
                // Straight after the throw, some want the other weapon.
                var c = new Command { Stance = stance, Grenade = t > 2 && t < 2.8f ? 1 : 0, Weapon = threw && t > 3.2f && t < 3.3f ? then : 0 };
                Movement.Step(ref s, c, m, Rifleman.CarriedKg, world, dt);
                Arms.Step(ref arms, c, s, Rifleman, world, dt);
                var p = Pose.Of(s, arms, 0, 0);
                walker.Step(ref p, s.Wish, m, dt);
                // From where the swing has run out.
                threw |= p.Throw > 0.88f;
                var chest = Hitbox.Parts(p, m)[1].Turn;
                if (threw && last is { } was) most = MathF.Max(most, 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(was, chest)))) * 180 / MathF.PI);
                last = chest;
            }
            Assert.True(threw);
            Assert.True(most < 4, $"{most:0.0} degrees in a tick, weapon {then}");
        }
    }

    /// <summary>Lying down, somebody who looks up arches their back. The neck alone cannot do it: it is bent back already.</summary>
    [Theory, InlineData(0.4f), InlineData(0.9f), InlineData(1.5f)]
    public void LookingUpLyingDownTakesTheBack(float pitch)
    {
        var m = Rifleman.Movement;
        var p = Going(_ => new() { Stance = Stance.Prone, Aim = true }, 3).Last() with { Pitch = pitch };
        var parts = Hitbox.Parts(p, m);
        float neck = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(parts[0].Turn, parts[1].Turn)))) * 180 / MathF.PI;
        Assert.True(neck < 80, $"{neck:0} degrees");
    }

    /// <summary>Getting up in the middle of a turn, the hips come along, and no knee points far off to the side.</summary>
    [Theory, InlineData(-1.5f), InlineData(0.8f), InlineData(1.2f), InlineData(1.5f)]
    public void GettingUpInATurnTakesTheHipsAlong(float turn)
    {
        var m = Rifleman.Movement;
        for (float wait = -0.3f; wait < 0.25f; wait += 0.1f)
        {
            float rises = 2 + MathF.Abs(turn) / 4 + wait;
            float Yaw(float t) => MathF.CopySign(MathF.Min(MathF.Abs(turn), MathF.Max(0, t - 2) * 4), turn);
            int i = 0;
            foreach (var p in Going(t => new() { Aim = true, Yaw = Yaw(t), Stance = t > rises ? Stance.Stand : Stance.Crouch }, 4))
            {
                if (++i / 60f < rises) continue;
                var parts = Hitbox.Parts(p, m);
                var aim = new Vector3(-MathF.Sin(p.Yaw), 0, -MathF.Cos(p.Yaw));
                foreach (int thigh in new[] { 10, 13 })
                {
                    var way = Vector3.Transform(-Vector3.UnitY, parts[thigh].Turn) with { Y = 0 };
                    if (way.Length() < 0.45f) continue;
                    float off = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(way), aim), -1, 1)) * 180 / MathF.PI;
                    Assert.True(off < 108, $"{off:0} degrees off the aim, {i / 60f - rises:0.00} s into it, {wait:0.0} s after a turn");
                }
            }
        }
    }

    /// <summary>A weapon that kicks or is knocked aside takes both hands along. It does not slide through them.</summary>
    [Theory, InlineData(0.12f, 0f, 0.06f), InlineData(-0.3f, 0.3f, 0f)]
    public void HandsGoWithAWeaponThatKicks(float up, float aside, float back)
    {
        var m = Rifleman.Movement;
        var still = Going(_ => new() { Aim = true }, 2).Last();
        (Vector3 Right, Vector3 Left) Grips(Pose p)
        {
            var (at, turn) = Hitbox.Weapon(p, m);
            var (right, left) = Hitbox.Hands(p, m);
            return (Vector3.Transform(right.Palm - at, Quaternion.Conjugate(turn)), Vector3.Transform(left.Palm - at, Quaternion.Conjugate(turn)));
        }
        var jolted = still with { Jolt = new(up, aside, back) };
        var (before, after) = (Grips(still), Grips(jolted));
        Assert.True(Vector3.Distance(Hitbox.Hands(still, m).Right.Palm, Hitbox.Hands(jolted, m).Right.Palm) > 0.02f);
        Assert.True(Vector3.Distance(before.Right, after.Right) < 0.01f, $"right {Vector3.Distance(before.Right, after.Right):0.000}");
        Assert.True(Vector3.Distance(before.Left, after.Left) < 0.02f, $"left {Vector3.Distance(before.Left, after.Left):0.000}");
    }

    /// <summary>An ankle folds about 35 degrees from square. Past that the heel comes up, however low somebody walks.</summary>
    [Theory, InlineData(Stance.Stand, false), InlineData(Stance.Stand, true), InlineData(Stance.Crouch, false)]
    public void AnklesAreNotFoldedFlat(Stance stance, bool sprint)
    {
        var m = Rifleman.Movement;
        foreach (var (forward, right) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1) })
            foreach (var p in Going(t => new() { Forward = t < 3 ? forward : -forward, Right = t < 3 ? right : -right, Sprint = sprint, Stance = stance }, 6).Skip(60))
            {
                var parts = Hitbox.Parts(p, m);
                foreach (int shin in new[] { 11, 14 })
                {
                    float left = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, parts[shin].Turn), Vector3.Transform(-Vector3.UnitZ, parts[shin + 1].Turn)), -1, 1)) * 180 / MathF.PI;
                    Assert.True(left > 50, $"{left:0} degrees between shin and foot, going {forward} {right}, {p.Height:0.00} tall");
                }
            }
    }

    /// <summary>Somebody who keeps changing direction at a run puts their boots down and leaves them there, without floating along instead.</summary>
    [Fact]
    public void BootsDoNotSlideWhenChangingDirection()
    {
        var m = Rifleman.Movement;
        const float dt = 1 / 60f;
        float slid = 0, stood = 0;
        int air = 0, all = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var (r, world, s, arms, walker) = (new Random(seed), BoxWorld.Flat(), PlayerState.Spawn(default, m), Arms.Fresh(Rifleman), new Walker());
            Command c = default;
            var ball = new Vector3[2];
            bool[] was = [false, false];
            float next = 0;
            for (float t = 0; t < 60; t += dt)
            {
                if (t >= next) (next, c) = (t + 0.4f + r.NextSingle(), new() { Forward = r.Next(3) - 1, Right = r.Next(3) - 1 });
                Movement.Step(ref s, c, m, Rifleman.CarriedKg, world, dt);
                Arms.Step(ref arms, c, s, Rifleman, world, dt);
                var pose = Pose.Of(s, arms, 0, 0);
                walker.Step(ref pose, s.Wish, m, dt);
                if (t < 1 || s.Velocity.Length() < 2.4f) { was[0] = was[1] = false; continue; }
                var parts = Hitbox.Parts(pose, m);
                float lowest = 9;
                for (int i = 0; i < 2; i++)
                {
                    var boot = parts[12 + 3 * i];
                    var at = boot.Centre + Vector3.Transform(new(0, -0.045f, -0.065f), boot.Turn);
                    bool down = Hitbox.Foot(pose, m, i == 0 ? 1 : -1).Down;
                    lowest = MathF.Min(lowest, at.Y);
                    if (down && was[i])
                    {
                        float by = ((at - ball[i]) with { Y = 0 }).Length();
                        stood += dt;
                        if (by > 0.3f * dt && at.Y < 0.02f) slid += by;
                    }
                    (ball[i], was[i]) = (at, down);
                }
                all++;
                if (lowest > 0.03f) air++;
            }
        }
        Assert.True(slid / stood < 0.2f, $"{slid / stood:0.000} m of sliding for each second a boot is down");
        Assert.True(air < 0.4f * all, $"both boots up {(float)air / all:0.000} of the time");
    }

    /// <summary>Legs are long enough for their steps: boots on the ground, as drawn, are not pulled along, and feet come down under a bent knee instead of far ahead.</summary>
    [Theory, InlineData(1, 0, false, Stance.Stand), InlineData(1, 0, true, Stance.Stand), InlineData(-1, 0, false, Stance.Stand), InlineData(0, 1, false, Stance.Stand), InlineData(1, 0, false, Stance.Crouch)]
    public void BootsStayWhereTheyComeDown(float forward, float right, bool sprint, Stance stance)
    {
        var m = Rifleman.Movement;
        var boots = new Vector3[2];
        bool[] was = [false, false];
        int n = 0, slid = 0, stood = 0;
        var ahead = new List<float>();
        foreach (var p in Going(_ => new() { Forward = forward, Right = right, Sprint = sprint, Stance = stance }, 8))
        {
            var parts = Hitbox.Parts(p, m);
            var way = Vector3.Normalize(p.Velocity with { Y = 0 } + new Vector3(0, 0, -1e-4f));
            for (int i = 0; i < 2; i++)
            {
                var boot = parts[12 + 3 * i];
                var ball = boot.Centre + Vector3.Transform(new(0, -0.045f, -0.065f), boot.Turn);
                bool down = Hitbox.Foot(p, m, i == 0 ? 1 : -1).Down;
                if (n > 180 && down && was[i]) { stood++; if (((ball - boots[i]) with { Y = 0 }).Length() * 60 > 0.3f) slid++; }
                // Bent low, the hips are out behind and the weight is under the belly.
                if (n > 180 && down && !was[i]) ahead.Add(Vector3.Dot(boot.Centre - (stance == Stance.Crouch ? parts[2] : parts[3]).Centre, way));
                (boots[i], was[i]) = (ball, down);
            }
            n++;
        }
        Assert.True(slid < stood * 0.12f, $"boots slide for {100 * slid / stood}% of the time they are down");
        Assert.True(ahead.Average() < 0.45f, $"feet come down {ahead.Average():0.00} m ahead of the hips");
    }

    /// <summary>A crawl has the weapon low across the arms. Aiming or a shot puts it back at the shoulder, and nothing sinks into the ground.</summary>
    [Fact]
    public void ACrawlCarriesTheWeaponAcrossTheArms()
    {
        var m = Rifleman.Movement;
        for (float stride = 0; stride < MathF.Tau; stride += 0.1f)
        {
            var crawl = new Pose { Height = m.ProneHeight, Grounded = true, Ease = 1, Stride = stride, Velocity = new(0, 0, -m.ProneSpeed) };
            var (at, turn) = Hitbox.Weapon(crawl, m);
            Assert.InRange(at.Y, 0.05f, m.ProneHeight - 0.15f);
            Assert.True(Vector3.Transform(-Vector3.UnitZ, turn).Z > -0.9f);
            foreach (var up in new[] { crawl with { Ease = 0 }, crawl with { Aim = 1 } })
                Assert.True(Vector3.Transform(-Vector3.UnitZ, Hitbox.Weapon(up, m).Turn).Z < -0.95f);
            Assert.All(Hitbox.Parts(crawl, m), part => Assert.True(part.Centre.Y > 0.03f));
        }
    }

    /// <summary>Lying down with the weapon up, both arms bend and stand on their elbows, and no wrist is folded over. Legs lie out behind.</summary>
    [Fact]
    public void ProneShootersRestOnTheirElbows()
    {
        var m = Rifleman.Movement;
        var p = new Pose { Height = m.ProneHeight, Grounded = true, Aim = 1 };
        var parts = Hitbox.Parts(p, m);
        Vector3 Along(int part) => Vector3.Transform(Vector3.UnitY, parts[part].Turn);
        float Between(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI;
        // The right hand points its fingers where the weapon points.
        Assert.InRange(Between(-Along(6), -Vector3.UnitZ), 0, 75);
        foreach (int upper in new[] { 5, 8 })
        {
            Assert.InRange(Between(Along(upper), Along(upper + 1)), 30, 125);
            Assert.InRange((parts[upper].Centre - Along(upper) * (parts[upper].Half.Y - 0.02f)).Y, 0.04f, 0.14f);
        }
        foreach (int thigh in new[] { 10, 13 }) Assert.InRange(Between(Along(thigh), Along(thigh + 1)), 0, 35);
    }

    /// <summary>Recorded soldiers keep their hips over their feet and their backs nearly straight. The view holds the head in place, so a back that leans shows as hips stuck out behind.</summary>
    [Theory, InlineData(0f, 0f, 0.09f), InlineData(0f, 1f, 0.06f), InlineData(-1f, 0f, 0.06f), InlineData(1f, 0f, 0.03f)]
    public void HipsStayOverTheFeetWithTheWeaponUp(float forward, float right, float most)
    {
        var m = Rifleman.Movement;
        Pose[] did = [.. Going(_ => new() { Forward = forward, Right = right, Aim = true }, 5)];
        float behind = did[120..].Average(p =>
        {
            var parts = Hitbox.Parts(p, m);
            Vector3 End(int part, int way) => parts[part].Centre + Vector3.Transform(new(0, way * (parts[part].Half.Y - 0.02f), 0), parts[part].Turn);
            return ((End(10, 1) + End(13, 1)) / 2 - (End(11, -1) + End(14, -1)) / 2).Z;
        });
        Assert.InRange(behind, -0.1f, most);
    }

    /// <summary>Each step lifts and drops the whole body, as it does recorded soldiers. Without that, people glide along on top of their legs. With too much of it they bound, which looks worse.</summary>
    [Theory, InlineData(1f, 0f, true, 0.03f), InlineData(-1f, 0f, true, 0.03f), InlineData(0f, 1f, true, 0.03f), InlineData(0f, -1f, true, 0.03f), InlineData(1f, 0f, false, 0.03f), InlineData(-1f, 0f, false, 0.03f)]
    public void BodiesRiseAndFallWithEachStep(float forward, float right, bool aim, float least)
    {
        var m = Rifleman.Movement;
        Pose[] did = [.. Going(_ => new() { Forward = forward, Right = right, Aim = aim }, 5)];
        float[] hips = [.. did[120..].Select(p => Hitbox.Parts(p, m)[3].Centre.Y - p.Position.Y)], heads = [.. did[120..].Select(p => Hitbox.Parts(p, m)[0].Centre.Y - p.Position.Y)];
        Assert.InRange(hips.Max() - hips.Min(), least, 0.06f);
        Assert.InRange(heads.Max() - heads.Min(), least * 0.8f, 0.055f);
    }

    /// <summary>A rifle is held close enough for both elbows to bend, aimed or not, as recorded soldiers hold theirs. A straight arm looks like a plank and drags its shoulder along.</summary>
    [Theory, InlineData(0f, false, false), InlineData(0f, true, false), InlineData(1f, false, false), InlineData(-1f, false, false), InlineData(1f, true, false), InlineData(1f, false, true), InlineData(0f, true, true)]
    public void BothElbowsBendRoundTheRifle(float forward, bool aim, bool low)
    {
        var m = Rifleman.Movement;
        foreach (var p in Going(_ => new() { Forward = forward, Aim = aim, Stance = low ? Stance.Crouch : Stance.Stand }, 4).Skip(120))
        {
            var parts = Hitbox.Parts(p, m);
            foreach (int upper in new[] { 5, 8 })
            {
                var (a, b) = (Vector3.Transform(Vector3.UnitY, parts[upper].Turn), Vector3.Transform(Vector3.UnitY, parts[upper + 1].Turn));
                Assert.InRange(180 - MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI, 40, 145);
            }
        }
    }

    /// <summary>Aimed up at a roof or down a stairwell, the rifle stays in front of the face with its butt by the shoulder.</summary>
    [Theory, InlineData(Stance.Stand), InlineData(Stance.Crouch), InlineData(Stance.Prone)]
    public void AnAimedRifleStaysInTheShoulder(Stance stance)
    {
        var m = Rifleman.Movement;
        var level = Going(_ => new() { Aim = true, Stance = stance }, 3).Last();
        float most = stance == Stance.Prone ? 0.5f : 1.3f;
        for (float pitch = -most; pitch <= most; pitch += 0.1f)
        {
            var p = level with { Pitch = pitch };
            var parts = Hitbox.Parts(p, m);
            var (gun, turn) = Hitbox.Weapon(p, m);
            var shoulder = parts[4].Centre + Vector3.Transform(new(0, parts[4].Half.Y - 0.02f, 0), parts[4].Turn);
            Assert.InRange(Vector3.Distance(gun + Vector3.Transform(new(0, -0.02f, 0.33f), turn), shoulder), 0, 0.3f);
            Assert.InRange(Vector3.Dot(gun - parts[0].Centre, Vector3.Transform(-Vector3.UnitZ, turn)), 0.15f, 0.5f);
        }
    }

    /// <summary>On stairs each foot goes to its own step, and the leg bends or stretches for it.</summary>
    [Theory, InlineData(0.18f, 0f), InlineData(0f, 0.18f), InlineData(-0.1f, 0f), InlineData(0.18f, -0.05f)]
    public void FeetGoToTheStepsUnderThem(float right, float left)
    {
        var m = Rifleman.Movement;
        var p = Going(_ => new(), 2).Last();
        var (level, stairs) = (Hitbox.Parts(p, m), Hitbox.Parts(p with { Treads = new(right, left) }, m));
        Assert.Equal(right, stairs[12].Centre.Y - level[12].Centre.Y, 0.03f);
        Assert.Equal(left, stairs[15].Centre.Y - level[15].Centre.Y, 0.03f);
    }

    /// <summary>Walking crouched, the trailing knee passes over the ground, not along it.</summary>
    [Theory, InlineData(1f, 0f), InlineData(-1f, 0f), InlineData(0f, 1f), InlineData(0f, -1f)]
    public void KneesStayClearOfTheGroundWalkingCrouched(float forward, float right)
    {
        var m = Rifleman.Movement;
        float lowest = Going(_ => new() { Forward = forward, Right = right, Stance = Stance.Crouch }, 4).Skip(120).Min(p =>
        {
            var parts = Hitbox.Parts(p, m);
            return new[] { 10, 13 }.Min(thigh => (parts[thigh].Centre - Vector3.Transform(new(0, parts[thigh].Half.Y - 0.02f, 0), parts[thigh].Turn)).Y - p.Position.Y);
        });
        Assert.InRange(lowest, 0.16f, 0.3f);
    }

    public static TheoryData<Command, Command> Changes => new()
    {
        { new() { Forward = 1 }, new() { Forward = -1 } }, { new() { Right = -1 }, new() { Right = 1 } }, { new() { Right = -1, Aim = true }, new() { Right = 1, Aim = true } },
        { new() { Forward = 1, Sprint = true }, new() { Stance = Stance.Crouch } }, { new() { Forward = 1, Sprint = true }, new() }, { new() { Forward = 1 }, new() }, { new(), new() { Weapon = 2 } },
    };

    /// <summary>However suddenly somebody changes their mind, no foot, knee or hand is somewhere else from one frame to the next. Starting and stopping here is harder than real legs could, but they still have to get there.</summary>
    [Theory, MemberData(nameof(Changes))]
    public void NothingJumpsWhenTheMovementChanges(Command first, Command then)
    {
        var m = Rifleman.Movement;
        for (int phase = 0; phase < 40; phase++)
        {
            float at = 2 + phase / 60f;
            var did = Going(t => t < at ? first : then, 4).Select(p => Hitbox.Parts(p, m).Select(part => part.Centre - p.Position).ToArray()).ToArray();
            for (int i = (int)(at * 60); i < did.Length; i++)
                for (int part = 0; part < did[i].Length; part++)
                    // What it did beyond carrying on as it was going.
                    Assert.InRange((did[i][part] - 2 * did[i - 1][part] + did[i - 2][part]).Length(), 0, 0.15f);
        }
    }

    /// <summary>A hit shoves the hips along with the chest and folds the body forward, while the feet stay where they stand.</summary>
    [Fact]
    public void AHitFoldsTheBodyOverItsFeet()
    {
        var m = Rifleman.Movement;
        var calm = new Pose { Height = m.StandHeight, Grounded = true, Aim = 1 };
        var hurt = calm with { Give = new(0, -0.1f, 0.15f) };
        var (was, now) = (Hitbox.Parts(calm, m), Hitbox.Parts(hurt, m));
        foreach (int boot in new[] { 12, 15 }) Assert.InRange(Vector3.Distance(was[boot].Centre, now[boot].Centre), 0, 0.01f);
        Assert.InRange(now[3].Centre.Z - was[3].Centre.Z, 0.05f, 0.15f);
        // Shot from the front, the hips go along with the head: nobody bends over backward.
        Assert.InRange((now[0].Centre.Z - was[0].Centre.Z) - (now[3].Centre.Z - was[3].Centre.Z), -0.04f, 0.03f);
        Assert.True(now[0].Centre.Y < was[0].Centre.Y - 0.05f);
    }

    /// <summary>In the air the legs follow a recorded jump, or hold a long stride at a run, and they are back in the stance soon after landing.</summary>
    [Theory, InlineData(0), InlineData(1)]
    public void JumpsFollowARecordingAndLand(float forward)
    {
        var m = Rifleman.Movement;
        Pose[] did = [.. Going(t => new() { Forward = t < 2 ? forward : 0, Jump = t is > 1 and < 1.1f }, 4)];
        var aloft = did.Where(p => !p.Grounded).ToArray();
        Assert.True(aloft.Length > 20);
        if (forward == 0) Assert.All(aloft[15..], p => Assert.True(p.Steps.Leaping > 0.9f));
        else Assert.All(aloft[15..], p => Assert.InRange(MathF.Abs(Hitbox.Foot(p, m, 1).Ball.Z - Hitbox.Foot(p, m, -1).Ball.Z), 0.5f, 1.4f));
        Assert.All(did, p => Assert.All(Hitbox.Parts(p, m), part => Assert.True(part.Centre.Y > p.Position.Y)));
        Assert.Equal(0, did[^1].Steps.Leaping);
        // Both knees bend to draw the feet up under the body, and the feet are back down to land on.
        float Up(Pose p, int side) => Hitbox.Foot(p, m, side).Ball.Y - p.Position.Y;
        var top = aloft.MaxBy(p => p.Position.Y);
        Assert.True(Up(top, 1) > 0.1f && Up(top, -1) > 0.1f, $"feet up {Up(top, 1):0.00} and {Up(top, -1):0.00} m");
        Assert.True(MathF.Min(Up(aloft[^1], 1), Up(aloft[^1], -1)) < 0.1f, $"landing with feet {Up(aloft[^1], 1):0.00} and {Up(aloft[^1], -1):0.00} m up");
    }

    /// <summary>A packet that is too big is not sent at all, and everybody freezes.</summary>
    [Fact]
    public void AFullPacketOfPeopleFitsTheLine()
    {
        var w = new LiteNetLib.Utils.NetDataWriter();
        Resurgency.Net.Protocol.Put(w, new Pose { Height = 1.75f, Vault = 0.5f });
        // The kind of message and how many people; then who, which life and when.
        Assert.InRange(2 + Resurgency.Net.GameServer.PosesTogether * (6 + w.Length), 0, 1000);
    }

    /// <summary>What another screen makes of two updates is what the person did in between, so shots at legs land.</summary>
    [Fact]
    public void LegsLookTheSameOnEveryScreen()
    {
        var m = Rifleman.Movement;
        Pose[] did = [.. Going(t => new() { Forward = t % 2.4f < 1.6f ? 1 : 0, Right = t % 3 < 1 ? 1 : 0, Sprint = t % 5 < 2, Yaw = 0.8f * MathF.Sin(t * 2) }, 8)];
        static Pose Sent(Pose p)
        {
            var w = new LiteNetLib.Utils.NetDataWriter();
            Resurgency.Net.Protocol.Put(w, p);
            return Resurgency.Net.Protocol.GetPose(new LiteNetLib.Utils.NetDataReader(w.CopyData()));
        }
        var off = new List<float>();
        for (int i = 0; i + 2 < did.Length; i += 2)
        {
            Part[] real = Hitbox.Parts(did[i + 1], m), seen = Hitbox.Parts(Pose.Lerp(Sent(did[i]), Sent(did[i + 2]), 0.5f), m);
            for (int k = 0; k < real.Length; k++) off.Add(Vector3.Distance(real[k].Centre, seen[k].Centre));
        }
        off.Sort();
        Assert.True(off[off.Count * 99 / 100] < 0.03f && off[^1] < 0.08f, $"99 of 100 parts within {off[off.Count * 99 / 100]:0.000} m, the worst {off[^1]:0.000}");
    }

    [Fact]
    public void EveryPoseIsWholeAndAboveTheGround()
    {
        var m = Rifleman.Movement;
        var random = new Random(5);
        float Any() => (float)random.NextDouble();
        for (int i = 0; i < 3000; i++)
        {
            var pose = new Pose
            {
                Height = float.Lerp(m.ProneHeight, m.StandHeight, Any()), Lean = Any() * 2 - 1, Pitch = Any() * 3 - 1.5f, Yaw = Any() * 6, Aim = Any(), Lowered = Any(),
                Reload = Any() < 0.5f ? 0 : Any(), Away = Any() < 0.5f ? 0 : Any(), Throw = Any() < 0.5f ? 0 : Any(), Sidearm = Any() < 0.3f, Stride = Any() * MathF.Tau, Breath = Any() * 40, Grounded = Any() < 0.8f,
                Velocity = new Vector3(Any() - 0.5f, 0, Any() - 0.5f) * 12,
            };
            float Frame() => 1 + Any() * (Moves.Frames.Length - 2);
            if (Any() < 0.8f) pose.Steps = new() { First = Frame(), Second = Frame(), Third = Frame(), SecondShare = Any(), ThirdShare = Any(), Yaw = Any() * 2 - 1, Right = new Vector3(Any() - 0.5f, 0, Any() - 0.5f) * 0.6f };
            foreach (var part in Hitbox.Parts(pose, m))
            {
                Assert.True(float.IsFinite(part.Centre.LengthSquared()) && MathF.Abs(part.Turn.Length() - 1) < 0.01f);
                Assert.True(part.Centre.Y > 0.02f && part.Centre.Length() < 2.3f, $"{part.Zone} at {part.Centre}");
            }
        }
    }

    /// <summary>A throw goes back over the shoulder and then forward, and only for as long as the grenade takes.</summary>
    [Fact]
    public void ThrowingSwingsTheArm()
    {
        var kit = Rifleman;
        var m = kit.Movement;
        var arms = Arms.Fresh(kit);
        var p = PlayerState.Spawn(default, m);
        const float dt = 1 / 60f;
        float back = 0, front = 0, after = -1;
        for (float t = 0; t < 3; t += dt)
        {
            var c = new Command { Grenade = t < 1 ? 1 : 0 };
            Movement.Step(ref p, c, m, 0, BoxWorld.Flat(), dt);
            Arms.Step(ref arms, c, p, kit, BoxWorld.Flat(), dt);
            var pose = Pose.Of(p, arms, 0, 0);
            // The right hand is at the far end of the right forearm.
            var arm = Hitbox.Parts(pose, m)[6];
            var hand = arm.Centre - Vector3.Transform(Vector3.UnitY, arm.Turn) * arm.Half.Y;
            if (pose.Throw is > 0 and <= 0.5f) back = MathF.Max(back, hand.Z);
            if (pose.Throw > 0.5f) front = MathF.Min(front, hand.Z);
            // And from there back to the weapon, which hangs in front.
            if (pose.Throw > 0.9f) after = MathF.Max(after, hand.Z);
        }
        Assert.True(back > 0.08f && front < -0.3f, $"back {back:0.00}, front {front:0.00}");
        Assert.InRange(after, -0.5f, -0.05f);
        Assert.Equal(0, arms.Throw);
        Assert.Equal(0, Pose.Of(p, arms, 0, 0).Throw);
    }

    [Fact]
    public void ProneBodiesStayAboveTheGround()
    {
        var m = Rifleman.Movement;
        for (var h = m.ProneHeight; h <= m.StandHeight; h += 0.05f)
            foreach (var part in Hitbox.Parts(new Pose { Height = h }, m)) Assert.True(part.Centre.Y > 0.03f, $"{part.Zone} at height {h}");
    }

    [Fact]
    public void SettingsSurviveATripOverTheNetwork()
    {
        var copy = Rules.Build(ConfigStore.Unpack(Rules.Store.Pack()));
        Assert.Equal(Rules.Kits.Keys, copy.Kits.Keys);
        Assert.Equal(Rifleman.CarriedKg, copy.Kits["loadout.rifleman"].CarriedKg);
    }

    [Fact]
    public void PelletsSpreadTheSameWayEverywhereAndOnlyWorkUpClose()
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder));
        var kit = rules.Kits["loadout.pointman"];
        var eye = new Vector3(0, 1.3f, 0);
        var one = Round.Shot(eye, new(0.1f, 0, -1), kit).ToList();
        Assert.Equal((9, 1), (one.Count, one.Count(r => r.Lead)));
        Assert.Equal(one.Select(r => r.Velocity), Round.Shot(eye, new(0.1f, 0, -1), kit).Select(r => r.Velocity));
        Assert.All(one, r => Assert.InRange(MathF.Acos(Math.Min(1, Vector3.Dot(Vector3.Normalize(r.Velocity), Vector3.Normalize(new(0.1f, 0, -1))))) * 180 / MathF.PI, 0, 2.3f));

        float Damage(float metres, string armor)
        {
            var target = rules.Kits["loadout.rifleman"] with { Armor = rules.Catalog.Armor[armor] };
            var body = new Body(7, new Pose { Position = new(0, 0, -metres), Height = 1.75f, Yaw = MathF.PI }, target);
            float sum = 0;
            foreach (var r in Round.Shot(eye, new(0, 0, -1), kit))
                for (int i = 0; i < 60 && !r.Done; i++) r.Step(BoxWorld.Flat(), rules, [body], 9.81f, 1 / 60f, null, h => sum += h.Wound.Damage);
            return sum;
        }
        Assert.True(Damage(6, "armor.none") >= 100, $"{Damage(6, "armor.none")}");
        Assert.InRange(Damage(35, "armor.none"), 0, 90);
        Assert.True(Damage(6, "armor.plate") < 60, $"{Damage(6, "armor.plate")}");
    }
}
