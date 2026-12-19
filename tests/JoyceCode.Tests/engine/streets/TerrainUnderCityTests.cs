using System;
using System.Collections.Generic;
using System.Numerics;
using engine.streets;
using engine.streets.generation;
using engine.world;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.streets;


/**
 * KAR-613 (CITY-3D ledger §2.1): the terrain stays below the city's own ground, and the hills
 * and valleys keep their shape (owner, 2026-12-19).
 *
 * Over GenerateClustersOperator's seventy "mydear" cities with grade separation, on
 * ShippedTerrain's conformed ground (ClusterConformElevationOperator.Grade on the real 20 m
 * grid, read back with the mesh's own two-triangle rule): every block is sampled on a 4 m grid
 * and the terrain compared with the drawn floor (BlockFloor + ClusterStreetHeight +
 * QuarterSidewalkOffset), once as graded and once with TerrainCeiling applied to the samples.
 */
public class TerrainUnderCityTests
{
    private readonly ITestOutputHelper _out;
    public TerrainUnderCityTests(ITestOutputHelper output) => _out = output;

    private const float Grid = 4f, Rim = 5f;
    /**
     * The road reach that ships (TerrainCeiling.RoadReach). Measured over these seventy cities:
     *
     *   reach  carriageway  verge   open-ground samples lowered
     *   none   4.59 %       5.03 %  0
     *   0 m    0.32 %       3.40 %  3 079 (0.14 %), max 16.4 m  <- ships: the hills as with blocks alone
     *   6 m    0.13 %       2.07 %  10 270 (0.45 %), max 19.2 m
     *   20 m   0 %          0 %     53 246 (2.35 %), max 40.5 m - the hillside beside a cutting, flattened
     */
    private static readonly float RoadReach = new TerrainCeiling(Array.Empty<Quarter>(), Vector2.Zero).RoadReach;
    private static readonly Vector2 OwnersSpot = new(-42.57f, 24.58f);
    private static readonly float Step = MetaGen.FragmentSize / MetaGen.GroundResolution;

    private static readonly object _lo = new();
    private static readonly Dictionary<bool, Measured> _measured = new();


    private sealed class Variant
    {
        internal int Points, Buried, RimPoints, RimBuried;
        internal List<float> Burial = new();
    }


    private sealed class Measured
    {
        internal Variant Graded = new(), Clamped = new();
        /** Terrain against the carriageway (ground strokes), and against the verge beside it where no block is (the walking lanes, at road height). */
        internal Variant RoadGraded = new(), RoadClamped = new(), VergeGraded = new(), VergeClamped = new();
        internal string OwnersSpotRoad = "no road within 60 m";
        internal int Cities, Blocks;
        internal int SamplesSeen, SamplesLowered;
        internal List<float> Lowered = new();
        /** Samples lowered that lie outside every block's ring - the hills the clamp touches. */
        internal int LoweredOutsideBlocks;
        internal List<float> LoweredOutside = new();
        /** Of those: under a carriageway (within its half width plus a metre), and open ground. */
        internal int LoweredUnderRoad, LoweredOpen;
        internal List<float> LoweredOpenBy = new();
        /** The owner's report: terrain over the kerb at about (-42.6, 24.6) in Yelukhdidru. */
        internal string OwnersSpot = "not on any block";
    }


    /**
     * @param all the seventy cities (a quarter of an hour), or the gate's few: Yelukhdidru, the
     *     owner's city, and the first three of the list.
     */
    private static Measured World(bool all)
    {
        lock (_lo)
        {
            if (_measured.TryGetValue(all, out var cached)) return cached;
            var m = new Measured();
            var op = new GenerateClustersOperator("mydear");
            op._generateClusterList(null, out var clusters);
            int index = -1;
            foreach (var cd in clusters)
            {
                ++index;
                if (!all && index >= 3 && cd.Name != "Yelukhdidru") continue;
                var (store, _) = StreetHarness.GenerateHeavyFirstReporting(
                    cd.IdString, cd.Size,
                    sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y));
                cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, store);
                var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString).GetQuarters();
                var origin = new Vector2(cd.Pos.X, cd.Pos.Z);
                var ceiling = new TerrainCeiling(quarters, store.GetStrokes(), cd.StreetHeightSource, origin) { RoadReach = RoadReach };
                ++m.Cities;

