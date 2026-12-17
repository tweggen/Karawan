using System;
using engine.tale;
using nogame.characters.citizen;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-589 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.5): the fight tactic - which part a
 * participant goes to next - and Brawl, the one tactic now: engage when an attack token is free,
 * otherwise hold at 3 m facing the player, down at 0 health.
 */
public class FightTacticTests
{
    private static readonly DateTime T0 = new(2000, 1, 1, 12, 0, 0);


    /** A brawler mid-fight, at full health, a token free, the player 5 m away; each test changes one input. */
    private static FightSituation S(
        string part = FightParts.Engage, bool brokenOff = false, bool wentDown = false,
        float health = 500f, bool tokenFree = true, float distance = 5f,
        FightRole role = FightRole.Lead, int allies = 0, float alliesHealth = 1f,
        float fear = 0.2f, FightStyle style = null) =>
        new(style ?? FightStyles.Brawl, role, part, brokenOff, wentDown, health, 500f,
            fear, 0f, 0.5f, allies, alliesHealth, tokenFree, distance);


    private static FightMove Brawl(in FightSituation s) => BrawlTactic.Instance.Next(s);


    [Fact]
    public void ATokenFree_Engages_FromTheStart_FromHold_AndWhileEngaging()
    {
        Assert.Equal(FightMove.Engage, Brawl(S(part: null)));
        Assert.Equal(FightMove.Engage, Brawl(S(part: FightParts.Hold)));
        Assert.Equal(FightMove.Engage, Brawl(S(part: FightParts.Engage)));
        Assert.Equal(FightMove.Engage, Brawl(S(part: FightParts.Hold, distance: 0.5f)));
    }


    [Fact]
    public void NoTokenFree_HoldsAtThreeMetres_FacingThePlayer()
    {
        var hold = Brawl(S(part: null, tokenFree: false));
        Assert.Equal(FightParts.Hold, hold.Part);
        Assert.Equal(3f, hold.Distance);
        Assert.Equal(BrawlTactic.Hold, Brawl(S(part: FightParts.Hold, tokenFree: false)));
        // An engaging brawler still on its way in, beyond 3 m, falls back to hold.
        Assert.Equal(BrawlTactic.Hold, Brawl(S(part: FightParts.Engage, tokenFree: false, distance: 3.1f)));
        // A holder the player walked up to still waits for its turn.
        Assert.Equal(BrawlTactic.Hold, Brawl(S(part: FightParts.Hold, tokenFree: false, distance: 1f)));
    }


    /** Both tokens are taken for 0.5 s of every 1.2 s strike cycle: an engaged brawler waits its turn in close, not pacing to and fro. */
    [Fact]
    public void NoTokenFree_AnEngagedBrawlerWithinThreeMetres_StaysEngaged()
    {
        Assert.Equal(FightMove.Engage, Brawl(S(part: FightParts.Engage, tokenFree: false, distance: 1.2f)));
        Assert.Equal(FightMove.Engage, Brawl(S(part: FightParts.Engage, tokenFree: false, distance: 3f)));
    }


    [Fact]
    public void AtZeroHealth_GoesDown_TokenOrNot()
    {
        Assert.Equal(FightMove.Down, Brawl(S(health: 0f)));
        Assert.Equal(FightMove.Down, Brawl(S(health: 0f, tokenFree: false, part: FightParts.Hold)));
        // Broken off by the last punch (FightStrategy.TakePunch): down.
        Assert.Equal(FightMove.Down, Brawl(S(health: 0f, brokenOff: true, wentDown: true)));
        Assert.Equal(FightMove.Down, Brawl(S(health: 0f, brokenOff: true, wentDown: true, part: FightParts.Hold)));
    }


    [Fact]
    public void BrokenOffForAnyOtherReason_EndsTheFight()
    {
        Assert.True(Brawl(S(brokenOff: true)).Ends);
        Assert.True(Brawl(S(brokenOff: true, part: FightParts.Hold, tokenFree: false)).Ends);
        // The first reason counts: a punch to 0 after the player got away is no knock-down.
        Assert.True(Brawl(S(brokenOff: true, health: 0f)).Ends);
    }


    [Fact]
    public void UpFromDown_TheFightIsOver()
    {
        Assert.True(Brawl(S(part: FightParts.Down, health: 0f, brokenOff: true, wentDown: true)).Ends);
        Assert.True(Brawl(S(part: FightParts.Down)).Ends);
    }


