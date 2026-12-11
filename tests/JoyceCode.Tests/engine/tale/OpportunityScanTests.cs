using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S5-a (KAR-554; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.1): the scan finds within its
 * radius what NPCs would offer, who would walk up, and the pressure records with a side in reach -
 * every item with its source - and no request while a request quest runs (S3 D4).
 */
public class OpportunityScanTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private static readonly OpportunityNpc[] Npcs =
    {
        new(1, new Vector3(10, 0, 0)),     // offers food
        new(2, new Vector3(0, 5, 20)),     // would walk up (the height does not count)
        new(3, new Vector3(0, 0, 50)),     // pressed by 9, who is out of reach
        new(4, new Vector3(150, 0, 0)),    // offers, but too far
        new(5, new Vector3(-30, 0, 0)),    // nothing
    };

    private static string Offer(int id) => id switch { 1 => "food_delivery", 4 => "lift_home", _ => null };
    private static string WalksUp(int id) => id == 2 ? "the racket's offer (g7)" : null;

    private static readonly PressureRecord[] Pressure =
    {
        new(1, 9, 7, 3, -1, "demand_protection", T0),       // the target is near
        new(1, 8, 7, 6, -1, "demand_protection", T0),       // neither side is in reach
    };


    [Fact]
    public void FindsEachKindWithinTheRadius_WithItsSource_NearestFirst()
    {
        var r = OpportunityScan.Scan(Vector3.Zero, 100f, Npcs, Offer, WalksUp, Pressure, false);

        Assert.Equal(4, r.NpcsNear);
        Assert.Equal(new[] { OpportunityKind.Request, OpportunityKind.Approach, OpportunityKind.Situation },
            r.Items.Select(o => o.Kind));
        Assert.Equal(new[] { 1, 2, 3 }, r.Items.Select(o => o.NpcId));
        Assert.Equal(10f, r.Items[0].Distance, 3);
        Assert.Equal(20f, r.Items[1].Distance, 3);
        Assert.Contains("food_delivery", r.Items[0].Source);
        Assert.Contains("racket", r.Items[1].Source);
        Assert.Contains("demand_protection: NPC 9 (g7) on NPC 3", r.Items[2].Source);
        Assert.All(r.Items, o => Assert.False(string.IsNullOrEmpty(o.Source)));
        Assert.Equal(0, r.Count(OpportunityKind.Hook));
        Assert.Equal("request", r.KindsOf(1));
        Assert.Null(r.KindsOf(5));
    }


    [Fact]
    public void ASituationIsCountedOnce_AtTheNearerSide()
    {
        var both = new[] { new OpportunityNpc(9, new Vector3(0, 0, 40)), new OpportunityNpc(3, new Vector3(0, 0, 50)) };
        var r = OpportunityScan.Scan(Vector3.Zero, 100f, both, null, null, Pressure, false);

        var s = Assert.Single(r.Items);
        Assert.Equal((OpportunityKind.Situation, 9), (s.Kind, s.NpcId));
    }


    [Fact]
    public void NoRequestWhileARequestQuestRuns()
    {
        var r = OpportunityScan.Scan(Vector3.Zero, 100f, Npcs, Offer, WalksUp, Pressure, requestQuestRunning: true);

        Assert.Equal(0, r.Count(OpportunityKind.Request));
        Assert.Equal(1, r.Count(OpportunityKind.Approach));
        Assert.Equal(1, r.Count(OpportunityKind.Situation));
    }


    [Fact]
    public void TheLogLineCountsByKind()
    {
        var r = OpportunityScan.Scan(Vector3.Zero, 100f, Npcs, Offer, WalksUp, Pressure, false);
        Assert.Equal("3 opportunities within 100 m on 4 NPCs (request 1, approach 1, situation 1, hook 0)", r.ToLogLine());
    }


    /*
     * The approach rule the driver and the scan share (KAR-548's driver, pulled out): a grudge first,
     * a gang's enforcer after a refusal, else the gang's offer while it is due and the player can pay.
     */
    [Fact]
    public void ApproachRules_AsTheDriverHadThem()
    {
        var fighter = new RoleDefinition { OnAssault = "fight" };
        var gang = new NpcSchedule { NpcId = 1, GroupId = 7, Properties = new() { ["fear"] = 0.1f }, Trust = new() };
        var loner = new NpcSchedule { NpcId = 2, GroupId = -1, Properties = new() { ["fear"] = 0.1f }, Trust = new() };

        Assert.Equal(ApproachCode.Offer, ApproachRules.CodeOf(gang, fighter, RacketStatus.None, false, false, true));
        Assert.Equal(ApproachCode.None, ApproachRules.CodeOf(gang, fighter, RacketStatus.None, false, false, canPay: false));
        Assert.Equal(ApproachCode.None, ApproachRules.CodeOf(gang, fighter, RacketStatus.None, false, approachedToday: true, true));
        Assert.Equal(ApproachCode.None, ApproachRules.CodeOf(gang, fighter, RacketStatus.Paid, false, false, true));
        Assert.Equal(ApproachCode.Racket, ApproachRules.CodeOf(gang, fighter, RacketStatus.Refused, false, false, true));
        Assert.Equal(ApproachCode.Offer, ApproachRules.CodeOf(gang, fighter, RacketStatus.Refused, enforcedToday: true, false, true));
        Assert.Equal(ApproachCode.None, ApproachRules.CodeOf(gang, fighter, null, false, false, true));   // not a gang
        Assert.Equal(ApproachCode.None, ApproachRules.CodeOf(loner, fighter, RacketStatus.None, false, false, true));

        gang.Properties[ConfrontationRules.FactHitMe] = 1f;
        PlayerTrust.Apply(gang, -0.5f, T0);
        Assert.Equal(ApproachCode.Grudge, ApproachRules.CodeOf(gang, fighter, RacketStatus.None, false, false, true));
    }
}
