using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S5-b (KAR-555; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.2, §3.3, §4): the budget
 * chooses at most N within 100 m and never surfaces anew while N are surfaced; it chooses known
 * people first, then the standing level's mix, then variety, then distance; and a player standing
 * still sees no change unless an opportunity ends.
 */
public class SurfacingBudgetTests
{
    private static Opportunity Req(int npc, float d, string type = "food_delivery") =>
        new(OpportunityKind.Request, npc, d, $"NPC {npc} offers {type}", type);

    private static Opportunity Walk(int npc, float d) =>
        new(OpportunityKind.Approach, npc, d, $"NPC {npc} would walk up");

    private static Opportunity Hook(int npc, float d) => new(OpportunityKind.Hook, npc, d, $"hook on {npc}");

    private static OpportunityReading Scan(params Opportunity[] items) =>
        new(Vector3.Zero, SurfacingBudget.KeepRadius, items.Length, items.OrderBy(o => o.Distance).ToList());

    private const string TrustGatedType = "lift_trust";

    /** Traits: NPCs in <paramref name="known"/> know the player; TrustGatedType is trust-gated. */
    private static Func<Opportunity, OpportunityTraits> Traits(params int[] known) => o => new OpportunityTraits(
        known.Contains(o.NpcId), o.Type == TrustGatedType,
        o.Kind == OpportunityKind.Request ? $"request:{o.Type}" : o.Kind.ToString());

    private static SurfacingReading Update(SurfacingBudget b, OpportunityReading scan,
        StandingLevel level = StandingLevel.Anonymous, Func<Opportunity, OpportunityTraits> traits = null,
        bool requestQuest = false) =>
        b.Update(scan, level, traits ?? Traits(), requestQuest);

    private static int[] Ids(SurfacingReading r) => r.Surfaced.Select(o => o.NpcId).OrderBy(x => x).ToArray();


    [Fact]
    public void FillsOneSlotPerUpdate_UpToN_AndTheRestIsLatent()
    {
        var b = new SurfacingBudget();
        var scan = Scan(Req(1, 10), Req(2, 20), Req(3, 30), Req(4, 40), Req(5, 50));

        Assert.Single(Update(b, scan).Surfaced);
        Assert.Equal(2, Update(b, scan).Surfaced.Count);
        var r = Update(b, scan);
        Assert.Equal(new[] { 1, 2, 3 }, Ids(r));
        Assert.Equal(new[] { 4, 5 }, r.Latent.Select(o => o.NpcId));
        for (int i = 0; i < 20; i++)
            Assert.Equal(SurfacingBudget.DefaultCapacity, Update(b, scan).Surfaced.Count);
    }


    [Fact]
    public void NeverANewSurfacingWhileNOrMoreAreSurfacedWithin100m()
    {
        var b = new SurfacingBudget();
        var scan = Scan(Req(1, 10), Req(2, 20), Req(3, 30), Req(4, 40));
        for (int i = 0; i < 3; i++) Update(b, scan);

        // Better ones appear - nearer, known - but N are surfaced: nothing new.
        var crowded = Scan(Req(1, 10), Req(2, 20), Req(3, 30), Req(4, 40), Req(6, 1), Req(7, 2));
        for (int i = 0; i < 10; i++)
        {
            var r = Update(b, crowded, traits: Traits(6, 7));
            Assert.Equal(new[] { 1, 2, 3 }, Ids(r));
        }
    }


    [Fact]
    public void WalkingAway_KeepsWhatIsSurfacedTo120m_RefillsWithin100m_DropsBeyond()
    {
        var b = new SurfacingBudget();
        for (int i = 0; i < 3; i++) Update(b, Scan(Req(1, 10), Req(2, 20), Req(3, 30), Req(4, 40)));
        Assert.Equal(new[] { 1, 2, 3 }, Ids(b.Current));

        // NPC 1 is 110 m away now: still surfaced, but no longer counted - one new slot.
        var r = Update(b, Scan(Req(1, 110), Req(2, 20), Req(3, 30), Req(4, 40)));
        Assert.Equal(new[] { 1, 2, 3, 4 }, Ids(r));

        // Beyond 120 m it is gone (the scan reaches no further), and nothing more is free.
        r = Update(b, Scan(Req(2, 20), Req(3, 30), Req(4, 40), Req(5, 50)));
        Assert.Equal(new[] { 2, 3, 4 }, Ids(r));
    }


    [Fact]
    public void StandingStill_NoChangeFor10GameMinutes_UnlessAnOpportunityEnds()
    {
        var b = new SurfacingBudget();
        var scan = Scan(Req(1, 10), Req(2, 20), Req(3, 30), Req(4, 40), Walk(5, 15));
        for (int i = 0; i < 3; i++) Update(b, scan);
        var before = Ids(b.Current);

        // Ten game minutes are 600 updates a second apart; latent ones come and go meanwhile.
        for (int second = 0; second < 600; second++)
        {
            var items = new List<Opportunity> { Req(1, 10), Req(2, 20), Req(3, 30) };
            if (second % 7 == 0) items.Add(Req(8, 5));
            if (second % 2 == 0) items.Add(Walk(5, 15));
            Assert.Equal(before, Ids(Update(b, Scan(items.ToArray()), traits: Traits(8))));
        }

        // NPC 2's offer ends (accepted, declined or no longer needed): one slot, refilled once.
        var after = Update(b, Scan(Req(1, 10), Req(3, 30), Req(4, 40), Walk(5, 15)));
        Assert.Equal(3, after.Surfaced.Count);
        Assert.DoesNotContain(2, Ids(after));
    }


