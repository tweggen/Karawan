using System;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-588 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.4; owner, 2026-12-16: fights that
 * involve other gang and police members): the fight as a whole - participants, the join policies
 * that bring gang and police backup, and the attack tokens.
 */
public class FightEncounterTests
{
    private static readonly DateTime T0 = new(2000, 1, 1, 12, 0, 0);
    private static readonly RoleDefinition Officer = new() { Id = FightStyles.PoliceRole };
    private static readonly RoleDefinition Worker = new() { Id = "office_worker" };
    private static readonly RoleDefinition Hustler = new() { Id = "hustler", OnAssault = "fight" };


    private static NpcSchedule Npc(int id, int group = -1, float fear = 0.2f, string role = "office_worker", int cluster = 0) =>
        new() { NpcId = id, GroupId = group, ClusterIndex = cluster, Role = role, Properties = new() { ["fear"] = fear } };


    /** The policy follows the fight style's order: group type first, then role. */
    [Fact]
    public void ThePolicyIsChosenByGroupTypeThenRole()
    {
        Assert.Same(GangBackup.Instance, FightJoinPolicies.For(Npc(1, 3), Hustler, "criminal"));
        Assert.Same(GangBackup.Instance, FightJoinPolicies.For(Npc(1, 3), Officer, "criminal"));   // an officer in a gang
        Assert.Same(PoliceBackup.Instance, FightJoinPolicies.For(Npc(1, 4), Worker, "patrol_unit"));
        Assert.Same(PoliceBackup.Instance, FightJoinPolicies.For(Npc(1), Officer, null));
        Assert.Same(PoliceBackup.Instance, FightJoinPolicies.For(Npc(1, 5), Officer, "social"));
        // S4b T3 as before: any group backs up its own.
        Assert.Same(GangBackup.Instance, FightJoinPolicies.For(Npc(1, 5), Hustler, "social"));
        Assert.Null(FightJoinPolicies.For(Npc(1), Hustler, null));
        Assert.Null(FightJoinPolicies.For(null, Officer, null));
    }


    /** GangBackup is S4b's T3 rule, moved: groupmates within 25 m, standing <= -0.3, fear <= the ceiling. */
    [Fact]
    public void GangBackup_GroupmatesWithLowStandingAndLowFear()
    {
        var gang = GangBackup.Instance;
        var lead = Npc(1, 3);
        Assert.Equal(25f, gang.Range);
        Assert.Equal(2, gang.MaxBackups);
        Assert.True(gang.Calls(lead, Npc(2, 3), Worker));
        Assert.False(gang.Calls(lead, Npc(2, 4), Worker));               // another group
        Assert.False(gang.Calls(lead, Npc(2, 3, cluster: 1), Worker));   // the same id in another city
        Assert.False(gang.Calls(lead, Npc(2, 7), Officer));              // an officer nearby is not the gang's
        Assert.False(gang.Calls(lead, lead, Worker));
        Assert.False(gang.Calls(Npc(1), Npc(2), Worker));                // no group, no mates

        Assert.True(gang.Joins(Npc(2, 3, fear: 0.2f), -0.5f));
        Assert.False(gang.Joins(Npc(2, 3, fear: 0.2f), -0.29f));         // the player's standing not low enough
        Assert.False(gang.Joins(Npc(2, 3, fear: 0.6f), -0.5f));          // too afraid
    }


    /** PoliceBackup (new): any officer within 40 m, whatever its group, and the lead's own unit; always. */
    [Fact]
    public void PoliceBackup_AnyOfficerWithin40m_Always()
    {
        var police = PoliceBackup.Instance;
        var lead = Npc(1, 4, role: FightStyles.PoliceRole);
        Assert.Equal(40f, police.Range);
        Assert.Equal(2, police.MaxBackups);
        Assert.True(police.Calls(lead, Npc(2, 9, role: FightStyles.PoliceRole), Officer));   // another group
        Assert.True(police.Calls(lead, Npc(2, -1, role: FightStyles.PoliceRole), Officer));  // none
        Assert.True(police.Calls(lead, Npc(3, 4), Worker));                                  // its unit
        Assert.False(police.Calls(lead, Npc(3, 9), Worker));                                 // a bystander
        Assert.False(police.Calls(lead, lead, Officer));

        Assert.True(police.Joins(Npc(2, fear: 1f), 0.9f));      // neither fear nor standing stops it (D2)
    }


