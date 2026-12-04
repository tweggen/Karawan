using System;
using System.Numerics;
using nogame.quests.Request;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-526 (lift passenger L-b): how the passenger keeps up with the player on foot - the target
 * behind and beside, walk and run, stopping, stepping back in when lost
 * (docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md §2.2, owner decision D3).
 */
public class PassengerFollowTests
{
    private static readonly Vector3 Player = new(100f, 5f, 100f);
    private static readonly Vector3 North = -Vector3.UnitZ;


    [Fact]
    public void TheTarget_IsBehindAndBeside_OnThePlayersHeight()
    {
        var t = PassengerFollow.TargetFor(Player, North);
        Assert.Equal(Player.Z + PassengerFollow.Behind, t.Z, 4);          // behind: south of a player facing north
        Assert.Equal(PassengerFollow.Beside, MathF.Abs(t.X - Player.X), 4);
        Assert.Equal(Player.Y, t.Y);

        // A facing with a vertical part counts only horizontally; no facing at all still works.
        Assert.Equal(t, PassengerFollow.TargetFor(Player, new Vector3(0f, -5f, -1f)), new Vec3Eq());
        Assert.True(float.IsFinite(PassengerFollow.TargetFor(Player, Vector3.Zero).X));
    }


    [Fact]
    public void Close_ItStands_Near_ItWalks_Far_ItRuns_NeverOvershooting()
    {
        var target = PassengerFollow.TargetFor(Player, North);

        var (p0, g0) = PassengerFollow.Step(target + new Vector3(0.3f, 0f, 0f), target, 0.1f);
        Assert.Equal(PassengerFollow.Gait.Idle, g0);
        Assert.Equal(target.Y, p0.Y);

        var start = target + new Vector3(3f, -2f, 0f);
        var (p1, g1) = PassengerFollow.Step(start, target, 0.1f);
        Assert.Equal(PassengerFollow.Gait.Walk, g1);
        Assert.Equal(PassengerFollow.WalkSpeed * 0.1f, (p1 - start with { Y = target.Y }).Length(), 3);
        Assert.Equal(target.Y, p1.Y);                                       // on the player's height

        var (_, g2) = PassengerFollow.Step(target + new Vector3(10f, 0f, 0f), target, 0.1f);
        Assert.Equal(PassengerFollow.Gait.Run, g2);

        var (p3, _) = PassengerFollow.Step(target + new Vector3(0.8f, 0f, 0f), target, 10f);   // a huge step
        Assert.True(Vector3.Distance(p3, target) <= PassengerFollow.StopWithin, $"{Vector3.Distance(p3, target)}");

        Assert.True(PassengerFollow.RunSpeed > 22f / 3.6f, "a running player could never be caught up with");
    }


    [Fact]
    public void Lost_ForThreeSeconds_ItStepsBackIn_AndTheClockRestarts()
    {
        var clock = new PassengerFollow.LostClock();
        float far = PassengerFollow.LostDistance + 1f;
        // Half-second steps add up exactly (30 x 0.1f is 2.9999998).
        for (int i = 0; i < 5; i++) Assert.False(clock.Update(far, 0.5f));
        Assert.True(clock.Update(far, 0.5f));                              // 3 s
        Assert.False(clock.Update(far, 0.5f));                             // restarted

        var near = new PassengerFollow.LostClock();
        for (int i = 0; i < 5; i++) near.Update(far, 0.5f);
        Assert.False(near.Update(PassengerFollow.LostDistance - 1f, 0.5f)); // back in range: reset
        for (int i = 0; i < 5; i++) Assert.False(near.Update(far, 0.5f));
    }


    private sealed class Vec3Eq : System.Collections.Generic.IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 1e-4f;
        public int GetHashCode(Vector3 v) => 0;
    }
}
