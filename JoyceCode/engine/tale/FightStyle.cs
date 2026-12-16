namespace engine.tale;


/**
 * How an NPC fights the player (KAR-585; docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.1).
 * Pure data; who gets which is FightStyles.For.
 *
 * One style for now, `brawl` (owner, 2026-12-16: one fight strategy for gang and police alike). The
 * police variant differs in a flag only (owner D2): an officer who is hit responds whatever its
 * fear, and fear does not make it run.
 *
 * @param StartsDespiteFear
 *     Starts a fight (hits back, acts on a grudge, enforces) even above ConfrontationRules.FearCeiling.
 * @param FleesOnFear
 *     Breaks off a running fight once its fear is above the ceiling (S4b's rule). KAR-587 gives NPCs
 *     fight health; then no brawler breaks off on fear any more.
 */
public sealed record FightStyle(string Id, bool StartsDespiteFear, bool FleesOnFear);


/**
 * Which style an NPC fights with, if any (KAR-585, owner D1): by its group's type first - a gang
 * (`criminal`) or a patrol unit (`patrol_unit`) fights whatever the member's role - then by its role -
 * the Police Officer (`authority`) everywhere, and the roles whose nature is to fight
 * (RoleDefinition.FightsBack: drifter, hustler). Anyone else has no style: it flees.
 *
 * In code rather than in a JSON include under models/nogame.json: such an include would re-bake every
 * scenario on every machine, and nothing here needs to be data yet.
 */
public static class FightStyles
{
    public const string GangGroupType = "criminal";
    public const string PoliceGroupType = "patrol_unit";
    public const string PoliceRole = "authority";

    public static readonly FightStyle Brawl = new("brawl", StartsDespiteFear: false, FleesOnFear: true);

    /** Brawl as police fight it (owner D2). */
    public static readonly FightStyle PoliceBrawl = Brawl with { StartsDespiteFear = true, FleesOnFear = false };


    /**
     * @param groupType
     *     The type of <paramref name="npc"/>'s group (RuntimeGroup.Type), or null when it is in none.
     * @returns null when the NPC does not fight.
     */
    public static FightStyle For(NpcSchedule npc, RoleDefinition role, string groupType)
    {
        if (npc == null) return null;
        if (groupType == GangGroupType) return Brawl;
        if (groupType == PoliceGroupType) return PoliceBrawl;
        if (role?.Id == PoliceRole) return PoliceBrawl;
        if (role?.FightsBack == true) return Brawl;
        return null;
    }
}
