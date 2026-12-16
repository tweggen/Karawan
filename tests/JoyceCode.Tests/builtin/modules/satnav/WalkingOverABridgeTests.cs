using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using engine.navigation;
using engine.streets;
using engine.streets.generation;
using engine.world;
using JoyceCode.Tests.engine.streets;
using Xunit;

namespace JoyceCode.Tests.builtin.modules.satnav;


/**
 * KAR-581 - walkers on ramps and bridges, beside the deck (owner decision 2026-12-15), not in
 * tunnels (owner decision 2026-12-16).
 *
 * Measured over the 70 shipped cities before the tests were written:
 *   - 1474 ramps, 643 bridges, 94 tunnels. A deck is the carriageway and nothing else.
 *   - 640 of 643 bridges reachable on foot; the other three stand between two dead-end roads
 *     no walking lane reaches at all.
 *   - a walker 1 to 2 m in from a deck edge stands 0.002 to 0.296 m above the drawn deck
 *     (593010 samples), the kerb's 0.15 m at the median.
 *   - a walker on the pavement near a deck: 1274 of 8899 positions took the cursor onto a deck
 *     lane above them before NavClusterContent measured from the caller's own height; none
 *     now.
 *
 * The cities: Yelukhdidru, where the player starts (one bridge); Luyovuppeefe, whose ramp foot
 * seam runs 57 m along the ramp - the case that decided how a foot corner gets its height;
 * Koruapis, two bridges in a small city.
 */
public class WalkingOverABridgeTests
{
    private sealed class City
    {
        internal ClusterDesc Cluster;
        internal StrokeStore Store;
        internal NavClusterContent Content;
        internal Vector2 V2Cluster;
        internal HashSet<NavLane> DeckLanes = new();
        internal HashSet<NavJunction> Walkable = new();
    }


