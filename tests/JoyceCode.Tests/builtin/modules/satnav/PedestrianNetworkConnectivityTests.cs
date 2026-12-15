using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using engine.navigation;
using JoyceCode.Tests.engine.streets;
using engine.world;
using Xunit;

namespace JoyceCode.Tests.builtin.modules.satnav;


/**
 * KAR-574: a block on the edge of a city, with the open land outside it on the far side of
 * every road around it, had no crossing at all - each crossing ran to a pavement corner that
 * does not exist and was dropped. On the shipped world that was the triangle where the
 * player starts in Yelukhdidru: six junctions with no path to the other 284, so every route
 * from there found nothing. Now a crossing runs to the next corner there is.
 */
public class PedestrianNetworkConnectivityTests
{
    private static NavJunction _j(float x) => NavJunction.At(new Vector3(x, 0f, 0f), 0f);


    [Fact]
    public void EveryCornerThere_OneCrossingPerArm()
    {
        var c = new[] { _j(0), _j(1), _j(2), _j(3) };
        var crossings = GenerateNavMapOperator.CrossingsAround(c);
        Assert.Equal(new[] { (c[0], c[1]), (c[1], c[2]), (c[2], c[3]), (c[3], c[0]) }, crossings);
    }


    [Fact]
    public void AMissingCorner_TheCrossingRunsToTheNextOne()
    {
        var c = new[] { _j(0), null, _j(2), _j(3) };
        var crossings = GenerateNavMapOperator.CrossingsAround(c);
        Assert.Equal(new[] { (c[0], c[2]), (c[2], c[3]), (c[3], c[0]) }, crossings);
    }


    [Fact]
    public void OneBlockBetweenOutsideAndAnother_ItIsJoined()
    {
        /*
         * The start triangle's junction: five arms, two of the five angles outside the city.
         */
        var c = new[] { _j(0), null, _j(2), _j(3), null };
        var crossings = GenerateNavMapOperator.CrossingsAround(c);
        Assert.Equal(new[] { (c[0], c[2]), (c[2], c[3]), (c[3], c[0]) }, crossings);

        var two = new[] { null, _j(1), null };
        Assert.Empty(GenerateNavMapOperator.CrossingsAround(two));

        var pair = new[] { _j(0), null, _j(2) };
        Assert.Equal(new[] { (pair[0], pair[2]) }, GenerateNavMapOperator.CrossingsAround(pair));
    }


    [Fact]
    public void CoincidentCorners_CountOnce()
    {
        var a = _j(0);
        var b = _j(1);
        var crossings = GenerateNavMapOperator.CrossingsAround(new[] { a, b, b });
        Assert.Equal(new[] { (a, b) }, crossings);
        Assert.Empty(GenerateNavMapOperator.CrossingsAround(new[] { a, a, a }));
    }


    /**
     * Every shipped city tested is one walking network, followed over directed lanes from the
     * pavement junction nearest its centre. One city per cause there was:
     * Yelukhdidru - an edge block whose crossings ran to missing corners (KAR-574: 6 of 290);
     * Sior - a block whose only corner at a junction is mitred across a spur (KAR-580);
     * Yikhree - a block reached by roads through open land, with no pavement (KAR-580);
     * Lueesosrurre - a loop of streets reached by one road with no pavement (KAR-580);
     * Tayel - blocks beside ramp feet, reached by roads with no pavement (KAR-580).
     * All 70 shipped cities measured: 15 split on master after KAR-574, none now.
     */
    [Theory]
    [InlineData("Yelukhdidru")]
    [InlineData("Sior")]
    [InlineData("Yikhree")]
    [InlineData("Lueesosrurre")]
    [InlineData("Tayel")]
    public void AShippedCityIsOneWalkingNetwork(string name)
    {
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        var cd = clusters.Single(x => x.Name == name);
        var (store, _) = StreetHarness.GenerateHeavyFirstReporting(cd.IdString, cd.Size,
            sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y));
        cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, store);
        var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString);
        var content = GenerateNavMapOperator.ContentOf(cd, store, quarters, new NavCluster());

        var walkable = new HashSet<NavJunction>();
        foreach (var l in content.Lanes)
        {
            if (!l.AllowedTypes.HasFlag(TransportationType.Pedestrian)) continue;
            walkable.Add(l.Start);
            walkable.Add(l.End);
        }

        var centre = new Vector2(cd.Pos.X, cd.Pos.Z);
        if (name == "Yelukhdidru") centre = new Vector2(-340f, -372f);   // where the player starts
        var from = walkable.OrderBy(j => Vector2.Distance(new Vector2(j.Position.X, j.Position.Z), centre)).First();

        var reached = new HashSet<NavJunction> { from };
        var todo = new Queue<NavJunction>();
        todo.Enqueue(from);
        while (todo.Count > 0)
        {
            var at = todo.Dequeue();
            foreach (var l in at.StartingLanes ?? new List<NavLane>())
            {
                if (l.AllowedTypes.HasFlag(TransportationType.Pedestrian) && reached.Add(l.End)) todo.Enqueue(l.End);
            }
        }

        Assert.True(walkable.Count > 100, $"{name}: only {walkable.Count} pavement junctions");
        Assert.Equal(walkable.Count, reached.Count);
    }


    [Fact]
    public void AFiledCornerTakesItsPlaceInTheRing()
    {
        /*
         * Four arms at 0, 90, 180 and 270 degrees; corner i between arms i-1 and i. The corner
         * between arms 0 and 1 is missing from the ring and filed as an extra mitre at 45 deg.
         */
        var angles = new[] { 0f, MathF.PI / 2, MathF.PI, -MathF.PI / 2 };
        var c0 = NavJunction.At(new Vector3(5, 0, -5), 0f);    // between 270 and 0
        var c2 = NavJunction.At(new Vector3(-5, 0, 5), 0f);    // between 90 and 180
        var c3 = NavJunction.At(new Vector3(-5, 0, -5), 0f);   // between 180 and 270
        var mitre = NavJunction.At(new Vector3(5, 0, 5), 0f);  // between 0 and 90
        var ring = new List<NavJunction> { c0, null, c2, c3 };

        var result = GenerateNavMapOperator.WithFiledCorners(ring, new[] { c0, c2, c3, mitre },
            angles, Vector2.Zero, Vector2.Zero);
        Assert.Equal(new[] { c0, mitre, c2, c3 }, result);

        // Nothing extra filed: the very same ring.
        Assert.Same(ring, GenerateNavMapOperator.WithFiledCorners(ring, new[] { c0, c2, c3 },
            angles, Vector2.Zero, Vector2.Zero));
    }
}
