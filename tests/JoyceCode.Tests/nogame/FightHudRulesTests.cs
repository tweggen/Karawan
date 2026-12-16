using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.nogame;


/**
 * KAR-590 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.6, owner D5): the fight HUD's
 * arithmetic - the gauge for a health value, how long a bar stays, how often it refreshes.
 */
public class FightHudRulesTests
{
    [Fact]
    public void TheGaugeIsTheShareOfFullWidth()
    {
        Assert.Equal(4095, FightHudRules.GaugeOf(500f, 500f));
        Assert.Equal(3276, FightHudRules.GaugeOf(400f, 500f));    // one punch (KAR-587: 100 of 500)
        Assert.Equal(2457, FightHudRules.GaugeOf(300f, 500f));
        Assert.Equal(2048, FightHudRules.GaugeOf(500f, 1000f));   // the player's own bar
        Assert.Equal(4095, FightHudRules.GaugeOf(1200f, 1000f));  // never past full
    }


    /** OSDText draws no gauge at 0: one point left must still show, and 0 must show none. */
    [Fact]
    public void AnythingLeftShows_NothingLeftIsEmpty()
    {
        Assert.Equal(1, FightHudRules.GaugeOf(0.01f, 500f));
        Assert.Equal(0, FightHudRules.GaugeOf(0f, 500f));
        Assert.Equal(0, FightHudRules.GaugeOf(-5f, 500f));
        Assert.Equal(0, FightHudRules.GaugeOf(100f, 0f));        // no max: no bar
        Assert.Equal(0, FightHudRules.GaugeOf(float.NaN, 500f));
    }


    /** Shown while the fight runs and for 3 s after, so the player sees the knock-down; at most 10 refreshes a second. */
    [Fact]
    public void ABarStaysThreeSecondsAfterItsFight()
    {
        Assert.True(FightHudRules.StillShown(-1f));
        Assert.True(FightHudRules.StillShown(0f));
        Assert.True(FightHudRules.StillShown(2.9f));
        Assert.False(FightHudRules.StillShown(3f));
        Assert.Equal(3f, FightHudRules.LingerSeconds);
        Assert.True(FightHudRules.RefreshInterval >= 0.1f);
    }
}
