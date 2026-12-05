using System;
using System.Linq;
using engine.joyce;
using engine.world;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.behave;


/**
 * KAR-535: the spawn heat maps cover the whole world. MetaGen.MaxWidth is a half extent, and the
 * map was sized as if it were the whole width: it covered +-45 km of the +-90 km world, and a
 * populated fragment at z = 45.6 km (fragment (48, 0, 114), reproduced headless) threw an
 * IndexOutOfRangeException in the car spawn operator, on the logical thread, killing the game.
 */
public class HeatMapCoverageTests
{
    private readonly ITestOutputHelper _out;
    public HeatMapCoverageTests(ITestOutputHelper output) => _out = output;


    private sealed class Probe : global::engine.behave.AHeatMap
    {
        public int Computed;
        protected override float _computeDensity(in Index3 idxFragment) { ++Computed; return 0.25f; }
        public bool TryIndex(Index3 idx, out int i, out int k) => _tryIndex(idx, out i, out k);
    }


    private static int EdgeI => (int)(MetaGen.MaxWidth / MetaGen.FragmentSize);
    private static int EdgeK => (int)(MetaGen.MaxHeight / MetaGen.FragmentSize);


    [Fact]
    public void TheFragmentThatKilledTheGameHasACell()
    {
        var map = new Probe();
        Assert.True(map.TryIndex(new Index3(48, 0, 114), out _, out _));
        Assert.Equal(0.25f, map.GetDensity(new Index3(48, 0, 114)));
    }


    [Fact]
    public void EveryFragmentOfTheWorldHasItsOwnCell()
    {
        var map = new Probe();
        foreach (var (fi, fk) in new[] { (-EdgeI, -EdgeK), (EdgeI, EdgeK), (-EdgeI, EdgeK), (0, 0), (EdgeI, 0) })
        {
            Assert.True(map.TryIndex(new Index3(fi, 0, fk), out int i, out int k), $"fragment {fi},{fk}");
            Assert.InRange(i, 0, 2 * EdgeI);
            Assert.InRange(k, 0, 2 * EdgeK);
        }
        // Neighbouring fragments, distinct cells - the centre is the origin's.
        map.TryIndex(new Index3(0, 0, 0), out int i0, out int k0);
        map.TryIndex(new Index3(1, 0, -1), out int i1, out int k1);
        Assert.Equal((i0 + 1, k0 - 1), (i1, k1));
    }


    [Fact]
    public void OutsideTheWorldThereIsNothingAndNoThrow()
    {
        var map = new Probe();
        Assert.False(map.TryIndex(new Index3(EdgeI + 1, 0, 0), out _, out _));
        Assert.False(map.TryIndex(new Index3(0, 0, -EdgeK - 1), out _, out _));
        Assert.False(map.TryIndex(new Index3(int.MinValue, 0, 0), out _, out _));   // an index from a NaN position
        Assert.Equal(0f, map.GetDensity(new Index3(EdgeI + 50, 0, 0)));
        Assert.Equal(0, map.Computed);
    }


    [Fact]
    public void TheShippedClustersLieInsideTheMap()
    {
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        float maxX = clusters.Max(c => MathF.Abs(c.Pos.X) + c.Size / 2f);
        float maxZ = clusters.Max(c => MathF.Abs(c.Pos.Z) + c.Size / 2f);
        _out.WriteLine($"{clusters.Count} clusters, out to |x| {maxX:F0} m, |z| {maxZ:F0} m; the map covers {MetaGen.MaxWidth:F0} m");
        Assert.True(maxX <= MetaGen.MaxWidth && maxZ <= MetaGen.MaxHeight);
    }
}
