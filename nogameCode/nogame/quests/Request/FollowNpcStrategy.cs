using System;
using System.Numerics;
using engine;
using engine.behave;
using engine.world.components;

namespace nogame.quests.Request;

/**
 * TALE S5-e3 (KAR-565, plan TALE-S5-SURFACING.md §11.6): a fight's leg of a request quest - a marker
 * on one NPC, moved after it once a second when it has gone more than MoveAfter metres. Reaching it
 * ends nothing: the lesson does (RequestQuestStrategy listens for the player's interaction).
 */
public class FollowNpcStrategy : AEntityStrategyPart
{
    public required int NpcId { get; init; }
    public required Vector3 Start { get; init; }

    /** The marker follows the NPC once it is this far from where the marker stands (metres). */
    public const float MoveAfter = 8f;

    private engine.quest.ToLocation _target;
    private Vector3 _markedAt;
    private float _sinceCheck;


    private void _mark(Vector3 at)
    {
        _unmark();
        _markedAt = at;
        var v3 = at with { Y = I.Get<engine.world.MetaGen>().Loader.GetCitySurfaceHeightAt(at) };
        _target = new engine.quest.ToLocation()
        {
            OwnerQuestEntity = _entity,
            TransportType = engine.navigation.TransportationType.Car,
            RelativePosition = v3,
            SensitivePhysicsName = nogame.modules.playerhover.MainPlayModule.PhysicsStem,
            SensitiveRadius = 10f,
            MapCameraMask = nogame.modules.map.Module.MapCameraMask,
            MapIcon = MapIcon.IconCode.TaxiTarget,
            OnReachTarget = () => { }
        };
        _target.ModuleActivate();
    }


    private void _unmark()
    {
        _target?.ModuleDeactivate();
        _target?.Dispose();
        _target = null;
    }


    private void _onLogicalFrame(object sender, float dt)
    {
        _sinceCheck += dt;
        if (_sinceCheck < 1f) return;
        _sinceCheck = 0f;
        var at = RequestQuestStrategy.PositionOf(NpcId);
        if (at is { } p && Vector3.DistanceSquared(p with { Y = 0f }, _markedAt with { Y = 0f }) > MoveAfter * MoveAfter)
            _mark(p);
    }


    public override void OnEnter()
    {
        _mark(RequestQuestStrategy.PositionOf(NpcId) ?? Start);
        I.Get<Engine>().OnLogicalFrame += _onLogicalFrame;
    }


    public override void OnExit()
    {
        I.Get<Engine>().OnLogicalFrame -= _onLogicalFrame;
        _unmark();
    }
}
