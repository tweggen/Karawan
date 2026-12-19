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
      { "id": "raid_rival", "roles": ["drifter"], "weight": 0.0, "duration_minutes": 40, "location": "current",
        "preconditions": { "anger": { "min": 2.0 } } },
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
        // S5-e2: B's hangout 300 m east, A's 250 m north, a venue only 100 m off.
        model.Locations.Add(new Location { Id = 2, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(300, 0, 0), EntryPosition = new Vector3(300, 0, 1) });
        model.Locations.Add(new Location { Id = 3, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(0, 0, 250), EntryPosition = new Vector3(0, 0, 251) });
        model.Locations.Add(new Location { Id = 4, Type = "social_venue", ShopType = "Drink",
            Position = new Vector3(100, 0, 0), EntryPosition = new Vector3(100, 0, 1) });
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
            MemberIds = new List<int> { Id(0), Id(1) }, Authored = true, HangoutLocationId = 3 };
        social.Groups[B] = new RuntimeGroup { GroupId = B, Type = "criminal", Name = "Copper Hands",
            MemberIds = new List<int> { Id(2), Id(3) }, Authored = true, HangoutLocationId = 2 };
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
        // The paid ask unless a test says otherwise: the day's hashed choice changes with every new ask type.
        for (int i = 0; i < 4; i++) tm.PlayerRequests.SideOverride[Id(i)] = "side_pay";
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


    // ---- S5-e1b (KAR-563): the secret, the leak, the cost ----

    /** A Random that counts its draws. */
    private sealed class CountingRandom : Random
    {
        private readonly double _value;
        public int Draws;
        public CountingRandom(double value) => _value = value;
        public override double NextDouble() { Draws++; return _value; }
    }


    [Fact]
    public void Paying_LeavesTheAskerASecret_ThatLastsLeakDays()
    {
        var tm = Setup();
        var asker = tm.GetSchedule(Id(0));
        Assert.False(SideRules.HoldsSecret(asker, T0));
        Assert.True(tm.PlayerRequests.CompleteTakeSides(tm.FindPlayerOffer(Id(0), T0), T0));

        Assert.True(SideRules.HoldsSecret(asker, T0));
        Assert.True(SideRules.HoldsSecret(asker, T0.AddDays(SideRules.LeakDays - 0.1)));
        Assert.False(SideRules.HoldsSecret(asker, T0.AddDays(SideRules.LeakDays + 0.1)));
        Assert.True(asker.HasPlayerDeviation);     // a player fact: saved with the NPC
    }


    [Fact]
    public void ADeedLeaks_OnlyToAGroupAtWar_WithinLeakDays_AndDrawsOnlyThen()
    {
        var holder = new NpcSchedule { NpcId = 1, Properties = new() { [SideRules.FactSidedDay] = RacketRules.DayOf(T0) } };
        var stranger = new NpcSchedule { NpcId = 2, Properties = new() };

        var rng = new CountingRandom(0.1);
        Assert.True(SideRules.Leaks(holder, A, B, 0.6f, T0.AddDays(1), rng));
        Assert.Equal(1, rng.Draws);
        Assert.False(SideRules.Leaks(holder, A, B, 0.6f, T0.AddDays(1), new CountingRandom(0.9)));  // the chance

        var none = new CountingRandom(0.0);
        Assert.False(SideRules.Leaks(holder, A, B, 0.4f, T0, none));                    // not at war
        Assert.False(SideRules.Leaks(holder, A, A, 1f, T0, none));                      // its own group
        Assert.False(SideRules.Leaks(holder, A, -1, 1f, T0, none));                     // ungrouped
        Assert.False(SideRules.Leaks(holder, A, B, 1f, T0.AddDays(8), none));           // too late
        Assert.False(SideRules.Leaks(stranger, A, B, 1f, T0, none));                    // no secret
        Assert.Equal(0, none.Draws);
    }


    [Fact]
    public void FoundOut_TurnsTheRivalsWhoKnowThePlayer_Once_AndClearsTheSecret()
    {
        var tm = Setup();
        Assert.True(tm.PlayerRequests.CompleteTakeSides(tm.FindPlayerOffer(Id(0), T0), T0));
        var stranger = tm.GetSchedule(Id(3));
        stranger.Trust.Remove(PlayerTrust.Key);          // B's second member never met the player
        int raised = -1;
        tm.SideFoundOut += (asker, group, count) => raised = count;

        Assert.Equal(1, tm.FoundOut(tm.GetSchedule(Id(0)), B, T0.AddHours(3)));
        Assert.Equal(1, raised);
        var turned = tm.GetSchedule(Id(2));
        Assert.Equal(0.35f - 0.25f, PlayerTrust.Get(turned), 3);
        Assert.Equal(1f, turned.Properties[SideRules.FactSidedAgainst]);
        Assert.False(PlayerTrust.Knows(stranger));
        Assert.False(SideRules.HoldsSecret(tm.GetSchedule(Id(0)), T0.AddHours(3)));

        // A second leak the same day costs nothing more (the interaction's day cooldown).
        tm.FoundOut(tm.GetSchedule(Id(0)), B, T0.AddHours(4));
        Assert.Equal(0.10f, PlayerTrust.Get(turned), 3);
    }


    [Fact]
    public void ALiveMeeting_OfAnyMemberWithTheRival_LeaksTheGroupsSecret()
    {
        var tm = Setup();
        Assert.True(tm.PlayerRequests.CompleteTakeSides(tm.FindPlayerOffer(Id(0), T0), T0));
        tm.LeakChance = 1f;
        int found = 0;
        tm.SideFoundOut += (asker, group, _) => { Assert.Equal((Id(0), B), (asker, group)); found++; };

        // Not the asker: its groupmate meets a member of the rival group.
        tm.OnLiveEncounter(Cluster, tm.GetSchedule(Id(1)), tm.GetSchedule(Id(2)), T0.AddHours(1));
        tm.TickLiveSocial(T0.AddHours(1), int.MaxValue);
        Assert.Equal(1, found);
        Assert.False(SideRules.HoldsSecret(tm.GetSchedule(Id(0)), T0.AddHours(1)));

        // Found out once: the next meeting finds no secret.
        tm.OnLiveEncounter(Cluster, tm.GetSchedule(Id(0)), tm.GetSchedule(Id(3)), T0.AddHours(2));
        tm.TickLiveSocial(T0.AddHours(2), int.MaxValue);
        Assert.Equal(1, found);

        // Groupmates among themselves leak nothing.
        var calm = Setup();
        Assert.True(calm.PlayerRequests.CompleteTakeSides(calm.FindPlayerOffer(Id(0), T0), T0));
        calm.LeakChance = 1f;
        calm.OnLiveEncounter(Cluster, calm.GetSchedule(Id(0)), calm.GetSchedule(Id(1)), T0.AddHours(1));
        calm.TickLiveSocial(T0.AddHours(1), int.MaxValue);
        Assert.True(SideRules.HoldsSecret(calm.GetSchedule(Id(0)), T0.AddHours(1)));
    }


    [Fact]
    public void TheRivalsFighters_HuntTheTraitor_UntilTheyTrustThePlayerAgain()
    {
        var fighter = FightStyles.Brawl;
        FightStyle peaceful = null;
        NpcSchedule Turned(float trust, float fear = 0.3f) => new()
        {
            NpcId = 9, Properties = new() { ["fear"] = fear, [SideRules.FactSidedAgainst] = 1f },
            Trust = new Dictionary<int, float> { [PlayerTrust.Key] = trust }
        };
        Assert.True(ConfrontationRules.HoldsGrudge(Turned(0.10f), fighter));
        Assert.True(ConfrontationRules.HoldsGrudge(Turned(0.29f), fighter));
        Assert.False(ConfrontationRules.HoldsGrudge(Turned(0.30f), fighter));      // won back
        Assert.False(ConfrontationRules.HoldsGrudge(Turned(0.10f), peaceful));
        Assert.False(ConfrontationRules.HoldsGrudge(Turned(0.10f, fear: 0.6f), fighter));
        // Without the betrayal, 0.10 is no grudge (a hit needs 0.05 or below).
        var plain = Turned(0.10f);
        plain.Properties.Remove(SideRules.FactSidedAgainst);
        Assert.False(ConfrontationRules.HoldsGrudge(plain, fighter));
    }


    [Fact]
    public void ABetrayal_IsRetoldAsTakesSides()
    {
        Assert.Contains("takes_sides", PlayerGossip.HeardFacts);
        var teller = new NpcSchedule { NpcId = 1, Properties = new() { [SideRules.FactSidedAgainst] = 1f },
            Trust = new Dictionary<int, float> { [PlayerTrust.Key] = 0.1f } };
        var listener = new NpcSchedule { NpcId = 2, Properties = new() };
        var settings = new GossipSettings { FactTell = 1f };
        Assert.True(PlayerGossip.Tell(teller, listener, 0.8f, T0, new Random(1), settings));
        Assert.Contains("takes_sides", listener.Hearsay.Facts);
    }


    // ---- S5-e2 (KAR-564): drive and inform ----

    [Fact]
    public void ADrifterAsksForADrive_ToTheRivalsHangout_AndAnyoneForALookAtIt()
    {
        var tm = Setup();
        tm.PlayerRequests.SideOverride[Id(0)] = "side_drive";
        var drive = tm.FindPlayerOffer(Id(0), T0);
        Assert.Equal(("side_drive", 2, B), (drive?.Type, drive?.DeliverLocationId ?? -1, drive?.RivalGroupId ?? -1));
        Assert.Equal("their place", drive.DeliverPhrase);

        tm.PlayerRequests.SideOverride[Id(1)] = "side_inform";
        var look = tm.FindPlayerOffer(Id(1), T0);
        Assert.Equal(("side_inform", 2, 3), (look?.Type, look?.PickupLocationId ?? -1, look?.DeliverLocationId ?? -1));

        // A worker does not raid: no drive from it.
        tm.PlayerRequests.SideOverride[Id(1)] = "side_drive";
        Assert.False(tm.FindPlayerOffer(Id(1), T0) is { IsTakeSides: true, Type: "side_drive" });

        // Their place only 100 m off: a step, not a drive - no drive, and no look either (A's is 250 m from it, still fine).
        tm.GetSocialState(Cluster).Groups[B].HangoutLocationId = 4;
        Assert.False(tm.FindPlayerOffer(Id(0), T0) is { Type: "side_drive" });
    }


    [Fact]
    public void ADriveAccepted_CarriesTheRival_AndItsEndTipsTheWar_AndTheRaiderRaids()
    {
        var tm = Setup();
        tm.PlayerRequests.SideOverride[Id(0)] = "side_drive";
        var request = tm.AcceptPlayerOffer(Id(0), "side_drive", T0);
        Assert.NotNull(request);
        Assert.Equal((B, 2, (int?)null), (request.RivalGroupId, request.DeliverLocationId, request.PoolRequestId));
        Assert.False(tm.FindPlayerOffer(Id(1), T0) is { IsTakeSides: true });     // A asked today

        // Saved and loaded with the quest.
        var data = global::nogame.quests.Request.RequestQuestData.From(request, isLift: true);
        Assert.Equal(B, data.ToPlayerRequest().RivalGroupId);
        Assert.Equal(-1, default(global::nogame.quests.Request.RequestQuestData).ToPlayerRequest().RivalGroupId);

        Assert.True(tm.CompletePlayerRequest(data.ToPlayerRequest(), T0.AddMinutes(30)));
        Assert.Equal(0.4f, tm.GetSchedule(Id(2)).Properties["fear"], 3);
        Assert.Equal(1f, PlayerFavours.Count(tm.GetSchedule(Id(0)), PlayerFavours.Done));
        Assert.True(SideRules.HoldsSecret(tm.GetSchedule(Id(0)), T0.AddMinutes(30)));
        Assert.Equal("raid_rival", tm.GetSchedule(Id(0)).ArcStack.PendingInterruptStorylet);
        Assert.True(tm.PlayerRequests.Registry.Get("side_drive").SeenAtDelivery);
    }


    [Fact]
    public void ALookAtTheirPlace_ByAWorker_TipsTheWar_ButRaidsNot_AndAnOldSavePaysTheFavourOnly()
    {
        var tm = Setup();
        tm.PlayerRequests.SideOverride[Id(1)] = "side_inform";
        var request = tm.AcceptPlayerOffer(Id(1), "side_inform", T0);
        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(40)));
        Assert.Equal(0.4f, tm.GetSchedule(Id(3)).Properties["fear"], 3);
        Assert.Null(tm.GetSchedule(Id(1)).ArcStack.PendingInterruptStorylet);          // a worker does not raid

        var old = Setup();
        old.PlayerRequests.SideOverride[Id(1)] = "side_inform";
        var accepted = old.AcceptPlayerOffer(Id(1), "side_inform", T0);
        Assert.True(old.CompletePlayerRequest(accepted with { RivalGroupId = -1 }, T0.AddMinutes(40)));
        Assert.Equal(0.3f, old.GetSchedule(Id(3)).Properties["fear"], 3);
        Assert.False(SideRules.HoldsSecret(old.GetSchedule(Id(1)), T0.AddMinutes(40)));
        Assert.Equal(1f, PlayerFavours.Count(old.GetSchedule(Id(1)), PlayerFavours.Done));
    }


    [Fact]
    public void InterruptNpc_OnlyForAStoryletItsRoleMayRun()
    {
        var tm = Setup();
        Assert.True(tm.InterruptNpc(Id(0), "raid_rival", T0));
        Assert.Equal(InterruptScope.Replace, tm.GetSchedule(Id(0)).ArcStack.PendingInterruptScope);
        Assert.False(tm.InterruptNpc(Id(1), "raid_rival", T0));       // a worker
        Assert.False(tm.InterruptNpc(Id(0), "no_such_storylet", T0));
    }


    // ---- S5-e3 (KAR-565): the fight ----

    [Fact]
    public void TheTarget_IsARivalThePlayerKnows_TheAskerTrustsLeast()
    {
        var tm = Setup();
        var asker = tm.GetSchedule(Id(0));
        Assert.Equal(Id(2), tm.SideTargetOf(asker, B).NpcId);                 // both known, no trust: the lower id
        asker.Trust[Id(2)] = 0.6f;
        asker.Trust[Id(3)] = 0.1f;
        Assert.Equal(Id(3), tm.SideTargetOf(asker, B).NpcId);                 // the one it trusts least
        tm.GetSchedule(Id(3)).Trust.Remove(PlayerTrust.Key);
        tm.GetSchedule(Id(3)).Properties.Clear();
        tm.GetSchedule(Id(3)).HasPlayerDeviation = false;
        Assert.Equal(Id(2), tm.SideTargetOf(asker, B).NpcId);                 // a name the player has met first
        Assert.Null(tm.SideTargetOf(asker, 99));
    }


    [Fact]
    public void AFightAsk_NamesItsTarget_AndThePunchIsTheLesson()
    {
        var tm = Setup();
        tm.NameProvider = n => n.NpcId == Id(2) ? "Mara Okafor" : "X Y";
        tm.PlayerRequests.SideOverride[Id(0)] = "side_fight";
        var offer = tm.FindPlayerOffer(Id(0), T0);
        Assert.Equal(("side_fight", Id(2), "Mara Okafor"), (offer?.Type, offer?.TargetNpcId ?? -1, offer?.PickupPhrase));
        Assert.False(string.IsNullOrEmpty(offer.DeliverPhrase));              // where she is

        var request = tm.AcceptPlayerOffer(Id(0), "side_fight", T0);
        Assert.Equal((Id(2), B), (request.TargetNpcId, request.RivalGroupId));
        var data = global::nogame.quests.Request.RequestQuestData.From(request);
        Assert.Equal(Id(2), data.ToPlayerRequest().TargetNpcId);
        Assert.Equal(-1, default(global::nogame.quests.Request.RequestQuestData).ToPlayerRequest().TargetNpcId);

        // The punch raises PlayerInteracted, which the quest reads; a chat does not teach a lesson.
        var seen = new List<(int, string)>();
        tm.PlayerInteracted += (npc, id) => seen.Add((npc, id));
        tm.ApplyPlayerInteraction(Id(2), "assault", T0.AddMinutes(10));
        Assert.Contains((Id(2), "assault"), seen);
        Assert.True(SideRules.TeachesALesson("assault") && SideRules.TeachesALesson("lost_to_player"));
        Assert.False(SideRules.TeachesALesson("chat"));

        Assert.True(tm.CompletePlayerRequest(request, T0.AddMinutes(10)));
        Assert.Equal(0.3f + 0.25f + 0.05f, tm.GetSchedule(Id(2)).Properties["fear"], 3);   // +0.25 the punch, +0.05 the war
        Assert.True(SideRules.HoldsSecret(tm.GetSchedule(Id(0)), T0.AddMinutes(10)));
    }


    [Fact]
    public void ALapsedFight_ChangesNothing()
    {
        var tm = Setup();
        tm.PlayerRequests.SideOverride[Id(0)] = "side_fight";
        var request = tm.AcceptPlayerOffer(Id(0), "side_fight", T0);
        float trust = PlayerTrust.Get(tm.GetSchedule(Id(0)));
        tm.PlayerRequests.Lapse(request);
        Assert.Equal(trust, PlayerTrust.Get(tm.GetSchedule(Id(0))));
        Assert.Equal(0f, PlayerFavours.Count(tm.GetSchedule(Id(0)), PlayerFavours.Done));
        Assert.False(tm.GetSchedule(Id(0)).Properties.ContainsKey("player_fact.let_me_down"));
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

        // S5-e2: the quest asks, accepted through tale.request.accept.
        foreach (var type in new[] { "side_drive", "side_inform", "side_fight" })
        {
            Assert.Contains(branches, b => (string)b!["goto"] == "offer_" + type && ((string)b["if"]).Contains($"'{type}'"));
            Assert.Contains("{props.npc.offer.rival_name}", nodes["offer_" + type]!.ToJsonString());
            Assert.Contains("{props.npc.offer.benefit}", nodes["offer_" + type]!.ToJsonString());
        }
        Assert.Contains("\"tale.request.accept\"", nodes["offer_side_quest_yes"]!.ToJsonString());
        Assert.Contains("{props.npc.offer.target_name}", nodes["offer_side_fight"]!.ToJsonString());
        Assert.Contains("{props.npc.offer.target_place}", nodes["offer_side_fight"]!.ToJsonString());
    }


    [Theory]
    [MemberData(nameof(Scripts))]
    public void EveryScript_SaysItFoundOut_BeforeAnyOffer(string file)
    {
        var script = JsonNode.Parse(File.ReadAllText(Path.Combine(Models(), "tale", "conversations", file)))!;
        var nodes = script["nodes"]!;
        var targets = nodes["entry"]!["flow"]!.AsArray().First(s => s!["goto"] != null)!["goto"]!.AsArray()
            .Select(b => (string)b!["goto"]).ToList();
        int found = targets.IndexOf("sided_against");
        Assert.True(found >= 0);
        Assert.True(found < targets.IndexOf("offer_side_pay"));
        Assert.Contains("{props.npc.group_rival_name}", nodes["sided_against"]!.ToJsonString());
    }


    /**
     * KAR-607: with cash, a member of a criminal group would walk up with its racket before the
     * asker; a suspended racket (test.tale.rackets off) sends neither offer nor enforcement, and the
     * ask still comes.
     */
    [Fact]
    public void ASuspendedRacket_SendsNoOfferAndLeavesTheAsk()
    {
        var tm = Setup();
        var asker = tm.GetSchedule(Id(0));
        Assert.Equal(ApproachCode.Offer, tm.ApproachCodeOf(asker, T0, canPay: true));

        tm.Racket.Suspended = true;
        Assert.Equal(ApproachCode.None, tm.ApproachCodeOf(asker, T0, canPay: true));
        // A refused racket is not enforced either.
        asker.Properties[RacketRules.FactRefusedDay] = RacketRules.DayOf(T0);
        Assert.Equal(ApproachCode.None, tm.ApproachCodeOf(asker, T0, canPay: true));
        Assert.Equal("side_pay", tm.FindPlayerOffer(asker.NpcId, T0)?.Type);
    }


    [Fact]
    public void AWalkUpsCodeNamesTheNpcAndWhyItComes()
    {
        Assert.Equal("125:ask", global::nogame.characters.citizen.ConfrontEvents.WalkUpCode(125, "ask"));
        Assert.Equal("269:racket", global::nogame.characters.citizen.ConfrontEvents.WalkUpCode(269, "racket"));
        Assert.Equal("7:none", global::nogame.characters.citizen.ConfrontEvents.WalkUpCode(7, null));
    }
}
