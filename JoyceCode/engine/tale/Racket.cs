using System;
using System.Collections.Generic;

namespace engine.tale;


/// <summary>What a criminal group's racket against the player is at a moment (TALE S4b T4, KAR-548).</summary>
public enum RacketStatus
{
    /// <summary>Nothing happened yet: the group may approach the player with its offer.</summary>
    None,
    /// <summary>The player paid within <see cref="RacketRules.PaidDays"/>: left alone.</summary>
    Paid,
    /// <summary>The player refused, and has not paid since (owner R3: no lapse): enforcers.</summary>
    Refused,
    /// <summary>The last payment is older than a week: the fee is due again (an approach).</summary>
    Lapsed
}


/// <summary>
/// TALE S4b T4 - the racket (docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.8, §2.9;
/// owner R1-R4, 2026-12-06). The status is the group's, read from its members' day stamps.
/// </summary>
public static class RacketRules
{
    /// <summary>R1: the fee, flat for every group.</summary>
    public const int Fee = 40;

    /// <summary>R1: a payment protects for this many game days.</summary>
    public const double PaidDays = 7.0;

    /// <summary>The game day of the last payment to this NPC (a day number, not a count).</summary>
    public const string FactPaidDay = "player_fact.protection_day";

    /// <summary>The game day of the last refusal heard by this NPC (a day number, not a count).</summary>
    public const string FactRefusedDay = "player_fact.protection_refused_day";

    /// <summary>The offer reaches the player from this far (metres): the walk-up's driver.</summary>
    public const float OfferRange = 25f;

    private static readonly DateTime _epoch = new(2000, 1, 1);


    /// <summary>Game days since the epoch, fractional (a float keeps about a minute's precision for decades).</summary>
    public static float DayOf(DateTime gameNow) => (float)(gameNow - _epoch).TotalDays;


    /// <summary>The group's status from its members' stamps. Null members are skipped.</summary>
    public static RacketStatus StatusOf(IEnumerable<NpcSchedule> members, DateTime gameNow)
    {
        float paid = float.NegativeInfinity, refused = float.NegativeInfinity;
        foreach (var m in members)
        {
            if (m?.Properties == null) continue;
            if (m.Properties.TryGetValue(FactPaidDay, out var p) && p > paid) paid = p;
            if (m.Properties.TryGetValue(FactRefusedDay, out var r) && r > refused) refused = r;
        }
        if (float.IsNegativeInfinity(paid) && float.IsNegativeInfinity(refused)) return RacketStatus.None;
        if (refused > paid) return RacketStatus.Refused;
        return DayOf(gameNow) - paid <= PaidDays ? RacketStatus.Paid : RacketStatus.Lapsed;
    }


    /// <summary>Is the fee due - may the group approach the player with its offer?</summary>
    public static bool OfferDue(RacketStatus status) => status is RacketStatus.None or RacketStatus.Lapsed;
}


/// <summary>
/// The racket's per-group stamps (R4 and the walk-up): at most one approach and one racket fight per
/// group per game day. In memory, like <see cref="FightBook"/>'s cooldowns: a reload resets them.
/// </summary>
public sealed class RacketBook
{
    private readonly object _lo = new();
    private readonly Dictionary<(int Cluster, int Group), DateTime> _approached = new();
    private readonly Dictionary<(int Cluster, int Group), DateTime> _enforced = new();


    /** The NPC walking up to the player now, or -1: one walk-up at a time (plan §2.9). Logical thread. */
    public int WalkingUp { get; set; } = -1;


    /**
     * KAR-607: no racket at all - no offer, no enforcement - while set. Declared test state
     * (test.tale.rackets off) for a script whose walk-up must be someone else's; the game never sets it.
     */
    public bool Suspended { get; set; }


    public bool ApproachedToday(int cluster, int group, DateTime gameNow) => _today(_approached, cluster, group, gameNow);
    public bool EnforcedToday(int cluster, int group, DateTime gameNow) => _today(_enforced, cluster, group, gameNow);
    public void StampApproach(int cluster, int group, DateTime gameNow) { lock (_lo) _approached[(cluster, group)] = gameNow; }
    public void StampEnforcement(int cluster, int group, DateTime gameNow) { lock (_lo) _enforced[(cluster, group)] = gameNow; }


