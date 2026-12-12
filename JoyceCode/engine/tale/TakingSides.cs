using System;
using System.Collections.Generic;

namespace engine.tale;


/// <summary>
/// TALE S5-e (KAR-558, plan TALE-S5-SURFACING.md §11): the player is asked to take sides. The
/// asker's group A is at war with B (tension ≥ <see cref="GroupAggregate.RivalTension"/>), the player
/// is Entangled and stands well with B. Pure parts only; the gates that need the manager live in
/// <see cref="PlayerRequests"/>.
/// </summary>
public static class SideRules
{
    /// <summary>The request kind of a take-sides ask in nogame.player-requests.json.</summary>
    public const string Kind = "take_sides";

    /// <summary>The player interaction a paid ask (side_pay) applies with the cash: a payment, not a bribe.</summary>
    public const string PayInteraction = "fund_war";

    /// <summary>The player has something to lose with B: B's standing at least this, and positive (§11.1).</summary>
    public const float RivalStandingMin = 0.10f;


    /* S5-e1b (KAR-563, plan §11.5): the secret, how it leaks, and what being found out costs. */

    /// <summary>On the asker: the game day of a deed the rival has not found out (a day number, saved).</summary>
    public const string FactSidedDay = "player_fact.sided_day";

    /// <summary>On a rival member: the player was found out acting against its group (count).</summary>
    public const string FactSidedAgainst = "player_fact.sided_against_us";

    /// <summary>The player interaction each rival member who knows the player gets when the deed leaks.</summary>
    public const string FoundOutInteraction = "sided_against_us";

    /// <summary>A deed can leak for this many game days; after that the secret is safe.</summary>
    public const float LeakDays = 7f;

    /// <summary>
    /// The chance a meeting of a member of the asker's group with a member of a group at war with it
    /// leaks the deed. Measured live in Ufyo (KAR-563, SideLeakPerfTests, 8 wars): 0.5 leaks half the
    /// deeds within LeakDays (1: 62 %, 0.3: 12 %) - meetings across a war are rare.
    /// </summary>
    public const float LeakChance = 0.5f;

    /// <summary>
    /// Owner, 2026-12-12: a rival member who found out holds a grudge against the traitor while its
    /// trust in the player is below this (the recognised threshold) - the player can win it back.
    /// </summary>
    public const float BetrayalGrudgeTrust = 0.30f;


    /// <summary>Does <paramref name="npc"/> hold the secret of a deed done for its group, not yet found out and still within <see cref="LeakDays"/>?</summary>
    public static bool HoldsSecret(NpcSchedule npc, DateTime gameNow)
    {
        if (npc?.Properties == null || !npc.Properties.TryGetValue(FactSidedDay, out var day)) return false;
        float age = RacketRules.DayOf(gameNow) - day;
        return age >= 0f && age <= LeakDays;
    }


    /// <summary>
    /// Does the deed leak when <paramref name="holder"/> (of group <paramref name="holderGroup"/>) meets a
    /// member of <paramref name="partnerGroup"/>, whose tension with the holder's group is
    /// <paramref name="tension"/>? Draws from <paramref name="rng"/> only when every other condition
    /// holds, so an encounter without a secret or without a war draws nothing.
    /// </summary>
    public static bool Leaks(NpcSchedule holder, int holderGroup, int partnerGroup, float tension, DateTime gameNow,
        Random rng, float chance = LeakChance)
    {
        if (holderGroup < 0 || partnerGroup < 0 || holderGroup == partnerGroup) return false;
        if (tension < GroupAggregate.RivalTension || !HoldsSecret(holder, gameNow)) return false;
        return rng.NextDouble() < chance;
    }


    /// <summary>
    /// Which of <paramref name="count"/> asks the NPC makes on this game day (§11.2): a stable hash
    /// of the NPC and the day, so two conversations on one day hear the same ask and the days vary.
    /// </summary>
    public static int Choose(int npcId, DateTime gameNow, int count)
    {
        if (count <= 1) return 0;
        unchecked
        {
            uint h = 2166136261u;
            foreach (int v in new[] { npcId, gameNow.Year, gameNow.DayOfYear })
            {
                h = (h ^ (uint)v) * 16777619u;
                h ^= h >> 15;
            }
            return (int)(h % (uint)count);
        }
    }


    /// <summary>S5-e3: the interactions that teach a fight's target its lesson: a punch, a fight the player won.</summary>
    public static bool TeachesALesson(string interactionId) => interactionId is "assault" or "lost_to_player";


    /// <summary>
    /// S5-e3: does <paramref name="a"/> come before <paramref name="b"/> as <paramref name="asker"/>'s
    /// target? Known to the player first, then less trusted by the asker, then the lower id.
    /// </summary>
    public static bool TargetBefore(NpcSchedule a, NpcSchedule b, NpcSchedule asker)
    {
        if (a.IsKnownToPlayer != b.IsKnownToPlayer) return a.IsKnownToPlayer;
        float ta = asker?.Trust != null && asker.Trust.TryGetValue(a.NpcId, out var x) ? x : 0f;
        float tb = asker?.Trust != null && asker.Trust.TryGetValue(b.NpcId, out var y) ? y : 0f;
        if (ta != tb) return ta < tb;
        return a.NpcId < b.NpcId;
    }


    /// <summary>
    /// Whether B gives the player something to lose: its standing with the player is at least
    /// <see cref="RivalStandingMin"/> and somebody in it knows the player.
    /// </summary>
    public static bool StandsWell(GroupStanding rival) => rival.Known >= 1 && rival.Standing >= RivalStandingMin;
}


/// <summary>
/// TALE S5-e: once the player accepted or declined a take-sides ask from a group, no other member of
/// it asks until the next game day (§11.1). In memory, like <see cref="RacketBook"/>: a reload resets it.
/// </summary>
public sealed class SideBook
{
    private readonly object _lo = new();
    private readonly Dictionary<(int Cluster, int Group), DateTime> _asked = new();

    public bool AskedToday(int cluster, int group, DateTime gameNow)
    {
        lock (_lo) return _asked.TryGetValue((cluster, group), out var at) && at.Date == gameNow.Date;
    }

    public void Stamp(int cluster, int group, DateTime gameNow)
    {
        lock (_lo) _asked[(cluster, group)] = gameNow;
    }

    public void Clear()
    {
        lock (_lo) _asked.Clear();
    }
}
