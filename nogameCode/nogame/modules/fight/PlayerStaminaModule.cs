using engine;

namespace nogame.modules.fight;


/**
 * KAR-592 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D10): owns the player's
 * stamina (StaminaBudget) and lets it regenerate every logical frame. WalkController asks it before a
 * punch and every frame it runs; FightHudModule shows it as a gauge under the player's health.
 *
 * Transient: a new game and a loaded one start full. Without this module running nothing is refused.
 */
public class PlayerStaminaModule : AModule
{
    /** The running module; null when none runs. */
    public static PlayerStaminaModule Current { get; private set; }

    public StaminaBudget Budget { get; } = new();


    /** The test verbs refill stamina before they walk or punch, so no game script depends on it. */
    public static void RefillForTests() => Current?.Budget.Refill();


    private void _onLogicalFrame(object sender, float dt) => Budget.Tick(dt);


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onLogicalFrame;
        if (Current == this) Current = null;
    }


    protected override void OnModuleActivate()
    {
        Budget.Refill();
        Current = this;
        _engine.OnLogicalFrame += _onLogicalFrame;
    }
}
