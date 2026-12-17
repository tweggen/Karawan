using System.Numerics;
using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-591 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.2, owner D7/D8): a rest point's stable
 * identity, and where a knocked-out player wakes - at the last rest point, or where they fell when
 * they never rested or it no longer exists.
 */
[Collection("RestPoints")]   // the placed-polytope registry is static
public class RestPointTests
{
    private static readonly Vector3 Ball = new(-337.5f, 32.4f, -333.2f);
    private static readonly Vector3 Feet = new(-337.5f, 31.6f, -335.2f);


    [Fact]
    public void TheIdentity_IsClusterAndFragmentIndex_NothingHandedOutInOrder()
    {
        Assert.Equal("cluster-clusters-mydear-0/-1,0,-1",
            RestPoints.IdOf("cluster-clusters-mydear-0", RestPoints.FragmentKey(-1, 0, -1)));
        // The same polytope gets the same id whenever, and in whatever order, its fragment loads.
        var a = RestPoints.Record("c", RestPoints.FragmentKey(3, 0, 4), Ball, Feet);
        var b = RestPoints.Record("c", RestPoints.FragmentKey(3, 0, 4), Ball + Vector3.UnitX, Feet);
        Assert.Equal(RestPoints.IdOf(a), RestPoints.IdOf(b));
        Assert.NotEqual(RestPoints.IdOf(a), RestPoints.IdOf(RestPoints.Record("c", RestPoints.FragmentKey(4, 0, 3), Ball, Feet)));
        Assert.NotEqual(RestPoints.IdOf(a), RestPoints.IdOf(RestPoints.Record("d", RestPoints.FragmentKey(3, 0, 4), Ball, Feet)));
        Assert.Null(RestPoints.IdOf(null));
    }


    [Fact]
    public void NeverRested_WakesWhereTheyFell()
    {
        Assert.Null(RestPoints.WakeSpot(null, Ball, "c"));
        Assert.Null(RestPoints.WakeSpot(new RestPointRecord(), null, null));   // an empty record, as a mapper might make
    }


    [Fact]
    public void PlacedThisSession_WakesWhereTheyRested_BesideTheStand()
    {
        var saved = RestPoints.Record("c", "3,0,4", Ball, Feet);
        Assert.Equal(Feet, RestPoints.WakeSpot(saved, Ball, clusterAtStand: null));
    }


    [Fact]
    public void ThePolytopeMoved_TheSpotMovesWithIt()
    {
        // A regenerated world placed the fragment's polytope elsewhere: the same place beside it.
        var saved = RestPoints.Record("c", "3,0,4", Ball, Feet);
        var moved = Ball + new Vector3(10f, 1f, -4f);
        Assert.Equal(Feet + new Vector3(10f, 1f, -4f), RestPoints.WakeSpot(saved, moved, "c"));
    }


    [Fact]
    public void NotPlacedThisSession_TheSavedSpot_IfItsClusterStillHoldsIt_ElseWhereTheyFell()
    {
        var saved = RestPoints.Record("c", "3,0,4", Ball, Feet);
        Assert.Equal(Feet, RestPoints.WakeSpot(saved, null, "c"));
        Assert.Null(RestPoints.WakeSpot(saved, null, "another"));    // the world changed under it
        Assert.Null(RestPoints.WakeSpot(saved, null, null));         // no cluster there any more
    }


    [Fact]
    public void TheRegistry_KnowsThePlacedPolytopes_AndTheNearest()
    {
        RestPoints.ClearPlaced();
        Assert.Null(RestPoints.PlacedStand("c/0,0,0"));
        Assert.Null(RestPoints.Nearest(Vector3.Zero));

        RestPoints.NotePlaced("c/0,0,0", new Vector3(10f, 0f, 0f));
        RestPoints.NotePlaced("c/1,0,0", new Vector3(400f, 0f, 0f));
        Assert.Equal(new Vector3(10f, 0f, 0f), RestPoints.PlacedStand("c/0,0,0"));
        Assert.Equal("c/1,0,0", RestPoints.Nearest(new Vector3(390f, 0f, 0f))?.Id);
        Assert.Equal("c/0,0,0", RestPoints.Nearest(Vector3.Zero)?.Id);

        // Its fragment loading again places it again: the latest position counts.
        RestPoints.NotePlaced("c/0,0,0", new Vector3(12f, 0f, 0f));
        Assert.Equal(new Vector3(12f, 0f, 0f), RestPoints.PlacedStand("c/0,0,0"));
        Assert.Null(RestPoints.PlacedStand(null));
        RestPoints.ClearPlaced();
    }


    [Fact]
    public void RestingAndWaking_GiveFullHealth()
    {
        Assert.Equal(1000, RestPoints.RestHealth);
        Assert.True(RestPoints.Reach is > 2f and <= 6f, "a few metres from the ball");
    }
}
