using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using engine;
using engine.world;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine;


/**
 * KAR-537: a saved entity names its creator by id, so the id must not depend on the order creators
 * registered in. It did: 512/513/514 in the session that saved, and in the session that loaded the
 * request quest's creator did not exist yet when loading began - the saved 514 resolved to nothing
 * and the game died. Ids now come from the creator type's full name.
 */
public class CreatorIdTests
{
    private readonly ITestOutputHelper _out;
    public CreatorIdTests(ITestOutputHelper output) => _out = output;


    [Fact]
    public void AnIdIsTheSameEverySessionAndAboveTheHardcodedRange()
    {
        ushort a = CreatorRegistry.StableIdOf("nogame.quests.Request.RequestQuestCreator");
        Assert.Equal(a, CreatorRegistry.StableIdOf("nogame.quests.Request.RequestQuestCreator"));
        Assert.True(a > global::engine.world.components.Creator.CreatorId_HardcodeMax);
        Assert.Equal(CreatorRegistry.StableIdOf(typeof(CreatorIdTests).FullName!),
            CreatorRegistry.StableIdOf(typeof(CreatorIdTests)));
    }


    /*
     * Every ICreator in the code base gets its own id - a source scan, because the creators live
     * in nogame, which this test project does not compile. A new creator whose name collides
     * fails here, not in a player's save.
     */
    [Fact]
    public void EveryCreatorInTheCodeBaseHasItsOwnId()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var creators = new List<string>();
        foreach (var dir in new[] { "JoyceCode", "nogameCode" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            string src = File.ReadAllText(file);
            var ns = Regex.Match(src, @"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline);
            foreach (Match m in Regex.Matches(src, @"class\s+(\w+)\s*:\s*[^{]*\bICreator\b"))
                creators.Add($"{ns.Groups[1].Value}.{m.Groups[1].Value}");
        }
        _out.WriteLine(string.Join("\n", creators.Select(c => $"{CreatorRegistry.StableIdOf(c)}  {c}")));
        Assert.Contains("nogame.quests.Request.RequestQuestCreator", creators);
        Assert.Contains("nogame.quests.Taxi.TaxiQuestCreator", creators);
        Assert.Contains("nogame.quests.HelloFishmonger.HelloFishmongerQuestCreator", creators);
        var ids = creators.Select(CreatorRegistry.StableIdOf).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }


    [Fact]
    public void ARegistryIdTakenByAnotherObjectIsRefused()
    {
        var reg = new GenericIdRegistry<string>(512);
        reg.Register("a", 600);
        reg.Register("a", 600);   // the same object again: fine
        Assert.ThrowsAny<Exception>(() => reg.Register("b", 600));
        Assert.True(reg.TryGet(600, out var got));
        Assert.Equal("a", got);
        Assert.False(reg.TryGet(601, out _));
    }
}
