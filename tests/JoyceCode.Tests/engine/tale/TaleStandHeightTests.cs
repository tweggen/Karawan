using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using engine.streets;
using engine.tale;
using engine.world;
using JoyceCode.Tests.engine.streets;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-544: where a TALE NPC stands at a street location, against the block floor drawn there.
 * The player stands on the drawn floor; an NPC standing below it is visibly sunk.
 */
public class TaleStandHeightTests
{
    private readonly ITestOutputHelper _out;
    public TaleStandHeightTests(ITestOutputHelper output) => _out = output;


    public static IEnumerable<object[]> Cities()
    {
        foreach (var (idString, size) in new[]
                 {
                     ("seed000", 500f), ("Yelukhdidru", 800f),
                     ("seed000", 1500f), ("Yelukhdidru", 3000f)
                 })
        {
            yield return new object[] { idString, size };
        }
    }


    internal sealed class Floors
    {
        private readonly List<(List<Vector2> Outline, List<(Vector3 a, Vector3 b, Vector3 c)> Tris)> _caps = new();

        public Floors(QuarterStore quarters)
        {
            foreach (var q in quarters.GetQuarters())
            {
                if (q.IsInvalid()) continue;
                var outline = GenerateClusterQuartersOperator.FloorOutlineOf(q, 0f, 0f);
                if (outline.Count < 3) continue;
                var tris = DrawnBlockFloor.CapOf(q);
                if (tris.Count == 0) continue;
                _caps.Add((outline.Select(v => new Vector2(v.X, v.Z)).ToList(), tris));
            }
        }

        /**
         * Every drawn block floor height under a plan position (a corner on an outline can
         * touch more than one block's cap). Bounding boxes first, then the triangles.
         */
        public List<float> AllAt(Vector2 p)
        {
            var hits = new List<float>();
            foreach (var (outline, tris) in _caps)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                foreach (var v in outline)
                {
                    minX = MathF.Min(minX, v.X); maxX = MathF.Max(maxX, v.X);
                    minY = MathF.Min(minY, v.Y); maxY = MathF.Max(maxY, v.Y);
                }
                if (p.X < minX - 0.01f || p.X > maxX + 0.01f || p.Y < minY - 0.01f || p.Y > maxY + 0.01f) continue;
                var h = DrawnBlockFloor.SurfaceAt(tris, p);
                if (h.HasValue) hits.Add(h.Value);
            }
            return hits;
        }
    }


    internal static (ClusterDesc Cd, SpatialModel Model, Floors Floors) City(string idString, float size)
    {
        var cd = StreetHarness.MakeCluster(idString, size);
        cd.AverageHeight = 20f;
        var strokes = StreetHarness.Generate(idString, size);
        cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, strokes);
        var quarters = StreetHarness.GenerateQuarters(cd, strokes, idString);

        var nav = new NavCluster { Id = idString };
        nav.Content = GenerateNavMapOperator.ContentOf(cd, strokes, quarters, nav);
        var model = SpatialModel.ExtractFrom(cd, quarters, strokes, nav);
        return (cd, model, new Floors(quarters));
    }


    /**
     * Every stand corner (EntryCandidates) of a reachable street location stands on the block
     * floor drawn under it. They all used to take the junction centre's height, deck level
     * included: before the fix, 66 of 3330 corners on Yelukhdidru/3000 stood more than 0.3 m
     * below the floor (worst -11.7 m) and 103 above it (worst +29.7 m). Unreachable locations
     * fall back to the junction itself and are skipped by role assignment; they are not
     * measured.
     */
    [Theory]
    [MemberData(nameof(Cities))]
    public void AStreetStandCornerIsOnTheDrawnFloor(string idString, float size)
    {
        var (cd, model, floors) = City(idString, size);
        var off = new List<float>();
        int noFloor = 0, several = 0;
        var worst = new List<(float D, Vector3 E, List<float> Hs, Vector3 Junction)>();
        int unreachable = model.Locations.Count(l => l.Type == "street_segment" && !l.IsPedestrianReachable);
        foreach (var loc in model.Locations.Where(l => l.Type == "street_segment" && l.IsPedestrianReachable))
        {
            foreach (var e in loc.EntryCandidates)
            {
                var hs = floors.AllAt(new Vector2(e.X - cd.Pos.X, e.Z - cd.Pos.Z));
                if (hs.Count == 0) { noFloor++; continue; }
                if (hs.Count > 1) several++;
                // Nearest of the floors it touches: a corner on a shared outline stands on one of them.
                float d = hs.Select(h => e.Y - h).OrderBy(MathF.Abs).First();
                off.Add(d);
                if (MathF.Abs(d) > 0.3f && worst.Count < 400) worst.Add((d, e, hs, loc.Position));
            }
        }
        _out.WriteLine($"{idString}/{size}: {several} corners touch more than one floor; {unreachable} street locations unreachable (not measured).");
        foreach (var w in worst.OrderBy(w => w.D).Take(12))
            _out.WriteLine($"  off {w.D:F2}: corner {w.E}, floors [{string.Join(", ", w.Hs.Select(h => h.ToString("F2")))}], junction {w.Junction}");
        off.Sort();
        _out.WriteLine($"{idString}/{size}: {off.Count} street stand corners over a floor, {noFloor} not. " +
                       $"Y - floor: min {off[0]:F2}, p05 {DrawnBlockFloor.Percentile(off, 0.05f):F2}, " +
                       $"median {DrawnBlockFloor.Percentile(off, 0.5f):F2}, p95 {DrawnBlockFloor.Percentile(off, 0.95f):F2}, " +
                       $"max {off[^1]:F2}; below -0.3: {off.Count(x => x < -0.3f)}, above +0.3: {off.Count(x => x > 0.3f)}");
        Assert.True(off.Count > 10, $"only {off.Count} corners measured");
        Assert.Equal(0, noFloor);
        Assert.True(MathF.Abs(off[0]) < 0.01f && MathF.Abs(off[^1]) < 0.01f,
            $"{idString}/{size}: a stand corner is {off[0]:F2} m to {off[^1]:F2} m off the drawn floor");
    }
}