    private static float _distanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float l2 = ab.LengthSquared();
        float t = l2 > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }


    private static Vector2 _plan(NavJunction nj) => new(nj.Position.X, nj.Position.Z);


    /** The pedestrian lanes running along one edge of a stroke's carriageway. */
    private static List<NavLane> _lanesAlong(City city, Vector2 cA, Vector2 cB)
    {
        var a = cA + city.V2Cluster;
        var b = cB + city.V2Cluster;
        return city.Content.Lanes.Where(l =>
                l.AllowedTypes.HasFlag(TransportationType.Pedestrian)
                && _distanceToSegment(_plan(l.Start), a, b) < 0.05f
                && _distanceToSegment(_plan(l.End), a, b) < 0.05f)
            .ToList();
    }


    private static City _city(string name)
    {
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        var cd = clusters.Single(x => x.Name == name);
        var (store, _) = StreetHarness.GenerateHeavyFirstReporting(cd.IdString, cd.Size,
            sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y));
        cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, store);
        var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString);
        var city = new City
        {
            Cluster = cd,
            Store = store,
            Content = GenerateNavMapOperator.ContentOf(cd, store, quarters, new NavCluster()),
            V2Cluster = new Vector2(cd.Pos.X, cd.Pos.Z)
        };
        foreach (var l in city.Content.Lanes)
        {
            if (!l.AllowedTypes.HasFlag(TransportationType.Pedestrian)) continue;
            city.Walkable.Add(l.Start);
            city.Walkable.Add(l.End);
        }
        foreach (var s in store.GetStrokes().Where(GenerateNavMapOperator.CarriesWalkersOnItsDeck))
        {
            foreach (var (cA, cB, inward) in GenerateNavMapOperator.DeckEdgesOf(s))
            {
                foreach (var l in _lanesAlong(city, cA, cB))
                {
                    if (l.KerbSide == new Vector3(inward.X, 0f, inward.Y)) city.DeckLanes.Add(l);
                }
            }
        }
        city.Content.Recompile();
        return city;
    }


    /**
     * Every ramp and bridge has a walking lane along both its edges, and a walker on it -
     * anywhere from 1 to 2 m in from the edge, the spread NpcWalkStyle gives - stands on the
     * drawn deck: at most 0.3 m above it (the ticket's bound) and never below it.
     */
    [Theory]
    [InlineData("Yelukhdidru")]
    [InlineData("Luyovuppeefe")]
    [InlineData("Koruapis")]
    public void AWalkerOnADeckStandsOnIt(string name)
    {
        var city = _city(name);
        var hs = city.Cluster.StreetHeightSource;
        var decks = city.Store.GetStrokes().Where(GenerateNavMapOperator.CarriesWalkersOnItsDeck).ToList();
        Assert.NotEmpty(decks);

        float worstAbove = float.MinValue, worstBelow = float.MaxValue;
        foreach (var s in decks)
        {
            var surface = RoadSurface.OfStroke(s, hs, city.V2Cluster);
            Assert.NotNull(surface);
            foreach (var (cA, cB, inward) in GenerateNavMapOperator.DeckEdgesOf(s))
            {
                /*
                 * The lanes that step their walker onto this deck. A pavement lane of the block
                 * a ramp rises over can touch the ramp's edge near its foot; it is not one.
                 */
                var v3Inward = new Vector3(inward.X, 0f, inward.Y);
                var lanes = _lanesAlong(city, cA, cB).Where(l => l.KerbSide == v3Inward).ToList();
                Assert.True(lanes.Count > 0, $"{name}: {s.Kind} {s.Sid} has no walking lane along an edge");
                foreach (var l in lanes)
                {
                    for (int i = 0; i <= 10; i++)
                    {
                        float t = i / 10f;
                        float walker = NavJunction.WalkingHeightOf(
                            float.Lerp(l.Start.GroundHeight, l.End.GroundHeight, t));
                        foreach (float off in new[] { 1f, 1.5f, 2f })
                        {
                            var p = Vector2.Lerp(_plan(l.Start), _plan(l.End), t) + inward * off;
                            float d = walker - surface.Value.SurfaceHeightAt(p);
                            worstAbove = Single.Max(worstAbove, d);
                            worstBelow = Single.Min(worstBelow, d);
                        }
                    }
                }
            }
        }

        Assert.True(worstAbove <= 0.3f, $"{name}: a walker {worstAbove:F3} m above the deck");
        Assert.True(worstBelow >= 0f, $"{name}: a walker {-worstBelow:F3} m inside the deck");
    }


    /**
     * A tunnel and the ramps down to it carry no walker (owner decision): no pedestrian lane
     * runs along either edge of one.
     */
    [Theory]
    [InlineData("Koruapis")]
    [InlineData("Tipur")]
    public void ATunnelCarriesNoWalker(string name)
    {
        var city = _city(name);
        Assert.Contains(city.Store.GetStrokes(), s => s.Kind == StrokeKind.Tunnel);
        foreach (var s in city.Store.GetStrokes())
        {
            if (!StrokeKinds.IsStructure(s.Kind) || GenerateNavMapOperator.CarriesWalkersOnItsDeck(s)) continue;
            var edges = GenerateNavMapOperator.DeckEdgesOf(s);
            if (edges == null) continue;
            foreach (var (cA, cB, inward) in edges)
            {
                // A deck lane is the one that steps its walker onto that stroke's carriageway.
                Assert.DoesNotContain(_lanesAlong(city, cA, cB),
                    l => l.KerbSide == new Vector3(inward.X, 0f, inward.Y));
            }
        }
    }


    /**
     * The ticket's "done when": a pedestrian route crosses a bridge. For every bridge, the A*
     * from the pavement at one foot of its structure to the pavement at the other finds a
     * route, and in each city at least one goes over the deck - the others are shorter round
     * on the ground, which is the A*'s call. In the
     * start city the one bridge is crossed.
     */
    [Theory]
    [InlineData("Yelukhdidru")]
    [InlineData("Luyovuppeefe")]
    [InlineData("Koruapis")]
    public void AWalkerCrossesABridge(string name)
    {
        var city = _city(name);
        var bridges = city.Store.GetStrokes().Where(s => s.Kind == StrokeKind.Bridge).ToList();
        Assert.NotEmpty(bridges);

        int routed = 0, over = 0;
        foreach (var bridge in bridges)
        {
            var feet = new List<StreetPoint>();
            var seen = new HashSet<Stroke> { bridge };
            var todo = new Stack<Stroke>();
            todo.Push(bridge);
            while (todo.Count > 0)
            {
                var s = todo.Pop();
                foreach (var sp in new[] { s.A, s.B })
                {
                    if (sp.Level == 0)
                    {
                        feet.Add(sp);
                        continue;
                    }
                    foreach (var t in sp.GetAngleArray())
                    {
                        if (seen.Add(t)) todo.Push(t);
                    }
                }
            }
            Assert.Equal(2, feet.Count);

            NavJunction pavementAt(StreetPoint foot) => city.Walkable
                .Where(j => !j.OnVerge)
                .OrderBy(j => Vector2.Distance(_plan(j), foot.Pos + city.V2Cluster))
                .First();
            var from = pavementAt(feet[0]);
            var to = pavementAt(feet[1]);
            var cFrom = city.Content.TryCreateCursor(from.Position with { Y = from.WalkingHeight },
                TransportationType.Pedestrian).Result;
            var cTo = city.Content.TryCreateCursor(to.Position with { Y = to.WalkingHeight },
                TransportationType.Pedestrian).Result;
            var route = new LocalPathfinder(cFrom, cTo, TransportationType.Pedestrian).Pathfind();

            Assert.True(route != null && route.Count > 0, $"{name}: no walk between the feet of bridge {bridge.Sid}");
            ++routed;
            if (route.Any(city.DeckLanes.Contains)) ++over;
        }

        Assert.Equal(bridges.Count, routed);
        Assert.True(over > 0, $"{name}: no route between the feet of any bridge goes over it");
        if (name == "Yelukhdidru") Assert.Equal(1, over);
    }


    /**
     * A walker on the pavement near a deck keeps to the ground: the cursor never takes it to a
     * deck lane that is more than 3 m above it where it is nearest. Before KAR-581 the cursor
     * measured from the cluster's mid height, not the walker's, and 1274 of 8899 such
     * positions over the shipped world went up onto the deck.
     */
    [Theory]
    [InlineData("Yelukhdidru")]
    [InlineData("Luyovuppeefe")]
    [InlineData("Koruapis")]
    public void AWalkerUnderADeckKeepsToTheGround(string name)
    {
        var city = _city(name);
        var decks = city.Store.GetStrokes().Where(GenerateNavMapOperator.CarriesWalkersOnItsDeck)
            .Select(s => (s.A.Pos + city.V2Cluster, s.B.Pos + city.V2Cluster)).ToList();

        int probes = 0, wentUp = 0;
        foreach (var l in city.Content.Lanes)
        {
            if (!l.AllowedTypes.HasFlag(TransportationType.Pedestrian)) continue;
            if (l.Start.OnVerge || l.End.OnVerge || l.KerbSide == Vector3.Zero) continue;
            var wp = PedestrianRoute.WaypointAt(l, PedestrianRoute.SidewalkOffset);
            var p = new Vector2(wp.X, wp.Z);
            if (!decks.Any(d => _distanceToSegment(p, d.Item1, d.Item2) < 25f)) continue;

            ++probes;
            var cursor = city.Content.TryCreateCursor(wp, TransportationType.Pedestrian).Result;
            Assert.NotNull(cursor.Lane);
            var a = _plan(cursor.Lane.Start);
            var ab = _plan(cursor.Lane.End) - a;
            float t = ab.LengthSquared() > 1e-6f
                ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f)
                : 0f;
            float y = NavJunction.WalkingHeightOf(
                float.Lerp(cursor.Lane.Start.GroundHeight, cursor.Lane.End.GroundHeight, t));
            if (y > wp.Y + 3f) ++wentUp;
        }

        Assert.True(probes > 0, $"{name}: no pavement near a deck to probe");
        Assert.Equal(0, wentUp);
    }


    /**
     * Which structures carry walkers: ramps and bridges up to a deck, not a tunnel and not
     * the ramps down to one, and not an ordinary street (it has its pavement or verge).
     */
    [Fact]
    public void RampsAndBridgesCarryWalkers_TunnelsDoNot()
    {
        Stroke s(StrokeKind kind, sbyte la, sbyte lb) => new()
        {
            A = new StreetPoint { ClusterId = 0, Level = la },
            B = new StreetPoint { ClusterId = 0, Level = lb },
            Kind = kind
        };

        Assert.True(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Ramp, 0, 1)));
        Assert.True(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Ramp, 1, 0)));
        Assert.True(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Bridge, 1, 1)));
        Assert.False(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Ramp, 0, -1)));
        Assert.False(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Tunnel, -1, -1)));
        Assert.False(GenerateNavMapOperator.CarriesWalkersOnItsDeck(s(StrokeKind.Street, 0, 0)));
    }


    /**
     * The profile keeps the two corner heights it is given and bends wherever the surface does
     * along the line a walker walks, 1.5 m in from the edge, taking the surface's height there.
     *
     * A carriageway 10 m wide climbing 20 to 50 whose A junction is bent (its section points
     * 10 m apart along the stroke) and whose B junction is bent the other way - the shape of
     * RoadTessellationTests.EachEdgeOfAStripGetsItsOwnCrossingOfEachSeam.
     */
    [Fact]
    public void DeckEdgeProfile_FollowsTheSurfaceWhereTheWalkerIs()
    {
        var surface = RoadSurface.Of(
            Vector2.Zero, Vector2.UnitX,
            new Vector2(10f, -5f), new Vector2(20f, 5f),
            new Vector2(90f, -5f), new Vector2(80f, 5f),
            20f, 50f);

        // The left edge, walked 1.5 m in from it (towards +Y).
        Vector2 cA = new(10f, -5f), cB = new(90f, -5f), inward = Vector2.UnitY;
        var profile = GenerateNavMapOperator.DeckEdgeProfile(surface, cA, cB, inward, 18f, 48f);

        Assert.Equal((0f, 18f), profile[0]);
        Assert.Equal((1f, 48f), profile[^1]);
        Assert.True(profile.Count > 2, "a bent carriageway must bend the walker's line");

        for (int k = 1; k < profile.Count - 1; k++)
        {
            Assert.True(profile[k].T > profile[k - 1].T);
            var walk = Vector2.Lerp(cA, cB, profile[k].T) + inward * PedestrianRoute.SidewalkOffset;
            Assert.Equal(surface.SurfaceHeightAt(walk) - MetaGen.CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE,
                profile[k].Ground, 3);
        }
    }
}
