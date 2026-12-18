using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using engine.tale;
using nogame.testing;
using Xunit;

namespace JoyceCode.Tests.nogame;


/**
 * KAR-531: the pure parts of the test verbs a game script injects
 * (docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md §2.2) - parsing their codes, choosing the NPC,
 * and the value test.tale.need gives a property.
 */
public class TestVerbsTests
{
    [Fact]
    public void AVectorParsesWithInvariantDecimals()
    {
        Assert.Equal(new Vector3(1.5f, -2f, 300.25f), TestVerbs.ParseVector("1.5, -2,300.25"));
    }


    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("1,2")]
    [InlineData("1,2,3,4")]
    [InlineData("1,x,3")]
    [InlineData("1;2;3")]
    public void AMalformedVectorIsNull(string code) => Assert.Null(TestVerbs.ParseVector(code));


    private static readonly Func<int, string> RoleOf = id => id == 7 ? "merchant" : "worker";
    private static readonly Func<int, string> OfferOf = id => id == 7 ? "food_delivery" : null;

    [Theory]
    [InlineData("npc:7", 7, true)]
    [InlineData("npc:7", 8, false)]
    [InlineData("npc:x", 7, false)]
    [InlineData("role:merchant", 7, true)]
    [InlineData("role:merchant", 8, false)]
    [InlineData("offer:food_delivery", 7, true)]
    [InlineData("offer:food_delivery", 8, false)]
    [InlineData("offer:lift_home", 7, false)]
    [InlineData("merchant", 7, false)]
    [InlineData(":merchant", 7, false)]
    [InlineData("colour:red", 7, false)]
    [InlineData(null, 7, false)]
    public void TheSelectorPicksByIdRoleOrOffer(string selector, int npcId, bool expected)
        => Assert.Equal(expected, TestVerbs.Matches(selector, npcId, RoleOf, OfferOf));


    [Fact]
    public void ANeedValueLiesClearlyInsideItsBound()
    {
        // food_delivery: hunger min 0.35 -> 0.6, well above the threshold and below 1.
        Assert.Equal(0.6f, TestVerbs.NeedValue(new PropertyBound { Min = 0.35f }), 3);
        // A narrow band: the middle, not past the maximum.
        Assert.Equal(0.45f, TestVerbs.NeedValue(new PropertyBound { Min = 0.4f, Max = 0.5f }), 3);
        Assert.Equal(0.1f, TestVerbs.NeedValue(new PropertyBound { Max = 0.2f }), 3);
        Assert.Equal(0.5f, TestVerbs.NeedValue(new PropertyBound()), 3);

        foreach (var b in new[] { new PropertyBound { Min = 0.35f }, new PropertyBound { Min = 0.9f },
                     new PropertyBound { Min = 0.4f, Max = 0.5f }, new PropertyBound { Max = 0.2f } })
            Assert.True(b.Contains(TestVerbs.NeedValue(b)));
    }


    [Fact]
    public void OnlyAPropertyNeedCanBeMadeUpByATest()
    {
        var property = new PlayerRequestDefinition { Need = new PlayerRequestNeed
            { Properties = new() { ["hunger"] = new PropertyBound { Min = 0.35f } } } };
        Assert.Null(TestVerbs.WhyNotMadeUp(property));

        Assert.NotNull(TestVerbs.WhyNotMadeUp(null));
        Assert.NotNull(TestVerbs.WhyNotMadeUp(new PlayerRequestDefinition()));
        Assert.NotNull(TestVerbs.WhyNotMadeUp(new PlayerRequestDefinition
            { Kind = "trust_gated", Need = property.Need }));
        // In transit is real, never faked: only a walking NPC qualifies (FindPlayerOffer checks it).
        Assert.Null(TestVerbs.WhyNotMadeUp(new PlayerRequestDefinition
            { Need = new PlayerRequestNeed { InTransit = true,
                Properties = new() { ["fatigue"] = new PropertyBound { Min = 0.4f } } } }));
        Assert.NotNull(TestVerbs.WhyNotMadeUp(new PlayerRequestDefinition
            { Need = new PlayerRequestNeed { Desperation = new PropertyBound { Min = 0.5f } } }));
    }


    /*
     * SubscriptionManager delivers an event to the subscribers of every prefix of its path. The
     * reply "test.player.mode.done" reached the "test.player.mode" handler, which pushed it again:
     * an endless event pass, and no frame after the first walk. No verb event may lie below another.
     */
    [Fact]
    public void NoVerbEventLiesBelowAnother()
    {
        var types = typeof(TestVerbs).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue())
            .Append(global::engine.testing.TestDriverModule.EventTypeFail)
            .Concat(new[] { global::nogame.quests.Request.RequestQuestEvents.Phase,
                global::nogame.quests.Request.RequestQuestEvents.Passenger,
                global::nogame.quests.Request.RequestQuestEvents.NpcHeld,
                global::nogame.quests.Request.RequestQuestEvents.NpcReleased,
                global::nogame.quests.Request.RequestQuestEvents.Ended,
                global::nogame.characters.citizen.ConfrontEvents.Started,
                global::nogame.characters.citizen.ConfrontEvents.Strike,
                global::nogame.characters.citizen.ConfrontEvents.Hit,
                global::nogame.characters.citizen.ConfrontEvents.WindUp,
                global::nogame.characters.citizen.ConfrontEvents.Dodged,
                global::nogame.characters.citizen.ConfrontEvents.Blocked,
                global::nogame.characters.citizen.ConfrontEvents.Parried,
                global::nogame.characters.citizen.ConfrontEvents.GuardBroken,
                global::nogame.characters.citizen.ConfrontEvents.Riposte,
                global::nogame.characters.citizen.ConfrontEvents.PlayerDodge,
                global::nogame.characters.citizen.ConfrontEvents.PlayerLockOn,
                global::nogame.characters.citizen.ConfrontEvents.Ended,
                global::nogame.characters.citizen.ConfrontEvents.Joined,
                global::nogame.characters.citizen.ConfrontEvents.Down,
                global::nogame.characters.citizen.ConfrontEvents.Up,
                global::nogame.characters.citizen.ConfrontEvents.Outcome,
                global::nogame.characters.citizen.ConfrontEvents.Resumed,
                global::nogame.characters.citizen.ConfrontEvents.PlayerPunch,
                global::nogame.characters.citizen.ConfrontEvents.PlayerHit,
                global::nogame.characters.citizen.ConfrontEvents.PlayerKnockedOut,
                global::nogame.characters.citizen.ConfrontEvents.WalkUpStarted,
                global::nogame.characters.citizen.ConfrontEvents.WalkUpTalking,
                global::nogame.characters.citizen.ConfrontEvents.WalkUpEnded,
                global::nogame.characters.citizen.ConfrontEvents.Paid,
                global::nogame.characters.citizen.ConfrontEvents.SidePaid,
                global::nogame.characters.citizen.ConfrontEvents.SideFoundOut })
            .ToList();
        Assert.True(types.Count >= 22);
        foreach (var a in types)
        foreach (var b in types)
            Assert.False(b.StartsWith(a + "."), $"'{b}' lies below '{a}'");
    }


    [Fact]
    public void AJumpInsideTheFragmentLoadsNothingNew()
    {
        // Fragment 0 spans -200..200 (indexed by rounding, as Index3).
        Assert.True(TestVerbs.SameFragment(new Vector3(-150, 0, 10), new Vector3(190, 5, -199), 400f));
        Assert.False(TestVerbs.SameFragment(new Vector3(150, 0, 0), new Vector3(210, 0, 0), 400f));
        Assert.False(TestVerbs.SameFragment(new Vector3(0, 0, 150), new Vector3(0, 0, 250), 400f));
        Assert.True(TestVerbs.SameFragment(new Vector3(2450, 0, 4050), new Vector3(2550, 0, 4150), 400f));
    }

    [Fact]
    public void TheWalkerWalksIntoTheGoalNotOntoIt()
    {
        var goal = new Vector3(184.9f, 28.2f, 27.6f);
        var path = TestVerbs.WalkInPath(new Vector3(100f, 40f, 27.6f), goal, 3f, 12);
        Assert.Equal(13, path.Count);
        Assert.Equal(3f, Vector3.Distance(path[0], goal), 3);
        Assert.True(path[0].X < goal.X);   // on the side the player came from
        Assert.Equal(goal, path[^1]);
        for (int i = 1; i < path.Count; ++i)
            Assert.InRange(Vector3.Distance(path[i - 1], path[i]), 0.2f, 0.3f);   // a run, ~15 m/s at 60 Hz
        // Standing on the goal already: any side, still a walk.
        Assert.Equal(3f, Vector3.Distance(TestVerbs.WalkInPath(goal, goal, 3f, 12)[0], goal), 3);
    }

    /*
     * KAR-529: the crowd of two. First only A is in the 12 m talking range, then B is the nearest
     * while A stays in range - for every allowed distance between them.
     */
    [Fact]
    public void ThePairStagesPutAFirstThenBInFront()
    {
        for (float d = TestVerbs.PairMin; d <= TestVerbs.PairMax; d += 0.5f)
        {
            float offset = TestVerbs.PairFirstOffset(d);
            Assert.True(offset < 12f, $"d={d}: A in range first");
            Assert.True(d + offset > 12f, $"d={d}: B out of range first");
            Assert.True(d - 2f < 12f, $"d={d}: A still in range beside B");
        }
    }

    /* KAR-556: test.tale.know and test.player.walkNear take "<selector> <number>". */
    [Fact]
    public void KnowAndWalkNearParseASelectorAndANumber()
    {
        Assert.True(TestVerbs.TryParseSelectorNumber("need 0.4", out var sel, out float n));
        Assert.Equal("need", sel);
        Assert.Equal(0.4f, n, 3);
        Assert.True(TestVerbs.TryParseSelectorNumber("  npc:12   8 ", out sel, out n));
        Assert.Equal(("npc:12", 8f), (sel, n));
        Assert.False(TestVerbs.TryParseSelectorNumber("need", out _, out _));
        Assert.False(TestVerbs.TryParseSelectorNumber("need 0,4", out _, out _));
        Assert.False(TestVerbs.TryParseSelectorNumber("need 0.4 x", out _, out _));
        Assert.False(TestVerbs.TryParseSelectorNumber(null, out _, out _));
    }

    /* KAR-557: test.tale.pressure takes "<subject> [by <aggressor>] [tell <speaker>]"; "any:" matches whoever. */
    [Fact]
    public void PressureParsesASubject_AndOptionallyByAndTell()
    {
        Assert.True(TestVerbs.TryParsePressure("known tell any:", out var s, out var by, out var tell));
        Assert.Equal(("known", (string)null, "any:"), (s, by, tell));
        Assert.True(TestVerbs.TryParsePressure("npc:3 by role:drifter tell told", out s, out by, out tell));
        Assert.Equal(("npc:3", "role:drifter", "told"), (s, by, tell));
        Assert.True(TestVerbs.TryParsePressure(" npc:3 ", out s, out by, out tell));
        Assert.Equal(("npc:3", (string)null, (string)null), (s, by, tell));
        Assert.False(TestVerbs.TryParsePressure("npc:3 tell", out _, out _, out _));
        Assert.False(TestVerbs.TryParsePressure("npc:3 with x", out _, out _, out _));
        Assert.False(TestVerbs.TryParsePressure("npc:3 tell a tell b", out _, out _, out _));
        Assert.False(TestVerbs.TryParsePressure("", out _, out _, out _));
        Assert.True(TestVerbs.Matches("any:", 5, _ => null, _ => null));
    }

    [Fact]
    public void FeetCode_CountsTheSunk_AndNamesTheWorst()
    {
        // KAR-573: offsets are feet minus floor; more than 0.3 m below counts as sunk.
        Assert.Equal("4 sunk 2 worst -1.18", TestVerbs.FeetCode(new[] { 0f, -0.29f, -0.45f, -1.18f }));
        Assert.Equal("0 sunk 0 worst 0.00", TestVerbs.FeetCode(System.Array.Empty<float>()));
    }


    [Fact]
    public void LowestLaneFloor_IsBelowEveryLaneTheWalkerCouldBeOn()
    {
        /*
         * KAR-580: a block corner where a sloped pavement edge meets a flat one. A walker 1.5 m in
         * from the kerb near the corner is nearer the flat edge, but walks the sloped one.
         */
        var corner = global::builtin.modules.satnav.desc.NavJunction.At(new Vector3(0, 0, 0), 32f);
        var flatEnd = global::builtin.modules.satnav.desc.NavJunction.At(new Vector3(30, 0, 0), 32f);
        var lowEnd = global::builtin.modules.satnav.desc.NavJunction.At(new Vector3(0, 0, -40), 28f);
        var flat = new global::builtin.modules.satnav.desc.NavLane { Start = corner, End = flatEnd };
        var sloped = new global::builtin.modules.satnav.desc.NavLane { Start = corner, End = lowEnd };

        var feet = new Vector3(1.5f, 0f, -2f);
        float? floor = TestVerbs.LowestLaneFloor(new[] { flat, sloped }, feet, TestVerbs.LaneReach);
        Assert.NotNull(floor);
        Assert.Equal(global::builtin.modules.satnav.desc.NavJunction.WalkingHeightOf(32f - 2f * 0.1f), floor.Value, 3);

        // Out of reach of both: nothing.
        Assert.Null(TestVerbs.LowestLaneFloor(new[] { flat, sloped }, new Vector3(10, 0, -20), TestVerbs.LaneReach));

        // A car lane is no floor for a walker.
        var car = new global::builtin.modules.satnav.desc.NavLane
        {
            Start = corner, End = lowEnd,
            AllowedTypes = new global::engine.navigation.TransportationTypeFlags(global::engine.navigation.TransportationType.Car)
        };
        Assert.Equal(global::builtin.modules.satnav.desc.NavJunction.WalkingHeightOf(32f),
            TestVerbs.LowestLaneFloor(new[] { flat, car }, feet, TestVerbs.LaneReach).Value, 3);
    }
}
