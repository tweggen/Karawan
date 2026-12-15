using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using builtin.modules.satnav.desc;
using DefaultEcs;
using engine;
using engine.navigation;
using engine.streets;
using engine.world;
using static engine.Logger;


namespace builtin.modules.satnav;

/**
 * Generate combined car + pedestrian navigation mesh.
 * Car lanes follow street centerlines (from Strokes).
 * Pedestrian lanes follow sidewalks (from Quarter boundaries).
 * Crossing lanes connect sidewalks across streets at intersections.
 */
public class GenerateNavMapOperator : engine.world.IWorldOperator
{
    private static readonly engine.Dc _dc = engine.Dc.Satnav;

    private const float MaxLaneLength = 50f;


    /**
     * The nav junction on a block's pavement corner.
     *
     * A quarter delimiter is a section corner OF a street junction and carries it, so the
     * exact junction height is available here - no need to sample the terrain near the
     * corner and hope. The pavement then meets the carriageway it runs beside, and the NPC
     * walking over it stands on the kerb the block's floor draws.
     *
     * The delimiter's StreetPoint IS the junction its corner stands on - see QuarterDelim,
     * where the corner, the junction and the stroke are one write. The block floor takes
     * the same junction, which is the point.
     *
     * Level 0 always: quarters are traced on the ground only, so a deck has no pavement to
     * walk on until something generates one.
     *
     * Here rather than inline in the operator because the operator needs a stroke store, a
     * quarter store and the container, and is not exercised - so inline is where the wrong
     * half of the delimiter would never be seen.
     *
     * @param v3ClusterPos
     *     Where the cluster's origin is in the world. Y is ignored.
     */
    internal static NavJunction SidewalkJunctionFor(
        QuarterDelim delim, Vector3 v3ClusterPos, IStreetHeightSource heightSource)
    {
        Vector3 v3Corner = new Vector3(delim.StartPoint.X, 0f, delim.StartPoint.Y)
                           + v3ClusterPos;

        return NavJunction.At(v3Corner, heightSource.GroundHeightAt(delim.StreetPoint));
    }


    /**
     * File a block's pavement corner under the junction it stands on.
     *
     * A crossing spans the carriageway AT a junction, between two of that junction's own
     * section points, so the corners a junction is asked about have to be its own.
     * The junction is the delimiter's own StreetPoint, which is the junction its corner
     * stands on - see QuarterDelim. Filing a corner under the junction at the far end of
     * its block's next edge, which is what this did before both that and the delimiter were
     * corrected, puts it in the list of a junction 70 to 97 m away that it does not touch.
     *
     * Written out here rather than inline because the operator needs a stroke store, a
     * quarter store and the container and is not exercised, and because the height (above)
     * and the crossing filing must name the SAME junction for a corner. Two inline reads of
     * a delimiter is how they came to differ in the first place.
     */
    internal static void FileCornerUnderItsJunction(
        QuarterDelim delim, NavJunction nj,
        IDictionary<int, List<NavJunction>> junctionsByStreetPoint,
        IDictionary<int, StreetPoint> streetPointById)
    {
        StreetPoint sp = delim.StreetPoint;

        if (!junctionsByStreetPoint.TryGetValue(sp.Id, out var list))
        {
            list = new List<NavJunction>();
            junctionsByStreetPoint[sp.Id] = list;
        }

        if (!list.Contains(nj))
        {
            list.Add(nj);
        }

        streetPointById[sp.Id] = sp;
    }


