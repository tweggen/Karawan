using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S4-c: the mechanics the group storylets need (docs/tale/plans/proposed/TALE-S4-GROUPS-WITH-AIMS.md
 * §2.4) - claims by group and age, the claimed request's location, branches by the partner's
 * group and what they do to the relation, the rival's hangout.
 */
public class GroupStoryletMechanicsTests
{
    private const int Cluster = 1;
    private const int GangId = 7, ShopId = 9, PatrolId = 11;
    private const int GangHangout = 100, ShopHangout = 200, Street = 300;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private const string Json = """
    [
      { "id": "wander", "roles": [], "weight": 0.0001, "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": [], "weight": 0.0001, "duration_minutes": 30, "location": "home",
        "preconditions": { "fatigue": { "min": 2.0 } } },
      { "id": "police_answer", "roles": ["authority"], "duration_minutes": 30, "location": "request_location",
        "claim_trigger": { "request_type": "protection", "role_match": ["authority"] } },
      { "id": "gang_answer", "roles": ["drifter"], "duration_minutes": 30, "location": "request_location",
        "claim_trigger": { "request_type": "protection", "role_match": ["drifter"],
                           "group_match": "type:criminal", "min_age_minutes": 60 } },
      { "id": "contest", "roles": ["drifter"], "duration_minutes": 30, "location": "request_location",
        "claim_trigger": { "request_type": "territory_claim", "role_match": ["drifter"], "group_match": "other" } },
      { "id": "settle", "roles": ["drifter"], "duration_minutes": 30, "location": "request_location",
        "claim_trigger": { "request_type": "grudge", "role_match": ["drifter"], "group_match": "rival" } },
      { "id": "raid", "roles": ["drifter"], "weight": 1000, "duration_minutes": 30, "location": "rival_hangout",
        "preconditions": { "group.has_rival": {} },
        "postconditions_if": [
          { "condition": { "target_group": "rival" }, "then": { "group_tension": "+0.1", "target_fear": "+0.2" } }
        ] },
      { "id": "talk_peace", "roles": ["merchant"], "weight": 1000, "duration_minutes": 30, "location": "current",
        "postconditions_if": [
          { "condition": { "target_group": "other" }, "then": { "group_tension": "-0.3", "group_affinity": "+0.2" } }
        ] }
    ]
    """;


