using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using engine.tale.bake;
using JoyceCode.Tests.engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-554 (TALE S5-a; docs/tale/plans/proposed/TALE-S5-SURFACING.md §2, §4, §7), a measurement, not
 * a gate (CI excludes Category=Perf): around random street points of Ufyo, what the opportunity scan
 * finds within 100 m - offers, the racket's walk-ups, situations - over every baked medium scenario.
 *
 * As the game does: the city is populated with the scenario applied, then a game day of the live
 * tick runs first (the background tick every minute, encounters every 10 minutes, the social tick),
 * because the PressureBook starts empty and only the live rules stamp it. The samples are taken on
 * the second day, 08:00-20:00, over the NPCs their schedules put on the street; the player can pay
 * and runs no request quest. The numbers go into the status fragment and decide S5-b's N (D1).
 */
public class OpportunityDensityPerfTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public OpportunityDensityPerfTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;

    private static readonly DateTime T0 = new(2000, 1, 2, 6, 0, 0);
    private const int PointsPerHour = 400;


    private static List<Scenario> _mediumScenarios()
    {
        string generated = Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), "..", "nogame", "generated"));
        var result = new List<Scenario>();
        foreach (var file in Directory.GetFiles(generated, "sc-*").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            var scenario = ScenarioExporter.ReadFromStream(stream);
            if (scenario?.Category == "medium") result.Add(scenario);
        }
        if (result.Count == 0) throw new InvalidOperationException("no baked medium scenario: build nogame first");
        return result.OrderBy(s => s.Index).ToList();
    }


    private static string _stats(List<int> xs)
    {
        var s = xs.OrderBy(x => x).ToArray();
        return s.Length == 0 ? "-" : $"{s.Average():F2} / {s[s.Length / 2]} / {s[(int)(s.Length * 0.9)]}";
    }


    [Fact]
    [Trait("Category", "Perf")]
    public void OpportunitiesAroundStreetPointsInUfyo_EveryMediumScenario()
    {
        var (cd, model, generate) = LiveSocialPerfTests._ufyo();
        var streets = model.Locations.Where(l => l.Type == "street_segment").ToList();
        int sampledScenarios = 0;

        foreach (var scenario in _mediumScenarios())
        {
            var tm = ShippedInteractions.Manager();
            tm.Initialize(LiveSocialPerfTests._shipped());
            tm.PlayerRequests = new PlayerRequests(tm, PlayerOfferReachPerfTests._shippedRequests());
            var applicator = new ScenarioApplicator();
            tm.PopulateClusterWith(cd.Index, model, T0, _ => generate(), npcs => applicator.Apply(scenario, npcs).Groups);
            int grouped = tm.GetNpcsInCluster(cd.Index).Count(n => n.GroupId >= 0);
            _out.WriteLine($"scenario {scenario.Category}/{scenario.Index} ({scenario.NpcCount} NPCs baked): " +
                           $"{grouped} of {tm.GetNpcsInCluster(cd.Index).Count} NPCs in a group");

            var evolver = new RuntimeSocialEvolver();
            evolver.TickEncounters(cd.Index, tm.GetNpcsInCluster(cd.Index), model, T0);
            var rnd = new Random(4711);
            DateTime lastSocial = T0;
            var stamped = new HashSet<PressureRecord>();
            for (var now = T0.AddMinutes(1); now <= T0.AddHours(38); now = now.AddMinutes(1))
            {
                tm.AdvanceAbstractSchedules(now, int.MaxValue, int.MaxValue);
                if ((now - lastSocial).TotalMinutes >= 10)
                {
                    lastSocial = now;
                    tm.CatchUpCluster(cd.Index, now);
                    evolver.TickEncounters(cd.Index, tm.GetNpcsInCluster(cd.Index), model, now,
                        (a, b, t, ctx) => tm.OnLiveEncounter(cd.Index, a, b, t, ctx));
                }
                tm.TickLiveSocial(now, int.MaxValue);
                foreach (var r in tm.Pressure.Active(now)) stamped.Add(r);

                // The second day, every second hour from 08:00 to 20:00.
                if (now.Minute != 0 || now < T0.AddHours(26) || now.Hour % 2 != 0) continue;

                var street = tm.StreetNpcsBySchedule(cd.Index, now);
                var active = tm.Pressure.Active(now);
                List<int> visible = new(), offers = new(), approaches = new(), situations = new(), total = new();
                int withAny = 0;
                for (int i = 0; i < PointsPerHour; i++)
                {
                    var p = streets[rnd.Next(streets.Count)].EntryPosition;
                    var r = tm.ScanOpportunities(p, now, street, canPay: true, requestQuestRunning: false);
                    visible.Add(r.NpcsNear);
                    offers.Add(r.Count(OpportunityKind.Request));
                    approaches.Add(r.Count(OpportunityKind.Approach));
                    situations.Add(r.Count(OpportunityKind.Situation));
                    total.Add(r.Items.Count);
                    if (r.Items.Count > 0) withAny++;
                }
                var storylets = active.GroupBy(r => r.Storylet).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => $"{g.Key} {g.Count()}");
                _out.WriteLine($"  {now:HH:mm} (mean / median / p90 within {OpportunityScan.Radius:F0} m): " +
                               $"visible NPCs {_stats(visible)}; offers {_stats(offers)}; walk-ups {_stats(approaches)}; " +
                               $"situations {_stats(situations)}; all {_stats(total)}; points with any {withAny}/{PointsPerHour}; " +
                               $"pressure records in the city {active.Count} ({string.Join(", ", storylets)})");
            }
            _out.WriteLine($"  pressure records stamped over the run: {stamped.Select(r => (r.AggressorNpcId, r.TargetNpcId, r.Storylet)).Distinct().Count()}");
            sampledScenarios++;
        }
        Assert.True(sampledScenarios > 0);
    }
}
