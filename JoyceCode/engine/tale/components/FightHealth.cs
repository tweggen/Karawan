namespace engine.tale.components;

/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.2): a fighting NPC's fight health,
 * on its entity while it fights the player - set when the fight starts, removed when it ends. An ECS
 * component so the fight HUD (KAR-590) finds every fighter with one query.
 *
 * Transient: never saved (a fight is not saved), and it changes no TALE property (owner D4).
 * The numbers are engine.tale.FightHealthRules'.
 */
public struct FightHealth
{
    public float Value;
    public float Max;
}
