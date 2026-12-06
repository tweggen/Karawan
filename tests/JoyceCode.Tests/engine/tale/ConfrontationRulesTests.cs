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

    private static readonly RoleDefinition Fighter = new() { Id = "hustler", OnAssault = "fight" };
    private static readonly RoleDefinition Flees = new() { Id = "worker" };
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
        Assert.True(ConfrontationRules.HitsBack(Npc(0.10f + 0.25f), Fighter));
        Assert.True(ConfrontationRules.HitsBack(Npc(0.20f + 0.25f), Fighter));
        Assert.True(ConfrontationRules.HitsBack(Npc(0.5f), Fighter));
        // The next punch inside the fight adds 0.25 more: above the ceiling - it flees.
        Assert.False(ConfrontationRules.HitsBack(Npc(0.10f + 0.5f), Fighter));
        Assert.True(ConfrontationRules.TooAfraid(Npc(0.65f)));
    }


    [Fact]
    public void ARoleThatFleesNeverHitsBack()
    {
        Assert.False(ConfrontationRules.HitsBack(Npc(0f), Flees));
        Assert.False(ConfrontationRules.HitsBack(Npc(0f), new RoleDefinition { OnAssault = "flee" }));
        Assert.False(ConfrontationRules.HitsBack(Npc(0f), null));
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
        var book = new ConfrontationBook();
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
}
