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
}
