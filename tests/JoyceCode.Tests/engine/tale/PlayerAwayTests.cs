using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using engine.tale;
using engine.tale.bake;
using nogame.testing;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S6-a (KAR-566; docs/tale/plans/done/TALE-S6-CROSS-CLUSTER.md §3.1-§3.7; owner D1-D6,
 * 2026-12-13): while the player is away from a city, what its NPCs think of the player fades toward
 * first contact, once, on the return. The leave and return rules (PlayerAwayTracker), the decay
 * (PlayerAway, TaleManager.DecayPlayerTrust), the saved stamp and the verbs' pure parts.
 */
public class PlayerAwayTests
{
    private const int CityA = 4;
    private const int CityB = 5;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);


    // --- the decay curve -------------------------------------------------------------------------

    [Fact]
    public void Decay_PullsTowardFirstContact_ByTheHalfLife()
    {
        Assert.Equal(1f, PlayerAway.Factor(0));
        Assert.Equal(0.5f, PlayerAway.Factor(7), 4);
        Assert.Equal(0.25f, PlayerAway.Factor(14), 4);

        // A helped NPC (0.55): 14 days leave 0.25, below Recognised's stay bound 0.26 ...
        Assert.Equal(0.25f, PlayerAway.Decay(0.55f, 14), 3);
        // ... 10 days leave 0.299, which still holds Recognised by hysteresis (review R2-2).
        Assert.Equal(0.299f, PlayerAway.Decay(0.55f, 10), 3);
        // Bad opinions fade too (D2): a hit grudge (0) climbs above 0.05 after about 4 days
        // (0.15 · (1 - f) > 0.05 needs f < 2/3: 7 · log2(1.5) = 4.1 days).
        Assert.True(PlayerAway.Decay(0f, 3.9) < 0.05f);
        Assert.True(PlayerAway.Decay(0f, 4.3) > 0.05f);
        // Never past first contact, from either side.
        Assert.Equal(PlayerTrust.FirstContact, PlayerAway.Decay(0.9f, 1000), 3);
        Assert.Equal(PlayerTrust.FirstContact, PlayerAway.Decay(0f, 1000), 3);
    }


    // --- the leave and return rules --------------------------------------------------------------

    private sealed class Store
    {
        public readonly Dictionary<int, DateTime?> Stamps = new();
        public readonly List<(int City, double Days)> Decays = new();

        public PlayerAwayTracker Tracker() => new(
            c => Stamps.TryGetValue(c, out var s) ? s : null,
            (c, at) => Stamps[c] = at,
            (c, away, _) => Decays.Add((c, away.TotalDays)));
    }


    [Fact]
    public void LeavingStamps_ReturningAfterAWhileDecaysOnce()
    {
        var s = new Store();
        var t = s.Tracker();
        t.Start(CityA, T0);
        Assert.Empty(s.Decays);

        t.MovedTo(-1, T0.AddMinutes(10));                  // out of the city
        Assert.Equal(T0.AddMinutes(10), s.Stamps[CityA]);
        t.MovedTo(CityB, T0.AddHours(1));                  // into another
        t.MovedTo(CityA, T0.AddMinutes(10).AddDays(3));    // back after three days

        Assert.Single(s.Decays);
        Assert.Equal((CityA, 3.0), (s.Decays[0].City, Math.Round(s.Decays[0].Days, 3)));
        Assert.Null(s.Stamps[CityA]);                      // cleared: a second reading decays nothing
        Assert.Equal(T0.AddMinutes(10).AddDays(3), s.Stamps[CityB]);   // B was left on the way back

        t.MovedTo(CityA, T0.AddDays(4));
        t.Tick(T0.AddDays(4));
        Assert.Single(s.Decays);
    }


    [Fact]
    public void AShortTrip_DecaysNothing_AndAStayClearsItsStamp()
    {
        var s = new Store();
        var t = s.Tracker();
        t.Start(CityA, T0);
        t.MovedTo(-1, T0);
        t.MovedTo(CityA, T0.AddHours(1));                  // under AwayMin: kept
        Assert.Empty(s.Decays);
        Assert.Equal(T0, s.Stamps[CityA]);

        t.Tick(T0.AddHours(2.5));                          // 1.5 h inside: not yet
        Assert.Equal(T0, s.Stamps[CityA]);
        t.Tick(T0.AddHours(3.5));                          // a stay of AwayMin inside clears it
        Assert.Null(s.Stamps[CityA]);
        Assert.Empty(s.Decays);
    }


    [Fact]
    public void EdgeCrossing_CountsFromTheFirstCrossing()
    {
        var s = new Store();
        var t = s.Tracker();
        t.Start(CityA, T0);
        t.MovedTo(-1, T0);                                 // out 1.9 h
        t.MovedTo(CityA, T0.AddHours(1.9));                // in: a short return, nothing yet
        Assert.Empty(s.Decays);
        t.MovedTo(-1, T0.AddHours(2.0));                   // out again soon after: the first stamp stays
        Assert.Equal(T0, s.Stamps[CityA]);
        t.MovedTo(CityA, T0.AddHours(3.9));                // the next return is a real one

        Assert.Single(s.Decays);
        Assert.Equal(TimeSpan.FromHours(3.9).TotalDays, s.Decays[0].Days, 4);   // from the first crossing
        Assert.Null(s.Stamps[CityA]);
    }


    [Fact]
    public void AShortReturnThenALongStay_CountsFromTheSecondLeave()
    {
        var s = new Store();
        var t = s.Tracker();
        t.Start(CityA, T0);
        t.MovedTo(-1, T0);
        t.MovedTo(CityA, T0.AddHours(1));                  // short return
        var leave = T0.AddDays(5);                         // stays five days (no tick: the leave decides)
        t.MovedTo(-1, leave);
        t.MovedTo(CityA, leave.AddDays(2));

        Assert.Single(s.Decays);
        Assert.Equal(2.0, s.Decays[0].Days, 3);            // time inside never counts as away (R2-1)
    }


    [Fact]
    public void AStampOnTheCityAtStart_CountsAsAReturn()
    {
        var s = new Store();
        s.Stamps[CityA] = T0;                              // left before the save
        var t = s.Tracker();
        t.Start(CityA, T0.AddDays(7));                     // loaded inside A
        Assert.Single(s.Decays);
        Assert.Equal(7.0, s.Decays[0].Days, 3);

        var s2 = new Store();
        s2.Stamps[CityA] = T0;
        s2.Tracker().Start(CityB, T0.AddDays(7));          // loaded elsewhere: A stays stamped
        Assert.Empty(s2.Decays);
        Assert.Equal(T0, s2.Stamps[CityA]);
    }


    // --- the decay in TaleManager ----------------------------------------------------------------

    private const string StoryletsJson = """
    [
      { "id": "idle_test", "roles": ["tester"], "duration_minutes": 30, "location": "current" },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current" }
    ]
    """;

    private static int Id(int city, int index) => NpcSchedule.MakeNpcId(city, index);

    private static TaleManager MakeManager()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tale-s6a-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var library = new StoryletLibrary();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.json"), StoryletsJson);
            library.LoadFromDirectory(dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        var tm = new TaleManager();
        tm.Initialize(library);
        return tm;
    }

    private static SpatialModel MakeModel()
    {
        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = new Vector3(10, 0, 10) });
        model.BuildIndex();
        return model;
    }

    private static Func<HashSet<int>, List<NpcSchedule>> Generator(int city, int count = 6) => skip =>
    {
        var list = new List<NpcSchedule>();
        for (int i = 0; i < count; i++)
        {
            if (skip != null && skip.Contains(i)) continue;
            list.Add(new NpcSchedule
            {
                NpcId = Id(city, i), NpcIndex = i, ClusterIndex = city, Seed = i, Role = "tester",
                HomeLocationId = 1, WorkplaceLocationId = 1, CurrentLocationId = 1,
                HomePosition = new Vector3(10, 0, 10), CurrentWorldPosition = new Vector3(10, 0, 10),
                Properties = new Dictionary<string, float>(), Trust = new Dictionary<int, float>(),
            });
        }
        return list;
    };

    private static void Populate(TaleManager tm, int city)
        => tm.PopulateClusterWith(city, MakeModel(), T0, Generator(city), _ => new List<ScenarioApplicator.AppliedGroup>());

    private static NpcSchedule Know(TaleManager tm, int city, int index, float trust)
    {
        var npc = tm.GetSchedule(Id(city, index));
        tm.ApplyPlayerTrust(npc, trust - PlayerTrust.Get(npc));
        return npc;
    }


    [Fact]
    public void TheDecay_RemovesNoEntry_SkipsAPassenger_AndRewritesTheSnapshot()
    {
        var tm = MakeManager();
        Populate(tm, CityA);
        var liked = Know(tm, CityA, 0, 0.55f);
        var feared = Know(tm, CityA, 1, 0.0f);
        var passenger = Know(tm, CityA, 2, 0.55f);
        tm.HoldForPlayer(passenger.NpcId);
        tm.DepopulateCluster(CityA);                      // known NPCs stay in memory and are snapshotted
        Assert.Equal(0.55f, tm.GetSocialState(CityA).Snapshots[liked.NpcId].Trust[-1], 3);

        int n = tm.DecayPlayerTrust(CityA, TimeSpan.FromDays(14), T0.AddDays(14));

        Assert.Equal(2, n);
        Assert.Equal(0.25f, PlayerTrust.Get(liked), 3);
        Assert.Equal(0.1125f, PlayerTrust.Get(feared), 4);
        Assert.True(PlayerTrust.Knows(liked) && PlayerTrust.Knows(feared));   // nobody forgets the player
        Assert.Equal(0.55f, PlayerTrust.Get(passenger), 3);                    // in the ship: skipped
        Assert.Equal(0.25f, tm.GetSocialState(CityA).Snapshots[liked.NpcId].Trust[-1], 3);   // the saved copy agrees (A1)
        Assert.Equal(CityA, tm.LastAwayDecay.ClusterIndex);
        Assert.Equal(0.25f, tm.LastAwayDecay.Factor, 3);
    }


    [Fact]
    public void ContactWhileAway_RestartsTheClock_OnlyWithATime()
    {
        var tm = MakeManager();
        Populate(tm, CityA);
        var npc = Know(tm, CityA, 0, 0.55f);
        tm.SetPlayerLeftAt(CityA, T0);

        tm.ApplyPlayerTrust(npc, 0.01f);                               // no time: a verb, declared state
        Assert.Equal(T0, tm.GetPlayerLeftAt(CityA));

        tm.ApplyPlayerTrust(npc, 0.01f, T0.AddDays(1));                // a quest done after leaving
        Assert.Equal(T0.AddDays(1), tm.GetPlayerLeftAt(CityA));

        tm.ApplyPlayerTrust(tm.GetSchedule(Id(CityA, 1)), 0.01f, T0);  // never back in time
        Assert.Equal(T0.AddDays(1), tm.GetPlayerLeftAt(CityA));

        // The decay's own writes carry no time and do not stamp the city again.
        tm.SetPlayerLeftAt(CityA, null);
        tm.DecayPlayerTrust(CityA, TimeSpan.FromDays(3), T0.AddDays(3));
        Assert.Null(tm.GetPlayerLeftAt(CityA));
    }


    [Fact]
    public void AFullyDecayedCity_ReadsAnonymous_WhileItsNpcsStillKnowThePlayer()
    {
        var tm = MakeManager();
        Populate(tm, CityA);
        Populate(tm, CityB);
        for (int i = 0; i < 3; i++) Know(tm, CityA, i, 0.55f);

        Assert.Equal(StandingLevel.Recognised, tm.GetPlayerStanding(CityA, T0).Level);
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(CityB, T0).Level);   // a new city knows nothing

        tm.DecayPlayerTrust(CityA, TimeSpan.FromDays(60), T0.AddDays(60));
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(CityA, T0.AddDays(60)).Level);
        Assert.Equal(3, tm.CountKnownToPlayer(CityA));
    }


    // --- S6-b: two cities (KAR-567, plan §4) -----------------------------------------------------

    /** City A with one group: members 0 and 1 (the plan's "two members of one group"). */
    private static void PopulateWithGroup(TaleManager tm, int city)
        => tm.PopulateClusterWith(city, MakeModel(), T0, Generator(city), fresh =>
        {
            var members = fresh.Where(n => n.NpcIndex is 0 or 1).ToList();
            foreach (var m in members)
            {
                m.GroupId = 1;
                foreach (var other in members) if (other != m) m.Trust[other.NpcId] = 0.7f;
            }
            return new List<ScenarioApplicator.AppliedGroup>
            {
                new() { GroupRank = 1, RealMemberIds = members.Select(n => n.NpcId).ToList() }
            };
        });


    [Fact]
    public void TwoCities_StandingIsPerCity_TheGroupRemembers_AndAReturnAfter14DaysFades()
    {
        var tm = MakeManager();
        PopulateWithGroup(tm, CityA);
        Populate(tm, CityB);

        // Two members of A's group and three others helped (0.55): Connected in A, Anonymous in B.
        for (int i = 0; i < 5; i++) Know(tm, CityA, i, 0.55f);
        int groupId = tm.GetSchedule(Id(CityA, 0)).GroupId;
        Assert.True(groupId >= 0);
        Assert.Equal(groupId, tm.GetSchedule(Id(CityA, 1)).GroupId);
        var standingBefore = tm.GetGroupStanding(CityA, groupId);
        Assert.Equal(2, standingBefore.Known);
        Assert.True(standingBefore.Standing >= tm.StandingThresholds.ConnectedStanding);

        var a = tm.GetPlayerStanding(CityA, T0);
        Assert.Equal(StandingLevel.Connected, a.Level);
        Assert.True(a.Inputs.KnownEnter >= 3);                                     // Recognised by itself too
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(CityB, T0).Level);

        // The player leaves: A depopulates and comes back. The members are the same objects, the
        // group keeps its id, and its standing is unchanged.
        var member0 = tm.GetSchedule(Id(CityA, 0));
        tm.DepopulateCluster(CityA);
        Assert.False(tm.IsClusterPopulated(CityA));
        PopulateWithGroup(tm, CityA);
        Assert.True(tm.IsClusterPopulated(CityA));
        Assert.Same(member0, tm.GetSchedule(Id(CityA, 0)));
        for (int i = 0; i < 5; i++) Assert.Equal(0.55f, PlayerTrust.Get(tm.GetSchedule(Id(CityA, i))), 3);
        Assert.Equal(groupId, tm.GetSchedule(Id(CityA, 0)).GroupId);
        Assert.Equal(groupId, tm.GetSchedule(Id(CityA, 1)).GroupId);
        Assert.Contains(groupId, (IEnumerable<int>)tm.GetSocialState(CityA).Groups.Keys);
        Assert.Equal(standingBefore, tm.GetGroupStanding(CityA, groupId));
        Assert.Equal(StandingLevel.Connected, tm.GetPlayerStanding(CityA, T0).Level);

        // Ten days away leave 0.299: below Recognised's entry (0.30), above its stay (0.26) - the
        // levels hold by hysteresis (review R2-2) ...
        tm.DecayPlayerTrust(CityA, TimeSpan.FromDays(10), T0.AddDays(10));
        Assert.Equal(0.299f, PlayerTrust.Get(member0), 3);
        Assert.Equal(StandingLevel.Connected, tm.GetPlayerStanding(CityA, T0.AddDays(10)).Level);

        // ... four more (14 in all) leave 0.25: below both stay bounds, and the level falls.
        tm.DecayPlayerTrust(CityA, TimeSpan.FromDays(4), T0.AddDays(14));
        for (int i = 0; i < 5; i++) Assert.Equal(0.25f, PlayerTrust.Get(tm.GetSchedule(Id(CityA, i))), 3);
        Assert.True(tm.GetGroupStanding(CityA, groupId).Standing < tm.StandingThresholds.ConnectedStayStanding);
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(CityA, T0.AddDays(14)).Level);
        Assert.Equal(5, tm.CountKnownToPlayer(CityA));                               // still known
        Assert.Equal(StandingLevel.Anonymous, tm.GetPlayerStanding(CityB, T0.AddDays(14)).Level);
    }


    [Fact]
    public void ACityComingBackToLife_DecaysFirst_AndAReturnLaterDecaysOnlyTheRest()
    {
        // KAR-567: the city repopulates before the return is noticed; it decays at once, before its
        // first gossip tick can spread the old opinion, and the stamp restarts then.
        var tm = MakeManager();
        Populate(tm, CityA);
        var npc = Know(tm, CityA, 0, 0.55f);
        tm.DepopulateCluster(CityA);
        tm.SetPlayerLeftAt(CityA, T0);

        var populatedAt = T0.AddDays(7);
        tm.PopulateClusterWith(CityA, MakeModel(), populatedAt, Generator(CityA), _ => new List<ScenarioApplicator.AppliedGroup>());

        Assert.Equal(0.35f, PlayerTrust.Get(npc), 3);                  // 0.15 + 0.40 x 0.5
        Assert.Equal(populatedAt, tm.GetPlayerLeftAt(CityA));          // the clock restarts at the repopulate

        // The return seven days later decays the rest: 14 days in all leave 0.25, as one decay would.
        var away = T0.AddDays(14) - tm.GetPlayerLeftAt(CityA)!.Value;
        tm.SetPlayerLeftAt(CityA, null);
        tm.DecayPlayerTrust(CityA, away, T0.AddDays(14));
        Assert.Equal(0.25f, PlayerTrust.Get(npc), 3);
    }


    [Fact]
    public void ACityRepopulatedSoonAfterTheLeave_DoesNotDecay()
    {
        var tm = MakeManager();
        Populate(tm, CityA);
        var npc = Know(tm, CityA, 0, 0.55f);
        tm.DepopulateCluster(CityA);
        tm.SetPlayerLeftAt(CityA, T0);
        tm.PopulateClusterWith(CityA, MakeModel(), T0.AddHours(1), Generator(CityA), _ => new List<ScenarioApplicator.AppliedGroup>());
        Assert.Equal(0.55f, PlayerTrust.Get(npc), 3);                  // under AwayMin: a short trip
        Assert.Equal(T0, tm.GetPlayerLeftAt(CityA));
    }


    [Fact]
    public void AgeingHearsay_ReachesTheLiveNpcs_AndTheSnapshots()
    {
        // KAR-567: test.tale.away moves the stamp and, with it, what the city heard of the player -
        // else hearsay from before the leave stays fresh and keeps the city Recognised.
        var tm = MakeManager();
        Populate(tm, CityA);
        var heard = new PlayerHearsay(0.5f, 0.8f, new[] { "helped_me" }, T0, T0, 1);
        tm.GetSchedule(Id(CityA, 0)).Hearsay = heard;                  // a regenerated NPC: only its snapshot keeps it
        var known = Know(tm, CityA, 1, 0.55f);
        known.Hearsay = heard;                                         // a known NPC: stays in memory
        tm.DepopulateCluster(CityA);
        Assert.Equal(heard, tm.GetSocialState(CityA).Snapshots[Id(CityA, 0)].Hearsay);

        Assert.Equal(2, tm.AgePlayerHearsay(CityA, TimeSpan.FromDays(14)));

        Assert.Equal(T0.AddDays(-14), known.Hearsay.UpdatedAt);
        Assert.Equal(T0.AddDays(-14), known.Hearsay.HeardAt);
        var snap = tm.GetSocialState(CityA).Snapshots[Id(CityA, 0)].Hearsay;
        Assert.Equal(T0.AddDays(-14), snap.UpdatedAt);
        Assert.Equal((0.5f, 0.8f, 1), (snap.Regard, snap.Weight, snap.Generation));
        // 14 days at a 3-day half-life: below Recognised's firm-hearsay weight (0.2).
        Assert.True(snap.WeightAt(T0) < tm.StandingThresholds.RecognisedHeardWeight);
        Assert.Equal(0, tm.AgePlayerHearsay(CityB, TimeSpan.FromDays(14)));
    }


    // --- saves -----------------------------------------------------------------------------------

    [Fact]
    public void TheStamp_SurvivesASave_AndAnOldSaveReadsAsNotAway()
    {
        var social = new ClusterSocialState { ClusterIndex = CityA, PlayerLeftAt = T0.AddHours(3) };
        var back = ClusterSocialState.FromJson(JsonNode.Parse(social.ToJson().ToJsonString()));
        Assert.Equal(T0.AddHours(3), back.PlayerLeftAt);

        var none = ClusterSocialState.FromJson(JsonNode.Parse(new ClusterSocialState { ClusterIndex = CityA }.ToJson().ToJsonString()));
        Assert.Null(none.PlayerLeftAt);

        var old = (JsonObject)social.ToJson();
        old.Remove("playerLeftAt");                        // a save from before S6
        Assert.Null(ClusterSocialState.FromJson(old).PlayerLeftAt);
    }


    [Fact]
    public void ALoad_DropsTheStampsOfCitiesTheSaveDidNotCarry()
    {
        var tm = MakeManager();
        tm.SetPlayerLeftAt(CityA, T0);
        tm.SetPlayerLeftAt(CityB, T0);
        tm.ClearPlayerLeftAtExcept(new HashSet<int> { CityB });
        Assert.Null(tm.GetPlayerLeftAt(CityA));
        Assert.Equal(T0, tm.GetPlayerLeftAt(CityB));
        Assert.Equal(new[] { CityB }, tm.GetPlayerLeftCities().Select(c => c.ClusterIndex));
    }


    // --- a new city knows nothing ----------------------------------------------------------------

    [Fact]
    public void TheBake_WritesTrustOnlyBetweenTheCitysOwnNpcs()
    {
        // Ranks beyond the city's NPCs exist in the scenario; the applicator maps ranks onto the list
        // it is given, so no Trust key can name an NPC of another city.
        var scenario = new Scenario
        {
            Category = "test", NpcCount = 8,
            Npcs = Enumerable.Range(0, 8).Select(r => new ScenarioNpc { Rank = r, Role = "tester", GroupRank = -1,
                Properties = new() { ["wealth"] = 0.5f } }).ToList(),
            Relationships = Enumerable.Range(0, 7).Select(r => new ScenarioRelationship
                { FromRank = r, ToRank = r + 1, TrustAtoB = 0.6f, TrustBtoA = 0.6f }).ToList(),
        };
        var npcs = Generator(CityA, 5)(null);
        new ScenarioApplicator().Apply(scenario, npcs);
        var own = npcs.Select(n => n.NpcId).ToHashSet();
        Assert.Contains(npcs, n => n.Trust.Count > 0);
        Assert.All(npcs, n => Assert.All(n.Trust.Keys, k => Assert.True(k == -1 || own.Contains(k))));
    }


    // --- the verbs' pure parts -------------------------------------------------------------------

    [Fact]
    public void TheVerbCodes_Parse()
    {
        Assert.True(TestVerbs.TryParseKnow("known 0.55", out var sel, out float trust, out int count));
        Assert.Equal(("known", 0.55f, 1), (sel, trust, count));
        Assert.True(TestVerbs.TryParseKnow("role:merchant 0.55 3", out sel, out trust, out count));
        Assert.Equal(("role:merchant", 3), (sel, count));
        Assert.False(TestVerbs.TryParseKnow("known 0.55 0", out _, out _, out _));
        Assert.False(TestVerbs.TryParseKnow("known", out _, out _, out _));

        Assert.True(TestVerbs.TryParseAway("14", out float days, out int city));
        Assert.Equal((14f, -1), (days, city));
        Assert.True(TestVerbs.TryParseAway("2.5 7", out days, out city));
        Assert.Equal((2.5f, 7), (days, city));
        Assert.False(TestVerbs.TryParseAway("-1", out _, out _));

        Assert.Equal("4 recognised true", TestVerbs.ClusterCode(4, StandingLevel.Recognised));
        Assert.Equal("4 - false", TestVerbs.ClusterCode(4, null));
    }


    [Fact]
    public void TheS6bVerbCodes_Parse()
    {
        // KAR-567: test.tale.cluster "[here|left] [populated|depopulated]".
        Assert.True(TestVerbs.TryParseCluster("", out bool left, out bool? want));
        Assert.Equal((false, (bool?)null), (left, want));
        Assert.True(TestVerbs.TryParseCluster("left depopulated", out left, out want));
        Assert.Equal((true, (bool?)false), (left, want));
        Assert.True(TestVerbs.TryParseCluster("populated", out left, out want));
        Assert.Equal((false, (bool?)true), (left, want));
        Assert.False(TestVerbs.TryParseCluster("there", out _, out _));

        // test.player.teleport city:next - the nearest city that is not the player's own.
        var cities = new[] { (CityA, new Vector3(0, 0, 0)), (CityB, new Vector3(4000, 0, 0)), (7, new Vector3(0, 0, -6000)) };
        Assert.Equal(CityB, TestVerbs.NearestOtherCity(cities, new Vector3(100, 0, 0), CityA));
        Assert.Equal(CityA, TestVerbs.NearestOtherCity(cities, new Vector3(3900, 0, 0), CityB));
        Assert.Equal(CityA, TestVerbs.NearestOtherCity(cities, new Vector3(1900, 0, 0), -1));   // between cities
        Assert.Equal(-1, TestVerbs.NearestOtherCity(new[] { (CityA, Vector3.Zero) }, Vector3.Zero, CityA));
    }


    [Fact]
    public void TheTeleportNearAnNpc_LandsTowardTheCitysCentre()
    {
        var npc = new Vector3(100, 5, 0);
        var at = TestVerbs.TowardCentre(npc, Vector3.Zero, 40f);
        Assert.Equal(new Vector3(60, 5, 0), at);
        Assert.Equal(new Vector3(0, 5, 0), TestVerbs.TowardCentre(npc, Vector3.Zero, 400f));   // never past the centre
    }
}
