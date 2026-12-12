using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using builtin.tools;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * TALE S5-d (KAR-557; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.4, §3.5c, §3.5d): NPC names,
 * the place phrase, hooks H1-H3 over people the player knows, and which rumour a speaker tells.
 */
public class HooksAndRumoursTests
{
    private static readonly DateTime Noon = new(2026, 5, 1, 12, 0, 0);
    private const int Cluster = 3;


    // ---- names (owner D4) ----

    [Fact]
    public void ANameIsTheSameForTheSameSeed_AndFitsTheModel()
    {
        Assert.Equal(NpcNames.Of("c-npc-7", "woman_doctor_Rig.fbx"), NpcNames.Of("c-npc-7", "woman_doctor_Rig.fbx"));
        int differ = 0;
        for (int i = 0; i < 200; i++)
        {
            string w = NpcNames.Of($"c-npc-{i}", "woman_doctor_Rig.fbx");
            string m = NpcNames.Of($"c-npc-{i}", "man_casual_Rig.fbx");
            Assert.Contains(NpcNames.FirstName(w), NpcNames.Women);
            Assert.Contains(NpcNames.FirstName(m), NpcNames.Men);
            Assert.Contains(w.Split(' ')[1], NpcNames.Surnames);
            if (w != NpcNames.Of($"c-npc-{i + 1}", "woman_doctor_Rig.fbx")) differ++;
        }
        Assert.True(differ > 150, $"names vary between NPCs: {differ} of 200 differ from the next");
    }


    [Fact]
    public void ThePoolsModelsAllSayWhoTheyAre()
    {
        foreach (var model in NpcLooks.DefaultModels)
            Assert.True(model.StartsWith("man_") || model.StartsWith("woman_"), model);
        Assert.True(NpcLooks.IsMale("man_police_Rig.fbx"));
        Assert.False(NpcLooks.IsMale("woman_police_Rig.fbx"));
    }


    [Fact]
    public void TheModelPick_IsTheDrawTheCitizenFactoryAlwaysMade()
    {
        var pool = new List<string> { "man_a.fbx", "woman_b.fbx", "woman_c.fbx" };
        for (int i = 0; i < 50; i++)
        {
            string key = $"k-npc-{i}-model";
            var old = RandomSource.Mixed(key);
            string expected = pool[(int)(old.GetFloat() * pool.Count)];
            Assert.Equal(expected, NpcLooks.ModelFile(RandomSource.Mixed(key), pool));
            var oldDefault = RandomSource.Mixed(key);
            Assert.Equal(NpcLooks.DefaultModels[(int)(oldDefault.GetFloat() * NpcLooks.DefaultModels.Count)],
                NpcLooks.ModelFile(RandomSource.Mixed(key), null));
        }
    }


    [Fact]
    public void TheFirstName()
    {
        Assert.Equal("Mara", NpcNames.FirstName("Mara Okafor"));
        Assert.Equal("Mara", NpcNames.FirstName("Mara"));
        Assert.Equal("", NpcNames.FirstName(""));
        Assert.Equal("", NpcNames.FirstName(null));
    }


    // ---- PlacePhrase ----

    private static Location Loc(string type, string shop, float x, float z) =>
        new() { Id = 1, Type = type, ShopType = shop, Position = new Vector3(x, 0, z), EntryPosition = new Vector3(x, 0, z) };

    [Fact]
    public void APlaceIsWhatItIs_WhereFromTheSpeaker_AndHowFar()
    {
        Assert.Equal("the bar", PlacePhrase.WhatOf(Loc("social_venue", "Drink", 0, 0)));
        Assert.Equal("the diner", PlacePhrase.WhatOf(Loc("shop", "Eat", 0, 0)));
        Assert.Equal("their place", PlacePhrase.WhatOf(Loc("home", null, 0, 0)));
        Assert.Equal("somewhere", PlacePhrase.WhatOf(null));

        // +Z is north, +X east.
        Assert.Equal("north", PlacePhrase.DirectionOf(Vector3.Zero, new Vector3(0, 0, 100)));
        Assert.Equal("east", PlacePhrase.DirectionOf(Vector3.Zero, new Vector3(100, 0, 0)));
        Assert.Equal("south-west", PlacePhrase.DirectionOf(Vector3.Zero, new Vector3(-100, 0, -100)));
        Assert.Equal("north-west", PlacePhrase.DirectionOf(Vector3.Zero, new Vector3(-100, 0, 90)));

        Assert.Equal("at the bar just round here", PlacePhrase.Of(Loc("social_venue", "Drink", 30, 0), Vector3.Zero));
        Assert.Equal("down at the diner a few streets north", PlacePhrase.Of(Loc("shop", "Eat", 0, 250), Vector3.Zero));
        Assert.Equal("at their work across town, south-east", PlacePhrase.Of(Loc("workplace", null, 600, -600), Vector3.Zero));
    }