    /**
     * KAR-580: the two kerb lines of a road with no pavement, each as its corner at the A end,
     * its corner at the B end and the unit plan direction away from the carriageway. A corner
     * is the section corner between this road and the arm next to it at that end - the same
     * point the crossing ring and any block corner there use. Null where an end has fewer than
     * two block arms.
     */
    internal static List<(Vector2 AtA, Vector2 AtB, Vector2 Outward)> VergeSidesOf(Stroke stroke)
    {
        var atA = _cornersBeside(stroke.A, stroke);
        var atB = _cornersBeside(stroke.B, stroke);
        if (atA == null || atB == null) return null;

        Vector2 a = stroke.A.Pos, ab = stroke.B.Pos - a;
        if (ab.LengthSquared() < 1e-6f) return null;
        float side(Vector2 c) => ab.X * (c.Y - a.Y) - ab.Y * (c.X - a.X);

        var left = Vector2.Normalize(new Vector2(-ab.Y, ab.X));
        var result = new List<(Vector2, Vector2, Vector2)>();
        foreach (float sign in new[] { 1f, -1f })
        {
            Vector2? ca = null, cb = null;
            foreach (var c in new[] { atA.Value.Item1, atA.Value.Item2 }) if (side(c) * sign > 0f) ca = c;
            foreach (var c in new[] { atB.Value.Item1, atB.Value.Item2 }) if (side(c) * sign > 0f) cb = c;
            if (ca == null || cb == null) continue;
            result.Add((ca.Value, cb.Value, left * sign));
        }
        return result;
    }


    private static (Vector2, Vector2)? _cornersBeside(StreetPoint sp, Stroke stroke)
    {
        var arms = BlockArmsOf(sp);
        int n = arms.Count;
        int i = arms.IndexOf(stroke);
        if (n < 2 || i < 0) return null;
        return (sp.SectionPointBetween(arms[(i - 1 + n) % n], stroke),
                sp.SectionPointBetween(stroke, arms[(i + 1) % n]));
    }


    /**
     * The pavement junction at a verge corner: the one already standing there (a block corner
     * of a neighbouring road, or the other road's verge), else a new one at the junction's
     * ground height as a block corner would have, filed under its junction for the crossings.
     */
    private static NavJunction _vergeCorner(Vector2 v2Corner, StreetPoint sp, Vector3 v3ClusterPos,
        IStreetHeightSource heightSource,
        Dictionary<(int, int), NavJunction> sidewalkJunctions, NavClusterContent ncc,
        SortedDictionary<int, List<NavJunction>> junctionsByStreetPoint,
        SortedDictionary<int, StreetPoint> streetPointById)
    {
        var key = ((int)(v2Corner.X * 10), (int)(v2Corner.Y * 10));
        if (!sidewalkJunctions.TryGetValue(key, out var nj))
        {
            nj = NavJunction.At(new Vector3(v2Corner.X, 0f, v2Corner.Y) + v3ClusterPos,
                heightSource.GroundHeightAt(sp));
            nj.OnVerge = true;
            sidewalkJunctions[key] = nj;
            ncc.Junctions.Add(nj);
        }

        if (!junctionsByStreetPoint.TryGetValue(sp.Id, out var list))
        {
            list = new List<NavJunction>();
            junctionsByStreetPoint[sp.Id] = list;
        }
        if (!list.Contains(nj)) list.Add(nj);
        streetPointById[sp.Id] = sp;
        return nj;
    }


    /**
     * KAR-580: the ring of pavement corners round a junction in arm order (corner i between
     * arms i-1 and i, null where there is none), with every corner filed under the junction
     * that the ring does not hold yet put into the sector between the two arms its angle
     * falls between - after that sector's own corner, ordered by angle among themselves. The
     * corners already in the ring keep their order, so with nothing extra filed the ring is
     * returned unchanged and an ordinary junction's crossings come out exactly as before.
     *
     * @param armAngles
     *     Each arm's angle at the junction, ascending as StreetPoint sorts its angle array.
     */
    internal static List<NavJunction> WithFiledCorners(List<NavJunction> cornersInArmOrder,
        IReadOnlyList<NavJunction> filed, IReadOnlyList<float> armAngles, Vector2 v2Junction, Vector2 v2Cluster)
    {
        int n = cornersInArmOrder.Count;
        var extra = new List<(NavJunction Nj, int Sector, float Into)>();
        foreach (var nj in filed)
        {
            if (cornersInArmOrder.Contains(nj)) continue;
            var v = new Vector2(nj.Position.X - v2Cluster.X, nj.Position.Z - v2Cluster.Y) - v2Junction;
            float theta = MathF.Atan2(v.Y, v.X);

            /*
             * Sector i runs counter-clockwise from arm i-1 to arm i; how far into it the
             * corner lies orders two corners in one sector.
             */
            int sector = 0;
            float into = 0f;
            for (int i = 0; i < n; i++)
            {
                float from = armAngles[(i - 1 + n) % n];
                float width = _ccw(from, armAngles[i]);
                if (width <= 0f) width = MathF.Tau;
                float d = _ccw(from, theta);
                if (d < width)
                {
                    sector = i;
                    into = d;
                    break;
                }
            }
            extra.Add((nj, sector, into));
        }
        if (extra.Count == 0) return cornersInArmOrder;

        var ring = new List<NavJunction>();
        for (int i = 0; i < n; i++)
        {
            if (cornersInArmOrder[i] != null) ring.Add(cornersInArmOrder[i]);
            foreach (var e in extra.Where(e => e.Sector == i).OrderBy(e => e.Into)) ring.Add(e.Nj);
        }
        return ring;
    }


