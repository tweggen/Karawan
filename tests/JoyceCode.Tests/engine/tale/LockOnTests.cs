using System.Collections.Generic;
using System.Numerics;
using builtin.controllers;
using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-603 (combat C4, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.4, owner E4): which
 * opponent the player locks on to, cycling, release, and the right-stick click.
 */
public class LockOnTests
{
    private static readonly Vector3 Player = Vector3.Zero;
    private static readonly Vector3 North = -Vector3.UnitZ;

    private static LockCandidate At(int id, float x, float z, float y = 0f) => new(id, new Vector3(x, y, z));


    [Fact]
    public void TheCandidateNearestTheCentreOfViewIsChosen()
    {
        var candidates = new List<LockCandidate>
        {
            At(1, 3f, -3f),     // 45 degrees right, close
            At(2, -1f, -10f),   // almost straight ahead, further
            At(3, 0f, 5f),      // behind
        };
        Assert.Equal(2, LockOn.Choose(candidates, Player, North));
    }


    [Fact]
    public void OnATieTheNearerIsChosenAndHeightDoesNotCount()
    {
        var candidates = new List<LockCandidate> { At(1, 0f, -8f), At(2, 0f, -4f, y: 3f) };
        Assert.Equal(2, LockOn.Choose(candidates, Player, North));
    }


    [Fact]
    public void NothingBeyondFifteenMetresIsLocked()
    {
        var candidates = new List<LockCandidate> { At(1, 0f, -15.5f) };
        Assert.Equal(-1, LockOn.Choose(candidates, Player, North));
        Assert.Equal(1, LockOn.Choose(new List<LockCandidate> { At(1, 0f, -14.5f) }, Player, North));
        var lockOn = new LockOn();
        Assert.Equal(-1, lockOn.Press(candidates, Player, North));
        Assert.False(lockOn.IsLocked);
    }


    [Fact]
    public void PressingAgainCyclesThroughEveryParticipantOnceThenReleases()
    {
        var candidates = new List<LockCandidate> { At(1, 0f, -5f), At(2, 4f, -4f), At(3, -6f, -2f) };
        var lockOn = new LockOn();
        Assert.Equal(1, lockOn.Press(candidates, Player, North));
        // The camera now looks at the target - the order must not depend on that.
        Assert.Equal(2, lockOn.Press(candidates, Player, Vector3.Normalize(new Vector3(0f, 0f, -5f))));
        Assert.Equal(3, lockOn.Press(candidates, Player, Vector3.Normalize(new Vector3(4f, 0f, -4f))));
        Assert.Equal(-1, lockOn.Press(candidates, Player, Vector3.Normalize(new Vector3(-6f, 0f, -2f))));
        Assert.False(lockOn.IsLocked);
        // A new round starts with the best again.
        Assert.Equal(1, lockOn.Press(candidates, Player, North));
    }


    [Fact]
    public void WithOneParticipantTheSecondPressReleases()
    {
        var candidates = new List<LockCandidate> { At(7, 1f, -3f) };
        var lockOn = new LockOn();
        Assert.Equal(7, lockOn.Press(candidates, Player, North));
        Assert.Equal(-1, lockOn.Press(candidates, Player, North));
        Assert.Equal(7, lockOn.Press(candidates, Player, North));
    }


    [Fact]
    public void TheLockHoldsWhileTheTargetFightsWithinTwentyMetres()
    {
        var lockOn = new LockOn();
        lockOn.Press(new List<LockCandidate> { At(4, 0f, -10f) }, Player, North);
        // It walked off to 18 m: beyond the 15 m to lock, within the 20 m to keep.
        var at = lockOn.Check(new List<LockCandidate> { At(4, 0f, -18f) }, Player);
        Assert.Equal(new Vector3(0f, 0f, -18f), at);
        Assert.True(lockOn.IsLocked);
    }


    [Fact]
    public void TheLockReleasesBeyondTwentyMetres()
    {
        var lockOn = new LockOn();
        lockOn.Press(new List<LockCandidate> { At(4, 0f, -10f) }, Player, North);
        Assert.Null(lockOn.Check(new List<LockCandidate> { At(4, 0f, -20.5f) }, Player));
        Assert.False(lockOn.IsLocked);
    }


    [Fact]
    public void TheLockReleasesWhenTheTargetIsNoCandidateAnyMore()
    {
        // Down (fight health 0) or its fight over: WalkController no longer lists it.
        var lockOn = new LockOn();
        lockOn.Press(new List<LockCandidate> { At(4, 0f, -3f), At(5, 2f, -3f) }, Player, North);
        Assert.Equal(4, lockOn.TargetId);
        Assert.Null(lockOn.Check(new List<LockCandidate> { At(5, 2f, -3f) }, Player));
        Assert.False(lockOn.IsLocked);
        Assert.Equal(-1, lockOn.TargetId);
    }


    [Fact]
    public void AReleaseStartsANewRound()
    {
        var candidates = new List<LockCandidate> { At(1, 0f, -5f), At(2, 4f, -4f) };
        var lockOn = new LockOn();
        lockOn.Press(candidates, Player, North);
        lockOn.Release();
        Assert.Equal(1, lockOn.Press(candidates, Player, North));
    }


    // ---- the right-stick click ---------------------------------------------------------------

    [Fact]
    public void AStickPressedAndReleasedWithoutMovingIsAClick()
    {
        var c = new StickClick();
        c.Press();
        c.Moved(0.1f);    // resting jitter
        Assert.True(c.Release());
    }


    [Fact]
    public void AStickMovedWhilePressedZoomsAndIsNoClick()
    {
        var c = new StickClick();
        c.Press();
        c.Moved(0.8f);
        c.Moved(0.0f);    // back to the centre before the release: still no click
        Assert.False(c.Release());
        // The next press is judged on its own.
        c.Press();
        Assert.True(c.Release());
    }


    [Fact]
    public void AReleaseWithoutAPressIsNoClickAndMovementUnpressedIsIgnored()
    {
        var c = new StickClick();
        c.Moved(1f);
        Assert.False(c.Release());
        c.Press();
        Assert.True(c.Release());
    }
}
