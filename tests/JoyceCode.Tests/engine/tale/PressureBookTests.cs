using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S5-a (KAR-554; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.1, §7): the PressureBook is
 * stamped where an encounter's conditional postconditions act on the partner - for each named
 * storylet of the shipped content, with the branch that presses, and not for the branch that does
 * not. Rules without a book (the DES, the orphan rules, the bake) stamp nothing.
 */
public class PressureBookTests
{
    private const int Cluster = 1;
    private const int GangId = 7, ShopId = 9;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);
    private static readonly StoryletLibrary Shipped = LiveSocialPerfTests._shipped();


    private sealed class World
    {
        public readonly ClusterSocialState Social = new() { ClusterIndex = Cluster };
        public readonly Dictionary<int, NpcSchedule> Npcs = new();
        public readonly GroupAggregateTable Groups = new();
        public readonly PressureBook Book = new();
        public readonly TaleSocialRules Rules;

        public World(bool withBook = true)
        {
            Rules = new TaleSocialRules(Shipped, new StoryletSelector(Shipped), new InteractionPool(),
                new NullEventLogger(), null)
            {
                Groups = Groups,
                NpcLookup = id => Npcs.GetValueOrDefault(id),
                RelationsOf = c => c == Cluster ? Social.Relations : null,
                Pressure = withBook ? Book : null
            };
        }

        public NpcSchedule Npc(int id, int groupId, string storylet, float fear, float morality = 0.5f)
        {
            var npc = new NpcSchedule
            {
                NpcId = id, Role = "drifter", GroupId = groupId, ClusterIndex = Cluster, Seed = id,
                CurrentStorylet = storylet,
                Properties = new() { ["fear"] = fear, ["morality"] = morality, ["anger"] = 0.2f, ["wealth"] = 0.5f },
                Trust = new()
            };
            Npcs[id] = npc;
            return npc;
        }

        /** The gang and the shop are each other's top rival. */
        public void Rivals()
        {
            Social.Relations.Grow(GangId, ShopId, 0.6f, 0f, T0);
            var types = new Dictionary<int, string> { [GangId] = "criminal", [ShopId] = "trade" };
            Groups.SetCluster(Cluster, GroupAggregates.Compute(Cluster, Npcs.Values, id => types.GetValueOrDefault(id),
                _ => -1, Social.Relations, T0));
        }
    }


    [Theory]
    [InlineData("demand_protection", -1, 0.6f, 0.5f)]   // the target is afraid: it pays (target_fear +0.1)
    [InlineData("offer_protection", -1, 0.6f, 0.5f)]    // the same, from a group
    [InlineData("answer_protection", -1, 0.4f, 0.5f)]   // the counter-side: target_fear -0.15
    [InlineData("answer_protection", ShopId, 0.1f, 0.2f)] // a low-morality other group: target_fear +0.1
    [InlineData("raid_rival", ShopId, 0.1f, 0.5f)]       // the rival group
    [InlineData("contest_territory", ShopId, 0.1f, 0.5f)] // any other group
    public void EachNamedStorylet_StampsItsBranchThatPresses(string storylet, int targetGroup, float targetFear,
        float targetMorality)
    {
        Assert.Contains(storylet, PressureBook.Storylets);
        var w = new World();
        var aggressor = w.Npc(1, GangId, storylet, 0.2f);
        var target = w.Npc(2, targetGroup, "wander", targetFear, targetMorality);
        w.Rivals();

        w.Rules.ApplyEncounterConditionals(aggressor, target, T0, 0);

        var r = Assert.Single(w.Book.Active(T0));
        Assert.Equal(new PressureRecord(Cluster, 1, GangId, 2, targetGroup, storylet, T0), r);
    }


    [Fact]
    public void BothSidesAreChecked_TheSecondNpcCanBeTheAggressor()
    {
        var w = new World();
        var target = w.Npc(1, -1, "wander", 0.6f);
        var aggressor = w.Npc(2, GangId, "demand_protection", 0.2f);
        w.Rivals();

        w.Rules.ApplyEncounterConditionals(target, aggressor, T0, 0);

        var r = Assert.Single(w.Book.Active(T0));
        Assert.Equal((2, 1), (r.AggressorNpcId, r.TargetNpcId));
    }


    [Theory]
    [InlineData("demand_protection", 0.3f)]   // refused: only the demander's own anger, nothing on the target
    [InlineData("offer_protection", 0.3f)]    // the same
    public void ABranchThatDoesNotActOnThePartner_StampsNothing(string storylet, float targetFear)
    {
        var w = new World();
        var aggressor = w.Npc(1, GangId, storylet, 0.2f);
        var target = w.Npc(2, -1, "wander", targetFear);
        w.Rivals();

        w.Rules.ApplyEncounterConditionals(aggressor, target, T0, 0);

        Assert.Empty(w.Book.Active(T0));
        Assert.Equal("threaten_harder", aggressor.NextForcedStorylet);   // the branch did match
    }


    [Fact]
    public void AStoryletOutsideTheSet_StampsNothing_EvenWhenItsBranchActsOnThePartner()
    {
        var branch = new ConditionalBranch { Then = new() { ["target_fear"] = "+0.1" } };
        Assert.False(PressureBook.Presses("collect_protection", branch));
        Assert.True(PressureBook.Presses("demand_protection", branch));
        Assert.True(PressureBook.Presses("raid_rival", new ConditionalBranch { TargetGroup = "rival" }));
        Assert.False(PressureBook.Presses("demand_protection", null));
    }


    [Fact]
    public void RulesWithoutABook_StampNothing_AndHaveNoneByDefault()
    {
        Assert.Null(new TaleSocialRules(Shipped, new StoryletSelector(Shipped), new InteractionPool(),
            new NullEventLogger(), null).Pressure);

        var w = new World(withBook: false);
        var aggressor = w.Npc(1, GangId, "demand_protection", 0.2f);
        var target = w.Npc(2, -1, "wander", 0.6f);
        w.Rules.ApplyEncounterConditionals(aggressor, target, T0, 0);
        Assert.Empty(w.Book.Active(T0));
    }


    [Fact]
    public void ARecordIsRefreshedByARepeat_AndDroppedADayAfterItsLastStamp()
    {
        var book = new PressureBook();
        var a = new NpcSchedule { NpcId = 1, ClusterIndex = Cluster, GroupId = GangId };
        var t = new NpcSchedule { NpcId = 2, ClusterIndex = Cluster, GroupId = -1 };

        book.Stamp(a, t, "demand_protection", T0);
        book.Stamp(a, t, "demand_protection", T0.AddHours(10));
        Assert.Equal(T0.AddHours(10), Assert.Single(book.Active(T0.AddHours(30))).At);
        Assert.Empty(book.Active(T0.AddHours(34.1)));
        Assert.Empty(book.Active(T0.AddHours(10)));                   // and it is gone for good
    }


    [Fact]
    public void TheManagerHasOneBook_EmptyAtStart()
    {
        var tm = new TaleManager();
        Assert.NotNull(tm.Pressure);
        Assert.Empty(tm.Pressure.Active(T0));
    }
}
