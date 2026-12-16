using System;
using System.Collections.Generic;

namespace engine.tale;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.1): who confronts the
 * player. Pure, so the arithmetic is testable without the game.
 *
 * Why temperament and not anger: anger starts at 0-0.1, fear at 0.05-0.2, and every act of the
 * player raises fear more than anger (a punch +0.25 fear, +0.15 anger) - a victim is always more
 * afraid than angry. Whether it hits back is its FightStyle (KAR-585: its group's type, else its
 * role's nature, RoleDefinition.OnAssault), bounded by a fear ceiling the police style ignores.
 */
public static class ConfrontationRules
{
    /** Above this fear an NPC does not start or keep up a fight; it flees. */
    public const float FearCeiling = 0.5f;

    /** T2: a grudge-holder confronts the player within this distance (metres). */
    public const float GrudgeRange = 15f;

    /** T2: trust in the player at or below this is "feared" (PlayerStandingLevel). */
    public const float GrudgeTrust = 0.05f;

    /** A confrontation ends when the player gets this far away (metres). */
    public const float BreakOffDistance = 30f;

    /** ...or after this long without a strike (seconds). */
    public const float TimeoutSeconds = 30f;

    /** The NPC turns to the player for this long before it moves (seconds). */
    public const float NoticeSeconds = 0.5f;

    /** It closes in to this distance (metres) and strikes. */
    public const float StrikeRange = 1.3f;

    /** S4b B-b (KAR-545): the strike lands if the player is this close (metres)... */
    public const float StrikeReach = 1.6f;

    /** ...and within this angle either side of the attacker's facing (degrees). */
    public const float StrikeHalfAngleDegrees = 60f;

    /** Damage per strike on the player's 1000 (owner D4: ten strikes knock out). */
    public const int StrikeDamage = 100;

    /** The punch clip starts where the player's does (frame 15) and reaches out this soon (seconds). */
    public const ushort StrikeStartFrame = 15;
    public const float StrikeContactSeconds = 0.1f;

    /** A strike lasts this long; the next one comes this long after its start (seconds). */
    public const float StrikeSeconds = 0.5f;
    public const float StrikeInterval = 1.2f;

    /** B-c (KAR-546): a punch that lands stops the attacker this long and pushes it back this far. */
    public const float StaggerSeconds = 0.4f;
    public const float StaggerPushback = 0.5f;

    /** Knocked out (owner D1): the screen fades this long; the player gets up with this health. */
    public const float KnockoutSeconds = 3f;
    public const int HealthAfterKnockout = 300;

    /** The attacker takes this share of the player's cash (owner D1; nothing in the ship). */
    public const float MuggingShare = 0.2f;


    /**
     * Does a strike from <paramref name="attacker"/> facing <paramref name="forward"/> land on
     * the player at <paramref name="player"/>? Flat distance and angle; logical, not a contact
     * (plan §2.3: no NPC hand, and a resting body can miss a contact, KAR-538).
     */
    public static bool StrikeLands(System.Numerics.Vector3 attacker, System.Numerics.Vector3 forward,
        System.Numerics.Vector3 player)
    {
        var to = (player - attacker) with { Y = 0f };
        var fwd = forward with { Y = 0f };
        float d = to.Length();
        if (d > StrikeReach) return false;
        if (d < 1e-3f) return true;
        if (fwd.LengthSquared() < 1e-6f) return false;
        float cos = System.Numerics.Vector3.Dot(to / d, System.Numerics.Vector3.Normalize(fwd));
        return cos >= MathF.Cos(StrikeHalfAngleDegrees * MathF.PI / 180f);
    }

    /** 18 km/h - below the running player's 22 km/h: who runs gets away. */
    public const float ApproachSpeed = 18f / 3.6f;

    /** An NPC that confronted the player does not again for this long (game time). */
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(2);

    public const string FactHitMe = "player_fact.hit_me";
    public const string FactRanMeOver = "player_fact.ran_me_over";


    static float _fear(NpcSchedule npc) =>
        npc?.Properties != null && npc.Properties.TryGetValue("fear", out var f) ? f : 0.5f;


    static bool _has(NpcSchedule npc, string fact) =>
        npc?.Properties != null && npc.Properties.TryGetValue(fact, out var v) && v >= 1f;


    /*
     * KAR-585: may an NPC of this style start a fight now? Below the fear ceiling - or whatever its
     * fear, for a style that starts despite it (police, owner D2). No style: it never fights.
     */
    static bool _mayStart(NpcSchedule npc, FightStyle style) =>
        npc != null && style != null && (style.StartsDespiteFear || _fear(npc) <= FearCeiling);


    /**
     * T1: the player just hit <paramref name="npc"/> (its fear already includes the hit): does it hit
     * back? <paramref name="style"/> is FightStyles.For the NPC (KAR-585: by group, then role).
     */
    public static bool Fights(NpcSchedule npc, FightStyle style) => _mayStart(npc, style);


    /**
     * T2: does <paramref name="npc"/> hold a grudge it would act on? (Distance and limits are the caller's.)
     * A hit or a run-over while its trust is at most GrudgeTrust - or, S5-e (owner, 2026-12-12), having
     * found out that the player acted against its group: the traitor is hunted while the NPC's trust
     * is below SideRules.BetrayalGrudgeTrust.
     */
    public static bool HoldsGrudge(NpcSchedule npc, FightStyle style)
    {
        if (!_mayStart(npc, style)) return false;
        if (!PlayerTrust.Knows(npc)) return false;
        float trust = PlayerTrust.Get(npc);
        if ((_has(npc, FactHitMe) || _has(npc, FactRanMeOver)) && trust <= GrudgeTrust) return true;
        return _has(npc, SideRules.FactSidedAgainst) && trust < SideRules.BetrayalGrudgeTrust;
    }


    /** T3 (B-d, KAR-547): groupmates within this distance of the instigator back it up (metres). */
    public const float BackupRange = 25f;

    /** T3: ...if the player's standing with their group is at most this (S1; -0.5 after one punch). */
    public const float BackupStanding = -0.3f;


    /** T3: does <paramref name="npc"/>, whatever its role, back up a groupmate fighting the player? */
    public static bool BacksUp(NpcSchedule npc, float groupStanding) =>
        npc != null && npc.GroupId >= 0 && groupStanding <= BackupStanding && _fear(npc) <= FearCeiling;


    /** T4 (KAR-548): does <paramref name="npc"/> enforce its group's racket - a fighter (KAR-585: by its style), fear low, the player refused? */
    public static bool EnforcesRacket(NpcSchedule npc, FightStyle style, RacketStatus groupStatus) =>
        npc != null && npc.GroupId >= 0 && _mayStart(npc, style) && groupStatus == RacketStatus.Refused;


    /** Is <paramref name="npc"/> too afraid to go on? */
    public static bool TooAfraid(NpcSchedule npc) => _fear(npc) > FearCeiling;


    /**
     * KAR-585: does <paramref name="npc"/>, fighting with <paramref name="style"/>, break off a running
     * fight for fear now? Only a style that flees on fear does (police do not, owner D2). An NPC with
     * no style - a backup of any role (T3) - keeps S4b's rule.
     */
    public static bool BreaksOffInFear(NpcSchedule npc, FightStyle style) =>
        (style?.FleesOnFear ?? true) && TooAfraid(npc);
}


/**
 * TALE S4b: who is fighting the player now, and who did lately. One instigator at a time
 * (backups come with B-d); every end stamps the cooldown, whatever started it. Thread-safe;
 * in memory only (a confrontation is transient).
 */
public sealed class ConfrontationBook
{
    public const int MaxInstigators = 1;
    /** T3 (B-d): groupmates who join the instigator. */
    public const int MaxBackups = 2;

    private readonly object _lo = new();
    private readonly HashSet<int> _active = new();
    private readonly Dictionary<int, DateTime> _ended = new();
    private int _instigator = -1;


    /** Who started the fight now running (-1 when none): the one who takes the cash on a knockout. */
    public int Instigator { get { lock (_lo) return _instigator; } }


    public bool IsActive(int npcId) { lock (_lo) return _active.Contains(npcId); }

    /** Who is fighting the player now. */
    public List<int> ActiveIds() { lock (_lo) return new List<int>(_active); }

    public int ActiveCount { get { lock (_lo) return _active.Count; } }


    public bool InCooldown(int npcId, DateTime gameNow)
    {
        lock (_lo)
            return _ended.TryGetValue(npcId, out var at) && gameNow >= at && gameNow < at + ConfrontationRules.Cooldown;
    }


    /** Start a confrontation of <paramref name="npcId"/>, if the limits allow; false otherwise. */
    public bool TryBegin(int npcId, DateTime gameNow)
    {
        lock (_lo)
        {
            if (_active.Contains(npcId)) return false;
            if (_active.Count >= MaxInstigators) return false;
            if (_ended.TryGetValue(npcId, out var at) && gameNow >= at && gameNow < at + ConfrontationRules.Cooldown)
                return false;
            _active.Add(npcId);
            _instigator = npcId;
            return true;
        }
    }


    /** T3 (B-d): join the fight running now as a backup, if there is one and room. */
    public bool TryBeginBackup(int npcId, DateTime gameNow)
    {
        lock (_lo)
        {
            if (_instigator < 0 || _active.Contains(npcId)) return false;
            if (_active.Count >= MaxInstigators + MaxBackups) return false;
            if (_ended.TryGetValue(npcId, out var at) && gameNow >= at && gameNow < at + ConfrontationRules.Cooldown)
                return false;
            _active.Add(npcId);
            return true;
        }
    }


    /** End it; stamps the cooldown. Harmless for an NPC that was not fighting. */
    public void End(int npcId, DateTime gameNow)
    {
        lock (_lo)
        {
            if (!_active.Remove(npcId)) return;
            _ended[npcId] = gameNow;
            if (_instigator == npcId || _active.Count == 0) _instigator = -1;
        }
    }
}
