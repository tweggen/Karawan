using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale.bake;

/**
 * TALE S4-d: the bake's groups come from the DES's reconciled table (authored ones too) and carry
 * the relations between them into the game, so a freshly populated cluster starts with its
 * rivalries in place (docs/tale/plans/proposed/TALE-S4-GROUPS-WITH-AIMS.md §2.5).
 */
public class BakedGroupRelationsTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public BakedGroupRelationsTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;

    private const int Cluster = 4;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private static ScenarioNpc ScenarioNpc(int rank, int groupRank) => new()
    {
        Rank = rank, Role = "worker", GroupRank = groupRank,
        Properties = new() { ["wealth"] = 0.5f, ["morality"] = 0.5f }
    };

    /* Ranks 0-2 in group 0, 3-5 in group 1 (authored), rank 6 alone in group 2. */
    private static Scenario TwoRivals() => new()
    {
        Category = "test", NpcCount = 7,
        Npcs = Enumerable.Range(0, 7).Select(r => ScenarioNpc(r, r < 3 ? 0 : r < 6 ? 1 : 2)).ToList(),
        Groups = new()
        {
            new ScenarioGroup { Rank = 0, Type = "criminal", MemberRanks = new() { 0, 1, 2 } },
            new ScenarioGroup { Rank = 1, Type = "social", MemberRanks = new() { 3, 4, 5 }, Authored = true },
            new ScenarioGroup { Rank = 2, Type = "social", MemberRanks = new() { 6 } }
        },
        GroupRelations = new()
        {
            new ScenarioGroupRelation { RankA = 0, RankB = 1, Tension = 0.7f, Affinity = 0.1f },
            new ScenarioGroupRelation { RankA = 1, RankB = 2, Tension = 0.4f, Affinity = 0f }
        }
    };

    private static List<NpcSchedule> RealNpcs() => Enumerable.Range(0, 7).Select(i => new NpcSchedule
    {
        NpcId = NpcSchedule.MakeNpcId(Cluster, i), NpcIndex = i, ClusterIndex = Cluster, Seed = i, Role = "worker",
        HomeLocationId = 1, WorkplaceLocationId = 1, CurrentLocationId = 1,
        HomePosition = new Vector3(10, 0, 10), CurrentWorldPosition = new Vector3(10, 0, 10),
        Properties = new(), Trust = new()
    }).ToList();


    [Fact]
    public void GroupRelations_AndAuthored_SurviveTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "s4d-" + Guid.NewGuid().ToString("N"));
        try
        {
            ScenarioExporter.WriteToFile(TwoRivals(), path);
            using var stream = File.OpenRead(path);
            var back = ScenarioExporter.ReadFromStream(stream);
            Assert.Equal(2, back.GroupRelations.Count);
            Assert.Equal(0.7f, back.GroupRelations[0].Tension, 4);
            Assert.True(back.Groups[1].Authored);
            Assert.False(back.Groups[0].Authored);
        }
        finally
        {
            File.Delete(path);
        }
    }


    [Fact]
    public void TheApplicator_CarriesRelations_OnlyBetweenGroupsThatSurvive()
    {
        var result = new ScenarioApplicator().Apply(TwoRivals(), RealNpcs());
        Assert.Equal(new[] { 0, 1 }, result.Groups.Select(g => g.GroupRank).OrderBy(r => r));   // group 2 has one member
        var lower = result.Groups.Single(g => g.GroupRank == 0);
        Assert.Equal((1, 0.7f, 0.1f), lower.Relations.Single());
        Assert.Empty(result.Groups.Single(g => g.GroupRank == 1).Relations);     // 1-2: group 2 is gone
        Assert.True(result.Groups.Single(g => g.GroupRank == 1).Authored);
    }


    private const string StoryletsJson = """
    [
      { "id": "idle_test", "roles": ["worker"], "duration_minutes": 30, "location": "current" },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current" }
    ]
    """;


    [Fact]
    public void AFreshlyPopulatedCluster_StartsWithTheBakesRivalries()
    {
        var dir = Path.Combine(Path.GetTempPath(), "s4d-lib-" + Guid.NewGuid().ToString("N"));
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
        model.BuildIndex();

        var scenario = TwoRivals();
        tm.PopulateClusterWith(Cluster, model, T0, _ => RealNpcs(), npcs => new ScenarioApplicator().Apply(scenario, npcs).Groups);

        var social = tm.GetSocialState(Cluster);
        Assert.Equal(0.7f, social.Relations.Get(0, 1, T0).Tension, 4);
        Assert.True(social.Groups[1].Authored);
        var gang = tm.GroupView.Get(Cluster, 0);
        Assert.True(gang.HasRival);
        Assert.Equal(1, gang.TopRivalId);
    }


    /**
     * The plan's S4-d measurement (Perf, reads the baked files - build nogame first): what each
     * shipped scenario carries, and a freshly populated Ufyo with the first medium one.
     */
    [Fact]
    [Trait("Category", "Perf")]
    public void MeasureTheShippedBakesRivalries()
    {
        string generated = Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), "..", "nogame", "generated"));
        Scenario medium = null;
        foreach (var file in Directory.GetFiles(generated, "sc-*").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            var sc = ScenarioExporter.ReadFromStream(stream);
            int rivals = sc.GroupRelations.Count(r => r.Tension >= GroupAggregate.RivalTension);
            _out.WriteLine($"{sc.Category}/{sc.Index} v{sc.Version}: {sc.NpcCount} NPCs, {sc.Groups.Count} groups " +
                           $"({sc.Groups.Count(g => g.Authored)} authored, {string.Join(", ", sc.Groups.GroupBy(g => g.Type).Select(g => $"{g.Key} {g.Count()}"))}), " +
                           $"{sc.GroupRelations.Count} relations, {rivals} rival");
            if (medium == null && sc.Category == "medium") medium = sc;
        }
        Assert.NotNull(medium);

        var (cd, model, generate) = global::JoyceCode.Tests.engine.tale.LiveSocialPerfTests._ufyo();
        var tm = global::JoyceCode.Tests.engine.tale.ShippedInteractions.Manager();
        tm.Initialize(global::JoyceCode.Tests.engine.tale.LiveSocialPerfTests._shipped());
        var t0 = new DateTime(2000, 1, 2, 12, 0, 0);
        tm.PopulateClusterWith(cd.Index, model, t0, _ => generate(), npcs => new ScenarioApplicator().Apply(medium, npcs).Groups);
        var social = tm.GetSocialState(cd.Index);
        var pairs = social.Relations.Pairs();
        int fresh = pairs.Count(p => social.Relations.Get(p.GroupA, p.GroupB, t0).Tension >= GroupAggregate.RivalTension);
        _out.WriteLine($"Ufyo populated with medium/{medium.Index}: {social.Groups.Count} groups, {pairs.Count} relations, {fresh} rival pairs");
        Assert.True(fresh >= 1, "a freshly populated Ufyo starts without a single rivalry");
    }
}
