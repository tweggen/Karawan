using System;
using engine;
using engine.behave;
using engine.behave.strategies;
using engine.world.components;
using static engine.Logger;

namespace nogame.quests.Request;

/**
 * TALE S3-c (KAR-506): a request the player accepted - to the pickup, then to the delivery
 * point. Reaching it completes the request (help, the requester's needs, a favour); the
 * deadline passing, or giving up in the quest log, fails it (let_down) and ends the quest
 * with isSuccess: false. Ends exactly once (latch).
 */
public class RequestQuestStrategy : AOneOfStrategy
{
    private static readonly engine.Dc _dc = engine.Dc.TaleSocial;

    private readonly string _startPhase;
    private bool _ended;
    private float _sinceCheck;

    /*
     * KAR-527: the lift's passenger. The requester is held once the conversation that offered
     * the lift has ended (or at once, for a quest restored from a save), a stand-in follows the
     * player, and at the end the real NPC takes over (PassengerHandover).
     */
    private enum Ride { None, AwaitConversationEnd, AwaitSchedule, Riding }
    private Ride _ride = Ride.None;
    private readonly bool _isLift;
    private readonly int _targetNpcId = -1;      // S5-e3: a fight's target; -1 for every other quest
    private readonly int _requesterId;
    private readonly int _clusterIndex;
    private readonly int _deliverLocationId;
    private readonly System.Numerics.Vector3 _deliverPosition;
    private System.Numerics.Vector3 _holdPosition;
    private DefaultEcs.Entity _ePassenger;


    private void _tickRide()
    {
        if (_ended) return;
        var tm = I.Get<engine.tale.TaleManager>();
        if (_ride == Ride.AwaitConversationEnd)
        {
            // Not while the NPC still talks: holding it would pull it out of its own dialogue.
            var session = nogame.modules.tale.TaleNarrationBindings.Session;
            if (session != null && session.NpcId == _requesterId) return;

            // Where the NPC stands now - before the hold takes its entity out of the world.
            _holdPosition = _entityPositionOf(_requesterId) ?? _besideThePlayer();
            RequestQuestEvents.EnsureReporting(tm);   // KAR-537: before the hold, whoever was first
            tm.HoldForPlayer(_requesterId);
            _ride = Ride.AwaitSchedule;
        }
        if (_ride == Ride.AwaitSchedule)
        {
            // After a load the schedule may not be registered yet; the hold waits for it.
            var npc = tm.GetSchedule(_requesterId);
            if (npc == null) return;
            _ride = Ride.Riding;
            LiftPassenger.Spawn(npc, _holdPosition, e =>
            {
                if (_ended || !_entity.IsAlive)
                {
                    var dead = e;
                    I.Get<engine.joyce.HierarchyApi>().Delete(ref dead);
                    return;
                }
                _ePassenger = e;
                RequestQuestEvents.Push(RequestQuestEvents.Passenger, "created");
            });
            Trace(_dc, $"Lift: NPC {_requesterId} rides with the player from {_holdPosition}.");
        }
    }


    private void _endRide(bool success)
    {
        if (_ride == Ride.None || _ride == Ride.AwaitConversationEnd) return;   // never held
        System.Numerics.Vector3 place;
        int locationId;
        if (success)
        {
            locationId = _deliverLocationId;
            var location = I.Get<engine.tale.TaleManager>().GetSpatialModel(_clusterIndex)?.GetLocation(locationId);
            place = location?.EntryPositionFor(_requesterId) ?? _deliverPosition;
        }
        else
        {
            locationId = -1;
            var behavior = _ePassenger.IsAlive && _ePassenger.Has<engine.behave.components.Behavior>()
                ? _ePassenger.Get<engine.behave.components.Behavior>().Provider as FollowPlayerBehavior : null;
            place = behavior != null && !behavior.IsRiding ? behavior.Position : _besideThePlayer();
        }
        PassengerHandover.Say(RequestQuestRules.PassengerLine(success));
        PassengerHandover.Start(_ePassenger, _requesterId, locationId, place, walkThere: success);
        _ePassenger = default;
        _ride = Ride.None;
    }


    /*
     * TALE S5-e2 (KAR-564, plan §11.5): a raider dropped off at the rival's hangout - members of the
     * rival group who see the player there (25 m, line of sight) know at once who brought it.
     */
    public const float SeenAtDeliveryRadius = 25f;

