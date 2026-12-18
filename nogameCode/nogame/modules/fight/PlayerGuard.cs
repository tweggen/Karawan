namespace nogame.modules.fight;


/**
 * KAR-601 (combat C2, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.4b): what the walking
 * player is doing about a strike right now, for the NPC strike to ask at its hit test
 * (ConfrontationRules.StrikeOutcome). WalkController keeps it up to date every logical frame and
 * clears it when it deactivates. KAR-602 (C3) adds the block, and the flinch a strike asks for. The
 * pattern of KnockoutModule.IsKnockedOut.
 *
 * Logical thread only. Transient: never saved.
 */
public static class PlayerGuard
{
    /** Dodging: a strike that does not hit now was dodged. */
    public static bool IsDodging { get; private set; }

    /** In the dodge's first moment: every strike misses. */
    public static bool IsInvulnerable { get; private set; }


    /** KAR-602: seconds the player has been blocking; negative when not. */
    public static float BlockingFor { get; private set; } = -1f;

    /** KAR-602: a strike landed and asks the player to flinch; WalkController takes it. */
    public static bool FlinchRequested { get; private set; }


    public static void Set(Dodge dodge, BlockGuard guard = null)
    {
        IsDodging = dodge?.IsDodging == true;
        IsInvulnerable = dodge?.IsInvulnerable == true;
        BlockingFor = guard?.BlockingFor ?? -1f;
    }


    /** KAR-602: a strike landed (a hit or a broken guard): the guard drops at once. */
    public static void RequestFlinch()
    {
        FlinchRequested = true;
        BlockingFor = -1f;
    }


    /** WalkController: was a flinch asked for since the last frame? Clears the request. */
    public static bool TakeFlinch()
    {
        bool was = FlinchRequested;
        FlinchRequested = false;
        return was;
    }


    public static void Clear()
    {
        IsDodging = false;
        IsInvulnerable = false;
        BlockingFor = -1f;
        FlinchRequested = false;
    }
}
