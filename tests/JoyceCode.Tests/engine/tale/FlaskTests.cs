using nogame.modules.fight;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-593 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D9): healing flasks - every
 * 100 cubes raise the maximum by one, up to 5; a drink heals 400 over 1 s and is refused or
 * interrupted as a fight requires.
 */
public class FlaskTests
{
    [Fact]
    public void TheOwnersNumbers()
    {
        Assert.Equal(1, Flasks.StartMax);
        Assert.Equal(5, Flasks.CapMax);
        Assert.Equal(100, Flasks.CubesPerFlask);
        Assert.Equal(400, Flasks.Heal);
        Assert.Equal(1f, Flasks.DrinkSeconds);
    }


    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(199, 2)]
    [InlineData(200, 3)]
    [InlineData(399, 4)]
    [InlineData(400, 5)]
    [InlineData(500, 5)]      // the cap
    [InlineData(100000, 5)]
    [InlineData(-5, 1)]
    public void EveryHundredCubes_AddAFlask_UpToFive(int cubes, int max)
    {
        Assert.Equal(max, Flasks.MaxFor(cubes));
    }


    [Fact]
    public void TheMaximum_NeverDrops()
    {
        Assert.Equal(3, Flasks.RaisedMax(3, 0));     // a save with a higher maximum keeps it
        Assert.Equal(2, Flasks.RaisedMax(1, 100));
        Assert.Equal(5, Flasks.RaisedMax(5, 1000));
    }


    [Fact]
    public void ADrink_MayStart_WithACharge_BelowFullHealth()
    {
        Assert.Equal(Flasks.Refusal.None, Flasks.MayDrink(1, 300, 1000, false, false, false));
        Assert.Equal(Flasks.Refusal.None, Flasks.MayDrink(1, 999, 1000, false, false, false));
    }


    [Fact]
    public void ADrink_IsRefused_Empty_AtFullHealth_Striking_Drinking_KnockedOut()
    {
        Assert.Equal(Flasks.Refusal.Empty, Flasks.MayDrink(0, 300, 1000, false, false, false));
        Assert.Equal(Flasks.Refusal.FullHealth, Flasks.MayDrink(1, 1000, 1000, false, false, false));
        Assert.Equal(Flasks.Refusal.Striking, Flasks.MayDrink(1, 300, 1000, true, false, false));
        Assert.Equal(Flasks.Refusal.Drinking, Flasks.MayDrink(1, 300, 1000, false, true, false));
        Assert.Equal(Flasks.Refusal.KnockedOut, Flasks.MayDrink(1, 0, 1000, false, false, true));
        Assert.Equal("striking", Flasks.NameOf(Flasks.Refusal.Striking));
        Assert.Equal("empty", Flasks.NameOf(Flasks.Refusal.Empty));
    }


    [Fact]
    public void ADrink_Heals400_SpreadOverOneSecond()
    {
        var d = new FlaskDrink();
        d.Start();
        int total = 0;
        bool finished = false;
        int frames = 0;
        while (!finished)
        {
            int now = d.Tick(1f / 60f, out finished);
            Assert.InRange(now, 0, 8);   // a little each frame, never a lump
            total += now;
            ++frames;
            Assert.True(frames <= 62, "a drink lasts one second");
        }
        Assert.InRange(frames, 59, 61);
        Assert.Equal(400, total);
        Assert.Equal(400, d.Healed);
        Assert.False(d.IsDrinking);
        Assert.Equal(0, d.Tick(1f / 60f, out finished));   // over
        Assert.False(finished);
    }


    [Fact]
    public void ADrink_InOneLongStep_StillGivesExactly400()
    {
        var d = new FlaskDrink();
        d.Start();
        Assert.Equal(200, d.Tick(0.5f, out bool f1));
        Assert.False(f1);
        Assert.Equal(200, d.Tick(5f, out bool f2));
        Assert.True(f2);
    }


    [Fact]
    public void AHit_InterruptsADrink_WhatItGaveStays()
    {
        var d = new FlaskDrink();
        d.Start();
        int total = d.Tick(0.25f, out _);
        Assert.Equal(100, total);
        Assert.True(d.Interrupt());
        Assert.False(d.IsDrinking);
        Assert.Equal(100, d.Healed);
        Assert.Equal(0, d.Tick(1f, out bool finished));
        Assert.False(finished);
        Assert.False(d.Interrupt());   // nothing to interrupt
    }


    [Fact]
    public void NoTime_GivesNothing()
    {
        var d = new FlaskDrink();
        Assert.Equal(0, d.Tick(1f, out _));   // not drinking
        d.Start();
        Assert.Equal(0, d.Tick(0f, out _));
        Assert.Equal(0, d.Tick(-1f, out _));
        Assert.Equal(0, d.Tick(float.NaN, out _));
        Assert.True(d.IsDrinking);
    }
}
