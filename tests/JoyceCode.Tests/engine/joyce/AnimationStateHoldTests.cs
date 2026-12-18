using engine.joyce;
using Xunit;

namespace JoyceCode.Tests.engine.joyce;

/**
 * KAR-600 (combat C1): a clip can be held at a frame its owner drives - an NPC's strike winds up
 * by scrubbing the punch clip's draw-back. AnimationState.Advance is the AnimationSystem's whole
 * playback rule.
 */
public class AnimationStateHoldTests
{
    private static (Model, AnimationState) _withClip(uint nFrames, bool isOneShot)
    {
        var model = new Model();
        model.AnimationCollection.MapAnimations = new()
        {
            ["Punch"] = new ModelAnimation { Name = "Punch", NFrames = nFrames },
            ["Idle"] = new ModelAnimation { Name = "Idle", NFrames = 30 },
        };
        var state = new AnimationState();
        Assert.True(state.SetAnimation(model, "Punch", 0, isOneShot));
        return (model, state);
    }


    [Fact]
    public void AHeldClip_StaysAtItsFrame()
    {
        var (_, state) = _withClip(47, isOneShot: true);
        state.Hold(7);
        state.Advance(4);
        state.Advance(4);
        Assert.Equal(7, state.ModelAnimationFrame);
        Assert.True(state.IsHeldNow);
    }


    [Fact]
    public void HoldingAgain_MovesTheFrame_SoTheOwnerCanScrub()
    {
        var (_, state) = _withClip(47, isOneShot: true);
        state.Hold(3);
        state.Advance(1);
        state.Hold(9);
        state.Advance(1);
        Assert.Equal(9, state.ModelAnimationFrame);
    }


    [Fact]
    public void Hold_ClampsToTheLastFrame()
    {
        var (_, state) = _withClip(47, isOneShot: true);
        state.Hold(200);
        Assert.Equal(46, state.ModelAnimationFrame);
    }


    [Fact]
    public void SelectingAClip_ReleasesTheHold()
    {
        var (model, state) = _withClip(47, isOneShot: true);
        state.Hold(5);
        Assert.True(state.SetAnimation(model, "Punch", 15, isOneShot: true));
        Assert.False(state.IsHeldNow);
        state.Advance(6);
        Assert.Equal(21, state.ModelAnimationFrame);

        state.Hold(5);
        Assert.True(state.SetAnimation(model, "Idle"));
        Assert.False(state.IsHeldNow);
    }


    [Fact]
    public void WithoutAHold_PlaybackIsUnchanged()
    {
        var (model, state) = _withClip(47, isOneShot: true);
        state.Advance(40);
        state.Advance(40);
        Assert.Equal(46, state.ModelAnimationFrame);      // a one-shot stops at its last frame

        Assert.True(state.SetAnimation(model, "Idle"));
        state.Advance(25);
        state.Advance(10);
        Assert.Equal(5, state.ModelAnimationFrame);       // a loop wraps
    }


    [Fact]
    public void HoldWithoutAClip_DoesNothing()
    {
        var state = new AnimationState();
        state.Hold(3);
        state.Advance(2);
        Assert.False(state.IsHeldNow);
        Assert.Equal(0, state.ModelAnimationFrame);
    }
}
