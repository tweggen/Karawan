using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using engine.streets;
using engine.streets.generation;
using engine.world;
using nogame.cities;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.streets;


/**
 * KAR-614: what the city places stands on the drawn city, not on the terrain or the fitted
 * pad. Since KAR-613 the terrain lies under the block floors and roads, so a placement by
 * terrain height stands buried.
 *
 * Measured against DrawnBlockFloor (an independent reading of the floor mesh) over
 * GenerateClustersOperator's seventy "mydear" cities on ShippedTerrain's relaxed heights:
 * - the polytope (rest point) stand at an estate centre (PolytopePlacement);
 * - BuildingFooting.TryFloorHeightAt, the block-floor fallback of the walking height
 *   helpers (GoToStrategyPart, StreetRouteBuilder), at sample points over the blocks.
 */
public class CityPlacementWorldTests
{
    private readonly ITestOutputHelper _out;
    public CityPlacementWorldTests(ITestOutputHelper output) => _out = output;

    private static readonly object _lo = new();
    private static Measured _measured;


    private sealed class Measured
    {
        /** Stand height minus StandLift minus the drawn floor: today's, and the old rule's. */
        internal List<float> StandNow = new(), StandOld = new();
        internal int StandOffTheCap;

        /** TryFloorHeightAt minus the drawn pavement, at points the drawn cap covers. */
        internal List<float> FloorNow = new();
        /** Points the drawn cap covers where TryFloorHeightAt answered false. */
        internal int FloorMissed;
        /** Points off every block (beyond the ring) where TryFloorHeightAt answered true. */
        internal int FloorOffBlockAnswered, FloorOffBlockSamples;
    }


    private static Measured World()
    {
        lock (_lo)
        {
            if (null != _measured) return _measured;
            var m = new Measured();

            var op = new GenerateClustersOperator("mydear");
            op._generateClusterList(null, out var clusters);
            foreach (var cd in clusters)
            {
                var (store, _) = StreetHarness.GenerateHeavyFirstReporting(
                    cd.IdString, cd.Size,
                    sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y));
                cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, store);
                var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString);
                var all = quarters.GetQuarters();

                var rnd = new global::builtin.tools.RandomSource($"kar614-{cd.IdString}");
                foreach (var q in all)
                {
                    if (q.IsInvalid()) continue;
                    var cap = DrawnBlockFloor.CapOf(q);

                    foreach (var est in q.GetEstates())
                    {
                        if (est.GetBuildings().Count > 0) continue;
                        var c = est.GetCenter();
                        var p = new Vector2(c.X, c.Z);
                        float? drawn = DrawnBlockFloor.SurfaceAt(cap, p);
                        if (drawn is not { } d)
                        {
                            ++m.StandOffTheCap;
                            continue;
                        }
                        float now = PolytopePlacement.StandHeightOf(q, c)!.Value - PolytopePlacement.StandLift;
                        float old = q.GroundHeightAt(p) + 2.5f - PolytopePlacement.StandLift;
                        m.StandNow.Add(now - d);
                        m.StandOld.Add(old - d);
                    }

                    /*
                     * Sample points over the block's AABB, a little beyond it: inside the
                     * drawn cap the fallback must answer the cap; well off every block it
                     * must not answer at all.
                     */
                    var aabb = q.AABB;
                    for (int i = 0; i < 8; ++i)
                    {
                        var pt = new Vector2(
                            aabb.AA.X - 5f + rnd.GetFloat() * (aabb.BB.X - aabb.AA.X + 10f),
                            aabb.AA.Z - 5f + rnd.GetFloat() * (aabb.BB.Z - aabb.AA.Z + 10f));
                        bool answered = BuildingFooting.TryFloorHeightAt(all, pt, out float h);
                        float? drawn = DrawnBlockFloor.SurfaceAt(cap, pt);
                        if (drawn is { } d)
                        {
                            if (!answered) ++m.FloorMissed;
                            else m.FloorNow.Add(h - d);
                        }
                    }
                }

