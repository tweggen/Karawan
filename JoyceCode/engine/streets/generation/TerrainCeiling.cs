using System;
using System.Collections.Generic;
using System.Numerics;

namespace engine.streets.generation;


/**
 * KAR-613 (CITY-3D ledger §2.1): how high the terrain may stand at a sample so that it stays
 * below the city's own ground - the drawn block floors, pavement rim included.
 *
 * The terrain is a 20 m grid; ClusterConformElevationOperator grades it toward the roads, but
 * at a block's depth the grading is only about half done, so the terrain rose through the
 * floor: 18-25 % of block area and 3-7 % of the kerb rim (§2.1, §7j). The owner: keep the
 * terrain below the city's own ground without sacrificing the hills and valleys. So only a
 * sample near built ground is lowered, and only to below it; every other sample keeps the
 * height the noise and the grading gave it.
 *
 * **Sound over the terrain mesh, not only at the samples.** The terrain is drawn as two
 * triangles per grid cell (CacheEntry.GetElevationPixelAt), so a point of a block lies in a
 * triangle whose three corners are each at most one cell away from it in X and in Z. A sample
 * whose height is at most the floor's LOWEST point over the square one cell around it
 * (BlockFloor.TryBoundsOver, exact) therefore keeps every triangle it is a corner of below the
 * floor wherever that triangle meets the block: the triangle's surface is never above its
 * highest corner.
 *
 * Heights are pavement heights: the floor's ground plus MetaGen.ClusterStreetHeight plus
 * MetaGen.QuarterSidewalkOffset, minus Margin so that the two surfaces never fight.
 *
 * **And the roads, less strictly.** Every ground carriageway (not a Ramp, Bridge or Tunnel:
 * those are decks and cuttings of their own) and the Verge beside it, where the walking lane
 * of a road with no block runs at road height, caps the samples ON it (RoadReach, 0 m): the
 * graded terrain stood above 4.6 % of the carriageway and 5 % of such verges, and stands above
 * 0.32 % and 3.4 % after. The full cell the block floors use would clear the rest, but beside
 * a road in a cutting it pulls the hillside down to road level a cell wide - 53 000 open-ground
 * samples, up to 40 m - which is the owner's hills; what is left is the 20 m grid's, for a
 * retaining wall or a finer grid (ledger §2.1) to take. The road's lowest point over what a
 * sample reaches is read off RoadSurface along that stretch, the surface planar on each piece.
 */
public sealed class TerrainCeiling
{
    /** How far below the drawn floor the terrain is kept, so that the depth test never fights. */
    public const float Margin = 0.05f;

    private readonly List<(Quarter Q, BlockFloor Floor, float X0, float Z0, float X1, float Z1)> _blocks = new();
    private readonly Vector2 _v2Origin;

    /** How far beside a carriageway the walking lane of a road with no block runs. */
    public const float Verge = 2f;

    private readonly List<(Stroke S, RoadSurface Road, float Half, float X0, float Z0, float X1, float Z1)> _roads = new();

    public int RoadCount => _roads.Count;

    /**
     * How far a sample reaches for the roads' heights, in place of the block floors' full cell.
     * A full cell keeps the whole mesh off every road, but beside a road in a cutting it pulls
     * the hillside down to road level a cell wide (measured: 53 000 open-ground samples, up to
     * 40 m) - the owner's hills. See TerrainUnderCityTests for what each reach leaves.
     */
    public float RoadReach { get; init; } = 0f;


    public int BlockCount => _blocks.Count;


    /**
     * @param v2Origin the cluster's centre in world X/Z: quarters are in cluster coordinates.
     */
    public TerrainCeiling(IEnumerable<Quarter> quarters, in Vector2 v2Origin)
        : this(quarters, null, null, v2Origin)
    {
    }


