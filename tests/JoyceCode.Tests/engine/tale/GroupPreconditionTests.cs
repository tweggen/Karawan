using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S4-a: a group's aggregate read from its members, and the group.* storylet preconditions
 * that test it (docs/tale/plans/proposed/TALE-S4-GROUPS-WITH-AIMS.md §2.1, §2.2, D6).
 */
public class GroupPreconditionTests
{
    private const int Cluster = 3;
    private static readonly DateTime Noon = new(2026, 1, 1, 12, 0, 0);

    private const string Json = """
    [
      { "id": "wander", "roles": ["drifter", "merchant"], "weight": 0.0001, "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": ["drifter", "merchant"], "weight": 0.0001, "duration_minutes": 30, "location": "home",
        "preconditions": { "fatigue": { "min": 2.0 } } },
      { "id": "poor_gang_plans", "roles": ["drifter"], "weight": 1000, "duration_minutes": 30, "location": "current",
        "preconditions": { "group.type": "criminal", "group.wealth_mean": { "max": 0.3 }, "group.size": { "min": 3 } } },
      { "id": "frightened_traders", "roles": ["merchant"], "weight": 1000, "duration_minutes": 30, "location": "current",
        "preconditions": { "group.fear_mean": { "min": 0.5 } } },
      { "id": "at_war", "roles": ["drifter"], "weight": 1000, "duration_minutes": 30, "location": "current",
        "preconditions": { "group.has_rival": {} } }
    ]
    """;

    private static StoryletLibrary Library()
    {
        // LoadFromDirectory builds the role index; LoadFromString alone does not.
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "s4a-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "test.json"), Json);
            var library = new StoryletLibrary();
            library.LoadFromDirectory(dir);
            return library;
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }


    private static NpcSchedule Npc(int id, string role, int groupId, float wealth, float fear = 0f)
    {
        var npc = new NpcSchedule
        {
            NpcId = id, Role = role, GroupId = groupId, ClusterIndex = Cluster, Seed = id * 31,
            Properties = new Dictionary<string, float> { ["wealth"] = wealth, ["fear"] = fear, ["fatigue"] = 0f },
            Trust = new Dictionary<int, float>()
        };
        return npc;
    }


    private sealed class View : IGroupView
    {
        public readonly Dictionary<int, GroupAggregate> Groups;
        public View(Dictionary<int, GroupAggregate> groups) => Groups = groups;
        public GroupAggregate? Get(int clusterIndex, int groupId) =>
            clusterIndex == Cluster ? Groups.GetValueOrDefault(groupId) : null;
    }


    private static (View View, List<NpcSchedule> Npcs) PoorGang(float wealth = 0.2f)
    {
        var npcs = new List<NpcSchedule>
        {
            Npc(1, "drifter", 7, wealth), Npc(2, "drifter", 7, wealth), Npc(3, "drifter", 7, wealth),
            Npc(4, "merchant", 9, 0.8f, fear: 0.7f), Npc(5, "merchant", 9, 0.8f, fear: 0.5f),
            Npc(6, "drifter", -1, 0.1f)
        };
        var groups = GroupAggregates.Compute(Cluster, npcs, id => id == 7 ? "criminal" : "trade");
        return (new View(groups), npcs);
    }


    private static string Pick(NpcSchedule npc, IGroupView? view) =>
        new StoryletSelector(Library()).SelectNext(npc, Noon, view).Id;


    [Fact]
    public void Aggregates_AreTheMeansOfTheMembers_ByGroupId()
    {
        var (view, _) = PoorGang();
        var gang = view.Groups[7];
        Assert.Equal(3, gang.Size);
        Assert.Equal("criminal", gang.Type);
        Assert.Equal(0.2f, gang.WealthMean, 4);
        Assert.Equal(Cluster, gang.ClusterIndex);

        var traders = view.Groups[9];
        Assert.Equal(2, traders.Size);
        Assert.Equal(0.6f, traders.FearMean, 4);
        Assert.Equal(1f, traders.TraderRatio, 4);

        Assert.False(view.Groups.ContainsKey(-1));   // the ungrouped NPC is nobody's member
        Assert.Equal(0f, gang.TensionMax);           // relations come with S4-b
        Assert.False(gang.HasRival);
    }


    [Fact]
    public void Aggregates_UseClassificationDefaults_ForMissingProperties()
    {
        var bare = new NpcSchedule { NpcId = 1, Role = "worker", GroupId = 2, Properties = new(), Trust = new() };
        var a = GroupAggregates.Compute(0, new[] { bare }, _ => null)[2];
        Assert.Equal(0.5f, a.WealthMean);
        Assert.Equal(0.7f, a.MoralityMean);
        Assert.Equal(0f, a.AngerMean);
        Assert.Equal(0.5f, a.ReputationMean);
    }


    [Fact]
    public void Of_SkipsMembersItCannotFind_AsClassificationDid()
    {
        var npcs = new Dictionary<int, NpcSchedule> { [1] = Npc(1, "drifter", 7, 0.2f) };
        var a = GroupAggregates.Of(new[] { 1, 99 }, npcs);
        Assert.Equal(1, a.Size);
        Assert.Equal(0.2f, a.WealthMean, 4);
    }


