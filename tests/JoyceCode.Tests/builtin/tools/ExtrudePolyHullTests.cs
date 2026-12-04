using System;
using System.Collections.Generic;
using System.Numerics;
using BepuPhysics.Collidables;
using BepuUtilities.Memory;
using Xunit;

namespace JoyceCode.Tests.builtin.tools;


/**
 * KAR-532: a prism without volume - a sliver whose base points lie on one line - must not become
 * a hull in a building's compound. It did: ExtrudePoly ignored ConvexHullHelper.CreateShape's
 * "no volume" answer, and Bepu's debug assertion in ConvexHull.RayTest killed the game the first
 * time the walker's ground probe hit such a hull (reproduced headless at the KAR-531 probe spot).
 */
public class ExtrudePolyHullTests
{
    private static Vector3[] _prism(IEnumerable<Vector3> basePoints, float height)
    {
        var points = new List<Vector3>();
        foreach (var p in basePoints)
        {
            points.Add(p);
            points.Add(p + new Vector3(0f, height, 0f));
        }
        return points.ToArray();
    }


    private static (bool Added, int Children, int Released) _add(Vector3[] points)
    {
        var pool = new BufferPool();
        var shapes = new Shapes(pool, 8);
        var builder = new CompoundBuilder(pool, shapes, 8);
        var release = new List<ConvexHull>();
        bool added = global::builtin.tools.ExtrudePoly.TryAddHull(points.AsSpan(), pool, ref builder, release);
        int children = builder.Children.Count;
        builder.Dispose();
        foreach (var hull in release) hull.Dispose(pool);
        pool.Clear();
        return (added, children, release.Count);
    }


    [Fact]
    public void APrismWithVolumeBecomesOneHull()
    {
        var r = _add(_prism(new[] { new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(0, 0, 4) }, 3f));
        Assert.True(r.Added);
        Assert.Equal(1, r.Children);
        Assert.Equal(1, r.Released);
    }


    [Fact]
    public void ASliverOnOneLineAddsNothing()
    {
        // Three base points on one line: extruded, a vertical plane - no volume.
        var r = _add(_prism(new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(5, 0, 0) }, 3f));
        Assert.False(r.Added);
        Assert.Equal(0, r.Children);
        Assert.Equal(0, r.Released);
    }


    [Fact]
    public void AFlatPrismAddsNothing()
    {
        // No height: every point in the ground plane.
        var r = _add(_prism(new[] { new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(0, 0, 4) }, 0f));
        Assert.False(r.Added);
        Assert.Equal(0, r.Children);
    }


    /*
     * KAR-534: captured from the headless lift script - a 0.15 m floor cap slab, 108 m long and
     * tilted 3.4 degrees, at world coordinates. Given to ConvexHullHelper.CreateShape as they are,
     * these points hit Bepu's assertion "Convex hull procedure should not output degenerate faces"
     * and abort the run; centred first (HullShapes.Create) they make a proper hull.
     */
    private static readonly Vector3[] ThinSlabAtWorldCoordinates =
    {
        new(2493.787f, 52.971493f, 4122.869f), new(2493.787f, 53.121494f, 4122.869f),
        new(2521.6006f, 59.352135f, 4018.801f), new(2521.6006f, 59.502136f, 4018.801f),
        new(2518.6357f, 59.1152f, 4022.149f), new(2518.6357f, 59.2652f, 4022.149f),
    };


    [Fact]
    public void AThinSlabAtWorldCoordinatesBecomesAHull()
    {
        var r = _add((Vector3[])ThinSlabAtWorldCoordinates.Clone());
        Assert.True(r.Added);
        Assert.Equal(1, r.Children);
    }


    [Fact]
    public void TheCentredHullSitsWhereItsMassIs()
    {
        // A plain prism far from the origin: the centre comes back in world space, as before.
        var prism = _prism(new[] { new Vector3(1000, 50, 2000), new Vector3(1004, 50, 2000),
            new Vector3(1000, 50, 2004) }, 3f);
        var pool = new BufferPool();
        Assert.True(BepuPhysics.Collidables.ConvexHullHelper.CreateShape(
            ((Vector3[])prism.Clone()).AsSpan(), pool, out var bepuCenter, out var bepuHull));
        Assert.True(global::engine.physics.HullShapes.Create(
            ((Vector3[])prism.Clone()).AsSpan(), pool, out var centre, out var hull));
        // The prism's centre of mass: the triangle's centroid, half way up.
        var expected = new Vector3(1000f + 4f / 3f, 51.5f, 2000f + 4f / 3f);
        Assert.True(Vector3.Distance(expected, centre) < 1e-3f, $"centred: {centre}");
        // Bepu on the raw points lands about a centimetre off (measured 1001.323, 51.4997) - the
        // precision KAR-534 is about; same place, just coarser.
        Assert.True(Vector3.Distance(expected, bepuCenter) < 0.05f, $"raw: {bepuCenter}");
        Assert.Equal(bepuHull.Points.Length, hull.Points.Length);
        bepuHull.Dispose(pool);
        hull.Dispose(pool);
        pool.Clear();
    }
}
