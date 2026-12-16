using engine.tale;
using nogame.characters.citizen;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.2-§3.3; owner D3, D4): an NPC's
 * fight health, and the order of FightStrategy's parts - engage, down at 0 fight health, then the
 * routine - with what the fight's end reports.
 */
public class FightHealthTests
{
    private static NpcSchedule Npc(float? health = null)
    {
        var npc = new NpcSchedule { NpcId = 7, Properties = new() { ["fear"] = 0.2f } };
        if (health.HasValue) npc.Properties["health"] = health.Value;
        return npc;
    }


    /** D3: fight health 500, a landed punch 100 - five punches put a healthy fighter down. */
    [Fact]
    public void D3_FiveLandedPunchesPutAHealthyFighterDown()
    {
        float health = FightHealthRules.StartHealth(Npc(1f), FightStyles.Brawl);
        Assert.Equal(500f, health);
        for (int punch = 1; punch <= 4; ++punch)
        {
            health = FightHealthRules.AfterPunch(health, FightStyles.Brawl);
            Assert.False(FightHealthRules.IsDown(health), $"down after {punch} punches");
        }
        health = FightHealthRules.AfterPunch(health, FightStyles.Brawl);
        Assert.True(FightHealthRules.IsDown(health));
        Assert.Equal(0f, FightHealthRules.AfterPunch(health, FightStyles.Brawl));   // never below 0
    }


    /** The TALE health property (0.9-1.0 at generation) scales it: a sick NPC starts lower - and still takes five. */
    [Fact]
    public void TheTaleHealthPropertyScalesIt()
    {
        Assert.Equal(450f, FightHealthRules.StartHealth(Npc(0.9f), FightStyles.Brawl), 3);
        Assert.Equal(500f, FightHealthRules.StartHealth(Npc(), FightStyles.Brawl));       // no property: full
        Assert.Equal(50f, FightHealthRules.StartHealth(Npc(0f), FightStyles.Brawl), 3);   // never starts at 0
        Assert.Equal(500f, FightHealthRules.StartHealth(Npc(1.5f), FightStyles.Brawl));   // nor above the style's

        float health = FightHealthRules.StartHealth(Npc(0.9f), FightStyles.Brawl);
        for (int punch = 1; punch <= 4; ++punch) health = FightHealthRules.AfterPunch(health, FightStyles.Brawl);
        Assert.False(FightHealthRules.IsDown(health));
        Assert.True(FightHealthRules.IsDown(FightHealthRules.AfterPunch(health, FightStyles.Brawl)));
    }


    /** A backup with no style of its own fights with brawl's numbers; police take as many punches as anyone. */
    [Fact]
    public void NoStyleFightsWithBrawlsNumbers_PoliceToo()
    {
        Assert.Equal(500f, FightHealthRules.StartHealth(Npc(1f), null));
        Assert.Equal(400f, FightHealthRules.AfterPunch(500f, null));
        Assert.Equal(500f, FightHealthRules.StartHealth(Npc(1f), FightStyles.PoliceBrawl));
        Assert.Equal(400f, FightHealthRules.AfterPunch(500f, FightStyles.PoliceBrawl));
    }


    /** §3.3: engage goes down at 0 fight health; every other end, and the end of down, is the fight's. */
    [Fact]
    public void ThePhases_EngageThenDown_ThenTheParent()
    {
        Assert.Equal(FightPhases.Down, FightPhases.After(FightPhases.Engage, ConfrontEvents.ReasonDown));
        Assert.Null(FightPhases.After(FightPhases.Down, ConfrontEvents.ReasonDown));
        foreach (var reason in new[]
                 {
                     ConfrontEvents.ReasonKnockout, ConfrontEvents.ReasonFled, ConfrontEvents.ReasonDistance,
                     ConfrontEvents.ReasonShip, ConfrontEvents.ReasonTimeout, ConfrontEvents.ReasonBlocked,
                     ConfrontEvents.ReasonCrash, ConfrontEvents.ReasonPurged, null
                 })
            Assert.Null(FightPhases.After(FightPhases.Engage, reason));
        Assert.Equal(6f, FightPhases.DownSeconds);
    }


    /** §3.3, D4: going down is losing to the player (today's `fled`); no TALE health change, only the outcome. */
    [Fact]
    public void GoingDownReportsLostToPlayer()
    {
        Assert.Equal(PlayerAction.LostToPlayer, FightPhases.OutcomeOf(ConfrontEvents.ReasonDown));
        Assert.Equal("lost_to_player", PlayerActionClassifier.InteractionId(FightPhases.OutcomeOf(ConfrontEvents.ReasonDown)));
        Assert.Equal(PlayerAction.LostToPlayer, FightPhases.OutcomeOf(ConfrontEvents.ReasonFled));
        Assert.Equal(PlayerAction.BeatPlayer, FightPhases.OutcomeOf(ConfrontEvents.ReasonKnockout));
        Assert.Equal(PlayerAction.FightBrokenOff, FightPhases.OutcomeOf(ConfrontEvents.ReasonShip));
        Assert.Equal(PlayerAction.None, FightPhases.OutcomeOf(ConfrontEvents.ReasonCrash));
        Assert.Equal(PlayerAction.None, FightPhases.OutcomeOf(ConfrontEvents.ReasonPurged));
    }
}
