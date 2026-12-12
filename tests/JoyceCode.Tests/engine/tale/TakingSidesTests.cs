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
 * TALE S5-e1a (KAR-558, plan TALE-S5-SURFACING.md §11): the player is asked to take sides. Two groups
 * at war, the player Entangled and liked by both: a member of one asks the player to pay towards the
 * fight against the other. Who asks and when (§11.1), the day's choice (§11.2), what paying does to
 * the war (§11.4), and the content.
 */
public class TakingSidesTests
{
    private const int Cluster = 5;
    private const int A = 1, B = 2;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private const string StoryletsJson = """
    [
      { "id": "idle", "roles": ["worker", "merchant", "drifter"], "duration_minutes": 600, "location": "current" },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current", "tags": ["fallback"] },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current", "tags": ["fallback"] }
    ]
    """;

    private static string Models() => Path.Combine(ShippedInteractions.RepoRoot(), "models");

    private static PlayerRequestRegistry ShippedRequests() =>
        PlayerRequestRegistry.FromJson(File.ReadAllText(Path.Combine(Models(), "nogame.player-requests.json")));

    private static InteractionTypeRegistry ShippedInteractionTypes()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var registry = new InteractionTypeRegistry();
        foreach (var node in JsonNode.Parse(File.ReadAllText(Path.Combine(Models(), "nogame.interactions.json")))!.AsArray())
        {
            var def = JsonSerializer.Deserialize<InteractionTypeDefinition>(node!.ToJsonString(), options);
            registry.Add(def!.Id, def);
        }
        registry.FinalizeOrder();
        return registry;
    }

    private static int Id(int i) => NpcSchedule.MakeNpcId(Cluster, i);


    /*
     * Members 0 and 1 are group A ("the Rusted Syndicate"), 2 and 3 group B ("the Copper Hands"), at
     * war (tension 0.8). The player is known to all four at trust 0.35 and is Entangled.
     */
    private static TaleManager Setup(float tension = 0.8f, float trust = 0.35f)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tale-s5e-" + Guid.NewGuid().ToString("N"));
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
        tm.PlayerInteractions = new PlayerInteractions(tm, ShippedInteractionTypes());
        tm.PlayerRequests = new PlayerRequests(tm, ShippedRequests());

        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = Vector3.Zero, EntryPosition = Vector3.Zero });
        model.BuildIndex();
        string[] roles = { "drifter", "worker", "drifter", "merchant" };
        tm.PopulateClusterWith(Cluster, model, T0, _ => roles.Select((r, i) => new NpcSchedule
        {
            NpcId = Id(i), NpcIndex = i, ClusterIndex = Cluster, Seed = i, Role = r,
            HomeLocationId = 1, CurrentLocationId = 1, HomePosition = Vector3.Zero,
            Properties = new Dictionary<string, float>(), Trust = new Dictionary<int, float>(),
        }).ToList());

        var social = tm.GetOrCreateSocialState(Cluster);
        social.Groups.Clear();
        social.Groups[A] = new RuntimeGroup { GroupId = A, Type = "criminal", Name = "Rusted Syndicate",
            MemberIds = new List<int> { Id(0), Id(1) }, Authored = true };
        social.Groups[B] = new RuntimeGroup { GroupId = B, Type = "criminal", Name = "Copper Hands",
            MemberIds = new List<int> { Id(2), Id(3) }, Authored = true };
        social.Relations.Grow(A, B, tension, 0f, T0);

        for (int i = 0; i < 4; i++)
        {
            var s = tm.GetSchedule(Id(i));
            s.GroupId = i < 2 ? A : B;
            s.CurrentStorylet = "idle";
            s.Properties["fear"] = 0.3f;
            s.Properties["hunger"] = 0.1f;
            s.Properties["fatigue"] = 0.1f;
            tm.ApplyPlayerTrust(s, trust - PlayerTrust.FirstContact, T0);
        }
        tm.StandingOverride = StandingLevel.Entangled;
        return tm;
    }


    [Fact]
    public void AMemberOfAGroupAtWar_AsksAnEntangledPlayer_ToPayAgainstTheRival()
    {
        var tm = Setup();
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.NotNull(offer);
        Assert.Equal("side_pay", offer.Type);
        Assert.True(offer.IsTakeSides);
        Assert.Equal(B, offer.RivalGroupId);
        Assert.Equal(60, offer.Amount);

        // Both directions: a member of B asks against A.
        var other = tm.FindPlayerOffer(Id(2), T0);
        Assert.Equal(("side_pay", A), (other?.Type, other?.RivalGroupId ?? -1));
    }


    [Fact]
    public void NoAsk_BelowEntangled_WithoutAWar_OrWhenTheRivalDislikesThePlayer()
    {
        var tm = Setup();
        tm.StandingOverride = StandingLevel.Connected;
        Assert.False(tm.FindPlayerOffer(Id(0), T0) is { IsTakeSides: true });

        Assert.False(Setup(tension: 0.4f).FindPlayerOffer(Id(0), T0) is { IsTakeSides: true });

        // B's members fear the player: nothing to lose with B, no dilemma.
        var feared = Setup();
        foreach (int i in new[] { 2, 3 })
            feared.ApplyPlayerTrust(feared.GetSchedule(Id(i)), -0.3f, T0);
        Assert.False(feared.FindPlayerOffer(Id(0), T0) is { IsTakeSides: true });

        // The asker itself must trust the player (S3's gate).
        var stranger = Setup(trust: 0.2f);
        Assert.False(stranger.FindPlayerOffer(Id(0), T0) is { IsTakeSides: true });
    }


    [Fact]
    public void OnceTheGroupAsked_NoMemberAsksAgainThatDay_ButTheRivalStillCan()
    {
        var tm = Setup();
        tm.DeclinePlayerOffer(Id(0), "side_pay", T0);

        Assert.False(tm.FindPlayerOffer(Id(1), T0) is { IsTakeSides: true });     // A asked today
        Assert.True(tm.FindPlayerOffer(Id(2), T0) is { IsTakeSides: true });      // the dilemma
        Assert.True(tm.FindPlayerOffer(Id(1), T0.AddDays(1)) is { IsTakeSides: true });

        // Refusing is a refused favour, as a trust-gated decline is.
        Assert.Equal(1f, PlayerFavours.Count(tm.GetSchedule(Id(0)), PlayerFavours.Refused));
    }


    [Fact]
    public void TheDaysAsk_IsStableWithinADay_AndVariesAcrossDays()
    {
        Assert.Equal(SideRules.Choose(7, T0, 3), SideRules.Choose(7, T0.AddHours(6), 3));
        var seen = Enumerable.Range(0, 30).Select(d => SideRules.Choose(7, T0.AddDays(d), 3)).ToHashSet();
        Assert.Equal(3, seen.Count);
        Assert.All(Enumerable.Range(0, 30), d => Assert.InRange(SideRules.Choose(d, T0, 4), 0, 3));
        Assert.Equal(0, SideRules.Choose(7, T0, 1));
    }


    [Fact]
    public void Paying_TipsTheWar_AndIsAFavourToTheAsker()
    {
        var tm = Setup();
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.True(tm.PlayerRequests.CompleteTakeSides(offer, T0));

        Assert.Equal(0.4f, tm.GetSchedule(Id(2)).Properties["fear"], 3);     // B: +0.1
        Assert.Equal(0.4f, tm.GetSchedule(Id(3)).Properties["fear"], 3);
        Assert.Equal(0.25f, tm.GetSchedule(Id(1)).Properties["fear"], 3);    // A: -0.05
        Assert.Equal(0.9f, tm.GetSocialState(Cluster).Relations.Get(A, B, T0).Tension, 3);
        Assert.Equal(1f, PlayerFavours.Count(tm.GetSchedule(Id(0)), PlayerFavours.Done));
        Assert.False(tm.FindPlayerOffer(Id(1), T0) is { IsTakeSides: true });     // A asked today

        // B dissolved meanwhile: the asker still gets its favour, nobody else is touched.
        var gone = Setup();
        var late = gone.FindPlayerOffer(Id(0), T0);
        gone.GetSocialState(Cluster).Groups.Remove(B);
        Assert.True(gone.PlayerRequests.CompleteTakeSides(late, T0));
        Assert.Equal(0.3f, gone.GetSchedule(Id(2)).Properties["fear"], 3);
        Assert.Equal(0.3f, gone.GetSchedule(Id(1)).Properties["fear"], 3);
        Assert.Equal(1f, PlayerFavours.Count(gone.GetSchedule(Id(0)), PlayerFavours.Done));
    }


    [Fact]
    public void ThePayment_IsFundWar_TakenOnlyWithTheCash()
    {
        var tm = Setup();
        var session = new ConversationSession(Id(0), "tale.generic");
        int cash = 50;
        Assert.False(PlayerConversation.Pay(tm, session, SideRules.PayInteraction, 60, ref cash, T0));
        Assert.Equal(50, cash);
        cash = 100;
        float before = PlayerTrust.Get(tm.GetSchedule(Id(0)));
        Assert.True(PlayerConversation.Pay(tm, session, SideRules.PayInteraction, 60, ref cash, T0));
        Assert.Equal(40, cash);
        Assert.True(PlayerTrust.Get(tm.GetSchedule(Id(0))) > before);
        Assert.Contains(SideRules.PayInteraction, PlayerConversation.PaymentInteractions);
    }


    [Fact]
    public void ATakeSidesAsk_IsSurfacedOnlyAtEntangled_AndCountsAsGated()
    {
        var tm = Setup();
        var o = new Opportunity(OpportunityKind.Request, Id(0), 5f, "test", "side_pay");
        var traits = tm.TraitsOf(o);
        Assert.True(traits.TakeSides);
        Assert.True(traits.TrustGated);
        Assert.False(SurfacingBudget.Allowed(StandingLevel.Connected, o, traits));
        Assert.True(SurfacingBudget.Allowed(StandingLevel.Entangled, o, traits));

        var def = ShippedRequests().Get("side_pay");
        Assert.True(def.IsGated && def.IsTakeSides && !def.IsTrustGated);
        Assert.Null(tm.AcceptPlayerOffer(Id(0), "side_pay", T0));      // paid, never accepted as a quest
    }


    // ---- the content ----

    public static IEnumerable<object[]> Scripts() => new[]
    {
        "tale.generic.json", "tale.tag.routine.json", "tale.role.merchant.json", "tale.role.worker.json",
        "tale.role.drifter.json", "tale.role.authority.json", "tale.role.socialite.json"
    }.Select(f => new object[] { f });


    [Theory]
    [MemberData(nameof(Scripts))]
    public void EveryScript_RoutesTheAsk_AndPaysTheRegistrysAmount(string file)
    {
        var script = JsonNode.Parse(File.ReadAllText(Path.Combine(Models(), "tale", "conversations", file)))!;
        var nodes = script["nodes"]!;
        var branches = nodes["entry"]!["flow"]!.AsArray().First(s => s!["goto"] != null)!["goto"]!.AsArray();
        Assert.Contains(branches, b => (string)b!["goto"] == "offer_side_pay"
                                       && ((string)b["if"]).Contains("'side_pay'"));

        int amount = ShippedRequests().Get("side_pay").Amount;
        string ask = nodes["offer_side_pay"]!.ToJsonString();
        var conditions = nodes["offer_side_pay"]!["flow"]!.AsArray().Where(s => s!["choices"] != null)
            .SelectMany(s => s!["choices"]!.AsArray()).Select(c => (string)c!["condition"]).ToList();
        Assert.Contains($"props.player.cash >= {amount}", conditions);
        Assert.Contains($"props.player.cash < {amount}", conditions);
        Assert.Contains("{props.npc.offer.rival_name}", ask);
        Assert.Contains("{props.npc.offer.benefit}", ask);
        Assert.Contains("\"tale.side.pay\"", nodes["offer_side_pay_yes"]!.ToJsonString());
        Assert.Contains("\"tale.request.decline\"", nodes["offer_side_no"]!.ToJsonString());
        Assert.DoesNotContain("tale.request.decline", nodes["offer_side_pay_short"]!.ToJsonString());
    }
}
