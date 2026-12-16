using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using engine.tale;
using engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale.bake;

/**
 * KAR-595: does the live detector, run on a baked scenario's NPCs and trust, find the groups
 * the bake exported? The start city's gangs were redrawn at the first live re-detect, before any
 * live encounter. Replays each shipped scenario under the conditions that differ between the
 * bake and the live game: the closeness tie-break (how often a pair met) and the NPC ids.
 */
public class BakeDetectionReplayTests
{
    private readonly ITestOutputHelper _out;
    public BakeDetectionReplayTests(ITestOutputHelper output) => _out = output;


    /** The scenario's NPCs as schedules, NPC id = idOf(rank), with the baked trust both ways. */
    internal static Dictionary<int, NpcSchedule> SchedulesOf(Scenario sc, Func<int, int> idOf)
    {
        var npcs = new Dictionary<int, NpcSchedule>();
        foreach (var sn in sc.Npcs)
        {
            int id = idOf(sn.Rank);
            npcs[id] = new NpcSchedule
            {
                NpcId = id, Role = sn.Role, Properties = new Dictionary<string, float>(sn.Properties),
                Trust = new Dictionary<int, float>()
            };
        }
        foreach (var r in sc.Relationships)
        {
            int a = idOf(r.FromRank), b = idOf(r.ToRank);
            npcs[a].Trust[b] = r.TrustAtoB;
            npcs[b].Trust[a] = r.TrustBtoA;
        }
        return npcs;
    }


    /**
     * Pair agreement between the bake's groups (ranks) and a detection (ids): of the pairs the
     * bake groups together, the share the detection also does (recall), and the other way
     * round (precision).
     */
    internal static (double recall, double precision) Agreement(
        Scenario sc, GroupDetectionResult det, Func<int, int> idOf)
    {
        var bakeGroupOf = new Dictionary<int, int>();
        foreach (var g in sc.Groups.Where(g => !g.Authored))
            foreach (int rank in g.MemberRanks) bakeGroupOf.TryAdd(idOf(rank), g.Rank);
        var detGroupOf = new Dictionary<int, int>();
        foreach (var g in det.Groups)
            foreach (int id in g.MemberIds) detGroupOf.TryAdd(id, g.GroupId);

        long bakePairs = 0, detPairs = 0, both = 0;
        var ids = sc.Npcs.Select(n => idOf(n.Rank)).OrderBy(i => i).ToList();
        for (int i = 0; i < ids.Count; i++)
        for (int j = i + 1; j < ids.Count; j++)
        {
            bool inBake = bakeGroupOf.TryGetValue(ids[i], out int ba) && bakeGroupOf.TryGetValue(ids[j], out int bb) && ba == bb;
            bool inDet = detGroupOf.TryGetValue(ids[i], out int da) && detGroupOf.TryGetValue(ids[j], out int db) && da == db;
            if (inBake) bakePairs++;
            if (inDet) detPairs++;
            if (inBake && inDet) both++;
        }
        return (bakePairs == 0 ? 1 : (double)both / bakePairs, detPairs == 0 ? 1 : (double)both / detPairs);
    }


    internal static Func<int, int, int> ClosenessOf(Scenario sc, Func<int, int> idOf)
    {
        var count = new Dictionary<long, int>();
        foreach (var r in sc.Relationships)
            count[RelationshipTracker.PairKey(idOf(r.FromRank), idOf(r.ToRank))] = r.InteractionCount;
        return (a, b) => count.GetValueOrDefault(RelationshipTracker.PairKey(a, b));
    }


