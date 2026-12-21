using System;
using System.Numerics;
using builtin.tools;
using engine;
using engine.behave;
using engine.behave.strategies;
using engine.navigation;
using engine.news;
using engine.tale;
using engine.world;
using static engine.Logger;
using Behavior = engine.behave.components.Behavior;

namespace nogame.characters.citizen;

/// <summary>
/// Strategy for TALE-driven NPC entities.
/// Transitions: advance storylet → travel to destination → activity at location → repeat.
/// Also handles flee/recover from collisions (same as citizen EntityStrategy).
/// </summary>
public class TaleEntityStrategy : AOneOfStrategy
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private readonly int _npcId;
    private readonly TaleManager _taleManager;
    private readonly CharacterModelDescription _cmd;
    private readonly CharacterState _characterState;
    private readonly PositionDescription _startPosition;
    private PositionDescription _currentPosition;

    private readonly GoToStrategyPart _goTo;
    private readonly StayAtStrategyPart _stayAt;
    /** KAR-587: the `confront` part is a strategy of its own - engage, then down (FightStrategy). */
    private readonly FightStrategy _confront;
    private readonly WalkUpStrategyPart _walkUp;


    /*
     * The parts that interrupt the routine (flee, recover, confront - and, KAR-548, the walk-up):
     * what the NPC resumes after them is the part before; an interrupt or an arriving route waits.
     */
    private bool _interrupting(IStrategyPart active) =>
        active == Strategies["flee"] || active == Strategies["recover"] || active == _confront || active == _walkUp;
    private RoutingPreferences _routingPreferences;

    private float _positionSyncTimer = 0f;
    private const float PositionSyncInterval = 2f; // seconds

    /// <summary>
    /// Tier 2 mode: entity alive but strategy frozen (noticed but dematerialized).
    /// </summary>
    internal bool _isTier2 = false;

    /// <summary>
    /// Strategy that was active before a hit/crash interrupted with flee/recover.
    /// Used to resume the right state when flee/recover finishes.
    /// </summary>
    private string _preInterruptStrategyName = null;
    /** KAR-551: the interruption that gave up and is waiting for what it resumes; null while one runs. */
    private IStrategyPart _endedInterruption = null;

    /** Incremented per travel; a route that comes back for an older travel is dropped (S2b-d). */
    private int _travelGeneration;

    /// <summary>
    /// Seconds of real time per game day. Used to convert game-time
    /// storylet durations to real-time StayAt durations.
    /// </summary>
    public float RealSecondsPerGameDay { get; set; } = 60f * 60f;

    /// <summary>
    /// Get current routing preferences for this NPC.
    /// </summary>
    public RoutingPreferences RoutingPreferences => _routingPreferences;


    /* S1-d: a Hit/Crash the router attributed to the player becomes an assault / run-over. */
    private void _reportIfPlayer(Event ev, PlayerAction action)
    {
        if (ev.Code != CitizenCollisionRouter.PlayerCode) return;
        Vector3 at = _entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>()
            ? _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation
            : Vector3.Zero;
        nogame.modules.tale.PlayerActionReporter.Report(_npcId, action, at);
    }


    private void _onCrashEvent(Event ev)
    {
        // KAR-611: a body is not run over twice; it lies until it is taken away.
        if (_taleManager.IsDead(_npcId)) return;
        // S1-c: a crash ends this NPC's conversation before it collapses (no-op if not its partner).
        nogame.modules.tale.TaleNarrationBindings.EndByViolence(_npcId, PlayerAction.None, "crash event");
        _reportIfPlayer(ev, PlayerAction.RunOver);
        // S4b: a vehicle ends a fight - measured: the player's ship, boarded beside the attacker,
        // appears on it and knocks it over.
        if (GetActiveStrategy() == _confront || GetActiveStrategy() == _walkUp)
            Trace(_dc, $"NPC {_npcId}: a vehicle hit it ({(ev.Code == CitizenCollisionRouter.PlayerCode ? "the player's" : "not the player's")}) - its {ActivePartName} ends as a crash.");
        if (GetActiveStrategy() == _confront) _confront.NoteEnd(ConfrontEvents.ReasonCrash);
        if (GetActiveStrategy() == _walkUp) _walkUp.NoteEnd(ConfrontEvents.ReasonCrash);
        _capturePreInterruptStrategy();
        // KAR-611 (owner): a vehicle kills - it falls (recover's death animation) and never gets up.
        if (_taleManager.Kill(_npcId, ConfrontEvents.KilledByRunOver))
            ConfrontEvents.Push(ConfrontEvents.Killed, $"{_npcId}:{ConfrontEvents.KilledByRunOver}");
        TriggerStrategy("recover");
    }


    private void _onHitEvent(Event ev)
    {
        if (_taleManager.IsDead(_npcId)) return;   // KAR-611: a body neither flees nor fights
        var active = GetActiveStrategy();

        /*
         * TALE S4b (KAR-541, plan §2.4): in a fight the player's punch is judged by a logical hit
         * test (B-c), not by the hand's contact - a resting body can miss it, and counting both
         * would count one punch twice. So a router Hit from the player returns here, before it
         * is reported as a fresh assault.
         */
        if (active == _confront && ev.Code == CitizenCollisionRouter.PlayerCode) return;

        // S1-c: a hit ends this NPC's conversation before it flees (no-op if not its partner).
        nogame.modules.tale.TaleNarrationBindings.EndByViolence(_npcId, PlayerAction.None, "hit event");
        // Before the recover check: a punch during recovery still counts.
        _reportIfPlayer(ev, PlayerAction.Assault);
        if (active == Strategies["recover"]) return;
        // KAR-548: a hit ends a walk-up; what follows (a fight or flight) resumes the part before it.
        if (active == _walkUp) _walkUp.NoteEnd(ConfrontEvents.ReasonHit);

        // TALE S4b T1: a fighting role whose fear (after this punch) is still low hits back.
        if (ev.Code == CitizenCollisionRouter.PlayerCode && active != Strategies["flee"]
            && active != _confront && _mayConfront("hit back"))
        {
            return;
        }

        if (active == _confront)
            Trace(_dc, $"NPC {_npcId}: a weapon that is not the player's hit it mid-fight - it flees.");
        if (active == _confront) _confront.NoteEnd(ConfrontEvents.ReasonFled);
        _capturePreInterruptStrategy();
        if (ev.Code == CitizenCollisionRouter.PlayerCode) _fleeFromPlayer();
        else _prepareFlee(null);   // KAR-571: along the lanes too, forward
        TriggerStrategy("flee");
    }


    /*
     * TALE S4b (KAR-546): flee AWAY from the player - from a hit by the player or a lost fight.
     */
    private void _fleeFromPlayer()
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;
        _prepareFlee(gameState.PlayerPosition);
    }


    /** The latest flee prepared; a route that arrives for an older one is dropped (logical thread). */
    private int _fleeGeneration;


    /*
     * KAR-571: the flee runs along the pavement, away from <paramref name="threat"/> (null: from
     * behind the NPC - a hit that is not the player's). It used to be a straight line 30 m away at
     * the NPC's own height, through buildings, and under the road where the street rises.
     *
     * The route is builtin.modules.satnav.FleeWalk over the pedestrian NavMap, waypoints at the
     * lanes' walking heights. Finding the lane the NPC stands beside is a Task: complete at once
     * in the usual case, and then the route is set before the flee starts. Otherwise the flee
     * starts on a straight line and the lane route replaces it on the logical thread when it
     * arrives - only while this flee is still the active part.
     */
    private void _prepareFlee(Vector3? threat)
    {
        if (!_entity.IsAlive || !_entity.Has<engine.joyce.components.Transform3ToWorld>()) return;
        var m = _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix;
        Vector3 from = m.Translation;
        Vector3 t = threat ?? from - Vector3.Transform(-Vector3.UnitZ, Quaternion.CreateFromRotationMatrix(m));

        int generation = ++_fleeGeneration;
        var flee = (FleeStrategy)Strategies["flee"];
        var pod = new PositionDescription(_startPosition) { Position = from };
        float offset = _routingPreferences?.SidewalkOffset ?? builtin.modules.satnav.PedestrianRoute.SidewalkOffset;
        flee.Navigator = _straightFlee(from, t, pod);

        System.Threading.Tasks.Task<builtin.modules.satnav.desc.NavCursor> task;
        try
        {
            var top = I.TryGet<builtin.modules.satnav.desc.NavMap>()?.TopCluster;
            if (top == null)
            {
                Trace(_dc, $"NPC {_npcId} flees in a straight line: no NavMap.");
                return;
            }
            task = top.TryCreateCursor(from, TransportationType.Pedestrian);
        }
        catch (Exception e)
        {
            Trace(_dc, $"NPC {_npcId} flees in a straight line: {e.Message}");
            return;
        }

        if (task.IsCompleted)
        {
            if (task.IsCompletedSuccessfully && _laneFlee(task.Result, from, t, pod, offset) is { } nav)
                flee.Navigator = nav;
            return;
        }

        var engine = _engine;
        task.ContinueWith(tk =>
        {
            if (!tk.IsCompletedSuccessfully) return;
            engine?.QueueMainThreadAction(() =>
            {
                if (generation != _fleeGeneration || !_entity.IsAlive || GetActiveStrategy() != flee) return;
                if (_laneFlee(tk.Result, from, t, pod, offset) is { } nav) flee.ReplaceNavigator(nav);
            });
        });
    }


    /** The flee along the lanes, or null when there is no lane to run along. */
    private SegmentNavigator _laneFlee(builtin.modules.satnav.desc.NavCursor cursor, Vector3 from,
        Vector3 threat, PositionDescription pod, float sidewalkOffset)
    {
        if (cursor == null || cursor.IsNil() || cursor.Lane == null)
        {
            Trace(_dc, $"NPC {_npcId} flees in a straight line: no walking lane near {from}.");
            return null;
        }
        var points = builtin.modules.satnav.FleeWalk.Waypoints(cursor.Lane, from, threat, sidewalkOffset);
        if (points.Count < 2)
        {
            Trace(_dc, $"NPC {_npcId} flees in a straight line: nowhere to run along the lanes.");
            return null;
        }
        float run = 0f;
        for (int i = 1; i < points.Count; ++i) run += Vector3.Distance(points[i - 1], points[i]);
        static float flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
        Trace(_dc, $"NPC {_npcId} flees along {points.Count - 1} lane waypoints, {run:F0} m: "
                   + $"{flat(from, threat):F1} m -> {flat(points[^1], threat):F1} m from the threat, "
                   + $"height {points[0].Y:F2} -> {points[^1].Y:F2} (stood at {from.Y:F2}).");
        return new SegmentNavigator { SegmentRoute = _routeThrough(points, pod), Position = new PositionDescription(pod) { Position = points[0] } };
    }


    /** The old flee: 30 m straight away from the threat. Only without a lane, or until one arrives. */
    private static SegmentNavigator _straightFlee(Vector3 from, Vector3 threat, PositionDescription pod)
    {
        var away = (from - threat) with { Y = 0f };
        away = away.LengthSquared() > 1e-6f ? Vector3.Normalize(away) : Vector3.UnitX;
        return new SegmentNavigator
        {
            SegmentRoute = _routeThrough(new() { from, from + away * 30f }, pod),
            Position = pod
        };
    }


    private static SegmentRoute _routeThrough(System.Collections.Generic.List<Vector3> points, PositionDescription pod)
    {
        var route = new SegmentRoute { LoopSegments = false };
        for (int i = 0; i < points.Count; ++i)
        {
            var dir = (points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)]) with { Y = 0f };
            var right = dir.LengthSquared() > 1e-6f
                ? Vector3.Normalize(Vector3.Cross(Vector3.Normalize(dir), Vector3.UnitY))
                : Vector3.UnitX;
            route.Segments.Add(new SegmentEnd
            {
                Position = points[i], Up = Vector3.UnitY, Right = right,
                PositionDescription = i == 0 ? pod : null
            });
        }
        return route;
    }


    /*
     * TALE S4b T2: the social frame found this NPC holding a grudge within reach of the player
     * (TaleModule). It acts on it only from its ordinary life - not while fleeing, recovering,
     * talking or in Tier 2.
     */
    private void _onConfrontEvent(Event ev)
    {
        var active = GetActiveStrategy();
        if (active != Strategies["activity"] && active != Strategies["travel"])
        {
            Trace(_dc, $"NPC {_npcId} ignores '{ev.Code}': busy in {ActivePartName}.");
            return;
        }
        if (_isTier2 || _inPlayerConversation())
        {
            Trace(_dc, $"NPC {_npcId} ignores '{ev.Code}': {(_isTier2 ? "tier 2" : "talking to the player")}.");
            return;
        }
        if (ev.Code != null && ev.Code.StartsWith(BackupCode + ":"))
        {
            // KAR-588: "backup:<encounter id>" - join that encounter, not whichever runs by then.
            if (int.TryParse(ev.Code[(BackupCode.Length + 1)..], out int encounterId)) _mayBackUp(encounterId);
            return;
        }
        if (ev.Code == RacketCode)
        {
            _mayEnforce();
            return;
        }
        if (ev.Code == OfferCode)
        {
            // KAR-607: an offer sent a frame before the racket was suspended.
            if (!_taleManager.Racket.Suspended) _mayWalkUp(new RacketOfferPurpose());
            return;
        }
        if (ev.Code == AskCode)
        {
            // S5-c (KAR-556): still surfaced, known, and the rate allows - the driver checked a frame ago.
            var asking = _taleManager.GetSchedule(_npcId);
            if (_taleManager.MayAsk(asking, nogame.modules.tale.TaleNarrationBindings.GameNow(),
                    nogame.modules.tale.TaleNarrationBindings.PlayerHasRequestQuest()))
                _mayWalkUp(new RequestOfferPurpose());
            else
                Trace(_dc, $"NPC {_npcId} does not ask: no longer surfaced, known or due.");
            return;
        }
        var npc = _taleManager.GetSchedule(_npcId);
        if (!ConfrontationRules.HoldsGrudge(npc, _taleManager.FightStyleOf(npc))) return;
        _mayConfront("grudge");
    }


    /*
     * Enter the confrontation if the rules and the limits allow (logical thread): the player on
     * foot and not talking, the role hitting back with its fear below the ceiling, no other
     * instigator, no cooldown. True if it started.
     */
    private bool _mayConfront(string why)
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        var npc = _taleManager.GetSchedule(_npcId);
        if (gameState == null || gameState.PlayerEntity != 1) return false;
        if (nogame.modules.tale.TaleNarrationBindings.Session != null) return false;
        // KAR-585: by its fight style - its group's type, then its role (police whatever their fear).
        if (!ConfrontationRules.Fights(npc, _taleManager.FightStyleOf(npc))) return false;
        if (!_taleManager.Confrontations.TryBegin(_npcId, nogame.modules.tale.TaleNarrationBindings.GameNow(),
                _taleManager.JoinPolicyOf(npc)))
            return false;
        Trace(_dc, $"NPC {_npcId} ({npc.Role}, g{npc.GroupId}) confronts the player: {why}.");
        _capturePreInterruptStrategy();
        TriggerStrategy("confront");
        _callBackup();
        return true;
    }


    /** The active part's name ("activity", "travel", "confront", ...), for diagnostics. */
    public string ActivePartName
    {
        get
        {
            var active = GetActiveStrategy();
            foreach (var kvp in Strategies) if (kvp.Value == active) return kvp.Key;
            return "(none)";
        }
    }


    /**
     * KAR-569: staying inside a venue - hidden, and with no behaviour, so no contact reaches it
     * (a punch lands on nothing). Hidden is not the test: out of a behaviour's range any NPC is.
     */
    public bool IsIndoors => GetActiveStrategy() == _stayAt && _stayAt.IsIndoorActivity;


    /** KAR-588: sent as "backup:&lt;encounter id&gt;". */
    public const string BackupCode = "backup";
    public const string RacketCode = "racket";
    public const string OfferCode = "offer";
    /** S5-c (KAR-556): walk up with the NPC's own request. */
    public const string AskCode = "ask";


    /*
     * KAR-548 (plan §2.9): walk up to the player and talk, for a purpose - the racket's offer, or
     * (S5-c, KAR-556) the NPC's own request. Not while anything talks or another walk-up runs; the player on foot.
     */
    private bool _mayWalkUp(IWalkUpPurpose purpose)
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        string no = gameState == null || gameState.PlayerEntity != 1 ? "the player is not on foot"
            : nogame.modules.fight.KnockoutModule.IsKnockedOut ? "the player is knocked out"
            : !WalkUpStrategyPart.MayTalk() ? "someone talks"
            : _taleManager.Racket.WalkingUp >= 0 ? $"NPC {_taleManager.Racket.WalkingUp} walks up"
            : _taleManager.Confrontations.ActiveCount > 0 ? "a fight runs"
            : null;
        if (no != null)
        {
            Trace(_dc, $"NPC {_npcId} does not walk up: {no}.");
            return false;
        }
        Trace(_dc, $"NPC {_npcId} walks up to the player: {purpose.Script ?? "its own script"}.");
        _capturePreInterruptStrategy();
        _walkUp.Purpose = purpose;
        TriggerStrategy("walkup");
        return true;
    }


    /* T4 (KAR-548): enforce the group's racket - the player refused and has not paid since. R4: one fight per group per game day. */
    private void _mayEnforce()
    {
        var npc = _taleManager.GetSchedule(_npcId);
        if (npc == null || npc.GroupId < 0 || _taleManager.Racket.Suspended) return;
        var now = nogame.modules.tale.TaleNarrationBindings.GameNow();
        if (_taleManager.Racket.EnforcedToday(npc.ClusterIndex, npc.GroupId, now)) return;
        var status = _taleManager.GetGroupRacket(npc.ClusterIndex, npc.GroupId, now);
        if (!ConfrontationRules.EnforcesRacket(npc, _taleManager.FightStyleOf(npc), status)) return;
        if (_mayConfront("racket")) _taleManager.Racket.StampEnforcement(npc.ClusterIndex, npc.GroupId, now);
    }


    /*
     * TALE S4b T3 (KAR-547, plan §2.1), KAR-588 (TALE-FIGHT-STRATEGIES.md §3.4): when this NPC starts
     * a fight, the encounter's join policy names whom it calls - a gang its groupmates within 25 m,
     * police every officer within 40 m. The materialised ones within the policy's range are told,
     * with the encounter's id; each decides on its own state (_mayBackUp).
     */
    private void _callBackup()
    {
        var encounter = _taleManager.Confrontations.Current;
        var policy = encounter?.JoinPolicy;
        var lead = _taleManager.GetSchedule(_npcId);
        if (policy == null || lead == null || encounter.Lead != _npcId) return;
        if (!_entity.IsAlive || !_entity.Has<engine.joyce.components.Transform3ToWorld>()) return;
        Vector3 at = _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
        float rangeSq = policy.Range * policy.Range;
        int called = 0;
        foreach (var (id, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (id == _npcId || !e.IsAlive || !e.Has<engine.joyce.components.Transform3ToWorld>()) continue;
            if (Vector3.DistanceSquared(e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation, at) > rangeSq) continue;
            var candidate = _taleManager.GetSchedule(id);
            if (candidate == null || !policy.Calls(lead, candidate, _taleManager.RoleOf(candidate.Role))) continue;
            I.Get<engine.news.EventQueue>().Push(new Event(EntityStrategy.ConfrontEventPath(e), $"{BackupCode}:{encounter.Id}"));
            ++called;
        }
        if (called > 0) Trace(_dc, $"NPC {_npcId} calls {called} NPC(s) into encounter {encounter.Id} ({policy.Id} backup).");
    }


    /* T3: join encounter <encounterId> - if its join policy lets this NPC in (a gang: the group's standing low and its fear too; police: always). */
    private bool _mayBackUp(int encounterId)
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null || gameState.PlayerEntity != 1) return false;
        var encounter = _taleManager.Confrontations.Current;
        if (encounter == null || encounter.Id != encounterId || encounter.JoinPolicy == null) return false;
        var npc = _taleManager.GetSchedule(_npcId);
        float standing = npc != null && npc.GroupId >= 0 ? _taleManager.GetGroupStanding(_npcId).Standing : 0f;
        if (!encounter.JoinPolicy.Joins(npc, standing)) return false;
        if (!_taleManager.Confrontations.TryBeginBackup(_npcId, nogame.modules.tale.TaleNarrationBindings.GameNow(), encounterId))
            return false;
        Trace(_dc, $"NPC {_npcId} ({npc.Role}) joins encounter {encounterId} against the player ({encounter.JoinPolicy.Id} backup).");
        _capturePreInterruptStrategy();
        TriggerStrategy("confront");
        return true;
    }


    /*
     * TALE S2b-d: the schedule has a pending interrupt - a claim, an escalation. Applied by
     * ending the current walk or stay and advancing, which runs the interrupt (a Nest pauses
     * the current storylet; the schedule resumes it later). Not now:
     *   - while fleeing or recovering: their return path takes it (GiveUpStrategy);
     *   - in Tier 2: ExitTier2Mode takes it;
     *   - while in a conversation with the player: the stay's own end takes it.
     */
    private void _onInterruptEvent(Event ev)
    {
        if (!_hasPendingInterrupt()) return;
        if (_isTier2) return;
        var active = GetActiveStrategy();
        if (_interrupting(active)) return;
        if (_inPlayerConversation()) return;
        Trace(_dc, $"NPC {_npcId} interrupted, advancing to the interrupt");
        _advanceAndTravel();
    }


    private bool _hasPendingInterrupt() =>
        _taleManager.GetSchedule(_npcId)?.ArcStack.HasPendingInterrupt ?? false;


    private bool _inPlayerConversation() =>
        nogame.modules.tale.TaleNarrationBindings.Session?.NpcId == _npcId;


    private void _capturePreInterruptStrategy()
    {
        _endedInterruption = null;   // a new interruption runs from now on
        var active = GetActiveStrategy();
        // Don't overwrite if already in flee/recover (e.g., hit again during recovery) - or in a
        // confrontation (S4b): what it resumes afterwards is the part before the fight.
        if (_interrupting(active)) return;
        foreach (var kvp in Strategies)
        {
            if (kvp.Value == active)
            {
                _preInterruptStrategyName = kvp.Key;
                return;
            }
        }
        _preInterruptStrategyName = null;
    }


    /*
     * KAR-587: an NPC that went down in a fight and got up reports the routine it resumes - the
     * switch to travel can come later than the give-up (its route is a Task, GiveUpStrategy).
     */
    public override void TriggerStrategy(string strStrategy)
    {
        bool afterDown = ReferenceEquals(GetActiveStrategy(), _confront)
                         && _confront.EndReason == ConfrontEvents.ReasonDown;
        base.TriggerStrategy(strStrategy);
        if (afterDown && (strStrategy == "activity" || strStrategy == "travel"))
            ConfrontEvents.Push(ConfrontEvents.Resumed, $"{_npcId}:{strStrategy}");
    }


    public override void GiveUpStrategy(IStrategyPart strategy)
    {
        /*
         * TALE S4b (KAR-541): a part's "done" is queued (QueueEventHandler) - a stay timer that
         * fired just before the NPC was interrupted still arrives afterwards. A part that is not
         * active any more has nothing to give up.
         */
        if (!ReferenceEquals(strategy, GetActiveStrategy()))
        {
            Trace(_dc, $"NPC {_npcId}: a stale give-up from an inactive part, ignored.");
            return;
        }

        /*
         * KAR-611: a dead NPC's lying part (recover after a vehicle, the fight's `down`) has ended -
         * it does not get up; its body is taken out of the world, for good.
         */
        if (_taleManager.IsDead(_npcId))
        {
            Trace(_dc, $"NPC {_npcId} is dead; its body is taken away.");
            ConfrontEvents.Push(ConfrontEvents.Removed, _npcId.ToString());
            _taleManager.RemoveDeadFromWorld(_npcId);
            return;
        }

        if (strategy == Strategies["travel"])
        {
            // Travel complete → start activity at destination
            Trace(_dc, $"NPC {_npcId} travel complete, starting activity");
            _setupActivity();
            TriggerStrategy("activity");
        }
        else if (strategy == Strategies["activity"])
        {
            // Activity complete → advance to next storylet (unless in Tier 2)
            Trace(_dc, $"NPC {_npcId} activity complete, advancing schedule");
            if (!_isTier2)
                _advanceAndTravel();
            else
                Trace(_dc, $"NPC {_npcId} in Tier 2, not advancing");
        }
        else if (strategy == _confront && _confront.EndReason == ConfrontEvents.ReasonFled)
        {
            // S4b: too afraid to go on - it flees, away from the player, and resumes the part
            // before the fight after.
            Trace(_dc, $"NPC {_npcId} gives up the fight and flees");
            _fleeFromPlayer();
            TriggerStrategy("flee");
        }
        else if (_interrupting(strategy))
        {
            string prior = _preInterruptStrategyName;
            _preInterruptStrategyName = null;
            // It stays the active part until what follows arrives - often asynchronously (a route).
            _endedInterruption = strategy;

            if (_hasPendingInterrupt() && !_isTier2 && !_inPlayerConversation())
            {
                // S2b-d: an interrupt that arrived during flee/recover runs now.
                Trace(_dc, $"NPC {_npcId} flee/recover complete, taking the pending interrupt");
                _advanceAndTravel();
            }
            else if (prior == "travel")
            {
                Trace(_dc, $"NPC {_npcId} flee/recover complete, resuming travel");
                _resumeTravel();
            }
            else
            {
                Trace(_dc, $"NPC {_npcId} flee/recover complete, resuming activity");
                _setupActivity();
                TriggerStrategy("activity");
            }
        }
    }


    /// <summary>
    /// Enter Tier 2 mode: freeze strategy indefinitely (notice by player but far from render distance).
    /// Map icon remains visible on its own camera layer.
    /// </summary>
    public void EnterTier2Mode()
    {
        _isTier2 = true;
        _stayAt.StayDurationSeconds = float.MaxValue; // freeze indefinitely
        TriggerStrategy("activity");
        Trace(_dc, $"NPC {_npcId} entering Tier 2 mode (noticed, dematerialized).");
    }

    /// <summary>
    /// Exit Tier 2 mode: resume normal schedule progression (back in render distance).
    /// </summary>
    public void ExitTier2Mode()
    {
        _isTier2 = false;
        Trace(_dc, $"NPC {_npcId} exiting Tier 2 mode, resuming schedule.");
        // Advance only if the storylet has ended: the schedule may have moved
        // on meanwhile (S0 W5 background tick), and must not advance twice.
        var schedule = _taleManager.GetSchedule(_npcId);
        if (schedule == null || _getGameNow() >= schedule.CurrentEnd || schedule.ArcStack.HasPendingInterrupt)
            _advanceAndTravel();
        else
            _resumeTravel();
    }


    public override string GetStartStrategy()
    {
        return "activity";
    }


    /// <summary>
    /// Update routing preferences urgency based on current schedule.
    /// Role-based goals are set during NPC creation and persist.
    /// Only urgency is updated dynamically based on deadline proximity.
    /// </summary>
    private void UpdateRoutingPreferences(DateTime currentTime)
    {
        var schedule = _taleManager.GetSchedule(_npcId);
        if (schedule == null)
            return;

        // Copy schedule's RoutingPreferences (includes role-based goal)
        _routingPreferences = schedule.RoutingPreferences;
        _routingPreferences.SidewalkOffset = NpcWalkStyle.For(_npcId).SidewalkOffset;

        // Update deadline and urgency for on-time/safe routing
        if (schedule.NextEventTime.HasValue)
        {
            _routingPreferences.DeadlineTime = schedule.NextEventTime;
        }

        _routingPreferences.UpdateUrgency(currentTime);
    }

    /// <summary>
    /// Sync current entity world position back to the NPC schedule.
    /// This ensures position is preserved during dematerialization.
    /// </summary>
    private void _syncPositionToSchedule()
    {
        if (_entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>())
        {
            var worldPos = _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            var schedule = _taleManager.GetSchedule(_npcId);
            if (schedule != null)
            {
                schedule.CurrentWorldPosition = worldPos;
            }
        }
    }

    private DateTime _getGameNow()
    {
        try
        {
            return I.Get<nogame.modules.daynite.Controller>().GameNow;
        }
        catch (Exception)
        {
            return DateTime.Now;
        }
    }


    /**
     * These three entry points are deliberately fire-and-forget, but `async void`
     * means an escaping exception is rethrown on the thread pool, where nothing can
     * catch it - it takes the process down instead of appearing in the log. That is
     * how a routine "this NPC was depopulated mid-await" turned into a crash.
     *
     * Each therefore wraps its body and reports. Faults here are per-NPC and
     * recoverable: the NPC stays in whatever state it was in.
     */
    private async void _advanceAndTravel()
    {
        try
        {
            await _advanceAndTravelAsync();
        }
        catch (Exception e)
        {
            Error(_dc, $"NPC {_npcId} _advanceAndTravel failed: {e}");
        }
    }


    private async System.Threading.Tasks.Task _advanceAndTravelAsync()
    {
        // Diagnostic: show current location type before advancing
        var tempSchedule = _taleManager.GetSchedule(_npcId);
        var spatialModel = _taleManager.GetSpatialModel(tempSchedule?.ClusterIndex ?? -1);
        var currentLoc = spatialModel?.GetLocation(tempSchedule?.CurrentLocationId ?? -1);
        string currentLocType = currentLoc?.Type ?? "UNKNOWN";
        Trace(_dc, $"NPC {_npcId} _advanceAndTravel called FROM location type '{currentLocType}'");

        // Remove conversation behavior when leaving activity phase
        if (_entity.IsAlive && _entity.Has<Behavior>())
        {
            var behavior = _entity.Get<Behavior>();
            if (behavior.Provider is TaleConversationBehavior)
            {
                _entity.Remove<Behavior>();
                Trace(_dc, $"NPC {_npcId} conversation behavior detached");
            }
        }

        // Update current position to where the NPC actually is now
        if (_entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>())
        {
            var worldPos = _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            _currentPosition.Position = worldPos;
        }

        // Sync position before departing to destination
        _syncPositionToSchedule();

        DateTime gameNow = _getGameNow();

        var storylet = _taleManager.AdvanceNpc(_npcId, gameNow);
        if (storylet == null)
        {
            // No valid storylet, stay idle
            _stayAt.StayDurationSeconds = 10f;
            TriggerStrategy("activity");
            return;
        }

        await _travelToCurrentDestination(gameNow);
    }


    /// <summary>
    /// Resume travel to the schedule's existing CurrentLocationId without advancing
    /// the storylet. Used after flee/recover when the NPC was in transit.
    /// </summary>
    private async void _resumeTravel()
    {
        try
        {
            await _resumeTravelAsync();
        }
        catch (Exception e)
        {
            Error(_dc, $"NPC {_npcId} _resumeTravel failed: {e}");
        }
    }


    private async System.Threading.Tasks.Task _resumeTravelAsync()
    {
        Trace(_dc, $"NPC {_npcId} _resumeTravel called");

        // Update current position from where the NPC actually ended up after the collapse
        if (_entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>())
        {
            var worldPos = _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            _currentPosition.Position = worldPos;
        }
        _syncPositionToSchedule();

        await _travelToCurrentDestination(_getGameNow());
    }


    /// <summary>
    /// Compute a route to the schedule's current CurrentLocationId and trigger travel.
    /// Falls through to activity if the destination is "current", already reached,
    /// or unreachable.
    /// </summary>
    private async System.Threading.Tasks.Task _travelToCurrentDestination(DateTime gameNow)
    {
        // S2b-d: an interrupt can start a new travel while this one awaits its route.
        int generation = System.Threading.Interlocked.Increment(ref _travelGeneration);
        var schedule = _taleManager.GetSchedule(_npcId);
        if (schedule == null) return;

        var currentStorylet = _taleManager.GetCurrentStorylet(_npcId);
        string locationName = currentStorylet?.LocationRef ?? "UNKNOWN";

        UpdateRoutingPreferences(gameNow);

        var spatialModel = _taleManager.GetSpatialModel(schedule.ClusterIndex);
        var destLoc = spatialModel?.GetLocation(schedule.CurrentLocationId);
        string destLocType = destLoc?.Type ?? "UNKNOWN";

        // EntryPositionFor spreads NPCs heading to the same junction across
        // its sidewalk corners instead of stacking them on one point.
        Vector3 destination = destLoc != null
            ? destLoc.EntryPositionFor(_npcId)
            : Vector3.Zero;

        float distToDestination = Vector3.Distance(_currentPosition.Position, destination);

        Trace(_dc, $"NPC {_npcId} -> LocationId={schedule.CurrentLocationId} '{locationName}' (type={destLocType}, distance={distToDestination:F2}m)");

        if (locationName == "current")
        {
            Trace(_dc, $"NPC {_npcId} location is 'current' (stay in place), skipping travel and triggering activity");
            _setupActivity();
            TriggerStrategy("activity");
            return;
        }

        if (distToDestination < 2.0f)
        {
            Trace(_dc, $"NPC {_npcId} already at destination (distance={distToDestination:F2}m < 2m threshold), skipping travel and triggering activity");
            _setupActivity();
            TriggerStrategy("activity");
            return;
        }

        SegmentRoute route = null;
        try
        {
            var routeGen = I.Get<engine.tale.IRouteGenerator>();
            if (routeGen != null)
            {
                route = await routeGen.GetRouteAsync(_currentPosition.Position, destination, _currentPosition,
                    schedule.PreferredTransportationType, _routingPreferences);
                if (route != null)
                    Trace(_dc, $"NPC {_npcId} got NavMesh route ({route.Segments.Count} segments)");
                else
                    Trace(_dc, $"NPC {_npcId} route generation returned null, using straight-line fallback");
            }
            else
            {
                Trace(_dc, $"NPC {_npcId} IRouteGenerator not registered, using straight-line fallback");
            }
        }
        catch (Exception e)
        {
            Trace(_dc, $"NPC {_npcId} route generation exception: {e.Message}");
            Logger.Trace(_dc, $"Route generation failed: {e.Message}");
        }

        /*
         * Past the await above: thread pool thread, and the NPC may have been
         * depopulated meanwhile. See SpawnInTravel for the full reasoning.
         */
        if (generation != System.Threading.Volatile.Read(ref _travelGeneration))
        {
            Trace(_dc, $"NPC {_npcId} route arrived for a superseded travel, dropped");
            return;
        }

        if (route == null && distToDestination > 10f)
        {
            Trace(_dc, $"NPC {_npcId} destination '{locationName}' unreachable (distance={distToDestination:F0}m but no path). Staying at current location instead.");
            _setupActivity();
            _stayOutdoorsWhereItStands();
            _triggerUnlessInterrupted("activity");
            return;
        }

        _goTo.Destination = destination;
        _goTo.CurrentPosition = _currentPosition;
        _goTo.PrecomputedRoute = route;

        if (route == null)
            Trace(_dc, $"NPC {_npcId} triggering travel with NULL route (will use straight-line fallback)");
        else
            Trace(_dc, $"NPC {_npcId} triggering travel with route ({route.Segments.Count} segments)");

        _goTo.TravelBehaviorFactory = (navigator) => new TaleWalkBehavior(_npcId, this)
        {
            CharacterModelDescription = _cmd,
            Navigator = navigator
        };

        _triggerUnlessInterrupted("travel");
    }


    /*
     * TALE S4b (KAR-541): a route arrives asynchronously, often seconds after the storylet that
     * asked for it. If the NPC meanwhile flees, recovers or confronts the player, switching to
     * the route would cut that short - measured: a confrontation ended as "purged" in 2 of 5
     * headless runs when the NPC's next route came back. So while an interruption runs, the
     * arrived travel (or activity) becomes what it resumes afterwards (GiveUpStrategy).
     */
    private void _triggerUnlessInterrupted(string part)
    {
        var engine = _engine;
        if (engine == null) return;
        engine.RunMainThread(() => _triggerOrDefer(part));
    }


    /*
     * KAR-551: defer only while the interruption still RUNS. Once it has ended (GiveUpStrategy),
     * the route or activity arriving now is what it resumes - deferring that left the NPC in the
     * ended part for good: measured, a backup that had been walking somewhere broke off at the
     * ship, its resumed route came back, was deferred, and the fight never reported its end.
     */
    private void _triggerOrDefer(string part)
    {
        if (!_entity.IsAlive) return;
        var active = GetActiveStrategy();
        if (_interrupting(active) && !ReferenceEquals(active, _endedInterruption))
        {
            Trace(_dc, $"NPC {_npcId}: {part} arrived during an interruption; resumed afterwards.");
            _preInterruptStrategyName = part;
            return;
        }
        _endedInterruption = null;
        TriggerStrategy(part);
    }


    /**
     * KAR-573, test state (like a provoke): stand where it is, ready to talk, for
     * <paramref name="seconds"/>, then go on with its life. For a game script that needs NPCs
     * standing at a known distance: since NPCs that materialise mid-walk walk on rather than
     * stand frozen, standing NPCs are too few to wait for. Logical thread.
     */
    public void HoldForTest(float seconds)
    {
        _stayAt.IsIndoorActivity = false;
        _stayAt.ActivityBehavior = new TaleConversationBehavior(_npcId, this) { CharacterModelDescription = _cmd };
        _stayAt.StayDurationSeconds = seconds;
        Trace(_dc, $"NPC {_npcId} held standing for {seconds} s (test state).");
        TriggerStrategy("activity");
    }


    /**
     * KAR-569: an NPC with no path to its destination stays where it stands - in the street, not
     * inside the destination. _setupActivity sets up the destination's stay; for a venue that is
     * an indoor one, which hid the NPC where it stood and gave it no behaviour, so nothing could
     * touch it (a fight's target took no punch). It stands
     * outdoors, ready to talk, instead.
     */
    private void _stayOutdoorsWhereItStands()
    {
        if (!_stayAt.IsIndoorActivity) return;
        _stayAt.IsIndoorActivity = false;
        _stayAt.ActivityBehavior = new TaleConversationBehavior(_npcId, this) { CharacterModelDescription = _cmd };
        Trace(_dc, $"NPC {_npcId} stays outdoors where it stands, not in its venue (no path).");
    }


    /**
     * @param arrived the NPC is at its destination: its transit phase is over. False only from
     *     OnEnter, which sets the activity up before the NPC has arrived anywhere (KAR-573): it
     *     used to clear the transit phase there, so SpawnInTravel - which comes after OnEnter -
     *     found every NPC materialised mid-walk "not in transit", and each one stood frozen where
     *     it was placed (172 of 172 in one measured run), visible, for an indoor activity.
     */
    private void _setupActivity(bool arrived = true)
    {
        var schedule = _taleManager.GetSchedule(_npcId);
        if (schedule == null) return;

        // Clear transit phase on arrival at destination
        if (arrived) schedule.IsInTransit = false;

        // Convert game-time duration to real-time seconds
        float gameMinutes = (float)(schedule.CurrentEnd - schedule.CurrentStart).TotalMinutes;
        float realSeconds = gameMinutes / (24f * 60f) * RealSecondsPerGameDay;

        // Clamp to reasonable range (2s to 5min real time)
        realSeconds = Math.Clamp(realSeconds, 2f, 300f);

        // KAR-481: NPCs that arrived together must not all leave in one frame.
        _stayAt.StayDurationSeconds = NpcWalkStyle.For(_npcId).StayDurationSeconds(realSeconds);

        // Detect if this is an indoor activity based on location type
        _stayAt.IsIndoorActivity = false;
        var spatialModel = _taleManager.GetSpatialModel(schedule.ClusterIndex);
        if (spatialModel != null)
        {
            var loc = spatialModel.GetLocation(schedule.CurrentLocationId);
            if (loc != null)
            {
                if (loc.Type != "street_segment")
                {
                    _stayAt.IsIndoorActivity = true;
                    Trace(_dc, $"NPC {_npcId} marked as indoor at location type '{loc.Type}'");
                }
                else
                {
                    Trace(_dc, $"NPC {_npcId} marked as OUTDOOR at location type '{loc.Type}'");
                }
            }
            else
            {
                Trace(_dc, $"NPC {_npcId} location {schedule.CurrentLocationId} NOT FOUND in spatial model!");
            }
        }
        else
        {
            Trace(_dc, $"NPC {_npcId} spatial model NULL for cluster {schedule.ClusterIndex}!");
        }

        // Set conversation behavior for outdoor NPCs (used by StayAtStrategyPart.OnEnter)
        if (!_stayAt.IsIndoorActivity)
        {
            try
            {
                var conversationBehavior = new TaleConversationBehavior(_npcId, this)
                {
                    CharacterModelDescription = _cmd
                };
                _stayAt.ActivityBehavior = conversationBehavior;
                Trace(_dc, $"NPC {_npcId} conversation behavior prepared");
            }
            catch (Exception e)
            {
                _stayAt.ActivityBehavior = null;
                Trace(_dc, $"NPC {_npcId} failed to prepare conversation behavior: {e.Message}");
            }
        }
        else
        {
            _stayAt.ActivityBehavior = null;
        }

        // Sync position now that we've arrived at destination
        _syncPositionToSchedule();
    }


    /// <summary>
    /// Called when an NPC materializes mid-transit. Starts in travel state
    /// heading to TransitToLocationId instead of entering activity first.
    /// </summary>
    public async void SpawnInTravel()
    {
        try
        {
            await _spawnInTravelAsync();
        }
        catch (Exception e)
        {
            Error(_dc, $"NPC {_npcId} SpawnInTravel failed: {e}");
        }
    }


    private async System.Threading.Tasks.Task _spawnInTravelAsync()
    {
        var schedule = _taleManager.GetSchedule(_npcId);
        if (schedule == null || !schedule.IsInTransit)
        {
            Trace(_dc, $"NPC {_npcId} SpawnInTravel called but not in transit (schedule exists: {schedule != null})");
            return;
        }

        var spatialModel = _taleManager.GetSpatialModel(schedule.ClusterIndex);
        var destLoc = spatialModel?.GetLocation(schedule.TransitToLocationId);
        if (destLoc == null)
        {
            Trace(_dc, $"NPC {_npcId} SpawnInTravel failed: destination location {schedule.TransitToLocationId} not found");
            return;
        }

        Vector3 dest = destLoc.EntryPositionFor(_npcId);
        float distToDestination = Vector3.Distance(_currentPosition.Position, dest);

        // Compute route using the same pathfinding as _advanceAndTravel
        SegmentRoute route = null;
        try
        {
            var routeGen = I.Get<engine.tale.IRouteGenerator>();
            if (routeGen != null)
            {
                route = await routeGen.GetRouteAsync(_currentPosition.Position, dest, _currentPosition,
                    schedule.PreferredTransportationType, _routingPreferences);
                if (route != null)
                    Trace(_dc, $"NPC {_npcId} SpawnInTravel got route ({route.Segments.Count} segments)");
                else
                    Trace(_dc, $"NPC {_npcId} SpawnInTravel route returned null");
            }
        }
        catch (Exception e)
        {
            Trace(_dc, $"NPC {_npcId} SpawnInTravel route exception: {e.Message}");
        }

        /*
         * Everything below runs AFTER the await above, i.e. on a thread pool
         * thread and possibly after this NPC was depopulated. Entering a strategy
         * writes ECS components, so it has to go back to the logical thread and
         * re-check that the entity is still there - see
         * AOneOfStrategy.TriggerStrategyOnLogicalThread.
         */

        // If no route and far away, stay in place rather than walking through buildings
        if (route == null && distToDestination > 10f)
        {
            Trace(_dc, $"NPC {_npcId} SpawnInTravel destination unreachable (distance={distToDestination:F0}m, no path). Staying.");
            _setupActivity();
            _stayOutdoorsWhereItStands();
            TriggerStrategyOnLogicalThread("activity");
            return;
        }

        _goTo.Destination = dest;
        _goTo.CurrentPosition = _currentPosition;
        _goTo.PrecomputedRoute = route;
        // Enable "E to Talk" during travel for TALE NPCs
        _goTo.TravelBehaviorFactory = (navigator) => new TaleWalkBehavior(_npcId, this)
        {
            CharacterModelDescription = _cmd,
            Navigator = navigator
        };

        Trace(_dc, $"NPC {_npcId} spawning in travel to {dest} (from {_currentPosition.Position}, route={route?.Segments.Count ?? 0} segments)");
        TriggerStrategyOnLogicalThread("travel");
    }


    #region IStrategyPart

    public override void OnExit()
    {
        var sm = I.Get<SubscriptionManager>();
        sm.Unsubscribe(EntityStrategy.CrashEventPath(_entity), _onCrashEvent);
        sm.Unsubscribe(EntityStrategy.HitEventPath(_entity), _onHitEvent);
        sm.Unsubscribe(EntityStrategy.InterruptEventPath(_entity), _onInterruptEvent);
        sm.Unsubscribe(EntityStrategy.ConfrontEventPath(_entity), _onConfrontEvent);
        base.OnExit();
    }


    public override void OnEnter()
    {
        // Configure initial activity BEFORE base.OnEnter triggers the start strategy,
        // so StayAtStrategyPart.OnEnter has ActivityBehavior (TaleConversationBehavior) set.
        Trace(_dc, $"NPC {_npcId} OnEnter: calling _setupActivity before base.OnEnter");
        _setupActivity(arrived: false);
        Trace(_dc, $"NPC {_npcId} OnEnter: ActivityBehavior={_stayAt.ActivityBehavior?.GetType().Name ?? "null"}");
        base.OnEnter();
        var sm = I.Get<SubscriptionManager>();
        sm.Subscribe(EntityStrategy.CrashEventPath(_entity), _onCrashEvent);
        sm.Subscribe(EntityStrategy.HitEventPath(_entity), _onHitEvent);
        sm.Subscribe(EntityStrategy.InterruptEventPath(_entity), _onInterruptEvent);
        sm.Subscribe(EntityStrategy.ConfrontEventPath(_entity), _onConfrontEvent);
    }

    #endregion


    private TaleEntityStrategy(
        int npcId,
        TaleManager taleManager,
        CharacterModelDescription cmd,
        PositionDescription startPosition,
        CharacterState characterState)
    {
        _npcId = npcId;
        _taleManager = taleManager;
        _cmd = cmd;
        _startPosition = startPosition;
        _currentPosition = startPosition;
        _characterState = characterState;

        // Initialize routing preferences from the NPC's schedule (set during generation)
        var schedule = taleManager.GetSchedule(npcId);
        _routingPreferences = schedule?.RoutingPreferences ?? new RoutingPreferences();
        _routingPreferences.SidewalkOffset = NpcWalkStyle.For(npcId).SidewalkOffset;

        _goTo = new GoToStrategyPart
        {
            Controller = this,
            CharacterModelDescription = cmd,
            CharacterState = characterState,
            Destination = startPosition.Position,
            CurrentPosition = startPosition
        };

        _stayAt = new StayAtStrategyPart
        {
            Controller = this,
            CharacterModelDescription = cmd,
            CharacterState = characterState,
            StayDurationSeconds = 10f
        };

        _confront = new FightStrategy(this, npcId, cmd, taleManager);

        _walkUp = new WalkUpStrategyPart
        {
            Controller = this,
            NpcId = npcId,
            CharacterModelDescription = cmd,
            TaleManager = taleManager
        };

        // Reuse citizen flee/recover
        var walkNavigator = _createFallbackNavigator(startPosition);

        Strategies = new()
        {
            {
                "activity", _stayAt
            },
            {
                "flee", new FleeStrategy
                {
                    Controller = this,
                    CharacterModelDescription = cmd,
                    CharacterState = characterState,
                    Navigator = walkNavigator
                }
            },
            {
                "recover", new RecoverStrategy
                {
                    Controller = this,
                    CharacterModelDescription = cmd,
                    CharacterState = characterState
                }
            },
            {
                "travel", _goTo
            },
            {
                "confront", _confront
            },
            {
                "walkup", _walkUp
            }
        };
    }


    private static SegmentNavigator _createFallbackNavigator(PositionDescription pod)
    {
        // Minimal 2-point route for flee behavior
        var route = new SegmentRoute { LoopSegments = true };
        var pos = pod.Position;
        var up = Vector3.UnitY;
        var right = Vector3.UnitX;

        route.Segments.Add(new SegmentEnd
        {
            Position = pos,
            Up = up,
            Right = right,
            PositionDescription = pod
        });
        route.Segments.Add(new SegmentEnd
        {
            Position = pos + new Vector3(10f, 0f, 10f),
            Up = up,
            Right = right
        });

        return new SegmentNavigator
        {
            SegmentRoute = route,
            Position = pod
        };
    }


    /// <summary>
    /// Factory method: create a TaleEntityStrategy for an NPC with an existing schedule.
    /// </summary>
    public static bool TryCreate(
        NpcSchedule schedule,
        TaleManager taleManager,
        PositionDescription pod,
        CharacterModelDescription cmd,
        out TaleEntityStrategy strategy)
    {
        if (pod == null || taleManager == null || schedule == null)
        {
            strategy = null;
            return false;
        }

        /*
         * ~4.5 km/h, each NPC at its own pace (KAR-481): at one shared speed, NPCs that
         * left one door for one destination stayed one figure for the whole walk.
         */
        var characterState = new CharacterState
        {
            BasicSpeed = 4.5f / 3.6f * NpcWalkStyle.For(schedule.NpcId).SpeedFactor
        };

        strategy = new TaleEntityStrategy(schedule.NpcId, taleManager, cmd, pod, characterState);
        return true;
    }
}
