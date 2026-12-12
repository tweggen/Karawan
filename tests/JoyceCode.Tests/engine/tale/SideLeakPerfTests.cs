using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using engine.tale.bake;
using JoyceCode.Tests.engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-563 (TALE S5-e1b, plan §11.5, §11.8), a measurement, not a gate (CI excludes Category=Perf):
 * how often the player's deed for a group at war leaks to its rival within LeakDays, live in Ufyo
 * (4095 NPCs, the baked medium scenario, the shipped storylets) - the target is about half.
 *
 * One member of every group at war holds a secret from the start (the bake has no player facts, so
 * the test stamps them), and the live game runs for seven days as GossipReachPerfTests runs it. A
 * leak is a meeting of any member of the holder's group with a member of a group at war with it,
 * times the chance. With the chance at 1 the run counts the groups that meet at all.
 */
public class SideLeakPerfTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public SideLeakPerfTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;

    private static readonly DateTime T0 = new(2000, 1, 2, 8, 0, 0);


    [Theory]
    [Trait("Category", "Perf")]
    [InlineData(1.0f)]
    [InlineData(0.5f)]
    [InlineData(0.3f)]
    public void SecretsOfGroupsAtWar_LeakWithinSevenDays(float chance)
    {
        var (cd, model, generate) = LiveSocialPerfTests._ufyo();
        var tm = ShippedInteractions.Manager();
        tm.Initialize(LiveSocialPerfTests._shipped());
        tm.LeakChance = chance;
        var scenario = GossipReachPerfTestsAccess.MediumScenario();
        tm.PopulateClusterWith(cd.Index, model, T0, _ => generate(),
            npcs => new ScenarioApplicator().Apply(scenario, npcs).Groups);
        var npcs = tm.GetNpcsInCluster(cd.Index);

        var atWar = npcs.Where(n => n.GroupId >= 0).Select(n => n.GroupId).Distinct()
            .Where(g => tm.GetRival(cd.Index, g, T0) >= 0).ToHashSet();
        // One deed per group at war, by its lowest-id member: the group holds the secret (§11.5).
        var holders = atWar.Select(g => npcs.Where(n => n.GroupId == g).OrderBy(n => n.NpcId).First()).ToList();
        foreach (var h in holders) tm.StampPlayerFact(h, SideRules.FactSidedDay, RacketRules.DayOf(T0));
        _out.WriteLine($"chance {chance:F2}: {atWar.Count} groups at war, {holders.Count} secret holders " +
                       $"of {npcs.Count} NPCs (scenario {scenario.Category}/{scenario.Index})");
        Assert.NotEmpty(holders);

        var leakedAt = new Dictionary<int, DateTime>();
        DateTime clock = T0;
        tm.SideFoundOut += (asker, _, _) => leakedAt.TryAdd(asker, clock);

        var evolver = new RuntimeSocialEvolver();
        evolver.TickEncounters(cd.Index, npcs, model, T0);
        DateTime lastSocial = T0;
        for (var now = T0.AddMinutes(1); now <= T0.AddDays(SideRules.LeakDays); now = now.AddMinutes(1))
        {
            clock = now;
            tm.AdvanceAbstractSchedules(now, int.MaxValue, int.MaxValue);
            if ((now - lastSocial).TotalMinutes >= 10)
            {
                lastSocial = now;
                tm.CatchUpCluster(cd.Index, now);
                evolver.TickEncounters(cd.Index, tm.GetNpcsInCluster(cd.Index), model, now,
                    (a, b, t, ctx) => tm.OnLiveEncounter(cd.Index, a, b, t, ctx));
            }
            tm.TickLiveSocial(now, int.MaxValue);

            if (now.Minute == 0 && now.Hour == T0.Hour && now > T0)
            {
                int stillAtWar = atWar.Count(g => tm.GetRival(cd.Index, g, now) >= 0);
                _out.WriteLine($"  day {(now - T0).TotalDays:F0}: found out {leakedAt.Count}/{holders.Count} deeds " +
                               $"({100.0 * leakedAt.Count / holders.Count:F0} %); groups still at war {stillAtWar}/{atWar.Count}");
            }
        }
    }
}


/** GossipReachPerfTests' scenario reader, shared. */
internal static class GossipReachPerfTestsAccess
{
    public static Scenario MediumScenario()
    {
        string generated = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            global::engine.GameRoot.PathTo("JoyceCode"), "..", "nogame", "generated"));
        foreach (var file in System.IO.Directory.GetFiles(generated, "sc-*").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var stream = System.IO.File.OpenRead(file);
            var scenario = ScenarioExporter.ReadFromStream(stream);
            if (scenario?.Category == "medium") return scenario;
        }
        throw new InvalidOperationException("no baked medium scenario: build nogame first");
    }
}
