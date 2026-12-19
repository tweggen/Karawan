using System;
using System.Collections.Generic;
using System.Numerics;
using engine.streets;
using engine.streets.generation;
using engine.world;
using nogame.cities;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.streets;


/**
 * KAR-612: the trees stand on the drawn block floor, over the shipped world.
 *
 * The owner saw trees hovering, some barely reaching the ground. GenerateTreesOperator gave
 * every tree of an estate one height: the block's fitted pad (Quarter.GroundHeightAt) at the
 * estate's centre, plus 2.15. The drawn floor is the block's cap (BlockFloor), which is not
 * that plane, and the estate slopes. Now each tree takes BuildingFooting.FloorHeightAt at its
 * own position (TreePlacement).
 *
 * Measured here against DrawnBlockFloor - an independent reading of the mesh the floor is
 * emitted as - over GenerateClustersOperator's seventy "mydear" cities with grade separation
 * (the shipped city), on ShippedTerrain's relaxed heights, and as a control on flat ground.
 */
public class TreePlacementWorldTests
{
    private readonly ITestOutputHelper _out;
    public TreePlacementWorldTests(ITestOutputHelper output) => _out = output;

    private static readonly object _lo = new();
    private static readonly Dictionary<bool, Measured> _measured = new();


    private sealed class Measured
    {
        internal int Trees, OffTheCap, Forests;
        /**
         * Trees the independent reading of the mesh finds no triangle under: on the block's
         * edge line (the estate's outline is rounded to the decimetre; these take the kerb's
         * height), inside the block where BlockFloor answers but the reader's vertex filter
         * misses the triangle, and anything else.
         */
        internal int OffAtTheKerb, OffInsideFloorAnswers, OffOther;
        /** Tree height minus the drawn floor under it: today's, and the old rule's. */
        internal List<float> Now = new(), Old = new();
    }


    private static Measured World(bool terrain)
    {
        lock (_lo)
        {
            if (_measured.TryGetValue(terrain, out var cached)) return cached;
            var m = new Measured();

            var op = new GenerateClustersOperator("mydear");
            op._generateClusterList(null, out var clusters);
            foreach (var cd in clusters)
            {
                var (store, _) = StreetHarness.GenerateHeavyFirstReporting(
                    cd.IdString, cd.Size,
                    sp => terrain ? ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y) : cd.AverageHeight);
                cd.StreetHeightSource = terrain
                    ? ShippedTerrain.StreetHeightsOf(cd, store)
                    : new FlatStreetHeight(cd);
                var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString);

                var rnd = new global::builtin.tools.RandomSource($"trees-{cd.IdString}");
                var trees = new List<TreePlacement.Tree>();
                foreach (var q in quarters.GetQuarters())
                {
                    if (q.IsInvalid()) continue;
                    var cap = DrawnBlockFloor.CapOf(q);
                    foreach (var est in q.GetEstates())
                    {
                        if (est.GetBuildings().Count > 0) continue;
                        var c = est.GetCenter();
                        float old = q.GroundHeightAt(new Vector2(c.X, c.Z))
                                    + MetaGen.ClusterStreetHeight + MetaGen.QuarterSidewalkOffset;
                        trees.Clear();
                        if (TreePlacement.Plant(q, est, rnd, trees)) ++m.Forests;
                        foreach (var t in trees)
                        {
                            ++m.Trees;
                            float? drawn = DrawnBlockFloor.SurfaceAt(cap, new Vector2(t.Position.X, t.Position.Z));
                            if (drawn is not { } d)
                            {
                                ++m.OffTheCap;
                                var pt = new Vector2(t.Position.X, t.Position.Z);
                                var ring = new List<Vector2>();
                                foreach (var dl in q.GetDelims()) ring.Add(dl.StartPoint);
                                if (DrawnBlockFloor.Contains(ring, pt))
                                {
                                    if (BlockFloor.Of(q)?.TryHeightAt(pt, out _) == true) ++m.OffInsideFloorAnswers;
                                    else ++m.OffOther;
                                }
                                else if (_distanceToRing(ring, pt) <= 0.5f) ++m.OffAtTheKerb;
                                else ++m.OffOther;
                                continue;
                            }
                            m.Now.Add(t.Position.Y - d);
                            m.Old.Add(old - d);
                        }
                    }
                }
            }

            _measured[terrain] = m;
            return m;
        }
    }


    private static float _distanceToRing(List<Vector2> ring, in Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i < ring.Count; ++i)
        {
            var a = ring[i];
            var ab = ring[(i + 1) % ring.Count] - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / Math.Max(1e-8f, ab.LengthSquared()), 0f, 1f);
            best = Math.Min(best, (p - (a + t * ab)).Length());
        }
        return best;
    }


    private static string _describe(List<float> v)
    {
        if (v.Count == 0) return "none";
        var floats = v.FindAll(x => x > 0f);
        var sinks = v.FindAll(x => x < 0f).ConvertAll(x => -x);
        string D(List<float> s) => s.Count == 0 ? "none"
            : $"{s.Count} ({100.0 * s.Count / v.Count:F1} %), median {DrawnBlockFloor.Percentile(s, 0.5f):F2} m, "
              + $"p90 {DrawnBlockFloor.Percentile(s, 0.9f):F2} m, max {DrawnBlockFloor.Percentile(s, 1f):F2} m";
        int offBy10cm = v.FindAll(x => Math.Abs(x) > 0.1f).Count;
        return $"float {D(floats)}; sink {D(sinks)}; off by > 0.1 m: {offBy10cm} ({100.0 * offBy10cm / v.Count:F1} %)";
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryTreeStandsOnTheDrawnFloor(bool terrain)
    {
        var m = World(terrain);
        _out.WriteLine($"{(terrain ? "terrain" : "flat")} city: {m.Trees} trees, {m.Forests} forests, {m.OffTheCap} off the cap.");
        _out.WriteLine($"  off the cap: {m.OffAtTheKerb} on the block's edge line, {m.OffInsideFloorAnswers} inside where BlockFloor answers, {m.OffOther} other.");
        _out.WriteLine($"  old rule (pad at the estate centre): {_describe(m.Old)}");
        _out.WriteLine($"  now (FloorHeightAt per tree):        {_describe(m.Now)}");

        Assert.True(m.Trees > 1000, $"only {m.Trees} trees planted");
        float worst = 0f;
        foreach (var x in m.Now) worst = Math.Max(worst, Math.Abs(x));
        Assert.True(worst < 0.01f, $"a tree stands {worst:F3} m off the drawn floor: {_describe(m.Now)}");
        // Every tree is planted inside its estate, so on its block's floor or at its kerb.
        Assert.Equal(0, m.OffOther);
    }
}
