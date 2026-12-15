using System.Numerics;
using builtin.modules.satnav.desc;

namespace builtin.modules.satnav;


/**
 * Turning a path of nav lanes into the waypoints a walker actually walks.
 *
 * The elevation of an NPC is this and nothing else: no raycast, no terrain sample, no
 * per-frame query. A NavJunction is a street node and carries the exact height of the
 * road at that node, and a lane between two of them measures itself with
 * Vector3.Distance and splits itself with Vector3.Lerp - so a walker interpolating from
 * waypoint to waypoint is already interpolating linearly in the street heights, for free.
 *
 * Extracted out of nogame's StreetRouteBuilder because that is where the height was being
 * thrown away: every waypoint of a route used to be given ONE Y, computed once at the
 * route's start and from the terrain rather than from the road, so a route across a hill
 * came out flat. nogameCode has no test harness; this does.
 */
public static class PedestrianRoute
{
    /**
     * How far off the lane centre a walker keeps. A sidewalk lane runs along a block's kerb
     * line, so a walker on the centre line is standing on the kerb itself; this is how far
     * onto the pavement they step.
     */
    public const float SidewalkOffset = 1.5f;


    /**
     * The waypoint at the far end of one lane.
     *
     * The offset is toward the lane's OWN kerb side, not to a fixed hand relative to travel.
     * It used to be 1.5 m to the right of travel unconditionally, and sidewalk lanes are
     * created in both directions over the same ground - so measured over the block edges of
     * the generated cities, one lane of every pair put the walker 1.5 m OUTSIDE the block,
     * in the carriageway at pavement height, whichever way round the A* happened to route.
     * That was true in the flat city too. builtin.tools.QuarterLoopRouteGenerator, the other
     * pedestrian system, offsets the other way and has always been right.
     *
     * A lane with no kerb side - every pedestrian crossing, since a crossing is in the
     * roadway by definition - keeps the centre line.
     */
    public static Vector3 WaypointFor(NavLane lane) => WaypointAt(lane, SidewalkOffset);


    /**
     * The same with a walker's own distance onto the pavement (KAR-481: TALE NPCs keep
     * NpcWalkStyle.SidewalkOffset, so two of them on one route walk side by side rather
     * than inside each other).
     */
    public static Vector3 WaypointAt(NavLane lane, float sidewalkOffset)
    {
        /*
         * The junction's own height, not the previous waypoint's and not the terrain's.
         * WalkingHeight rather than Position.Y because Position carries the VEHICLE
         * clearance - see NavJunction.
         */
        Vector3 v3End = lane.End.Position with { Y = lane.End.WalkingHeight };

        return v3End + lane.KerbSide * sidewalkOffset;
    }


    /**
     * The waypoint at one END of a route: the walker's own position, or the destination,
     * carrying the height of the lane it stands beside.
     *
     * "The terrain has to answer here, since there is no road node to ask" is what the
     * comment on this said, and it is not true - there IS a road node to ask, and the route
     * has already found it. TryCreateCursor snaps each end of the route to its nearest
     * lane, and that lane's two junctions are street nodes carrying exact ground heights.
     * So the ends come off the same source every waypoint between them comes off, and the
     * terrain leaves the walker entirely.
     *
     * That matters because the terrain is not the pavement. Measured over every block edge
     * of the four baseline cities on the shipped terrain, the CONFORMED terrain plus the
     * walking offset sits between 5.5 m below the block floor and 6.3 m above it, and below
     * it on 43 to 51 % of edges. Taken off the lane instead the same measurement is 0.00 m
     * at every percentile from p05 to p95, because a sidewalk lane runs between two block
     * corners at exactly their two heights and the pavement rim is level across its width
     * (§7k) - so the lane's own linear interpolation IS the pavement's ground height there.
     *
     * The plan position is the caller's, not the lane's: this end of the route is wherever
     * the walker or the destination actually is. Only the height comes from the lane, and
     * only along it - so a destination beside the middle of a lane gets the middle of the
     * lane's height rather than one of its ends.
     */
    /**
     * KAR-573: the point on the pavement beside <paramref name="lane"/> nearest to
     * <paramref name="v3Position"/> - projected onto the lane in plan, stepped
     * <paramref name="sidewalkOffset"/> onto its own kerb side like WaypointAt, at the lane's
     * walking height there. For an NPC that has to appear somewhere along its way (spawned
     * mid-walk) rather than at a place: on the pavement, never inside a building or below the
     * street.
     */
    public static Vector3 OnPavementBeside(NavLane lane, in Vector3 v3Position, float sidewalkOffset = SidewalkOffset)
    {
        if (null == lane || null == lane.Start || null == lane.End)
        {
            return v3Position;
        }

        Vector3 v3A = lane.Start.Position;
        Vector3 v3B = lane.End.Position;
        Vector2 a = new(v3A.X, v3A.Z);
        Vector2 ab = new(v3B.X - v3A.X, v3B.Z - v3A.Z);
        float l2 = Vector2.Dot(ab, ab);
        float t = l2 > 1e-6f
            ? float.Clamp(Vector2.Dot(new Vector2(v3Position.X, v3Position.Z) - a, ab) / l2, 0f, 1f)
            : 0f;
        Vector2 p = a + ab * t;
        float y = desc.NavJunction.WalkingHeightOf(float.Lerp(lane.Start.GroundHeight, lane.End.GroundHeight, t));
        return new Vector3(p.X, y, p.Y) + lane.KerbSide * sidewalkOffset;
    }


