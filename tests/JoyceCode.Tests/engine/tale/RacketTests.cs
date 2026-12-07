using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * TALE S4b T4 - the racket (KAR-548; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.8, §2.9;
 * owner R1-R4): the group's status from its members' day stamps, and the two interactions.
 */
public class RacketTests
{
    private static readonly DateTime T0 = new(2000, 3, 1, 12, 0, 0);
    private const int Cluster = 2;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "models", "nogame.interactions.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }


    private static InteractionTypeRegistry Shipped()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var registry = new InteractionTypeRegistry();
        foreach (var node in JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "models", "nogame.interactions.json")))!.AsArray())
        {
            var def = JsonSerializer.Deserialize<InteractionTypeDefinition>(node!.ToJsonString(), options);
            registry.Add(def!.Id, def);
        }
        registry.FinalizeOrder();
        return registry;
    }


    private static NpcSchedule Npc(int index) => new()
    {
        NpcId = NpcSchedule.MakeNpcId(Cluster, index), ClusterIndex = Cluster, NpcIndex = index,
        Role = "hustler", Seed = index,
        Properties = new Dictionary<string, float> { ["fear"] = 0.15f, ["anger"] = 0.3f, ["wealth"] = 0.2f },
        Trust = new Dictionary<int, float>()
    };


    private static NpcSchedule Stamped(int index, float? paidDay = null, float? refusedDay = null)
    {
        var n = Npc(index);
        if (paidDay is { } p) n.Properties[RacketRules.FactPaidDay] = p;
        if (refusedDay is { } r) n.Properties[RacketRules.FactRefusedDay] = r;
        return n;
    }


    [Fact]
    public void TheStatusFollowsTheNewestStampOfAnyMember()
    {
        float today = RacketRules.DayOf(T0);
        Assert.Equal(RacketStatus.None, RacketRules.StatusOf(new[] { Npc(1), Npc(2), null }, T0));
        Assert.Equal(RacketStatus.Paid, RacketRules.StatusOf(new[] { Npc(1), Stamped(2, paidDay: today - 3f) }, T0));
        Assert.Equal(RacketStatus.Lapsed, RacketRules.StatusOf(new[] { Stamped(1, paidDay: today - 7.5f) }, T0));
        // R3: a refusal never lapses ...
        Assert.Equal(RacketStatus.Refused, RacketRules.StatusOf(new[] { Stamped(1, refusedDay: today - 300f) }, T0));
        // ... until a payment newer than it - to any member.
        Assert.Equal(RacketStatus.Paid, RacketRules.StatusOf(
            new[] { Stamped(1, refusedDay: today - 2f), Stamped(2, paidDay: today - 1f) }, T0));
        Assert.Equal(RacketStatus.Refused, RacketRules.StatusOf(
            new[] { Stamped(1, paidDay: today - 2f), Stamped(2, refusedDay: today - 1f) }, T0));
        Assert.True(RacketRules.OfferDue(RacketStatus.None));
        Assert.True(RacketRules.OfferDue(RacketStatus.Lapsed));
        Assert.False(RacketRules.OfferDue(RacketStatus.Paid));
        Assert.False(RacketRules.OfferDue(RacketStatus.Refused));
    }


    [Fact]
    public void ADayStampMarksTheContactAndIsNotClamped()
    {
        var tm = new TaleManager();
        var npc = Npc(1);
        tm.RegisterNpc(npc);
        tm.StampPlayerFact(npc, RacketRules.FactPaidDay, 9000.5f);
        Assert.Equal(9000.5f, npc.Properties[RacketRules.FactPaidDay]);
        Assert.True(npc.HasPlayerDeviation);
        Assert.True(npc.IsKnownToPlayer);
    }


    [Fact]
    public void PayingStampsTheDayAndKeepsTheMoney()
    {
        var tm = new TaleManager();
        var npc = Npc(1);
        tm.RegisterNpc(npc);
        var pi = new PlayerInteractions(tm, Shipped());
        tm.PlayerInteractions = pi;
        Assert.Contains("protection", PlayerConversation.PaymentInteractions);
        Assert.True(pi.Apply(npc.NpcId, "protection", T0, cashPaid: RacketRules.Fee).Applied);
        Assert.Equal(RacketRules.DayOf(T0), npc.Properties[RacketRules.FactPaidDay], 3);
        Assert.Equal(0.28f, npc.Properties["wealth"], 3);   // 0.2 + 40 * 0.002
        Assert.Equal(RacketStatus.Paid, RacketRules.StatusOf(new[] { npc }, T0.AddDays(6)));
        Assert.Equal(RacketStatus.Lapsed, RacketRules.StatusOf(new[] { npc }, T0.AddDays(8)));
    }


    [Fact]
    public void RefusingMakesTheRefuserFearedAndStampsTheDay()
    {
        var tm = new TaleManager();
        var npc = Npc(1);
        tm.RegisterNpc(npc);
        var pi = new PlayerInteractions(tm, Shipped());
        tm.PlayerInteractions = pi;
        Assert.True(pi.Apply(npc.NpcId, "refused_protection", T0).Applied);
        Assert.Equal(0f, PlayerTrust.Get(npc));                // "feared": T3 backup is likely
        Assert.Equal(0.5f, npc.Properties["anger"], 3);
        Assert.Equal(RacketStatus.Refused, RacketRules.StatusOf(new[] { npc }, T0.AddDays(30)));
    }


    [Fact]
    public void OnlyAFightingMemberWithLowFearEnforcesARefusal()
    {
        var fighter = new RoleDefinition { Id = "hustler", OnAssault = "fight" };
        var worker = new RoleDefinition { Id = "worker" };
        var m = Npc(1);
        m.GroupId = 3;
        Assert.True(ConfrontationRules.EnforcesRacket(m, fighter, RacketStatus.Refused));
        Assert.False(ConfrontationRules.EnforcesRacket(m, worker, RacketStatus.Refused));
        Assert.False(ConfrontationRules.EnforcesRacket(m, fighter, RacketStatus.Paid));
        Assert.False(ConfrontationRules.EnforcesRacket(m, fighter, RacketStatus.Lapsed));
        m.Properties["fear"] = 0.6f;
        Assert.False(ConfrontationRules.EnforcesRacket(m, fighter, RacketStatus.Refused));
        var loner = Npc(2);
        Assert.False(ConfrontationRules.EnforcesRacket(loner, fighter, RacketStatus.Refused));
    }


    [Fact]
    public void TheBookAllowsOneApproachAndOneFightPerGroupPerGameDay()
    {
        var book = new RacketBook();
        Assert.False(book.ApproachedToday(Cluster, 4, T0));
        book.StampApproach(Cluster, 4, T0);
        Assert.True(book.ApproachedToday(Cluster, 4, T0.AddHours(6)));
        Assert.False(book.ApproachedToday(Cluster, 5, T0));
        Assert.False(book.ApproachedToday(Cluster, 4, T0.AddDays(1)));
        book.StampEnforcement(Cluster, 4, T0);
        Assert.True(book.EnforcedToday(Cluster, 4, T0.AddHours(1)));
        Assert.False(book.EnforcedToday(Cluster, 4, T0.AddDays(1).Date));
    }
}


