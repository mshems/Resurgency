using System.Numerics;
using Resurgency.Sim;
using Xunit;

namespace Resurgency.Tests;

/// <summary>Looking up only nearby boxes must give the same answers as trying every one.</summary>
public class WorldTests
{
    static readonly Rules Rules = Rules.Build(ConfigStore.Load(Shipped.Folder), "district");

    [Fact]
    public void RaysFindTheSameBoxAsTryingThemAll()
    {
        var map = Rules.Map!;
        var world = map.World();
        var random = new Random(4);
        for (int i = 0; i < 3000; i++)
        {
            Vector3 from = new(random.NextSingle() * 230 - 115, random.NextSingle() * 16 - 3, random.NextSingle() * 270 - 145);
            var way = new Vector3(random.NextSingle() - 0.5f, (random.NextSingle() - 0.5f) * 0.4f, random.NextSingle() - 0.5f) * (i % 3 == 0 ? 300 : 60);
            if (i % 50 == 0) way = new(0, -20, 0);
            if (i % 50 == 1) way = new(way.X, 0, 0);
            if (i % 50 == 2) way = new(0, 0, way.Z);
            float nearest = 1;
            foreach (var b in map.Boxes)
            {
                float enter = float.NegativeInfinity, exit = float.PositiveInfinity;
                for (int k = 0; k < 3; k++)
                {
                    if (way[k] == 0) { if (from[k] <= b.Min[k] || from[k] >= b.Max[k]) exit = float.NegativeInfinity; continue; }
                    float p = (b.Min[k] - from[k]) / way[k], q = (b.Max[k] - from[k]) / way[k];
                    (enter, exit) = (MathF.Max(enter, MathF.Min(p, q)), MathF.Min(exit, MathF.Max(p, q)));
                }
                if (enter < exit && enter >= -1e-4f && enter < nearest) nearest = MathF.Max(0, enter);
            }
            var hit = world.Ray(from, from + way);
            Assert.Equal(nearest < 1, hit.Hit);
            if (hit.Hit) Assert.Equal(nearest * way.Length(), Vector3.Distance(from, hit.Point), 0.01f);
        }
    }

    /// <summary>People can walk from the street to every floor and roof that has stairs.</summary>
    [Theory]
    [InlineData(-30, 3.2f, 70)]     // the hotel, floor by floor, and its roof
    [InlineData(-30, 6.4f, 70)]
    [InlineData(-30, 9.6f, 70)]
    [InlineData(-30, 6.4f, 17)]     // the roof of the cafe
    [InlineData(36, 9.6f, 27)]      // the flats beside the square
    [InlineData(-15, 3.4f, -51.5f)] // the gallery of the khan, and its roof
    [InlineData(-15, 6.8f, -30)]
    [InlineData(40, 3.2f, -38)]     // the school
    [InlineData(14, 3.6f, -66)]     // the upper town
    [InlineData(-56, 10, -79)]
    [InlineData(14, 7.56f, -99.5f)] // the governor's terrace
    [InlineData(-10, -2.6f, -16)]   // the bed of the canal
    public void EveryFloorCanBeReached(float x, float y, float z)
    {
        var nav = Nav.Value;
        var way = nav.Path(new(-17, 0, 104.5f), new(x, y, z));
        Assert.True(way is not null, "no way");
        Assert.True(Vector3.Distance(way![^1], new(x, y, z)) < 1.5f, $"only to {way[^1]}");
    }

    static readonly Lazy<NavGrid> Nav = new(() => new(Rules.Map!.World(), Rules.Map!, Rules.Kits["loadout.rifleman"].Movement), LazyThreadSafetyMode.ExecutionAndPublication);
}