    /**
     * KAR-573: do two lanes share a junction? A route made of just these two lanes is a walk
     * only if they do; otherwise it is a jump between them.
     */
    public static bool LanesMeet(NavLane a, NavLane b)
    {
        if (a?.Start == null || a.End == null || b?.Start == null || b.End == null) return false;
        return a.Start == b.Start || a.Start == b.End || a.End == b.Start || a.End == b.End;
    }


    public static Vector3 EndWaypointFor(NavLane lane, in Vector3 v3Position)
    {
        if (null == lane || null == lane.Start || null == lane.End)
        {
            return v3Position;
        }

        Vector3 v3A = lane.Start.Position;
        Vector3 v3B = lane.End.Position;

        Vector2 a = new(v3A.X, v3A.Z);
        Vector2 ab = new(v3B.X - v3A.X, v3B.Z - v3A.Z);

        float l2 = Vector2.Dot(ab, ab);
        float t = l2 > 1e-6f
            ? float.Clamp(Vector2.Dot(new Vector2(v3Position.X, v3Position.Z) - a, ab) / l2, 0f, 1f)
            : 0f;

        return v3Position with
        {
            Y = desc.NavJunction.WalkingHeightOf(
                float.Lerp(lane.Start.GroundHeight, lane.End.GroundHeight, t))
        };
    }


    /**
     * KAR-574: where the walker first joins the network, or null when it need not walk there.
     *
     * A route is the walker's own position, then the far end of each lane the A* found. The
     * A* starts at the junction of the cursor's lane nearest the walker, so that junction is
     * the start of the first lane and never a waypoint: the walker went straight from where
     * it stood to the far end of the first lane. Along its own lane (the first lane is that
     * lane, either way round) that is the same walk. Where the path turns at the junction it
     * is not - it cuts the corner, at a height blended between the walker's lane and the far
     * end, through whatever stands in the angle. Measured on the start triangle of
     * Yelukhdidru once its crossings existed: walkers cut from inside the triangle's pavement
     * straight to the next block's corner, up to 0.95 m below the junction they crossed.
     *
     * The waypoint is the junction at its walking height, stepped onto the pavement of the
     * walker's lane as WaypointAt steps onto a lane end.
     */
    public static Vector3? JoinWaypointFor(NavLane cursorLane, NavJunction cursorJunction, NavLane firstLane,
        float sidewalkOffset)
    {
        if (null == cursorLane || null == cursorJunction || null == firstLane) return null;
        if (firstLane.Start != cursorJunction) return null;

        bool alongItsLane = (firstLane.Start == cursorLane.Start && firstLane.End == cursorLane.End)
                            || (firstLane.Start == cursorLane.End && firstLane.End == cursorLane.Start);
        if (alongItsLane) return null;

        return cursorJunction.Position with { Y = cursorJunction.WalkingHeight }
               + cursorLane.KerbSide * sidewalkOffset;
    }
}
