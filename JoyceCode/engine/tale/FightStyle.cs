namespace engine.tale;


/**
 * How an NPC fights the player (KAR-585; docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.1).
 * Pure data; who gets which is FightStyles.For.
 *
 * One style for now, `brawl` (owner, 2026-12-16: one fight strategy for gang and police alike). The
 * police variant differs in a flag only (owner D2): an officer who is hit responds whatever its
 * fear.
 *
 * @param StartsDespiteFear
 *     Starts a fight (hits back, acts on a grudge, enforces) even above ConfrontationRules.FearCeiling.
 * @param FleesOnFear
 *     Breaks off a running fight once its fear is above the ceiling (S4b's rule). Since KAR-587 a fight
 *     ends at 0 fight health instead, and no style breaks off for fear; an NPC with no style (a backup
 *     of any role) still does.
 */
public sealed record FightStyle(string Id, bool StartsDespiteFear, bool FleesOnFear)
{
    /** KAR-587 (owner D3): fight health at full TALE health, in the player's units (the player has 1000). */
    public float MaxHealth { get; init; } = 500f;

    /** KAR-587 (owner D3): what one landed punch of the player's costs; 500 / 100 is five punches. */
    public float PunchDamage { get; init; } = 100f;
}


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.2): an NPC's fight health - transient,
 * for one fight (components.FightHealth). Not saved, and a fight changes no TALE property (owner D4).
 */
public static class FightHealthRules
{
    /**
     * What <paramref name="npc"/> starts a fight with: the style's MaxHealth times its TALE `health`
     * (0.9-1.0 at generation), so a sick NPC starts a little lower. No style (a backup of any role)
     * fights with brawl's numbers.
     */
    public static float StartHealth(NpcSchedule npc, FightStyle style)
    {
        float health = npc?.Properties != null && npc.Properties.TryGetValue("health", out var h) ? h : 1f;
        return (style ?? FightStyles.Brawl).MaxHealth * System.Math.Clamp(health, 0.1f, 1f);
    }


    /**
     * The fight health left after one landed punch of the player's; never below 0. KAR-602: a
     * riposte passes <paramref name="factor"/> ConfrontationRules.RiposteFactor.
     */
    public static float AfterPunch(float health, FightStyle style, float factor = 1f) =>
        System.Math.Max(0f, health - (style ?? FightStyles.Brawl).PunchDamage * System.Math.Max(0f, factor));


    /** At 0 the NPC goes down (§3.3). */
    public static bool IsDown(float health) => health <= 0f;
}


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

    /** KAR-587: fear no longer ends a fight once it started - fight health does. */
    public static readonly FightStyle Brawl = new("brawl", StartsDespiteFear: false, FleesOnFear: false);

    /** Brawl as police fight it (owner D2): an officer who is hit responds whatever its fear. */
    public static readonly FightStyle PoliceBrawl = Brawl with { StartsDespiteFear = true };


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
