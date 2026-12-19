using System;
using System.Collections.Generic;

namespace engine.tale;


/// <summary>
/// TALE S5-c (KAR-556; docs/tale/plans/done/TALE-S5-SURFACING.md §3.5b, owner D3): how often
/// NPCs walk up to the player unasked. At most one unsolicited walk-up per <see cref="GapGameHours"/>
/// game hours (the racket's offer counts too, it is stamped as well), and the same NPC asks by
/// walking up at most once per game day. Stamped when the walk-up starts, so one that breaks off is
/// not repeated a second later. In memory, like <see cref="RacketBook"/>: a reload resets it.
/// </summary>
public sealed class WalkUpRateBook
{
    /// <summary>Owner D3 (2026-12-09): one unsolicited approach per 2 game hours (2.5 real minutes).</summary>
    public const double GapGameHours = 2.0;

    private readonly object _lo = new();
    private DateTime? _last;
    private readonly Dictionary<int, DateTime> _asked = new();


    /// <summary>A walk-up started at <paramref name="gameNow"/>; <paramref name="npcId"/> is &lt; 0 for one that is no request's.</summary>
    public void Stamp(int npcId, DateTime gameNow)
    {
        lock (_lo)
        {
            _last = gameNow;
            if (npcId >= 0) _asked[npcId] = gameNow;
        }
    }


    /// <summary>Has the last unsolicited walk-up been long enough ago? A clock that went back (a load) allows one.</summary>
    public bool RateAllows(DateTime gameNow)
    {
        lock (_lo)
        {
            if (_last is not { } last || gameNow < last) return true;
            return (gameNow - last).TotalHours >= GapGameHours;
        }
    }


    /// <summary>KAR-606: when the next unsolicited walk-up is allowed after the last one; null before any.</summary>
    public DateTime? NextAllowed
    {
        get { lock (_lo) return _last?.AddHours(GapGameHours); }
    }


    /// <summary>Did <paramref name="npcId"/> walk up with a request on this game day?</summary>
    public bool AskedToday(int npcId, DateTime gameNow)
    {
        lock (_lo) return _asked.TryGetValue(npcId, out var at) && at.Date == gameNow.Date;
    }


    public void Clear()
    {
        lock (_lo)
        {
            _last = null;
            _asked.Clear();
        }
    }
}


/// <summary>
/// TALE S5-c: may an NPC walk up to the player with its request (plan §3.3, §3.5b)? Pure; the
/// caller supplies the readings, and keeps the driver's own gates (player on foot, no conversation,
/// scene, fight or other walk-up, distance).
/// </summary>
public static class AskRules
{
    /// <summary>"Knows the player": Trust[-1] at the recognised threshold (PlayerStandingThresholds.RecognisedLiked).</summary>
    public const float KnowsTrust = 0.30f;

    /// <param name="level">The standing level the surfaced set was chosen at.</param>
    /// <param name="surfaced">The NPC's request is in the surfaced set (§3.2): a latent one never walks up.</param>
    /// <param name="trustGated">The request is trust-gated (then the gate already said the NPC may ask).</param>
    /// <param name="trust">The NPC's trust in the player; null when it does not know the player.</param>
    public static bool MayAsk(StandingLevel level, bool surfaced, bool trustGated, float? trust,
        bool rateAllows, bool askedToday, bool requestQuestRunning)
    {
        if (requestQuestRunning || !surfaced || !rateAllows || askedToday) return false;
        // §3.3: Anonymous - no unsolicited approach but the racket; trust-gated only from Connected.
        if (level < StandingLevel.Recognised) return false;
        if (trustGated) return level >= StandingLevel.Connected;
        return trust is { } t && t >= KnowsTrust;
    }
}
