using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace engine.tale;

/**
 * Tension and affinity between the groups of one cluster (TALE S4-b). Both grow when members of
 * two groups meet on contested ground (either group's hangout) - tension from hostile
 * encounters, affinity from friendly ones - and both decay toward zero with game time, a
 * half-life of <see cref="HalfLifeDays"/>. Decay is computed from the time since the last
 * change, not by a tick, so the DES and the live game decay the same way without a daily hook.
 *
 * Keyed by the unordered pair of group ids. Saved with the cluster's social state.
 */
public sealed class GroupRelations
{
    public const float HalfLifeDays = 7f;
    public const float AlliedAffinity = 0.5f;
    public const float AlliedMaxTension = 0.2f;

    public sealed class Relation
    {
        public float Tension;
        public float Affinity;
        /** Game time of the values above; reading later decays them. */
        public DateTime Since;
    }

    private readonly Dictionary<(int Lo, int Hi), Relation> _pairs = new();

    public int Count => _pairs.Count;


    private static (int, int) _key(int a, int b) => a < b ? (a, b) : (b, a);


    public static float Decayed(float value, DateTime since, DateTime now)
    {
        if (value <= 0f || now <= since) return value;
        double days = (now - since).TotalDays;
        return (float)(value * Math.Pow(0.5, days / HalfLifeDays));
    }


    /** Tension and affinity of a pair at <paramref name="now"/>; zeros for a pair never met. */
    public (float Tension, float Affinity) Get(int groupA, int groupB, DateTime now)
    {
        if (groupA == groupB || !_pairs.TryGetValue(_key(groupA, groupB), out var r)) return (0f, 0f);
        return (Decayed(r.Tension, r.Since, now), Decayed(r.Affinity, r.Since, now));
    }


    /** Add to a pair's tension and affinity (after decaying them to <paramref name="now"/>), clamped to 0..1. */
    public void Grow(int groupA, int groupB, float tension, float affinity, DateTime now)
    {
        if (groupA == groupB || groupA < 0 || groupB < 0) return;
        var key = _key(groupA, groupB);
        if (!_pairs.TryGetValue(key, out var r))
        {
            r = new Relation { Since = now };
            _pairs[key] = r;
        }
        DateTime at = now > r.Since ? now : r.Since;
        r.Tension = Math.Clamp(Decayed(r.Tension, r.Since, at) + tension, 0f, 1f);
        r.Affinity = Math.Clamp(Decayed(r.Affinity, r.Since, at) + affinity, 0f, 1f);
        r.Since = at;
    }


    /** The group's highest tension with any other group at <paramref name="now"/>. */
    public float TensionMax(int groupId, DateTime now)
    {
        float max = 0f;
        foreach (var (key, r) in _pairs)
        {
            if (key.Lo != groupId && key.Hi != groupId) continue;
            float t = Decayed(r.Tension, r.Since, now);
            if (t > max) max = t;
        }
        return max;
    }


    /** The group with the highest tension toward <paramref name="groupId"/> (ties: lower id), or -1. */
    public int TopRival(int groupId, DateTime now)
    {
        int best = -1;
        float bestTension = 0f;
        foreach (var (key, r) in _pairs)
        {
            if (key.Lo != groupId && key.Hi != groupId) continue;
            int other = key.Lo == groupId ? key.Hi : key.Lo;
            float t = Decayed(r.Tension, r.Since, now);
            if (t > bestTension || (t == bestTension && t > 0f && other < best))
            {
                best = other;
                bestTension = t;
            }
        }
        return best;
    }


    /** Drop every pair with a group not in <paramref name="liveGroups"/> (a dissolved group's relations go with it). */
    public int Prune(ICollection<int> liveGroups)
    {
        var gone = new List<(int, int)>();
        foreach (var key in _pairs.Keys)
        {
            if (!liveGroups.Contains(key.Lo) || !liveGroups.Contains(key.Hi)) gone.Add(key);
        }
        foreach (var key in gone) _pairs.Remove(key);
        return gone.Count;
    }


