using System.Numerics;
using System.Text.RegularExpressions;
using Resurgency.Sim;
using Xunit;

public class SoundTests
{
    static SoundStats Mix => SoundStats.Of(ConfigStore.Load(Shipped.Folder));
    static HashSet<string> Files => Directory.EnumerateFiles(Path.Combine(Shipped.Folder, "..", "sounds"))
        .Where(f => f.EndsWith(".wav") || f.EndsWith(".ogg")).Select(f => Regex.Replace(Path.GetFileNameWithoutExtension(f), @"_\d+$", "")).ToHashSet();

    [Fact]
    public void EverySoundInTheMixHasAFile()
    {
        var files = Files;
        foreach (var name in Mix.Sounds.Keys.Where(n => n != "own_step")) Assert.Contains(name, files);
        foreach (var gun in Mix.Guns.Values)
            foreach (var kind in new[] { "own", "near", "far" }) Assert.Contains($"{gun.Sample}_{kind}", files);
        foreach (var gun in new[] { "light_rifle", "heavy_rifle", "pistol" }) Assert.Contains(gun + "_quiet", files);
        // A recorded gun needs all three, or it would change character with distance.
        foreach (var gun in Mix.Guns.Values.Where(g => files.Contains($"real_{g.Sample}_near")))
            foreach (var kind in new[] { "own", "far" }) Assert.Contains($"real_{gun.Sample}_{kind}", files);
        // A recording is only heard in place of a made-up sound of the same name.
        foreach (var real in files.Where(f => f.StartsWith("real_"))) Assert.Contains(real[5..], files);
        foreach (var step in Mix.Steps.Values) Assert.Contains("step_" + step, files);
    }

    [Fact]
    public void LoudShotsAndTheRestHaveTheirOwnSwitchForRecordings()
    {
        var guns = new Dictionary<string, GunSound> { ["cal.a"] = new() { Sample = "a" } };
        var mix = new SoundStats { Guns = guns, Recorded = false, Shots = new() { Recorded = true } };
        Assert.True(mix.Real("a_own") && mix.Real("a_near") && mix.Real("a_far"));
        Assert.False(mix.Real("a_quiet") || mix.Real("blast_near") || mix.Real("step_wood"));
    }

    [Fact]
    public void EveryCaliberAndMaterialHasItsOwnSound()
    {
        var store = ConfigStore.Load(Shipped.Folder);
        var mix = Mix;
        foreach (var id in store.Ids("ammo")) Assert.Contains(store.Build<AmmoStats>(id).Caliber, mix.Guns.Keys);
        foreach (var id in store.Ids("material"))
        {
            Assert.Contains(id, mix.Steps.Keys);
            Assert.Contains("impact_" + id.Split('.')[1], Files);
        }
    }

    [Fact]
    public void AMistakeInTheMixNamesTheFileAndLine()
    {
        var store = new ConfigStore();
        store.Add("sound/mix.json", "{\n\"id\": \"sound.mix\",\n\"voices\": 20,\n\"loudnes\": 3\n}");
        Assert.Contains("sound/mix.json:4", Assert.Throws<ConfigException>(() => SoundStats.Of(store)).Message);
        Assert.Equal(48, SoundStats.Of(new ConfigStore()).Voices);  // a server without the file still works
    }

    [Fact]
    public void LoudnessFallsWithEachDoubling()
    {
        Assert.Equal(-5, Hearing.Loudness(-5, 3, 9, 6), 3);
        Assert.Equal(-11, Hearing.Loudness(-5, 18, 9, 6), 3);
        Assert.Equal(-17, Hearing.Loudness(-5, 36, 9, 6), 3);
        Assert.Equal(0.2915f, Hearing.Delay(100, 343), 3);
        Assert.Equal(0, Hearing.Delay(100, 0));
    }

