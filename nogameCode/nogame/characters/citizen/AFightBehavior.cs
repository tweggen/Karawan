using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.behave;
using engine.physics;
using engine.tale;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * KAR-589: what every standing part of a fight does each frame, whichever the tactic chose
 * (`engage`, `hold`, and later others): notice the player, end the fight when it is over (the
 * player knocked out, in the ship, too far, nothing for 30 s), take the player's punches, stagger,
 * and ask the tactic again every FightTactics.RethinkSeconds. The part's own movement is
 * BehaveInFight. What must outlive a change of part is in the fight's FightState.
 *
 * It moves its transform directly, like the lift passenger; its body is kinematic and follows.
 * Collisions are forwarded to CitizenCollisionRouter like every NPC behaviour's, so the player's
 * punch still reaches the strategy.
 */
public abstract class AFightBehavior : ABehavior
{
    protected static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private static readonly string[] _noticeLines = { "You again.", "Big mistake.", "Remember me?", "That's him." };

    protected readonly FightStrategy _fight;
    protected readonly int _npcId;
    protected readonly CharacterModelDescription _cmd;
    private protected readonly FightState _state;

    protected AnimationDriver _driver;
    protected string _clip;
    private readonly Action<engine.news.Event> _onPunch;


    protected AFightBehavior(FightStrategy fight, int npcId, CharacterModelDescription cmd)
    {
        _fight = fight;
        _npcId = npcId;
        _cmd = cmd;
        _state = fight.State;
        _onPunch = _onPlayerPunch;
    }


    public override void OnAttach(in Engine engine0, in Entity entity0)
    {
        base.OnAttach(engine0, entity0);
        I.Get<engine.news.SubscriptionManager>().Subscribe(ConfrontEvents.PlayerPunch, _onPunch);
        if (entity0.Has<engine.physics.components.Body>())
        {
            ref var cBody = ref entity0.Get<engine.physics.components.Body>();
            cBody.PhysicsObject?.MakeKinematic(ref cBody.Reference);
        }
    }


    public override void OnDetach(in Entity entity)
    {
        I.Get<engine.news.SubscriptionManager>().Unsubscribe(ConfrontEvents.PlayerPunch, _onPunch);
        base.OnDetach(entity);
    }


    public override void OnCollision(ContactEvent cev)
    {
        base.OnCollision(cev);
        CitizenCollisionRouter.Dispatch(cev.ContactInfo.PropertiesA, cev.ContactInfo.PropertiesB,
            cev.ContactInfo.ContactNormal);
    }


    /** A landed punch interrupts what the part was doing (a strike frees its attack token). */
    protected virtual void OnStruck() { }


    /*
     * B-c (plan §2.4): the player's punch, judged by a logical test - the attacker within reach
     * and in front of the player - and nothing else: router Hits from the player are ignored in a
     * fight (TaleEntityStrategy._onHitEvent), so one punch counts once. A landed punch is
     * self-defence (defend_self: fear +0.25, no new grudge) and costs the attacker fight health
     * (KAR-587); it staggers, or goes down at 0.
     */
    private void _onPlayerPunch(engine.news.Event ev)
    {
        if (_fight.EndReason != null || !_state.Placed) return;
        if (!int.TryParse(ev.Code, out int punch) || punch == _state.LastPunch) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null || gameState.PlayerEntity != 1) return;
        Vector3 player = gameState.PlayerPosition;
        var playerForward = Vector3.Transform(-Vector3.UnitZ, (Quaternion)gameState.PlayerOrientation);
        if (!ConfrontationRules.StrikeLands(player, playerForward, _state.Position))
        {
            var to = (_state.Position - player) with { Y = 0f };
            float d = to.Length();
            float cos = d > 1e-3f ? Vector3.Dot(to / d, Vector3.Normalize(playerForward with { Y = 0f })) : 1f;
            Trace(_dc, $"NPC {_npcId}: the player's punch {punch} misses - distance {d:F2} m (reach {ConfrontationRules.StrikeReach}), cos {cos:F2}, stagger {_state.StaggerLeft:F2}.");
            return;
        }

        _state.LastPunch = punch;
        ConfrontEvents.Push(ConfrontEvents.Hit, $"{_npcId}:{punch}");
        nogame.modules.tale.PlayerActionReporter.Report(_npcId, engine.tale.PlayerAction.DefendSelf, _state.Position);
        OnStruck();
        // KAR-602 (combat C3): the first punch that lands in a parry's stagger is a riposte - double damage.
        bool riposte = _state.RiposteOpen && _state.StaggerLeft > 0f;
        _state.RiposteOpen = false;
        if (riposte) ConfrontEvents.Push(ConfrontEvents.Riposte, $"{_npcId}:{punch}");
        // KAR-587: the punch costs fight health; at 0 the NPC goes down (the tactic's next part).
        if (_fight.TakePunch(riposte ? ConfrontationRules.RiposteFactor : 1f)) return;

