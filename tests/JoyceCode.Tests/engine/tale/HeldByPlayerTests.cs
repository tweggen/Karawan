using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-525 (lift passenger L-a): the player holds a TALE NPC - it leaves the world, its schedule
 * stands still, and it is released at a place (docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md
 * §2.1, §2.5).
 */
public class HeldByPlayerTests
{
    private const int Cluster = 4;
    private static readonly DateTime T0 = new(2000, 1, 2, 12, 0, 0);
    private static readonly Vector3 Home = new(10, 0, 10);
    private static readonly Vector3 Shop = new(60, 0, 10);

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
        model.Locations.Add(new Location { Id = 2, Type = "shop", Position = Shop });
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
        var dir = Path.Combine(Path.GetTempPath(), "kar525-" + Guid.NewGuid().ToString("N"));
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

    private static (TaleManager Tm, NpcSchedule Passenger) Populated()
    {
        var tm = Manager();
        tm.PopulateClusterWith(Cluster, Model(), T0, _ => Enumerable.Range(0, 4).Select(Npc).ToList());
        return (tm, tm.GetNpcsInCluster(Cluster).Single(n => n.NpcIndex == 0));
    }


    [Fact]
    public void AHeldNpc_LeavesTheWorld_AndStandsStill()
    {
        var (tm, passenger) = Populated();
        var heard = new List<int>();
        tm.OnHold = heard.Add;
        string storylet = passenger.CurrentStorylet;
        int step = passenger.ScheduleStep;

        tm.HoldForPlayer(passenger.NpcId);

        Assert.Equal(new[] { passenger.NpcId }, heard);
        Assert.True(passenger.HeldByPlayer);
        Assert.True(passenger.HasPlayerDeviation);                       // saved
        Assert.DoesNotContain(passenger.NpcId, tm.GetNpcIdsInCluster(Cluster));
        Assert.DoesNotContain(passenger, tm.GetNpcsInCluster(Cluster));
        Assert.DoesNotContain(passenger, tm.GetNpcsInFragment(global::engine.world.Fragment.PosToIndex3(Home)));
        Assert.Equal(3, tm.GetNpcsInCluster(Cluster).Count);

        Assert.Null(tm.AdvanceNpc(passenger.NpcId, T0.AddHours(5)));     // frozen
        tm.CatchUpCluster(Cluster, T0.AddHours(5));
        Assert.Equal(storylet, passenger.CurrentStorylet);
        Assert.Equal(step, passenger.ScheduleStep);

        tm.DepopulateCluster(Cluster);
        Assert.Same(passenger, tm.GetSchedule(passenger.NpcId));         // kept
    }


    [Fact]
    public void Release_PlacesTheNpcAtTheLocation_AndItsStoryletHasEnded()
    {
        var (tm, passenger) = Populated();
        tm.HoldForPlayer(passenger.NpcId);
        passenger.IsInTransit = true;

        tm.ReleaseFromPlayer(passenger.NpcId, 2, new Vector3(999, 0, 999), T0.AddHours(1));

        Assert.False(tm.IsHeldByPlayer(passenger.NpcId));
        Assert.False(passenger.HeldByPlayer);
        Assert.False(passenger.IsInTransit);
        Assert.Equal(2, passenger.CurrentLocationId);
        Assert.Equal(T0.AddHours(1), passenger.CurrentEnd);
        Assert.True((passenger.CurrentWorldPosition - Shop).Length() < 10f, $"{passenger.CurrentWorldPosition}");
        Assert.Contains(passenger.NpcId, tm.GetNpcIdsInCluster(Cluster));
        Assert.NotNull(tm.AdvanceNpc(passenger.NpcId, T0.AddHours(1)));  // lives on
    }


    [Fact]
    public void Release_WithoutASpatialModel_UsesTheFallbackPosition()
    {
        var (tm, passenger) = Populated();
        tm.HoldForPlayer(passenger.NpcId);
        tm.DepopulateCluster(Cluster);                                   // drops the spatial model
        var fallback = new Vector3(60, 0, 12);
        tm.ReleaseFromPlayer(passenger.NpcId, 2, fallback, T0.AddHours(1));
        Assert.Equal(fallback, passenger.CurrentWorldPosition);
        Assert.Equal(2, passenger.CurrentLocationId);
    }


    [Fact]
    public void Release_WithoutALocation_StandsWhereItGotOut_NotAtHome()
    {
        var (tm, passenger) = Populated();
        tm.HoldForPlayer(passenger.NpcId);
        var dropPoint = new Vector3(33, 0, 44);
        tm.ReleaseFromPlayer(passenger.NpcId, -1, dropPoint, T0.AddHours(1));

        Assert.Equal(-1, passenger.CurrentLocationId);
        Assert.Equal(dropPoint, passenger.PositionAt(T0.AddHours(1), Model()));
        Assert.Equal(dropPoint, passenger.PositionAt(T0.AddHours(1), null));

        passenger.CurrentWorldPosition = Vector3.Zero;                   // never written: home
        Assert.Equal(Home, passenger.PositionAt(T0.AddHours(1), Model()));
    }


    [Fact]
    public void AHoldBeforeTheScheduleIsRegistered_IsHonoured_AsIsTheSavedFlag()
    {
        var tm = Manager();
        var npc = Npc(7);
        tm.HoldForPlayer(npc.NpcId);                                      // the quest restored first
        tm.RegisterNpc(npc);
        Assert.True(npc.HeldByPlayer);
        Assert.True(tm.IsHeldByPlayer(npc.NpcId));
        Assert.Null(tm.AdvanceNpc(npc.NpcId, T0));

        var saved = NpcScheduleJson.ToJson(npc);
        var loaded = NpcScheduleJson.FromJson(saved);
        Assert.True(loaded.HeldByPlayer);
        var tm2 = Manager();
        tm2.RegisterNpc(loaded);
        Assert.True(tm2.IsHeldByPlayer(loaded.NpcId));

        // A save from before KAR-525 has no flag and loads as not held.
        saved.Remove("heldByPlayer");
        Assert.False(NpcScheduleJson.FromJson(saved).HeldByPlayer);
        var notHeld = Npc(8);
        Assert.False(NpcScheduleJson.FromJson(NpcScheduleJson.ToJson(notHeld)).HeldByPlayer);
        Assert.False(NpcScheduleJson.ToJson(notHeld).ContainsKey("heldByPlayer"));
    }
}
