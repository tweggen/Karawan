using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale.bake;

/**
 * KAR-549: every baked scenario ends with a criminal group (owner, 2026-12-07), so every city
 * has a gang - and the racket. A run that ends without one is repeated with the next
 * simulation seed; the scenario keeps its requested seed as its identity.
 */
public class ScenarioGangTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public ScenarioGangTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;


    private static Scenario With(params string[] types) => new()
    {
        Groups = types.Select((t, i) => new ScenarioGroup { Rank = i, Type = t }).ToList()
    };


    [Fact]
    public void HasGang_IsTrueOnlyWithACriminalGroup()
    {
        Assert.True(ScenarioCompiler.HasGang(With("social", "criminal")));
        Assert.False(ScenarioCompiler.HasGang(With("social", "trade", "patrol_unit")));
        Assert.False(ScenarioCompiler.HasGang(With()));
        Assert.False(ScenarioCompiler.HasGang(null));
    }


    [Fact]
    public void RetrySeeds_StartAtTheRequestedSeed_AndNeverHitAnotherVariant()
    {
        Assert.Equal(20000, ScenarioCompiler.SimulationSeedOf(20000, 0));

        // The shipped categories' variants: base seeds 10000/20000/30000, a few dozen at most.
        var variants = new HashSet<int>();
        foreach (int b in new[] { 10000, 20000, 30000 })
            for (int i = 0; i < 50; i++) variants.Add(b + i);

        foreach (int seed in variants)
            for (int attempt = 1; attempt < ScenarioCompiler.MaxGangAttempts; attempt++)
                Assert.DoesNotContain(ScenarioCompiler.SimulationSeedOf(seed, attempt), variants);
    }


    [Fact]
    public void AScenarioKeepsItsRequestedSeed_AndRecordsTheOneThatMadeIt()
    {
        var compiler = new ScenarioCompiler
        {
            CategoryName = "test", Index = 0, NpcCount = 12, Seed = 4242, SimulationDays = 2,
            OutputDirectory = Path.GetTempPath()
        };
        var scenario = compiler.CompileInMemory();
        Assert.Equal(4242, scenario.Seed);
        var attempts = Enumerable.Range(0, ScenarioCompiler.MaxGangAttempts)
            .Select(a => ScenarioCompiler.SimulationSeedOf(4242, a)).ToList();
        Assert.Contains(scenario.SimulationSeed, attempts);
        // Without a gang every attempt was used and the last one is kept.
        if (!ScenarioCompiler.HasGang(scenario)) Assert.Equal(attempts[^1], scenario.SimulationSeed);
    }


    /**
     * The shipped bake (Perf, reads nogame/generated - build nogame first): every scenario
     * holds at least one criminal group.
     */
    [Fact]
    [Trait("Category", "Perf")]
    public void EveryShippedScenario_HoldsAGang()
    {
        // KAR_SCENARIO_DIR reads another checkout's bake, to compare two bakes' group types.
        string generated = Environment.GetEnvironmentVariable("KAR_SCENARIO_DIR")
            ?? Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), "..", "nogame", "generated"));
        var missing = new List<string>();
        int n = 0;
        foreach (var file in Directory.GetFiles(generated, "sc-*").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            var sc = ScenarioExporter.ReadFromStream(stream);
            n++;
            int gangs = sc.Groups.Count(g => g.Type == ScenarioCompiler.GangType);
            string types = string.Join(", ", sc.Groups.GroupBy(g => g.Type).OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => $"{t.Key} {t.Count()}"));
            _out.WriteLine($"{sc.Category}/{sc.Index}: seed {sc.Seed}, simulated with {sc.SimulationSeed}, " +
                           $"{sc.Groups.Count} groups ({types}), {gangs} criminal");
            if (gangs == 0) missing.Add($"{sc.Category}/{sc.Index}");
        }
        Assert.True(n > 0, "no baked scenario found");
        Assert.True(missing.Count == 0, $"scenarios without a gang: {string.Join(", ", missing)}");
    }
}
