using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace engine.tale;

/**
 * What a group is, read from its members (TALE S4-a): its size, the means of their state, the
 * share of authority and traders, its type. Storylets test it through the group.* preconditions.
 * Derived, never saved; refreshed by the drivers (DES daily and after detection, live after
 * re-detection and at populate), so it may be stale by that long.
 */
public sealed class GroupAggregate
{
    /** A pair of groups at this tension or above are rivals (S4-b fills TensionMax). */
    public const float RivalTension = 0.5f;

    public int ClusterIndex;
    public int GroupId;
    public string Type;
    public int Size;
    public float WealthMean;
    public float FearMean;
    public float AngerMean;
    public float MoralityMean;
    public float ReputationMean;
    public float AuthorityRatio;
    public float TraderRatio;

    /** The group's highest tension with another group (S4-b), at the time of the refresh. */
    public float TensionMax;

    /** The group's hangout venue (-1: none); encounters there are on contested ground (S4-b). */
    public int HangoutLocationId = -1;

    public bool HasRival => TensionMax >= RivalTension;

    /** The rival group with the highest tension (ties: lower id), -1 without a rival (S4-c). */
    public int TopRivalId = -1;


    /** The value of a group.* range precondition key, or null for a key that is not one. */
    public float? RangeValue(string key) => key switch
    {
        GroupAggregates.SizeKey => Size,
        GroupAggregates.WealthMeanKey => WealthMean,
        GroupAggregates.FearMeanKey => FearMean,
        GroupAggregates.AngerMeanKey => AngerMean,
        GroupAggregates.MoralityMeanKey => MoralityMean,
        GroupAggregates.TensionMaxKey => TensionMax,
        _ => null
    };
}


/**
 * Where the storylet selector looks up the group of an NPC. One selector serves every cluster,
 * so groups are keyed by (cluster, group id).
 */
public interface IGroupView
{
    GroupAggregate? Get(int clusterIndex, int groupId);
}


public static class GroupAggregates
{
    public const string Prefix = "group.";
    public const string SizeKey = "group.size";
    public const string WealthMeanKey = "group.wealth_mean";
    public const string FearMeanKey = "group.fear_mean";
    public const string AngerMeanKey = "group.anger_mean";
    public const string MoralityMeanKey = "group.morality_mean";
    public const string TensionMaxKey = "group.tension_max";
    public const string TypeKey = "group.type";
    public const string HasRivalKey = "group.has_rival";

    public static readonly IReadOnlyList<string> RangeKeys = new[]
    {
        SizeKey, WealthMeanKey, FearMeanKey, AngerMeanKey, MoralityMeanKey, TensionMaxKey
    };

    public static bool IsRangeKey(string key)
    {
        foreach (var k in RangeKeys)
            if (k == key) return true;
        return false;
    }


    /*
     * One running sum. The defaults and the arithmetic are GroupTypeRegistry's as they were
     * (float sums, divided at the end): classification must not move, or every bake does.
     */
    private struct Sum
    {
        public int Count, AuthorityCount, TraderCount;
        public float Wealth, Morality, Anger, Reputation, Fear;

        public void Add(NpcSchedule npc)
        {
            Wealth += npc.Properties.GetValueOrDefault("wealth", 0.5f);
            Morality += npc.Properties.GetValueOrDefault("morality", 0.7f);
            Anger += npc.Properties.GetValueOrDefault("anger", 0f);
            Reputation += npc.Properties.GetValueOrDefault("reputation", 0.5f);
            Fear += npc.Properties.GetValueOrDefault("fear", 0f);
            if (npc.Role == "authority") AuthorityCount++;
            if (npc.Role is "merchant" or "hustler") TraderCount++;
            Count++;
        }

        public GroupAggregate Finish(int clusterIndex, int groupId, string type)
        {
            var a = new GroupAggregate
            {
                ClusterIndex = clusterIndex, GroupId = groupId, Type = type, Size = Count
            };
            if (Count > 0)
            {
                a.WealthMean = Wealth / Count;
                a.MoralityMean = Morality / Count;
                a.AngerMean = Anger / Count;
                a.ReputationMean = Reputation / Count;
                a.FearMean = Fear / Count;
                a.AuthorityRatio = (float)AuthorityCount / Count;
                a.TraderRatio = (float)TraderCount / Count;
            }
            return a;
        }
    }


