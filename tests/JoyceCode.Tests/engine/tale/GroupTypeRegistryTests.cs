using System.Collections.Generic;
using System.Linq;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/// <summary>
/// GroupTypeRegistry classification tests. The registry drives the group
/// Type strings baked into sc-{hash} scenarios; an empty registry silently
/// classifies every group as "social" (the pre-Phase-E Chushi bug), so the
/// first test documents that behavior as a regression guard.
/// </summary>
public class GroupTypeRegistryTests
{
    private static NpcSchedule MakeNpc(int id, string role,
        float wealth, float morality, float reputation = 0.5f)
    {
        return new NpcSchedule
        {
            NpcId = id,
            Seed = id,
            Role = role,
            Properties = new Dictionary<string, float>
            {
                { "wealth", wealth },
                { "morality", morality },
                { "reputation", reputation },
                { "anger", 0f },
                { "fear", 0f }
            }
        };
    }

    private static Dictionary<int, NpcSchedule> ToDict(params NpcSchedule[] npcs)
        => npcs.ToDictionary(n => n.NpcId);

    /// <summary>
    /// Builds the same registry content as models/nogame.group-types.json
    /// (mirrored by Chushi/ConsoleMain.cs and TestRunner/TestRunnerMain.cs).
    /// </summary>
    internal static GroupTypeRegistry MakeDefaultRegistry()
    {
        var r = new GroupTypeRegistry();
        r.Add("patrol_unit", new GroupTypeDefinition
        {
            Id = "patrol_unit", DisplayName = "Patrol Unit", Priority = 100,
            Rules = { new GroupClassificationRule
                { Type = "authority_threshold", Parameters = { ["minimum_ratio"] = 0.5f } } }
        });
        r.Add("criminal", new GroupTypeDefinition
        {
            Id = "criminal", DisplayName = "Criminal Syndicate", Priority = 90,
            Rules = { new GroupClassificationRule
                { Type = "combined_threshold", Parameters = { ["wealth_max"] = 0.3f, ["morality_max"] = 0.4f } } },
            Tension = { ["patrol_unit"] = 2f, ["trade"] = 1.5f }
        });
        r.Add("trade", new GroupTypeDefinition
        {
            Id = "trade", DisplayName = "Trading Partnership", Priority = 80,
            Rules =
            {
                new GroupClassificationRule { Type = "trader_threshold", Parameters = { ["minimum_ratio"] = 0.4f } },
                new GroupClassificationRule { Type = "combined_threshold", Parameters = { ["wealth_min"] = 0.5f } }
            }
        });
        r.Add("social", new GroupTypeDefinition
        {
            Id = "social", DisplayName = "Social Circle", Priority = 0
        });
        return r;
    }

