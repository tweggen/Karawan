using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-611 (owner): a killed NPC - run over, or beaten in a fight - vanishes from the world and never
 * reappears. TaleManager.Kill: out of every tick, encounter, gossip and spawn, out of its group,
 * saved; RemoveDeadFromWorld hands its body to the game once it has lain.
 */
public class KilledNpcTests
{
    private const int Cluster = 5;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);
    private static readonly Vector3 Home = new(10, 0, 10);

    private const string StoryletsJson = """
    [
      { "id": "idle_test", "roles": ["tester"], "duration_minutes": 30, "location": "current" },
      { "id": "wander", "roles": ["fallback_only"], "duration_minutes": 30, "location": "current" },
      { "id": "rest", "roles": ["fallback_only"], "duration_minutes": 60, "location": "current" }
    ]
    """;

    private static int Id(int i) => NpcSchedule.MakeNpcId(Cluster, i);

    private static SpatialModel Model()
    {
        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = Home });
        model.BuildIndex();
        return model;
    }

    private static NpcSchedule Npc(int i) => new()
    {
        NpcId = Id(i), NpcIndex = i, ClusterIndex = Cluster, Seed = i, Role = "tester",
        HomeLocationId = 1, WorkplaceLocationId = 1, CurrentLocationId = 1,
        HomePosition = Home, CurrentWorldPosition = Home,
        Properties = new(), Trust = new()
    };

    private static TaleManager Manager()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kar611-" + Guid.NewGuid().ToString("N"));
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

    private static (TaleManager Tm, NpcSchedule Victim) Populated()
    {
        var tm = Manager();
        tm.PopulateClusterWith(Cluster, Model(), T0, _ => Enumerable.Range(0, 4).Select(Npc).ToList());
        return (tm, tm.GetNpcsInCluster(Cluster).Single(n => n.NpcIndex == 0));
    }


    [Fact]
    public void AKilledNpc_LeavesTheWorld_AndItsSchedule_AndItsGroup()
    {
        var (tm, victim) = Populated();
        int group = tm.DeclareGroup(Cluster, new[] { victim.NpcId, Id(1), Id(2) }, "criminal");
        Assert.True(group >= 0);
        var killed = new List<(int, string)>();
        tm.NpcKilled += (id, cause) => killed.Add((id, cause));
        var removed = new List<int>();
        tm.OnRemoveDead = removed.Add;
        string storylet = victim.CurrentStorylet;

        Assert.True(tm.Kill(victim.NpcId, "run_over"));

        Assert.Equal(new[] { (victim.NpcId, "run_over") }, killed);
        Assert.Empty(removed);                                           // the body lies first
        Assert.True(tm.IsDead(victim.NpcId));
        Assert.True(victim.IsDead);
        Assert.True(victim.HasPlayerDeviation);                          // saved, never regenerated
        Assert.Equal(-1, victim.GroupId);
        Assert.DoesNotContain(victim.NpcId, tm.GetGroup(Cluster, group).MemberIds);
        Assert.Equal(2, tm.GetGroup(Cluster, group).MemberIds.Count);

        Assert.DoesNotContain(victim.NpcId, tm.GetNpcIdsInCluster(Cluster));
        Assert.DoesNotContain(victim, tm.GetNpcsInFragment(global::engine.world.Fragment.PosToIndex3(Home)));
        Assert.Null(tm.AdvanceNpc(victim.NpcId, T0.AddHours(5)));        // no schedule any more
        tm.CatchUpCluster(Cluster, T0.AddHours(5));
        Assert.Equal(storylet, victim.CurrentStorylet);

        Assert.False(tm.Kill(victim.NpcId, "fight"));                    // dead once
        Assert.Single(killed);

        tm.RemoveDeadFromWorld(victim.NpcId);
        Assert.Equal(new[] { victim.NpcId }, removed);
        tm.RemoveDeadFromWorld(Id(1));                                   // not dead: nothing
        Assert.Single(removed);
    }


    [Fact]
    public void ADeadNpc_StaysDead_WhenItsCityIsLeftAndPopulatedAgain()
    {
        var (tm, victim) = Populated();
        tm.Kill(victim.NpcId, "fight");

        tm.DepopulateCluster(Cluster);
        Assert.Same(victim, tm.GetSchedule(victim.NpcId));               // kept, as every known NPC
        // As the real generator (TalePopulationGenerator): the skip mask's NPC indices are not regenerated.
        tm.PopulateClusterWith(Cluster, Model(), T0.AddHours(1),
            mask => Enumerable.Range(0, 4).Where(i => mask == null || !mask.Contains(i)).Select(Npc).ToList());

        Assert.Same(victim, tm.GetSchedule(victim.NpcId));               // not regenerated from the seed
        Assert.True(tm.IsDead(victim.NpcId));
        Assert.DoesNotContain(victim.NpcId, tm.GetNpcIdsInCluster(Cluster));
        Assert.DoesNotContain(victim, tm.GetNpcsInFragment(global::engine.world.Fragment.PosToIndex3(Home)));
    }


    [Fact]
    public void TheDeath_IsSaved_AndHonouredOnLoad()
    {
        var (tm, victim) = Populated();
        tm.Kill(victim.NpcId, "run_over");

        var saved = NpcScheduleJson.ToJson(victim);
        Assert.True(saved["dead"]?.GetValue<bool>());
        var loaded = NpcScheduleJson.FromJson(saved);
        Assert.True(loaded.IsDead);

        var tm2 = Manager();
        tm2.RegisterNpc(loaded);
        Assert.True(tm2.IsDead(loaded.NpcId));
        Assert.Null(tm2.AdvanceNpc(loaded.NpcId, T0));

        // A kill recorded before the schedule is registered is honoured too.
        var tm3 = Manager();
        var later = Npc(9);
        tm3.Kill(later.NpcId, "fight");
        tm3.RegisterNpc(later);
        Assert.True(later.IsDead);

        // A living NPC carries no flag, and a save from before KAR-611 loads as alive.
        var alive = Npc(8);
        Assert.False(NpcScheduleJson.ToJson(alive).ContainsKey("dead"));
        saved.Remove("dead");
        Assert.False(NpcScheduleJson.FromJson(saved).IsDead);
    }
}
