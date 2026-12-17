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
            _strike(entity, gameState, player, dt);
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
     * The strike (plan §2.3): the punch clip, once, from the frame the player's punch starts at;
     * a logical hit test at the contact moment; then back to idle (a one-shot holds its last
     * frame by itself). No NPC hand: the hit is a test of distance and angle.
     */
    private void _startStrike(in Entity entity)
    {
        _strikeT = 0f;
        _strikeChecked = false;
        _state.SinceStrike = 0f;
        _state.NextStrikeIn = ConfrontationRules.StrikeInterval;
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
            var forward = Vector3.Transform(-Vector3.UnitZ, _state.Orientation);
            if (gameState.PlayerEntity == 1 && ConfrontationRules.StrikeLands(_state.Position, forward, player))
            {
                gameState.Health = Math.Max(0, gameState.Health - ConfrontationRules.StrikeDamage);
                nogame.modules.fight.KnockoutModule.NoteHit(_punchHit());
                ConfrontEvents.Push(ConfrontEvents.PlayerHit, ConfrontationRules.StrikeDamage.ToString());
                nogame.modules.fight.KnockoutModule.Flash($"-{ConfrontationRules.StrikeDamage}");
            }
        }
        Place(entity);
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
}