    private static StoryletLibrary Library()
    {
        string dir = Path.Combine(Path.GetTempPath(), "s4c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.json"), Json);
            var library = new StoryletLibrary();
            library.LoadFromDirectory(dir);
            return library;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }


    private sealed class World
    {
        public readonly StoryletLibrary Library = Library();
        public readonly InteractionPool Pool = new();
        public readonly ClusterSocialState Social = new() { ClusterIndex = Cluster };
        public readonly Dictionary<int, NpcSchedule> Npcs = new();
        public readonly GroupAggregateTable Groups = new();
        public readonly TaleSocialRules Rules;

        public World()
        {
            Rules = new TaleSocialRules(Library, new StoryletSelector(Library), Pool, new NullEventLogger(), null)
            {
                Groups = Groups,
                NpcLookup = id => Npcs.GetValueOrDefault(id),
                RelationsOf = c => c == Cluster ? Social.Relations : null
            };
        }

        public NpcSchedule Npc(int id, string role, int groupId)
        {
            var npc = new NpcSchedule
            {
                NpcId = id, Role = role, GroupId = groupId, ClusterIndex = Cluster, Seed = id,
                CurrentLocationId = Street, CurrentStorylet = "wander",
                Properties = new() { ["fatigue"] = 0f, ["fear"] = 0.4f }, Trust = new()
            };
            Npcs[id] = npc;
            return npc;
        }

        public void Refresh(DateTime now)
        {
            var hangouts = new Dictionary<int, int> { [GangId] = GangHangout, [ShopId] = ShopHangout, [PatrolId] = Street };
            var types = new Dictionary<int, string> { [GangId] = "criminal", [ShopId] = "trade", [PatrolId] = "patrol_unit" };
            Groups.SetCluster(Cluster, GroupAggregates.Compute(Cluster, Npcs.Values, id => types.GetValueOrDefault(id),
                id => hangouts.GetValueOrDefault(id, -1), Social.Relations, now));
        }
    }


    [Fact]
    public void TheNewKeys_Parse_AndBadValuesAreLoadErrors()
    {
        var lib = Library();
        var gang = lib.GetById("gang_answer").ClaimTrigger;
        Assert.Equal("type:criminal", gang.GroupMatch);
        Assert.Equal(60f, gang.MinAgeMinutes);
        var branch = lib.GetById("talk_peace").PostconditionsIf!.Single();
        Assert.Equal("other", branch.TargetGroup);
        Assert.Equal(-0.3f, branch.GroupTension, 4);
        Assert.Equal(0.2f, branch.GroupAffinity, 4);
        Assert.False(branch.Then.ContainsKey("group_tension"));
        Assert.Equal(StoryletLocationType.RivalHangout, lib.GetById("raid").ResolveLocationType());
        Assert.Equal(StoryletLocationType.RequestLocation, lib.GetById("police_answer").ResolveLocationType());

        foreach (var bad in new[]
                 {
                     """{ "request_type": "x", "group_match": "friends" }""",
                     """{ "request_type": "x", "group_match": "type:" }"""
                 })
        {
            Assert.Throws<FormatException>(() => new StoryletLibrary().LoadFromString(
                $$"""[ { "id": "b", "roles": ["drifter"], "location": "current", "claim_trigger": {{bad}} } ]"""));
        }
        Assert.Throws<FormatException>(() => new StoryletLibrary().LoadFromString(
            """[ { "id": "b", "location": "current", "postconditions_if": [ { "condition": { "target_group": "enemy" }, "then": {} } ] } ]"""));
        Assert.Throws<FormatException>(() => new StoryletLibrary().LoadFromString(
            """[ { "id": "b", "location": "current", "postconditions_if": [ { "condition": {}, "then": { "group_tension": "lots" } } ] } ]"""));
    }


    [Fact]
    public void PoliceClaimAtOnce_CriminalsOnlyAfterAnHour_AndOnlyFromACriminalGroup()
    {
        var w = new World();
        var shopkeeper = w.Npc(1, "merchant", ShopId);
        var thug = w.Npc(2, "drifter", GangId);
        var loner = w.Npc(3, "drifter", -1);
        var cop = w.Npc(4, "authority", PatrolId);
        w.Refresh(T0);

        int first = w.Pool.EmitRequest(shopkeeper.NpcId, "protection", ShopHangout, 0.7f, T0.AddHours(6), "seek", T0);
        w.Rules.ClaimRequests(thug, T0.AddMinutes(30), 0);
        Assert.Null(w.Pool.Requests[first].ClaimerId);                   // too young for criminals
        w.Rules.ClaimRequests(loner, T0.AddMinutes(90), 0);
        Assert.Null(w.Pool.Requests[first].ClaimerId);                   // no criminal group
        w.Rules.ClaimRequests(cop, T0.AddMinutes(5), 0);
        Assert.Equal(cop.NpcId, w.Pool.Requests[first].ClaimerId);       // the police at once

        int second = w.Pool.EmitRequest(shopkeeper.NpcId, "protection", ShopHangout, 0.7f, T0.AddHours(6), "seek", T0);
        w.Rules.ClaimRequests(thug, T0.AddMinutes(61), 0);
        Assert.Equal(thug.NpcId, w.Pool.Requests[second].ClaimerId);     // nobody came: the gang does
    }


    [Fact]
    public void Other_AndRival_CompareTheClaimersGroupWithTheRequesters()
    {
        var w = new World();
        var claimant = w.Npc(1, "drifter", GangId);
        var sameGang = w.Npc(2, "drifter", GangId);
        var fromShop = w.Npc(3, "drifter", ShopId);
        w.Refresh(T0);

        int claim = w.Pool.EmitRequest(claimant.NpcId, "territory_claim", GangHangout, 0.8f, T0.AddDays(1), "claim", T0);
        w.Rules.ClaimRequests(sameGang, T0, 0);
        Assert.Null(w.Pool.Requests[claim].ClaimerId);                   // the claimant's own group
        w.Rules.ClaimRequests(fromShop, T0, 0);
        Assert.Equal(fromShop.NpcId, w.Pool.Requests[claim].ClaimerId);

        int grudge = w.Pool.EmitRequest(claimant.NpcId, "grudge", GangHangout, 0.8f, T0.AddDays(1), "g", T0);
        var another = w.Npc(5, "drifter", ShopId);
        w.Rules.ClaimRequests(another, T0, 0);
        Assert.Null(w.Pool.Requests[grudge].ClaimerId);                  // not rivals yet
        w.Social.Relations.Grow(GangId, ShopId, 0.6f, 0f, T0);
        w.Refresh(T0);
        w.Rules.ClaimRequests(another, T0, 0);
        Assert.Equal(another.NpcId, w.Pool.Requests[grudge].ClaimerId);
    }


    [Fact]
    public void AClaimGoesWhereTheRequestWasMade_AndOnlyThatInterruptCarriesIt()
    {
        var w = new World();
        var shopkeeper = w.Npc(1, "merchant", ShopId);
        var cop = w.Npc(4, "authority", PatrolId);
        w.Refresh(T0);
        w.Pool.EmitRequest(shopkeeper.NpcId, "protection", ShopHangout, 0.7f, T0.AddHours(6), "seek", T0);
        w.Rules.ClaimRequests(cop, T0, 0);
        Assert.Equal(ShopHangout, cop.ArcStack.PendingInterruptLocationId);

        var (next, _) = w.Rules.SelectNext(cop, "wander", T0.AddMinutes(1), 0);
        Assert.Equal("police_answer", next.Id);
        Assert.Equal(ShopHangout, cop.InterruptLocationId);
        Assert.Equal(ShopHangout, StoryletSelector.ResolveGroupLocation(StoryletLocationType.RequestLocation, cop, w.Groups));

        // The next, routine selection forgets it.
        w.Rules.SelectNext(cop, "police_answer", T0.AddMinutes(40), 0);
        Assert.Equal(-1, cop.InterruptLocationId);

        // An escalation replacing a pending claim does not inherit its place.
        cop.ArcStack.SetInterrupt("police_answer", InterruptScope.Nest, T0, ShopHangout);
        cop.ArcStack.SetInterrupt("wander", InterruptScope.Replace, T0);
        Assert.Equal(-1, cop.ArcStack.PendingInterruptLocationId);
    }


    [Fact]
    public void TheRivalsHangout_IsWhereARaidGoes_AndWithoutARivalThereIsNoRaid()
    {
        var w = new World();
        var thug = w.Npc(2, "drifter", GangId);
        w.Npc(1, "merchant", ShopId);
        w.Refresh(T0);
        Assert.NotEqual("raid", w.Rules.SelectNext(thug, "wander", T0, 0).Next.Id);

        w.Social.Relations.Grow(GangId, ShopId, 0.6f, 0f, T0);
        w.Refresh(T0);
        Assert.Equal("raid", w.Rules.SelectNext(thug, "wander", T0, 0).Next.Id);
        Assert.Equal(ShopHangout, StoryletSelector.ResolveGroupLocation(StoryletLocationType.RivalHangout, thug, w.Groups));
    }


    [Fact]
    public void ABranchForTheRival_ChangesTheRelation_AndOnlyMatchesTheRival()
    {
        var w = new World();
        var thug = w.Npc(2, "drifter", GangId);
        var shopkeeper = w.Npc(1, "merchant", ShopId);
        var cop = w.Npc(4, "authority", PatrolId);
        w.Social.Relations.Grow(GangId, ShopId, 0.6f, 0f, T0);
        w.Refresh(T0);
        thug.CurrentStorylet = "raid";

        w.Rules.ApplyEncounterConditionals(thug, cop, T0, 0);                // not the rival
        Assert.Equal(0.4f, cop.Properties["fear"], 4);
        Assert.Equal(0.6f, w.Social.Relations.Get(GangId, ShopId, T0).Tension, 4);

        w.Rules.ApplyEncounterConditionals(thug, shopkeeper, T0, 0);
        Assert.Equal(0.6f, shopkeeper.Properties["fear"], 4);
        Assert.Equal(0.7f, w.Social.Relations.Get(GangId, ShopId, T0).Tension, 4);

        // Peace talk: the branch lowers tension and raises affinity.
        shopkeeper.CurrentStorylet = "talk_peace";
        thug.CurrentStorylet = "wander";
        w.Rules.ApplyEncounterConditionals(shopkeeper, thug, T0, 0);
        var (tension, affinity) = w.Social.Relations.Get(GangId, ShopId, T0);
        Assert.Equal(0.4f, tension, 4);
        Assert.Equal(0.2f, affinity, 4);
    }


    [Fact]
    public void TheShippedGroupStorylets_Load()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "models", "tale"))) dir = Path.GetDirectoryName(dir);
        var library = new StoryletLibrary();
        library.LoadFromDirectory(Path.Combine(dir!, "models", "tale"));
        foreach (var id in new[] { "raid_rival", "seek_protection", "answer_protection", "offer_protection",
                                   "contest_territory", "leave_group_at_war", "make_peace" })
            Assert.NotNull(library.GetById(id));
        Assert.True(library.GetById("defend_territory").GroupHasRival);
        Assert.Equal("type:criminal", library.GetById("offer_protection").ClaimTrigger.GroupMatch);
    }
}
