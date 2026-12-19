using System;
using System.Linq;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S5-c (KAR-556; docs/tale/plans/done/TALE-S5-SURFACING.md §3.3, §3.5b, owner D3): an
 * NPC who knows the player walks up with its request - only a surfaced one, from Recognised on,
 * one unsolicited walk-up per 2 game hours and the same NPC once a game day, after every other
 * reason to walk up.
 */
public class WalkUpAskTests
{
    private static readonly DateTime Noon = new(2026, 5, 1, 12, 0, 0);

    private static bool May(StandingLevel level = StandingLevel.Recognised, bool surfaced = true,
        bool gated = false, float? trust = 0.4f, bool rate = true, bool askedToday = false, bool quest = false) =>
        AskRules.MayAsk(level, surfaced, gated, trust, rate, askedToday, quest);


    [Fact]
    public void AKnownNpcWithASurfacedRequestAsks_FromRecognisedOn()
    {
        Assert.True(May());
        Assert.True(May(StandingLevel.Entangled));
        Assert.False(May(StandingLevel.Anonymous));          // §3.3: only the racket walks up then
        Assert.False(May(surfaced: false));                    // latent: asks only when talked to (D2)
        Assert.False(May(trust: null));                        // a stranger
        Assert.False(May(trust: 0.29f));                       // met, not known
        Assert.True(May(trust: AskRules.KnowsTrust));
    }


    [Fact]
    public void ATrustGatedRequestAsksWithoutTheTrust_OnlyFromConnected()
    {
        Assert.False(May(gated: true, trust: null));
        Assert.True(May(StandingLevel.Connected, gated: true, trust: null));
    }


    [Fact]
    public void NoAskWhileARequestQuestRuns_OrTheRateOrTheDaySaysNo()
    {
        Assert.False(May(quest: true));
        Assert.False(May(rate: false));
        Assert.False(May(askedToday: true));
    }


    [Fact]
    public void TheRateBook_OneWalkUpPer2GameHours_TheSameNpcOnceADay()
    {
        var book = new WalkUpRateBook();
        Assert.True(book.RateAllows(Noon));
        Assert.Null(book.NextAllowed);
        Assert.False(book.AskedToday(7, Noon));

        book.Stamp(7, Noon);
        Assert.False(book.RateAllows(Noon.AddMinutes(119)));
        Assert.True(book.RateAllows(Noon.AddHours(2)));
        Assert.True(book.AskedToday(7, Noon.AddHours(11)));
        Assert.False(book.AskedToday(7, Noon.AddHours(12)));   // the next game day
        Assert.False(book.AskedToday(8, Noon));

        // The racket's walk-up counts for the rate, for no NPC's day (KAR-606: the driver says until when).
        book.Stamp(-1, Noon.AddHours(3));
        Assert.False(book.RateAllows(Noon.AddHours(4)));
        Assert.Equal(Noon.AddHours(5), book.NextAllowed);
        // A clock that went back (a load) allows one.
        Assert.True(book.RateAllows(Noon.AddHours(1)));

        book.Clear();
        Assert.True(book.RateAllows(Noon.AddHours(4)));
        Assert.False(book.AskedToday(7, Noon));
    }


    private static ApproachCandidate C(int i, float d, ApproachCode code, bool fighter = false) => new(i, d * d, code, fighter);

    [Fact]
    public void TheChooser_AsksLast_NearestWithin25m()
    {
        Assert.Equal((1, ApproachCode.Offer), ApproachChooser.Choose(new[]
            { C(0, 2f, ApproachCode.Ask), C(1, 20f, ApproachCode.Offer) }));
        Assert.Equal((2, ApproachCode.Grudge), ApproachChooser.Choose(new[]
            { C(0, 2f, ApproachCode.Ask), C(2, 14f, ApproachCode.Grudge) }));
        // No fighter preference for an ask: the nearest.
        Assert.Equal((0, ApproachCode.Ask), ApproachChooser.Choose(new[]
            { C(0, 5f, ApproachCode.Ask), C(1, 10f, ApproachCode.Ask, true) }));
        Assert.Equal((-1, ApproachCode.None), ApproachChooser.Choose(new[] { C(0, 26f, ApproachCode.Ask) }));
    }


    [Fact]
    public void ALevelChangeChoosesTheSurfacedSetAgain()
    {
        var b = new SurfacingBudget { Capacity = 1 };
        var scan = new OpportunityReading(Vector3.Zero, SurfacingBudget.KeepRadius, 2, new[]
        {
            new Opportunity(OpportunityKind.Request, 1, 10, "a", "food_delivery"),
            new Opportunity(OpportunityKind.Request, 2, 50, "b", "food_delivery")
        }.ToList());
        Func<Opportunity, OpportunityTraits> stranger = o => new OpportunityTraits(false, false, "request:food_delivery");
        Func<Opportunity, OpportunityTraits> knowsTwo = o => new OpportunityTraits(o.NpcId == 2, false, "request:food_delivery");

        Assert.Equal(1, b.Update(scan, StandingLevel.Anonymous, stranger, false).Surfaced.Single().NpcId);
        // NPC 2 now knows the player: the full set is kept at the same level ...
        Assert.Equal(1, b.Update(scan, StandingLevel.Anonymous, knowsTwo, false).Surfaced.Single().NpcId);
        // ... and chosen again when the level changes: known first.
        var r = b.Update(scan, StandingLevel.Recognised, knowsTwo, false);
        Assert.Equal(2, r.Surfaced.Single().NpcId);
        Assert.Equal(StandingLevel.Recognised, r.Level);
    }


    [Fact]
    public void TheManagerNeverAsksForAnNpcWhoseRequestIsNotSurfaced()
    {
        var tm = new TaleManager();
        var npc = new NpcSchedule { NpcId = 1, ClusterIndex = 1, GroupId = -1, Role = "drifter", Seed = 1 };
        tm.RegisterNpc(npc);
        tm.ApplyPlayerTrust(npc, 0.5f);
        tm.StandingOverride = StandingLevel.Recognised;
        Assert.False(tm.MayAsk(npc, Noon, false));
        Assert.False(tm.MayAsk(null, Noon, false));
    }
}
