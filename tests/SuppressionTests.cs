using System.Numerics;
using Resurgency.Net;
using Resurgency.Sim;
using Xunit;

public class SuppressionTests
{
    const float Dt = 1 / 60f;
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "depot");
    static readonly Kit Kit = Rules.Kits["loadout.rifleman"];
    static SuppressionStats Stats => Rules.Body.Suppression;

    static List<float> Fly(Vector3 from, Vector3 to, Vector3 head, IWorld? world = null)
    {
        var round = new Round(from, to - from, Kit);
        var passed = new List<float>();
        while (!round.Done && round.Age < 1) { round.Step(world ?? BoxWorld.Flat(), Rules, [], 0, Dt); if (round.Passed(1, head, Stats.NearM) is { } d) passed.Add(d); }
        return passed;
    }

    [Fact]
    public void ARoundThatGoesPastCountsOnceAtItsClosest()
    {
        var head = new Vector3(0, 1.6f, 0);
        for (float far = 5; far < 60; far += 3.7f)
            Assert.Equal(0.8f, Assert.Single(Fly(new(0.8f, 1.6f, -far), new(0.8f, 1.6f, 50), head)), 0.05f);
        Assert.Empty(Fly(new(3, 1.6f, -30), new(3, 1.6f, 50), head));
        // Fired away from here, or stopped by a wall on the way.
        Assert.Empty(Fly(new(0.5f, 1.6f, 5), new(0.5f, 1.6f, 50), head));
        Assert.Empty(Fly(new(-15, 1.6f, 20), new(-15, 1.6f, -20), new(-15, 1.6f, -5), Rules.Map!.World()));
    }

    [Fact]
    public void NearMissesSpoilTheAimForAWhileAndThenItSettles()
    {
        var nerves = new Suppression();
        var p = PlayerState.Spawn(default, Kit.Movement);
        for (int i = 0; i < 8; i++) Assert.True(nerves.Miss(Stats, 0.3f).Length() > 0);
        nerves.Step(Stats, ref p, Dt);
        Assert.Equal(1, nerves.Level);
        float AimTime(PlayerState s)
        {
            var g = GunState.Fresh(Kit.Weapon);
            float t = 0;
            for (; g.Aim < 1 && t < 5; t += Dt) Gun.Step(ref g, new Command { Aim = true }, s, Kit, BoxWorld.Flat(), Dt);
            return t;
        }
        Assert.Equal(AimTime(PlayerState.Spawn(default, Kit.Movement)) * (1 + Stats.SlowAim), AimTime(p), 0.05f);
        for (float t = 0; t < Stats.HoldS + Stats.RecoverS + 0.1f; t += Dt) nerves.Step(Stats, ref p, Dt);
        Assert.Equal((0f, 0f, 0f), (nerves.Level, p.ExtraSway, p.SlowAim));
    }

    /// <summary>A group sends someone around a contact that can watch the way, and hides that way with smoke.</summary>
    [Fact]
    public void AGroupHidesACrossingWithSmoke()
    {
        var world = Rules.Map!.World();
        var nav = new NavGrid(world, Rules.Map!, Kit.Movement);
        var stats = Rules.Store.Build<BotStats>("bot.regular");
        int screens = 0, between = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            var squad = new Squad(stats, nav, world, new Random(seed));
            var starts = new[] { new Vector3(0, 0, 8), new Vector3(8, 0, 12), new Vector3(-6, 0, 11), new Vector3(3, 0, 3) };
            var brains = starts.Select((_, i) => new Bot(stats, nav, world, new Random(seed * 10 + i))).ToArray();
            var states = starts.Select(s => PlayerState.Spawn(s, Kit.Movement)).ToArray();
            var arms = starts.Select(_ => Arms.Fresh(Kit)).ToArray();
            for (int i = 0; i < 4; i++) brains[i].Spawn(starts[i], MathF.PI, 0);
            var stood = new Vector3(0, 0, 29);
            Contact At(float height)
            {
                var pose = new Pose { Position = stood, Height = height, Grounded = true };
                var parts = Hitbox.Parts(pose, Kit.Movement);
                return new(1, pose, parts[0].Centre, parts[1].Centre);
            }
            for (double now = Dt; now < 14; now += Dt)
            {
                squad.Step(now, brains.Select((b, i) => new Squad.Member(100 + i, b, states[i].Position)).ToList(), new(-8, 0, 7.5f), 3.4f, stood, false);
                for (int i = 0; i < 4; i++)
                {
                    var c = brains[i].Tick(states[i], arms[i], Kit, 100, [At(now < 2 ? 1.75f : 0.45f)], now, Dt);
                    Movement.Step(ref states[i], c, Kit.Movement, Kit.CarriedKg, world, Dt);
                    var r = Arms.Step(ref arms[i], c, states[i], Kit, world, Dt);
                    brains[i].Kick(r.ViewKick);
                    if (r.Thrown == 0 || Kit.Grenades[r.Thrown - 1].Stats is not { Smoke: not null } smoke) continue;
                    screens++;
                    var g = new Grenade("", smoke, r.ThrowFrom, r.ThrowVelocity);
                    while (!g.Burst) g.Step(world, Dt);
                    // Off the contact itself, and on the group's side of it.
                    if (Vector3.Distance(g.Position, stood) is > 3 and < 40) between++;
                }
            }
        }
        Assert.True(screens >= 3, $"only {screens} thrown");
        Assert.Equal(screens, between);
    }

    /// <summary>Someone who fires past a bot on the server rattles it, and it ducks.</summary>
    [Fact]
    public void BotsFeelRoundsGoingPast()
    {
        using var s = new Session(match: "depot");
        var a = s.Join("Ana");
        s.Until(() => a.Round.Phase == Phase.Live, 12);
        GameServer.Player Bot() => s.Server.Players.First(p => p.Bot is not null && p.Alive);
        float most = 0;
        s.For(1.5, () =>
        {
            var at = Bot().Pose.Position + new Vector3(0.5f, 1.6f, 0);
            a.SendShot(0, at + new Vector3(0, 0, 1.2f), new(0, 0, -1), s.Now);
            most = MathF.Max(most, s.Server.Players.Where(p => p.Bot is not null).Max(p => p.Bot!.Nerves.Level));
        });
        Assert.True(most > 0.8f, $"most shaken {most:0.00}");
    }
}