                var rings = new List<List<Vector2>>();
                foreach (var q in quarters)
                {
                    if (q.IsInvalid()) continue;
                    var ring = new List<Vector2>();
                    foreach (var d in q.GetDelims()) ring.Add(d.StartPoint);
                    rings.Add(ring);
                }

                var roads = new List<(Vector2 A, Vector2 B, float Half)>();
                foreach (var st in store.GetStrokes())
                    roads.Add((st.A.Pos, st.B.Pos, st.StreetWidth() / 2f + 1f));

                bool UnderRoad(Vector2 plan)
                {
                    foreach (var (a, b, half) in roads)
                    {
                        var ab = b - a;
                        float t = Math.Clamp(Vector2.Dot(plan - a, ab) / Math.Max(1e-8f, ab.LengthSquared()), 0f, 1f);
                        if ((plan - (a + t * ab)).LengthSquared() <= half * half) return true;
                    }
                    return false;
                }

                bool InAnyBlock(Vector2 plan)
                {
                    foreach (var r in rings) if (DrawnBlockFloor.Contains(r, plan)) return true;
                    return false;
                }

                var graded = ShippedTerrain.ConformedOf(cd, store);
                var clamped = ShippedTerrain.ConformedOf(cd, store, (x, z, h) =>
                {
                    float c = ceiling.At(new Vector2(x, z), Step);
                    lock (m)
                    {
                        ++m.SamplesSeen;
                        if (h > c)
                        {
                            ++m.SamplesLowered;
                            m.Lowered.Add(h - c);
                            if (!InAnyBlock(new Vector2(x, z) - origin))
                            {
                                ++m.LoweredOutsideBlocks;
                                m.LoweredOutside.Add(h - c);
                                if (UnderRoad(new Vector2(x, z) - origin)) ++m.LoweredUnderRoad;
                                else
                                {
                                    ++m.LoweredOpen;
                                    m.LoweredOpenBy.Add(h - c);
                                }
                            }
                        }
                    }
                    return Math.Min(h, c);
                });

                /*
                 * The owner stood on the road; the terrain rose over the kerb beside it. The
                 * worst terrain-over-floor on any block within 60 m of the spot.
                 */
                var spot = OwnersSpot - origin;
                float worstToday = float.NegativeInfinity, worstNow = float.NegativeInfinity;
                foreach (var q in quarters)
                {
                    if (q.IsInvalid()) continue;
                    var box = q.AABB;
                    if (box.BB.X < spot.X - 60f || box.AA.X > spot.X + 60f || box.BB.Z < spot.Y - 60f || box.AA.Z > spot.Y + 60f) continue;
                    var spotFloor = BlockFloor.Of(q);
                    if (spotFloor == null) continue;
                    var spotRing = new List<Vector2>();
                    foreach (var d in q.GetDelims()) spotRing.Add(d.StartPoint);
                    for (float dx = -60f; dx <= 60f; dx += 1f)
                    for (float dz = -60f; dz <= 60f; dz += 1f)
                    {
                        var pp = spot + new Vector2(dx, dz);
                        if (dx * dx + dz * dz > 3600f || !DrawnBlockFloor.Contains(spotRing, pp)) continue;
                        if (!spotFloor.TryHeightAt(pp, out float sg)) continue;
                        float pv = sg + MetaGen.ClusterStreetHeight + MetaGen.QuarterSidewalkOffset;
                        worstToday = Math.Max(worstToday, graded.HeightAt(cd.Pos.X + pp.X, cd.Pos.Z + pp.Y) - pv);
                        worstNow = Math.Max(worstNow, clamped.HeightAt(cd.Pos.X + pp.X, cd.Pos.Z + pp.Y) - pv);
                    }
                }
                if (!float.IsNegativeInfinity(worstToday))
                {
                    m.OwnersSpot = $"{cd.Name}: the terrain stands at most {worstToday:+0.00;-0.00} m against the block floor within 60 m today, "
                                   + $"{worstNow:+0.00;-0.00} m with the ceiling";
                }

