using System;
using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S4-e: what the player sees of the groups' rivalries - the standing level "entangled"
 * becomes reachable, the debug views and metrics show relations
 * (docs/tale/plans/done/TALE-S4-GROUPS-WITH-AIMS.md §2.6).
 */
public class RivalriesForThePlayerTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);
    private static readonly StandingThresholds Default = new();

    private static Func<int, IEnumerable<int>> Rivals(params (int A, int B)[] pairs) => id =>
        pairs.Where(p => p.A == id || p.B == id).Select(p => p.A == id ? p.B : p.A);


    [Fact]
    public void BothSidesOfARivalry_CountAsRivalGroups()
    {
        var groups = new[] { (7, new GroupStanding(0.3f, 3)), (9, new GroupStanding(-0.25f, 3)), (11, new GroupStanding(0.3f, 3)) };
        var inputs = PlayerStandingLevel.Measure(null, groups, Default, T0, Rivals((7, 9)));
        Assert.Equal(2, inputs.RivalGroups);

        // The player has no standing with the rival: it does not count.
        var oneSided = new[] { (7, new GroupStanding(0.3f, 3)), (9, new GroupStanding(0.05f, 3)) };
        Assert.Equal(0, PlayerStandingLevel.Measure(null, oneSided, Default, T0, Rivals((7, 9))).RivalGroups);

        // Known by too few members: neither side counts.
        var unknown = new[] { (7, new GroupStanding(0.3f, 1)), (9, new GroupStanding(0.3f, 3)) };
        Assert.Equal(0, PlayerStandingLevel.Measure(null, unknown, Default, T0, Rivals((7, 9))).RivalGroups);

        // No rivalry known: 0, as before S4.
        Assert.Equal(0, PlayerStandingLevel.Measure(null, groups, Default, T0, null).RivalGroups);
    }


    [Fact]
    public void Entangled_IsReachable_WithFavoursAndBothSidesOfARivalry()
    {
        var withRivals = new StandingInputs(5, 5, 3, 3, 2, 2);
        Assert.Equal(StandingLevel.Entangled, PlayerStandingLevel.Evaluate(withRivals, null, Default));
        var withoutRivals = withRivals with { RivalGroups = 0 };
        Assert.Equal(StandingLevel.Connected, PlayerStandingLevel.Evaluate(withoutRivals, null, Default));
    }


    [Fact]
    public void TheMetrics_CountRivalsAlliesAndMeanTension()
    {
        var rel = new GroupRelations();
        rel.Grow(1, 2, 0.6f, 0f, T0);     // rivals
        rel.Grow(1, 3, 0.1f, 0.6f, T0);   // allies
        rel.Grow(2, 3, 0.2f, 0.1f, T0);   // neither
        var m = SocialMetricsCalculator.Compute(new List<NpcSchedule>(), Enumerable.Empty<TrustPair>(),
            relations: rel, relationsAt: T0);
        Assert.Equal(1, m.RivalPairs);
        Assert.Equal(1, m.AlliedPairs);
        Assert.Equal(0.3, m.MeanTension!.Value, 3);
        Assert.Contains("rivals=1 allies=1", m.ToLogLine());
        Assert.Equal(1, m.ToDictionary()["rival_pairs"]);
    }


    [Fact]
    public void TheOverlay_NamesTheTopRival()
    {
        var npc = new NpcSchedule { NpcId = 1, Role = "drifter", GroupId = 7, CurrentStorylet = "raid_rival",
            Properties = new(), Trust = new() };
        var own = new RuntimeGroup { GroupId = 7, Name = "Yellowjackets" };
        var rival = new RuntimeGroup { GroupId = 9, Name = "Rusted Syndicate" };
        string text = TaleOverlayText.Format(npc, own, false, rival, 0.64f);
        Assert.Contains("g7 Yellowjackets vs g9 Rusted Syndicate 0.64", text);
        Assert.DoesNotContain(" vs ", TaleOverlayText.Format(npc, own, false));
    }
}
