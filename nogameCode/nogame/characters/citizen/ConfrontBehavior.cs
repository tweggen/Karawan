using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.tale;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * TALE S4b (KAR-541; plan §2.2): the `engage` part's frame - close in on the walking floor, stand at
 * striking distance, strike when an attack token is free. Since KAR-589 the fight's checks, the
 * player's punches and the stagger are AFightBehavior's, shared with `hold`.
 */
public class ConfrontBehavior : AFightBehavior
{
    /* B-b (KAR-545): the strike. */
    private float _strikeT = -1f;    // time into the current strike, < 0 when not striking
    private bool _strikeChecked;
    private bool _released;          // KAR-600: the wind-up is over, the arm came forward


    public ConfrontBehavior(FightStrategy fight, int npcId, CharacterModelDescription cmd)
        : base(fight, npcId, cmd)
    {
    }


    /** Leaving `engage` mid-strike (a purge, the fight ending) frees the token. */
    public override void OnDetach(in Entity entity)
    {
        if (_strikeT >= 0f) _releaseToken();
        base.OnDetach(entity);
    }


    protected override void OnStruck()
    {
        // A strike in progress is broken off - its attack token is free (KAR-588), whether it goes down or staggers.
        if (_strikeT >= 0f) _releaseToken();
        _strikeT = -1f;
    }


    protected override void BehaveInFight(in Entity entity, nogame.GameState gameState, in Vector3 player,
        in Vector3 toPlayer, float distance, float dt)
    {
        if (_strikeT >= 0f)
        {
            _strike(entity, gameState, player, toPlayer, distance, dt);
            return;
        }
        if (distance > 1e-3f) Face(toPlayer);

        string clip = _cmd.IdleAnimName;
        if (distance > ConfrontationRules.StrikeRange)
        {
            /*
             * Step to 0.1 m INSIDE the strike range: stepping exactly to it converged on
             * 1.3000001 m and never struck (measured: an attacker stood at d = 1.30 for 15 s).
             */
            if (!StepTowards(entity, player, toPlayer, distance, ConfrontationRules.StrikeRange - 0.1f, dt)) return;
            clip = _cmd.RunAnimName;
        }
        else if (_state.NextStrikeIn <= 0f && _cmd.PunchRightAnim != null)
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

        Place(entity);
        Animate(entity, clip);
    }


    /*
     * The strike (plan §2.3; KAR-600, combat C1): a wind-up, then the punch, then back to idle.
     * - Wind-up: the punch clip's draw-back (frames 0-15) scrubbed over WindUpDrawSeconds, then the
     *   cocked fist held - the tell the player reads. It turns to the player while drawing back and
     *   commits once cocked. A punch that lands now breaks it off (OnStruck).
     * - Strike: the clip from frame 15 at its own pace; a logical hit test StrikeContactSeconds in.
     *   No NPC hand: the hit is a test of distance and angle.
     * - Then idle (a one-shot holds its last frame by itself) until StrikeSeconds.
     */
    private void _startStrike(in Entity entity)
    {
        _strikeT = 0f;
        _strikeChecked = false;
        _released = false;
        _state.SinceStrike = 0f;
        _state.NextStrikeIn = ConfrontationRules.StrikeInterval;
        ConfrontEvents.Push(ConfrontEvents.WindUp, _npcId.ToString());
        var animationState = _animationState(entity, out var model);
        if (animationState != null && animationState.SetAnimation(model, _cmd.PunchRightAnim, 0, isOneShot: true))
        {
            animationState.Hold(0);
        }
        _clip = _cmd.PunchRightAnim;
    }


    private static engine.joyce.AnimationState _animationState(in Entity entity, out engine.joyce.Model model)
    {
        model = null;
        if (!entity.Has<engine.joyce.components.GPUAnimationState>() || !entity.Has<engine.joyce.components.FromModel>()) return null;
        model = entity.Get<engine.joyce.components.FromModel>().Model;
        return entity.Get<engine.joyce.components.GPUAnimationState>().AnimationState;
    }