    // ---- H1 unclaimed ask ----

    private static InteractionRequest Req(int requester, string type, double ageMin, double lifeMin, int? claimer = null) => new()
    {
        Id = requester * 10, RequesterId = requester, Type = type, LocationId = 5,
        EmittedAt = Noon.AddMinutes(-ageMin), Timeout = Noon.AddMinutes(-ageMin + lifeMin), ClaimerId = claimer
    };

    [Fact]
    public void H1_AKnownNpcsRequestUnclaimedForHalfItsLife()
    {
        Func<int, bool> knows = id => id != 9;
        Func<string, bool> playerType = t => t == "food_delivery";
        var hooks = HookDetector.Unclaimed(Cluster, new[]
        {
            Req(1, "protection", 180, 360),               // exactly half: yes
            Req(2, "protection", 179, 360),               // not yet
            Req(3, "trade_service", 100, 120, claimer: 4),// claimed
            Req(4, "restock_supply", 100, 90),            // timed out
            Req(5, "food_delivery", 200, 360),            // S3 offers it to the player instead
            Req(9, "protection", 300, 360),               // a stranger's
        }, knows, playerType, id => id == 1 ? 7 : -1, Noon).ToList();
        var h = Assert.Single(hooks);
        Assert.Equal(HookKind.Unclaimed, h.Kind);
        Assert.Equal(1, h.SubjectNpcId);
        Assert.Equal(7, h.SubjectGroupId);
        Assert.Equal(5, h.LocationId);
        Assert.Equal("protection", h.Detail);
    }


    // ---- H2 under pressure ----

    [Fact]
    public void H2_PressureOnAKnownNpc_OrOnAGroupWithStanding()
    {
        var recs = new[]
        {
            new PressureRecord(Cluster, 20, 2, 1, -1, "demand_protection", Noon),   // known NPC
            new PressureRecord(Cluster, 21, 2, 30, 4, "raid_rival", Noon),          // stranger in a group with standing
            new PressureRecord(Cluster, 22, 2, 31, 5, "demand_protection", Noon),   // stranger, no standing
        };
        var hooks = HookDetector.Pressure(recs, id => id == 1, g => g == 4).ToList();
        Assert.Equal(2, hooks.Count);
        Assert.Equal((1, -1, 20, 2), (hooks[0].SubjectNpcId, hooks[0].SubjectGroupId, hooks[0].OtherNpcId, hooks[0].OtherGroupId));
        // The group is the subject: a rumour names the group, not a stranger.
        Assert.Equal((-1, 4), (hooks[1].SubjectNpcId, hooks[1].SubjectGroupId));
        Assert.Equal("raid_rival", hooks[1].Detail);
    }


    // ---- H3 at war (declared groups) ----

    private sealed class Groups : IGroupView
    {
        public readonly Dictionary<int, GroupAggregate> Map = new();
        public GroupAggregate Get(int clusterIndex, int groupId) =>
            clusterIndex == Cluster && Map.TryGetValue(groupId, out var a) ? a : null;
    }

