using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-504 (TALE S3-a): NPCs ask the player. An offer comes from an NPC's need or its own open
 * request; NPC claims win; the player's claim is −2; delivering applies help, feeds the NPC and
 * records a favour; failing applies let_down; "Not now" keeps the NPC quiet for a while.
 * Plan: docs/tale/plans/proposed/TALE-S3-NPCS-ASK.md.
 */
public class PlayerRequestsTests
{
    private const int Cluster = 5;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    /* Home 1; an Eat diner 2 farther away than a Drink bar 3 and an arcade 4; a street corner 5. */
    private static readonly Vector3 HomePos = new(0, 0, 0);

    private const string StoryletsJson = """
    [
      { "id": "idle", "roles": ["worker", "merchant"], "duration_minutes": 600, "location": "current" },
      { "id": "eat_out", "roles": ["worker"], "duration_minutes": 30, "location": "current",
        "preconditions": { "hunger": { "min": 2.0 } }, "postconditions": { "hunger": "-0.55" } },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current", "tags": ["fallback"] },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current", "tags": ["fallback"] }
    ]
    """;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "models", "nogame.player-requests.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }

    private static PlayerRequestRegistry ShippedRequests() =>
        PlayerRequestRegistry.FromJson(File.ReadAllText(Path.Combine(RepoRoot(), "models", "nogame.player-requests.json")));

    private static InteractionTypeRegistry ShippedInteractions()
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

    private static int Id(int i) => NpcSchedule.MakeNpcId(Cluster, i);