    /**
     * The live path: the scenario applied to a city <paramref name="scale"/> times its size
     * (the start city: 279 NPCs for medium/0's 150), with ids in another order than the ranks,
     * then the live re-detect's detection (social order, meetings). Agreement is against the
     * applied groups, in real ids.
     */
    internal static (double recall, double precision, int groups) AppliedReplay(Scenario sc, double scale)
    {
        var real = new List<NpcSchedule>();
        int idx = 0;
        foreach (var byRole in sc.Npcs.GroupBy(n => n.Role).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            int n = (int)Math.Ceiling(byRole.Count() * scale);
            for (int i = 0; i < n; i++, idx++)
            {
                real.Add(new NpcSchedule
                {
                    NpcId = (int)((idx * 7919L + 13) % 4001), Role = byRole.Key,
                    Properties = new Dictionary<string, float> { ["wealth"] = 0.5f, ["morality"] = 0.5f }
                });
            }
        }
        var applied = new ScenarioApplicator().Apply(sc, real);
        var npcs = real.ToDictionary(n => n.NpcId);
        var det = new CommunityDetector().DetectFromSchedules(npcs, RuntimeSocialEvolver.MeetingsOf(npcs));

        var appliedOf = new Dictionary<int, int>();
        foreach (var g in applied.Groups.Where(g => !g.Authored))
            foreach (int id in g.RealMemberIds) appliedOf.TryAdd(id, g.GroupRank);
        var detOf = new Dictionary<int, int>();
        foreach (var g in det.Groups)
            foreach (int id in g.MemberIds) detOf.TryAdd(id, g.GroupId);
        long inApplied = 0, inDet = 0, both = 0;
        var ids = npcs.Keys.OrderBy(i => i).ToList();
        for (int i = 0; i < ids.Count; i++)
        for (int j = i + 1; j < ids.Count; j++)
        {
            bool a = appliedOf.TryGetValue(ids[i], out int x) && appliedOf.TryGetValue(ids[j], out int y) && x == y;
            bool d = detOf.TryGetValue(ids[i], out int u) && detOf.TryGetValue(ids[j], out int v) && u == v;
            if (a) inApplied++;
            if (d) inDet++;
            if (a && d) both++;
        }
        return (inApplied == 0 ? 1 : (double)both / inApplied, inDet == 0 ? 1 : (double)both / inDet, det.Groups.Count);
    }


    [Fact]
    [Trait("Category", "Perf")]
    public void MeasureHowWellLiveDetectionReproducesTheBakesGroups()
    {
        string generated = Environment.GetEnvironmentVariable("KAR_SCENARIO_DIR")
            ?? Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), "..", "nogame", "generated"));
        int n = 0;
        foreach (var file in Directory.GetFiles(generated, "sc-*").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            var sc = ScenarioExporter.ReadFromStream(stream);
            n++;
            int count = sc.Npcs.Count;
            var conditions = new (string name, Func<int, int> idOf, bool closeness)[]
            {
                ("rank ids, closeness", r => r, true),
                ("rank ids, none", r => r, false),
                ("scrambled ids, closeness", r => (int)((r * 7919L + 13) % 100003) + 1000, true),
                ("scrambled ids, none", r => (int)((r * 7919L + 13) % 100003) + 1000, false),
            };
            var line = new List<string>();
            foreach (var (name, idOf, withCloseness) in conditions)
            {
                var npcs = SchedulesOf(sc, idOf);
                var det = new CommunityDetector().DetectFromSchedules(npcs, withCloseness ? ClosenessOf(sc, idOf) : null);
                var (recall, precision) = Agreement(sc, det, idOf);
                line.Add($"{name}: {det.Groups.Count} groups, recall {recall:0.00} precision {precision:0.00}");
            }
            {
                var (recall, precision, groups) = AppliedReplay(sc, 1.86);
                line.Add($"applied to 1.86x, live detection: {groups} groups, recall {recall:0.00} precision {precision:0.00}");
            }
            _out.WriteLine($"{sc.Category}/{sc.Index} ({count} npcs, {sc.Groups.Count(g => !g.Authored)} detected + " +
                           $"{sc.Groups.Count(g => g.Authored)} authored groups) | {string.Join(" | ", line)}");
        }
        Assert.True(n > 0, "no baked scenario found");
    }
}