    [Fact]
    public void DistantShotsBlendWithoutALoudnessDip()
    {
        Assert.Equal((1f, 0f), Hearing.Blend(10, 25, 110));
        Assert.Equal(1, Hearing.Blend(500, 25, 110).Far, 4);
        for (float d = 0; d < 150; d += 5) { var (n, f) = Hearing.Blend(d, 25, 110); Assert.Equal(1, n * n + f * f, 4); }
    }

    [Theory]
    [InlineData(800, true)]
    [InlineData(300, false)]
    public void ARoundIsHeardOnceAsItGoesPast(float speed, bool cracks)
    {
        // Two metres to the side of the ear, in ticks as the game flies it.
        int heard = 0;
        var step = speed / 60;
        for (float x = -100; x < 100; x += step)
            if (Hearing.Passes(new(x, 0, 2), new(x + step, 0, 2), speed, Vector3.Zero, 15) is { } pass)
            {
                heard++;
                Assert.Equal(cracks, pass.Supersonic);
                Assert.Equal(2, pass.Miss, 3);
                Assert.True(cracks ? pass.From.X < 0 : pass.From.X == 0);
            }
        Assert.Equal(1, heard);
        Assert.Null(Hearing.Passes(new(-10, 0, 20), new(10, 0, 20), speed, Vector3.Zero, 15));
    }

    [Fact]
    public void TheCrackArrivesWhenItsConeDoes()
    {
        // Work the arrival time out the long way: the earliest arrival from any point of the path.
        const float speed = 800, miss = 6;
        var pass = Hearing.Passes(new(-10, 0, miss), new(10, 0, miss), speed, Vector3.Zero, 15)!.Value;
        var first = Enumerable.Range(0, 20000).Select(i => -10 + i * 0.001f).Min(x => x / speed + MathF.Sqrt(x * x + miss * miss) / Hearing.OpenAir);
        Assert.Equal(first, pass.AfterS, 4);
    }

    [Fact]
    public void TheCrackComesBeforeTheShot()
    {
        // A shooter 100 m away: the round is past long before its sound arrives.
        var crack = 100 / 750f + Hearing.Passes(new(99, 0, 1), new(101, 0, 1), 750, new(100, 0, 0), 15)!.Value.AfterS;
        Assert.InRange(Hearing.Delay(100, 343) - crack, 0.1f, 0.25f);
    }

    [Fact]
    public void SurroundingsAreToldApart()
    {
        float no = float.PositiveInfinity;
        float[] open = [no, no, no, no, no, no, no, no], sky = [no, no, no, no, no], close = [3, 4, 3, 4, 3, 4, 3, 4], street = [4, 6, no, 6, 4, 6, no, 6], roof = [2, 3, 3, 3, 3];
        Assert.Equal((1f, 0f, 0f), Hearing.Around(open, sky));
        Assert.True(Hearing.Around(street, sky).Street > 0.6f);
        Assert.True(Hearing.Around(close, roof).Room > 0.9f);
        Assert.True(Hearing.Around(close, sky).Room > 0.5f);
        var (a, b, c) = Hearing.Around(street, roof);
        Assert.Equal(1, a + b + c, 4);
    }

    [Fact]
    public void WhenVoicesRunOutTheLeastNoticeableGoes()
    {
        var voices = new Voices(2);
        Assert.Equal(0, voices.Take(0, 1, -10));
        Assert.Equal(1, voices.Take(0, 1, -30));
        Assert.Equal(-1, voices.Take(0, 1, -40));   // quieter than both
        Assert.Equal(1, voices.Take(0, 1, -20));    // takes the place of the -30
        Assert.Equal(1, voices.Take(0.95, 1, -30)); // both are almost over by now, so the quieter one goes
        Assert.Equal(0, voices.Take(0.95, 1, -31)); // and then the loud one, before something that has just begun
        Assert.Equal(1, voices.Refused);
        Assert.True(voices.Take(5, 1, -57) >= 0);   // everything has ended
    }
}
