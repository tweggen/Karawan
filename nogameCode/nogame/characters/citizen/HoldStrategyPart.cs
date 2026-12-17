using engine.behave;

namespace nogame.characters.citizen;


/**
 * KAR-589 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.5): FightStrategy's `hold` part - wait
 * for a turn at a distance, facing the player (HoldBehavior). It never gives up by itself: the fight's
 * end (FightStrategy.BreakOff) or the tactic's re-think moves it on.
 */
public class HoldStrategyPart : AEntityStrategyPart
{
    public required FightStrategy Fight { get; init; }
    public required int NpcId { get; init; }
    public required CharacterModelDescription CharacterModelDescription { get; init; }

    /** How far from the player to stand: the tactic's FightMove.Distance, set before each entry. */
    public float Distance { get; set; } = engine.tale.BrawlTactic.HoldDistance;


    public override void OnEnter()
    {
        _entity.Set(new engine.behave.components.Behavior(new HoldBehavior(Fight, NpcId, CharacterModelDescription, Distance))
        {
            // As the engage part's (KAR-551): never culled, or the fight's distance check never runs.
            MaxDistance = short.MaxValue
        });
    }


    public override void OnExit()
    {
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
    }
}