    private void _strike(in Entity entity, nogame.GameState gameState, in Vector3 player, in Vector3 toPlayer,
        float distance, float dt)
    {
        _strikeT += dt;
        switch (ConfrontationRules.StepAt(_strikeT))
        {
            case StrikeStep.WindUp:
                if (ConfrontationRules.TracksPlayer(_strikeT) && distance > 1e-3f) Face(toPlayer);
                _animationState(entity, out _)?.Hold(ConfrontationRules.WindUpFrame(_strikeT));
                break;

            case StrikeStep.Strike:
                if (!_released)
                {
                    _released = true;
                    ConfrontEvents.Push(ConfrontEvents.Strike, _npcId.ToString());
                    var animationState = _animationState(entity, out var model);
                    animationState?.SetAnimation(model, _cmd.PunchRightAnim, ConfrontationRules.StrikeStartFrame, isOneShot: true);
                }
                if (!_strikeChecked && ConfrontationRules.IsContactDue(_strikeT))
                {
                    _strikeChecked = true;
                    var forward = Vector3.Transform(-Vector3.UnitZ, _state.Orientation);
                    if (_land(gameState, player, forward)) { Place(entity); return; }   // parried: staggering now
                }
                break;

            case StrikeStep.Done:
                _releaseToken();
                _strikeT = -1f;
                _clip = null;          // back to idle on the next frame
                _driver.Reset();
                break;
        }
        Place(entity);
    }


    /**
     * The hit test. KAR-601/602 (combat C2, C3): the strike asks the player's guard (plan §2.4b).
     * A dodged, blocked or parried strike does not call NoteHit - that would break off a drink and
     * record a knockout cause. A strike that lands - a hit or a broken guard - makes the player
     * flinch.
     *
     * @returns true when the strike was parried: it is over, and this NPC staggers.
     */
    private bool _land(nogame.GameState gameState, in Vector3 player, in Vector3 forward)
    {
        if (gameState.PlayerEntity != 1) return false;
        var stamina = nogame.modules.fight.PlayerStaminaModule.Current?.Budget;
        var playerForward = Vector3.Transform(-Vector3.UnitZ, (Quaternion)gameState.PlayerOrientation);
        var outcome = ConfrontationRules.StrikeOutcome(
            ConfrontationRules.StrikeLands(_state.Position, forward, player),
            nogame.modules.fight.PlayerGuard.IsInvulnerable,
            nogame.modules.fight.PlayerGuard.IsDodging,
            nogame.modules.fight.PlayerGuard.BlockingFor,
            ConfrontationRules.BlockCovers(player, playerForward, _state.Position),
            hasStamina: stamina == null || stamina.Value > 0f);
        // The pure rule asked "any left?"; the budget agrees (a block with 10 left holds, at 0 it breaks).
        if (outcome == StrikeResult.Blocked && stamina != null && !stamina.TryBlock()) outcome = StrikeResult.GuardBroken;
        Trace(_dc, $"NPC {_npcId}: strike {outcome} - blocking for {nogame.modules.fight.PlayerGuard.BlockingFor:F2} s, "
                   + $"stamina {stamina?.Value:F0}.");

        switch (outcome)
        {
            case StrikeResult.Dodged:
                ConfrontEvents.Push(ConfrontEvents.Dodged, _npcId.ToString());
                return false;

            case StrikeResult.Blocked:
                ConfrontEvents.Push(ConfrontEvents.Blocked, _npcId.ToString());
                return false;

            case StrikeResult.Parried:
                ConfrontEvents.Push(ConfrontEvents.Parried, _npcId.ToString());
                _releaseToken();
                _strikeT = -1f;
                _clip = null;
                _driver.Reset();
                _state.StaggerLeft = ConfrontationRules.ParryStaggerSeconds;
                _state.RiposteOpen = true;
                return true;

            case StrikeResult.GuardBroken:
                ConfrontEvents.Push(ConfrontEvents.GuardBroken, _npcId.ToString());
                _hitPlayer(gameState);
                return false;

            case StrikeResult.Hit:
                _hitPlayer(gameState);
                return false;

            default:
                return false;
        }
    }


    private void _hitPlayer(nogame.GameState gameState)
    {
        gameState.Health = Math.Max(0, gameState.Health - ConfrontationRules.StrikeDamage);
        nogame.modules.fight.KnockoutModule.NoteHit(_punchHit());
        nogame.modules.fight.PlayerGuard.RequestFlinch();
        ConfrontEvents.Push(ConfrontEvents.PlayerHit, ConfrontationRules.StrikeDamage.ToString());
        nogame.modules.fight.KnockoutModule.Flash($"-{ConfrontationRules.StrikeDamage}");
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
}