    private void _seenAtDelivery(engine.tale.TaleManager tm, engine.tale.PlayerRequest request, System.DateTime now)
    {
        if (request.RivalGroupId < 0 || tm.PlayerRequests.Registry.Get(request.Type) is not { SeenAtDelivery: true }) return;
        var asker = tm.GetSchedule(request.RequesterId);
        if (asker == null) return;
        var at = nogame.modules.tale.TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? request.DeliverPosition;
        var seen = nogame.modules.tale.PlayerActionReporter.SeenBy(at,
            id => tm.GetSchedule(id)?.GroupId == request.RivalGroupId, SeenAtDeliveryRadius);
        Trace(_dc, $"S5-e: dropped a raider at group {request.RivalGroupId}'s hangout; {seen.Count} of them saw it.");
        if (seen.Count > 0) tm.FoundOut(asker, request.RivalGroupId, now);
    }


    /**
     * S5-e3: where an NPC is - its entity when materialised, else where its schedule puts it (a
     * location's door); null when it has no schedule. Logical thread.
     */
    public static System.Numerics.Vector3? PositionOf(int npcId)
    {
        foreach (var e in I.Get<Engine>().GetEcsWorld().GetEntities().With<engine.tale.components.TaleNpcId>().AsEnumerable())
        {
            if (e.Get<engine.tale.components.TaleNpcId>().NpcId != npcId) continue;
            if (e.Has<engine.joyce.components.Transform3ToWorld>()) return e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
        }
        var tm = I.Get<engine.tale.TaleManager>();
        return tm.GetSchedule(npcId) == null ? null : tm.GetWorldPosition(npcId, nogame.modules.tale.TaleNarrationBindings.GameNow());
    }


    private System.Numerics.Vector3? _entityPositionOf(int npcId)
    {
        foreach (var e in _engine.GetEcsWorld().GetEntities().With<engine.tale.components.TaleNpcId>().AsEnumerable())
        {
            if (e.Get<engine.tale.components.TaleNpcId>().NpcId != npcId) continue;
            if (!e.Has<engine.joyce.components.Transform3ToWorld>()) return null;
            return e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
        }
        return null;
    }