    private static TaleManager Setup(int homeId = 1, params (string Role, float Hunger)[] npcs)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tale-s3a-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var library = new StoryletLibrary();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.json"), StoryletsJson);
            library.LoadFromDirectory(dir);
        }
        finally { Directory.Delete(dir, true); }

        var tm = new TaleManager();
        tm.Initialize(library);
        tm.PlayerInteractions = new PlayerInteractions(tm, ShippedInteractions());
        tm.PlayerRequests = new PlayerRequests(tm, ShippedRequests());

        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = HomePos, EntryPosition = HomePos });
        model.Locations.Add(new Location { Id = 2, Type = "social_venue", ShopType = "Eat",
            Position = new Vector3(50, 0, 0), EntryPosition = new Vector3(50, 0, 1) });
        model.Locations.Add(new Location { Id = 3, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(10, 0, 0), EntryPosition = new Vector3(10, 0, 1) });
        model.Locations.Add(new Location { Id = 4, Type = "shop", ShopType = "Game2",
            Position = new Vector3(5, 0, 0), EntryPosition = new Vector3(5, 0, 1) });
        model.Locations.Add(new Location { Id = 5, Type = "street_segment",
            Position = new Vector3(0, 0, 20), EntryPosition = new Vector3(1, 0, 20) });
        // S3-d: two bars far enough for a lift, and a group hangout.
        model.Locations.Add(new Location { Id = 6, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(300, 0, 0), EntryPosition = new Vector3(300, 0, 1) });
        model.Locations.Add(new Location { Id = 7, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(400, 0, 0), EntryPosition = new Vector3(400, 0, 1) });
        model.Locations.Add(new Location { Id = 8, Type = "social_venue",
            Position = new Vector3(0, 0, 250), EntryPosition = new Vector3(0, 0, 251) });
        model.BuildIndex();

        if (npcs.Length == 0) npcs = new[] { ("worker", 0.5f) };
        tm.PopulateClusterWith(Cluster, model, T0, _ => npcs.Select((n, i) => new NpcSchedule
        {
            NpcId = Id(i), NpcIndex = i, ClusterIndex = Cluster, Seed = i, Role = n.Role,
            HomeLocationId = homeId, WorkplaceLocationId = 5, CurrentLocationId = 5,
            HomePosition = HomePos, CurrentWorldPosition = new Vector3(0, 0, 20),
            Properties = new Dictionary<string, float>(), Trust = new Dictionary<int, float>(),
        }).ToList());

        // The warm-up has run; pin the state each test starts from.
        for (int i = 0; i < npcs.Length; i++)
        {
            var s = tm.GetSchedule(Id(i));
            s.CurrentStorylet = "idle";
            s.Properties["hunger"] = npcs[i].Hunger;
        }
        return tm;
    }


    [Fact]
    public void AHungryWorker_OffersADelivery_FromTheDiner_ToItsHome()
    {
        var tm = Setup();
        var offer = tm.FindPlayerOffer(Id(0), T0);

        Assert.NotNull(offer);
        Assert.Equal("food_delivery", offer.Type);
        Assert.Null(offer.PoolRequestId);
        Assert.Equal(2, offer.PickupLocationId);        // the Eat diner, never the nearer bar or arcade
        Assert.Equal(new Vector3(50, 0, 1), offer.PickupPosition);
        Assert.Equal("the diner", offer.PickupPhrase);
        Assert.Equal(1, offer.DeliverLocationId);
        Assert.Equal(HomePos, offer.DeliverPosition);
    }


    [Fact]
    public void NoOffer_BelowTheNeed_OrWhileEating_ButAnyRoleCanBeHungry()
    {
        Assert.Null(Setup(1, ("worker", 0.3f)).FindPlayerOffer(Id(0), T0));
        Assert.Equal("food_delivery", Setup(1, ("merchant", 0.9f)).FindPlayerOffer(Id(0), T0)?.Type);

        var tm = Setup();
        tm.GetSchedule(Id(0)).CurrentStorylet = "eat_out";
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));
    }


    [Fact]
    public void ATiredNpcOnItsWay_AsksForALiftHome_FromWhereItStands()
    {
        var tm = Setup(1, ("socialite", 0.1f));
        var npc = tm.GetSchedule(Id(0));
        npc.Properties["fatigue"] = 0.6f;
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));       // standing still: no lift

        npc.IsInTransit = true;
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.NotNull(offer);
        Assert.Equal("lift_home", offer.Type);
        Assert.Equal(-1, offer.PickupLocationId);         // picked up where it walks
        Assert.Equal(tm.GetWorldPosition(Id(0), T0), offer.PickupPosition);
        Assert.Equal(1, offer.DeliverLocationId);

        npc.Properties["hunger"] = 0.8f;                  // hungry too: food comes first (file order)
        Assert.Equal("food_delivery", tm.FindPlayerOffer(Id(0), T0)?.Type);
    }


    [Fact]
    public void ALift_EndsWithHelpLessFatigueAndAFavour()
    {
        var tm = Setup(1, ("worker", 0.1f));
        var npc = tm.GetSchedule(Id(0));
        npc.Properties["fatigue"] = 0.7f;
        npc.IsInTransit = true;

        var request = tm.AcceptPlayerOffer(Id(0), "lift_home", T0);
        Assert.Equal(T0.AddMinutes(90), request.Deadline);
        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(15)));

        Assert.Equal(0.49f, PlayerTrust.Get(npc), 3);
        Assert.Equal(0.5f, npc.Properties["fatigue"], 3);
        Assert.Equal(1f, PlayerFavours.Count(npc, PlayerFavours.Done));
    }


    [Fact]
    public void AStreetCornerHome_IsWhereItIsDelivered()
    {
        var tm = Setup(homeId: 5);
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.NotNull(offer);
        Assert.Equal(5, offer.DeliverLocationId);
        Assert.Equal(new Vector3(1, 0, 20), offer.DeliverPosition);
    }


    [Fact]
    public void AnNpcsClaim_Wins_AndAnOpenRequestIsOfferedEvenBelowTheNeed()
    {
        var tm = Setup(1, ("worker", 0.2f), ("merchant", 0.1f));
        var pool = tm.GetRequestPool(Cluster);
        int id = pool.EmitRequest(Id(0), "food_delivery", 1, 0.7f, T0.AddMinutes(60), "order_food", T0);

        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.NotNull(offer);
        Assert.Equal(id, offer.PoolRequestId);

        Assert.True(pool.ClaimRequest(id, Id(1)));     // a merchant takes it
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));
    }


    [Fact]
    public void Accepting_ClaimsTheOpenRequestForThePlayer_SoNoNpcAndNoDailyResolutionTakesIt()
    {
        var tm = Setup(1, ("worker", 0.2f));
        var pool = tm.GetRequestPool(Cluster);
        int id = pool.EmitRequest(Id(0), "food_delivery", 1, 0.7f, T0.AddMinutes(60), "order_food", T0);

        var request = tm.AcceptPlayerOffer(Id(0), "food_delivery", T0);

        Assert.NotNull(request);
        Assert.Equal(id, request.PoolRequestId);
        Assert.Equal(InteractionPool.PlayerClaimerId, pool.Requests[id].ClaimerId);
        Assert.DoesNotContain(pool.GetActiveRequests(T0), r => r.Id == id);   // what ResolveDaily walks
        Assert.False(pool.ClaimRequest(id, 99));
        Assert.Equal(T0.AddMinutes(180), request.Deadline);
        Assert.True(tm.GetSchedule(Id(0)).HasPlayerDeviation);
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));   // taken: it does not ask twice
    }


    [Fact]
    public void AcceptingANeed_EmitsARequestClaimedByThePlayer_WithItsRealEmissionTime()
    {
        var tm = Setup();
        var request = tm.AcceptPlayerOffer(Id(0), "food_delivery", T0);

        Assert.NotNull(request.PoolRequestId);
        var r = tm.GetRequestPool(Cluster).Requests[request.PoolRequestId.Value];
        Assert.Equal(InteractionPool.PlayerClaimerId, r.ClaimerId);
        Assert.Equal(T0, r.EmittedAt);
        Assert.Equal(Id(0), r.RequesterId);
    }


    [Fact]
    public void Delivering_AppliesHelp_FeedsTheNpc_RecordsAFavour_AndSignals()
    {
        var tm = Setup(1, ("worker", 0.7f));
        var request = tm.AcceptPlayerOffer(Id(0), "food_delivery", T0);
        var npc = tm.GetSchedule(Id(0));

        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(40)));

        // help from first contact: 0.15 + 0.4 · (1 − 0.15) = 0.49
        Assert.Equal(0.49f, PlayerTrust.Get(npc), 3);
        Assert.Equal(0.2f, npc.Properties["hunger"], 3);
        Assert.Equal(1f, PlayerFavours.Count(npc, PlayerFavours.Done));
        Assert.Equal(1f, npc.Properties["player_fact.helped_me"]);
        var signal = Assert.Single(tm.GetRequestPool(Cluster).GetSignalsForRequest(request.PoolRequestId!.Value));
        Assert.Equal(InteractionPool.PlayerClaimerId, signal.SourceNpcId);
        Assert.Empty(tm.GetRequestPool(Cluster).GetPendingRequests(T0.AddMinutes(41)));
    }


    [Fact]
    public void ASecondDelivery_InsideHelpsCooldown_CountsLess()
    {
        var tm = Setup(1, ("worker", 0.9f));
        var npc = tm.GetSchedule(Id(0));
        tm.CompletePlayerRequest(tm.AcceptPlayerOffer(Id(0), "food_delivery", T0), T0.AddMinutes(30));
        float first = PlayerTrust.Get(npc) - PlayerTrust.FirstContact;

        npc.Properties["hunger"] = 0.9f;
        float before = PlayerTrust.Get(npc);
        tm.CompletePlayerRequest(tm.AcceptPlayerOffer(Id(0), "food_delivery", T0.AddMinutes(200)), T0.AddMinutes(230));
        float second = PlayerTrust.Get(npc) - before;

        Assert.True(second > 0f && second < first * 0.5f, $"first {first}, second {second}");
        Assert.Equal(2f, PlayerFavours.Count(npc, PlayerFavours.Done));
    }


    [Fact]
    public void Failing_AppliesLetDown_AndNoFavour()
    {
        var tm = Setup();
        var request = tm.AcceptPlayerOffer(Id(0), "food_delivery", T0);
        var npc = tm.GetSchedule(Id(0));

        Assert.True(tm.FailPlayerRequest(request, request.Deadline));

        Assert.True(PlayerTrust.Get(npc) < PlayerTrust.FirstContact);
        Assert.Equal(0f, PlayerFavours.Count(npc, PlayerFavours.Done));
        Assert.Equal(1f, npc.Properties["player_fact.let_me_down"]);
    }


    [Fact]
    public void TheRequesterNeedNotBeLoaded_WhenTheDeliveryArrives()
    {
        var tm = Setup(1, ("worker", 0.7f));
        var request = tm.AcceptPlayerOffer(Id(0), "food_delivery", T0);

        tm.DepopulateCluster(Cluster);
        var kept = tm.GetSchedule(Id(0));
        Assert.NotNull(kept);                             // kept: the accept marked the contact
        Assert.Null(tm.GetRequestPool(Cluster));

        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(40)));
        Assert.Equal(1f, PlayerFavours.Count(kept, PlayerFavours.Done));
    }


    [Fact]
    public void NotNow_KeepsTheNpcQuiet_ForTwoGameHours()
    {
        var tm = Setup();
        tm.DeclinePlayerOffer(Id(0), "food_delivery", T0);

        Assert.Null(tm.FindPlayerOffer(Id(0), T0.AddMinutes(119)));
        Assert.NotNull(tm.FindPlayerOffer(Id(0), T0.AddMinutes(121)));
        Assert.False(tm.GetSchedule(Id(0)).IsKnownToPlayer);   // a low-stakes "no" changes nothing
    }


    #region KAR-514: the benefit, shown when the request is offered

    [Fact]
    public void TheBenefit_IsTheTrustGainAsItWouldBeApplied_AndAFavour()
    {
        var tm = Setup(1, ("worker", 0.7f));
        var offer = tm.FindPlayerOffer(Id(0), T0);

        // help from first contact: 0.4 · (1 − 0.15) = 0.34
        Assert.Equal("(+0.34 trust · a favour owed)", tm.PlayerRequests.BenefitOf(offer, T0));

        // Showing it twice changes nothing: the real delivery still gains the full 0.34.
        tm.PlayerRequests.BenefitOf(offer, T0);
        var npc = tm.GetSchedule(Id(0));
        tm.CompletePlayerRequest(tm.AcceptPlayerOffer(Id(0), "food_delivery", T0), T0.AddMinutes(30));
        Assert.Equal(0.49f, PlayerTrust.Get(npc), 3);

        // A second one inside help's cooldown shows the smaller gain it would really bring.
        npc.Properties["hunger"] = 0.9f;
        string second = tm.PlayerRequests.BenefitOf(tm.FindPlayerOffer(Id(0), T0.AddMinutes(200)), T0.AddMinutes(200));
        Assert.StartsWith("(+0.0", second);
    }


    [Fact]
    public void TheBenefit_NamesTheGroupThatWillHearOfIt()
    {
        var tm = Setup(1, ("worker", 0.7f));
        tm.GetSchedule(Id(0)).GroupId = 4;
        tm.GetOrCreateSocialState(Cluster).Groups[4] = new RuntimeGroup
        {
            GroupId = 4, Name = "Yellowjackets", MemberIds = new List<int> { Id(0) }
        };
        Assert.Equal("(+0.34 trust · the Yellowjackets will hear of it · a favour owed)",
            tm.PlayerRequests.BenefitOf(tm.FindPlayerOffer(Id(0), T0), T0));
    }

    #endregion


    #region S3-d: the trust-gated lift

    /* Desperate (0.4·0.3 + 0.3·1 + 0.2·0.5 + 0.1·0.5 = 0.57), not hungry enough for food, standing still. */
    private static void _makeDesperate(NpcSchedule npc)
    {
        npc.Properties["hunger"] = 0.3f;
        npc.Properties["wealth"] = 0f;
        npc.Properties["anger"] = 0.5f;
        npc.Properties["health"] = 0.5f;
    }


    [Fact]
    public void ADesperateStranger_DoesNotAsk_SomeoneWhoTrustsThePlayer_Does()
    {
        var tm = Setup(1, ("worker", 0.3f));
        var npc = tm.GetSchedule(Id(0));
        _makeDesperate(npc);
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));
        Assert.Null(tm.AcceptPlayerOffer(Id(0), "help_request", T0));

        tm.ApplyPlayerTrust(npc, 0.2f, T0);                   // 0.15 + 0.2 = 0.35 >= 0.3
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.NotNull(offer);
        Assert.Equal("help_request", offer.Type);
        Assert.Equal(6, offer.DeliverLocationId);            // the nearest bar at least 150 m away
        Assert.Equal("a bar", offer.DeliverPhrase);
        Assert.Equal(tm.GetWorldPosition(Id(0), T0), offer.PickupPosition);
    }


    [Fact]
    public void HisGroupsStanding_OpensTheGate_AndTakesHimToTheHangout()
    {
        var tm = Setup(1, ("worker", 0.3f), ("worker", 0.1f));
        var npc = tm.GetSchedule(Id(0));
        var mate = tm.GetSchedule(Id(1));
        _makeDesperate(npc);
        npc.GroupId = mate.GroupId = 4;
        tm.GetOrCreateSocialState(Cluster).Groups[4] = new RuntimeGroup
        {
            GroupId = 4, MemberIds = new List<int> { Id(0), Id(1) }, HangoutLocationId = 8
        };
        Assert.Null(tm.FindPlayerOffer(Id(0), T0));

        tm.ApplyPlayerInteraction(Id(1), "help", T0);         // helping a groupmate warms the group
        Assert.False(PlayerTrust.Knows(npc));
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.Equal("help_request", offer?.Type);
        Assert.Equal(8, offer.DeliverLocationId);
        Assert.Equal("my people", offer.DeliverPhrase);

        // A hangout within reach on foot is no lift: the bar instead.
        tm.GetOrCreateSocialState(Cluster).Groups[4].HangoutLocationId = 3;
        Assert.Equal(6, tm.FindPlayerOffer(Id(0), T0)?.DeliverLocationId);
    }


    [Fact]
    public void RefusingSomeoneInTrouble_CostsTrust_AndIsRemembered_ButIsNoFavourDirection()
    {
        var tm = Setup(1, ("worker", 0.3f));
        var npc = tm.GetSchedule(Id(0));
        _makeDesperate(npc);
        tm.ApplyPlayerTrust(npc, 0.2f, T0);
        float before = PlayerTrust.Get(npc);

        tm.DeclinePlayerOffer(Id(0), "help_request", T0);

        Assert.Equal(before - 0.08f, PlayerTrust.Get(npc), 3);
        Assert.Equal(1f, npc.Properties["player_fact.refused_me"]);
        Assert.Equal(1f, PlayerFavours.Count(npc, PlayerFavours.Refused));
        Assert.False(PlayerFavours.HasOwed(npc));
        Assert.Null(tm.FindPlayerOffer(Id(0), T0.AddMinutes(60)));   // quiet for a while
    }


    [Fact]
    public void ALiftForSomeoneInTrouble_EndsWithHelpAndLessAnger()
    {
        var tm = Setup(1, ("worker", 0.3f));
        var npc = tm.GetSchedule(Id(0));
        _makeDesperate(npc);
        tm.ApplyPlayerTrust(npc, 0.2f, T0);

        var request = tm.AcceptPlayerOffer(Id(0), "help_request", T0);
        Assert.Equal(6, request.DeliverLocationId);
        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(20)));

        Assert.Equal(0.3f, npc.Properties["anger"], 3);
        Assert.Equal(1f, PlayerFavours.Count(npc, PlayerFavours.Done));
        Assert.True(PlayerTrust.Get(npc) > 0.35f + 0.2f);
    }

    #endregion


    [Fact]
    public void FavourDirections_CountGroupsOwingFavours_NotRefusals()
    {
        NpcSchedule Npc(int i, int group, string fact) => new()
        {
            NpcId = Id(i), ClusterIndex = Cluster, GroupId = group,
            Properties = fact == null ? new() : new Dictionary<string, float> { [fact] = 1f },
            Trust = new Dictionary<int, float>()
        };
        var npcs = new[]
        {
            Npc(0, 7, PlayerFavours.Done), Npc(1, 7, PlayerFavours.Done),   // one group
            Npc(2, -1, PlayerFavours.Done),                                  // on its own
            Npc(3, 8, PlayerFavours.Refused),                                // a refusal: trust only
            Npc(4, 9, null),
        };

        var inputs = PlayerStandingLevel.Measure(npcs, Array.Empty<GroupStanding>(), new StandingThresholds());

        Assert.Equal(2, inputs.FavourDirections);
        Assert.NotEqual(StandingLevel.Entangled,
            PlayerStandingLevel.Evaluate(inputs, null, new StandingThresholds()));   // still needs S4's rival groups
    }


    [Fact]
    public void TheNewInteractionIds_ArePlayerOnly_SoTheBakeNeverSeesThem()
    {
        var registry = ShippedInteractions();
        foreach (var id in new[] { "encourage", "let_down" })
        {
            var def = registry.Get(id);
            Assert.NotNull(def);
            Assert.Null(def.ConditionClassName);
            Assert.NotNull(def.Player);
        }
    }


    [Fact]
    public void TheShippedRegistry_DescribesFoodDelivery()
    {
        var def = ShippedRequests().Get("food_delivery");
        Assert.NotNull(def);
        Assert.False(def.IsTrustGated);
        Assert.Null(def.Need.Roles);                    // anyone can be hungry
        Assert.Equal(0.35f, def.Need.Properties["hunger"].Min);
        Assert.Equal("social_venue", def.Pickup.Location);
        Assert.Equal("Eat", def.Pickup.ShopType);
        Assert.Equal(180f, def.DeadlineGameMinutes);
        Assert.Equal("help", def.OnSuccess.Interaction);
        Assert.True(def.OnSuccess.Favour);
        Assert.Equal("let_down", def.OnFail.Interaction);
        Assert.Null(def.OnDecline);
    }
}