    /**
     * The counter-clockwise angle from one direction to another, in [0, 2 pi).
     */
    private static float _ccw(float from, float to)
    {
        float d = (to - from) % MathF.Tau;
        return d < 0f ? d + MathF.Tau : d;
    }


    /**
     * The crossings at a junction of three or more arms, given its pavement corners in arm
     * order (corner i between arms i-1 and i; null where no block stands there): each
     * corner that exists to the next one that exists, round the junction.
     *
     * With every corner there this is one crossing per arm, between the two corners that
     * flank it. A corner is missing where the angle between two arms is not a block - the
     * open land outside the city, beyond a road on its edge - and there is no pavement to
     * cross to. The crossings on either side of it used to be dropped (KAR-574), so a
     * block whose every neighbour was outside the city had no crossing at all: the
     * triangle at the start of Yelukhdidru was an island of six junctions with no path to
     * the other 284. Now the walker crosses both carriageways, from the corner before the
     * missing one to the corner after it.
     *
     * Coincident corners (collinear arms) count once. Two corners make one crossing, one
     * or none make nothing.
     */
    internal static List<(NavJunction A, NavJunction B)> CrossingsAround(IReadOnlyList<NavJunction> cornersInArmOrder)
    {
        var present = new List<NavJunction>();
        foreach (var nj in cornersInArmOrder)
        {
            if (nj == null) continue;
            if (present.Count > 0 && present[^1] == nj) continue;
            present.Add(nj);
        }
        if (present.Count > 1 && present[^1] == present[0]) present.RemoveAt(present.Count - 1);

        var crossings = new List<(NavJunction, NavJunction)>();
        int m = present.Count;
        if (m < 2) return crossings;
        if (m == 2)
        {
            crossings.Add((present[0], present[1]));
            return crossings;
        }

        for (int k = 0; k < m; k++)
        {
            crossings.Add((present[k], present[(k + 1) % m]));
        }

        return crossings;
    }


    /**
     * The arms of a junction a pedestrian crossing may be drawn across, in the angle
     * array's own order.
     *
     * A crossing spans the carriageway between two pavement corners, and a ramp, bridge
     * or tunnel has neither pavement nor corner - so a crossing across one would put
     * walkers on a structure, and a crossing measured from one lands on a mitre that is
     * not a pavement corner at all. The block graph's own predicate decides, so that
     * "which arms bound a block" and "which arms may be crossed" are one rule.
     *
     * Every arm of every junction of every city with joyce.EnableGradeSeparation off.
     */
    internal static List<Stroke> BlockArmsOf(StreetPoint sp)
    {
        var arms = new List<Stroke>();
        foreach (var s in sp.GetAngleArray())
        {
            if (engine.streets.generation.BlockGraph.IsBlockEdge(s)) arms.Add(s);
        }

        return arms;
    }


    /**
     * Create bidirectional lanes between two junctions, subdividing if the
     * distance exceeds MaxLaneLength. Returns the number of lanes created.
     */
    /**
     * Which way a block's boundary ring turns in plan.
     *
     * Asked rather than assumed. Everything else about a block's geometry that needs a side
     * derives it this way too - see engine.streets.generation.SidewalkRing - because a fixed
     * hand is right only for as long as nobody changes the order QuarterGenerator traces in,
     * and the cost of being wrong is every pedestrian route in the city offset into the road.
     */
    internal static bool _isCcwInPlan(in List<QuarterDelim> delims)
    {
        float area2 = 0f;
        int n = delims.Count;
        for (int i = 0; i < n; ++i)
        {
            Vector2 a = delims[i].StartPoint, b = delims[(i + 1) % n].StartPoint;
            area2 += a.X * b.Y - b.X * a.Y;
        }

        return area2 > 0f;
    }