        _clip = null;
        _driver.Reset();
        // A punch in a parry's stagger does not cut it short.
        _state.StaggerLeft = MathF.Max(_state.StaggerLeft, ConfrontationRules.StaggerSeconds);
        var away = (_state.Position - player) with { Y = 0f };
        if (away.LengthSquared() > 1e-6f) _state.Position += Vector3.Normalize(away) * ConfrontationRules.StaggerPushback;
    }


    public sealed override void Behave(in Entity entity, float dt)
    {
        if (!entity.IsAlive || _fight.EndReason != null) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        if (!_state.Placed)
        {
            if (!entity.Has<engine.joyce.components.Transform3ToWorld>()) return;
            _state.Position = entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            _state.Placed = true;
            Trace(_dc, $"NPC {_npcId}: fight behaviour placed, player entity {gameState.PlayerEntity}.");
        }

        Vector3 player = gameState.PlayerPosition;
        var toPlayer = (player - _state.Position) with { Y = 0f };
        float distance = toPlayer.Length();
        _state.Elapsed += dt;
        _state.SinceStrike += dt;
        if (nogame.modules.fight.KnockoutModule.IsKnockedOut) { _fight.BreakOff(ConfrontEvents.ReasonKnockout); return; }
        if (gameState.PlayerEntity == 0) { _fight.BreakOff(ConfrontEvents.ReasonShip); return; }
        if (distance > ConfrontationRules.BreakOffDistance) { _fight.BreakOff(ConfrontEvents.ReasonDistance); return; }
        // Thirty seconds without a strike (B-b: counted from the last one - ten strikes take ~22 s).
        if (_state.SinceStrike > ConfrontationRules.TimeoutSeconds) { _fight.BreakOff(ConfrontEvents.ReasonTimeout); return; }
        // KAR-585/587: only an NPC whose style flees on fear breaks off for it - since KAR-587 no style
        // does; a backup with no style of its own still does (S4b's rule).
        var tm = I.Get<TaleManager>();
        var self = tm.GetSchedule(_npcId);
        if (ConfrontationRules.BreaksOffInFear(self, tm.FightStyleOf(self)))
        {
            _fight.BreakOff(ConfrontEvents.ReasonFled);
            return;
        }

        if (_state.StaggerLeft > 0f)
        {
            _state.StaggerLeft -= dt;
            if (_state.StaggerLeft <= 0f) _state.RiposteOpen = false;
            _state.Position.Y = _state.Floor = PlayerApproach.FloorAt(_state.Position, entity);
            Place(entity);
            Animate(entity, _cmd.IdleAnimName);
            return;
        }

        _state.NextStrikeIn -= dt;
        if (_state.Elapsed < ConfrontationRules.NoticeSeconds)
        {
            if (!_state.Noticed)
            {
                _state.Noticed = true;
                nogame.quests.Request.PassengerHandover.Say(_noticeLines[(uint)_npcId % _noticeLines.Length]);
            }
            if (distance > 1e-3f) Face(toPlayer);
            Place(entity);
            Animate(entity, _cmd.IdleAnimName);
            return;
        }

        _state.SinceThink += dt;
        if (_state.SinceThink >= FightTactics.RethinkSeconds)
        {
            _state.SinceThink = 0f;
            _fight.Rethink(distance);
        }

        BehaveInFight(entity, gameState, player, toPlayer, distance, dt);
    }


    /**
     * The part's own frame, after the fight's checks: the fight still runs, the NPC is not
     * staggering and has noticed the player. Ends with Place and Animate unless it ended the fight.
     */
    protected abstract void BehaveInFight(in Entity entity, nogame.GameState gameState, in Vector3 player,
        in Vector3 toPlayer, float distance, float dt);


    /**
     * Step towards the player on the walking floor, to <paramref name="stopAt"/> metres from it.
     * The approach is a straight line with a line-of-sight check: a player who gets round a corner
     * gets away. Never steps off a ledge (KAR-562).
     *
     * @returns false when the fight was broken off (sight lost, a ledge).
     */
    protected bool StepTowards(in Entity entity, in Vector3 player, in Vector3 toPlayer, float distance,
        float stopAt, float dt)
    {
        if (!_state.Sight.Check(_state.Position, player, dt) && _state.Sight.BlockedFor >= 1f)
        {
            Trace(_dc, $"NPC {_npcId} loses sight of the player {distance:F1} m away: {_state.Sight.Blocker}.");
            _fight.BreakOff(ConfrontEvents.ReasonBlocked);
            return false;
        }
        float step = MathF.Min(ConfrontationRules.ApproachSpeed * dt, distance - stopAt);
        if (step <= 0f) return true;
        var next = _state.Position + Vector3.Normalize(toPlayer) * step;
        if (float.IsNaN(_state.Floor)) _state.Floor = PlayerApproach.FloorAt(_state.Position, entity);
        float nextFloor = PlayerApproach.FloorAt(next, entity);
        if (PlayerApproach.IsLedge(_state.Floor, nextFloor))
        {
            Trace(_dc, $"NPC {_npcId} approach stops at a ledge {distance:F1} m from the player: floor {_state.Floor:F1} -> {nextFloor:F1} at {next}.");
            _fight.BreakOff(ConfrontEvents.ReasonBlocked);
            return false;
        }
        next.Y = nextFloor;
        _state.Floor = nextFloor;
        _state.Position = next;
        return true;
    }


    protected void Face(in Vector3 flat)
    {
        _state.Orientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(flat), Vector3.UnitY));
    }


    protected void Place(in Entity entity) =>
        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _state.Orientation, _state.Position);


    protected void Animate(in Entity entity, string clip)
    {
        if (clip != _clip)
        {
            _clip = clip;
            _driver.Reset();
        }
        _driver.Drive(entity, GetType().Name, clip);
    }
}
