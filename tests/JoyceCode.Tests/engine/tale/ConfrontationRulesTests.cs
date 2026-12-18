using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using engine.tale;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * TALE S4b B-a (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.1): who confronts the
 * player. The arithmetic the plan rests on - every act of the player raises fear more than anger,
 * so temperament decides, bounded by a fear ceiling - pinned as tests.
 */
public class ConfrontationRulesTests
{
    private readonly ITestOutputHelper _out;
    public ConfrontationRulesTests(ITestOutputHelper output) => _out = output;

    /* KAR-585: the rules decide by fight style (FightStyles.For); a hustler brawls, a worker has none. */
    private static readonly FightStyle Fighter = FightStyles.Brawl;
    private static readonly FightStyle Flees = null;
    private static readonly DateTime T0 = new(2000, 1, 1, 12, 0, 0);


    private static NpcSchedule Npc(float fear, bool hitMe = false, float? trust = null)
    {
        var npc = new NpcSchedule { NpcId = 7, Role = "hustler", Properties = new() { ["fear"] = fear } };
        if (hitMe) npc.Properties[ConfrontationRules.FactHitMe] = 1f;
        if (trust.HasValue) npc.Trust = new Dictionary<int, float> { [PlayerTrust.Key] = trust.Value };
        return npc;
    }


    [Fact]
    public void AFightingRoleHitsBackWhileItsFearIsLow()
    {
        // A hustler starts at fear 0.10-0.20; the punch adds 0.25: 0.35-0.45 - it hits back.
        Assert.True(ConfrontationRules.Fights(Npc(0.10f + 0.25f), Fighter));
        Assert.True(ConfrontationRules.Fights(Npc(0.20f + 0.25f), Fighter));
        Assert.True(ConfrontationRules.Fights(Npc(0.5f), Fighter));
        // The next punch inside the fight adds 0.25 more: above the ceiling - it would not START one now,
        Assert.False(ConfrontationRules.Fights(Npc(0.10f + 0.5f), Fighter));
        Assert.True(ConfrontationRules.TooAfraid(Npc(0.65f)));
        // but since KAR-587 it does not break a running one off for fear: fight health ends it.
        Assert.False(ConfrontationRules.BreaksOffInFear(Npc(0.65f), Fighter));
        Assert.True(ConfrontationRules.BreaksOffInFear(Npc(0.65f), Flees));
    }


    [Fact]
    public void ARoleThatFleesNeverHitsBack()
    {
        Assert.False(ConfrontationRules.Fights(Npc(0f), Flees));
        Assert.Null(FightStyles.For(Npc(0f), new RoleDefinition { OnAssault = "flee" }, null));
        Assert.True(new RoleDefinition { OnAssault = "FIGHT" }.FightsBack);
    }