    /**
     * @param strokes the city's strokes, for the carriageways; null for blocks only.
     * @param heightSource the street heights the roads are drawn at.
     */
    public TerrainCeiling(IEnumerable<Quarter> quarters, IEnumerable<Stroke> strokes,
        IStreetHeightSource heightSource, in Vector2 v2Origin)
    {
        _v2Origin = v2Origin;
        if (strokes != null && heightSource != null)
        {
            foreach (var st in strokes)
            {
                if (st == null || StrokeKinds.IsStructure(st.Kind)) continue;
                var rs = RoadSurface.OfStroke(st, heightSource, Vector2.Zero);
                if (rs is not { } road) continue;
                float reachOut = st.StreetWidth() / 2f + Verge;
                Vector2 a = st.A.Pos, b = st.B.Pos;
                _roads.Add((st, road, st.StreetWidth() / 2f,
                    Single.Min(a.X, b.X) - reachOut, Single.Min(a.Y, b.Y) - reachOut,
                    Single.Max(a.X, b.X) + reachOut, Single.Max(a.Y, b.Y) + reachOut));
            }
        }

        foreach (var q in quarters)
        {
            if (q == null || q.IsInvalid()) continue;
            var floor = BlockFloor.Of(q);
            if (floor == null) continue;
            var box = q.AABB;
            _blocks.Add((q, floor, box.AA.X, box.AA.Z, box.BB.X, box.BB.Z));
        }
    }


    /**
     * The highest the terrain may stand at the world position <paramref name="v2World"/>, for a
     * sample whose triangles reach <paramref name="reach"/> (one grid cell) in X and in Z; or
     * +infinity where no block floor is within that reach - the terrain there is left alone.
     */
    public float At(in Vector2 v2World, float reach)
    {
        var p = v2World - _v2Origin;
        float x0 = p.X - reach, x1 = p.X + reach, z0 = p.Y - reach, z1 = p.Y + reach;
        float ceiling = Single.PositiveInfinity;
        List<Vector3> square = null;
        foreach (var b in _blocks)
        {
            if (b.X1 < x0 || b.X0 > x1 || b.Z1 < z0 || b.Z0 > z1) continue;
            square ??= new List<Vector3>
            {
                new(x0, 0f, z0), new(x1, 0f, z0), new(x1, 0f, z1), new(x0, 0f, z1)
            };
            if (b.Floor.TryBoundsOver(square, out float lo, out _))
            {
                ceiling = Single.Min(ceiling, PavementOf(lo));
            }
        }

        foreach (var r in _roads)
        {
            if (r.X1 < x0 || r.X0 > x1 || r.Z1 < z0 || r.Z0 > z1) continue;
            float rr = Single.Min(reach, RoadReach);
            ceiling = Single.Min(ceiling, _roadLowOver(r.S, r.Road, r.Half, p.X - rr, p.Y - rr, p.X + rr, p.Y + rr));
        }

        return ceiling;
    }


    /**
     * The lowest road surface (minus Margin) over the stretch of one carriageway plus its
     * verges that the square [x0,x1] x [z0,z1] can reach, or +infinity if it reaches none.
     * The stretch is the square's corners projected onto the stroke's axis, clamped to the
     * stroke: a superset of what the square covers, so the answer is never too high.
     */
    private static float _roadLowOver(Stroke st, RoadSurface road, float half,
        float x0, float z0, float x1, float z1)
    {
        var u = st.Unit;
        var n = new Vector2(-u.Y, u.X);
        var a = st.A.Pos;
        float len = st.Length;
        float aLo = Single.MaxValue, aHi = Single.MinValue, wLo = Single.MaxValue, wHi = Single.MinValue;
        foreach (var c in new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) })
        {
            float along = Vector2.Dot(c - a, u), across = Vector2.Dot(c - a, n);
            aLo = Single.Min(aLo, along); aHi = Single.Max(aHi, along);
            wLo = Single.Min(wLo, across); wHi = Single.Max(wHi, across);
        }

        float reachOut = half + Verge;
        if (aHi < 0f || aLo > len || wHi < -reachOut || wLo > reachOut) return Single.PositiveInfinity;
        aLo = Single.Clamp(aLo, 0f, len);
        aHi = Single.Clamp(aHi, 0f, len);

        float low = Single.PositiveInfinity;
        int steps = Math.Max(1, (int)Single.Ceiling((aHi - aLo) / 5f));
        for (int i = 0; i <= steps; ++i)
        {
            float along = aLo + (aHi - aLo) * i / steps;
            foreach (float across in new[] { -half, 0f, half })
            {
                low = Single.Min(low, road.SurfaceHeightAt(a + u * along + n * across));
            }
        }

        return low - Margin;
    }


    /** The terrain height kept below a floor whose ground is <paramref name="ground"/>. */
    public static float PavementOf(float ground)
        => ground + world.MetaGen.ClusterStreetHeight + world.MetaGen.QuarterSidewalkOffset - Margin;
}
