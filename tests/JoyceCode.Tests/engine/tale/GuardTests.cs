using System.Numerics;
using engine.tale;
using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-602 (combat C3, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.3, owner E3/E5): block,
 * parry, riposte, flinch and the left trigger read as a held button.
 */
public class GuardTests
{
    private const float Dt = 1f / 60f;


    // ---- what a strike does ---------------------------------------------------------------

    [Theory]
    // blockingFor, covered, hasStamina -> outcome (the strike lands, no dodge)
    [InlineData(-1f, true, true, StrikeResult.Hit)]            // not blocking
    [InlineData(0f, true, true, StrikeResult.Parried)]          // the block started this frame
    [InlineData(0.2f, true, true, StrikeResult.Parried)]        // the edge of the parry window
    [InlineData(0.2f, true, false, StrikeResult.Parried)]       // a parry costs nothing, needs nothing
    [InlineData(0.25f, true, true, StrikeResult.Blocked)]
    [InlineData(3f, true, true, StrikeResult.Blocked)]
    [InlineData(3f, true, false, StrikeResult.GuardBroken)]     // no stamina: the guard breaks
    [InlineData(3f, false, true, StrikeResult.Hit)]             // struck from the side: the guard does not cover
    [InlineData(0.1f, false, true, StrikeResult.Hit)]
    public void AStrikeThatLandsAsksTheGuard(float blockingFor, bool covered, bool hasStamina, StrikeResult expected)
        => Assert.Equal(expected, ConfrontationRules.StrikeOutcome(true, false, false, blockingFor, covered, hasStamina));


    [Fact]
    public void ADodgeBeatsTheGuardAndAMissNeedsNone()
    {
        Assert.Equal(StrikeResult.Dodged, ConfrontationRules.StrikeOutcome(true, true, true, 0.1f, true, true));
        Assert.Equal(StrikeResult.Missed, ConfrontationRules.StrikeOutcome(false, false, false, 0.1f, true, true));
        Assert.Equal(StrikeResult.Missed, ConfrontationRules.StrikeOutcome(false, false, false, 3f, true, false));
    }


    [Fact]
    public void TheGuardCoversSeventyDegreesEitherSide()
    {
        var player = Vector3.Zero;
        var forward = -Vector3.UnitZ;
        Vector3 at(float degrees) => 1.2f * new Vector3(
            System.MathF.Sin(degrees * System.MathF.PI / 180f), 0f, -System.MathF.Cos(degrees * System.MathF.PI / 180f));
        Assert.True(ConfrontationRules.BlockCovers(player, forward, at(0f)));
        Assert.True(ConfrontationRules.BlockCovers(player, forward, at(69f)));
        Assert.True(ConfrontationRules.BlockCovers(player, forward, at(-69f)));
        Assert.False(ConfrontationRules.BlockCovers(player, forward, at(72f)));
        Assert.False(ConfrontationRules.BlockCovers(player, forward, at(180f)));
        Assert.True(ConfrontationRules.BlockCovers(player, forward, player));   // standing on the player
        // Height does not matter, only the flat angle.
        Assert.True(ConfrontationRules.BlockCovers(player, forward, at(30f) + new Vector3(0f, 0.8f, 0f)));
    }


    [Fact]
    public void ARiposteDoesDoubleDamage()
    {
        Assert.Equal(400f, FightHealthRules.AfterPunch(500f, FightStyles.Brawl));
        Assert.Equal(300f, FightHealthRules.AfterPunch(500f, FightStyles.Brawl, ConfrontationRules.RiposteFactor));
        Assert.Equal(0f, FightHealthRules.AfterPunch(150f, FightStyles.Brawl, ConfrontationRules.RiposteFactor));
        Assert.True(ConfrontationRules.ParryStaggerSeconds > ConfrontationRules.StaggerSeconds);
    }


    // ---- stamina ---------------------------------------------------------------------------

    [Fact]
    public void ABlockedStrikeCostsTwentyFiveAndAt0TheGuardBreaks()
    {
        var s = new StaminaBudget();
        for (int i = 0; i < 4; ++i) Assert.True(s.TryBlock());
        Assert.Equal(0f, s.Value);
        Assert.False(s.TryBlock());
        Assert.Equal(0f, s.Value);
    }


