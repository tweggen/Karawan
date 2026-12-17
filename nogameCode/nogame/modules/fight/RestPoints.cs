using System;
using System.Collections.Generic;
using System.Numerics;
using engine.geom;

namespace nogame.modules.fight;


/**
 * KAR-591 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.2, owner D7/D8): the last polytope the
 * player rested at - saved in GameState.LastRestPoint.
 *
 * Its identity is (Cluster, Fragment): the cluster's IdString and the fragment's index, a stable name
 * (GeneratePolytopeOperator places at most one polytope per fragment, seeded per cluster), never a
 * registration order - a save outlives the session.
 *
 * A plain record with settable properties, so the save's mapper reads and writes it; null for a player
 * who never rested, which is what an older save loads as.
 */
public sealed class RestPointRecord
{
    /** The cluster's IdString. */
    public string Cluster { get; set; }
    /** The fragment's index, "i,j,k" (RestPoints.FragmentKey). */
    public string Fragment { get; set; }
    /** Where the polytope's ball was (world). */
    public SerializableVector3 Stand { get; set; } = SerializableVector3.Zero;
    /** Where the player stood when resting (world, feet): beside the stand, on the floor. */
    public SerializableVector3 Spot { get; set; } = SerializableVector3.Zero;
}


/**
 * KAR-591: the rest points' rules - pure, so xUnit links them - and the polytopes placed this session.
 */
public static class RestPoints
{
    /** How close (metres, to the ball) "E to rest" shows. */
    public const float Reach = 5f;

    /** What a rest heals to - and what waking at a rest point starts with (D7). */
    public const int RestHealth = 1000;

    /** Pushed when the player rests; code: the rest point's id. */
    public const string EventRested = "nogame.player.rested";

    /** Pushed when the player gets up after a knockout; code "rest:<id>", or "fell" where they fell. */
    public const string EventWoke = "nogame.player.woke";

    public const string WokeWhereTheyFell = "fell";


    public static string FragmentKey(int i, int j, int k) => $"{i},{j},{k}";

    public static string IdOf(string cluster, string fragment) => $"{cluster}/{fragment}";

    public static string IdOf(RestPointRecord r) => r == null ? null : IdOf(r.Cluster, r.Fragment);


    public static RestPointRecord Record(string cluster, string fragment, in Vector3 stand, in Vector3 spot) => new()
    {
        Cluster = cluster,
        Fragment = fragment,
        Stand = (SerializableVector3)stand,
        Spot = (SerializableVector3)spot
    };


    /**
     * Where a knocked-out player wakes (D7), or null for "where you fell":
     *   - never rested: null;
     *   - its polytope was placed this session (<paramref name="placedStand"/>): the spot it rested at,
     *     moved with the polytope if the polytope now stands elsewhere (a regenerated world);
     *   - not placed this session: the saved spot, if its cluster still holds it
     *     (<paramref name="clusterAtStand"/>: the IdString of the cluster at the saved stand, null if
     *     none) - else the rest point no longer exists: null.
     */
    public static Vector3? WakeSpot(RestPointRecord saved, Vector3? placedStand, string clusterAtStand)
    {
        if (saved == null || string.IsNullOrEmpty(saved.Cluster)) return null;
        Vector3 spot = saved.Spot;
        if (placedStand is { } now) return spot + (now - (Vector3)saved.Stand);
        return clusterAtStand == saved.Cluster ? spot : null;
    }


    /*
     * The polytopes placed this session, by id: their ball's world position. A fragment that loads
     * again places the same one again.
     */
    private static readonly Dictionary<string, Vector3> _placed = new();
    private static readonly object _lo = new();


    public static void NotePlaced(string id, in Vector3 stand)
    {
        lock (_lo) _placed[id] = stand;
    }


    public static Vector3? PlacedStand(string id)
    {
        if (id == null) return null;
        lock (_lo) return _placed.TryGetValue(id, out var v) ? v : null;
    }


    /** The placed polytope nearest to <paramref name="at"/>, or null when none was placed. */
    public static (string Id, Vector3 Stand)? Nearest(in Vector3 at)
    {
        lock (_lo)
        {
            (string, Vector3)? best = null;
            float bestD = float.MaxValue;
            foreach (var (id, stand) in _placed)
            {
                float d = Vector3.DistanceSquared(at, stand);
                if (d < bestD)
                {
                    bestD = d;
                    best = (id, stand);
                }
            }
            return best;
        }
    }


    /** Tests only. */
    internal static void ClearPlaced()
    {
        lock (_lo) _placed.Clear();
    }
}
