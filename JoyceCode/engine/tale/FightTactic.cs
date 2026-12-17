namespace engine.tale;


/**
 * KAR-589 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.5): the names of a fight's parts - the
 * parts of the entity's FightStrategy a tactic chooses between. A new tactic may add parts; each is an
 * AEntityStrategyPart with its behaviour, registered in FightStrategy.
 */
public static class FightParts
{
    /** Close in, wait for an attack token at striking range, strike, stagger. */
    public const string Engage = "engage";
    /** Keep a distance (FightMove.Distance) facing the player, out of reach, waiting for a turn. */
    public const string Hold = "hold";
    /** Fight health 0: fall, lie, get up. */
    public const string Down = "down";
}


/**
 * KAR-589: what a tactic chose - a part, with its parameters. Part null: the fight is over for this
 * NPC; its strategy gives up to the routine.
 *
 * @param Distance
 *     For `hold`: how far from the player to stand (metres). 0 for the others.
 */
public sealed record FightMove(string Part, float Distance = 0f)
{
    public static readonly FightMove Engage = new(FightParts.Engage);
    public static readonly FightMove Down = new(FightParts.Down);
    public static readonly FightMove End = new((string)null);

    public bool Ends => Part == null;
}


/**
 * KAR-589 (§3.5): everything a tactic may look at, all of it plain data - so a tactic is pure, and a
 * test can state each input.
 *
 * @param Style
 *     The NPC's fight style; null for an NPC with none (a backup of any role).
 * @param Role
 *     Its role in the encounter.
 * @param CurrentPart
 *     The part it is in now; null when the fight starts. On a give-up: the part that gave up.
 * @param BrokenOff
 *     The fight was broken off (the player got away, boarded the ship, was knocked out ...).
 * @param WentDown
 *     It was broken off because this NPC's fight health reached 0.
 * @param Health
 *     Its fight health now, and Max at the start (FightHealth).
 * @param Fear, Anger, Morality
 *     Its TALE properties.
 * @param Allies
 *     The other participants of the encounter still in it.
 * @param AlliesHealth
 *     Their mean fight health as a share of their maximum (0..1); 1 when there are none.
 * @param TokenFree
 *     An attack token is free, or it holds one (FightEncounter.AttackTokens).
 * @param PlayerDistance
 *     How far the player is, on the ground plane (metres).
 */
public readonly record struct FightSituation(
    FightStyle Style,
    FightRole Role,
    string CurrentPart,
    bool BrokenOff,
    bool WentDown,
    float Health,
    float MaxHealth,
    float Fear,
    float Anger,
    float Morality,
    int Allies,
    float AlliesHealth,
    bool TokenFree,
    float PlayerDistance);


/**
 * KAR-589 (§3.5): an individual fight strategy - which part a participant goes to next. Asked when a
 * part gives up, and every FightTactics.RethinkSeconds while engaging or holding. Pure: it reads only
 * its FightSituation. A new individual strategy (Flank, Hesitate, Call, Arrest) is a new tactic plus
 * the parts it needs; TaleEntityStrategy does not change.
 */
public interface IFightTactic
{
    string Id { get; }
    FightMove Next(in FightSituation situation);
}


/**
 * KAR-589 (§3.5): the one tactic for everyone now (owner: one strategy for gang and police alike).
 *   - It got up from `down`: the fight is over.
 *   - Broken off at 0 fight health: `down`; broken off for any other reason: the fight is over.
 *   - At 0 fight health: `down`.
 *   - An attack token is free (or its own): `engage`.
 *   - It is engaging and within HoldDistance: it stays, waiting for its turn at striking range (as
 *     since KAR-588) - stepping back out every time both tokens are taken would make it pace to and
 *     fro, a token being taken for 0.5 s of every 1.2 s strike cycle.
 *   - Otherwise `hold` at HoldDistance, facing the player.
 */
public sealed class BrawlTactic : IFightTactic
{
    public static readonly BrawlTactic Instance = new();

    /** Where a brawler without a turn stands (plan §3.5: 3 m). */
    public const float HoldDistance = 3f;

    public static readonly FightMove Hold = new(FightParts.Hold, HoldDistance);

    public string Id => "brawl";


    public FightMove Next(in FightSituation s)
    {
        if (s.CurrentPart == FightParts.Down) return FightMove.End;
        if (s.WentDown) return FightMove.Down;
        if (s.BrokenOff) return FightMove.End;
        if (FightHealthRules.IsDown(s.Health)) return FightMove.Down;
        if (s.TokenFree) return FightMove.Engage;
        if (s.CurrentPart == FightParts.Engage && s.PlayerDistance <= HoldDistance) return FightMove.Engage;
        return Hold;
    }
}


/**
 * KAR-589 (§3.5): which tactic an NPC fights with - a pure function beside FightStyles.For, so it can
 * later depend on personality (Hesitate for a gang member who is no fighter at heart).
 */
public static class FightTactics
{
    /** How often a participant reconsiders its part while engaging or holding (plan §3.5). */
    public const float RethinkSeconds = 0.5f;

    /** Brawl for everyone now, a backup with no style of its own included. */
    public static IFightTactic For(NpcSchedule npc, FightStyle style, FightRole role) => BrawlTactic.Instance;
}
