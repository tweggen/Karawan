using engine.tale;

namespace nogame.characters.citizen;


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.3): FightStrategy's part names and what
 * a fight's end reports - pure, so xUnit links it (with ConfrontEvents) without the game.
 *
 * Since KAR-589 the order of the parts is the NPC's tactic's (engine.tale.IFightTactic; Brawl:
 * engage or hold, down at 0 fight health, then the parent). The parent (TaleEntityStrategy) then
 * resumes the NPC's routine, or flees for "fled" (an NPC with no style: a backup of any role).
 */
public static class FightPhases
{
    public const string Engage = FightParts.Engage;
    public const string Hold = FightParts.Hold;
    public const string Down = FightParts.Down;

    /** How long a knocked-down NPC lies before it gets up (seconds). */
    public const float DownSeconds = 6f;


    /*
     * B-c (KAR-546, plan §2.6): the outcome, applied to the attacker through the S1 pipeline: it beat
     * the player (and keeps what it took), lost (went down, or fled), or the fight just ended. A vehicle
     * knocking it over and a purge are no outcome of the fight.
     */
    public static PlayerAction OutcomeOf(string reason) => reason switch
    {
        ConfrontEvents.ReasonKnockout => PlayerAction.BeatPlayer,
        ConfrontEvents.ReasonDown or ConfrontEvents.ReasonFled => PlayerAction.LostToPlayer,
        ConfrontEvents.ReasonDistance or ConfrontEvents.ReasonShip
            or ConfrontEvents.ReasonTimeout or ConfrontEvents.ReasonBlocked => PlayerAction.FightBrokenOff,
        _ => PlayerAction.None
    };
}
