using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using engine.tale.bake;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S4 acceptance (S4-e), through the live game's own path: two baked groups with their own
 * hangouts; members of one meet the other at its hangout and it goes badly (OnLiveEncounter,
 * TickLiveSocial); tension rises to a rivalry; the aggregates name each other as rivals; a member
 * would warn the player; the player known to both sides counts two rival groups (entangled's
 * enter count); and the shipped raid storylet's group gate holds for the poorer gang.
 */
public class LiveRivalryAcceptanceTests
{
    private const int Cluster = 4;
    private const int GangHangout = 5, ShopHangout = 6;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private static int Id(int i) => NpcSchedule.MakeNpcId(Cluster, i);

    private static List<NpcSchedule> Npcs() => Enumerable.Range(0, 6).Select(i => new NpcSchedule
    {
        NpcId = Id(i), NpcIndex = i, ClusterIndex = Cluster, Seed = i, Role = i < 3 ? "drifter" : "merchant",
        HomeLocationId = 1, WorkplaceLocationId = 1, CurrentLocationId = 1,
        SocialVenueIds = new List<int> { i < 3 ? GangHangout : ShopHangout },
        HomePosition = new Vector3(10, 0, 10), CurrentWorldPosition = new Vector3(10, 0, 10),
        Properties = new() { ["wealth"] = i < 3 ? 0.2f : 0.7f, ["morality"] = 0.5f }, Trust = new()
    }).ToList();

    private static Scenario TwoGroups() => new()
    {
        Category = "test", NpcCount = 6,
        Npcs = Enumerable.Range(0, 6).Select(r => new ScenarioNpc
        {
            Rank = r, Role = r < 3 ? "drifter" : "merchant", GroupRank = r < 3 ? 0 : 1,
            Properties = new() { ["wealth"] = r < 3 ? 0.2f : 0.7f }
        }).ToList(),
        Groups = new()
        {
            new ScenarioGroup { Rank = 0, Type = "criminal", MemberRanks = new() { 0, 1, 2 } },
            new ScenarioGroup { Rank = 1, Type = "trade", MemberRanks = new() { 3, 4, 5 } }
        }
    };

    private const string StoryletsJson = """
    [
      { "id": "idle_test", "roles": ["drifter", "merchant"], "duration_minutes": 30, "location": "current" },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current" }
    ]
    """;


    [Fact]
    public void HostileMeetingsAtAHangout_MakeRivals_ThatThePlayerCanBeEntangledIn()
    {
        var dir = Path.Combine(Path.GetTempPath(), "s4e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var library = new StoryletLibrary();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.json"), StoryletsJson);
            library.LoadFromDirectory(dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        var tm = new TaleManager();
        tm.Initialize(library);
        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = new Vector3(10, 0, 10) });
        model.Locations.Add(new Location { Id = GangHangout, Type = "social_venue", Position = new Vector3(40, 0, 10) });
        model.Locations.Add(new Location { Id = ShopHangout, Type = "social_venue", Position = new Vector3(80, 0, 10) });
        model.BuildIndex();
        var scenario = TwoGroups();
        tm.PopulateClusterWith(Cluster, model, T0, _ => Npcs(), npcs => new ScenarioApplicator().Apply(scenario, npcs).Groups);

        var npcs = tm.GetNpcsInCluster(Cluster).ToDictionary(n => n.NpcIndex);
        Assert.Equal(GangHangout, tm.GetGroupHangout(Cluster, 0));
        Assert.Equal(ShopHangout, tm.GetGroupHangout(Cluster, 1));

        // The gang comes to the traders' hangout; it goes badly, twice; and once in a street nearby.
        var rob = new GroupRelationRules.EncounterContext(ShopHangout, "rob", -0.3f);
        tm.OnLiveEncounter(Cluster, npcs[0], npcs[3], T0.AddMinutes(10), rob);
        tm.OnLiveEncounter(Cluster, npcs[1], npcs[4], T0.AddMinutes(20), rob);
        tm.OnLiveEncounter(Cluster, npcs[2], npcs[5], T0.AddMinutes(30), new GroupRelationRules.EncounterContext(1, "rob", -0.3f));
        tm.TickLiveSocial(T0.AddMinutes(30));

        float tension = tm.GetSocialState(Cluster).Relations.Get(0, 1, T0.AddMinutes(30)).Tension;
        Assert.True(tension >= GroupAggregate.RivalTension, $"tension {tension}: two robberies at the hangout make rivals");
        Assert.True(tension < 0.65f, $"tension {tension}: the street robbery was not on contested ground");

        tm.RefreshGroupAggregates(Cluster);
        Assert.Equal(1, tm.GroupView.Get(Cluster, 0)!.TopRivalId);
        Assert.Equal(0, tm.GroupView.Get(Cluster, 1)!.TopRivalId);

        // The shipped raid storylet's group gate holds for the poorer gang.
        var shipped = LiveSocialPerfTests._shipped();
        Assert.True(StoryletSelector.PassesGroupPreconditions(shipped.GetById("raid_rival"), npcs[0], tm.GroupView));
        Assert.Equal(ShopHangout, StoryletSelector.ResolveGroupLocation(StoryletLocationType.RivalHangout, npcs[0], tm.GroupView));

        // The player, known to both sides, stands in two rival groups.
        foreach (var n in npcs.Values) tm.ApplyPlayerTrust(n, 0.4f, T0.AddMinutes(40));
        var reading = tm.GetPlayerStanding(Cluster, T0.AddMinutes(40));
        Assert.Equal(2, reading.Inputs.RivalGroups);
    }
}
