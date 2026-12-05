using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using nogame.quests.HelloFishmonger;
using Xunit;

namespace JoyceCode.Tests.nogame;


/**
 * KAR-475: a HelloFishmonger chase survives a save.
 *
 * The car used to carry a Creator of its own, so EntitySaver stored it by its persistable
 * components alone: it loaded with no model and no body, and the quest that chased it was
 * not saved at all. Now the quest entity carries HelloFishmongerQuestCreator, whose JSON
 * says where the car drives, and the car is built again on load.
 *
 * The round trip of that JSON is tested for real; the wiring that only runs in the game -
 * creator registration order, which entity carries the Creator - is pinned in source.
 */
public class HelloFishmongerPersistenceTests
{
    private static string Root => Path.GetFullPath(Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), ".."));
    private static string Src(string rel) => File.ReadAllText(Path.Combine(Root, rel));
    private const string Dir = "nogameCode/nogame/quests/HelloFishmonger/";


    private static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement;


    [Fact]
    public void TheSavedChaseRoundTrips()
    {
        var state = new HelloFishmongerSaveState(3, new Vector2(-123.5f, 456.25f));
        var back = HelloFishmongerSaveState.FromJson(Element(state.ToJson().ToJsonString()));
        Assert.Equal(state, back);
    }


    [Theory]
    [InlineData("{}")]                                                          // saved with no car on a street
    [InlineData("{\"clusterIndex\":1,\"drivingFromX\":2}")]                     // incomplete
    [InlineData("{\"clusterIndex\":\"1\",\"drivingFromX\":2,\"drivingFromY\":3}")]
    [InlineData("\"no additional info\"")]                                      // not an object
    public void ASaveWithoutACarPositionResumesNothing(string json)
    {
        Assert.Null(HelloFishmongerSaveState.FromJson(Element(json)));
    }


    [Fact]
    public void TheCarIsNotSavedByItself_TheQuestIs()
    {
        string car = Src(Dir + "FishmongerCar.cs");
        string bindings = Src("nogameCode/nogame/modules/story/NarrationBindings.cs");

        Assert.DoesNotContain("new Creator(", car);
        Assert.DoesNotContain("CreatorId_Hardcoded", bindings);

        // The quest entity carries the chase's creator.
        string flat = Regex.Replace(bindings, @"\s+", " ");
        Assert.Contains("eQuest.Set(new engine.world.components.Creator( I.Get<engine.world.CreatorRegistry>().FindCreatorId(hfModule.QuestCreator)));", flat);
    }


    [Fact]
    public void TheCreatorWritesWhatItReads()
    {
        string creator = Src(Dir + "HelloFishmongerQuestCreator.cs");
        Assert.Contains("HelloFishmongerSaveState.FromJson(je)", creator);
        Assert.Contains("new HelloFishmongerSaveState(driving.Cluster.Index, driving.From.Pos).ToJson()", creator);
        // The car is made where the fragment is loaded, never by blocking the load.
        Assert.Contains("_ = _resumeAsync(", creator);
    }


    /**
     * KAR-537: creator ids no longer depend on the order creators register in (they come from the
     * type name, CreatorIdTests), so the module order this test used to pin no longer matters.
     * What matters is that the creator exists before a save is loaded: GameSetup ensures it, and
     * the module gets that same instance.
     */
    [Fact]
    public void TheChaseCreatorExistsBeforeAnyLoad()
    {
        string module = Src(Dir + "HelloFishmongerModule.cs");
        Assert.Contains("Ensure<HelloFishmongerQuestCreator>()", module);
        Assert.DoesNotContain("new HelloFishmongerQuestCreator()", module);

        string setup = Src("nogameCode/nogame/modules/GameSetup.cs");
        Assert.Contains("Ensure<nogame.quests.HelloFishmonger.HelloFishmongerQuestCreator>()", setup);
        Assert.Contains("Ensure<nogame.quests.Request.RequestQuestCreator>()", setup);
        Assert.Contains("Ensure<nogame.quests.Taxi.TaxiQuestCreator>()", setup);
    }


    [Fact]
    public void OlderSavesLoseTheirShellCar()
    {
        string module = Src(Dir + "HelloFishmongerModule.cs");
        Assert.Contains("OnAfterLoadGame += _onAfterLoadGame", module);
        Assert.Contains("e.Get<Creator>().CreatorId == Creator.CreatorId_Hardcoded", module);
        Assert.Contains("e.Get<EntityName>().Name == FishmongerCar.Name", module);
    }
}