    [Fact]
    public void ABlockWithLittleLeftStillHolds()
    {
        var s = new StaminaBudget();
        s.TryPunch(); s.TryPunch(); s.TryPunch(); s.TryPunch(); s.TryPunch(); s.TryPunch();   // 10 left
        Assert.Equal(10f, s.Value, 3);
        Assert.True(s.TryBlock());
        Assert.Equal(0f, s.Value);
    }


    [Fact]
    public void BlockingStopsRegeneration()
    {
        var s = new StaminaBudget();
        s.TryBlock();
        for (int i = 0; i < 120; ++i) { s.PauseRegen(); s.Tick(Dt); }   // two seconds behind the guard
        Assert.Equal(StaminaBudget.Max - StaminaBudget.BlockCost, s.Value, 3);
        for (int i = 0; i < 120; ++i) s.Tick(Dt);                        // lowered: the delay, then regeneration
        Assert.True(s.Value > StaminaBudget.Max - StaminaBudget.BlockCost);
    }


    // ---- the guard over time ---------------------------------------------------------------

    [Fact]
    public void ABlockCountsFromTheFrameItStarts()
    {
        var g = new BlockGuard();
        Assert.False(g.IsBlocking);
        g.Tick(true, true, Dt);
        Assert.True(g.IsBlocking);
        Assert.Equal(0f, g.BlockingFor);
        for (int i = 0; i < 12; ++i) g.Tick(true, true, Dt);
        Assert.Equal(0.2f, g.BlockingFor, 3);
        g.Tick(false, true, Dt);
        Assert.False(g.IsBlocking);
    }


    [Fact]
    public void ABlockHeldThroughSomethingThatStoppedItResumesPastTheParryWindow()
    {
        var g = new BlockGuard();
        g.Tick(true, true, Dt);
        g.Tick(true, false, Dt);   // a dodge, say
        Assert.False(g.IsBlocking);
        g.Tick(true, true, Dt);
        Assert.Equal(BlockGuard.ResumedFor, g.BlockingFor);
        Assert.True(g.BlockingFor > ConfrontationRules.ParryWindowSeconds);

        // Released and pressed again: fresh, a parry again.
        g.Tick(false, true, Dt);
        g.Tick(true, true, Dt);
        Assert.Equal(0f, g.BlockingFor);
    }


    [Fact]
    public void AFlinchDropsTheGuardForAMomentAndItComesBackAsAnOldBlock()
    {
        var g = new BlockGuard();
        g.Tick(true, true, Dt);
        g.Flinch();
        Assert.True(g.IsFlinching);
        Assert.False(g.IsBlocking);

        int frames = 0;
        while (true)
        {
            g.Tick(true, true, Dt);
            ++frames;
            if (g.IsBlocking) break;
            Assert.True(frames < 60);
        }
        Assert.InRange(frames * Dt, ConfrontationRules.FlinchSeconds - Dt, ConfrontationRules.FlinchSeconds + 2 * Dt);
        Assert.Equal(BlockGuard.ResumedFor, g.BlockingFor);   // no free parry after a flinch
    }


    [Fact]
    public void AFlinchEndsWithoutTheBlockHeld()
    {
        var g = new BlockGuard();
        g.Flinch();
        for (int i = 0; i < 30; ++i) g.Tick(false, true, Dt);
        Assert.False(g.IsFlinching);
        Assert.False(g.IsBlocking);
        g.Tick(true, true, Dt);
        Assert.Equal(0f, g.BlockingFor);
    }


    // ---- the left trigger as a held button --------------------------------------------------

    [Fact]
    public void TheTriggerHoldsAboveHalfTravelAndLetsGoWellBelowIt()
    {
        var t = new HeldTrigger();
        Assert.False(t.Update(0));
        Assert.False(t.Update(127));
        Assert.True(t.Update(128));
        Assert.True(t.Update(110));     // resting near the threshold does not flicker
        Assert.True(t.Update(96));
        Assert.False(t.Update(95));
        Assert.False(t.Update(120));
        Assert.True(t.Update(255));
        t.Reset();
        Assert.False(t.IsHeld);
    }
}