    private static System.Numerics.Vector3 _besideThePlayer()
    {
        var gs = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gs == null) return System.Numerics.Vector3.Zero;
        System.Numerics.Vector3 p = gs.PlayerPosition;
        System.Numerics.Quaternion q = gs.PlayerOrientation;
        return PassengerFollow.TargetFor(p, System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, q), 0f, 1.5f);
    }

    /* KAR-513 (d): the countdown under the compass, while the quest runs. */
    private DefaultEcs.Entity _eCountdown;
    private const uint CountdownColor = 0xffffaa22;   // amber, as the request markers
    private const uint UrgentColor = 0xffff4433;      // red


    private void _updateCountdown()
    {
        if (_ended || !_entity.IsAlive || !_entity.Has<RequestQuestData>()) return;
        var data = _entity.Get<RequestQuestData>();
        var now = nogame.modules.tale.TaleNarrationBindings.GameNow();
        string text = RequestQuestRules.CountdownText(data, now);
        uint color = RequestQuestRules.IsUrgent(data, now) ? UrgentColor : CountdownColor;
        if (!_eCountdown.IsAlive)
        {
            _eCountdown = _engine.CreateEntity("nogame.quests.request.countdown");
        }
        _eCountdown.Set(new engine.draw.components.OSDText(
            new System.Numerics.Vector2(768f / 2f - 128f, 64f), new System.Numerics.Vector2(256f, 16f),
            text, 10, color, 0x00000000, engine.draw.HAlign.Center));
    }


    private void _removeCountdown()
    {
        if (_eCountdown.IsAlive) _eCountdown.Dispose();
        _eCountdown = default;
    }


    public override string GetStartStrategy() => _startPhase;


    public RequestQuestStrategy(in RequestQuestData data)
    {
        _startPhase = RequestQuestRules.PhaseName(data.Phase);
        _isLift = data.IsLift;
        _requesterId = data.RequesterId;
        _clusterIndex = data.ClusterIndex;
        _deliverLocationId = data.DeliverLocationId;
        _deliverPosition = data.DeliverPosition;
        var pickupIcon = data.Type == "food_delivery" ? MapIcon.IconCode.Eat : MapIcon.IconCode.TaxiTarget;
        IStrategyPart pickup = new GoToStrategy { Controller = this, Position = data.PickupPosition, Icon = pickupIcon };
        if (data.HasTarget)
        {
            // S5-e3: a fight - the marker follows the target; the lesson ends the quest, not the arrival.
            _targetNpcId = data.TargetNpcId;
            pickup = new FollowNpcStrategy { Controller = this, NpcId = data.TargetNpcId, Start = data.PickupPosition };
        }
        Strategies = new()
        {
            { "pickup", pickup },
            { "deliver", new GoToStrategy { Controller = this, Position = data.DeliverPosition } }
        };
    }


    public override void GiveUpStrategy(IStrategyPart strategy)
    {
        if (_ended || !_entity.IsAlive || !_entity.Has<RequestQuestData>()) return;
        if (strategy == Strategies["pickup"])
        {
            _entity.Get<RequestQuestData>().Phase = 1;
            TriggerStrategy("deliver");
            RequestQuestEvents.Push(RequestQuestEvents.Phase, "deliver");
        }
        else if (strategy == Strategies["deliver"])
        {
            _end(true);
        }
    }


    /** The player gave up in the quest log (logical thread). */
    public void GiveUp() => _end(false);


    /* S5-e3: the player's interaction with the fight's target - a punch or a fight won is the lesson. */
    private void _onPlayerInteracted(int npcId, string interactionId)
    {
        if (npcId != _targetNpcId || !engine.tale.SideRules.TeachesALesson(interactionId)) return;
        _end(true);
    }


    private void _end(bool success, bool lapsed = false)
    {
        if (_ended || !_entity.IsAlive || !_entity.Has<RequestQuestData>()) return;
        _ended = true;
        _removeCountdown();
        if (_isLift) _endRide(success);
        var request = _entity.Get<RequestQuestData>().ToPlayerRequest();
        var now = nogame.modules.tale.TaleNarrationBindings.GameNow();
        var tm = I.Get<engine.tale.TaleManager>();
        if (success)
        {
            tm.CompletePlayerRequest(request, now);
            _seenAtDelivery(tm, request, now);
        }
        else if (lapsed) tm.PlayerRequests.Lapse(request);
        else tm.FailPlayerRequest(request, now);
        Trace(_dc, $"Request quest {request.Type} for npc={request.RequesterId} {(success ? "fulfilled" : "failed")}.");
        TriggerStrategy(null);
        I.Get<engine.quest.QuestFactory>().DeactivateQuest(_entity, success);
        RequestQuestEvents.Push(RequestQuestEvents.Ended, success ? "success" : "failed");
    }


    /* The deadline in game time, checked about once a real second on the logical thread. */
    private void _onLogicalFrame(object sender, float dt)
    {
        /*
         * KAR-537: after a load the quest is rebuilt before the TALE module exists (it comes with
         * the root scene); I.Get<TaleManager> threw on the logical thread and killed the game.
         * Until TALE is there the quest waits - no ride, no deadline.
         */
        if (I.TryGet<engine.tale.TaleManager>() == null) return;
        if (_ride is Ride.AwaitConversationEnd or Ride.AwaitSchedule) _tickRide();
        _sinceCheck += dt;
        if (_sinceCheck < 1f) return;
        _sinceCheck = 0f;
        if (_ended || !_entity.IsAlive || !_entity.Has<RequestQuestData>()) return;
        if (_targetNpcId >= 0 && I.Get<engine.tale.TaleManager>().GetSchedule(_targetNpcId) == null)
            _end(false, lapsed: true);   // S5-e3: the target is gone - nobody's fault
        else if (RequestQuestRules.IsOverdue(_entity.Get<RequestQuestData>(), nogame.modules.tale.TaleNarrationBindings.GameNow()))
            _end(false);
        else
            _updateCountdown();
    }


    public override void OnAttach(in Engine engine0, in DefaultEcs.Entity entity)
    {
        base.OnAttach(engine0, entity);
        _engine.OnLogicalFrame += _onLogicalFrame;
        if (_targetNpcId >= 0 && I.TryGet<engine.tale.TaleManager>() is { } tmFight) tmFight.PlayerInteracted += _onPlayerInteracted;
        _sinceCheck = 1f;   // show the countdown on the first frame, not a second later
        if (_isLift) _ride = Ride.AwaitConversationEnd;
        RequestQuestEvents.Push(RequestQuestEvents.Phase, _startPhase);
    }


    public override void OnDetach(in DefaultEcs.Entity entity)
    {
        if (_engine != null) _engine.OnLogicalFrame -= _onLogicalFrame;
        if (_targetNpcId >= 0 && I.TryGet<engine.tale.TaleManager>() is { } tmFight) tmFight.PlayerInteracted -= _onPlayerInteracted;
        _removeCountdown();
        /*
         * KAR-527: the quest went away without ending (a new game, a load). The ownerless
         * stand-in would otherwise follow the player forever. The NPC stays held: a restored quest
         * holds it again, and otherwise RequestQuestModule's orphan check releases it.
         */
        if (!_ended && _ePassenger.IsAlive)
        {
            var e = _ePassenger;
            I.Get<engine.joyce.HierarchyApi>().Delete(ref e);
            _ePassenger = default;
        }
        base.OnDetach(entity);
    }
}