    /**
     * The unit vector, in plan, from an edge of the ring toward the block's interior.
     */
    internal static Vector3 _inwardOf(in Vector2 a, in Vector2 b, bool isCcw)
    {
        Vector2 d = b - a;
        float l = d.Length();
        if (!(l > 1e-4f))
        {
            return Vector3.Zero;
        }

        d /= l;
        Vector2 nrm = isCcw ? new Vector2(-d.Y, d.X) : new Vector2(d.Y, -d.X);

        return new Vector3(nrm.X, 0f, nrm.Y);
    }


    private static int _createBidirectionalLanes(
        NavJunction njA, NavJunction njB,
        TransportationType allowedType,
        NavClusterContent ncc)
        => _createBidirectionalLanes(njA, njB, allowedType, ncc, Vector3.Zero, null);


    /**
     * @param v3KerbSide
     *     Which side of the lane the pavement is on, or zero where there is no such side.
     *     Set on BOTH directions, because it is a property of the ground the lane covers
     *     and not of the direction anybody walks it - see NavLane.KerbSide.
     * @param roadSurface
     *     The carriageway this lane runs along, or null where it does not run along one.
     *     Set on BOTH directions and on every subdivision, for the same reason KerbSide is:
     *     it describes the ground, not the direction of travel - see NavLane.Surface.
     */
    private static int _createBidirectionalLanes(
        NavJunction njA, NavJunction njB,
        TransportationType allowedType,
        NavClusterContent ncc,
        in Vector3 v3KerbSide,
        in engine.streets.generation.RoadSurface? roadSurface)
    {
        float totalLength = Vector3.Distance(njA.Position, njB.Position);
        if (totalLength < 0.01f) return 0;

        List<NavJunction> junctions = new() { njA, njB };
        if (totalLength > MaxLaneLength)
        {
            int segmentCount = (int)Single.Ceiling(totalLength / MaxLaneLength);
            for (int i = 1; i < segmentCount; i++)
            {
                float t = (float)i / segmentCount;

                /*
                 * Ground and position together - see NavJunction.Between. An
                 * intermediate junction that kept the position and lost the ground would
                 * look right and drop every walker crossing it.
                 */
                NavJunction njIntermediate = NavJunction.Between(njA, njB, t);
                ncc.Junctions.Add(njIntermediate);
                junctions.Insert(i, njIntermediate);
            }
        }

        int count = 0;
        for (int i = 0; i < junctions.Count - 1; i++)
        {
            var njStart = junctions[i];
            var njEnd = junctions[i + 1];
            float segmentLength = Vector3.Distance(njStart.Position, njEnd.Position);

            NavLane nlForth = new()
            {
                Start = njStart,
                End = njEnd,
                Length = segmentLength,
                AllowedTypes = new TransportationTypeFlags(allowedType),
                KerbSide = v3KerbSide,
                Surface = roadSurface
            };
            njStart.StartingLanes.Add(nlForth);
            njEnd.EndingLanes.Add(nlForth);
            ncc.Lanes.Add(nlForth);

            NavLane nlBack = new()
            {
                Start = njEnd,
                End = njStart,
                Length = segmentLength,
                AllowedTypes = new TransportationTypeFlags(allowedType),
                KerbSide = v3KerbSide,
                Surface = roadSurface
            };
            njStart.EndingLanes.Add(nlBack);
            njEnd.StartingLanes.Add(nlBack);
            ncc.Lanes.Add(nlBack);
            count += 2;
        }

        return count;
    }


    /**
     * Create the content for the individual clusters below the top
     * level cluster.
     *
     * Car lanes are created from Strokes (street centerlines).
     * Pedestrian lanes are created from Quarter boundaries (sidewalks).
     * Crossing lanes connect sidewalk junctions at each intersection.
     */
    private Task<NavClusterContent> _createClusterNavContentAsync(ClusterDesc clusterDesc, NavCluster ncTop)
        => Task.FromResult(ContentOf(
            clusterDesc, clusterDesc.StrokeStore(), clusterDesc.QuarterStore(), ncTop));