    /** The book: the backup event carries the encounter's id; a call from an ended fight joins nothing. */
    [Fact]
    public void ABackupJoinsOnlyTheEncounterThatCalledIt()
    {
        var book = new FightBook();
        Assert.True(book.TryBegin(1, T0, PoliceBackup.Instance));
        int first = book.CurrentId;
        Assert.False(book.TryBeginBackup(2, T0, first + 1));     // not this encounter
        Assert.True(book.TryBeginBackup(2, T0, first));
        Assert.Equal(FightRole.Backup, book.RoleOf(2));
        Assert.Equal(FightRole.Lead, book.RoleOf(1));
        Assert.Same(PoliceBackup.Instance, book.Current.JoinPolicy);
        Assert.Equal(PlayerTrust.Key, book.Current.Target);
        Assert.Equal(T0, book.Current.StartedAt);

        var encounter = book.Current;
        book.End(1, T0, "down");
        book.End(2, T0.AddSeconds(5), "ship");
        Assert.Null(book.Current);
        Assert.Equal("ship", encounter.EndReason);              // the last one out ends it

        Assert.True(book.TryBegin(5, T0.AddMinutes(1), PoliceBackup.Instance));
        Assert.NotEqual(first, book.CurrentId);
        Assert.False(book.TryBeginBackup(6, T0.AddMinutes(1), first));   // a late call from the first fight
        Assert.Equal(1, book.ActiveCount);
    }


    /** MaxBackups is the policy's; a fight whose lead has no policy takes nobody. */
    [Fact]
    public void ThePolicyBoundsTheBackups_NoPolicyNoBackup()
    {
        var book = new FightBook();
        Assert.True(book.TryBegin(1, T0, null));
        Assert.False(book.TryBeginBackup(2, T0, book.CurrentId));
    }


    /** The tokens: never more than 2 participants strike at once; a released token is the next one's. */
    [Fact]
    public void NeverMoreThanTwoStrikeAtOnce()
    {
        var book = new FightBook();
        Assert.False(book.TryTakeAttackToken(1));                // no fight
        Assert.True(book.TryBegin(1, T0, GangBackup.Instance));
        Assert.True(book.TryBeginBackup(2, T0, book.CurrentId));
        Assert.True(book.TryBeginBackup(3, T0, book.CurrentId));
        Assert.False(book.TryTakeAttackToken(9));                // not a participant

        Assert.True(book.TryTakeAttackToken(1));
        Assert.True(book.TryTakeAttackToken(1));                 // holds it already
        Assert.True(book.TryTakeAttackToken(2));
        Assert.False(book.TryTakeAttackToken(3));                // both taken: it holds its ground
        Assert.Equal(FightEncounter.AttackTokens, book.Current.Striking.Count);

        book.ReleaseAttackToken(1);
        Assert.True(book.TryTakeAttackToken(3));
        Assert.False(book.TryTakeAttackToken(1));

        book.End(2, T0);                                         // leaving frees its token
        Assert.True(book.TryTakeAttackToken(1));
        Assert.True(book.Current.Striking.Count <= FightEncounter.AttackTokens);
    }


    /** Random interleavings of three fighters taking and releasing: the bound holds throughout. */
    [Fact]
    public void TheTokenBoundHoldsUnderAnyInterleaving()
    {
        var rnd = new Random(588);
        for (int run = 0; run < 200; ++run)
        {
            var book = new FightBook();
            book.TryBegin(1, T0, GangBackup.Instance);
            book.TryBeginBackup(2, T0, book.CurrentId);
            book.TryBeginBackup(3, T0, book.CurrentId);
            for (int step = 0; step < 50; ++step)
            {
                int who = 1 + rnd.Next(3);
                if (rnd.Next(2) == 0) book.TryTakeAttackToken(who);
                else book.ReleaseAttackToken(who);
                Assert.True(book.Current.Striking.Count <= FightEncounter.AttackTokens);
                Assert.True(book.Current.Striking.All(id => book.IsActive(id)));
            }
        }
    }
}
