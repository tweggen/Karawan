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
     * The shipped start city is one walking network, and the start area reaches all of it.
     * Before: 290 pavement junctions in two pieces, 284 and the 6 of the start triangle.
     */
    [Fact]
    public void TheShippedStartCityIsOneWalkingNetwork()
    {
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        var cd = clusters.Single(x => x.Name == "Yelukhdidru");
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

        var startArea = new Vector2(-340f, -372f);
        var from = walkable.OrderBy(j => Vector2.Distance(new Vector2(j.Position.X, j.Position.Z), startArea)).First();
        Assert.True(Vector2.Distance(new Vector2(from.Position.X, from.Position.Z), startArea) < 10f,
            $"no pavement junction at the start area; nearest is {from.Position}");

        // Lanes are directed: follow them as a walker's route would.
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

        Assert.Equal(walkable.Count, reached.Count);
        Assert.True(walkable.Count >= 280, $"only {walkable.Count} pavement junctions");
    }
}
