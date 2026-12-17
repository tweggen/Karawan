using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using engine.tale.bake;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-595: the live re-detect finds the bake's groups. Detection runs in social-order space
 * (the NPC's bake rank) with the pair's meetings as the tie-break, so the live game - other ids,
 * trust saturated at 1.0 - draws the same communities from the same trust the bake did. Before,
 * the start city's gangs were redrawn at the first re-detect, before any live encounter.
 */
public class GroupDetectionParityTests
{
    /*
     * A saturated graph as a long bake leaves it: most ties at 1.0, so the top-K ranking and
     * label propagation decide by their tie-breaks. Ranks 0..n-1; meetings vary per pair.
     */
    private static (List<(int a, int b, float trust, int meetings)> ties, int n) SaturatedGraph(int seed)
    {
        const int n = 60;
        var rng = new Random(seed);
        var ties = new List<(int, int, float, int)>();
        for (int a = 0; a < n; a++)
        for (int b = a + 1; b < n; b++)
        {
            bool sameCircle = a / 12 == b / 12;
            if (rng.NextDouble() < (sameCircle ? 0.8 : 0.25))
                ties.Add((a, b, rng.NextDouble() < 0.85 ? 1f : 0.7f, rng.Next(1, 40) + (sameCircle ? 20 : 0)));
        }
        return (ties, n);
    }


    /** The graph as schedules with ids idOf(rank); social order = rank unless withoutOrder. */
    private static Dictionary<int, NpcSchedule> Schedules(
        (List<(int a, int b, float trust, int meetings)> ties, int n) g, Func<int, int> idOf, bool withOrder)
    {
        var npcs = new Dictionary<int, NpcSchedule>();
        for (int r = 0; r < g.n; r++)
        {
            npcs[idOf(r)] = new NpcSchedule
            {
                NpcId = idOf(r), Role = "drifter", SocialOrder = withOrder ? r : -1,
                Properties = new Dictionary<string, float>(), Trust = new(), Meetings = new()
            };
        }
        foreach (var (a, b, trust, meetings) in g.ties)
        {
            npcs[idOf(a)].Trust[idOf(b)] = trust;
            npcs[idOf(b)].Trust[idOf(a)] = trust;
            npcs[idOf(a)].Meetings![idOf(b)] = meetings;
            npcs[idOf(b)].Meetings![idOf(a)] = meetings;
        }
        return npcs;
    }


    /** The communities as sorted rank lists, sorted. */
    private static List<string> CommunitiesInRanks(GroupDetectionResult det, Func<int, int> rankOf) =>
        det.Groups.Select(g => string.Join(",", g.MemberIds.Select(rankOf).OrderBy(r => r)))
            .OrderBy(s => s, StringComparer.Ordinal).ToList();


    private static readonly Func<int, int> RankIds = r => r + 4096;              // the bake's: (cluster << 12) | i
    private static readonly Func<int, int> CityIds = r => (int)((r * 37L + 11) % 61) + 8192; // another order
    private static int RankOfCity(int id) => Enumerable.Range(0, 60).First(r => CityIds(r) == id);


    [Fact]
    public void WithASocialOrder_DetectionFindsTheSameCommunitiesWhateverTheIds()
    {
        var g = SaturatedGraph(5);
        var bakeNpcs = Schedules(g, RankIds, withOrder: true);
        var cityNpcs = Schedules(g, CityIds, withOrder: true);

        var bake = new CommunityDetector().DetectFromSchedules(bakeNpcs, RuntimeSocialEvolver.MeetingsOf(bakeNpcs));
        var city = new CommunityDetector().DetectFromSchedules(cityNpcs, RuntimeSocialEvolver.MeetingsOf(cityNpcs));

        Assert.True(bake.Groups.Count >= 2);
        Assert.Equal(CommunitiesInRanks(bake, id => id - 4096), CommunitiesInRanks(city, RankOfCity));
    }


    [Fact]
    public void WithoutASocialOrder_TheIdsDecide_WhichIsWhatTheBakeAndTheCityDisagreedOn()
    {
        // Guards the test above: on this graph the numbering does change the communities.
        var g = SaturatedGraph(5);
        var bakeNpcs = Schedules(g, RankIds, withOrder: false);
        var cityNpcs = Schedules(g, CityIds, withOrder: false);

        var bake = new CommunityDetector().DetectFromSchedules(bakeNpcs, RuntimeSocialEvolver.MeetingsOf(bakeNpcs));
        var city = new CommunityDetector().DetectFromSchedules(cityNpcs, RuntimeSocialEvolver.MeetingsOf(cityNpcs));

        Assert.NotEqual(CommunitiesInRanks(bake, id => id - 4096), CommunitiesInRanks(city, RankOfCity));
    }


    [Fact]
    public void DetectionKeepsTheNpcIds_AndSetsTheirGroup()
    {
        var g = SaturatedGraph(5);
        var npcs = Schedules(g, CityIds, withOrder: true);
        var det = new CommunityDetector().DetectFromSchedules(npcs, RuntimeSocialEvolver.MeetingsOf(npcs));
        foreach (var group in det.Groups)
        foreach (int id in group.MemberIds)
        {
            Assert.True(npcs.ContainsKey(id));
            Assert.Equal(group.GroupId, npcs[id].GroupId);
        }
    }


    [Fact]
    public void AShareOfNpcsWithoutASocialOrder_DetectsByNpcIdAsBefore()
    {
        var g = SaturatedGraph(5);
        var mixed = Schedules(g, CityIds, withOrder: true);
        mixed[CityIds(0)].SocialOrder = -1;
        var plain = Schedules(g, CityIds, withOrder: false);

        var a = new CommunityDetector().DetectFromSchedules(mixed, RuntimeSocialEvolver.MeetingsOf(mixed));
        var b = new CommunityDetector().DetectFromSchedules(plain, RuntimeSocialEvolver.MeetingsOf(plain));
        Assert.Equal(CommunitiesInRanks(b, RankOfCity), CommunitiesInRanks(a, RankOfCity));
    }


    private static NpcSchedule Real(int id, string role) => new()
    {
        NpcId = id, Role = role, Trust = new(),
        Properties = new Dictionary<string, float> { ["wealth"] = 0.5f, ["morality"] = 0.5f }
    };


    [Fact]
    public void TheApplicator_GivesMatchedNpcsTheirRank_TheOthersComeAfter_AndTheMeetingsCarryOver()
    {
        var scenario = new Scenario
        {
            NpcCount = 3,
            Npcs =
            {
                new ScenarioNpc { Rank = 0, Role = "worker", Properties = { ["wealth"] = 0.9f } },
                new ScenarioNpc { Rank = 1, Role = "worker", Properties = { ["wealth"] = 0.1f } },
                new ScenarioNpc { Rank = 2, Role = "drifter" }
            },
            Relationships =
            {
                new ScenarioRelationship { FromRank = 0, ToRank = 2, TrustAtoB = 1f, TrustBtoA = 1f, InteractionCount = 17 }
            }
        };
        var real = new List<NpcSchedule> { Real(40, "worker"), Real(7, "drifter"), Real(12, "worker"), Real(3, "worker") };

        new ScenarioApplicator().Apply(scenario, real);

        var byId = real.ToDictionary(n => n.NpcId);
        var ranks = real.Where(n => n.SocialOrder < 3).Select(n => n.SocialOrder).OrderBy(o => o);
        Assert.Equal(new[] { 0, 1, 2 }, ranks);
        Assert.Equal(2, byId[7].SocialOrder);                     // the only drifter
        Assert.Equal(3, real.Single(n => n.SocialOrder >= 3).SocialOrder);   // the unmatched worker
        Assert.Equal(real.Count, real.Select(n => n.SocialOrder).Distinct().Count());

        int rank0 = real.Single(n => n.SocialOrder == 0).NpcId;
        Assert.Equal(17, byId[rank0].Meetings![7]);
        Assert.Equal(17, byId[7].Meetings![rank0]);
    }


    [Fact]
    public void Meetings_SurviveASnapshotAndASave_AndAnOldSaveKeepsTheBakes()
    {
        var social = new ClusterSocialState { ClusterIndex = 1 };
        var npc = Real(5, "worker");
        npc.Meetings = new Dictionary<int, int> { [6] = 3, [9] = 12 };
        social.SnapshotNpc(npc);

        var loaded = ClusterSocialState.FromJson(social.ToJson());
        var fresh = Real(5, "worker");
        Assert.True(loaded.RestoreNpc(fresh));
        Assert.Equal(new Dictionary<int, int> { [6] = 3, [9] = 12 }, fresh.Meetings);

        // A snapshot from before KAR-595 has no meetings: the bake's, applied before, stand.
        var old = new ClusterSocialState { ClusterIndex = 1 };
        old.Snapshots[5] = new NpcSocialSnapshot();
        var baked = Real(5, "worker");
        baked.Meetings = new Dictionary<int, int> { [6] = 40 };
        Assert.True(old.RestoreNpc(baked));
        Assert.Equal(40, baked.Meetings[6]);
    }
}