    /** Brawl does not look at role, allies, fear or style: everyone brawls alike now (owner: one strategy). */
    [Fact]
    public void RoleAlliesFearAndStyle_DoNotChangeABrawl()
    {
        foreach (var tokenFree in new[] { true, false })
        {
            var plain = Brawl(S(tokenFree: tokenFree));
            Assert.Equal(plain, Brawl(S(tokenFree: tokenFree, role: FightRole.Backup)));
            Assert.Equal(plain, Brawl(S(tokenFree: tokenFree, allies: 2, alliesHealth: 0.1f)));
            Assert.Equal(plain, Brawl(S(tokenFree: tokenFree, fear: 0.9f)));
            Assert.Equal(plain, Brawl(S(tokenFree: tokenFree, style: FightStyles.PoliceBrawl)));
        }
    }


    [Fact]
    public void EveryoneFightsWithBrawl()
    {
        var npc = new NpcSchedule { NpcId = 1, Properties = new() };
        Assert.Same(BrawlTactic.Instance, FightTactics.For(npc, FightStyles.Brawl, FightRole.Lead));
        Assert.Same(BrawlTactic.Instance, FightTactics.For(npc, FightStyles.PoliceBrawl, FightRole.Backup));
        Assert.Same(BrawlTactic.Instance, FightTactics.For(npc, null, FightRole.Backup));
        Assert.Equal(0.5f, FightTactics.RethinkSeconds);
    }


    /** FightStrategy's parts carry the tactic's names. */
    [Fact]
    public void ThePartsAreTheTacticsNames()
    {
        Assert.Equal(FightParts.Engage, FightPhases.Engage);
        Assert.Equal(FightParts.Hold, FightPhases.Hold);
        Assert.Equal(FightParts.Down, FightPhases.Down);
    }


    /** The encounter's side of the situation: token free for whom, the allies and their health. */
    [Fact]
    public void TheBook_TellsEachParticipantItsSituation()
    {
        var book = new FightBook();
        Assert.Equal((FightRole.Lead, 0, 1f, true), book.SituationOf(1));     // no fight: alone, tokens free

        Assert.True(book.TryBegin(1, T0, GangBackup.Instance));
        Assert.True(book.TryBeginBackup(2, T0, book.CurrentId));
        Assert.True(book.TryBeginBackup(3, T0, book.CurrentId));
        Assert.Equal((FightRole.Lead, 2, 1f, true), book.SituationOf(1));

        book.ReportFightHealth(2, 0.4f);
        book.ReportFightHealth(3, 0.8f);
        var (role, allies, health, free) = book.SituationOf(1);
        Assert.Equal(FightRole.Lead, role);
        Assert.Equal(2, allies);
        Assert.Equal(0.6f, health, 3);
        Assert.True(free);

        // Two strike: the third has no token, the strikers keep theirs.
        Assert.True(book.TryTakeAttackToken(1));
        Assert.True(book.TryTakeAttackToken(2));
        Assert.False(book.SituationOf(3).tokenFree);
        Assert.True(book.SituationOf(1).tokenFree);
        Assert.Equal(FightRole.Backup, book.SituationOf(3).role);

        book.ReleaseAttackToken(1);
        Assert.True(book.SituationOf(3).tokenFree);

        // One leaves: it is no ally any more, and its health is forgotten.
        book.End(2, T0, "down");
        var after = book.SituationOf(1);
        Assert.Equal(1, after.allies);
        Assert.Equal(0.8f, after.alliesHealth, 3);
    }


    [Fact]
    public void ReportedHealth_IsClampedToAShare()
    {
        var book = new FightBook();
        Assert.True(book.TryBegin(1, T0, GangBackup.Instance));
        Assert.True(book.TryBeginBackup(2, T0, book.CurrentId));
        book.ReportFightHealth(2, 7f);
        Assert.Equal(1f, book.SituationOf(1).alliesHealth);
        book.ReportFightHealth(2, -1f);
        Assert.Equal(0f, book.SituationOf(1).alliesHealth);
        book.ReportFightHealth(9, 0.5f);           // not in it: ignored
        Assert.Equal(1, book.SituationOf(1).allies);
    }
}
