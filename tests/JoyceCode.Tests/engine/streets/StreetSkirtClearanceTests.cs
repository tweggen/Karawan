using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using engine.streets;
using engine.streets.generation;
using engine.world;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.streets;

/**
 * KAR-524: how deep may a ground street's collider reach below the road before it reaches into
 * the space of a structure passing under it - a tunnel, or a ramp dipping down to one? The ship
 * drives a tunnel at its road + SurfaceClearance, with a zero-height body (HoverModule), so a
 * skirt must end above that. Measured on the shipped cities: the vertical gap between every
 * ground street's (or ground junction's) surface and every structure's surface under it.
 */
public class StreetSkirtClearanceTests
{
    private readonly ITestOutputHelper _out;
    public StreetSkirtClearanceTests(ITestOutputHelper output) => _out = output;


    internal sealed record Gap(string City, StrokeKind UnderKind, bool UnderJunction, float Metres);


    internal static List<Gap> Measure(int maxCities)
    {
        var gaps = new List<Gap>();
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        foreach (var cd in clusters.Take(maxCities))
        {
            var store = StreetHarness.GenerateHeavyFirstReporting(cd.IdString, cd.Size,
                sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y)).Item1;
            var heights = ShippedTerrain.StreetHeightsOf(cd, store);
            var strokes = store.GetStrokes().ToList();
            var ground = strokes.Where(s => !StrokeKinds.IsStructure(s.Kind) && s.A.Level == 0 && s.B.Level == 0)
                .Select(s => (Stroke: s, Surface: RoadSurface.OfStroke(s, heights, Vector2.Zero)))
                .Where(x => x.Surface != null).ToList();
            var groundJunctions = store.GetStreetPoints()
                .Where(sp => sp.Level == 0 && sp.GetSectionArray().Count >= 3).ToList();

            foreach (var under in strokes.Where(s => StrokeKinds.IsStructure(s.Kind)))
            {
                if (RoadSurface.OfStroke(under, heights, Vector2.Zero) is not { } us) continue;
                var a = under.A.Pos; var b = under.B.Pos;
                float len = (b - a).Length();
                for (float d = 0f; d <= len; d += 0.5f)
                {
                    var p = a + (b - a) * (d / len);
                    float uh = us.SurfaceHeightAt(p);
                    foreach (var (s, ss) in ground)
                    {
                        if (s.A == under.A || s.A == under.B || s.B == under.A || s.B == under.B) continue;
                        if (!ss!.Value.IsOnCarriageway(p, 4f)) continue;
                        float gap = ss.Value.SurfaceHeightAt(p) - uh;
                        if (gap > 0f) gaps.Add(new Gap(cd.IdString, under.Kind, false, gap));
                    }
                    foreach (var sp in groundJunctions)
                    {
                        if (sp == under.A || sp == under.B) continue;
                        if ((sp.Pos - p).Length() > 10f) continue;
                        float gap = RoadSurface.HeightAtJunction(heights, sp) - uh;
                        if (gap > 0f) gaps.Add(new Gap(cd.IdString, under.Kind, true, gap));
                    }
                }
            }
        }
        return gaps;
    }


    [Fact]
    public void AGroundStreetIsSkirted_AStructureIsNot()
    {
        var a = new StreetPoint(); var b = new StreetPoint();
        var s = new Stroke { A = a, B = b, Kind = StrokeKind.Street };
        Assert.Equal(StreetSkirt.Depth, StreetSkirt.ThicknessFor(s));
        foreach (var kind in new[] { StrokeKind.Ramp, StrokeKind.Bridge, StrokeKind.Tunnel })
            Assert.Equal(StreetSkirt.StructureThickness, StreetSkirt.ThicknessFor(new Stroke { A = a, B = b, Kind = kind }));

        Assert.Equal(StreetSkirt.Depth, StreetSkirt.ThicknessFor(a));
        a.Level = 1;
        Assert.Equal(StreetSkirt.StructureThickness, StreetSkirt.ThicknessFor(a));
        Assert.Equal(StreetSkirt.StructureThickness, StreetSkirt.ThicknessFor(s));   // a street onto a deck
        a.Level = 0;
        Assert.Equal(StreetSkirt.StructureThickness, StreetSkirt.ThicknessFor(new Stroke { A = a, B = b, Kind = StrokeKind.Street, Level = 1 }));
        Assert.Equal(StreetSkirt.Depth, StreetSkirt.ThicknessFor(new Stroke { A = a, B = b, Kind = StrokeKind.ConnectorBridge }));   // a ground road
    }


    /**
     * The skirt has to end above a ship driving a structure under the street. The generator
     * refuses any structure closer than MinDeckClearance to the road above it; the ship rides
     * SurfaceClearance above its own road; half a metre of margin.
     */
    [Fact]
    public void TheSkirt_EndsAboveAShipUnderTheStreet()
    {
        Assert.True(StreetSkirt.Depth + global::engine.physics.HoverSurfaceProbe.SurfaceClearance + 0.5f
                    <= StructurePlacer.MinDeckClearance,
            $"a {StreetSkirt.Depth} m skirt reaches into the space of a ship in a tunnel {StructurePlacer.MinDeckClearance} m below");
        Assert.True(StreetSkirt.Depth >= 16f / 60f * 2f, "the skirt is thinner than two steps of the ship's descent");
    }


    [Fact]
    public void TheOperator_BuildsTheCollidersWithTheSkirt()
    {
        string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), ".."));
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "JoyceCode", "engine", "streets", "GenerateClusterStreetsOperator.cs"));
        Assert.Contains("generation.StreetSkirt.ThicknessFor(stroke))", src);
        Assert.Contains("generation.StreetSkirt.ThicknessFor(streetPoint))", src);
    }


    [Fact]
    [Trait("Category", "Perf")]
    public void MeasureTheGapUnderGroundStreets()
    {
        var gaps = Measure(70);
        foreach (var grp in gaps.GroupBy(g => (g.UnderKind, g.UnderJunction)))
        {
            var v = grp.Select(g => g.Metres).OrderBy(x => x).ToList();
            _out.WriteLine($"{grp.Key.UnderKind} under a {(grp.Key.UnderJunction ? "junction" : "street")}: n={v.Count} " +
                           $"min {v[0]:F2} p1 {v[(int)(v.Count * 0.01)]:F2} p5 {v[(int)(v.Count * 0.05)]:F2} median {v[v.Count / 2]:F2} max {v[^1]:F2}; " +
                           $"in the ship's band [1, 1 + skirt]: {v.Count(x => x >= 1f && x <= 1f + StreetSkirt.Depth)}");
        }
        foreach (var g in gaps.OrderBy(g => g.Metres).Take(5))
            _out.WriteLine($"  smallest: {g.City} {g.UnderKind} under {(g.UnderJunction ? "junction" : "street")} {g.Metres:F2} m");
        Assert.NotEmpty(gaps);
    }
}
