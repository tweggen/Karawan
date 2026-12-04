using System;
using System.Numerics;
using BepuPhysics.Collidables;
using BepuUtilities.Memory;

namespace engine.physics;


/**
 * Convex hulls over world-space points, computed where float precision suffices (KAR-534).
 *
 * ConvexHullHelper.CreateShape works on the points as given. At world coordinates of a few
 * thousand metres a float resolves about half a millimetre, and a thin, long, slightly tilted
 * slab - a 0.15 m floor cap 108 m long at (2500, 55, 4100) - made its face merging produce a
 * degenerate face: Bepu's debug assertion aborted the game. Centred on their centroid first, the
 * same points resolve about a hundred times finer and the hull comes out right.
 */
public static class HullShapes
{
    /**
     * Like ConvexHullHelper.CreateShape - false when the points have no volume, the hull then
     * already released - but computed on the points centred on their centroid.
     * <paramref name="points"/> is modified (centred). <paramref name="center"/> is in the
     * points' original space, as CreateShape's would be.
     */
    public static bool Create(Span<Vector3> points, BufferPool pool, out Vector3 center, out ConvexHull hull)
    {
        center = default;
        hull = default;
        if (points.Length == 0) return false;

        Vector3 centroid = Vector3.Zero;
        foreach (var p in points) centroid += p;
        centroid /= points.Length;
        for (int i = 0; i < points.Length; ++i) points[i] -= centroid;

        if (!ConvexHullHelper.CreateShape(points, pool, out var localCenter, out hull)) return false;
        center = centroid + localCenter;
        return true;
    }
}
