using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using engine.physics;
using Xunit;

namespace JoyceCode.Tests.engine.physics;

/**
 * KAR-572: the ship a player gets into appears clear of walls, so getting in costs no health.
 */
public class ShipPlacementTests
{
    const float Radius = 1.4f;
    const float Want = Radius + ShipPlacement.Margin;


    /** Probes against axis-aligned walls: x = wallX (facing -X) and/or z = wallZ (facing -Z). */
    static Func<Vector3, IEnumerable<(Vector3, float)>> Walls(float? wallX = null, float? wallZ = null) => c =>
    {
        var hits = new List<(Vector3, float)>();
        foreach (var d in ShipPlacement.ProbeDirections())
        {
            float t = float.MaxValue;
            if (wallX is { } wx && d.X > 1e-4f) t = MathF.Min(t, (wx - c.X) / d.X);
            if (wallZ is { } wz && d.Z > 1e-4f) t = MathF.Min(t, (wz - c.Z) / d.Z);
            if (t >= 0f && t <= Want) hits.Add((d, t));
        }
        return hits;
    };


    [Fact]
    public void InTheOpen_TheShipStaysWherethePlayerStood()
    {
        var at = new Vector3(10f, 5f, -3f);
        Assert.Equal(at, ShipPlacement.Place(at, Radius, Walls()));
        Assert.Equal(Vector3.Zero, ShipPlacement.PushStep(Enumerable.Empty<(Vector3, float)>(), Radius));
    }


    [Fact]
    public void BesideAWall_ItMovesStraightOut_ByTheOverlap()
    {
        var step = ShipPlacement.PushStep(new[] { (Vector3.UnitX, 0.5f) }, Radius);
        Assert.Equal(-(Want - 0.5f), step.X, 4);
        Assert.Equal(0f, step.Z, 4);

        var at = ShipPlacement.Place(new Vector3(0f, 7f, 0f), Radius, Walls(wallX: 0.5f));
        Assert.Equal(0.5f - Want, at.X, 3);
        Assert.Equal(0f, at.Z, 3);
        Assert.Equal(7f, at.Y);   // the height is the caller's
    }


    [Fact]
    public void AWallHitBySeveralProbes_PushesOnce_NotPerProbe()
    {
        // A wall 0.5 m east is seen by the probes at 0 and +-30 degrees.
        var hits = Walls(wallX: 0.5f)(Vector3.Zero).ToList();
        Assert.True(hits.Count >= 3);
        var step = ShipPlacement.PushStep(hits, Radius);
        Assert.Equal(Want - 0.5f, step.Length(), 3);
    }


    [Fact]
    public void InACorner_ItClearsBothWalls()
    {
        var at = ShipPlacement.Place(Vector3.Zero, Radius, Walls(wallX: 0.5f, wallZ: 0.8f));
        Assert.True(0.5f - at.X >= Want - 1e-3f, $"{0.5f - at.X:F3} m from the east wall");
        Assert.True(0.8f - at.Z >= Want - 1e-3f, $"{0.8f - at.Z:F3} m from the north wall");
        Assert.DoesNotContain(Walls(wallX: 0.5f, wallZ: 0.8f)(at), h => h.Item2 < Want - 1e-3f);
    }


    [Fact]
    public void ItNeverMovesTheShipFurtherThanMaxShift()
    {
        // Something that is always right beside the ship, wherever it goes.
        IEnumerable<(Vector3, float)> Sticky(Vector3 _) => new[] { (Vector3.UnitX, 0f) };
        var at = ShipPlacement.Place(Vector3.Zero, Radius, Sticky, steps: 10);
        Assert.True(at.Length() <= ShipPlacement.MaxShift + 1e-4f);
    }


    [Fact]
    public void TheProbes_GoAllAround_Horizontally()
    {
        var dirs = ShipPlacement.ProbeDirections().ToList();
        Assert.Equal(ShipPlacement.ProbeCount, dirs.Count);
        Assert.All(dirs, d => Assert.Equal(0f, d.Y));
        Assert.All(dirs, d => Assert.Equal(1f, d.Length(), 4));
        Assert.True(dirs.Aggregate(Vector3.Zero, (a, d) => a + d).Length() < 1e-4f);
    }
}
