using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-522: over a 500-NPC year the DES's groups withered (398 grouped NPCs on day 60, 54 on day
 * 360) and its encounters rose 7.5-fold. Two causes, both fixed here: the DES sent street
 * storylets to the street nearest the NPC (most of the population piled up on one segment;
 * the live game draws a street), and once ties saturated at trust 1.0 the detector's mutual
 * top-K broke ties by the lower partner id, so nominations stopped being mutual.
 */
public class DesGroupCollapseTests
{
    private static NpcSchedule Npc(int id) => new()
    {
        NpcId = id, Seed = id, Role = "worker",
        Properties = new() { ["wealth"] = 0.5f, ["morality"] = 0.6f }, Trust = new()
    };


    [Fact]
    public void SaturatedTies_StillFormGroups_InsteadOfWitheringFromTheHighIds()
    {
        // 40 NPCs who all trust each other fully: everyone has 39 ties at 1.0, far above K = 6.
        var npcs = Enumerable.Range(1, 40).Select(Npc).ToDictionary(n => n.NpcId);
        foreach (var a in npcs.Values)
            foreach (var b in npcs.Values)
                if (a.NpcId != b.NpcId) a.Trust[b.NpcId] = 1f;

        var result = new CommunityDetector().DetectFromSchedules(npcs);

        int grouped = result.Groups.Sum(g => g.MemberIds.Count);
        Assert.True(grouped >= 32, $"only {grouped} of 40 NPCs grouped");
        Assert.True(result.Groups.SelectMany(g => g.MemberIds).Count(id => id > 30) >= 7,
            "the highest ids dropped out of every group");
    }


    [Fact]
    public void AmongSaturatedTies_ThePairsThatMetMoreOften_FormTheGroups()
    {
        // Two circles of 8 who all trust everyone fully, but meet their own circle ten times as often.
        var npcs = Enumerable.Range(1, 16).Select(Npc).ToDictionary(n => n.NpcId);
        var tracker = new RelationshipTracker();
        for (int a = 1; a <= 16; a++)
        for (int b = a + 1; b <= 16; b++)
        {
            var st = tracker.GetOrCreate(a, b);
            st.TrustAtoB = st.TrustBtoA = 1f;
            st.TotalInteractions = (a <= 8) == (b <= 8) ? 50 : 5;
        }

        var result = new CommunityDetector().Detect(tracker, npcs);

        Assert.Equal(2, result.Groups.Count);
        Assert.Contains(result.Groups, g => g.MemberIds.SequenceEqual(Enumerable.Range(1, 8)));
        Assert.Contains(result.Groups, g => g.MemberIds.SequenceEqual(Enumerable.Range(9, 8)));
    }


    [Fact]
    public void AStreetErrand_GoesToADrawnStreet_TheSameRuleLiveAndInTheBake()
    {
        var model = new SpatialModel();
        for (int i = 0; i < 50; i++) model.Locations.Add(new Location { Id = 1000 + i, Type = "street_segment" });
        model.Locations.Add(new Location { Id = 5, Type = "social_venue" });
        model.BuildIndex();

        // The live game's formula, as it was before it moved into SpatialModel.
        int Live(int npcId, int step)
        {
            var rng = global::builtin.tools.RandomSource.Mixed(npcId.ToString() + "-street-" + step);
            return model.StreetLocations[System.Math.Min(rng.GetInt(50), 49)].Id;
        }

        var drawn = new HashSet<int>();
        for (int step = 0; step < 40; step++)
        {
            Assert.Equal(Live(7, step), model.RandomStreetFor(7, step));
            drawn.Add(model.RandomStreetFor(7, step));
        }
        Assert.True(drawn.Count > 15, $"one NPC's errands went to only {drawn.Count} streets");

        var empty = new SpatialModel();
        empty.BuildIndex();
        Assert.Equal(-1, empty.RandomStreetFor(7, 1));
    }
}
