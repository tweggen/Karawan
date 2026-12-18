using engine.tale;
using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-601 (combat C2, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.2, §2.4b): tap run to
 * dodge - a 3 m dash over 0.4 s, invulnerable for the first 0.3 s, 20 stamina, refused at 0.
 */
public class DodgeTests
{
    private const float Dt = 1f / 60f;

    private static void _tick(RunTap r, float seconds)
    {
        for (float t = 0f; t < seconds - 1e-6f; t += Dt) r.Tick(Dt);
    }


    [Fact]
    public void AReleaseWithinTheTapTimeIsATapAndDoesNotRun()
    {
        var r = new RunTap();
        r.Press();
        _tick(r, 0.1f);
        Assert.False(r.IsRunning);
        Assert.True(r.Release());
        Assert.False(r.IsRunning);
    }


    [Fact]
    public void APressAndReleaseInTheSameFrameIsATap()
    {
        var r = new RunTap();
        r.Press();
        Assert.True(r.Release());
    }


    [Fact]
    public void HoldingRunsOnceHeldTheTapTimeAndItsReleaseDoesNotDodge()
    {
        var r = new RunTap();
        r.Press();
        _tick(r, RunTap.TapSeconds - 2 * Dt);
        Assert.False(r.IsRunning);
        _tick(r, 3 * Dt);
        Assert.True(r.IsRunning);
        _tick(r, 2f);
        Assert.True(r.IsRunning);
        Assert.False(r.Release());
        Assert.False(r.IsRunning);
    }


    [Fact]
    public void AReleaseWithoutAPressIsNoTap()
    {
        var r = new RunTap();
        Assert.False(r.Release());
        r.Press();
        r.Reset();
        Assert.False(r.Release());
    }


    [Fact]
    public void ADashCoversThreeMetresInItsTime()
    {
        Assert.Equal(Dodge.DashDistance, Dodge.DashSpeed * Dodge.DashSeconds, 3);
        Assert.Equal(3f, Dodge.DashDistance);
        Assert.True(Dodge.InvulnerableSeconds < Dodge.DashSeconds);
    }


    [Fact]
    public void ADodgeIsInvulnerableFirstThenDashesThenEnds()
    {
        var d = new Dodge();
        Assert.False(d.IsDodging);
        Assert.True(d.TryStart(new StaminaBudget()));
        Assert.True(d.IsDodging);
        Assert.True(d.IsInvulnerable);

        int frames = 0;
        while (d.IsInvulnerable) { d.Tick(Dt); ++frames; }
        Assert.InRange(frames * Dt, Dodge.InvulnerableSeconds - Dt, Dodge.InvulnerableSeconds + Dt);
        Assert.True(d.IsDodging);   // still dashing, no longer invulnerable

        while (d.IsDodging) { d.Tick(Dt); ++frames; }
        Assert.InRange(frames * Dt, Dodge.DashSeconds - Dt, Dodge.DashSeconds + Dt);
        Assert.False(d.IsInvulnerable);
    }


    [Fact]
    public void NoSecondDodgeUntilTheFirstEnds()
    {
        var s = new StaminaBudget();
        var d = new Dodge();
        Assert.True(d.TryStart(s));
        float after = s.Value;
        d.Tick(0.2f);
        Assert.False(d.TryStart(s));
        Assert.Equal(after, s.Value);   // a refused dodge spends nothing
        d.Tick(0.3f);
        Assert.True(d.TryStart(s));
    }


    [Fact]
    public void ADodgeCostsTwentyAndIsRefusedOnlyAtZero()
    {
        var s = new StaminaBudget();
        var d = new Dodge();
        Assert.True(d.TryStart(s));
        Assert.Equal(StaminaBudget.Max - StaminaBudget.DodgeCost, s.Value, 3);

        // Down to 5: the dodge is still made and stamina drops to 0; then it is refused.
        while (s.Value > 5f + 1e-3f) s.TryPunch();
        d.Reset();
        Assert.True(d.TryStart(s));
        Assert.Equal(0f, s.Value);
        d.Reset();
        Assert.False(d.TryStart(s));
        Assert.False(d.IsDodging);
    }


    [Fact]
    public void BeingWindedDoesNotRefuseADodge()
    {
        var s = new StaminaBudget();
        while (s.TryRun(1f)) { }
        Assert.True(s.IsWinded);
        s.Tick(StaminaBudget.RegenDelay + 0.3f);   // 9 back: some stamina, still winded
        Assert.True(s.IsWinded);
        Assert.True(s.Value > 0f);
        var d = new Dodge();
        Assert.True(d.TryStart(s));
    }


    [Fact]
    public void WithoutAStaminaBudgetADodgeIsNeverRefused()
    {
        var d = new Dodge();
        Assert.True(d.TryStart(null));
    }


    [Theory]
    // lands, invulnerable, dashing -> outcome
    [InlineData(true, false, false, StrikeResult.Hit)]
    [InlineData(false, false, false, StrikeResult.Missed)]
    [InlineData(true, true, true, StrikeResult.Dodged)]     // the invulnerable moment beats a hit
    [InlineData(false, true, true, StrikeResult.Dodged)]
    [InlineData(true, false, true, StrikeResult.Hit)]       // past the moment, still in reach: hit
    [InlineData(false, false, true, StrikeResult.Dodged)]   // dashed out of reach
    public void AStrikeAsksThePlayersGuard(bool lands, bool invulnerable, bool dashing, StrikeResult expected)
        => Assert.Equal(expected, ConfrontationRules.StrikeOutcome(lands, invulnerable, dashing));
}
