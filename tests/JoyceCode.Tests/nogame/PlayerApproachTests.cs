using nogame.characters.citizen;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-562: a straight-line walker (the walk-up, the fight's approach) never steps across a
 * ledge. CI once had a gang member walk off a 3.8 m block edge toward the player; from below,
 * the floor probe (2 m up) never found the way back and the edge hid the player.
 */
public class PlayerApproachTests
{
    [Fact]
    public void AStepOrAKerbIsWalked_ALedgeIsNot()
    {
        Assert.False(PlayerApproach.IsLedge(20.69f, 20.69f));
        Assert.False(PlayerApproach.IsLedge(20.0f, 20.0f + PlayerApproach.MaxStep));   // up a stair
        Assert.False(PlayerApproach.IsLedge(20.0f, 20.0f - PlayerApproach.MaxStep));   // down a kerb
        Assert.True(PlayerApproach.IsLedge(20.69f, 16.86f));                           // CI run 48813419489
        Assert.True(PlayerApproach.IsLedge(16.86f, 20.0f));
        Assert.True(PlayerApproach.IsLedge(20.0f, 20.0f + PlayerApproach.MaxStep + 0.01f));
    }

    [Fact]
    public void TheFloorIsSampledFinerThanAStepCouldHideALedge()
    {
        // A walker moves at most a few centimetres per frame; the stand-point check samples the
        // line often enough that a ledge between two samples is still between two samples.
        Assert.True(PlayerApproach.SampleSpacing <= PlayerApproach.MaxStep);
    }
}
