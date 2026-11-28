using System;
using System.IO;
using System.Linq;
using engine.tale;
using JoyceCode.Tests.engine.tale.bake;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-508 (TALE S3-e) acceptance, the roadmap's S3 done-when: one request goes from an NPC's
 * need to a quest and back into trust - in Ufyo (4095 NPCs), with the shipped storylets,
 * interactions and player requests, after half a game day of living.
 *
 * The quest entity and the conversation are game-layer ECS (S3-b, S3-c): the TestRunner does
 * not activate the root scene, so they are the owner's in-game check. This test drives the
 * same TaleManager calls they make. That the "help" it applies warms the requester's group's
 * greeting is pinned by GroupStandingTests.
 */
public class PlayerRequestAcceptanceTests : IClassFixture<ScenarioCompilerTests.RegistryFixture>
{
    private readonly ITestOutputHelper _out;
    public PlayerRequestAcceptanceTests(ScenarioCompilerTests.RegistryFixture _, ITestOutputHelper output) => _out = output;

    private static readonly DateTime T0 = new(2000, 1, 2, 6, 0, 0);


    [Fact]
    public void AHungryNpc_Asks_TheDeliveryIsAccepted_AndTrustHungerAndAFavourFollow()
    {
        var (cd, model, generate) = LiveSocialPerfTests._ufyo();
        var tm = ShippedInteractions.Manager();
        tm.Initialize(LiveSocialPerfTests._shipped());
        string json = File.ReadAllText(Path.Combine(ShippedInteractions.RepoRoot(), "models", "nogame.player-requests.json"));
        tm.PlayerRequests = new PlayerRequests(tm, PlayerRequestRegistry.FromJson(json));
        tm.PopulateClusterWith(cd.Index, model, T0, _ => generate());

        // Live until the evening, as the game does between social ticks.
        var now = T0;
        for (; now < T0.AddHours(12); now = now.AddMinutes(10))
        {
            tm.CatchUpCluster(cd.Index, now);
            tm.TickLiveSocial(now, int.MaxValue);
        }

        // The need: someone in the real population is hungry enough to ask, and the city has a diner.
        var asking = tm.GetNpcsInCluster(cd.Index)
            .Select(n => (Npc: n, Offer: tm.FindPlayerOffer(n.NpcId, now)))
            .Where(x => x.Offer?.Type == "food_delivery")
            .OrderBy(x => x.Npc.NpcId)
            .ToList();
        Assert.NotEmpty(asking);
        var (npc, offer) = asking[0];
        Assert.Equal("Eat", model.GetLocation(offer.PickupLocationId).ShopType);
        Assert.Equal(npc.HomeLocationId, offer.DeliverLocationId);
        float hungerBefore = npc.Properties["hunger"];
        Assert.False(PlayerTrust.Knows(npc));

        // The quest: accepted, then delivered within the deadline.
        var request = tm.AcceptPlayerOffer(npc.NpcId, offer.Type, now);
        Assert.NotNull(request);
        Assert.Null(tm.FindPlayerOffer(npc.NpcId, now));   // it does not ask twice
        var deliveredAt = now.AddMinutes(45);
        Assert.True(deliveredAt < request.Deadline);
        Assert.True(tm.CompletePlayerRequest(request, deliveredAt));

        // Back into trust: the full help from first contact, fed, a favour owed.
        Assert.Equal(PlayerTrust.FirstContact + 0.4f * (1f - PlayerTrust.FirstContact), PlayerTrust.Get(npc), 3);
        Assert.Equal(Math.Max(0f, hungerBefore - 0.5f), npc.Properties["hunger"], 3);
        Assert.Equal(1f, npc.Properties["player_fact.helped_me"]);
        Assert.Equal(1f, PlayerFavours.Count(npc, PlayerFavours.Done));
        Assert.True(npc.HasPlayerDeviation);
        Assert.Equal(1, tm.GetPlayerStanding(cd.Index, deliveredAt).Inputs.FavourDirections);

        _out.WriteLine($"{asking.Count} NPCs ask for food at {now:HH:mm}; NPC {npc.NpcId} ({npc.Role}) " +
                       $"hunger {hungerBefore:F2} -> {npc.Properties["hunger"]:F2}, trust {PlayerTrust.Get(npc):F2}");
    }
}