    [Fact]
    public void AGrudgeNeedsTheFactFearedTrustAndLowFear()
    {
        Assert.True(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: true, trust: 0f), Fighter));
        Assert.True(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: true, trust: 0.05f), Fighter));
        Assert.False(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: false, trust: 0f), Fighter));
        Assert.False(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: true, trust: 0.3f), Fighter));
        Assert.False(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: true), Fighter));   // does not know the player
        Assert.False(ConfrontationRules.HoldsGrudge(Npc(0.6f, hitMe: true, trust: 0f), Fighter));
        Assert.False(ConfrontationRules.HoldsGrudge(Npc(0.4f, hitMe: true, trust: 0f), Flees));
        var ranOver = Npc(0.4f, trust: 0f);
        ranOver.Properties[ConfrontationRules.FactRanMeOver] = 1f;
        Assert.True(ConfrontationRules.HoldsGrudge(ranOver, Fighter));
    }


    [Fact]
    public void OneInstigatorAtATimeAndEveryEndStampsTheCooldown()
    {
        var book = new FightBook();
        Assert.True(book.TryBegin(1, T0));
        Assert.False(book.TryBegin(1, T0));          // already fighting
        Assert.False(book.TryBegin(2, T0));          // one instigator
        Assert.Equal(1, book.ActiveCount);

        book.End(1, T0.AddMinutes(1));
        Assert.Equal(0, book.ActiveCount);
        Assert.True(book.InCooldown(1, T0.AddMinutes(30)));
        Assert.False(book.TryBegin(1, T0.AddMinutes(30)));
        Assert.True(book.TryBegin(2, T0.AddMinutes(30)));
        book.End(2, T0.AddMinutes(31));
        Assert.True(book.TryBegin(1, T0.AddMinutes(1) + ConfrontationRules.Cooldown));

        book.End(99, T0);                            // never fought: harmless, no cooldown
        Assert.False(book.InCooldown(99, T0));
    }


    /*
     * The shipped roles: drifter and hustler fight (owner D3), everyone else flees. Read from the
     * JSON the game loads, the way TaleRegistryLoader deserialises it (case-insensitive).
     */
    /* T3 (KAR-547): any role backs up its own - grouped, the group's standing low, its fear low. */
    [Fact]
    public void AGroupmateBacksUpWhenTheGroupsStandingIsLowAndItsFearToo()
    {
        var mate = new NpcSchedule { NpcId = 8, Role = "worker", GroupId = 2, Properties = new() { ["fear"] = 0.2f } };
        Assert.True(ConfrontationRules.BacksUp(mate, -0.5f));     // after one punch at any member
        Assert.True(ConfrontationRules.BacksUp(mate, -0.3f));
        Assert.False(ConfrontationRules.BacksUp(mate, -0.29f));
        mate.Properties["fear"] = 0.51f;
        Assert.False(ConfrontationRules.BacksUp(mate, -0.5f));
        var loner = new NpcSchedule { NpcId = 9, Role = "worker", GroupId = -1, Properties = new() { ["fear"] = 0.2f } };
        Assert.False(ConfrontationRules.BacksUp(loner, -0.5f));
    }


    [Fact]
    public void BackupsJoinOnlyARunningFightAtMostTwo()
    {
        var book = new FightBook();
        Assert.False(book.TryBeginBackup(2, T0, 1));              // no fight to join
        Assert.True(book.TryBegin(1, T0, GangBackup.Instance));
        int fight = book.CurrentId;
        Assert.Equal(1, book.Instigator);
        Assert.False(book.TryBegin(5, T0));                       // still one instigator
        Assert.True(book.TryBeginBackup(2, T0, fight));
        Assert.True(book.TryBeginBackup(3, T0, fight));
        Assert.False(book.TryBeginBackup(4, T0, fight));          // two backups at most
        Assert.Equal(3, book.ActiveCount);
        book.End(1, T0);
        Assert.Equal(-1, book.Instigator);                        // the backups fight on, no instigator
        Assert.False(book.TryBeginBackup(4, T0, fight));
        book.End(2, T0);
        Assert.True(book.InCooldown(2, T0.AddHours(1)));          // a backup's end stamps the cooldown too
        book.End(3, T0);
        Assert.True(book.TryBegin(4, T0));
    }


    /* The roles whose NATURE is to fight (onAssault); KAR-585 adds police and every gang member by style (FightStylesTests). */
    [Fact]
    public void TheShippedFightingRolesAreDrifterAndHustler()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var roles = JsonSerializer.Deserialize<List<RoleDefinition>>(
            File.ReadAllText(Path.Combine(root, "models/nogame.roles.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var fighters = roles.Where(r => r.FightsBack).Select(r => r.Id).OrderBy(x => x).ToList();
        Assert.Equal(new[] { "drifter", "hustler" }, fighters);

        // The measurement of plan §2.1: their share of a population, by role weight.
        float total = roles.Sum(r => r.DefaultWeight);
        float fighting = roles.Where(r => r.FightsBack).Sum(r => r.DefaultWeight);
        _out.WriteLine($"fighting roles: {fighting / total:P1} of a population by weight ({string.Join(", ", fighters)})");
        Assert.InRange(fighting / total, 0.01f, 0.5f);
    }


    /*
     * S4b B-b (KAR-545): the strike lands by distance and angle - a logical test, no NPC hand.
     * The attacker faces -Z here.
     */
    [Fact]
    public void AStrikeLandsInReachAndInFront()
    {
        var at = new System.Numerics.Vector3(10, 2, 10);
        var fwd = new System.Numerics.Vector3(0, 0, -1);
        Assert.True(ConfrontationRules.StrikeLands(at, fwd, at + new System.Numerics.Vector3(0, 0.5f, -1.2f)));
        Assert.True(ConfrontationRules.StrikeLands(at, fwd, at + new System.Numerics.Vector3(1.0f, 0, -1.0f)));    // 45 degrees, 1.41 m
        Assert.False(ConfrontationRules.StrikeLands(at, fwd, at + new System.Numerics.Vector3(0, 0, -1.7f)));      // out of reach
        Assert.False(ConfrontationRules.StrikeLands(at, fwd, at + new System.Numerics.Vector3(1.2f, 0, -0.3f)));   // beside it (76 degrees)
        Assert.False(ConfrontationRules.StrikeLands(at, fwd, at + new System.Numerics.Vector3(0, 0, 1.0f)));       // behind it
        Assert.True(ConfrontationRules.StrikeReach > ConfrontationRules.StrikeRange);   // it strikes from where it stops
    }


    [Fact]
    public void TenStrikesKnockOutAndTheyFitBeforeTheTimeout()
    {
        Assert.Equal(10, 1000 / ConfrontationRules.StrikeDamage);                 // owner D4
        Assert.True(ConfrontationRules.StrikeInterval < ConfrontationRules.TimeoutSeconds);
        Assert.True(ConfrontationRules.StrikeSeconds < ConfrontationRules.StrikeInterval);
        Assert.InRange(ConfrontationRules.HealthAfterKnockout, 1, 999);
        Assert.Equal(20, (int)System.MathF.Floor(100 * ConfrontationRules.MuggingShare)); // owner D1: 20 %
    }

    /*
     * KAR-600 (combat C1): a strike winds up visibly before it lands - the punch clip's draw-back,
     * then the cocked fist - so the player can read it. The hit is tested only after the wind-up.
     */
    [Fact]
    public void AStrike_WindsUp_ThenStrikes_ThenIsDone()
    {
        Assert.Equal(StrikeStep.WindUp, ConfrontationRules.StepAt(0f));
        Assert.Equal(StrikeStep.WindUp, ConfrontationRules.StepAt(0.49f));
        Assert.Equal(StrikeStep.Strike, ConfrontationRules.StepAt(0.5f));
        Assert.Equal(StrikeStep.Strike, ConfrontationRules.StepAt(0.99f));
        Assert.Equal(StrikeStep.Done, ConfrontationRules.StepAt(1.0f));
        Assert.Equal(0.5f, ConfrontationRules.WindUpSeconds);   // plan E1
        Assert.Equal(1.8f, ConfrontationRules.StrikeInterval);
    }


    [Fact]
    public void TheHit_IsTestedOnlyAfterTheWindUp()
    {
        Assert.False(ConfrontationRules.IsContactDue(ConfrontationRules.WindUpSeconds));
        Assert.True(ConfrontationRules.IsContactDue(ConfrontationRules.WindUpSeconds + ConfrontationRules.StrikeContactSeconds));
        Assert.Equal(StrikeStep.Strike, ConfrontationRules.StepAt(ConfrontationRules.WindUpSeconds + ConfrontationRules.StrikeContactSeconds));
    }


    [Fact]
    public void TheWindUp_DrawsTheFistBack_ThenHoldsItCocked()
    {
        Assert.Equal(0, ConfrontationRules.WindUpFrame(0f));
        ushort last = 0;
        for (float t = 0f; t <= ConfrontationRules.WindUpSeconds; t += 1f / 60f)
        {
            ushort frame = ConfrontationRules.WindUpFrame(t);
            Assert.True(frame >= last, $"the draw-back never goes forward again (t {t:F3})");
            last = frame;
        }
        Assert.Equal(ConfrontationRules.StrikeStartFrame, ConfrontationRules.WindUpFrame(ConfrontationRules.WindUpDrawSeconds));
        Assert.Equal(ConfrontationRules.StrikeStartFrame, ConfrontationRules.WindUpFrame(ConfrontationRules.WindUpSeconds));
    }


    [Fact]
    public void TheAttacker_CommitsOnceTheFistIsCocked()
    {
        Assert.True(ConfrontationRules.TracksPlayer(0.1f));
        Assert.False(ConfrontationRules.TracksPlayer(ConfrontationRules.WindUpDrawSeconds));
        Assert.True(ConfrontationRules.WindUpDrawSeconds < ConfrontationRules.WindUpSeconds);
    }
}
