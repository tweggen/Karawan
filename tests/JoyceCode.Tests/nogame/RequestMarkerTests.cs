using System.IO;
using System.Text.Json.Nodes;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-515: the request markers. The module is game-layer ECS, so this pins its contract: a
 * marked NPC is one that asks (the same FindPlayerOffer the conversation uses), nobody is
 * marked while a request quest runs, and the property that switches it is declared, on by
 * default.
 */
public class RequestMarkerTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "models", "nogame.properties.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }


    [Fact]
    public void ThePropertyIsDeclared_AndOnByDefault()
    {
        var props = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "models", "nogame.properties.json")))!;
        Assert.True((bool)props["nogame.tale.requestMarkers"]!);
    }


    [Fact]
    public void AMarkedNpcIsOneThatAsks_AndNobodyIsMarkedWhileARequestQuestRuns()
    {
        string src = File.ReadAllText(Path.Combine(Root(), "nogameCode", "nogame", "modules", "tale", "RequestMarkerModule.cs"));
        Assert.Contains("taleManager.FindPlayerOffer(npcId, now)", src);
        Assert.Contains("TaleNarrationBindings.PlayerHasRequestQuest()", src);

        string bindings = File.ReadAllText(Path.Combine(Root(), "nogameCode", "nogame", "modules", "tale", "TaleNarrationBindings.cs"));
        Assert.Contains("I.Get<TaleManager>().FindPlayerOffer(schedule.NpcId, now)", bindings);

        string scene = File.ReadAllText(Path.Combine(Root(), "nogameCode", "nogame", "scenes", "root", "Scene.cs"));
        Assert.Contains("RequestMarkerModule", scene);
    }
}