                /*
                 * Off every block: points more than 3 m from any block's AABB answer false.
                 */
                for (int i = 0; i < 200; ++i)
                {
                    var pt = new Vector2(
                        (rnd.GetFloat() - 0.5f) * cd.Size, (rnd.GetFloat() - 0.5f) * cd.Size);
                    bool nearABlock = false;
                    foreach (var q in all)
                    {
                        var a = q.AABB;
                        if (pt.X > a.AA.X - 3f && pt.X < a.BB.X + 3f && pt.Y > a.AA.Z - 3f && pt.Y < a.BB.Z + 3f)
                        {
                            nearABlock = true;
                            break;
                        }
                    }
                    if (nearABlock) continue;
                    ++m.FloorOffBlockSamples;
                    if (BuildingFooting.TryFloorHeightAt(all, pt, out _)) ++m.FloorOffBlockAnswered;
                }
            }

            _measured = m;
            return m;
        }
    }


    private static string _describe(List<float> v)
    {
        if (v.Count == 0) return "none";
        var floats = v.FindAll(x => x > 0f);
        var sinks = v.FindAll(x => x < 0f).ConvertAll(x => -x);
        string D(List<float> s) => s.Count == 0 ? "none"
            : $"{s.Count} ({100.0 * s.Count / v.Count:F1} %), median {DrawnBlockFloor.Percentile(s, 0.5f):F2} m, "
              + $"max {DrawnBlockFloor.Percentile(s, 1f):F2} m";
        int off = v.FindAll(x => Math.Abs(x) > 0.1f).Count;
        return $"above {D(floats)}; below {D(sinks)}; off by > 0.1 m: {off} ({100.0 * off / v.Count:F1} %)";
    }


    [Fact]
    public void ThePolytopeStandsOnTheDrawnFloor()
    {
        var m = World();
        _out.WriteLine($"{m.StandNow.Count} estate centres on the drawn cap, {m.StandOffTheCap} off it.");
        _out.WriteLine($"  old (pad + 2.5): {_describe(m.StandOld)}");
        _out.WriteLine($"  now (floor + lift): {_describe(m.StandNow)}");

        Assert.True(m.StandNow.Count > 1000, $"only {m.StandNow.Count} estate centres measured");
        foreach (var x in m.StandNow)
        {
            Assert.InRange(x, -0.005f, 0.005f);
        }
    }


    [Fact]
    public void TheWalkingFallbackFindsTheBlockFloor_AndNothingOffTheBlocks()
    {
        var m = World();
        _out.WriteLine($"on the drawn cap: {m.FloorNow.Count} answered, {m.FloorMissed} missed; {_describe(m.FloorNow)}");
        _out.WriteLine($"off every block: {m.FloorOffBlockAnswered} of {m.FloorOffBlockSamples} answered.");

        Assert.True(m.FloorNow.Count > 10000, $"only {m.FloorNow.Count} samples on the cap");
        Assert.True(m.FloorOffBlockSamples > 100, $"only {m.FloorOffBlockSamples} samples off the blocks");
        Assert.Equal(0, m.FloorOffBlockAnswered);
        /*
         * The independent reader and BlockFloor differ on a hairline of points at the
         * triangle seams; a miss rate over 0.1 % would be a real hole.
         */
        Assert.True(m.FloorMissed <= m.FloorNow.Count / 1000,
            $"{m.FloorMissed} points on the drawn cap where the fallback found no floor");
        foreach (var x in m.FloorNow)
        {
            Assert.InRange(x, -0.005f, 0.005f);
        }
    }


    /**
     * The taxi's waiting passengers and guest stand on the city surface at their junction
     * (Loader.GetCitySurfaceHeightAt, exact there - CitySurface), not on the terrain: no
     * file of the taxi quest asks the terrain for a height.
     */
    [Fact]
    public void TheTaxiQuestAsksTheCitySurface_NotTheTerrain()
    {
        string root = global::engine.GameRoot.PathTo("JoyceCode");
        string taxi = Path.GetFullPath(Path.Combine(root, "..", "nogameCode", "nogame", "quests", "Taxi"));
        Assert.True(Directory.Exists(taxi), $"could not find the taxi quest at {taxi}");

        int nCity = 0;
        foreach (var f in Directory.GetFiles(taxi, "*.cs", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(f);
            Assert.DoesNotContain("GroundHeightAt(", source);
            Assert.DoesNotContain("GetWalkingPosAt(", source);
            Assert.DoesNotContain("GetWalkingHeightAt(", source);
            if (source.Contains("GetCitySurfaceHeightAt(")) ++nCity;
        }

        Assert.True(nCity >= 3, $"only {nCity} taxi files ask for the city surface");
    }
}