    /** The pairs, in key order (deterministic), for metrics, the debug panel and saving. */
    public List<(int GroupA, int GroupB, Relation Relation)> Pairs()
    {
        var list = new List<(int, int, Relation)>(_pairs.Count);
        foreach (var (key, r) in _pairs) list.Add((key.Lo, key.Hi, r));
        list.Sort((x, y) => x.Item1 != y.Item1 ? x.Item1.CompareTo(y.Item1) : x.Item2.CompareTo(y.Item2));
        return list;
    }


    public JsonArray ToJson()
    {
        var arr = new JsonArray();
        foreach (var (a, b, r) in Pairs())
        {
            arr.Add(new JsonObject
            {
                ["a"] = a, ["b"] = b, ["tension"] = r.Tension, ["affinity"] = r.Affinity,
                ["since"] = r.Since.ToString("o", CultureInfo.InvariantCulture)
            });
        }
        return arr;
    }


    public static GroupRelations FromJson(JsonNode? node)
    {
        var rel = new GroupRelations();
        if (node is not JsonArray arr) return rel;
        foreach (var item in arr)
        {
            if (item is not JsonObject o) continue;
            int a = o["a"]?.GetValue<int>() ?? -1;
            int b = o["b"]?.GetValue<int>() ?? -1;
            if (a < 0 || b < 0 || a == b) continue;
            DateTime since = DateTime.TryParse(o["since"]?.GetValue<string>(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var t) ? t : default;
            rel._pairs[_key(a, b)] = new Relation
            {
                Tension = o["tension"]?.GetValue<float>() ?? 0f,
                Affinity = o["affinity"]?.GetValue<float>() ?? 0f,
                Since = since
            };
        }
        return rel;
    }
}


/**
 * How an encounter between members of two different groups changes their relation (TALE S4-b),
 * shared by the DES and the live game through TaleSocialRules. Contested ground is either
 * group's hangout; elsewhere nothing changes. A hostile encounter (negative trust delta) raises
 * tension by |delta| times the type pair's factor; a friendly one raises affinity by delta.
 */
public static class GroupRelationRules
{
    /** Where an encounter happened and what it was; null when the caller has neither. */
    public readonly record struct EncounterContext(int LocationId, string InteractionType, float TrustDelta);

    /**
     * The registered GroupTypeRegistry's factors, or null (factor 1) where none is registered -
     * bare unit tests. The bake registers its mirror of the shipped types.
     */
    public static Func<string, string, float>? RegistryTensionFactor()
    {
        try
        {
            var registry = I.Get<GroupTypeRegistry>();
            return registry == null ? null : registry.TensionFactor;
        }
        catch (Exception)
        {
            return null;
        }
    }


    /** Friendly encounters raise affinity by their trust delta times this. */
    public const float AffinityScale = 0.25f;


    public static void Apply(GroupRelations relations, GroupAggregate groupA, GroupAggregate groupB,
        in EncounterContext ctx, Func<string, string, float> tensionFactor, DateTime now)
    {
        if (relations == null || groupA == null || groupB == null) return;
        if (groupA.GroupId == groupB.GroupId) return;
        if (ctx.LocationId < 0) return;
        bool contested = ctx.LocationId == groupA.HangoutLocationId || ctx.LocationId == groupB.HangoutLocationId;
        if (!contested) return;

        if (ctx.TrustDelta < 0f)
        {
            float factor = tensionFactor?.Invoke(groupA.Type, groupB.Type) ?? 1f;
            relations.Grow(groupA.GroupId, groupB.GroupId, -ctx.TrustDelta * factor, 0f, now);
        }
        else if (ctx.TrustDelta > 0f)
        {
            // Friendly meetings are far more common than hostile ones; at the full delta
            // affinity saturated at 1.0 between groups (S4-c measurement).
            relations.Grow(groupA.GroupId, groupB.GroupId, 0f, ctx.TrustDelta * AffinityScale, now);
        }
    }
}