                /*
                 * The carriageways and their verges, every 2 m.
                 */
                float roadToday = float.NegativeInfinity, roadNow = float.NegativeInfinity;
                foreach (var st in store.GetStrokes())
                {
                    if (StrokeKinds.IsStructure(st.Kind)) continue;
                    var rs = RoadSurface.OfStroke(st, cd.StreetHeightSource, Vector2.Zero);
                    if (rs is not { } road) continue;
                    var u = st.Unit;
                    var n = new Vector2(-u.Y, u.X);
                    float half = st.StreetWidth() / 2f;
                    float len = st.Length;
                    for (float a = 1f; a < len - 1f; a += 2f)
                    for (float w = -half - 2f; w <= half + 2f; w += 1f)
                    {
                        var pp = st.A.Pos + u * a + n * w;
                        bool verge = Math.Abs(w) > half;
                        if (verge && InAnyBlock(pp)) continue;
                        var onRoad = st.A.Pos + u * a + n * Math.Clamp(w, -half, half);
                        float surface = road.SurfaceHeightAt(onRoad);
                        float tg = graded.HeightAt(cd.Pos.X + pp.X, cd.Pos.Z + pp.Y) - surface;
                        float tc = clamped.HeightAt(cd.Pos.X + pp.X, cd.Pos.Z + pp.Y) - surface;
                        _take(verge ? m.VergeGraded : m.RoadGraded, tg, false);
                        _take(verge ? m.VergeClamped : m.RoadClamped, tc, false);
                        if ((pp - spot).LengthSquared() <= 3600f)
                        {
                            roadToday = Math.Max(roadToday, tg);
                            roadNow = Math.Max(roadNow, tc);
                        }
                    }
                }
                if (!float.IsNegativeInfinity(roadToday))
                {
                    m.OwnersSpotRoad = $"{cd.Name}: terrain at most {roadToday:+0.00;-0.00} m against the road or verge within 60 m today, {roadNow:+0.00;-0.00} m with the ceiling";
                }

