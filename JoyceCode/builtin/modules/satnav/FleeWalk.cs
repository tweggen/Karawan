using System.Collections.Generic;
using System.Numerics;
using builtin.modules.satnav.desc;
using engine.navigation;

namespace builtin.modules.satnav;


/**
 * KAR-571: where a frightened walker runs - along the pavement, away from what frightened it.
 *
 * The flee used to be a straight line 30 m away from the threat at the walker's own height: it
 * ran through buildings, and on a sloping street it kept its start height and ended up under the
 * road. This walks the pedestrian lanes instead: from the lane the walker stands beside, at every
 * junction it takes the lane whose far end is farthest from the threat (in plan), never straight
 * back and never to a junction it already passed, until it has covered the distance wanted.
 *
 * Greedy, not a search: a frightened walker takes the way that looks most like away. Pure, so it
 * runs in a test against a hand-built graph; the waypoints come from PedestrianRoute, so they
 * carry the street's walking height like every other pedestrian route.
 */
public static class FleeWalk
{
    /** How far a walker flees, along the lanes (metres). */
    public const float WantMetres = 40f;

    /** At most this many lanes - a dense crossing area has many short ones. */
    public const int MaxLanes = 12;


    static float _flatDist(in Vector3 a, in Vector3 b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return System.MathF.Sqrt(dx * dx + dz * dz);
    }


    static bool _walkable(NavLane lane) =>
        lane?.Start != null && lane.End != null
        && lane.AllowedTypes.HasFlag(TransportationType.Pedestrian);


    /**
     * The lanes to run along, in order, starting with the one that takes the walker off
     * <paramref name="startLane"/> toward its end farther from <paramref name="threat"/>.
     * Empty without a walkable start lane.
     */
    public static List<NavLane> Lanes(NavLane startLane, in Vector3 threat,
        float wantMetres = WantMetres, int maxLanes = MaxLanes)
    {
        var lanes = new List<NavLane>();
        if (!_walkable(startLane) || maxLanes <= 0) return lanes;

        /*
         * The first lane: the start lane itself when its end is the far one, else its twin the
         * other way round (sidewalk lanes come in pairs over the same ground). Without a twin,
         * the walk starts from the far junction with no lane to get there.
         */
        NavLane first = startLane;
        if (_flatDist(startLane.Start.Position, threat) > _flatDist(startLane.End.Position, threat))
        {
            first = null;
            foreach (var l in startLane.End.StartingLanes ?? new List<NavLane>())
            {
                if (l.End == startLane.Start && _walkable(l)) { first = l; break; }
            }
        }

        var visited = new HashSet<NavJunction>();
        NavJunction at;
        NavLane came = null;
        float covered = 0f;
        if (first != null)
        {
            lanes.Add(first);
            visited.Add(first.Start);
            covered += _flatDist(first.Start.Position, first.End.Position);
            at = first.End;
            came = first;
        }
        else
        {
            visited.Add(startLane.End);
            at = startLane.Start;
        }
        visited.Add(at);

        while (covered < wantMetres && lanes.Count < maxLanes)
        {
            NavLane best = null;
            float bestDist = float.MinValue;
            foreach (var l in at.StartingLanes ?? new List<NavLane>())
            {
                if (!_walkable(l) || visited.Contains(l.End)) continue;
                if (came != null && l.End == came.Start) continue;
                float d = _flatDist(l.End.Position, threat);
                if (d > bestDist) { bestDist = d; best = l; }
            }
            if (best == null) break;
            lanes.Add(best);
            covered += _flatDist(best.Start.Position, best.End.Position);
            at = best.End;
            came = best;
            visited.Add(at);
        }

        return lanes;
    }


    /**
     * The waypoints of the flee: the walker's own position at the height of the lane it stands
     * beside, then the far end of every lane, each at its own junction's walking height.
     * Fewer than two waypoints means there is nowhere to run.
     */
    public static List<Vector3> Waypoints(NavLane startLane, in Vector3 from, in Vector3 threat,
        float sidewalkOffset = PedestrianRoute.SidewalkOffset,
        float wantMetres = WantMetres, int maxLanes = MaxLanes)
    {
        var points = new List<Vector3>();
        if (!_walkable(startLane)) return points;
        points.Add(PedestrianRoute.EndWaypointFor(startLane, from));
        var lanes = Lanes(startLane, threat, wantMetres, maxLanes);
        /*
         * Without a twin of the start lane the walk begins at its far junction with no lane to
         * get there: go to that junction first rather than cutting across to the next lane's end.
         */
        if (lanes.Count > 0 && lanes[0] != startLane && lanes[0].End != startLane.Start)
        {
            var j = lanes[0].Start;
            var p0 = j.Position with { Y = j.WalkingHeight };
            if (Vector3.DistanceSquared(p0, points[^1]) > 1e-4f) points.Add(p0);
        }
        foreach (var lane in lanes)
        {
            var p = PedestrianRoute.WaypointAt(lane, sidewalkOffset);
            // A zero-length step breaks the navigator's direction (NaN): skip a repeated point.
            if (Vector3.DistanceSquared(p, points[^1]) > 1e-4f) points.Add(p);
        }
        return points;
    }
}
