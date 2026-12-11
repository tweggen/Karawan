using System;
using System.Collections.Generic;

namespace engine.tale;


/// <summary>
/// One NPC pressing another (TALE S5-a, KAR-554; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.1):
/// <paramref name="AggressorNpcId"/> ran <paramref name="Storylet"/> against the encounter partner
/// <paramref name="TargetNpcId"/>, and the storylet's matching branch acted on the partner. The groups are
/// as they were at that moment (-1: none). For raid_rival and contest_territory the target group is the
/// point; for demand_protection the target NPC.
/// </summary>
public sealed record PressureRecord(
    int ClusterIndex,
    int AggressorNpcId,
    int AggressorGroupId,
    int TargetNpcId,
    int TargetGroupId,
    string Storylet,
    DateTime At);


/// <summary>
/// Whom the society's pressure is against, which TALE otherwise records nowhere (S5 plan §1, §3.1).
/// An optional sink on the live <see cref="TaleSocialRules"/> only: the DES, the orphan rules and so
/// the bake stamp nothing. In memory, like <see cref="RacketBook"/>: a reload empties it, and it fills
/// again as the society acts. A record is dropped a game day after its last stamp.
/// </summary>
public sealed class PressureBook
{
    /// <summary>A record lives this long after its last stamp.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    /// <summary>
    /// The storylets the content gives a target (plan §3.1): the first demand, the group aims, and
    /// the protection answering it. The later chain steps (collect_protection, threaten_harder, ...)
    /// carry only a location today (KAR-553).
    /// </summary>
    public static readonly IReadOnlySet<string> Storylets = new HashSet<string>(StringComparer.Ordinal)
    {
        "demand_protection", "raid_rival", "contest_territory", "answer_protection", "offer_protection"
    };

    private readonly object _lo = new();
    private readonly Dictionary<(int Cluster, int Aggressor, int Target, string Storylet), PressureRecord> _records = new();


    /// <summary>
    /// Does a matched branch of <paramref name="storylet"/> press its partner? It must be one of
    /// <see cref="Storylets"/> and act on the partner: a then-key starting with "target_", or a
    /// target_group condition.
    /// </summary>
    public static bool Presses(string storylet, ConditionalBranch branch)
    {
        if (branch == null || storylet == null || !Storylets.Contains(storylet)) return false;
        if (branch.TargetGroup != null) return true;
        if (branch.Then == null) return false;
        foreach (var key in branch.Then.Keys)
            if (key.StartsWith("target_", StringComparison.Ordinal)) return true;
        return false;
    }


    /// <summary>Record (or refresh) <paramref name="aggressor"/> pressing <paramref name="target"/>.</summary>
    public void Stamp(NpcSchedule aggressor, NpcSchedule target, string storylet, DateTime at)
    {
        if (aggressor == null || target == null || storylet == null) return;
        var record = new PressureRecord(aggressor.ClusterIndex, aggressor.NpcId, aggressor.GroupId,
            target.NpcId, target.GroupId, storylet, at);
        lock (_lo)
        {
            _records[(record.ClusterIndex, record.AggressorNpcId, record.TargetNpcId, storylet)] = record;
        }
    }


    /// <summary>The records younger than <see cref="Lifetime"/> at <paramref name="now"/>; older ones are dropped.</summary>
    public List<PressureRecord> Active(DateTime now)
    {
        var result = new List<PressureRecord>();
        lock (_lo)
        {
            List<(int, int, int, string)> stale = null;
            foreach (var (key, r) in _records)
            {
                if (now - r.At > Lifetime) (stale ??= new()).Add(key);
                else if (r.At <= now) result.Add(r);
            }
            if (stale != null) foreach (var key in stale) _records.Remove(key);
        }
        result.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.AggressorNpcId.CompareTo(b.AggressorNpcId));
        return result;
    }


    /// <summary>A test's or a verb's own record (S5-d's test.tale.pressure).</summary>
    public void Add(PressureRecord record)
    {
        if (record == null) return;
        lock (_lo) _records[(record.ClusterIndex, record.AggressorNpcId, record.TargetNpcId, record.Storylet)] = record;
    }


    public void Clear()
    {
        lock (_lo) _records.Clear();
    }
}
