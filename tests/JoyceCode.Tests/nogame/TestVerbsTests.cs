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
 * (docs/roadmap/proposed/HEADLESS-GAME-SCRIPTS.md §2.2) - parsing their codes, choosing the NPC,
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
                global::nogame.quests.Request.RequestQuestEvents.Ended })
            .ToList();
        Assert.True(types.Count >= 14);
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
}
