namespace nogame.modules.fight;


/**
 * KAR-601 (combat C2, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.4b): what the walking
 * player is doing about a strike right now, for the NPC strike to ask at its hit test
 * (ConfrontationRules.StrikeOutcome). WalkController keeps it up to date every logical frame and
 * clears it when it deactivates; C3 adds blocking. The pattern of KnockoutModule.IsKnockedOut.
 *
 * Logical thread only. Transient: never saved.
 */
public static class PlayerGuard
{
    /** Dodging: a strike that does not hit now was dodged. */
    public static bool IsDodging { get; private set; }

    /** In the dodge's first moment: every strike misses. */
    public static bool IsInvulnerable { get; private set; }


    public static void Set(Dodge dodge)
    {
        IsDodging = dodge?.IsDodging == true;
        IsInvulnerable = dodge?.IsInvulnerable == true;
    }


    public static void Clear()
    {
        IsDodging = false;
        IsInvulnerable = false;
    }
}
