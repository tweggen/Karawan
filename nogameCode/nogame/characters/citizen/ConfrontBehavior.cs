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
 * TALE S4b (KAR-541; plan §2.2): what a confronting NPC does each frame - notice the player, close
 * in on the walking floor, stand at striking distance (the strike itself comes with B-b), and
 * break off when the fight is over.
 *
 * It moves its transform directly, like the lift passenger; its body is kinematic and follows.
 * The approach is a straight line with a line-of-sight check: a player who gets round a corner
 * gets away. Collisions are forwarded to CitizenCollisionRouter like every NPC behaviour's, so
 * the player's punch still reaches the strategy.
 */
public class ConfrontBehavior : ABehavior
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private static readonly string[] _noticeLines = { "You again.", "Big mistake.", "Remember me?", "That's him." };

    private readonly FightStrategy _fight;
    private readonly int _npcId;
    private readonly CharacterModelDescription _cmd;

    private bool _placed;
    private Vector3 _position;
    private Quaternion _orientation = Quaternion.Identity;
    private float _elapsed;
    private readonly SightLine _sight = new();
    private float _floor = float.NaN;   // KAR-562: the floor under the last step
    private bool _noticed;
    private AnimationDriver _driver;
    private string _clip;

    /* B-b (KAR-545): the strike. */
    private float _sinceStrike;      // since the last strike started (the 30 s timeout counts from it)
    private float _strikeT = -1f;    // time into the current strike, < 0 when not striking
    private bool _strikeChecked;
    private float _nextStrikeIn;

    /* B-c (KAR-546): the player hits back. */
    private float _staggerLeft;
    private int _lastPunch = -1;
    private readonly Action<engine.news.Event> _onPunch;


    public ConfrontBehavior(FightStrategy fight, int npcId, CharacterModelDescription cmd)
    {
        _fight = fight;
        _npcId = npcId;
        _cmd = cmd;
        _onPunch = _onPlayerPunch;
    }


    public override void OnDetach(in Entity entity)
    {
        I.Get<engine.news.SubscriptionManager>().Unsubscribe(ConfrontEvents.PlayerPunch, _onPunch);
        base.OnDetach(entity);
    }


    /*
     * B-c (plan §2.4): the player's punch, judged by a logical test - the attacker within reach
     * and in front of the player - and nothing else: router Hits from the player are ignored in a
     * fight (TaleEntityStrategy._onHitEvent), so one punch counts once. A landed punch is
     * self-defence (defend_self: fear +0.25, no new grudge) and costs the attacker fight health
     * (KAR-587); it staggers, or goes down at 0. Only an NPC with no fight style (a backup of any
     * role) still flees once its fear is above the ceiling.
     */
    private void _onPlayerPunch(engine.news.Event ev)
    {
        if (_fight.EndReason != null || !_placed) return;
        if (!int.TryParse(ev.Code, out int punch) || punch == _lastPunch) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null || gameState.PlayerEntity != 1) return;
        Vector3 player = gameState.PlayerPosition;
        var playerForward = Vector3.Transform(-Vector3.UnitZ, (Quaternion)gameState.PlayerOrientation);
        if (!ConfrontationRules.StrikeLands(player, playerForward, _position))
        {
            var to = (_position - player) with { Y = 0f };
            float d = to.Length();
            float cos = d > 1e-3f ? Vector3.Dot(to / d, Vector3.Normalize(playerForward with { Y = 0f })) : 1f;
            Trace(_dc, $"NPC {_npcId}: the player's punch {punch} misses - distance {d:F2} m (reach {ConfrontationRules.StrikeReach}), cos {cos:F2}, stagger {_staggerLeft:F2}, striking {_strikeT >= 0f}.");
            return;
        }

        _lastPunch = punch;
        ConfrontEvents.Push(ConfrontEvents.Hit, $"{_npcId}:{punch}");
        nogame.modules.tale.PlayerActionReporter.Report(_npcId, engine.tale.PlayerAction.DefendSelf, _position);
        // A strike in progress is broken off - its attack token is free (KAR-588), whether it goes down or staggers.
        if (_strikeT >= 0f) _releaseToken();
        // KAR-587: the punch costs fight health; at 0 the NPC goes down (FightStrategy's next part).
        if (_fight.TakePunch()) return;

        _strikeT = -1f;
        _clip = null;
        _driver.Reset();
        _staggerLeft = ConfrontationRules.StaggerSeconds;
        var away = (_position - player) with { Y = 0f };
        if (away.LengthSquared() > 1e-6f) _position += Vector3.Normalize(away) * ConfrontationRules.StaggerPushback;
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


    public override void InRange(in Engine engine0, in Entity entity)
    {
        base.InRange(engine0, entity);
        Trace(_dc, $"NPC {_npcId}: confront behaviour in range.");
    }

    public override void OutOfRange(in Engine engine0, in Entity entity)
    {
        base.OutOfRange(engine0, entity);
        Trace(_dc, $"NPC {_npcId}: confront behaviour OUT of range.");
    }


    public override void OnCollision(ContactEvent cev)
    {
        base.OnCollision(cev);
        CitizenCollisionRouter.Dispatch(cev.ContactInfo.PropertiesA, cev.ContactInfo.PropertiesB,
            cev.ContactInfo.ContactNormal);
    }


    public override void Behave(in Entity entity, float dt)
    {
        if (!entity.IsAlive || _fight.EndReason != null) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        if (!_placed)
        {
            if (!entity.Has<engine.joyce.components.Transform3ToWorld>()) return;
            _position = entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            _placed = true;
            Trace(_dc, $"NPC {_npcId}: confront behaviour placed, player entity {gameState.PlayerEntity}.");
        }

        Vector3 player = gameState.PlayerPosition;
        var toPlayer = (player - _position) with { Y = 0f };
        float distance = toPlayer.Length();
        _elapsed += dt;
        _sinceStrike += dt;
        if (nogame.modules.fight.KnockoutModule.IsKnockedOut) { _fight.BreakOff(ConfrontEvents.ReasonKnockout); return; }
        if (gameState.PlayerEntity == 0) { _fight.BreakOff(ConfrontEvents.ReasonShip); return; }
        if (distance > ConfrontationRules.BreakOffDistance) { _fight.BreakOff(ConfrontEvents.ReasonDistance); return; }
        // Thirty seconds without a strike (B-b: counted from the last one - ten strikes take ~22 s).
        if (_sinceStrike > ConfrontationRules.TimeoutSeconds) { _fight.BreakOff(ConfrontEvents.ReasonTimeout); return; }
        // KAR-585/587: only an NPC whose style flees on fear breaks off for it - since KAR-587 no style
        // does; a backup with no style of its own still does (S4b's rule).
        var tm = I.Get<TaleManager>();
        var self = tm.GetSchedule(_npcId);
        if (ConfrontationRules.BreaksOffInFear(self, tm.FightStyleOf(self)))
        {
            _fight.BreakOff(ConfrontEvents.ReasonFled);
            return;
        }

        if (_staggerLeft > 0f)
        {
            _staggerLeft -= dt;
            _position.Y = _floor = PlayerApproach.FloorAt(_position, entity);
            I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
            _animate(entity, _cmd.IdleAnimName);
            return;
        }
        if (_strikeT >= 0f)
        {
            _strike(entity, gameState, player, dt);
            return;
        }
        if (distance > 1e-3f) _face(toPlayer);
        _nextStrikeIn -= dt;

        string clip = _cmd.IdleAnimName;
        if (_elapsed < ConfrontationRules.NoticeSeconds)
        {
            if (!_noticed)
            {
                _noticed = true;
                nogame.quests.Request.PassengerHandover.Say(_noticeLines[(uint)_npcId % _noticeLines.Length]);
            }
        }
        else if (distance > ConfrontationRules.StrikeRange)
        {
            if (!_sight.Check(_position, player, dt))
            {
                if (_sight.BlockedFor >= 1f)
                {
                    Trace(engine.Dc.TaleEntity, $"NPC {_npcId} loses sight of the player {distance:F1} m away: {_sight.Blocker}.");
                    _fight.BreakOff(ConfrontEvents.ReasonBlocked);
                    return;
                }
            }
            /*
             * Step to 0.1 m INSIDE the strike range: stepping exactly to it converged on
             * 1.3000001 m and never struck (measured: an attacker stood at d = 1.30 for 15 s).
             */
            float step = MathF.Min(ConfrontationRules.ApproachSpeed * dt,
                distance - (ConfrontationRules.StrikeRange - 0.1f));
            var next = _position + Vector3.Normalize(toPlayer) * step;
            // KAR-562: never step off a ledge - the floor below it is out of reach, and so is the player.
            if (float.IsNaN(_floor)) _floor = PlayerApproach.FloorAt(_position, entity);
            float nextFloor = PlayerApproach.FloorAt(next, entity);
            if (PlayerApproach.IsLedge(_floor, nextFloor))
            {
                Trace(engine.Dc.TaleEntity, $"NPC {_npcId} approach stops at a ledge {distance:F1} m from the player: floor {_floor:F1} -> {nextFloor:F1} at {next}.");
                _fight.BreakOff(ConfrontEvents.ReasonBlocked);
                return;
            }
            next.Y = nextFloor;
            _floor = nextFloor;
            _position = next;
            clip = _cmd.RunAnimName;
        }
        else if (_nextStrikeIn <= 0f && _cmd.PunchRightAnim != null)
        {
            /*
             * KAR-588: an attack token first - at most FightEncounter.AttackTokens participants strike
             * at once; the others hold their ground, facing the player, until one is free.
             */
            if (I.Get<TaleManager>().Confrontations.TryTakeAttackToken(_npcId))
            {
                _startStrike(entity);
                return;
            }
        }

        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        _animate(entity, clip);
    }


    /*
     * The strike (plan §2.3): the punch clip, once, from the frame the player's punch starts at;
     * a logical hit test at the contact moment; then back to idle (a one-shot holds its last
     * frame by itself). No NPC hand: the hit is a test of distance and angle.
     */
    private void _startStrike(in Entity entity)
    {
        _strikeT = 0f;
        _strikeChecked = false;
        _sinceStrike = 0f;
        _nextStrikeIn = ConfrontationRules.StrikeInterval;
        ConfrontEvents.Push(ConfrontEvents.Strike, _npcId.ToString());
        if (entity.Has<engine.joyce.components.GPUAnimationState>() && entity.Has<engine.joyce.components.FromModel>())
        {
            var model = entity.Get<engine.joyce.components.FromModel>().Model;
            entity.Get<engine.joyce.components.GPUAnimationState>().AnimationState?.SetAnimation(
                model, _cmd.PunchRightAnim, ConfrontationRules.StrikeStartFrame, isOneShot: true);
        }
        _clip = _cmd.PunchRightAnim;
    }


    private void _strike(in Entity entity, nogame.GameState gameState, in Vector3 player, float dt)
    {
        _strikeT += dt;
        if (!_strikeChecked && _strikeT >= ConfrontationRules.StrikeContactSeconds)
        {
            _strikeChecked = true;
            var forward = Vector3.Transform(-Vector3.UnitZ, _orientation);
            if (gameState.PlayerEntity == 1 && ConfrontationRules.StrikeLands(_position, forward, player))
            {
                gameState.Health = Math.Max(0, gameState.Health - ConfrontationRules.StrikeDamage);
                nogame.modules.fight.KnockoutModule.NoteHit(_punchHit());
                ConfrontEvents.Push(ConfrontEvents.PlayerHit, ConfrontationRules.StrikeDamage.ToString());
                nogame.modules.fight.KnockoutModule.Flash($"-{ConfrontationRules.StrikeDamage}");
            }
        }
        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        if (_strikeT >= ConfrontationRules.StrikeSeconds)
        {
            _releaseToken();
            _strikeT = -1f;
            _clip = null;          // back to idle on the next frame
            _driver.Reset();
        }
    }


    private void _releaseToken() => I.TryGet<TaleManager>()?.Confrontations.ReleaseAttackToken(_npcId);


    /** KAR-570: who punched, for the knockout screen - role and group, as the player could see them. */
    private KnockoutCause.Hit _punchHit()
    {
        var tm = I.TryGet<TaleManager>();
        var npc = tm?.GetSchedule(_npcId);
        var group = npc == null ? null : tm.GetGroup(npc.ClusterIndex, npc.GroupId);
        return new KnockoutCause.Hit(KnockoutCause.Kind.Punch, _npcId, npc?.Role, group?.Name);
    }


    private void _face(in Vector3 flat)
    {
        _orientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(flat), Vector3.UnitY));
    }






    private void _animate(in Entity entity, string clip)
    {
        if (clip != _clip)
        {
            _clip = clip;
            _driver.Reset();
        }
        _driver.Drive(entity, nameof(ConfrontBehavior), clip);
    }
}
