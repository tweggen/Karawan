using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-585 - who fights the player, and how (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.1;
 * owner decisions D1, D2, 2026-12-16):
 *   - D1: members of a gang (criminal) or a patrol unit whatever their role, the Police Officer
 *     (authority) everywhere, and the roles whose nature is to fight (drifter, hustler);
 *   - D2: fear stops a fighter from starting a fight - except police: an officer who is hit always
 *     responds, and does not run from a fight for fear either.
 */
public class FightStylesTests
{
    private static readonly RoleDefinition Hustler = new() { Id = "hustler", OnAssault = "fight" };
    private static readonly RoleDefinition Drifter = new() { Id = "drifter", OnAssault = "fight" };
    private static readonly RoleDefinition Officer = new() { Id = "authority" };
    private static readonly RoleDefinition Merchant = new() { Id = "merchant" };
    private static readonly RoleDefinition Worker = new() { Id = "office_worker" };


    private static NpcSchedule Npc(float fear, int group = -1) =>
        new() { NpcId = 7, GroupId = group, Properties = new() { ["fear"] = fear } };


    [Fact]
    public void D1_GangAndPatrolMembersFightWhateverTheirRole()
    {
        Assert.Same(FightStyles.Brawl, FightStyles.For(Npc(0.1f, 3), Merchant, "criminal"));
        Assert.Same(FightStyles.Brawl, FightStyles.For(Npc(0.1f, 3), Worker, "criminal"));
        Assert.Same(FightStyles.PoliceBrawl, FightStyles.For(Npc(0.1f, 4), Worker, "patrol_unit"));
    }


    [Fact]
    public void D1_PoliceEverywhere_DrifterAndHustlerByNature_OthersFlee()
    {
        Assert.Same(FightStyles.PoliceBrawl, FightStyles.For(Npc(0.1f), Officer, null));
        Assert.Same(FightStyles.PoliceBrawl, FightStyles.For(Npc(0.1f, 5), Officer, "social"));
        Assert.Same(FightStyles.Brawl, FightStyles.For(Npc(0.1f), Hustler, null));
        Assert.Same(FightStyles.Brawl, FightStyles.For(Npc(0.1f, 5), Drifter, "trade"));
        Assert.Null(FightStyles.For(Npc(0.1f), Merchant, null));
        Assert.Null(FightStyles.For(Npc(0.1f, 5), Worker, "social"));
        Assert.Null(FightStyles.For(Npc(0.1f, 5), Worker, "trade"));
        Assert.Null(FightStyles.For(null, Hustler, null));
    }


    /** The group comes first: an officer who joined a gang fights as the gang does. */
    [Fact]
    public void D1_TheGroupComesBeforeTheRole()
    {
        Assert.Same(FightStyles.Brawl, FightStyles.For(Npc(0.1f, 3), Officer, "criminal"));
        Assert.Same(FightStyles.PoliceBrawl, FightStyles.For(Npc(0.1f, 4), Hustler, "patrol_unit"));
    }


    [Fact]
    public void D2_AFearfulGangMemberDoesNotStart_AFearfulOfficerDoes()
    {
        var gang = FightStyles.For(Npc(0.6f, 3), Merchant, "criminal");
        Assert.False(ConfrontationRules.Fights(Npc(0.6f, 3), gang));
        Assert.True(ConfrontationRules.Fights(Npc(0.4f, 3), gang));

        var police = FightStyles.For(Npc(0.9f), Officer, null);
        Assert.True(ConfrontationRules.Fights(Npc(0.9f), police));
        Assert.True(ConfrontationRules.Fights(Npc(1.0f), police));

        Assert.False(ConfrontationRules.Fights(Npc(0f), FightStyles.For(Npc(0f), Merchant, null)));
    }


    /**
     * KAR-587: no style breaks a running fight off for fear any more - fight health ends it. An NPC
     * with no style (a backup of any role, T3) keeps S4b's rule.
     */
    [Fact]
    public void FearEndsNoStyledFight_ABackupWithNoStyleStillFlees()
    {
        Assert.False(ConfrontationRules.BreaksOffInFear(Npc(0.9f), FightStyles.PoliceBrawl));
        Assert.False(ConfrontationRules.BreaksOffInFear(Npc(0.9f), FightStyles.Brawl));
        Assert.False(ConfrontationRules.BreaksOffInFear(Npc(0.4f), FightStyles.Brawl));
        Assert.True(ConfrontationRules.BreaksOffInFear(Npc(0.9f), null));
        Assert.False(ConfrontationRules.BreaksOffInFear(Npc(0.4f), null));
    }


    /** Owner: one fight strategy for gang and police alike for now; police differ in D2's flag only. */
    [Fact]
    public void OneStyle_ThePoliceVariantDiffersInItsFlagsOnly()
    {
        Assert.Equal(FightStyles.Brawl.Id, FightStyles.PoliceBrawl.Id);
        Assert.Equal(FightStyles.Brawl with { StartsDespiteFear = true }, FightStyles.PoliceBrawl);
        Assert.Equal(FightStyles.Brawl.MaxHealth, FightStyles.PoliceBrawl.MaxHealth);
        Assert.Equal(FightStyles.Brawl.PunchDamage, FightStyles.PoliceBrawl.PunchDamage);
    }


    /** The racket and grudges follow the style too: a gang member of any role enforces a refusal. */
    [Fact]
    public void AGangMemberOfAnyRoleEnforcesAndHoldsGrudges()
    {
        var member = Npc(0.2f, 3);
        var style = FightStyles.For(member, Merchant, "criminal");
        Assert.True(ConfrontationRules.EnforcesRacket(member, style, RacketStatus.Refused));
        Assert.False(ConfrontationRules.EnforcesRacket(member, null, RacketStatus.Refused));
    }


    /** The shipped Police Officer role exists under the id the style names. */
    [Fact]
    public void TheShippedPoliceRoleIsAuthority()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var roles = JsonSerializer.Deserialize<List<RoleDefinition>>(
            File.ReadAllText(Path.Combine(root, "models/nogame.roles.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var police = roles.Single(r => r.Id == FightStyles.PoliceRole);
        Assert.Same(FightStyles.PoliceBrawl, FightStyles.For(Npc(0.1f), police, null));

        string groupTypes = File.ReadAllText(Path.Combine(root, "models/nogame.group-types.json"));
        Assert.Contains($"\"{FightStyles.GangGroupType}\"", groupTypes);
        Assert.Contains($"\"{FightStyles.PoliceGroupType}\"", groupTypes);
    }
}
