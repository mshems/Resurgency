using System.Numerics;
using Resurgency.Sim;
using Xunit;

namespace Resurgency.Tests;

/// <summary>What the market's roofs look like and what they stop must agree.</summary>
public class RoofTests
{
    static readonly BoxWorld World = Rules.Build(ConfigStore.Load(Shipped.Folder), "market").Map!.World();

    static float Lands(float x, float z) => World.Ray(new(x, 20, z), new(x, -3, z)).Point.Y;

    [Theory]
    [InlineData(0, -22, 3.62f)]     // post office roof
    [InlineData(-5.5f, -28, 0)]     // the holes in it
    [InlineData(8.2f, -28, 0)]
    [InlineData(-14, 17, 3.45f)]    // reeds over half of the tea house
    [InlineData(-14, 24, 0)]
    [InlineData(12, 22, 7.2f)]      // the two closed houses
    [InlineData(-14, 0, 7.2f)]
    public void Something_dropped_from_above_stops_where_the_roof_is(float x, float z, float height) => Assert.Equal(height, Lands(x, z), 2);

    [Fact]
    public void Nothing_overhead_is_low_enough_to_touch() =>
        Assert.True(World.Fits(new(0, 0.05f, -22), 0.4f, 3.3f) && World.Fits(new(-14, 0.05f, 18), 0.4f, 3.3f));
}
