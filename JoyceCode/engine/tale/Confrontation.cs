using System;
using System.Collections.Generic;

namespace engine.tale;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.1): who confronts the
 * player. Pure, so the arithmetic is testable without the game.
 *
 * Why temperament and not anger: anger starts at 0-0.1, fear at 0.05-0.2, and every act of the
 * player raises fear more than anger (a punch +0.25 fear, +0.15 anger) - a victim is always more
 * afraid than angry. Whether it hits back is its role's nature (RoleDefinition.OnAssault), bounded
 * by a fear ceiling.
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

    /** It closes in to this distance (metres) - the strike's reach comes with B-b. */
    public const float StrikeRange = 1.3f;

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


    /** T1: the player just hit <paramref name="npc"/> (its fear already includes the hit): does it hit back? */
    public static bool HitsBack(NpcSchedule npc, RoleDefinition role) =>
        npc != null && role != null && role.FightsBack && _fear(npc) <= FearCeiling;


    /** T2: does <paramref name="npc"/> hold a grudge it would act on? (Distance and limits are the caller's.) */
    public static bool HoldsGrudge(NpcSchedule npc, RoleDefinition role) =>
        npc != null && role != null && role.FightsBack
        && (_has(npc, FactHitMe) || _has(npc, FactRanMeOver))
        && PlayerTrust.Knows(npc) && PlayerTrust.Get(npc) <= GrudgeTrust
        && _fear(npc) <= FearCeiling;


    /** Is <paramref name="npc"/> too afraid to go on? */
    public static bool TooAfraid(NpcSchedule npc) => _fear(npc) > FearCeiling;
}


/**
 * TALE S4b: who is fighting the player now, and who did lately. One instigator at a time
 * (backups come with B-d); every end stamps the cooldown, whatever started it. Thread-safe;
 * in memory only (a confrontation is transient).
 */
public sealed class ConfrontationBook
{
    public const int MaxInstigators = 1;

    private readonly object _lo = new();
    private readonly HashSet<int> _active = new();
    private readonly Dictionary<int, DateTime> _ended = new();


    public bool IsActive(int npcId) { lock (_lo) return _active.Contains(npcId); }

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
        }
    }
}