    /**
     * The navigation content of one cluster, from its two stores.
     *
     * The stores are arguments rather than being asked for here because ClusterDesc's own
     * accessors trigger street generation through the I container and the cluster cache, so
     * as long as they were read in this method nothing in it could be driven at all - and
     * this is where a car lane learns which carriageway it runs along, which is exactly the
     * kind of claim that has to be checkable against a real generated city.
     */
    internal static NavClusterContent ContentOf(
        ClusterDesc clusterDesc, StrokeStore strokeStore, QuarterStore quarterStore,
        NavCluster ncTop)
    {
        Trace(_dc, $"Loading cluster {clusterDesc.Name}");

        NavClusterContent ncc = new NavClusterContent()
        {
            Cluster = ncTop
        };

        var heightSource = clusterDesc.StreetHeightSource;
        Vector2 v2Cluster = new(clusterDesc.Pos.X, clusterDesc.Pos.Z);

        /*
         * === Car Lanes (from Strokes) ===
         */
        SortedDictionary<int, NavJunction> dictJunctions = new();
        foreach (var streetPoint in strokeStore.GetStreetPoints())
        {
            /*
             * A car lane junction IS a street junction, so this is the one place that
             * can ask the height source for the exact answer rather than sampling the
             * terrain near it. Traffic then runs at the height of the road it is on,
             * cut and fill included, instead of near it.
             */
            float groundY = heightSource.GroundHeightAt(streetPoint)
                            + streetPoint.LevelElevation;

            /*
             * Navigation is world space, so unlike StreetPoint.Pos3 - which is the planar
             * octree key - this carries the junction's deck height.
             *
             * Two things then follow on their own, because lanes measure themselves with
             * Vector3.Distance and split themselves with Vector3.Lerp: a ramp's length is
             * its true sloped length rather than its plan length, so routing cannot get a
             * discount for climbing, and a long ramp's intermediate junctions land part
             * way up it. A street running downhill now gets the same treatment for the
             * same reason.
             */
            NavJunction nj = NavJunction.At(streetPoint.Pos3 + clusterDesc.Pos, groundY);
            dictJunctions[streetPoint.Id] = nj;
            ncc.Junctions.Add(nj);
        }

        int carLaneCount = 0;
        int skippedStrokes = 0;
        var strokes = strokeStore.GetStrokes();

        foreach (var stroke in strokes)
        {
            if (stroke.A.ClusterId != stroke.B.ClusterId)
            {
                Trace(_dc, $"NavMap {clusterDesc.Name}: Skipping cross-cluster bridge stroke ({stroke.A.ClusterId} → {stroke.B.ClusterId})");
                skippedStrokes++;
                continue;
            }

            if (!dictJunctions.TryGetValue(stroke.A.Id, out var njA))
            {
                Trace(_dc, $"NavMap {clusterDesc.Name}: Stroke missing start junction {stroke.A.Id}");
                skippedStrokes++;
                continue;
            }
            if (!dictJunctions.TryGetValue(stroke.B.Id, out var njB))
            {
                Trace(_dc, $"NavMap {clusterDesc.Name}: Stroke missing end junction {stroke.B.Id}");
                skippedStrokes++;
                continue;
            }

            try
            {
                /*
                 * The carriageway this stroke's lanes run along, built from the very four
                 * section points GenerateClusterStreetsOperator emits the road between -
                 * see RoadSurface.OfStroke. Without it a lane is a straight chord between
                 * two junction heights while the road under it is flat, ramp, flat, and
                 * anything drawn on the lane sinks into the road at one end.
                 */
                var roadSurface = engine.streets.generation.RoadSurface.OfStroke(
                    stroke, heightSource, v2Cluster);

                if (!roadSurface.HasValue)
                {
                    /*
                     * Warning rather than Trace: a lane with no carriageway falls back to a
                     * straight chord between its two junction heights, which looks right
                     * and is up to a metre inside the road. A category decides how much
                     * detail to keep, never whether a problem is reported.
                     */
                    Warning(_dc,
                        $"NavMap {clusterDesc.Name}: stroke {stroke.Sid} has no carriageway "
                        + "to run along, so anything drawn on its lanes will cut across the "
                        + "road rather than follow it.");
                }

                carLaneCount += _createBidirectionalLanes(
                    njA, njB, TransportationType.Car, ncc, Vector3.Zero, roadSurface);
            }
            catch (Exception e)
            {
                Trace(_dc, $"Exception adding car navlane in {clusterDesc.Name}: {e}");
                skippedStrokes++;
            }
        }

        /*
         * === Pedestrian Sidewalk Lanes (from Quarter boundaries) ===
         */
        int pedestrianLaneCount = 0;
        int crossingLaneCount = 0;

        // Position-keyed dictionary to deduplicate junctions at shared quarter corners.
        // Key: rounded position (1/10 unit precision) to merge coincident points.
        Dictionary<(int, int), NavJunction> sidewalkJunctions = new();

        /*
         * Which junction's pavement corners are which, for crossing generation.
         *
         * Sorted by junction id, as the car-lane junctions above are, so the order the
         * crossings come out in is a property of the cluster rather than of which block
         * the quarter store happened to trace first. A Dictionary would enumerate in
         * insertion order, which changes with the filing.
         */
        SortedDictionary<int, List<NavJunction>> junctionsByStreetPoint = new();
        SortedDictionary<int, StreetPoint> streetPointById = new();

        foreach (var quarter in quarterStore.GetQuarters())
        {
            if (quarter.IsInvalid()) continue;
            var delims = quarter.GetDelims();
            if (delims.Count < 3) continue;

            // Create or reuse a junction for each quarter corner
            List<NavJunction> quarterJunctions = new();
            for (int di = 0; di < delims.Count; di++)
            {
                var delim = delims[di];
                var key = ((int)(delim.StartPoint.X * 10), (int)(delim.StartPoint.Y * 10));

                if (!sidewalkJunctions.TryGetValue(key, out var nj))
                {
                    nj = SidewalkJunctionFor(delim, clusterDesc.Pos, heightSource);
                    sidewalkJunctions[key] = nj;
                    ncc.Junctions.Add(nj);
                }

                quarterJunctions.Add(nj);

                FileCornerUnderItsJunction(
                    delim, nj, junctionsByStreetPoint, streetPointById);
            }

            /*
             * Create sidewalk lanes along each quarter edge (wrapping last-first).
             *
             * Each carries which side of itself the block is on, so that a walker keeps to
             * the pavement whichever way round the block the route sends them. The block's
             * own winding decides it rather than a fixed hand, because nothing guarantees
             * the tracing order and the cost of assuming is a walker in the carriageway.
             */
            bool isCcw = _isCcwInPlan(delims);

            for (int i = 0; i < quarterJunctions.Count; i++)
            {
                var njA = quarterJunctions[i];
                var njB = quarterJunctions[(i + 1) % quarterJunctions.Count];
                if (njA == njB) continue;

                /*
                 * No road surface: a pavement lane is not on a carriageway. Its two ends
                 * are block corners, each at its own junction's height, and the block
                 * floor's outline is the straight segment between exactly those two - so
                 * the chord IS the kerb line and there is nothing here to correct.
                 */
                pedestrianLaneCount += _createBidirectionalLanes(
                    njA, njB, TransportationType.Pedestrian, ncc,
                    _inwardOf(delims[i].StartPoint,
                        delims[(i + 1) % delims.Count].StartPoint, isCcw),
                    null);
            }
        }

        /*
         * === Verge Lanes (KAR-580) ===
         *
         * A road no block runs along on either side has no pavement at all: through open land
         * between two parts of a city, or the one road into a loop of streets. Walkers could not
         * use it, and a block reached only that way was an island (13 of them on the shipped
         * world). Owner decision: such a road gets a walking lane along each side at the kerb
         * line, at road height on the graded verge, joined to the pavement corners at both
         * ends. Nothing new is drawn.
         *
         * Only roads of the block graph's 2-core: a dead-end spur stands inside a block that
         * goes round it, and the block's own pavement is the way to it.
         *
         * The verge corners are the section corners the crossings below look up, so a
         * crossing reaches them and a block corner already standing there is shared.
         */
        int vergeLaneCount = 0;
        {
            var core = engine.streets.generation.BlockGraph.TwoCoreOf(strokeStore);
            var paved = new HashSet<Stroke>();
            foreach (var quarter in quarterStore.GetQuarters())
            {
                if (quarter.IsInvalid()) continue;
                var delims = quarter.GetDelims();
                if (delims.Count < 3) continue;
                foreach (var delim in delims)
                {
                    if (delim.Stroke != null) paved.Add(delim.Stroke);
                }
            }

            foreach (var stroke in strokes)
            {
                if (!engine.streets.generation.BlockGraph.IsBlockEdge(stroke)) continue;
                if (stroke.A.ClusterId != stroke.B.ClusterId) continue;
                if (!core.Contains(stroke.A) || !core.Contains(stroke.B)) continue;
                if (paved.Contains(stroke)) continue;

                var sides = VergeSidesOf(stroke);
                if (sides == null) continue;

                foreach (var (v2AtA, v2AtB, v2Outward) in sides)
                {
                    var njA = _vergeCorner(v2AtA, stroke.A, clusterDesc.Pos, heightSource,
                        sidewalkJunctions, ncc, junctionsByStreetPoint, streetPointById);
                    var njB = _vergeCorner(v2AtB, stroke.B, clusterDesc.Pos, heightSource,
                        sidewalkJunctions, ncc, junctionsByStreetPoint, streetPointById);
                    if (njA == njB) continue;

                    vergeLaneCount += _createBidirectionalLanes(
                        njA, njB, TransportationType.Pedestrian, ncc,
                        new Vector3(v2Outward.X, 0f, v2Outward.Y), null);
                }
            }
        }

        /*
         * === Pedestrian Crossing Lanes ===
         * Create one crossing per arm at each junction:
         *   - Skip 2-arm junctions (straight roads, no crossing needed)
         *   - For 1-arm (dead-end): connect all sidewalk corners across the tip
         *   - For 3+ arms: one perpendicular crossing per arm, using the two
         *     section points that flank the arm (StreetPoint.SectionPointBetween); where
         *     a flanking corner is missing, across to the next corner there is
         *     (CrossingsAround, KAR-574)
         */
        foreach (var (spId, junctions) in junctionsByStreetPoint)
        {
            var sp = streetPointById[spId];
            var arms = BlockArmsOf(sp);
            int n = arms.Count;

            if (n == 0) continue;

            // Req 1: skip 2-arm (straight road), no crossing
            if (n == 2) continue;

            // 1-arm dead-end: just connect all sidewalk corners (usually 2)
            if (n == 1)
            {
                for (int i = 0; i < junctions.Count; i++)
                    for (int j = i + 1; j < junctions.Count; j++)
                        crossingLaneCount += _createBidirectionalLanes(
                            junctions[i], junctions[j], TransportationType.Pedestrian, ncc);
                continue;
            }

            /*
             * 3+ arms: the pavement corners around the junction, in arm order - corner i
             * between arms i-1 and i - and a crossing between each corner and the next.
             * With every corner there, that is one perpendicular crossing per arm.
             */
            var corners = new List<NavJunction>(n);
            for (int i = 0; i < n; i++)
            {
                var curr = arms[i];
                var prev = arms[(i - 1 + n) % n];

                /*
                 * The pavement corner between two arms.
                 *
                 * ⚠️ NOT GetSectionPointByStroke, and for exactly the reason
                 * QuarterGenerator stopped using it (§14.3): that map is keyed on pairs of
                 * arms adjacent in the junction's SECTION ARRAY, which is the junction cap
                 * and therefore contains the ramp leaving a foot. So at a foot every
                 * ordinary arm is paired with the ramp instead of with the ordinary arm on
                 * the far side of it, the lookup finds no pavement corner there and the
                 * crossing is dropped - measured before this was written, 70 of 103
                 * crossings at the junctions that carry a structure arm, silently.
                 *
                 * StreetPoint.SectionPointBetween is the one expression for that corner
                 * and it is what QuarterGenerator files the pavement corner from, so the
                 * two agree by construction. Where the two arms ARE adjacent - every
                 * junction of every city with the flag off - it is the same float the
                 * section map holds, because the section array is filled from it.
                 */
                Vector2 pt = sp.SectionPointBetween(prev, curr);
                var key = ((int)(pt.X * 10), (int)(pt.Y * 10));
                corners.Add(sidewalkJunctions.GetValueOrDefault(key));
            }

            /*
             * KAR-580: a block corner filed under this junction that is no corner between two
             * adjacent arms - the mitre a block draws ACROSS an arm it skips, such as a dead-end
             * spur peeled out of the block graph (WP-O1). The lookup above cannot find it, so it
             * got no crossing, and where it was the only corner of its block at the junction
             * that block was an island (Sior, Koruapis). It takes its place in the ring by its
             * angle round the junction, the order the arms are in.
             */
            var armAngles = new List<float>(n);
            foreach (var arm in arms) armAngles.Add(arm.GetAngleSP(sp));
            corners = WithFiledCorners(corners, junctions, armAngles, sp.Pos, v2Cluster);

            foreach (var (njA, njB) in CrossingsAround(corners))
            {
                crossingLaneCount += _createBidirectionalLanes(
                    njA, njB, TransportationType.Pedestrian, ncc);
            }
        }

        Trace(_dc, $"NavMap cluster {clusterDesc.Name}: " +
              $"{dictJunctions.Count} car junctions, {carLaneCount} car lanes, {skippedStrokes}/{strokes.Count} strokes skipped, " +
              $"{sidewalkJunctions.Count} sidewalk junctions, {pedestrianLaneCount} sidewalk lanes, {vergeLaneCount} verge lanes, {crossingLaneCount} crossing lanes");

        // Connectivity check: how many junctions are reachable from junction 0?
        if (ncc.Junctions.Count > 0)
        {
            var reachable = new HashSet<NavJunction>();
            var queue = new Queue<NavJunction>();
            queue.Enqueue(ncc.Junctions[0]);
            reachable.Add(ncc.Junctions[0]);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var lane in current.StartingLanes ?? new())
                {
                    if (reachable.Add(lane.End))
                        queue.Enqueue(lane.End);
                }
            }

