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
 * TALE S4b B-c (KAR-546; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.4, §2.6): what a
 * fight leaves in TALE - self-defence, the outcomes on the attacker, and the story the attacker
 * tells. Pinned here and not in the game script: the hearsay network pass runs on game-hour
 * boundaries and passes a fact with chance 0.8 (plan §6, round 5).
 */
public class ConfrontationOutcomeTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);
    private const int Cluster = 3;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "models", "nogame.interactions.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }


    private static InteractionTypeRegistry Shipped()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var registry = new InteractionTypeRegistry();
        foreach (var node in JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "models", "nogame.interactions.json")))!.AsArray())
        {
            var def = JsonSerializer.Deserialize<InteractionTypeDefinition>(node!.ToJsonString(), options);
            registry.Add(def!.Id, def);
        }
        registry.FinalizeOrder();
        return registry;
    }


    private static NpcSchedule Npc(int index) => new()
    {
        NpcId = NpcSchedule.MakeNpcId(Cluster, index), ClusterIndex = Cluster, NpcIndex = index,
        Role = "hustler", Seed = index,
        Properties = new Dictionary<string, float> { ["fear"] = 0.15f, ["anger"] = 0.5f, ["wealth"] = 0.2f, ["reputation"] = 0.5f },
        Trust = new Dictionary<int, float>()
    };


    private static (TaleManager Tm, PlayerInteractions Pi) Setup(params NpcSchedule[] npcs)
    {
        var tm = new TaleManager();
        foreach (var npc in npcs) tm.RegisterNpc(npc);
        var pi = new PlayerInteractions(tm, Shipped());
        tm.PlayerInteractions = pi;
        return (tm, pi);
    }


    private sealed class AlwaysRandom : Random
    {
        public override double NextDouble() => 0.0;
        public override int Next() => 0;
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }


    [Fact]
    public void SelfDefenceCountsEveryPunchAndLeavesNoNewGrudge()
    {
        var attacker = Npc(1);
        var (_, pi) = Setup(attacker);
        Assert.True(pi.Apply(attacker.NpcId, "defend_self", T0).Applied);
        Assert.True(pi.Apply(attacker.NpcId, "defend_self", T0).Applied);   // cooldown 0, repeatScale 1
        Assert.Equal(0.65f, attacker.Properties["fear"], 3);                  // 0.15 + 0.25 + 0.25: it flees
        Assert.False(attacker.Properties.ContainsKey("player_fact.hit_me"));
        Assert.True(ConfrontationRules.TooAfraid(attacker));
    }


    [Fact]
    public void ABystanderOfAFightDoesNotGetToKnowThePlayer()
    {
        var attacker = Npc(1);
        var bystander = Npc(2);
        var (_, pi) = Setup(attacker, bystander);
        var at = new Vector3(10, 0, 10);
        var report = pi.Report(attacker.NpcId, "defend_self", at, T0,
            new[] { (bystander.NpcId, at + new Vector3(3, 0, 0)) });
        Assert.True(report.Victim.Applied);
        Assert.Single(report.Witnesses);
        Assert.Equal(1f, bystander.Properties["player_fact.saw_fight"]);
        Assert.False(PlayerTrust.Knows(bystander));   // no zero-delta trust entry (plan §2.6)
    }


    [Fact]
    public void TheWinnerKeepsWhatItTookAndTheLoserRemembers()
    {
        var winner = Npc(1);
        var loser = Npc(2);
        var (_, pi) = Setup(winner, loser);
        Assert.True(pi.Apply(winner.NpcId, "beat_player", T0, cashPaid: 100f).Applied);
        Assert.Equal(0.2f, winner.Properties["anger"], 3);         // 0.5 - 0.3
        Assert.Equal(0.6f, winner.Properties["reputation"], 3);
        Assert.Equal(0.4f, winner.Properties["wealth"], 3);        // 0.2 + 100 * 0.002
        Assert.Equal(1f, winner.Properties["player_fact.beat_him"]);

        Assert.True(pi.Apply(loser.NpcId, "lost_to_player", T0).Applied);
        Assert.Equal(0.35f, loser.Properties["fear"], 3);
        Assert.Equal(0.4f, loser.Properties["reputation"], 3);
        Assert.Equal(1f, loser.Properties["player_fact.lost_to_player"]);
    }


    /*
     * The attacker tells: it knows the player, at trust "feared" (Regard -1). A bystander with no
     * entry never would (round 3, finding 1).
     */
    [Theory]
    [InlineData("player_fact.lost_to_player", "fights_back")]
    [InlineData("player_fact.beat_him", "got_beaten")]
    public void TheAttackerTellsItsGroupmate(string fact, string heard)
    {
        var attacker = Npc(1);
        attacker.Trust[PlayerTrust.Key] = 0f;
        attacker.Properties[fact] = 1f;
        var groupmate = Npc(2);
        Assert.True(PlayerGossip.HasSomethingToTell(attacker, T0));
        Assert.True(PlayerGossip.Tell(attacker, groupmate, 0.6f, T0, new AlwaysRandom()));
        Assert.Contains(heard, groupmate.Hearsay!.Facts);
        Assert.Contains(heard, PlayerGossip.HeardFacts);
    }


    /*
     * The new greetings come before group_warm/group_cold: the attacker's close ties are its
     * groupmates, and after one punch their group's standing is -0.5 - they would take
     * group_cold and never hear of it (round 4, finding 1).
     */
    [Theory]
    [InlineData("tale.generic.json")]
    [InlineData("tale.tag.routine.json")]
    public void TheNewGreetingsComeBeforeTheGroupBranches(string script)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "models", "tale", "conversations", script)))!;
        var gates = doc["nodes"]!["entry"]!["flow"]!.AsArray().First(s => s!["goto"] != null)!["goto"]!.AsArray()
            .Select(g => g!["goto"]?.GetValue<string>()).ToList();
        int i(string n) => gates.IndexOf(n);
        Assert.True(i("at_war") >= 0 && i("at_war") < i("heard_fights_back"));
        Assert.True(i("heard_fights_back") < i("group_warm") && i("heard_fights_back") < i("group_cold"));
        Assert.True(i("heard_got_beaten") < i("group_warm") && i("heard_got_beaten") < i("group_cold"));
        Assert.NotNull(doc["nodes"]!["heard_fights_back"]);
        Assert.NotNull(doc["nodes"]!["heard_got_beaten"]);
    }
}