    [Fact]
    public void EmptyRegistry_ClassifiesEverythingAsSocial()
    {
        var registry = new GroupTypeRegistry();
        var npcs = ToDict(
            MakeNpc(1, "drifter", wealth: 0.05f, morality: 0.05f),
            MakeNpc(2, "drifter", wealth: 0.05f, morality: 0.05f),
            MakeNpc(3, "drifter", wealth: 0.05f, morality: 0.05f));

        // Even an unambiguously criminal group falls through to "social"
        // when no types are registered.
        Assert.Equal("social", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    [Fact]
    public void CriminalRule_FiresOnPoorImmoralGroup()
    {
        var registry = MakeDefaultRegistry();
        var npcs = ToDict(
            MakeNpc(1, "drifter", wealth: 0.1f, morality: 0.2f),
            MakeNpc(2, "hustler", wealth: 0.2f, morality: 0.3f),
            MakeNpc(3, "drifter", wealth: 0.15f, morality: 0.1f));

        Assert.Equal("criminal", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    [Fact]
    public void TradeRule_FiresOnWealthyReputableGroup()
    {
        var registry = MakeDefaultRegistry();
        var npcs = ToDict(
            MakeNpc(1, "merchant", wealth: 0.7f, morality: 0.6f, reputation: 0.6f),
            MakeNpc(2, "merchant", wealth: 0.8f, morality: 0.7f, reputation: 0.7f),
            MakeNpc(3, "worker", wealth: 0.6f, morality: 0.5f, reputation: 0.5f));

        Assert.Equal("trade", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    /**
     * KAR-477: wealth and reputation alone no longer make a trading partnership - a
     * well-off circle of office workers and socialites is social. Before, it was trade, and
     * 32 of 45 groups over four medium bakes were.
     */
    [Fact]
    public void AWellOffGroupWithoutTradersIsSocial()
    {
        var registry = MakeDefaultRegistry();
        var npcs = ToDict(
            MakeNpc(1, "worker", wealth: 0.8f, morality: 0.6f, reputation: 0.8f),
            MakeNpc(2, "worker", wealth: 0.7f, morality: 0.7f, reputation: 0.7f),
            MakeNpc(3, "socialite", wealth: 0.6f, morality: 0.6f, reputation: 0.9f));

        Assert.Equal("social", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }


    [Fact]
    public void TradeNeedsTradersAndMeans()
    {
        var registry = MakeDefaultRegistry();
        // Two of five trade (40 %), and the group is not poor: trade, whatever its reputation.
        var npcs = ToDict(
            MakeNpc(1, "merchant", wealth: 0.6f, morality: 0.6f, reputation: 0.2f),
            MakeNpc(2, "hustler", wealth: 0.6f, morality: 0.6f, reputation: 0.2f),
            MakeNpc(3, "worker", wealth: 0.6f, morality: 0.6f, reputation: 0.2f),
            MakeNpc(4, "worker", wealth: 0.5f, morality: 0.6f, reputation: 0.2f),
            MakeNpc(5, "drifter", wealth: 0.5f, morality: 0.6f, reputation: 0.2f));
        Assert.Equal("trade", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));

        // Traders who are poor are not a trading partnership.
        var poor = ToDict(
            MakeNpc(1, "merchant", wealth: 0.3f, morality: 0.6f),
            MakeNpc(2, "merchant", wealth: 0.4f, morality: 0.6f),
            MakeNpc(3, "worker", wealth: 0.4f, morality: 0.6f));
        Assert.Equal("social", registry.ClassifyGroup(poor.Keys.ToList(), poor));
    }


    /**
     * The registry is written out three times besides models/nogame.group-types.json -
     * Chushi (the bake), TestRunner (the TALE suite) and this file - because they do not
     * read the JSON. Every rule of the JSON must appear in each copy, or the bake types
     * groups by different rules than the game.
     */
    [Fact]
    public void TheCodeMirrorsMatchTheShippedGroupTypes()
    {
        string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(global::engine.GameRoot.PathTo("JoyceCode"), ".."));
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(
            System.IO.Path.Combine(root, "models", "nogame.group-types.json")))!.AsArray();

        foreach (var file in new[] { "Chushi/ConsoleMain.cs", "TestRunner/TestRunnerMain.cs",
                                     "tests/JoyceCode.Tests/engine/tale/GroupTypeRegistryTests.cs" })
        {
            string src = System.Text.RegularExpressions.Regex.Replace(
                System.IO.File.ReadAllText(System.IO.Path.Combine(root, file)), @"\s+", "");
            foreach (var type in json)
            {
                foreach (var rule in type!["rules"]!.AsArray())
                {
                    string ruleType = rule!["type"]!.GetValue<string>();
                    var parms = rule["parameters"]!.AsObject()
                        .Select(kv => $"[\"{kv.Key}\"]={kv.Value!.GetValue<float>().ToString(System.Globalization.CultureInfo.InvariantCulture)}f");
                    string expected = $"Type=\"{ruleType}\",Parameters={{{string.Join(",", parms)}}}";
                    Assert.True(src.Contains(expected), $"{file} lacks {type["id"]}'s rule {expected}");
                }
            }
            // TALE S4-b: the tension factors, as one initializer per type.
            foreach (var type in json)
            {
                if (type!["tension"] is not System.Text.Json.Nodes.JsonObject tension) continue;
                var entries = tension.Select(kv =>
                    $"[\"{kv.Key}\"]={kv.Value!.GetValue<float>().ToString(System.Globalization.CultureInfo.InvariantCulture)}f");
                string expected = $"Tension={{{string.Join(",", entries)}}}";
                Assert.True(src.Contains(expected), $"{file} lacks {type["id"]}'s tension {expected}");
            }
            // The old trade rule, as a mirror wrote it.
            Assert.DoesNotContain("[\"wealth_min\"]=0.5f,[\"reputation_min\"]", src);
        }
    }


    [Fact]
    public void PatrolRule_FiresOnMajorityAuthority()
    {
        var registry = MakeDefaultRegistry();
        var npcs = ToDict(
            MakeNpc(1, "authority", wealth: 0.4f, morality: 0.8f),
            MakeNpc(2, "authority", wealth: 0.4f, morality: 0.8f),
            MakeNpc(3, "worker", wealth: 0.4f, morality: 0.8f));

        Assert.Equal("patrol_unit", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    [Fact]
    public void PriorityOrder_PatrolBeatsCriminalWhenBothMatch()
    {
        var registry = MakeDefaultRegistry();
        // Poor, immoral AND majority-authority: patrol_unit (priority 100)
        // must win over criminal (priority 90).
        var npcs = ToDict(
            MakeNpc(1, "authority", wealth: 0.1f, morality: 0.2f),
            MakeNpc(2, "authority", wealth: 0.1f, morality: 0.2f),
            MakeNpc(3, "drifter", wealth: 0.1f, morality: 0.2f));

        Assert.Equal("patrol_unit", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    [Fact]
    public void NoRuleMatches_FallsBackToSocial()
    {
        var registry = MakeDefaultRegistry();
        // Middle-of-the-road group: not poor enough for criminal, not
        // wealthy enough for trade, no authority members.
        var npcs = ToDict(
            MakeNpc(1, "worker", wealth: 0.4f, morality: 0.6f, reputation: 0.4f),
            MakeNpc(2, "worker", wealth: 0.45f, morality: 0.7f, reputation: 0.4f),
            MakeNpc(3, "socialite", wealth: 0.4f, morality: 0.8f, reputation: 0.45f));

        Assert.Equal("social", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }

    [Fact]
    public void EmptyMemberList_ReturnsUnknown()
    {
        var registry = MakeDefaultRegistry();
        Assert.Equal("unknown", registry.ClassifyGroup(new List<int>(), new Dictionary<int, NpcSchedule>()));
    }


    [Fact]
    public void UnknownRuleType_NeverMatches_AndClassificationFallsThrough()
    {
        // property_threshold was removed (KAR-436). A type that still uses it
        // must not win, even at the highest priority: classification goes on
        // to the next type that does match.
        var registry = MakeDefaultRegistry();
        registry.Add("legacy", new GroupTypeDefinition
        {
            Id = "legacy", DisplayName = "Legacy", Priority = 1000,
            Rules = { new GroupClassificationRule
                { Type = "property_threshold", Parameters = { ["property"] = 0f, ["value"] = 0.9f } } }
        });
        var npcs = ToDict(
            MakeNpc(1, "drifter", wealth: 0.1f, morality: 0.2f),
            MakeNpc(2, "hustler", wealth: 0.2f, morality: 0.3f),
            MakeNpc(3, "drifter", wealth: 0.15f, morality: 0.1f));

        Assert.Equal("criminal", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
        // Asked twice: still no match (the warning is emitted only once).
        Assert.Equal("criminal", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }


    /**
     * KAR-595: wealth is the members' median. The start city's baked gang after the first
     * re-detect (measured 2026-12-16): a nightworker, a rich upright merchant and a socialite -
     * mean wealth 0.33 (not criminal), median 0.05.
     */
    [Fact]
    public void Wealth_IsTheMedian_SoOneRichMemberDoesNotDecide()
    {
        var registry = MakeDefaultRegistry();
        var npcs = ToDict(
            MakeNpc(51, "nightworker", wealth: 0.05f, morality: 0.29f),
            MakeNpc(66, "merchant", wealth: 0.93f, morality: 1.00f),
            MakeNpc(191, "socialite", wealth: 0.00f, morality: 0.00f));

        Assert.Equal("criminal", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
    }


    /**
     * KAR-595 (owner): morality is the ruthless core's, the lower quartile. A rich, ruthless boss
     * with three broke, fairly decent recruits: mean morality 0.45 and median 0.6 say "not a
     * gang", mean wealth 0.3 too; the median wealth and the core's morality say it is one.
     */
    [Fact]
    public void Morality_IsTheRuthlessCore_SoDecentRecruitsDoNotUnmakeAGang()
    {
        var registry = MakeDefaultRegistry();
        var gang = ToDict(
            MakeNpc(1, "hustler", wealth: 0.9f, morality: 0.0f),
            MakeNpc(2, "drifter", wealth: 0.1f, morality: 0.6f),
            MakeNpc(3, "drifter", wealth: 0.1f, morality: 0.6f),
            MakeNpc(4, "drifter", wealth: 0.1f, morality: 0.6f));
        Assert.Equal("criminal", registry.ClassifyGroup(gang.Keys.ToList(), gang));

        // Without a ruthless member there is no core: a broke, decent circle is no gang.
        gang[1].Properties["morality"] = 0.6f;
        Assert.Equal("social", registry.ClassifyGroup(gang.Keys.ToList(), gang));
    }


    [Fact]
    public void Quantile_IsTheNearestRank_TheValueAShareOfTheMembersAreAtOrBelow()
    {
        var npcs = ToDict(
            MakeNpc(1, "drifter", wealth: 0.5f, morality: 0.8f),
            MakeNpc(2, "drifter", wealth: 0.5f, morality: 0.1f),
            MakeNpc(3, "drifter", wealth: 0.5f, morality: 0.6f),
            MakeNpc(4, "drifter", wealth: 0.5f, morality: 0.4f),
            MakeNpc(5, "drifter", wealth: 0.5f, morality: 0.9f));
        // Sorted 0.1 0.4 0.6 0.8 0.9: a quarter of five rounds up to two members.
        Assert.Equal(0.4f, GroupAggregates.QuantileOf(npcs.Keys, npcs, "morality", 0.7f, 0.25f), 5);
        Assert.Equal(0.1f, GroupAggregates.QuantileOf(npcs.Keys, npcs, "morality", 0.7f, 0f), 5);
        Assert.Equal(0.9f, GroupAggregates.QuantileOf(npcs.Keys, npcs, "morality", 0.7f, 1f), 5);
        Assert.Equal(0f, GroupAggregates.QuantileOf(new int[0], npcs, "morality", 0.7f, 0.25f));
    }


    [Fact]
    public void Median_OfAnEvenCount_IsTheMeanOfTheMiddleTwo()
    {
        var npcs = ToDict(
            MakeNpc(1, "drifter", wealth: 0.1f, morality: 0.2f),
            MakeNpc(2, "drifter", wealth: 0.3f, morality: 0.2f),
            MakeNpc(3, "drifter", wealth: 0.9f, morality: 0.2f),
            MakeNpc(4, "drifter", wealth: 0.0f, morality: 0.2f));
        Assert.Equal(0.2f, GroupAggregates.MedianOf(npcs.Keys, npcs, "wealth", 0.5f), 5);
        Assert.Equal(0f, GroupAggregates.MedianOf(new int[0], npcs, "wealth", 0.5f));
        // A member without the property counts with the fallback.
        npcs[4].Properties.Remove("wealth");
        Assert.Equal(0.4f, GroupAggregates.MedianOf(npcs.Keys, npcs, "wealth", 0.5f), 5);
    }


    /** Four drifters with the given median wealth and core (lower-quartile) morality. */
    private static Dictionary<int, NpcSchedule> Group(float wealth, float morality) => ToDict(
        MakeNpc(1, "drifter", wealth: 0f, morality: morality),
        MakeNpc(2, "drifter", wealth: wealth, morality: 1f),
        MakeNpc(3, "drifter", wealth: wealth, morality: 1f),
        MakeNpc(4, "drifter", wealth: 1f, morality: 1f));


    [Fact]
    public void AKeptCriminalGroup_StaysCriminalWithinTheMargin_AndLosesItBeyond()
    {
        var registry = MakeDefaultRegistry();
        float m = GroupTypeRegistry.TypeHysteresis;

        // Just past the strict limits (0.3/0.4): new, it is social; kept, still criminal.
        var edge = Group(0.3f + m / 2f, 0.4f + m / 2f);
        Assert.Equal("social", registry.ClassifyGroup(edge.Keys.ToList(), edge));
        Assert.Equal("criminal", registry.ClassifyGroup(edge.Keys.ToList(), edge, keptType: "criminal"));

        // Beyond the margin it goes - by wealth, or by morality.
        var rich = Group(0.3f + m * 1.5f, 0.2f);
        Assert.Equal("social", registry.ClassifyGroup(rich.Keys.ToList(), rich, keptType: "criminal"));
        var decent = Group(0.1f, 0.4f + m * 1.5f);
        Assert.Equal("social", registry.ClassifyGroup(decent.Keys.ToList(), decent, keptType: "criminal"));

        // The margin is the kept type's only: a social group at the edge does not become criminal.
        Assert.Equal("social", registry.ClassifyGroup(edge.Keys.ToList(), edge, keptType: "social"));
    }


    [Fact]
    public void AKeptPatrolUnit_KeepsItsTypeDownToTheLoweredAuthorityShare()
    {
        var registry = MakeDefaultRegistry();
        // 9 of 20 authority (45 %): under the 50 % limit, within 50 % - 10 %.
        var npcs = new Dictionary<int, NpcSchedule>();
        for (int i = 0; i < 20; i++)
            npcs[i] = MakeNpc(i, i < 9 ? "authority" : "office_worker", wealth: 0.6f, morality: 0.8f);
        Assert.Equal("social", registry.ClassifyGroup(npcs.Keys.ToList(), npcs));
        Assert.Equal("patrol_unit", registry.ClassifyGroup(npcs.Keys.ToList(), npcs, keptType: "patrol_unit"));
    }


    [Fact]
    public void AHigherPriorityType_ThatMatchesOutright_WinsOverTheKeptType()
    {
        var registry = MakeDefaultRegistry();
        // Poor and ruthless, and mostly police: a patrol unit, whatever it was before.
        var npcs = ToDict(
            MakeNpc(1, "authority", wealth: 0.1f, morality: 0.1f),
            MakeNpc(2, "authority", wealth: 0.1f, morality: 0.1f),
            MakeNpc(3, "drifter", wealth: 0.1f, morality: 0.1f));
        Assert.Equal("patrol_unit", registry.ClassifyGroup(npcs.Keys.ToList(), npcs, keptType: "criminal"));
    }
}
