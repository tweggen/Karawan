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