    private bool _today(Dictionary<(int, int), DateTime> map, int cluster, int group, DateTime gameNow)
    {
        lock (_lo) return map.TryGetValue((cluster, group), out var at) && at.Date == gameNow.Date;
    }
}


/// <summary>Why the driver sends an NPC to the player (plan §2.9), in priority order.</summary>
public enum ApproachCode { None = 0, Grudge = 1, Racket = 2, Offer = 3, Ask = 4 }


/// <summary>
/// Why the approach driver would send one NPC to the player, pure (KAR-548's driver, pulled out for
/// S5-a's scan, KAR-554, so the driver and the scan cannot disagree). Distance, the cooldown and the
/// driver's own gates (on foot, no conversation, fight or walk-up) are the caller's.
/// </summary>
public static class ApproachRules
{
    /// <param name="style">The NPC's FightStyle (FightStyles.For); null when it does not fight.</param>
    /// <param name="groupRacket">The racket status of the NPC's group; null when it is in no criminal group.</param>
    public static ApproachCode CodeOf(NpcSchedule npc, FightStyle style, RacketStatus? groupRacket,
        bool enforcedToday, bool approachedToday, bool canPay)
    {
        if (npc == null) return ApproachCode.None;
        if (ConfrontationRules.HoldsGrudge(npc, style)) return ApproachCode.Grudge;
        if (npc.GroupId < 0 || groupRacket is not { } status) return ApproachCode.None;
        if (ConfrontationRules.EnforcesRacket(npc, style, status) && !enforcedToday) return ApproachCode.Racket;
        if (canPay && (RacketRules.OfferDue(status) || status == RacketStatus.Refused) && !approachedToday)
            return ApproachCode.Offer;
        return ApproachCode.None;
    }
}


/// <summary>One NPC the driver could send: how far, why, and whether its role fights.</summary>
public readonly record struct ApproachCandidate(int Index, float DistanceSq, ApproachCode Code, bool Fighter);


/// <summary>
/// The driver's choice, pure (KAR-548, plan §2.9): a grudge (T2) before a racket fight (T4), both
/// within <see cref="ConfrontationRules.GrudgeRange"/>, before an offer within
/// <see cref="RacketRules.OfferRange"/> - the nearest of each, and for the offer the nearest
/// fighting role first - before an NPC asking with its request (S5-c, KAR-556), the nearest within
/// <see cref="RacketRules.OfferRange"/>, fighter or not. Returns (-1, None) when nobody goes.
/// </summary>
public static class ApproachChooser
{
    public static (int Index, ApproachCode Code) Choose(IEnumerable<ApproachCandidate> candidates)
    {
        float fightSq = ConfrontationRules.GrudgeRange * ConfrontationRules.GrudgeRange;
        float offerSq = RacketRules.OfferRange * RacketRules.OfferRange;
        ApproachCandidate? grudge = null, racket = null, offerFighter = null, offerAny = null, ask = null;
        foreach (var c in candidates)
        {
            switch (c.Code)
            {
                case ApproachCode.Grudge when c.DistanceSq <= fightSq:
                    if (grudge == null || c.DistanceSq < grudge.Value.DistanceSq) grudge = c;
                    break;
                case ApproachCode.Racket when c.DistanceSq <= fightSq:
                    if (racket == null || c.DistanceSq < racket.Value.DistanceSq) racket = c;
                    break;
                case ApproachCode.Offer when c.DistanceSq <= offerSq:
                    if (offerAny == null || c.DistanceSq < offerAny.Value.DistanceSq) offerAny = c;
                    if (c.Fighter && (offerFighter == null || c.DistanceSq < offerFighter.Value.DistanceSq)) offerFighter = c;
                    break;
                case ApproachCode.Ask when c.DistanceSq <= offerSq:
                    if (ask == null || c.DistanceSq < ask.Value.DistanceSq) ask = c;
                    break;
            }
        }
        var pick = grudge ?? racket ?? offerFighter ?? offerAny ?? ask;
        return pick is { } p ? (p.Index, p.Code) : (-1, ApproachCode.None);
    }
}
