using System.Collections.Generic;
using System.IO;
using System.Numerics;
using builtin.controllers;
using engine.news;
using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-604 (combat C5, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.5): the on-foot touch
 * controls - the dodge and block buttons' events, the tap that picks a participant, and the
 * automatic lock.
 */
public class CombatTouchTests
{
    private static readonly Vector3 Player = Vector3.Zero;

    private static LockCandidate At(int id, float x, float z) => new(id, new Vector3(x, 0f, z));


    private static string _findModels()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "models");
            if (File.Exists(Path.Combine(candidate, "nogame.bindings.json"))) return candidate;
            dir = dir.Parent;
        }
        Assert.Fail("could not locate models/nogame.bindings.json");
        return "";
    }


    // ---- the buttons -------------------------------------------------------------------------

    [Theory]
    [InlineData(CombatTouch.BlockAction)]
    [InlineData(CombatTouch.DodgeAction)]
    [InlineData(CombatTouch.AttackAction)]
    public void AButtonPushesItsActionNeverAKey(string action)
    {
        var press = CombatTouch.ButtonEvent(action, true);
        var release = CombatTouch.ButtonEvent(action, false);
        Assert.Equal(Event.INPUT_ACTION_PRESSED, press.Type);
        Assert.Equal(Event.INPUT_ACTION_RELEASED, release.Type);
        Assert.Equal(action, press.Code);
        Assert.Equal(action, release.Code);
    }


    /** The block and attack buttons drive the actions the mouse buttons are bound to - not twins of them. */
    [Theory]
    [InlineData(CombatTouch.BlockAction)]
    [InlineData(CombatTouch.AttackAction)]
    public void TheBlockAndAttackButtonsDriveTheBoundActions(string action)
    {
        var mapper = new InputMapper();
        mapper.Bindings.FromJsonString(File.ReadAllText(Path.Combine(_findModels(), "nogame.bindings.json")));
        var binding = mapper.Bindings.Find(action);
        Assert.True(binding != null && binding.Controls.Count > 0, $"no control is bound to '{action}'");
    }


    // ---- the tap -----------------------------------------------------------------------------

    [Fact]
    public void AFingerLiftedSoonWhereItWentDownIsATap()
    {
        var tap = new TouchTap();
        tap.Press(1, new Vector2(0.6f, 0.4f), 10f);
        tap.Move(1, new Vector2(0.61f, 0.4f));      // a finger's jitter
        Assert.Equal(new Vector2(0.6f, 0.4f), tap.Release(1, new Vector2(0.605f, 0.4f), 10.2f));
    }


    [Fact]
    public void AFingerThatMovedOrStayedIsNoTap()
    {
        var tap = new TouchTap();
        tap.Press(1, new Vector2(0.6f, 0.4f), 10f);
        tap.Move(1, new Vector2(0.7f, 0.4f));       // a look: dragged away ...
        tap.Move(1, new Vector2(0.6f, 0.4f));       // ... and back
        Assert.Null(tap.Release(1, new Vector2(0.6f, 0.4f), 10.1f));

        tap.Press(2, new Vector2(0.6f, 0.4f), 20f);
        Assert.Null(tap.Release(2, new Vector2(0.6f, 0.4f), 20f + TouchTap.MaxSeconds + 0.1f));

        Assert.Null(tap.Release(3, new Vector2(0.6f, 0.4f), 30f));   // never went down
    }


    [Fact]
    public void FingersAreJudgedEachOnItsOwn()
    {
        var tap = new TouchTap();
        tap.Press(1, new Vector2(0.2f, 0.7f), 0f);  // the move stick, held
        tap.Press(2, new Vector2(0.6f, 0.4f), 1f);  // a tap meanwhile
        tap.Move(1, new Vector2(0.3f, 0.6f));
        Assert.NotNull(tap.Release(2, new Vector2(0.6f, 0.4f), 1.1f));
        Assert.Null(tap.Release(1, new Vector2(0.3f, 0.6f), 5f));
    }


    // ---- picking on screen -------------------------------------------------------------------

    [Fact]
    public void ATapPicksTheNearestScreenPointWithinTheRadius()
    {
        var points = new List<(int, Vector2)> { (1, new Vector2(0.50f, 0.5f)), (2, new Vector2(0.56f, 0.5f)) };
        Assert.Equal(2, LockOn.PickOnScreen(points, new Vector2(0.55f, 0.5f), 1f));
        Assert.Equal(-1, LockOn.PickOnScreen(points, new Vector2(0.8f, 0.5f), 1f));
    }


    [Fact]
    public void TheRadiusIsAShareOfTheScreenHeight()
    {
        // 0.08 across on a 16:9 screen is 0.142 screen heights: beyond the 0.1 radius.
        var points = new List<(int, Vector2)> { (1, new Vector2(0.5f, 0.5f)) };
        Assert.Equal(-1, LockOn.PickOnScreen(points, new Vector2(0.58f, 0.5f), 16f / 9f));
        // 0.08 down is 0.08 screen heights: within it.
        Assert.Equal(1, LockOn.PickOnScreen(points, new Vector2(0.5f, 0.58f), 16f / 9f));
    }


    [Fact]
    public void APointAheadShowsInTheMiddleAndOneBehindNowhere()
    {
        var view = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(1f, 16f / 9f, 0.1f, 100f);
        var ahead = LockOn.ToScreen(new Vector3(0f, 0f, -10f), view, projection, Vector2.Zero, Vector2.One);
        Assert.NotNull(ahead);
        Assert.Equal(0.5f, ahead!.Value.X, 3);
        Assert.Equal(0.5f, ahead.Value.Y, 3);

        var rightAndUp = LockOn.ToScreen(new Vector3(2f, 1f, -10f), view, projection, Vector2.Zero, Vector2.One);
        Assert.True(rightAndUp!.Value.X > 0.5f && rightAndUp.Value.Y < 0.5f, $"{rightAndUp}");

        Assert.Null(LockOn.ToScreen(new Vector3(0f, 0f, 10f), view, projection, Vector2.Zero, Vector2.One));
    }


    // ---- the automatic lock ------------------------------------------------------------------

    [Fact]
    public void TheFirstAttackerIsLockedEvenWhenALaterOneStandsNearerTheCentre()
    {
        var lockOn = new LockOn();
        Assert.Equal(-1, lockOn.Auto(new List<LockCandidate>(), Player));
        Assert.Equal(4, lockOn.Auto(new List<LockCandidate> { At(4, 6f, -2f) }, Player));
        // A backup joins straight ahead: the lock stays on the first.
        Assert.Equal(4, lockOn.Auto(new List<LockCandidate> { At(9, 0f, -5f), At(4, 6f, -2f) }, Player));
    }


    [Fact]
    public void WhenTheLockedOneIsDownTheNextAttackerIsLocked()
    {
        var lockOn = new LockOn();
        lockOn.Auto(new List<LockCandidate> { At(4, 3f, -3f) }, Player);
        lockOn.Auto(new List<LockCandidate> { At(4, 3f, -3f), At(9, 0f, -5f) }, Player);
        var without4 = new List<LockCandidate> { At(9, 0f, -5f) };
        Assert.Null(lockOn.Check(without4, Player));   // down: no candidate any more
        Assert.Equal(9, lockOn.Auto(without4, Player));
    }


    [Fact]
    public void NothingBeyondFifteenMetresIsLockedByItself()
    {
        var lockOn = new LockOn();
        Assert.Equal(-1, lockOn.Auto(new List<LockCandidate> { At(4, 0f, -15.5f) }, Player));
        // It comes nearer: now it is.
        Assert.Equal(4, lockOn.Auto(new List<LockCandidate> { At(4, 0f, -12f) }, Player));
    }


    [Fact]
    public void ATappedParticipantIsLockedAndTheLockHoldsOnIt()
    {
        var candidates = new List<LockCandidate> { At(4, 3f, -3f), At(9, -4f, -6f) };
        var lockOn = new LockOn();
        lockOn.Auto(candidates, Player);
        Assert.Equal(4, lockOn.TargetId);
        Assert.True(lockOn.Select(9, candidates, Player));
        Assert.Equal(9, lockOn.Auto(candidates, Player));   // the automatic lock does not take it back
        Assert.NotNull(lockOn.Check(candidates, Player));
        Assert.Equal(9, lockOn.TargetId);
    }


    [Fact]
    public void ATapOnNoParticipantOrOneTooFarChangesNothing()
    {
        var candidates = new List<LockCandidate> { At(4, 3f, -3f), At(9, 0f, -21f) };
        var lockOn = new LockOn();
        lockOn.Auto(candidates, Player);
        Assert.False(lockOn.Select(77, candidates, Player));
        Assert.False(lockOn.Select(9, candidates, Player));   // beyond the 20 m the lock keeps
        Assert.Equal(4, lockOn.TargetId);
    }
}
