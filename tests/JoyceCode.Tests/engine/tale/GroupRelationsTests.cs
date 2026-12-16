using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S4-b: tension and affinity between groups (docs/tale/plans/done/TALE-S4-GROUPS-WITH-AIMS.md
 * §2.3) - how they grow on contested ground, decay, survive re-detection and are saved.
 */
public class GroupRelationsTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 18, 0, 0);
    private const int Hangout7 = 100, Hangout9 = 200, Elsewhere = 300;

    private static GroupAggregate Group(int id, string type, int hangout) =>
        new() { ClusterIndex = 1, GroupId = id, Type = type, HangoutLocationId = hangout, Size = 3 };

    private static GroupRelationRules.EncounterContext At(int location, float delta, string type = "x") =>
        new(location, type, delta);


    [Fact]
    public void Decay_HalvesEveryHalfLife()
    {
        var rel = new GroupRelations();
        rel.Grow(7, 9, 0.4f, 0.2f, T0);
        var (t, a) = rel.Get(9, 7, T0.AddDays(GroupRelations.HalfLifeDays));
        Assert.Equal(0.2f, t, 4);
        Assert.Equal(0.1f, a, 4);
        Assert.Equal(0.4f, rel.Get(7, 9, T0).Tension, 4);
    }


    [Fact]
    public void Grow_DecaysFirst_Clamps_AndIgnoresAGroupWithItself()
    {
        var rel = new GroupRelations();
        rel.Grow(7, 9, 0.4f, 0f, T0);
        rel.Grow(9, 7, 0.4f, 0f, T0.AddDays(GroupRelations.HalfLifeDays));   // 0.2 left + 0.4
        Assert.Equal(0.6f, rel.Get(7, 9, T0.AddDays(GroupRelations.HalfLifeDays)).Tension, 4);
        rel.Grow(7, 9, 5f, 0f, T0.AddDays(GroupRelations.HalfLifeDays));
        Assert.Equal(1f, rel.Get(7, 9, T0.AddDays(GroupRelations.HalfLifeDays)).Tension);
        rel.Grow(7, 7, 0.5f, 0f, T0);
        Assert.Equal(1, rel.Count);
    }


    [Fact]
    public void TensionMax_AndTopRival()
    {
        var rel = new GroupRelations();
        rel.Grow(7, 9, 0.3f, 0f, T0);
        rel.Grow(7, 4, 0.6f, 0f, T0);
        rel.Grow(7, 2, 0.6f, 0f, T0);
        Assert.Equal(0.6f, rel.TensionMax(7, T0), 4);
        Assert.Equal(2, rel.TopRival(7, T0));        // tie between 2 and 4: the lower id
        Assert.Equal(7, rel.TopRival(9, T0));
        Assert.Equal(-1, rel.TopRival(5, T0));
    }


    [Fact]
    public void Prune_DropsTheRelationsOfAGoneGroup()
    {
        var rel = new GroupRelations();
        rel.Grow(7, 9, 0.3f, 0f, T0);
        rel.Grow(7, 4, 0.3f, 0f, T0);
        Assert.Equal(1, rel.Prune(new HashSet<int> { 7, 9 }));
        Assert.Equal((7, 9), rel.Pairs().Select(p => (p.GroupA, p.GroupB)).Single());
    }


    [Fact]
    public void Relations_RoundTripThroughTheSocialState_AndAnOldSaveLoadsWithNone()
    {
        var social = new ClusterSocialState { ClusterIndex = 3 };
        social.Relations.Grow(7, 9, 0.45f, 0.1f, T0);
        var loaded = ClusterSocialState.FromJson(social.ToJson());
        var r = loaded.Relations.Pairs().Single();
        Assert.Equal((7, 9), (r.GroupA, r.GroupB));
        Assert.Equal(0.45f, r.Relation.Tension, 5);
        Assert.Equal(0.1f, r.Relation.Affinity, 5);
        Assert.Equal(T0, r.Relation.Since);

        var old = social.ToJson();
        old.Remove("relations");
        Assert.Equal(0, ClusterSocialState.FromJson(old).Relations.Count);
    }


    [Fact]
    public void Encounters_OnContestedGround_RaiseTensionOrAffinity_ScaledByTypePair()
    {
        var rel = new GroupRelations();
        var gang = Group(7, "criminal", Hangout7);
        var shop = Group(9, "trade", Hangout9);
        float Factor(string a, string b) => (a, b) is ("criminal", "trade") or ("trade", "criminal") ? 1.5f : 1f;

        GroupRelationRules.Apply(rel, gang, shop, At(Hangout9, -0.3f, "rob"), Factor, T0);
        Assert.Equal(0.45f, rel.Get(7, 9, T0).Tension, 4);     // |−0.3| · 1.5

        GroupRelationRules.Apply(rel, shop, gang, At(Hangout7, +0.06f, "chat"), Factor, T0);
        Assert.Equal(0.06f * GroupRelationRules.AffinityScale, rel.Get(7, 9, T0).Affinity, 4);

        // Not contested ground, the same group, an unknown place: nothing.
        GroupRelationRules.Apply(rel, gang, shop, At(Elsewhere, -0.3f), Factor, T0);
        GroupRelationRules.Apply(rel, gang, gang, At(Hangout7, -0.3f), Factor, T0);
        GroupRelationRules.Apply(rel, gang, shop, At(-1, -0.3f), Factor, T0);
        Assert.Equal(0.45f, rel.Get(7, 9, T0).Tension, 4);
        Assert.Equal(1, rel.Count);
    }


    [Fact]
    public void TheRegistry_NamesTheTypePairFactors()
    {
        var registry = GroupTypeRegistryTests.MakeDefaultRegistry();
        Assert.Equal(2f, registry.TensionFactor("criminal", "patrol_unit"));
        Assert.Equal(2f, registry.TensionFactor("patrol_unit", "criminal"));
        Assert.Equal(1.5f, registry.TensionFactor("trade", "criminal"));
        Assert.Equal(1f, registry.TensionFactor("social", "trade"));
        Assert.Equal(1f, registry.TensionFactor(null, "criminal"));
        Assert.Equal(1f, registry.TensionFactor("unknown", "nobody"));
    }


    private sealed class View : IGroupView
    {
        public readonly Dictionary<int, GroupAggregate> Groups = new();
        public GroupAggregate? Get(int clusterIndex, int groupId) => Groups.GetValueOrDefault(groupId);
    }


    [Fact]
    public void TheRules_GrowRelations_OnlyWithAnEncounterContext()
    {
        var library = new StoryletLibrary();
        var view = new View();
        view.Groups[7] = Group(7, "criminal", Hangout7);
        view.Groups[9] = Group(9, "trade", Hangout9);
        var social = new ClusterSocialState { ClusterIndex = 1 };
        var rules = new TaleSocialRules(library, new StoryletSelector(library), new InteractionPool(),
            new NullEventLogger(), null)
        {
            Groups = view, RelationsOf = c => c == 1 ? social.Relations : null
        };
        var a = new NpcSchedule { NpcId = 1, ClusterIndex = 1, GroupId = 7, Properties = new(), Trust = new() };
        var b = new NpcSchedule { NpcId = 2, ClusterIndex = 1, GroupId = 9, Properties = new(), Trust = new() };

        rules.ApplyEncounterConditionals(a, b, T0, 0);
        Assert.Equal(0, social.Relations.Count);

        rules.ApplyEncounterConditionals(a, b, T0, 0, At(Hangout7, -0.2f, "intimidate"));
        Assert.Equal(0.2f, social.Relations.Get(7, 9, T0).Tension, 4);   // no factor given: 1
    }


    [Fact]
    public void Reconcile_KeepsIdsAcrossADetection_AndDropsTheRelationsOfADissolvedGroup()
    {
        var npcs = Enumerable.Range(1, 7).ToDictionary(i => i,
            i => new NpcSchedule { NpcId = i, ClusterIndex = 1, Properties = new(), Trust = new() });
        var social = new ClusterSocialState { ClusterIndex = 1, NextGroupId = 100 };
        social.Groups[7] = new RuntimeGroup { GroupId = 7, Type = "criminal", MemberIds = new() { 1, 2, 3 } };
        social.Groups[9] = new RuntimeGroup { GroupId = 9, Type = "trade", MemberIds = new() { 4, 5 } };
        social.Groups[11] = new RuntimeGroup { GroupId = 11, Type = "social", MemberIds = new() { 6, 7 } };
        social.Relations.Grow(7, 9, 0.5f, 0f, T0);
        social.Relations.Grow(7, 11, 0.3f, 0f, T0);

        // The detector's own ids say nothing; 1-3 and 4-5 come back, 6-7 do not.
        var detection = new GroupDetectionResult { TotalGroups = 2 };
        detection.Groups.Add(new DetectedGroup { GroupId = 501, Type = "criminal", MemberIds = new() { 1, 2, 3 } });
        detection.Groups.Add(new DetectedGroup { GroupId = 502, Type = "trade", MemberIds = new() { 4, 5 } });

        var stats = RuntimeSocialEvolver.Reconcile(1, social, detection, npcs, null);

        Assert.Equal(2, stats.KeptIdentity);
        Assert.Equal(new[] { 7, 9 }, social.Groups.Keys.OrderBy(k => k));
        Assert.Equal(7, npcs[1].GroupId);
        Assert.Equal(9, npcs[4].GroupId);
        Assert.Equal(0.5f, social.Relations.Get(7, 9, T0).Tension, 4);
        Assert.Equal(1, social.Relations.Count);
    }


    /**
     * KAR-595: the start city's gang at its first re-detect (measured 2026-12-16), by means.
     * The police officer left for another community; the other three continue the group. The
     * detector types them as a new group would be; the kept group keeps its type within the
     * margin, a new group does not get it.
     */
    [Fact]
    public void Reconcile_AKeptGroupKeepsItsTypeWithinTheMargin_ANewGroupIsTypedStrictly()
    {
        var types = GroupTypeRegistryTests.MakeDefaultRegistry();
        NpcSchedule Npc(int id, float wealth, float morality) => new()
        {
            NpcId = id, ClusterIndex = 1, Trust = new(),
            Properties = new() { ["wealth"] = wealth, ["morality"] = morality }
        };
        // Median wealth 0.35, core morality 0: past the strict wealth limit (0.3), within the margin.
        var npcs = new Dictionary<int, NpcSchedule>
        {
            [1] = Npc(1, 0.35f, 0.45f), [2] = Npc(2, 0.0f, 0.0f), [3] = Npc(3, 0.9f, 1.0f),
            [4] = Npc(4, 0.0f, 0.0f),
            [5] = Npc(5, 0.35f, 0.45f), [6] = Npc(6, 0.0f, 0.0f), [7] = Npc(7, 0.9f, 1.0f)
        };
        var social = new ClusterSocialState { ClusterIndex = 1, NextGroupId = 100 };
        social.Groups[7] = new RuntimeGroup { GroupId = 7, Type = "criminal", MemberIds = new() { 1, 2, 3, 4 } };

        var detection = new GroupDetectionResult { TotalGroups = 2 };
        detection.Groups.Add(new DetectedGroup { GroupId = 501, Type = "social", MemberIds = new() { 1, 2, 3 } });
        detection.Groups.Add(new DetectedGroup { GroupId = 502, Type = "social", MemberIds = new() { 5, 6, 7 } });

        RuntimeSocialEvolver.Reconcile(1, social, detection, npcs, null, types);

        Assert.Equal("criminal", social.Groups[7].Type);
        Assert.Equal("social", social.Groups[100].Type);

        // Without a registry that knows the old type, the detector's type stands.
        social.Groups[7].Type = "criminal";
        social.Groups[7].MemberIds = new() { 1, 2, 3, 4 };
        RuntimeSocialEvolver.Reconcile(1, social, detection, npcs, null, new GroupTypeRegistry());
        Assert.Equal("social", social.Groups[7].Type);
    }


    [Fact]
    public void ModalHangout_IsTheMostCommonFirstVenue_TiesToTheLowerId()
    {
        var npcs = new Dictionary<int, NpcSchedule>
        {
            [1] = new() { NpcId = 1, SocialVenueIds = new() { 40, 10 } },
            [2] = new() { NpcId = 2, SocialVenueIds = new() { 30 } },
            [3] = new() { NpcId = 3, SocialVenueIds = new() { 40 } },
            [4] = new() { NpcId = 4, SocialVenueIds = new() { 30 } },
            [5] = new() { NpcId = 5 }
        };
        Assert.Equal(30, GroupAggregates.ModalHangout(new[] { 1, 2, 3, 4, 5 }, id => npcs.GetValueOrDefault(id)));
        Assert.Equal(40, GroupAggregates.ModalHangout(new[] { 1, 3, 2 }, id => npcs.GetValueOrDefault(id)));
        Assert.Equal(-1, GroupAggregates.ModalHangout(new[] { 5, 99 }, id => npcs.GetValueOrDefault(id)));
    }


    [Fact]
    public void Aggregates_CarryHangoutAndTension()
    {
        var rel = new GroupRelations();
        rel.Grow(7, 9, 0.5f, 0f, T0);
        var npcs = new[]
        {
            new NpcSchedule { NpcId = 1, ClusterIndex = 1, GroupId = 7, Properties = new(), Trust = new() },
            new NpcSchedule { NpcId = 2, ClusterIndex = 1, GroupId = 9, Properties = new(), Trust = new() }
        };
        var agg = GroupAggregates.Compute(1, npcs, _ => "x", id => id * 10, rel, T0);
        Assert.Equal(70, agg[7].HangoutLocationId);
        Assert.Equal(0.5f, agg[7].TensionMax, 4);
        Assert.True(agg[9].HasRival);
    }


    [Fact]
    public void TheLiveTick_ReportsWhereAndWhatEachEncounterWas()
    {
        var npcs = Enumerable.Range(1, 6).Select(i => new NpcSchedule
        {
            NpcId = i, Seed = i, Role = "worker", ClusterIndex = 1, CurrentLocationId = 55,
            Properties = new() { ["anger"] = 0f }, Trust = new()
        }).ToList();
        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 55, Type = "social_venue" });
        model.BuildIndex();

        var seen = new List<GroupRelationRules.EncounterContext>();
        var evolver = new RuntimeSocialEvolver();
        evolver.TickEncounters(1, npcs, model, T0);
        for (int k = 1; k <= 12; k++)
            evolver.TickEncounters(1, npcs, model, T0.AddMinutes(30 * k), (a, b, t, ctx) => seen.Add(ctx));

        Assert.NotEmpty(seen);
        Assert.All(seen, c => Assert.Equal(55, c.LocationId));
        Assert.All(seen, c => Assert.False(string.IsNullOrEmpty(c.InteractionType)));
    }
}
