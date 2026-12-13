using System;

namespace engine.tale;


/// <summary>
/// TALE S6-a (KAR-566; docs/tale/plans/proposed/TALE-S6-CROSS-CLUSTER.md §3.1, §3.2; owner D1, D2,
/// D6, 2026-12-13): while the player is away from a city, its NPCs' opinion of the player fades
/// toward the first-contact value. Good and bad alike; no entry is removed, so an NPC that once knew
/// the player still knows the player. Applied once, when the player returns.
/// </summary>
public static class PlayerAway
{
    /// <summary>D1: an opinion's distance from first contact halves every 7 game days (3.5 real hours).</summary>
    public const double HalfLifeDays = 7.0;

    /// <summary>A trip shorter than this is not "away": a border crossing, a short drive out.</summary>
    public static readonly TimeSpan AwayMin = TimeSpan.FromHours(2);


    /// <summary>How much of an opinion's distance from first contact is left after this time away.</summary>
    public static float Factor(double awayDays, double halfLifeDays = HalfLifeDays)
    {
        if (awayDays <= 0 || halfLifeDays <= 0) return 1f;
        return (float)Math.Pow(0.5, awayDays / halfLifeDays);
    }


    /// <summary>The trust after <paramref name="awayDays"/> away: pulled toward PlayerTrust.FirstContact.</summary>
    public static float Decay(float trust, double awayDays, double halfLifeDays = HalfLifeDays)
        => PlayerTrust.FirstContact + (trust - PlayerTrust.FirstContact) * Factor(awayDays, halfLifeDays);
}


/// <summary>
/// The leave and return rules of S6-a (plan §3.1), pure: it is told which city the player is in,
/// reads and writes the away stamps through the store it is given, and asks for the decay.
///
/// - Leaving city X stamps X with the time, unless X carries a stamp kept from a short return
///   that is itself less than AwayMin old (then the earlier stamp stays: edge-crossing counts
///   from the first crossing).
/// - Returning to X with a stamp at least AwayMin old clears the stamp, then decays X by the time
///   away. A younger stamp is kept, and the moment of the return is remembered.
/// - Staying inside X for AwayMin after such a short return clears the kept stamp: the trip was
///   short, nothing decays, and time inside X never counts as away.
/// </summary>
public sealed class PlayerAwayTracker
{
    private readonly Func<int, DateTime?> _getStamp;
    private readonly Action<int, DateTime?> _setStamp;
    private readonly Action<int, TimeSpan, DateTime> _decay;

    /// <summary>The city the player is in, or -1 between cities or before Start.</summary>
    public int Current { get; private set; } = -1;

    public bool Started { get; private set; }

    private int _returnedTo = -1;
    private DateTime _returnedAt;


    /// <param name="getStamp">The away stamp of a city, or null.</param>
    /// <param name="setStamp">Set (or, with null, clear) the away stamp of a city.</param>
    /// <param name="decay">Decay a city by the time away, at the given game time.</param>
    public PlayerAwayTracker(Func<int, DateTime?> getStamp, Action<int, DateTime?> setStamp,
        Action<int, TimeSpan, DateTime> decay)
    {
        _getStamp = getStamp;
        _setStamp = setStamp;
        _decay = decay;
    }


    /// <summary>
    /// Begin, or begin again after a load: the player is in <paramref name="cluster"/> without having
    /// left anywhere. A stamp on that city counts as a return (it was left before the save).
    /// </summary>
    public void Start(int cluster, DateTime now)
    {
        Started = true;
        Current = cluster;
        _returnedTo = -1;
        if (cluster >= 0) _arrive(cluster, now);
    }


    /// <summary>The player is now in <paramref name="cluster"/> (-1: between cities).</summary>
    public void MovedTo(int cluster, DateTime now)
    {
        if (!Started)
        {
            Start(cluster, now);
            return;
        }
        if (cluster == Current) return;
        if (Current >= 0) _leave(Current, now);
        Current = cluster;
        if (cluster >= 0) _arrive(cluster, now);
    }


    /// <summary>Once in a while: a short return that has lasted AwayMin clears its kept stamp.</summary>
    public void Tick(DateTime now)
    {
        if (_returnedTo < 0 || _returnedTo != Current) return;
        if (now - _returnedAt < PlayerAway.AwayMin) return;
        _setStamp(_returnedTo, null);
        _returnedTo = -1;
    }


    private void _leave(int cluster, DateTime now)
    {
        var stamp = _getStamp(cluster);
        bool keepEarlier = stamp != null && _returnedTo == cluster && now - _returnedAt < PlayerAway.AwayMin;
        if (!keepEarlier) _setStamp(cluster, now);
        if (_returnedTo == cluster) _returnedTo = -1;
    }


    private void _arrive(int cluster, DateTime now)
    {
        var stamp = _getStamp(cluster);
        if (stamp == null) return;
        var away = now - stamp.Value;
        if (away >= PlayerAway.AwayMin)
        {
            _setStamp(cluster, null);
            _returnedTo = -1;
            _decay(cluster, away, now);
        }
        else
        {
            _returnedTo = cluster;
            _returnedAt = now;
        }
    }
}
