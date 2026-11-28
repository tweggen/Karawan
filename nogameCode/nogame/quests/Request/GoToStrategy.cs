using System;
using System.Numerics;
using engine;
using engine.behave;
using engine.world.components;

namespace nogame.quests.Request;

/**
 * TALE S3-c: one leg of a request quest - a marker at a position the player drives to.
 * Like the taxi's PickupStrategy: the marker rests on the city surface, routed for a car,
 * shown only while the quest is followed.
 */
public class GoToStrategy : AEntityStrategyPart
{
    public required Vector3 Position { get; init; }
    public MapIcon.IconCode Icon { get; init; } = MapIcon.IconCode.TaxiTarget;

    private engine.quest.ToLocation _target;


    public override void OnEnter()
    {
        var v3 = Position with { Y = I.Get<engine.world.MetaGen>().Loader.GetCitySurfaceHeightAt(Position) };
        _target = new engine.quest.ToLocation()
        {
            OwnerQuestEntity = _entity,
            TransportType = engine.navigation.TransportationType.Car,
            RelativePosition = v3,
            SensitivePhysicsName = nogame.modules.playerhover.MainPlayModule.PhysicsStem,
            SensitiveRadius = 10f,
            MapCameraMask = nogame.modules.map.Module.MapCameraMask,
            MapIcon = Icon,
            OnReachTarget = () => Controller.GiveUpStrategy(this)
        };
        _target.ModuleActivate();
    }


    public override void OnExit()
    {
        _target?.ModuleDeactivate();
        _target?.Dispose();
        _target = null;
    }
}
