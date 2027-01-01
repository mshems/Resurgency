using System.Numerics;
using Resurgency.Net;
using Resurgency.Sim;
using Xunit;

public class SkirmishTests
{
    const float Dt = 1 / 60f;
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "depot_skirmish");
    static SkirmishStats Stats => Rules.Match.Skirmish!;
    static Vector3 At(int point) => new(Stats.Points[point].At[0], Stats.Points[point].At[1], Stats.Points[point].At[2]);

    static Skirmish Live()
    {
        var s = new Skirmish(Stats);
        s.Start();
        Assert.Equal(Phase.Ready, s.Phase);
        while (s.Phase == Phase.Ready) s.Step(Dt, [], 0, 0);
        return s;
    }

    static readonly Vector3 Away = new(-28, 0, 0);

    [Fact]
    public void PointsAreTakenInLineAndEveryoneHoldingAllWins()
    {
        var s = Live();
        void Stand(float seconds, params (int, Vector3)[] who) { for (float t = 0; t < seconds; t += Dt) s.Step(Dt, who, 0, 0); }
        // The far point is closed until the middle is held.
        Stand(30, (1, At(2)), (2, Away));
        Assert.Equal((2, 0f), (s.Points[2].Owner, s.Points[2].Progress));
        // Both inside: nothing moves.
        Stand(5, (1, At(1)), (2, Away));
        var halfway = s.Points[1].Progress;
        Stand(5, (1, At(1)), (2, At(1)));
        Assert.True(s.Points[1].Contested);
        Assert.Equal(halfway, s.Points[1].Progress);
        // The other side has to undo what was begun before its own counts.
        Stand(1, (1, Away), (2, At(1)));
        Assert.Equal(1, s.Points[1].Taking);
        Stand(15, (1, Away), (2, At(1)));
        Assert.Equal(2, s.Points[1].Owner);
        Assert.Equal((int)Stats.Waves + (int)Stats.WavesPerPoint, s.Waves(2));
        Stand(Stats.Points[1].TakeS + 1, (1, At(1)), (2, Away));
        Assert.Equal(1, s.Points[1].Owner);
        Stand(Stats.Points[2].TakeS + 1, (1, At(2)), (2, Away));
        Assert.Equal(Phase.Won, s.Phase);
        Assert.True(new RoundState(s.Phase, 0, 0, false, 0, 0, 0, 0).WonBy(1));
    }

    [Fact]
    public void TheFallenReturnTogetherUntilTheWavesRunOut()
    {
        var s = Live();
        for (int wave = (int)Stats.Waves; wave > 0; wave--)
        {
            int ticks = 0;
            // A second one falls later and still comes back at the same moment.
            while (!s.Step(Dt, [(1, Away)], 0, ticks > 60 ? 2 : 1).Wave(2)) Assert.True(++ticks < 60 * 60);
            Assert.Equal(Stats.WaveS, ticks * Dt, 0.1f);
            Assert.Equal(wave - 1, s.Waves(2));
        }
        s.Step(Dt, [(1, Away), (2, Away)], 0, 3);
        Assert.Equal(Phase.Live, s.Phase); // one of them still stands
        s.Step(Dt, [(1, Away)], 0, 4);
        Assert.Equal(Phase.Won, s.Phase);
    }

    [Fact]
    public void TheClockIsDecidedByPointsThenWavesAndOtherwisePlaysOn()
    {
        var s = Live();
        while (s.TimeLeft > 0) s.Step(1, [(1, Away), (2, Away)], 0, 0);
        s.Step(1, [(1, Away), (2, Away)], 0, 0);
        Assert.Equal(Phase.Live, s.Phase); // dead level
        for (int i = 0; i < 40 && !s.Over; i++) s.Step(1, [(1, Away), (2, Away)], 1, 0);
        Assert.Equal(Phase.Lost, s.Phase); // side 1 used a wave
    }

    [Fact]
    public void GroupsSpreadOverWhatMattersAndDefendWhatIsAttacked()
    {
        var all = new List<(int, Vector3)> { (0, At(0)), (1, At(0)) };
        PointState mine = new(1, 0, 0, false), open = new(0, 0, 0, false), theirs = new(2, 0, 0, false);
        bool Open(PointState[] now, int i, int side) => Skirmish.Open(Stats, now, i, side);
        PointState[] start = [mine, open, theirs];
        var orders = new Commander(1).Decide(Stats.Points, start, all, (i, side) => Open(start, i, side));
        Assert.Equal(1, orders[0]);
        PointState[] pushed = [mine with { Taking = 2, Progress = 0.4f }, theirs, theirs];
        orders = new Commander(1).Decide(Stats.Points, pushed, all, (i, side) => Open(pushed, i, side));
        Assert.Contains(0, orders.Values);
        Assert.DoesNotContain(2, orders.Values);
    }

    /// <summary>Every skirmish that ships: all spawns have room, and every point can be walked to from both ends.</summary>
    [Theory]
    [InlineData("depot_skirmish")]
    [InlineData("market_skirmish")]
    [InlineData("harbor_skirmish")]
    public void BothSidesCanReachEveryPointAboutEquallyFast(string match)
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder), match);
        var (world, body) = (rules.Map!.World(), rules.Kits.Values.First().Movement);
        var nav = new NavGrid(world, rules.Map!, body);
        var middle = new float[2];
        for (int side = 0; side < 2; side++)
            foreach (var spawn in rules.Match.Skirmish!.Sides[side].Spawn)
            {
                var from = new Vector3(spawn[0], spawn[1], spawn[2]);
                Assert.True(world.Fits(from + new Vector3(0, 0.02f, 0), body.HullHalfWidth, body.StandHeight), $"no room at {from}");
                for (int i = 0; i < rules.Match.Points.Length; i++)
                {
                    var to = new Vector3(rules.Match.Points[i].At[0], 0, rules.Match.Points[i].At[2]);
                    var path = nav.Path(from, to);
                    Assert.True(path is not null && Vector3.Distance(path[^1], to) < 1, $"no way from {from} to {to}");
                    if (i == rules.Match.Points.Length / 2) middle[side] += NavGrid.Length(from, path!) / rules.Match.Skirmish.Sides[side].Spawn.Length;
                }
            }
        Assert.InRange(middle[0] / middle[1], 0.85f, 1.15f);
    }

    [Fact]
    public void FriendsSplitUpBotsFillInAndSidesCanBeChanged()
    {
        using var s = new Session(match: "depot_skirmish");
        var a = s.Join("Ana");
        s.Until(() => a.Joined && a.Players.Count == 12 && a.Round.Skirmish is not null);
        Assert.Equal((6, 6), (a.Players.Values.Count(p => p.Team == 1), a.Players.Values.Count(p => p.Team == 2)));
        var b = s.Join("Ben");
        s.Until(() => b.Joined && b.Me is { Alive: true } && b.Players.Count == 12 && a.Players.Values.Count(p => !p.IsBot) == 2);
        Assert.Equal((1, 2), (a.Me!.Team, b.Me!.Team));
        Assert.Equal([1, 0, 2], a.Round.Skirmish!.Points.Select(p => (int)p.Owner));

        // Enemies can hurt each other once it is live.
        s.Until(() => a.Round.Phase == Phase.Live, 12);
        a.SendHit(b.Me.Id, b.Me.Life, Zone.Head, 800);
        s.Until(() => !b.Me.Alive && b.Round.Skirmish!.WaveIn(2) > 0);
        Assert.Equal(1, a.Me.Kills);

        b.ChangeSide();
        // Ben hears of it first. Until Ana does too, her old list also shows six on each side.
        s.Until(() => b.Me.Team == 1 && b.Me.Alive && a.Players[b.Me.Id].Team == 1 && a.Players.Values.Count(p => p.Team == 2) == 6 && a.Players.Values.Count(p => p.Team == 1) == 6);
        Assert.Equal(6, a.Players.Values.Count(p => p.Team == 2 && p.IsBot));
        // Now they are friends.
        var health = b.Me.Health;
        a.SendHit(b.Me.Id, b.Me.Life, Zone.Head, 800);
        string line = "";
        b.Said += (_, said, _) => line = said;
        a.Say("sorry", team: true);
        s.Until(() => line == "sorry");
        Assert.True(b.Me.Alive || health == 0);
        b.Dispose();
        s.Until(() => a.Players.Count == 12 && a.Players.Values.Count(p => !p.IsBot) == 1, 12);
    }
}
