using System;
using System.Numerics;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-578: a mid-transit NPC with no road path and no pavement nearby is spawned at the entry of
 * the nearer end, not on the chord between the two. The chord crosses ground with no pedestrian
 * lane at a blended height, and measured NPCs stood 4.7-15 m above the floor there.
 */
public class NearerTransitEntryTests
{
    private static readonly DateTime T0 = new(2000, 1, 2, 19, 0, 0);
    private static readonly Vector3 From = new(-10, 21, -420);
    private static readonly Vector3 To = new(300, 5, -100);

    private static SpatialModel Model()
    {
        var model = new SpatialModel();
        model.Locations.Add(new Location { Id = 1, Type = "home", Position = From });
        model.Locations.Add(new Location { Id = 2, Type = "shop", Position = To });
        model.BuildIndex();
        return model;
    }

    private static NpcSchedule InTransit() => new()
    {
        NpcId = 121, NpcIndex = 121, Seed = 1, Role = "hustler",
        CurrentLocationId = 2, IsInTransit = true,
        TransitFromLocationId = 1, TransitToLocationId = 2,
        TransitStart = T0, TransitEnd = T0.AddMinutes(6),
        Properties = new(), Trust = new()
    };


    [Fact]
    public void InTheFirstHalf_TheSourceEntry()
    {
        var model = Model();
        var npc = InTransit();
        Assert.Equal(model.GetLocation(1).EntryPositionFor(npc.NpcId), npc.NearerTransitEntry(T0, model));
        Assert.Equal(model.GetLocation(1).EntryPositionFor(npc.NpcId), npc.NearerTransitEntry(T0.AddMinutes(2.9), model));
    }


    [Fact]
    public void InTheSecondHalf_TheDestinationEntry()
    {
        var model = Model();
        var npc = InTransit();
        Assert.Equal(model.GetLocation(2).EntryPositionFor(npc.NpcId), npc.NearerTransitEntry(T0.AddMinutes(3), model));
        Assert.Equal(model.GetLocation(2).EntryPositionFor(npc.NpcId), npc.NearerTransitEntry(T0.AddMinutes(5.9), model));
    }


    [Fact]
    public void NeverABlendedPoint()
    {
        var model = Model();
        var npc = InTransit();
        var chord = npc.PositionAt(T0.AddMinutes(2), model);
        var entry = npc.NearerTransitEntry(T0.AddMinutes(2), model);
        Assert.NotEqual(chord, entry);
        Assert.True(entry == model.GetLocation(1).EntryPositionFor(npc.NpcId)
                    || entry == model.GetLocation(2).EntryPositionFor(npc.NpcId));
    }


    [Fact]
    public void OutsideTheTransit_OrWithoutAModel_Nothing()
    {
        var model = Model();
        var npc = InTransit();
        Assert.Null(npc.NearerTransitEntry(T0.AddMinutes(-1), model));
        Assert.Null(npc.NearerTransitEntry(T0.AddMinutes(6), model));
        Assert.Null(npc.NearerTransitEntry(T0, null));
        npc.IsInTransit = false;
        Assert.Null(npc.NearerTransitEntry(T0, model));
    }


    [Fact]
    public void AnUnknownEnd_Nothing()
    {
        var model = Model();
        var npc = InTransit();
        npc.TransitFromLocationId = 99;
        Assert.Null(npc.NearerTransitEntry(T0, model));
    }
}