    [Fact]
    public void GroupGates_PassWhenTheGroupMatches()
    {
        var (view, npcs) = PoorGang();
        Assert.Equal("poor_gang_plans", Pick(npcs[0], view));
        Assert.Equal("frightened_traders", Pick(npcs[3], view));
    }


    [Fact]
    public void GroupGates_FailOnEachMismatch()
    {
        // Too rich.
        var (rich, richNpcs) = PoorGang(wealth: 0.5f);
        Assert.NotEqual("poor_gang_plans", Pick(richNpcs[0], rich));

        // Wrong type.
        var (view, npcs) = PoorGang();
        view.Groups[7].Type = "social";
        Assert.NotEqual("poor_gang_plans", Pick(npcs[0], view));

        // Too small.
        var (small, smallNpcs) = PoorGang();
        small.Groups[7].Size = 2;
        Assert.NotEqual("poor_gang_plans", Pick(smallNpcs[0], small));

        // Calm traders.
        var (calm, calmNpcs) = PoorGang();
        calm.Groups[9].FearMean = 0.4f;
        Assert.NotEqual("frightened_traders", Pick(calmNpcs[3], calm));
    }


    [Fact]
    public void HasRival_FollowsTheGroupsHighestTension()
    {
        var (view, npcs) = PoorGang();
        view.Groups[7].WealthMean = 0.9f;   // keep poor_gang_plans out of the way
        Assert.NotEqual("at_war", Pick(npcs[0], view));
        view.Groups[7].TensionMax = GroupAggregate.RivalTension;
        Assert.Equal("at_war", Pick(npcs[0], view));
    }


    [Fact]
    public void WithoutAGroup_OrAView_OrAKnownGroup_EveryGroupGateFails()
    {
        var (view, npcs) = PoorGang();
        Assert.Equal("wander", Pick(npcs[5], view));      // ungrouped
        Assert.Equal("wander", Pick(npcs[0], null));      // no view
        npcs[0].ClusterIndex = Cluster + 1;               // a cluster the view does not know
        Assert.Equal("wander", Pick(npcs[0], view));
    }


    [Fact]
    public void TheRules_PassTheirViewToTheSelector()
    {
        var (view, npcs) = PoorGang();
        var library = Library();
        var rules = new TaleSocialRules(library, new StoryletSelector(library), new InteractionPool(),
            new NullEventLogger(), null) { Groups = view };
        Assert.Equal("poor_gang_plans", rules.SelectNext(npcs[0], "wander", Noon, 0).Next.Id);
        rules.Groups = null;
        Assert.Equal("wander", rules.SelectNext(npcs[0], "wander", Noon, 0).Next.Id);
    }


    [Fact]
    public void ExistingPreconditions_ParseAsBefore_GroupKeysApart()
    {
        var def = Library().All.First(d => d.Id == "poor_gang_plans");
        Assert.Empty(def.PropertyPreconditions);
        Assert.Equal("criminal", def.GroupType);
        Assert.Equal(new[] { "group.size", "group.wealth_mean" }, def.GroupPreconditions!.Keys.OrderBy(k => k));
        Assert.True(def.HasGroupGates);
        Assert.False(Library().All.First(d => d.Id == "wander").HasGroupGates);
    }


    [Theory]
    [InlineData("""{ "group.wealth": { "max": 0.3 } }""", "unknown group precondition")]
    [InlineData("""{ "group.type": { "is": "criminal" } }""", "must be a string")]
    [InlineData("""{ "group.size": 3 }""", "must be an object")]
    [InlineData("""{ "tags": ["evidence_found"] }""", "must be an object")]
    [InlineData("""{ "hunger": 0.5 }""", "must be an object")]
    public void MalformedPreconditions_AreLoadErrors(string preconditions, string message)
    {
        var library = new StoryletLibrary();
        var e = Assert.Throws<FormatException>(() => library.LoadFromString(
            $$"""[ { "id": "bad", "roles": ["drifter"], "location": "current", "preconditions": {{preconditions}} } ]"""));
        Assert.Contains(message, e.Message);
        Assert.Contains("'bad'", e.Message);
    }


    [Fact]
    public void AnUnknownLocation_IsALoadError()
    {
        var library = new StoryletLibrary();
        var e = Assert.Throws<FormatException>(() => library.LoadFromString(
            """[ { "id": "lost", "roles": ["drifter"], "location": "rival_hangout" } ]"""));
        Assert.Contains("unknown location 'rival_hangout'", e.Message);
    }


    [Fact]
    public void EveryShippedStorylet_LoadsUnderTheStricterParser()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "models", "tale")))
            dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var library = new StoryletLibrary();
        library.LoadFromDirectory(System.IO.Path.Combine(dir, "models", "tale"));
        Assert.True(library.All.Count > 50, $"only {library.All.Count} storylets");
        Assert.DoesNotContain(library.All, d => d.Id == "prepare_arrest" && d.PropertyPreconditions.Count > 0);
    }
}
