using System;
using System.Numerics;
using System.Text.Json;
using engine.tale;
using nogame.quests.Request;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-506 (TALE S3-c): a request quest saves everything it needs and rebuilds the engine's
 * PlayerRequest after a load - no pool, no spatial model, no populated cluster.
 */
public class RequestQuestDataTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);

    private static PlayerRequest Request(int? poolId) => new("food_delivery", 20481, 5, poolId,
        2, new Vector3(50, 1, 3), 1, new Vector3(-4, 2, 9), T0, T0.AddMinutes(180));


    [Theory]
    [InlineData(7)]
    [InlineData(null)]
    public void ThePlayerRequest_SurvivesTheQuestData(int? poolId)
    {
        var r = Request(poolId);
        Assert.Equal(r, RequestQuestData.From(r).ToPlayerRequest());
        Assert.Equal(0, RequestQuestData.From(r).Phase);
    }


    [Fact]
    public void TheQuestData_SurvivesASaveAndLoad_WithItsPhase()
    {
        var data = RequestQuestData.From(Request(7));
        data.Phase = 1;
        var options = new JsonSerializerOptions { IncludeFields = true };

        var back = JsonSerializer.Deserialize<RequestQuestData>(JsonSerializer.Serialize(data, options), options);

        Assert.Equal(data.ToPlayerRequest(), back.ToPlayerRequest());
        Assert.Equal(1, back.Phase);
        Assert.Equal("deliver", RequestQuestRules.PhaseName(back.Phase));
        Assert.Equal("pickup", RequestQuestRules.PhaseName(0));
    }


    [Fact]
    public void TheQuestFails_OnlyOnceTheDeadlinePassed()
    {
        var data = RequestQuestData.From(Request(null));
        Assert.False(RequestQuestRules.IsOverdue(data, T0.AddMinutes(179)));
        Assert.True(RequestQuestRules.IsOverdue(data, T0.AddMinutes(180)));
    }


    [Fact]
    public void TheCountdown_ShowsGameTimeLeft_AndTurnsUrgentNearTheEnd()   // KAR-513 (d)
    {
        var data = RequestQuestData.From(Request(null));   // deadline T0 + 180 min
        Assert.Equal("Food delivery: 3h 00m left", RequestQuestRules.CountdownText(data, T0));
        Assert.Equal("Food delivery: 1h 05m left", RequestQuestRules.CountdownText(data, T0.AddMinutes(115)));
        Assert.Equal("Food delivery: 59m left", RequestQuestRules.CountdownText(data, T0.AddMinutes(121)));
        Assert.Equal("Food delivery: 1m left", RequestQuestRules.CountdownText(data, T0.AddMinutes(179.5)));
        Assert.Equal("Food delivery: due", RequestQuestRules.CountdownText(data, T0.AddMinutes(180)));
        Assert.False(RequestQuestRules.IsUrgent(data, T0.AddMinutes(165)));
        Assert.True(RequestQuestRules.IsUrgent(data, T0.AddMinutes(166)));
    }


    /** KAR-527: a lift starts riding - pickup and acceptance are the same place - and remembers it is one. */
    [Fact]
    public void ALift_StartsInTheRidingPhase_AndSavesThatItIsALift()
    {
        var food = RequestQuestData.From(Request(null));
        Assert.False(food.IsLift);
        Assert.Equal("pickup", RequestQuestRules.PhaseName(food.Phase));

        var lift = RequestQuestData.From(Request(null), isLift: true);
        Assert.True(lift.IsLift);
        Assert.Equal("deliver", RequestQuestRules.PhaseName(lift.Phase));

        var json = System.Text.Json.JsonSerializer.Serialize(lift);
        var back = System.Text.Json.JsonSerializer.Deserialize<RequestQuestData>(json);
        Assert.True(back.IsLift);
        Assert.Equal(1, back.Phase);

        // A quest saved before KAR-527 has no flag: an ordinary request.
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        Assert.True(node.Remove("IsLift"));
        var old = System.Text.Json.JsonSerializer.Deserialize<RequestQuestData>(node.ToJsonString());
        Assert.False(old.IsLift);
    }


    [Fact]
    public void ThePassenger_SaysThanksOrWalksOn()
    {
        Assert.Contains("Thanks", RequestQuestRules.PassengerLine(true));
        Assert.Contains("walk", RequestQuestRules.PassengerLine(false));
    }


    [Fact]
    public void EachRequestType_HasATitle()
    {
        Assert.Equal("Food delivery", RequestQuestRules.TitleOf("food_delivery"));
        Assert.Equal("A lift home", RequestQuestRules.TitleOf("lift_home"));
        Assert.Equal("A favour", RequestQuestRules.TitleOf("something_new"));
    }
}
