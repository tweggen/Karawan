using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using Xunit;

namespace JoyceCode.Tests.builtin.modules.satnav;


/**
 * KAR-574: a route walks to the junction it joins the network at when the path turns there,
 * rather than cutting the corner to the far end of the first lane.
 */
public class PedestrianRouteJoinTests
{
    private static readonly NavJunction J = NavJunction.At(new Vector3(0, 0, 0), 32f);
    private static readonly NavJunction Behind = NavJunction.At(new Vector3(-30, 0, 0), 30f);
    private static readonly NavJunction Ahead = NavJunction.At(new Vector3(30, 0, 0), 32f);
    private static readonly NavJunction Across = NavJunction.At(new Vector3(20, 0, 25), 32f);

    private static NavLane _lane(NavJunction a, NavJunction b, Vector3 kerb = default)
        => new() { Start = a, End = b, KerbSide = kerb };


    [Fact]
    public void ThePathTurnsAtTheJunction_TheWalkerGoesThereFirst()
    {
        var mine = _lane(Behind, J, new Vector3(0, 0, -1));
        var crossing = _lane(J, Across);

        var join = PedestrianRoute.JoinWaypointFor(mine, J, crossing, 1.5f);

        Assert.NotNull(join);
        Assert.Equal(new Vector3(0, J.WalkingHeight, -1.5f), join.Value);
    }


    [Fact]
    public void ThePathGoesOnAlongItsOwnLane_NoDetour()
    {
        var mine = _lane(Behind, J);
        Assert.Null(PedestrianRoute.JoinWaypointFor(mine, J, _lane(J, Behind), 1.5f));
        Assert.Null(PedestrianRoute.JoinWaypointFor(mine, J, mine, 1.5f));

        // The walker stands between J and Ahead and the path runs from J to Ahead: straight on.
        var ahead = _lane(J, Ahead);
        Assert.Null(PedestrianRoute.JoinWaypointFor(ahead, J, ahead, 1.5f));
        Assert.Null(PedestrianRoute.JoinWaypointFor(_lane(Ahead, J), J, ahead, 1.5f));
    }


    [Fact]
    public void ThePathDoesNotStartThere_OrSomethingIsMissing_Nothing()
    {
        var mine = _lane(Behind, J);
        Assert.Null(PedestrianRoute.JoinWaypointFor(mine, J, _lane(Ahead, Across), 1.5f));
        Assert.Null(PedestrianRoute.JoinWaypointFor(null, J, _lane(J, Across), 1.5f));
        Assert.Null(PedestrianRoute.JoinWaypointFor(mine, null, _lane(J, Across), 1.5f));
        Assert.Null(PedestrianRoute.JoinWaypointFor(mine, J, null, 1.5f));
    }
}
