using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-592 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D10): the player's stamina -
 * 100 points, regenerating 30/s after 0.6 s without spending; a punch costs 15, running 10/s.
 */
public class StaminaBudgetTests
{
    private const float Eps = 1e-3f;

    private static void _tick(StaminaBudget b, float seconds, float dt = 1f / 60f)
    {
        for (float t = 0f; t < seconds - 1e-6f; t += dt) b.Tick(dt);
    }


    [Fact]
    public void StartsFull_AtTheOwnersNumbers()
    {
        var b = new StaminaBudget();
        Assert.Equal(100f, b.Value);
        Assert.Equal(100f, StaminaBudget.Max);
        Assert.Equal(30f, StaminaBudget.RegenPerSecond);
        Assert.Equal(0.6f, StaminaBudget.RegenDelay);
        Assert.Equal(15f, StaminaBudget.PunchCost);
        Assert.Equal(10f, StaminaBudget.RunCostPerSecond);
        Assert.False(b.IsWinded);
    }


    [Fact]
    public void APunch_Costs15()
    {
        var b = new StaminaBudget();
        Assert.True(b.TryPunch());
        Assert.Equal(85f, b.Value, Eps);
    }


    [Fact]
    public void APunch_IsRefusedOnlyAt0()
    {
        var b = new StaminaBudget();
        for (int i = 0; i < 6; ++i) Assert.True(b.TryPunch());   // 100 - 6*15 = 10
        Assert.Equal(10f, b.Value, Eps);
        Assert.True(b.TryPunch());                                // 10 left: thrown, down to 0
        Assert.Equal(0f, b.Value, Eps);
        Assert.False(b.TryPunch());                               // at 0: refused, nothing spent
        Assert.Equal(0f, b.Value, Eps);
    }


    [Fact]
    public void Running_Costs10PerSecond()
    {
        var b = new StaminaBudget();
        for (int i = 0; i < 60; ++i) Assert.True(b.TryRun(1f / 60f));
        Assert.Equal(90f, b.Value, 0.01f);
    }


    [Fact]
    public void Regenerates_OnlyAfterTheDelay_At30PerSecond()
    {
        var b = new StaminaBudget();
        b.TryPunch();                       // 85
        _tick(b, 0.5f);
        Assert.Equal(85f, b.Value, Eps);    // within the delay: nothing
        _tick(b, 0.1f);
        Assert.Equal(85f, b.Value, 0.01f);  // the delay just over
        _tick(b, 0.4f);
        Assert.Equal(97f, b.Value, 0.1f);   // 0.4 s * 30
        _tick(b, 1f);
        Assert.Equal(100f, b.Value);        // never above full
    }


    [Fact]
    public void Regenerates_OnlyThePartOfAStepAfterTheDelay()
    {
        var b = new StaminaBudget();
        b.TryPunch();                       // 85
        b.Tick(1f);                         // 0.6 s delay, then 0.4 s at 30/s
        Assert.Equal(97f, b.Value, Eps);
    }


    [Fact]
    public void Spending_RestartsTheDelay()
    {
        var b = new StaminaBudget();
        b.TryPunch();
        _tick(b, 0.5f);
        b.TryPunch();                       // 70, and the delay starts over
        _tick(b, 0.5f);
        Assert.Equal(70f, b.Value, Eps);
    }


    [Fact]
    public void RunningKeepsItFromRegenerating()
    {
        var b = new StaminaBudget();
        for (int i = 0; i < 120; ++i)
        {
            b.TryRun(1f / 60f);
            b.Tick(1f / 60f);
        }
        Assert.Equal(80f, b.Value, 0.01f);
    }


    [Fact]
    public void OutOfStaminaWhileRunning_WalksUntilItIsBackToTheResumeMark()
    {
        var b = new StaminaBudget();
        int frames = 0;
        while (b.TryRun(1f / 60f)) { b.Tick(1f / 60f); ++frames; }
        Assert.InRange(frames, 595, 605);   // 100 / 10 per second, about 10 s
        Assert.Equal(0f, b.Value, Eps);
        Assert.True(b.IsWinded);

        // No stutter: one regenerated frame does not let it run again.
        _tick(b, 0.6f + 1f / 60f);
        Assert.True(b.Value > 0f);
        Assert.False(b.TryRun(1f / 60f));

        // Back at RunResumeAt it runs again.
        _tick(b, StaminaBudget.RunResumeAt / StaminaBudget.RegenPerSecond);
        Assert.False(b.IsWinded);
        Assert.True(b.TryRun(1f / 60f));
    }


    [Fact]
    public void Winded_StillPunches_WhileAnyStaminaIsLeft()
    {
        var b = new StaminaBudget();
        while (b.TryRun(1f / 60f)) { }
        _tick(b, 0.6f + 0.2f);              // about 6 regenerated, still winded
        Assert.True(b.IsWinded);
        Assert.True(b.TryPunch());
    }


    [Fact]
    public void Refill_IsFull_NotWinded_AndRegeneratesAtOnce()
    {
        var b = new StaminaBudget();
        while (b.TryRun(1f / 60f)) { }
        b.Refill();
        Assert.Equal(100f, b.Value);
        Assert.False(b.IsWinded);
        Assert.True(b.TryPunch());
        b.Tick(0.7f);                       // the delay counts from the punch, not from the refill
        Assert.Equal(88f, b.Value, Eps);
    }


    [Fact]
    public void NoTime_NoNegativeTime_ChangesNothing()
    {
        var b = new StaminaBudget();
        b.TryPunch();
        b.Tick(0f);
        b.Tick(-1f);
        b.Tick(float.NaN);
        Assert.Equal(85f, b.Value, Eps);
        Assert.True(b.TryRun(-1f));         // a negative step spends nothing
        Assert.Equal(85f, b.Value, Eps);
    }
}
