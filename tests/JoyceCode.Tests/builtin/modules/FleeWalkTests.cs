using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using engine.navigation;
using Xunit;

namespace JoyceCode.Tests.builtin.modules;

/**
 * KAR-571: a fleeing NPC runs along the pavement lanes, away from the threat, at the street's
 * height - not straight through buildings, and not under a street that rises.
 */
public class FleeWalkTests
{
    const float Cell = 10f;

    /** A sloping street: the ground rises 0.3 m per metre east, and a bit north. */
    static float Ground(float x, float z) => 0.3f * x + 0.05f * z;


    /** A grid of junctions, 10 m apart, joined by pedestrian lanes both ways. */
    sealed class Grid
    {
        public readonly NavJunction[,] J;

        public Grid(int nx, int nz)
        {
            J = new NavJunction[nx, nz];
            for (int x = 0; x < nx; ++x)
            for (int z = 0; z < nz; ++z)
                J[x, z] = NavJunction.At(new Vector3(x * Cell, 0f, z * Cell), Ground(x * Cell, z * Cell));
            for (int x = 0; x < nx; ++x)
            for (int z = 0; z < nz; ++z)
            {
                if (x + 1 < nx) Join(J[x, z], J[x + 1, z]);
                if (z + 1 < nz) Join(J[x, z], J[x, z + 1]);
            }
        }

        public static NavLane Lane(NavJunction a, NavJunction b, TransportationType type = TransportationType.Pedestrian)
        {
            var l = new NavLane
            {
                Start = a, End = b, Length = Vector3.Distance(a.Position, b.Position),
                AllowedTypes = new TransportationTypeFlags(type)
            };
            a.StartingLanes.Add(l);
            b.EndingLanes.Add(l);
            return l;
        }

        public static void Join(NavJunction a, NavJunction b)
        {
            Lane(a, b);
            Lane(b, a);
        }

        public NavLane LaneBetween(NavJunction a, NavJunction b) => a.StartingLanes.First(l => l.End == b);
    }


    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();


    [Fact]
    public void ItRunsAwayFromTheThreat_AlongTheLanes()
    {
        var g = new Grid(8, 5);
        var start = g.LaneBetween(g.J[2, 2], g.J[3, 2]);
        var from = new Vector3(25f, 0f, 20f);
        var threat = new Vector3(15f, 0f, 20f);   // west of the NPC

        var lanes = FleeWalk.Lanes(start, threat);

        Assert.NotEmpty(lanes);
        // Every lane joins the last one's end: a walk along the graph, never a jump.
        for (int i = 1; i < lanes.Count; ++i) Assert.Same(lanes[i - 1].End, lanes[i].Start);
        // It ends much farther from the threat than it started.
        Assert.True(Flat(lanes[^1].End.Position, threat) >= Flat(from, threat) + 30f,
            $"ended {Flat(lanes[^1].End.Position, threat):F1} m from the threat");
    }


    [Fact]
    public void EveryWaypoint_IsAtItsJunctionsWalkingHeight_OnASlope()
    {
        var g = new Grid(8, 5);
        var start = g.LaneBetween(g.J[2, 2], g.J[3, 2]);
        var from = new Vector3(25f, 0f, 20f);
        var points = FleeWalk.Waypoints(start, from, new Vector3(15f, 0f, 20f), sidewalkOffset: 0f);

        Assert.True(points.Count >= 3);
        // The start: on the lane, between its two junctions' heights.
        Assert.Equal(NavJunction.WalkingHeightOf(Ground(25f, 20f)), points[0].Y, 3);
        foreach (var p in points.Skip(1))
            Assert.Equal(NavJunction.WalkingHeightOf(Ground(p.X, p.Z)), p.Y, 3);
        // The street rises east; so does the flee - it does not keep the start's height.
        Assert.True(points[^1].Y > points[0].Y + 5f);
    }


    [Fact]
    public void ItNeverTurnsBack_NorPassesAJunctionTwice()
    {
        var g = new Grid(6, 6);
        var start = g.LaneBetween(g.J[2, 2], g.J[2, 3]);
        var lanes = FleeWalk.Lanes(start, new Vector3(20f, 0f, 20f), wantMetres: 200f);

        var visited = new HashSet<NavJunction> { lanes[0].Start };
        foreach (var l in lanes) Assert.True(visited.Add(l.End), "a junction was passed twice");
        for (int i = 1; i < lanes.Count; ++i) Assert.NotSame(lanes[i - 1].Start, lanes[i].End);
    }


    [Fact]
    public void ItStops_AtTheDistanceWanted_OrTheLaneLimit()
    {
        var g = new Grid(12, 3);
        var start = g.LaneBetween(g.J[1, 1], g.J[2, 1]);
        var threat = new Vector3(0f, 0f, 10f);

        Assert.Equal(3, FleeWalk.Lanes(start, threat, wantMetres: 25f).Count);
        Assert.Equal(4, FleeWalk.Lanes(start, threat, wantMetres: 1000f, maxLanes: 4).Count);
        Assert.True(FleeWalk.Lanes(start, threat, wantMetres: 1000f).Count <= FleeWalk.MaxLanes);
    }


    [Fact]
    public void AStartLaneTowardTheThreat_IsTakenTheOtherWayRound()
    {
        var g = new Grid(8, 3);
        // The lane runs east; the threat is east of it: the NPC must head west.
        var start = g.LaneBetween(g.J[3, 1], g.J[4, 1]);
        var lanes = FleeWalk.Lanes(start, new Vector3(60f, 0f, 10f));

        Assert.Same(g.J[4, 1], lanes[0].Start);
        Assert.Same(g.J[3, 1], lanes[0].End);
        Assert.True(lanes[^1].End.Position.X < 30f);
    }


    [Fact]
    public void LanesAWalkerMayNotUse_AreNotTaken()
    {
        var a = NavJunction.At(new Vector3(0f, 0f, 0f), 0f);
        var b = NavJunction.At(new Vector3(10f, 0f, 0f), 0f);
        var road = NavJunction.At(new Vector3(20f, 0f, 0f), 0f);
        var path = NavJunction.At(new Vector3(10f, 0f, 10f), 0f);
        var start = Grid.Lane(a, b);
        Grid.Lane(b, road, TransportationType.Car);
        Grid.Lane(b, path);

        var lanes = FleeWalk.Lanes(start, new Vector3(-10f, 0f, 0f));

        Assert.Equal(2, lanes.Count);
        Assert.Same(path, lanes[1].End);
    }


    [Fact]
    public void NoLane_NoWalk()
    {
        Assert.Empty(FleeWalk.Lanes(null, Vector3.Zero));
        Assert.Empty(FleeWalk.Waypoints(null, Vector3.Zero, Vector3.One));
    }


    [Fact]
    public void ADeadEnd_EndsTheWalk_WithoutTurningBack()
    {
        var a = NavJunction.At(new Vector3(0f, 0f, 0f), 0f);
        var b = NavJunction.At(new Vector3(10f, 0f, 0f), 0f);
        Grid.Join(a, b);
        var start = a.StartingLanes[0];

        var lanes = FleeWalk.Lanes(start, new Vector3(-10f, 0f, 0f));

        Assert.Single(lanes);
        Assert.Same(b, lanes[0].End);
    }
}