    [Fact]
    public void H3_AGroupWithStandingWhoseRivalIsAboveTheTension()
    {
        var groups = new Groups();
        groups.Map[1] = new GroupAggregate { TensionMax = 0.6f, TopRivalId = 2, HangoutLocationId = 11 };
        groups.Map[2] = new GroupAggregate { TensionMax = 0.6f, TopRivalId = 1 };
        groups.Map[3] = new GroupAggregate { TensionMax = GroupAggregate.RivalTension - 0.01f, TopRivalId = 1 };
        var hooks = HookDetector.War(Cluster, new[] { 1, 2, 3 }, groups, g => g != 2).ToList();
        var h = Assert.Single(hooks);
        Assert.Equal((HookKind.War, -1, 1, 2, 11), (h.Kind, h.SubjectNpcId, h.SubjectGroupId, h.OtherGroupId, h.LocationId));
    }


    // ---- the hook in the scan ----

    [Fact]
    public void AHookIsAnOpportunity_WhenItsSubjectIsWithinReach()
    {
        var npcs = new[] { new OpportunityNpc(1, new Vector3(10, 0, 0)), new OpportunityNpc(2, new Vector3(40, 0, 0)),
                           new OpportunityNpc(3, new Vector3(20, 0, 0)) };
        var hooks = new[]
        {
            new Hook(HookKind.Pressure, Cluster, 2, -1, Detail: "demand_protection", OtherNpcId: 9),
            new Hook(HookKind.Pressure, Cluster, 2, -1, Detail: "demand_protection", OtherNpcId: 8), // same NPC, same kind: one
            new Hook(HookKind.War, Cluster, -1, 5, Detail: "war", OtherGroupId: 6),                  // on its nearest member
            new Hook(HookKind.Unclaimed, Cluster, 77, -1, Detail: "protection"),                     // not near: none
        };
        Func<int, int> groupOf = id => id is 1 or 3 ? 5 : -1;
        var r = OpportunityScan.Scan(Vector3.Zero, 100f, npcs, _ => null, _ => null, null, false, hooks, groupOf);
        Assert.Equal(2, r.Count(OpportunityKind.Hook));
        Assert.Contains(r.Items, o => o.Kind == OpportunityKind.Hook && o.NpcId == 2 && o.Type == "pressure");
        Assert.Contains(r.Items, o => o.Kind == OpportunityKind.Hook && o.NpcId == 1 && o.Type == "war");
        Assert.Equal("hook:2:pressure", r.Items.First(o => o.Kind == OpportunityKind.Hook && o.NpcId == 2).Id);
    }


    // ---- the rumour ----

    private static NpcSchedule Npc(int id, int group = -1) =>
        new() { NpcId = id, ClusterIndex = Cluster, GroupId = group, Role = "worker", Seed = id };

    [Fact]
    public void ASpeakerKnowsOfAHook_InItsGroupOrTrustingTheSubject()
    {
        Func<int, int> groupOf = id => id == 1 ? 4 : -1;
        var pressed = new Hook(HookKind.Pressure, Cluster, 1, 4, Detail: "demand_protection");
        Assert.True(RumourChoice.Knows(Npc(10, 4), pressed, groupOf));             // same group
        var stranger = Npc(11);
        Assert.False(RumourChoice.Knows(stranger, pressed, groupOf));
        stranger.Trust = new Dictionary<int, float> { [1] = 0.49f };
        Assert.False(RumourChoice.Knows(stranger, pressed, groupOf));
        stranger.Trust[1] = RumourChoice.TrustToKnow;
        Assert.True(RumourChoice.Knows(stranger, pressed, groupOf));

        // A group's trouble: its members and the other side's.
        var war = new Hook(HookKind.War, Cluster, -1, 4, Detail: "war", OtherGroupId: 6);
        Assert.True(RumourChoice.Knows(Npc(12, 6), war, groupOf));
        Assert.False(RumourChoice.Knows(Npc(13, 7), war, groupOf));
    }


    [Fact]
    public void TheRumour_PressureFirst_NeverTheSpeakersOwn()
    {
        Func<int, int> groupOf = _ => 4;
        var speaker = Npc(1, 4);
        var own = new Hook(HookKind.Pressure, Cluster, 1, 4, Detail: "demand_protection");
        var ask = new Hook(HookKind.Unclaimed, Cluster, 2, 4, Detail: "protection");
        var pressed = new Hook(HookKind.Pressure, Cluster, 3, 4, Detail: "demand_protection");
        Assert.Same(pressed, RumourChoice.Choose(speaker, new[] { own, ask, pressed }, groupOf));
        Assert.Same(ask, RumourChoice.Choose(speaker, new[] { own, ask }, groupOf));
        Assert.Null(RumourChoice.Choose(speaker, new[] { own }, groupOf));
    }