            Trace(_dc, $"NavMap cluster {clusterDesc.Name}: {reachable.Count}/{ncc.Junctions.Count} junctions reachable from junction 0");
            if (reachable.Count < ncc.Junctions.Count)
            {
                Trace(_dc, $"  ⚠️ DISCONNECTED: {ncc.Junctions.Count - reachable.Count} junctions unreachable (isolated components)");
            }
        }

        return ncc;
    }

    
    /**
     * Create the top level cluster content by creating sub-NavClusters
     * for each of our clusters.
     */
    private Task<NavClusterContent> _createTopClusterContentAsync(NavCluster ncTop)
    {
        Trace(_dc, $"Loading top level cluster");

        NavClusterContent ncc = new NavClusterContent()
        {
            Cluster = ncTop
        };
        
        var clusterList = I.Get<ClusterList>().GetClusterList();

        foreach (var clusterDesc in clusterList)
        {
            NavCluster nc = new()
            {
                Id = clusterDesc.IdString,
                AABB = clusterDesc.AABB,
                ParentCluster = ncTop,
                CreateClusterContentAsync = (NavCluster nc) => _createClusterNavContentAsync(clusterDesc, nc),
                Content = null
            };

            ncc.Clusters.Add(nc);
        }

        return Task.FromResult(ncc);
    }
    
    
    public string WorldOperatorGetPath()
    {
        return "builtin.modules.satnav/GenerateNavMapOperator";
    }


    public System.Func<Task> WorldOperatorApply() => new (async () =>
    {
        NavCluster ncTop = new()
        {
            Id = "Top",
            CreateClusterContentAsync = _createTopClusterContentAsync,
            AABB = MetaGen.AABB
        };
        
        I.Get<NavMap>().TopCluster = ncTop;
        

        Trace(_dc, $"GenerateNavMapOperator: Done.");
    });
    

    public GenerateNavMapOperator()
    {
    }
}