    [Fact]
    public void ChoiceOrder_KnownFirst_ThenMix_ThenVariety_ThenDistance()
    {
        // Known beats nearer.
        var b = new SurfacingBudget { Capacity = 1 };
        Assert.Equal(new[] { 9 }, Ids(Update(b, Scan(Req(1, 5), Req(9, 80)), traits: Traits(9))));

        // Below Connected requests lead the racket's walk-up, however near.
        b = new SurfacingBudget { Capacity = 1 };
        Assert.Equal(new[] { 2 }, Ids(Update(b, Scan(Walk(1, 5), Req(2, 60)))));

        // Variety: a second food request waits while another type does - even when nearer.
        b = new SurfacingBudget { Capacity = 2 };
        Update(b, Scan(Req(1, 10), Req(2, 20), Req(3, 70, "lift_home")));
        Assert.Equal(new[] { 1, 3 }, Ids(Update(b, Scan(Req(1, 10), Req(2, 20), Req(3, 70, "lift_home")))));

        // Distance last.
        b = new SurfacingBudget { Capacity = 1 };
        Assert.Equal(new[] { 2 }, Ids(Update(b, Scan(Req(1, 50), Req(2, 40, "lift_home")))));
    }


    [Fact]
    public void TheMixFollowsTheStandingLevel()
    {
        var scan = Scan(Req(1, 10), Req(2, 50, TrustGatedType), Hook(3, 30));

        // Anonymous: a trust-gated request and a hook stay latent (they still ask when talked to).
        var b = new SurfacingBudget();
        for (int i = 0; i < 3; i++) Update(b, scan, StandingLevel.Anonymous);
        Assert.Equal(new[] { 1 }, Ids(b.Current));
        Assert.Equal(new[] { 3, 2 }, b.Current.Latent.Select(o => o.NpcId));

        // Connected: the trust-gated request and the hook come first, then the low-stakes one.
        b = new SurfacingBudget();
        Assert.Equal(OpportunityKind.Hook, Update(b, scan, StandingLevel.Connected).Surfaced.Single().Kind);
        Assert.Equal(new[] { 2, 3 }, Ids(Update(b, scan, StandingLevel.Connected)));
        Assert.Equal(new[] { 1, 2, 3 }, Ids(Update(b, scan, StandingLevel.Connected)));
    }


    [Fact]
    public void NothingIsSurfacedWhileARequestQuestRuns_AndTheSetIsChosenAgainAfter()
    {
        var b = new SurfacingBudget();
        var scan = Scan(Req(1, 10), Req(2, 20));
        Update(b, scan);
        Update(b, scan);

        var during = Update(b, Scan(Walk(5, 15)), requestQuest: true);
        Assert.Empty(during.Surfaced);
        Assert.Single(during.Latent);

        Assert.Single(Update(b, scan).Surfaced);   // one slot per update again
    }


    [Fact]
    public void ASituationKeepsItsIdWhenItsNearerSideSwaps()
    {
        var a = new Opportunity(OpportunityKind.Situation, 3, 10, "x", "demand_protection", 9);
        var c = new Opportunity(OpportunityKind.Situation, 9, 12, "x", "demand_protection", 3);
        Assert.Equal(a.Id, c.Id);
        Assert.NotEqual(Req(3, 10).Id, a.Id);
        Assert.Equal("request:3", Req(3, 10).Id);
    }


    [Fact]
    public void TheStandingOverrideIsWhatEveryReadingReports()
    {
        var tm = new TaleManager();
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(1).Level);
        tm.StandingOverride = StandingLevel.Connected;
        Assert.Equal(StandingLevel.Connected, tm.GetPlayerStanding(1).Level);
        Assert.Equal("connected", tm.GetPlayerStanding(1).Name);
        tm.StandingOverride = null;
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(1).Level);
    }


    [Fact]
    public void TheManagerKnowsWhoKnowsThePlayer_ByTrustOrFavour()
    {
        var tm = new TaleManager();
        var stranger = new NpcSchedule { NpcId = 1, ClusterIndex = 1, GroupId = -1, Role = "drifter", Seed = 1 };
        var met = new NpcSchedule { NpcId = 2, ClusterIndex = 1, GroupId = -1, Role = "drifter", Seed = 2 };
        var helped = new NpcSchedule
        {
            NpcId = 3, ClusterIndex = 1, GroupId = -1, Role = "drifter", Seed = 3,
            Properties = new() { [PlayerFavours.Done] = 1f }
        };
        foreach (var n in new[] { stranger, met, helped }) tm.RegisterNpc(n);
        tm.ApplyPlayerTrust(met, 0.02f);

        Assert.False(tm.TraitsOf(Req(1, 10)).Known);
        Assert.True(tm.TraitsOf(Req(2, 10)).Known);
        Assert.True(tm.TraitsOf(Req(3, 10)).Known);
        // A situation counts as known when either side is.
        Assert.True(tm.TraitsOf(new Opportunity(OpportunityKind.Situation, 1, 10, "x", "raid_rival", 2)).Known);
        Assert.Equal("request:food_delivery", tm.TraitsOf(Req(1, 10)).Variety);
    }
}
