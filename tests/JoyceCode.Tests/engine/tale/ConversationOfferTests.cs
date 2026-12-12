using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using engine.narration;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-505 (TALE S3-b): the conversation offers what the NPC needs. Each of the five scripts
 * an asking NPC can reach routes its entry to the offer when there is one (after "hostile"
 * where the script has it), hides it while a request quest runs, and the offer nodes accept
 * or decline through tale.request.*. The desperate merchant's "put in a word" is now a small
 * encourage, not a full help (KAR-495).
 */
public class ConversationOfferTests
{
    public static IEnumerable<object[]> Scripts() => new[]
    {
        new object[] { "tale.generic.json" }, new object[] { "tale.tag.routine.json" },
        new object[] { "tale.role.merchant.json" }, new object[] { "tale.role.worker.json" },
        new object[] { "tale.role.drifter.json" },
    };


    private static JsonNode Script(string file) => JsonNode.Parse(File.ReadAllText(
        Path.Combine(ShippedInteractions.RepoRoot(), "models", "tale", "conversations", file)))!;


    /* Follows the entry node's conditional goto, as NarrationRunner would. A branch the
       evaluator cannot decide without the game (func.*) ends the walk: "past the offer". */
    private static string EntryTarget(string file, Dictionary<string, object> props)
    {
        var evaluator = new NarrationConditionEvaluator(key => props.GetValueOrDefault(key));
        foreach (var branch in Script(file)["nodes"]!["entry"]!["flow"]!.AsArray().First(s => s!["goto"] != null)!["goto"]!.AsArray())
        {
            if (branch!["else"] != null) return (string)branch["else"];
            string cond = (string)branch["if"];
            if (cond.Contains("func.")) return "(further)";
            if (evaluator.Evaluate(cond)) return (string)branch["goto"];
        }
        return null;
    }


    private static Dictionary<string, object> Props(string offer, bool busy = false, bool hit = false) => new()
    {
        ["npc.offer.type"] = offer,
        ["npc.offer.pickup"] = "the diner",
        ["player.has_delivery"] = busy ? "true" : "false",
        ["npc.player_fact.hit_me"] = hit ? 1f : 0f,
        ["npc.met_player"] = "true",
        ["npc.trust_player"] = 0.15f,
        ["npc.group_standing"] = 0f, ["npc.heard_weight"] = 0f, ["npc.heard_player"] = 0f,
        ["npc.heard_hurt_someone"] = 0f,
        ["npc.hunger"] = 0.3f, ["npc.anger"] = 0.3f, ["npc.fatigue"] = 0.3f, ["npc.has_group"] = "false",
        ["npc.group_at_war"] = "false", ["npc.group_rival_name"] = "",
    };


    /** TALE S4-e: a member of a group at war warns the player off its rival - after any offer. */
    [Theory]
    [MemberData(nameof(Scripts))]
    public void AMemberOfAGroupAtWar_WarnsThePlayerOff_AfterAnyOffer(string file)
    {
        var war = Props("");
        war["npc.group_at_war"] = "true";
        war["npc.group_rival_name"] = "the Rusted Syndicate";
        Assert.Equal("at_war", EntryTarget(file, war));

        var warWithOffer = Props("food_delivery");
        warWithOffer["npc.group_at_war"] = "true";
        Assert.Equal("offer_food", EntryTarget(file, warWithOffer));

        Assert.NotEqual("at_war", EntryTarget(file, Props("")));
        Assert.Contains("{props.npc.group_rival_name}", Script(file)["nodes"]!["at_war"]!.ToJsonString());
    }


    [Theory]
    [MemberData(nameof(Scripts))]
    public void AnOffer_RoutesToItsNode(string file)
    {
        Assert.Equal("offer_food", EntryTarget(file, Props("food_delivery")));
        Assert.Equal("offer_lift", EntryTarget(file, Props("lift_home")));
        Assert.Equal("offer_help", EntryTarget(file, Props("help_request")));
    }


    [Theory]
    [MemberData(nameof(Scripts))]
    public void NoOffer_OrARunningRequestQuest_RoutesPastIt(string file)
    {
        Assert.DoesNotContain(EntryTarget(file, Props("")), new[] { "offer_food", "offer_lift", "offer_help" });
        Assert.DoesNotContain(EntryTarget(file, Props("food_delivery", busy: true)), new[] { "offer_food", "offer_lift" });
    }


    [Theory]
    [InlineData("tale.generic.json")]
    [InlineData("tale.tag.routine.json")]
    [InlineData("tale.role.merchant.json")]
    public void SomeoneThePlayerHit_StaysHostile_EvenWhenInNeed(string file)
    {
        Assert.Equal("hostile", EntryTarget(file, Props("food_delivery", hit: true)));
    }


    [Theory]
    [MemberData(nameof(Scripts))]
    public void TheOfferNodes_AcceptTheirOwnRequest_OrDecline(string file)
    {
        var nodes = Script(file)["nodes"]!;
        string EventOf(string node) => nodes[node]!["flow"]!.AsArray()
            .Select(step => step!["events"]).First(e => e != null)!.AsArray()[0]!.ToJsonString();

        Assert.Contains("\"tale.request.accept\"", EventOf("offer_food_yes"));
        Assert.Contains("\"food_delivery\"", EventOf("offer_food_yes"));
        Assert.Contains("\"lift_home\"", EventOf("offer_lift_yes"));
        Assert.Contains("\"tale.request.decline\"", EventOf("offer_no"));
        Assert.Contains("\"help_request\"", EventOf("offer_help_yes"));
        Assert.Contains("\"tale.request.decline\"", EventOf("offer_help_no"));
        Assert.Contains("{props.npc.offer.destination}", nodes["offer_help"]!.ToJsonString());

        // KAR-514: every accepting choice shows what it brings; KAR-513 (b): a lift does not wait.
        Assert.Contains("{props.npc.offer.benefit}", nodes["offer_food"]!.ToJsonString());
        Assert.Contains("{props.npc.offer.benefit}", nodes["offer_lift"]!.ToJsonString());
        Assert.Contains("{props.npc.offer.benefit}", nodes["offer_help"]!.ToJsonString());
        Assert.DoesNotContain("wait right here", nodes["offer_lift_yes"]!.ToJsonString());
        Assert.Contains("{props.npc.offer.pickup}", nodes["offer_food"]!.ToJsonString());
    }


    [Fact]
    public void PuttingInAWord_IsEncouragement_NotHelp()
    {
        string merchant = Script("tale.role.merchant.json")["nodes"]!["helped"]!.ToJsonString();
        Assert.Contains("\"encourage\"", merchant);
        Assert.DoesNotContain("\"help\"", merchant);
    }
}