    /**
     * The aggregate of a roster, members in the order given; members not in
     * <paramref name="npcs"/> are skipped. What GroupTypeRegistry classifies from.
     */
    public static GroupAggregate Of(IEnumerable<int> memberIds, IReadOnlyDictionary<int, NpcSchedule> npcs)
    {
        var sum = new Sum();
        foreach (int id in memberIds)
        {
            if (npcs.TryGetValue(id, out var npc)) sum.Add(npc);
        }
        return sum.Finish(-1, -1, null);
    }


    /**
     * The aggregates of every group the given NPCs belong to, keyed by group id, grouped by
     * each NPC's own GroupId - so it needs neither group table and serves the DES (detected and
     * verb-formed groups) and live alike. <paramref name="typeOf"/> names a group's type.
     */
    public static Dictionary<int, GroupAggregate> Compute(
        int clusterIndex, IEnumerable<NpcSchedule> npcs, Func<int, string> typeOf,
        Func<int, int>? hangoutOf = null, GroupRelations? relations = null, DateTime now = default)
    {
        var sums = new Dictionary<int, Sum>();
        foreach (var npc in npcs)
        {
            if (npc == null || npc.GroupId < 0) continue;
            var sum = sums.GetValueOrDefault(npc.GroupId);
            sum.Add(npc);
            sums[npc.GroupId] = sum;
        }

        var result = new Dictionary<int, GroupAggregate>(sums.Count);
        foreach (var (groupId, sum) in sums)
        {
            var a = sum.Finish(clusterIndex, groupId, typeOf?.Invoke(groupId));
            a.HangoutLocationId = hangoutOf?.Invoke(groupId) ?? -1;
            a.TensionMax = relations?.TensionMax(groupId, now) ?? 0f;
            a.TopRivalId = a.HasRival ? relations!.TopRival(groupId, now) : -1;
            result[groupId] = a;
        }
        return result;
    }


    /**
     * A group's hangout: the venue most of its members name first among their social venues,
     * ties to the lower venue id; -1 when no member has one. Deterministic, draws nothing, and
     * by construction a real venue. One rule for both drivers (TALE S4-b; it was live-only).
     */
    public static int ModalHangout(IEnumerable<int> memberIds, Func<int, NpcSchedule?> lookup)
    {
        var counts = new Dictionary<int, int>();
        foreach (int memberId in memberIds)
        {
            var member = lookup(memberId);
            if (member?.SocialVenueIds == null || member.SocialVenueIds.Count == 0) continue;
            int venue = member.SocialVenueIds[0];
            counts[venue] = counts.GetValueOrDefault(venue) + 1;
        }

        int best = -1, bestCount = 0;
        foreach (var (venue, count) in counts)
        {
            if (count > bestCount || (count == bestCount && venue < best))
            {
                best = venue;
                bestCount = count;
            }
        }
        return best;
    }
}


/**
 * The aggregates of every cluster, replaced a cluster at a time. A reader sees either the old or
 * the new table of a cluster, never a half-built one, so it needs no lock.
 */
public sealed class GroupAggregateTable : IGroupView
{
    private readonly ConcurrentDictionary<int, IReadOnlyDictionary<int, GroupAggregate>> _byCluster = new();

    public GroupAggregate? Get(int clusterIndex, int groupId) =>
        _byCluster.TryGetValue(clusterIndex, out var groups) && groups.TryGetValue(groupId, out var a) ? a : null;

    public void SetCluster(int clusterIndex, IReadOnlyDictionary<int, GroupAggregate> groups) =>
        _byCluster[clusterIndex] = groups;

    public void RemoveCluster(int clusterIndex) => _byCluster.TryRemove(clusterIndex, out _);

    public IReadOnlyDictionary<int, GroupAggregate> GetCluster(int clusterIndex) =>
        _byCluster.TryGetValue(clusterIndex, out var groups) ? groups : new Dictionary<int, GroupAggregate>();
}
