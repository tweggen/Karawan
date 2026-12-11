using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using JoyceCode.Tests.engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-504 (TALE S3-a) measurement gate, run by hand (CI excludes Category=Perf): in Ufyo
 * (4095 NPCs, shipped storylets and player requests), at every daytime hour 08-20, how many
 * NPCs would ask the player for something, and around 400 street points how many of those
 * the player could actually talk to - in transit or standing at a street segment; NPCs at any
 * other location are hidden indoors. Gate (plan §6): at least one visible offering NPC within
 * 100 m of a street point in 75 % of the samples from 10:00 to 20:00 (owner, 2026-11-28, after the first run
 * measured 12 % with food from workers and drifters only). The numbers go into the status fragment.
 */
public class PlayerOfferReachPerfTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public PlayerOfferReachPerfTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;

    private static readonly DateTime T0 = new(2000, 1, 2, 6, 0, 0);
    private const float Radius = 100f;
    private const int PointsPerHour = 400;

    /*
     * Owner, 2026-11-28: the gate is judged from 10:00 on. At 08:00-09:00 people have just
     * woken and are neither hungry nor tired (23 % and 55 %); lowering thresholds to lift the
     * mornings would mostly crowd the evening further, where 80 % of NPCs already ask (KAR-503).
     */
    private const int GateFromHour = 10;


    internal static PlayerRequestRegistry _shippedRequests()
    {
        string path = Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), "..", "models",
            "nogame.player-requests.json"));
        return PlayerRequestRegistry.FromJson(File.ReadAllText(path));
    }


    [Fact]
    [Trait("Category", "Perf")]
    public void VisibleOffersAroundStreetPointsInUfyo()
    {
        var (cd, model, generate) = LiveSocialPerfTests._ufyo();
        var tm = new TaleManager();
        tm.Initialize(LiveSocialPerfTests._shipped());
        tm.PlayerRequests = new PlayerRequests(tm, _shippedRequests());
        tm.PopulateClusterWith(cd.Index, model, T0, _ => generate());

        var streets = model.Locations.Where(l => l.Type == "street_segment").ToList();
        var rnd = new Random(4711);
        int samples = 0, covered = 0, gateSamples = 0, gateCovered = 0;
        var perPoint = new List<int>();

        for (var now = T0.AddMinutes(10); now <= T0.AddHours(14); now = now.AddMinutes(10))
        {
            tm.CatchUpCluster(cd.Index, now);
            tm.TickLiveSocial(now, int.MaxValue);
            if (now.Minute != 0 || now.Hour < 8 || now.Hour > 20) continue;

            var npcs = tm.GetNpcsInCluster(cd.Index);
            int needy = 0, offering = 0;
            var visibleOffers = new List<Vector3>();
            var visibleAll = new List<Vector3>();
            foreach (var npc in npcs)
            {
                var here = model.GetLocation(npc.CurrentLocationId);
                if (npc.IsInTransit || here?.Type == "street_segment") visibleAll.Add(tm.GetWorldPosition(npc.NpcId, now));
                if (npc.Properties != null && npc.Properties.TryGetValue("hunger", out var h) && h >= 0.35f)
                    needy++;
                if (tm.FindPlayerOffer(npc.NpcId, now) == null) continue;
                offering++;
                var loc = model.GetLocation(npc.CurrentLocationId);
                bool visible = npc.IsInTransit || loc?.Type == "street_segment";
                if (visible) visibleOffers.Add(tm.GetWorldPosition(npc.NpcId, now));
            }

            int hourCovered = 0, ceilingCovered = 0;
            for (int i = 0; i < PointsPerHour; i++)
            {
                var p = streets[rnd.Next(streets.Count)].EntryPosition;
                int n = visibleOffers.Count(v => Vector2.Distance(new Vector2(v.X, v.Z), new Vector2(p.X, p.Z)) <= Radius);
                perPoint.Add(n);
                samples++;
                if (n > 0) { covered++; hourCovered++; }
                if (now.Hour >= GateFromHour) { gateSamples++; if (n > 0) gateCovered++; }
                if (visibleAll.Any(v => Vector2.Distance(new Vector2(v.X, v.Z), new Vector2(p.X, p.Z)) <= Radius))
                    ceilingCovered++;
            }
            _out.WriteLine($"{now:HH:mm}: hungry {needy}, offering {offering}, visible {visibleOffers.Count}; " +
                           $"street points with a visible offer within {Radius} m: {hourCovered}/{PointsPerHour}; " +
                           $"ceiling - any visible NPC ({visibleAll.Count} of {npcs.Count}): {ceilingCovered}/{PointsPerHour}");
        }

        double share = (double)gateCovered / gateSamples;
        _out.WriteLine($"08-20h: {covered}/{samples} = {(double)covered / samples:P0}");
        var sorted = perPoint.OrderBy(x => x).ToArray();
        _out.WriteLine($"gate ({GateFromHour}-20h): {gateCovered}/{gateSamples} = {share:P0} of street points have a visible offer within {Radius} m " +
                       $"(median {sorted[sorted.Length / 2]}, mean {perPoint.Average():F2} per point; target >= 75 %)");
        Assert.True(share >= 0.75, $"gate failed: {share:P0} < 75 %");
    }
}
