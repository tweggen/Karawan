using System.Numerics;
using builtin.modules.satnav;
using builtin.modules.satnav.desc;
using Xunit;

namespace JoyceCode.Tests.builtin.modules.satnav;

/**
 * KAR-573: an NPC that appears along its way stands on the pavement at the lane's height, and a
 * route of two lanes is only a walk if the lanes meet.
 */
public class PedestrianPavementTests
{
    static NavLane Lane(NavJunction a, NavJunction b, Vector3 kerbSide = default)
    {
        var l = new NavLane { Start = a, End = b, Length = Vector3.Distance(a.Position, b.Position), KerbSide = kerbSide };
        a.StartingLanes.Add(l);
        b.EndingLanes.Add(l);
        return l;
    }


    [Fact]
    public void OnPavementBeside_ProjectsOntoTheLane_AtItsWalkingHeight()
    {
        // A lane climbing 10 m over 40 m.
        var a = NavJunction.At(new Vector3(0f, 0f, 0f), 20f);
        var b = NavJunction.At(new Vector3(40f, 0f, 0f), 30f);
        var lane = Lane(a, b);

        // Beside the lane, a quarter of the way along, 6 m off and 5 m too low.
        var p = PedestrianRoute.OnPavementBeside(lane, new Vector3(10f, 17.5f, 6f), sidewalkOffset: 0f);

        Assert.Equal(10f, p.X, 3);
        Assert.Equal(0f, p.Z, 3);
        Assert.Equal(NavJunction.WalkingHeightOf(22.5f), p.Y, 3);
    }


    [Fact]
    public void OnPavementBeside_StepsOntoTheKerbSide_AndStaysWithinTheLane()
    {
        var a = NavJunction.At(new Vector3(0f, 0f, 0f), 5f);
        var b = NavJunction.At(new Vector3(20f, 0f, 0f), 5f);
        var lane = Lane(a, b, kerbSide: Vector3.UnitZ);

        var p = PedestrianRoute.OnPavementBeside(lane, new Vector3(35f, 0f, -3f), sidewalkOffset: 1.5f);

        Assert.Equal(20f, p.X, 3);   // past the end: clamped to it
        Assert.Equal(1.5f, p.Z, 3);  // on the pavement, not the kerb
        Assert.Equal(NavJunction.WalkingHeightOf(5f), p.Y, 3);
    }


    [Fact]
    public void OnPavementBeside_WithoutALane_KeepsThePosition()
    {
        var at = new Vector3(1f, 2f, 3f);
        Assert.Equal(at, PedestrianRoute.OnPavementBeside(null, at));
    }


    [Fact]
    public void LanesMeet_OnlyWhenTheyShareAJunction()
    {
        var a = NavJunction.At(new Vector3(0f, 0f, 0f), 0f);
        var b = NavJunction.At(new Vector3(10f, 0f, 0f), 0f);
        var c = NavJunction.At(new Vector3(20f, 0f, 0f), 0f);
        var far1 = NavJunction.At(new Vector3(500f, 0f, 0f), 0f);
        var far2 = NavJunction.At(new Vector3(510f, 0f, 0f), 0f);

        var ab = Lane(a, b);
        var bc = Lane(b, c);
        var cb = Lane(c, b);
        var away = Lane(far1, far2);

        Assert.True(PedestrianRoute.LanesMeet(ab, bc));
        Assert.True(PedestrianRoute.LanesMeet(ab, cb));
        Assert.True(PedestrianRoute.LanesMeet(bc, ab));
        Assert.False(PedestrianRoute.LanesMeet(ab, away));
        Assert.False(PedestrianRoute.LanesMeet(ab, null));
    }
}
