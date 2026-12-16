using engine.behave;

namespace nogame.characters.citizen;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.2): the NPC confronts
 * the player. Since KAR-587 the `engage` part of FightStrategy (TALE-FIGHT-STRATEGIES.md §3.3).
 *
 * Its behaviour (ConfrontBehavior) turns to the player, closes in and strikes, and ends the fight
 * (FightStrategy.BreakOff) when the player gets away, boards the ship, nothing happens for a while,
 * or the NPC's fight health reaches 0. The fight as a whole - its end reason, fight health and what
 * its end reports - is FightStrategy's.
 */
public class ConfrontStrategyPart : AEntityStrategyPart
{
    public required FightStrategy Fight { get; init; }
    public required int NpcId { get; init; }
    public required CharacterModelDescription CharacterModelDescription { get; init; }


    public override void OnEnter()
    {
        _entity.Set(new engine.behave.components.Behavior(new ConfrontBehavior(Fight, NpcId, CharacterModelDescription))
        {
            /*
             * KAR-551: never culled. The behaviour ends the fight itself when the player gets
             * further than BreakOffDistance - but BehaviorSystem stops calling Behave from
             * MaxDistance on, so with MaxDistance = BreakOffDistance a fighter that ended up 30 m
             * away (a backup joining from 25 m beside the instigator, the player boarding a
             * ship that stands elsewhere) was never called again: no end, and invisible.
             */
            MaxDistance = short.MaxValue
        });
    }


    public override void OnExit()
    {
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
    }
}
