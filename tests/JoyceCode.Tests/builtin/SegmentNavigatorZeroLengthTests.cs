using System.Numerics;
using builtin.tools;
using Xunit;

namespace JoyceCode.Tests.builtin;

/**
 * KAR-509: a route with two consecutive waypoints at the same position - an NPC standing on
 * the lane end its route starts with, or a destination on the last lane end - is a segment of
 * length 0. The navigator divided by that length, and the NPC's position became NaN.
 */
public class SegmentNavigatorZeroLengthTests
{
    private static SegmentEnd End(Vector3 p) => new() { Position = p, Up = Vector3.UnitY, Right = Vector3.UnitX };

    private static void _walk(SegmentRoute route)
    {
        var nav = new SegmentNavigator { SegmentRoute = route, Speed = 1.25f };
        nav.NavigatorLoad();
        for (int i = 0; i < 400; i++)
        {
            nav.NavigatorBehave(0.1f);
            nav.NavigatorGetTransformation(out var pos, out var rot);
            Assert.True(float.IsFinite(pos.X) && float.IsFinite(pos.Y) && float.IsFinite(pos.Z), $"frame {i}: position {pos}");
            Assert.True(float.IsFinite(rot.X) && float.IsFinite(rot.W), $"frame {i}: orientation {rot}");
        }
    }

    [Fact]
    public void ADuplicatedStartPoint_LeavesThePositionFinite()
    {
        var a = new Vector3(0, 2, 0);
        var route = new SegmentRoute();
        route.Segments.Add(End(a));
        route.Segments.Add(End(a));
        route.Segments.Add(End(new Vector3(10, 2, 0)));
        route.Segments.Add(End(new Vector3(10, 2, 10)));
        _walk(route);
    }

    [Fact]
    public void ADuplicatedPointMidRouteAndAtTheEnd_LeavesThePositionFinite()
    {
        var b = new Vector3(10, 2, 0);
        var route = new SegmentRoute();
        route.Segments.Add(End(new Vector3(0, 2, 0)));
        route.Segments.Add(End(b));
        route.Segments.Add(End(b));
        route.Segments.Add(End(new Vector3(10, 2, 10)));
        route.Segments.Add(End(new Vector3(10, 2, 10)));
        _walk(route);
    }
}