/** KAR-548 (plan §2.9): who the driver sends, and the racket's own dialogue. */
public class RacketDriverAndScriptTests
{
    private static ApproachCandidate C(int i, float d, ApproachCode code, bool fighter = false) => new(i, d * d, code, fighter);

    [Fact]
    public void AGrudgeBeatsARacketFightBeatsAnOffer()
    {
        Assert.Equal((2, ApproachCode.Grudge), ApproachChooser.Choose(new[]
            { C(0, 3f, ApproachCode.Offer, true), C(1, 4f, ApproachCode.Racket, true), C(2, 14f, ApproachCode.Grudge) }));
        Assert.Equal((1, ApproachCode.Racket), ApproachChooser.Choose(new[]
            { C(0, 3f, ApproachCode.Offer, true), C(1, 14f, ApproachCode.Racket, true) }));
        // Fights reach 15 m, offers 25 m.
        Assert.Equal((0, ApproachCode.Offer), ApproachChooser.Choose(new[]
            { C(0, 20f, ApproachCode.Offer), C(1, 16f, ApproachCode.Racket, true), C(2, 16f, ApproachCode.Grudge) }));
        Assert.Equal((-1, ApproachCode.None), ApproachChooser.Choose(new[] { C(0, 26f, ApproachCode.Offer, true) }));
    }


    [Fact]
    public void AnOfferPrefersTheNearestFighter()
    {
        Assert.Equal((1, ApproachCode.Offer), ApproachChooser.Choose(new[]
            { C(0, 3f, ApproachCode.Offer), C(1, 10f, ApproachCode.Offer, true), C(2, 12f, ApproachCode.Offer, true) }));
        Assert.Equal((0, ApproachCode.Offer), ApproachChooser.Choose(new[]
            { C(0, 3f, ApproachCode.Offer), C(1, 5f, ApproachCode.Offer) }));
    }


    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "models", "nogame.narration.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }


    [Fact]
    public void TheRacketScriptIsRegisteredParsesAndItsChoicesPayOrRefuse()
    {
        string root = RepoRoot();
        Assert.Contains("tale/conversations/tale.racket.json",
            System.IO.File.ReadAllText(System.IO.Path.Combine(root, "models", "nogame.narration.json")));
        var json = JsonNode.Parse(System.IO.File.ReadAllText(
            System.IO.Path.Combine(root, "models", "tale", "conversations", "tale.racket.json")))!;
        Assert.NotNull(global::engine.narration.NarrationScript.FromJson("tale.racket", json));

        var nodes = json["nodes"]!;
        var entry = nodes["entry"]!["flow"]![0]!["goto"]!.AsArray();
        Assert.Contains("group_racket == 'refused'", entry[0]!["if"]!.GetValue<string>());
        Assert.NotNull(entry[^1]!["else"]);   // a regrouped NPC: none -> the offer
        foreach (var start in new[] { "offer", "again" })
        {
            var choices = nodes[start]!["flow"]![1]!["choices"]!.AsArray();
            Assert.Equal("paid", choices[0]!["goto"]!.GetValue<string>());
            Assert.Equal("refused", choices[1]!["goto"]!.GetValue<string>());
        }
        var pay = nodes["paid"]!["flow"]![0]!["events"]![0]!;
        Assert.Equal("tale.pay", pay["type"]!.GetValue<string>());
        Assert.Equal("protection", pay["id"]!.GetValue<string>());
        Assert.Equal(RacketRules.Fee, pay["amount"]!.GetValue<int>());
        var refuse = nodes["refused"]!["flow"]![0]!["events"]![0]!;
        Assert.Equal("tale.interact", refuse["type"]!.GetValue<string>());
        Assert.Equal("refused_protection", refuse["id"]!.GetValue<string>());
    }
}