                foreach (var q in quarters)
                {
                    if (q.IsInvalid()) continue;
                    var floor = BlockFloor.Of(q);
                    if (floor == null) continue;
                    ++m.Blocks;
                    var ring = new List<Vector2>();
                    foreach (var d in q.GetDelims()) ring.Add(d.StartPoint);
                    var box = q.AABB;
                    for (float x = MathF.Floor(box.AA.X / Grid) * Grid; x <= box.BB.X; x += Grid)
                    for (float z = MathF.Floor(box.AA.Z / Grid) * Grid; z <= box.BB.Z; z += Grid)
                    {
                        var plan = new Vector2(x, z);
                        if (!DrawnBlockFloor.Contains(ring, plan)) continue;
                        if (!floor.TryHeightAt(plan, out float ground)) continue;
                        float pavement = ground + MetaGen.ClusterStreetHeight + MetaGen.QuarterSidewalkOffset;
                        bool rim = _distanceToRing(ring, plan) <= Rim;
                        _take(m.Graded, graded.HeightAt(cd.Pos.X + x, cd.Pos.Z + z) - pavement, rim);
                        _take(m.Clamped, clamped.HeightAt(cd.Pos.X + x, cd.Pos.Z + z) - pavement, rim);
                    }
                }
            }

            _measured[all] = m;
            return m;
        }
    }


    private static void _take(Variant v, float above, bool rim)
    {
        ++v.Points;
        if (rim) ++v.RimPoints;
        if (above <= 0f) return;
        ++v.Buried;
        if (rim) ++v.RimBuried;
        v.Burial.Add(above);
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


    private static string _describe(Variant v)
    {
        string depth = v.Burial.Count == 0 ? "none"
            : $"median {DrawnBlockFloor.Percentile(v.Burial, 0.5f):F2} m, p90 {DrawnBlockFloor.Percentile(v.Burial, 0.9f):F2} m, max {DrawnBlockFloor.Percentile(v.Burial, 1f):F2} m";
        return $"area buried {100.0 * v.Buried / Math.Max(1, v.Points):F2} % ({v.Buried} of {v.Points}), "
               + $"kerb rim (<= {Rim} m) buried {100.0 * v.RimBuried / Math.Max(1, v.RimPoints):F2} %; depth {depth}";
    }


    private void _report(Measured m)
    {
        _out.WriteLine($"{m.Cities} cities, {m.Blocks} blocks, sampled every {Grid} m; road reach {RoadReach} m.");
        _out.WriteLine($"  graded (today): {_describe(m.Graded)}");
        _out.WriteLine($"  with the ceiling: {_describe(m.Clamped)}");
        string L(List<float> v) => v.Count == 0 ? "none"
            : $"median {DrawnBlockFloor.Percentile(v, 0.5f):F2} m, p90 {DrawnBlockFloor.Percentile(v, 0.9f):F2} m, max {DrawnBlockFloor.Percentile(v, 1f):F2} m";
        _out.WriteLine($"  terrain samples graded: {m.SamplesSeen}, lowered {m.SamplesLowered} ({100.0 * m.SamplesLowered / Math.Max(1, m.SamplesSeen):F2} %), by {L(m.Lowered)}");
        _out.WriteLine($"  of those outside every block (within one cell of a floor): {m.LoweredOutsideBlocks}, by {L(m.LoweredOutside)}");
        _out.WriteLine($"    under a carriageway: {m.LoweredUnderRoad}; open ground: {m.LoweredOpen}, by {L(m.LoweredOpenBy)}");
        _out.WriteLine($"  the owner's spot (-42.6, 24.6): {m.OwnersSpot}");
        _out.WriteLine($"  the owner's spot, roads: {m.OwnersSpotRoad}");
        _out.WriteLine($"  carriageway, graded: {_describe(m.RoadGraded)}");
        _out.WriteLine($"  carriageway, with the ceiling: {_describe(m.RoadClamped)}");
        _out.WriteLine($"  verge (2 m, no block), graded: {_describe(m.VergeGraded)}");
        _out.WriteLine($"  verge (2 m, no block), with the ceiling: {_describe(m.VergeClamped)}");
    }


    /**
     * The gate, on Yelukhdidru and three more cities: nothing above a block floor, the roads
     * far better than graded, the hills left alone.
     */
    [Fact]
    public void TheTerrainStaysBelowTheBlockFloors_AndTheHillsKeepTheirShape()
    {
        var m = World(false);
        _report(m);
        Assert.True(m.Graded.Buried > 0, "the graded terrain no longer buries anything - the measurement lost its subject");
        Assert.Equal(0, m.Clamped.Buried);
        Assert.True(m.RoadClamped.Buried * 5 < m.RoadGraded.Buried, $"carriageway: {_describe(m.RoadClamped)} against {_describe(m.RoadGraded)}");
        Assert.True(m.VergeClamped.Buried <= m.VergeGraded.Buried, $"verge: {_describe(m.VergeClamped)}");
        Assert.True(m.LoweredOpen < 0.005 * m.SamplesSeen, $"{m.LoweredOpen} of {m.SamplesSeen} open-ground samples lowered");
    }


    /**
     * The measurement over all seventy cities - a quarter of an hour, so not in CI.
     */
    [Fact]
    [Trait("Category", "Perf")]
    public void OverTheSeventyCities()
    {
        var m = World(true);
        _report(m);
        Assert.True(m.Graded.Buried > 0, "the graded terrain no longer buries anything - the measurement lost its subject");
        // Nothing of the terrain stands above a block floor any more, kerb rim included.
        Assert.Equal(0, m.Clamped.Buried);
        // The roads: what a 20 m grid cannot cut without flattening the hillside beside a
        // cutting stays - measured 0.32 % of the carriageway (from 4.59 %) and 3.40 % of the
        // verge (from 5.03 %). Pinned with headroom, so that a regression shows.
        Assert.True(m.RoadClamped.Buried < 0.005 * m.RoadClamped.Points, $"carriageway: {_describe(m.RoadClamped)}");
        Assert.True(m.VergeClamped.Buried < 0.04 * m.VergeClamped.Points, $"verge: {_describe(m.VergeClamped)}");
        // The hills keep their shape: open ground (no block, no carriageway) is lowered only
        // within one cell of a floor, and rarely - measured 3 079 of 2.26 million samples.
        Assert.True(m.LoweredOpen < 0.005 * m.SamplesSeen,
            $"{m.LoweredOpen} of {m.SamplesSeen} open-ground samples lowered");
    }
}
