using System.Numerics;
using Resurgency.Net;
using Resurgency.Sim;
using Xunit;

public class GrenadeTests
{
    const float Dt = 1 / 60f;
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "depot");
    static readonly GrenadeStats Frag = Rules.Catalog.Grenades["grenade.frag"], Cover = Rules.Catalog.Grenades["grenade.smoke"];
    static readonly Kit Kit = Rules.Kits["loadout.rifleman"];

    static Body Someone(int id, Vector3 at, float height = 1.75f, string kit = "loadout.scout") =>
        new(id, new Pose { Position = at, Height = height, Grounded = true }, Rules.Kits[kit]);

    static Grenade Fly(IWorld world, Vector3 from, float yaw, float pitch, GrenadeStats stats, bool toss = false)
    {
        var g = new Grenade("", stats, from, Grenade.Launch(stats, yaw, pitch, toss, default));
        while (!g.Burst) g.Step(world, Dt);
        return g;
    }

    [Fact]
    public void AThrowGoesFarATossFallsShortAndBothRestOnTheFloor()
    {
        var world = BoxWorld.Flat();
        var far = Fly(world, new(0, 1.6f, 0), 0, 0.35f, Frag);
        var near = Fly(world, new(0, 1.6f, 0), 0, 0.35f, Frag, toss: true);
        Assert.InRange(-far.Position.Z, 24, 42);
        Assert.InRange(-near.Position.Z, 5, 16);
        Assert.All(new[] { far, near }, g => { Assert.InRange(g.Position.Y, 0, 0.3f); Assert.True(g.Velocity.Length() < 2.5f, $"still moving at {g.Velocity.Length()}"); });
    }

    [Fact]
    public void ItBouncesOffWallsAndNeverGoesThroughThem()
    {
        var world = BoxWorld.Flat().Add(new(-10, 0, -8.1f), new(10, 5, -8));
        for (int i = 0; i < 60; i++)
        {
            var g = Fly(world, new(0, 1.6f, 0), (i - 30) * 0.02f, -0.3f + i * 0.01f, Frag);
            Assert.True(g.Position.Z > -8 && g.Position.Y > -0.01f, $"throw {i} ended at {g.Position}");
        }
    }

    [Fact]
    public void ABlastFallsOffWithDistanceAndCoverStopsIt()
    {
        var world = BoxWorld.Flat().Add(new(1, 0, -3), new(1.3f, 3, 3));
        var hits = Blast.Hits(world, Frag.Blast!, new(0, 0.04f, 0),
            [Someone(1, new(-2, 0, 0)), Someone(2, new(-6, 0, 0)), Someone(3, new(-12, 0, 0)), Someone(4, new(3, 0, 0))]).ToDictionary(h => h.Id, h => h.Share);
        Assert.Equal([1, 2], hits.Keys.Order());
        Assert.True(hits[1] > 0.95f && hits[2] is > 0.1f and < 0.4f, $"{hits[1]} and {hits[2]}");
        // Deadly close by, survivable further off, and plates help.
        var bare = Rules.Catalog.Armor["armor.none"];
        Assert.True(Blast.Wound(Frag.Blast!, bare, hits[1]).Damage > 100);
        Assert.True(Blast.Wound(Frag.Blast!, bare, hits[2]).Damage < 100);
        Assert.True(Blast.Wound(Frag.Blast!, Rules.Catalog.Armor["armor.plate"], hits[2]).Damage < Blast.Wound(Frag.Blast!, bare, hits[2]).Damage);
        // A low wall shelters someone lying behind it, but not someone standing.
        var low = BoxWorld.Flat().Add(new(1, 0, -3), new(1.3f, 0.9f, 3));
        var both = Blast.Hits(low, Frag.Blast!, new(-1, 0.04f, 0), [Someone(1, new(2, 0, 0)), Someone(2, new(2, 0, 1), 0.45f)]).ToDictionary(h => h.Id, h => h.Share);
        Assert.True(both.ContainsKey(1) && !both.ContainsKey(2));
    }

    [Fact]
    public void ThrowingTakesTimeUsesOneUpAndBringsTheWeaponBack()
    {
        var world = BoxWorld.Flat();
        var p = PlayerState.Spawn(default, Kit.Movement);
        var arms = Arms.Fresh(Kit);
        Assert.Equal(1, arms.Next(Kit, "grenade.frag"));
        int thrown = 0;
        double at = 0, ready = 0;
        for (double t = 0; t < 3; t += Dt)
        {
            // A quick tap, with the trigger held all along: it must not fire with a grenade in hand.
            var r = Arms.Step(ref arms, new() { Grenade = t < 0.1 ? 1 : 0, Fire = t < 1 }, p, Kit, world, Dt);
            if (r.Thrown > 0) { thrown++; at = t; Assert.True(r.ThrowVelocity.Z < -10); }
            if (t is > 0.1 and < 0.8) Assert.False(r.Fired);
            if (at > 0 && ready == 0 && arms.InHand.Away <= 0) ready = t;
        }
        Assert.Equal(1, thrown);
        Assert.Equal(Frag.ReadyTimeS, at, 0.05);
        Assert.InRange(ready - at, Frag.RecoverTimeS, 1.5);
        Assert.Equal(0, arms.Next(Kit, "grenade.frag"));
        Assert.NotEqual(0, arms.Next(Kit, "grenade.smoke"));
        for (int i = 0; i < 100; i++) Assert.Equal(0, Arms.Step(ref arms, new() { Grenade = i < 50 ? 1 : 0 }, p, Kit, world, Dt).Thrown);
    }

    [Fact]
    public void SmokeHidesWhatIsBehindAndInsideItUntilItThins()
    {
        var smoke = new Smoke();
        smoke.Add(Cover.Smoke!, new(0, 0, 0), 0);
        Vector3 here = new(0, 1.6f, 10), there = new(0, 1.2f, -10), aside = new(12, 1.2f, -10);
        smoke.Step(0.05); Assert.False(smoke.Hides(here, there));
        smoke.Step(4);
        Assert.True(smoke.Hides(here, there));
        Assert.True(smoke.Hides(here, new(0, 1, 0)));
        Assert.False(smoke.Hides(here, aside));
        Assert.False(smoke.Hides(new(0, 1.2f, 0), new(0.5f, 1.2f, 0.5f)));
        smoke.Step(Cover.Smoke!.LastsS - 0.3); Assert.False(smoke.Hides(here, there));
        smoke.Step(Cover.Smoke!.LastsS + 0.1); Assert.Empty(smoke.Clouds);
    }

    [Fact]
    public void KitsCarryGrenadesAndTheirWeight()
    {
        var text = "my:weapon.harrow_carbine,ammo.light_rifle_ball;;armor.none;";
        var none = Rules.KitOrFirst(text);
        var two = Rules.KitOrFirst(text + "grenade.frag,grenade.frag");
        Assert.Empty(none.Grenades);
        Assert.Equal(2, two.Grenades.Count);
        Assert.Equal(none.CarriedKg + 2 * Frag.WeightKg, two.CarriedKg, 0.001f);
        // Kits saved before grenades existed still work, and too many or unknown ones do not.
        Assert.StartsWith("my:", Rules.KitOrFirst("my:weapon.harrow_carbine,ammo.light_rifle_ball;;armor.none").Id);
        Assert.Equal("loadout.rifleman", Rules.KitOrFirst(text + string.Join(',', Enumerable.Repeat("grenade.frag", 5))).Id);
        Assert.Equal("loadout.rifleman", Rules.KitOrFirst(text + "grenade.nope").Id);
    }

    // ---- Bots ----

    static readonly BoxWorld World = Rules.Map!.World();
    static readonly NavGrid Nav = new(World, Rules.Map!, Kit.Movement);

    static Contact Seen(Vector3 at, float height = 1.75f)
    {
        var pose = new Pose { Position = at, Height = height, Grounded = true };
        var parts = Hitbox.Parts(pose, Kit.Movement);
        return new(1, pose, parts[0].Centre, parts[1].Centre);
    }

    [Fact]
    public void BotsDoNotSeeThroughSmoke()
    {
        var smoke = new Smoke();
        smoke.Add(Cover.Smoke!, new(0, 0, 32), -5);
        var stats = Rules.Store.Build<BotStats>("bot.regular");
        foreach (var hidden in new[] { true, false })
        {
            var brain = new Bot(stats, Nav, World, new Random(1), hidden ? smoke : new Smoke());
            var state = PlayerState.Spawn(new(0, 0, 41), Kit.Movement);
            var arms = Arms.Fresh(Kit);
            brain.Spawn(state.Position, 0, 0);
            (brain.Post, brain.PostRadius) = (state.Position, 0.5f);
            bool saw = false;
            for (double now = Dt; now < 2.5; now += Dt) { smoke.Step(now); brain.Tick(state, arms, Kit, 100, [Seen(new(0, 0, 20))], now, Dt); saw |= brain.Sees is not null; }
            Assert.Equal(!hidden, saw);
        }
    }

    [Fact]
    public void ABotRunsFromAGrenade()
    {
        int safe = 0;
        for (int seed = 0; seed < 10; seed++)
        {
            var brain = new Bot(Rules.Store.Build<BotStats>("bot.regular"), Nav, World, new Random(seed));
            var state = PlayerState.Spawn(new(-7, 0, -9), Kit.Movement);
            var arms = Arms.Fresh(Kit);
            brain.Spawn(state.Position, 0, 0);
            brain.Post = state.Position;
            var at = state.Position + new Vector3(1.5f, 0.04f, 1);
            double now = 0;
            for (; now < 1; now += Dt) Step();
            brain.Avoid(at, 2.7f);
            for (; now < 3.6; now += Dt) Step();
            var hit = Blast.Hits(World, Frag.Blast!, at, [new Body(1, Pose.Of(state, arms, 0, 0), Kit)]);
            if (hit.Count == 0 || Blast.Wound(Frag.Blast!, Kit.Armor, hit[0].Share).Damage < 60) safe++;
            void Step() => Movement.Step(ref state, brain.Tick(state, arms, Kit, 100, [], now, Dt), Kit.Movement, Kit.CarriedKg, World, Dt);
        }
        Assert.True(safe >= 8, $"{safe} of 10 got away");
    }

    [Fact]
    public void AGroupThrowsAtSomeoneBehindCover()
    {
        int landed = 0, thrown = 0;
        for (int seed = 0; seed < 10; seed++)
        {
            var random = new Random(seed);
            var squad = new Squad(Rules.Store.Build<BotStats>("bot.regular"), Nav, World, random);
            var bots = new[] { new Vector3(0, 0, 8), new Vector3(8, 0, 12) }.Select((at, i) =>
            {
                var b = (Id: 100 + i, Brain: new Bot(Rules.Store.Build<BotStats>("bot.regular"), Nav, World, new Random(seed * 10 + i)));
                b.Brain.Spawn(at, MathF.PI, 0);
                return b;
            }).ToList();
            var states = new[] { PlayerState.Spawn(new(0, 0, 8), Kit.Movement), PlayerState.Spawn(new(8, 0, 12), Kit.Movement) };
            var arms = new[] { Arms.Fresh(Kit), Arms.Fresh(Kit) };
            var stood = new Vector3(0, 0, 28.6f);
            foreach (var b in bots) b.Brain.Hear(1, stood, 1, states[b.Id - 100].Position);
            for (double now = Dt; now < 12; now += Dt)
            {
                squad.Step(now, bots.Select((b, i) => new Squad.Member(b.Id, b.Brain, states[i].Position)).ToList(), new(-8, 0, 7.5f), 3.4f, stood, false);
                for (int i = 0; i < 2; i++)
                {
                    var c = bots[i].Brain.Tick(states[i], arms[i], Kit, 100, [now < 2 ? Seen(stood) : Seen(stood, 0.45f)], now, Dt);
                    Movement.Step(ref states[i], c, Kit.Movement, Kit.CarriedKg, World, Dt);
                    var r = Arms.Step(ref arms[i], c, states[i], Kit, World, Dt);
                    bots[i].Brain.Kick(r.ViewKick);
                    if (r.Thrown == 0 || Kit.Grenades[r.Thrown - 1].Stats.Blast is null) continue;
                    thrown++;
                    var g = new Grenade("", Frag, r.ThrowFrom, r.ThrowVelocity);
                    while (!g.Burst) g.Step(World, Dt);
                    if (Vector3.Distance(g.Position, stood) < 5) landed++;
                }
            }
        }
        Assert.True(thrown >= 5, $"only {thrown} thrown");
        Assert.True(landed >= thrown * 0.8f, $"{landed} of {thrown} landed near");
    }

    // ---- Online ----

    [Fact]
    public void EveryoneSeesAThrowTheBurstHurtsAndLateArrivalsSeeTheSmoke()
    {
        using var s = new Session();
        var a = s.Join("Ana");
        var b = s.Join("Ben", loadout: "loadout.scout");
        ThrowNews? threw = null;
        BurstNews? burst = null;
        DamageNews? hurt = null;
        b.ThrowSeen += t => threw = t;
        b.BurstSeen += t => burst = t;
        b.Damaged += d => hurt = d;
        s.Until(() => a.Players.Count == 2 && a.Players.Values.All(p => p.Alive) && b.Joined);
        a.SendThrow(7, "grenade.frag", new(0, 1.6f, 0), new(0, 3, -15));
        a.SendBurst(7, "grenade.frag", new(0, 0, -12), [new(b.Me!.Id, 0.3f)]);
        s.Until(() => hurt is not null && burst is not null);
        Assert.Equal((a.Me!.Id, (byte)7, "grenade.frag"), (threw!.Value.From, threw.Value.Key, threw.Value.Id));
        Assert.True(hurt!.Value.Blast && hurt.Value.Victim == b.Me);
        Assert.Equal(100 - Frag.Blast!.Damage * 0.3f, b.Me.Health, 0.5f);

        a.SendBurst(8, "grenade.smoke", new(3, 0, -5), []);
        s.For(0.4);
        var late = s.Join("Cat");
        BurstNews? there = null;
        late.BurstSeen += t => there = t;
        s.Until(() => there is not null);
        Assert.True(there!.Value.Age > 0.2f && Vector3.Distance(there.Value.At, new(3, 0, -5)) < 0.01f);
    }
}
