using engine.tale;

namespace nogame.characters.citizen;


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.3): the order of FightStrategy's parts
 * and what a fight's end reports - pure, so xUnit links it (with ConfrontEvents) without the game.
 *
 *   engage --(fight health 0: "down")--> down --(DownSeconds)--> the parent, reason "down"
 *   engage --(any other reason)--------> the parent, with that reason
 *
 * The parent (TaleEntityStrategy) then resumes the NPC's routine, or flees for "fled" (an NPC with no
 * style: a backup of any role). Later parts (a tactic's hold, a police arrest) plug in here.
 */
public static class FightPhases
{
    public const string Engage = "engage";
    public const string Down = "down";

    /** How long a knocked-down NPC lies before it gets up (seconds). */
    public const float DownSeconds = 6f;


    /** The part that follows <paramref name="ended"/> when it gave up for <paramref name="reason"/>; null: the fight is over. */
    public static string After(string ended, string reason) =>
        ended == Engage && reason == ConfrontEvents.ReasonDown ? Down : null;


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