    [Fact]
    public void TheManagersRumour_NamesTheSubject_FromRecognisedOn()
    {
        var tm = new TaleManager();
        var subject = Npc(1);
        var speaker = Npc(2);
        tm.RegisterNpc(subject);
        tm.RegisterNpc(speaker);
        tm.NameProvider = n => n.NpcId == 1 ? "Mara Okafor" : "Tomas Varga";
        tm.ApplyPlayerTrust(subject, 0.2f);                         // 0.35: the player knows Mara
        speaker.Trust = new Dictionary<int, float> { [1] = 0.6f };  // the speaker knows Mara
        tm.Pressure.Add(new PressureRecord(Cluster, -1, -1, 1, -1, "demand_protection", Noon));

        tm.StandingOverride = StandingLevel.Anonymous;
        Assert.True(tm.RumourFor(speaker, Vector3.Zero, Noon).IsNone);

        tm.StandingOverride = StandingLevel.Recognised;
        var r = tm.RumourFor(speaker, Vector3.Zero, Noon);
        Assert.Equal(("pressure", "Mara Okafor", "some people", "around here"), (r.Kind, r.Subject, r.Group, r.Place));
        Assert.Equal("Mara Okafor", tm.NameOf(subject));

        // Mara does not know the player well enough: no hook, no rumour.
        var tm2 = new TaleManager { StandingOverride = StandingLevel.Recognised };
        var s2 = Npc(1);
        var sp2 = Npc(2);
        tm2.RegisterNpc(s2);
        tm2.RegisterNpc(sp2);
        tm2.NameProvider = _ => "X Y";
        sp2.Trust = new Dictionary<int, float> { [1] = 0.6f };
        tm2.Pressure.Add(new PressureRecord(Cluster, -1, -1, 1, -1, "demand_protection", Noon));
        Assert.True(tm2.RumourFor(sp2, Vector3.Zero, Noon).IsNone);
    }


    // ---- the content ----

    public static IEnumerable<object[]> RumourScripts() => new[]
    {
        "tale.generic.json", "tale.tag.routine.json", "tale.role.merchant.json", "tale.role.worker.json",
        "tale.role.drifter.json", "tale.role.authority.json", "tale.role.socialite.json"
    }.Select(f => new object[] { f });

    [Theory]
    [MemberData(nameof(RumourScripts))]
    public void EveryScriptWithAnEntryChain_SaysItsNameFirst_AndTellsRumoursAfterItsOffers(string file)
    {
        var doc = JsonNode.Parse(File.ReadAllText(
            Path.Combine(ShippedInteractions.RepoRoot(), "models", "tale", "conversations", file)))!;
        var nodes = doc["nodes"]!.AsObject();
        var flow = nodes["entry"]!["flow"]!.AsArray();
        // The introduction: a conditional line before the chain, only for someone who has not met the player.
        Assert.Contains("met_player == 'false'", (string)flow[0]!["condition"]!);
        Assert.Contains("first_name", flow[0]!["texts"]!.ToJsonString());
        Assert.NotNull(flow[1]!["goto"]);

        var targets = flow[1]!["goto"]!.AsArray().Select(b => (string)(b!["goto"] ?? b["else"])!).ToList();
        int firstRumour = targets.IndexOf("rumour_pressure");
        Assert.True(firstRumour >= 0, file);
        Assert.Equal(new[] { "rumour_pressure", "rumour_unclaimed", "rumour_war" }, targets.Skip(firstRumour).Take(3));
        int lastOffer = targets.FindLastIndex(t => t.StartsWith("offer_") || t == "hostile");
        Assert.True(lastOffer < firstRumour, $"{file}: an offer after the rumour");
        foreach (var node in new[] { "rumour_pressure", "rumour_unclaimed", "rumour_war" })
            Assert.True(nodes.ContainsKey(node), $"{file}: {node}");
    }
}
