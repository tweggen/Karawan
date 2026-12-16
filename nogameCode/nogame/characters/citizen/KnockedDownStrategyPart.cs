using engine.behave;

namespace nogame.characters.citizen;


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.3): FightStrategy's `down` part - the
 * NPC's fight health reached 0: it falls, lies for FightPhases.DownSeconds and gets up, then gives up
 * to the fight, which ends with "down" (lost_to_player) and the parent resumes the NPC's routine.
 */
public class KnockedDownStrategyPart : AEntityStrategyPart
{
    public required int NpcId { get; init; }
    public required CharacterModelDescription CharacterModelDescription { get; init; }

    private bool _up;


    /** The behaviour's: it has lain long enough (logical thread). Once per fall; the give-up is queued. */
    public void GetUp()
    {
        if (_up) return;
        _up = true;
        _engine.QueueEventHandler(() => Controller.GiveUpStrategy(this));
    }


    public override void OnEnter()
    {
        _up = false;
        _entity.Set(new engine.behave.components.Behavior(new KnockedDownBehavior(this, NpcId, CharacterModelDescription))
        {
            // As the engage part's (KAR-551): never culled, or a player who walks off leaves it lying for good.
            MaxDistance = short.MaxValue
        });
    }


    public override void OnExit()
    {
        _up = true;
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
    }
}
