using System.Numerics;
using DefaultEcs;

namespace nogame.characters.citizen;


/**
 * KAR-589 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.5): the `hold` part's frame - a
 * fighter without a turn (no attack token free) keeps its distance, facing the player: it closes in
 * to the distance its tactic named, and stands there. It does not back away from a player who walks
 * up to it; the player's punches still land (AFightBehavior), and the tactic sends it back to
 * `engage` once a token is free.
 */
public class HoldBehavior : AFightBehavior
{
    private readonly float _distance;


    public HoldBehavior(FightStrategy fight, int npcId, CharacterModelDescription cmd, float distance)
        : base(fight, npcId, cmd)
    {
        _distance = distance;
    }


    protected override void BehaveInFight(in Entity entity, nogame.GameState gameState, in Vector3 player,
        in Vector3 toPlayer, float distance, float dt)
    {
        if (distance > 1e-3f) Face(toPlayer);
        string clip = _cmd.IdleAnimName;
        if (distance > _distance)
        {
            if (!StepTowards(entity, player, toPlayer, distance, _distance, dt)) return;
            clip = _cmd.RunAnimName;
        }
        Place(entity);
        Animate(entity, clip);
    }
}
