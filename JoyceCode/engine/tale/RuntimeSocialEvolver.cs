using System;
using System.Collections.Generic;
using System.Linq;
using static engine.Logger;

namespace engine.tale;

/// <summary>
/// Runtime social evolution (TALE-SOCIAL Phase E3). Two responsibilities,
/// both driven by TaleModule's periodic social tick:
///
/// 1. TickEncounters — co-located NPCs probabilistically encounter each
///    other (same probability model as the bake's EncounterResolver:
///    P = 1 - (1 - p_loc)^(window / 15min)), and each encounter applies a
///    bidirectional trust delta through the InteractionTypeRegistry. This is
///    what the live game was missing entirely: before Phase E, trust was a
///    frozen bake-time snapshot.
///
/// 2. Redetect — re-runs CommunityDetector over the evolved trust graph and
///    reconciles the result with the cluster's existing group table:
///    communities overlapping an existing group's membership by half or more
///    keep that group's identity (id + name); genuinely new communities get
///    fresh ids from ClusterSocialState.NextGroupId; dissolved groups are
///    dropped (authored groups excepted — they only ever grow).
///
/// Determinism: encounter RNG is seeded from (clusterIndex, game day, tick
/// index) with a fixed integer mix — NOT HashCode.Combine, which is
/// per-process randomized. It never touches TaleManager's storylet RNG, so
/// schedule sequences stay reproducible.
///
/// Threading: all methods mutate NpcSchedule.Trust/GroupId and the group
/// table, so callers keep them on the logical-frame thread. Clusters
/// mid-populate are naturally excluded because TaleManager only marks a
/// cluster populated at the very end of PopulateCluster.
/// </summary>
public class RuntimeSocialEvolver
{
    private static readonly engine.Dc _dc = engine.Dc.TaleSocial;

    // Same constants as EncounterResolver (bake).
    public float P_Venue = 0.07f;
    public float P_Workplace = 0.04f;
    public float P_Street = 0.015f;
    public float TimeQuantumMinutes = 15f;

    /// <summary>Cap on sampled pairs per location per tick.</summary>
    public int MaxPairsPerLocation = 12;

    /// <summary>Longest co-presence window credited to one tick, so a long
    /// gap (e.g. cluster just repopulated) doesn't yield a guaranteed
    /// encounter for every pair.</summary>
    public float MaxWindowMinutes = 60f;

    public CommunityDetector Detector = new();


    public sealed class TickStats
    {
        public int NpcsPresent;
        public int LocationsWithCompany;
        public int PairsSampled;
        public int Encounters;
    }


    public sealed class RedetectStats
    {
        public int Communities;
        public int KeptIdentity;
        public int Created;
        public int Dissolved;
    }


    /// <summary>Per-cluster transient tick bookkeeping (dedup, cadence).
    /// Deliberately not part of ClusterSocialState: it is tick machinery,
    /// not social data, and need not survive anything.</summary>
    private class ClusterTickState
    {
        public HashSet<long> DailyDedup = new();
        public DateTime DedupDate = DateTime.MinValue;
        public DateTime LastTickTime = DateTime.MinValue;
        public int TickIndex;
    }

    private readonly Dictionary<int, ClusterTickState> _tickStates = new();


    /// <summary>
    /// Run one encounter tick for a cluster. Buckets the cluster's NPCs by
    /// current location (transit excluded), samples co-located pairs, and
    /// applies trust deltas for the pairs that "meet".
    /// </summary>
    public TickStats TickEncounters(
        int clusterIndex,
        IReadOnlyList<NpcSchedule> npcs,
        SpatialModel spatial,
        DateTime gameNow,
        Action<NpcSchedule, NpcSchedule, DateTime, GroupRelationRules.EncounterContext> onEncounter = null)
    {
        var stats = new TickStats();
        var st = _getTickState(clusterIndex);

        // Day rollover clears the pair dedup, mirroring the bake's
        // ClearDailyDedup at day boundaries.
        if (gameNow.Date != st.DedupDate)
        {
            st.DailyDedup.Clear();
            st.DedupDate = gameNow.Date;
        }

        float windowMinutes = st.LastTickTime == DateTime.MinValue
            ? 0f
            : Math.Clamp((float)(gameNow - st.LastTickTime).TotalMinutes, 0f, MaxWindowMinutes);
        st.LastTickTime = gameNow;
        st.TickIndex++;
        if (windowMinutes <= 0f) return stats;

        // Deterministic per-(cluster, day, tick) seed with a fixed mix —
        // HashCode.Combine is per-process randomized and would break
        // reproducibility.
        int day = (int)(gameNow.Date - new DateTime(2000, 1, 1)).TotalDays;
        int seed = unchecked(clusterIndex * 73856093 ^ day * 19349663 ^ st.TickIndex * 83492791);
        var rng = new Random(seed);

        // Bucket by current location; skip NPCs mid-transit.
        var byLocation = new Dictionary<int, List<NpcSchedule>>();
        foreach (var npc in npcs)
        {
            if (npc.IsInTransit && gameNow < npc.TransitEnd) continue;
            if (npc.CurrentLocationId < 0) continue;
            if (!byLocation.TryGetValue(npc.CurrentLocationId, out var list))
            {
                list = new List<NpcSchedule>();
                byLocation[npc.CurrentLocationId] = list;
            }
            list.Add(npc);
            stats.NpcsPresent++;
        }

        // Deterministic location order.
        var locationIds = byLocation.Keys.ToList();
        locationIds.Sort();

        foreach (int locId in locationIds)
        {
            var present = byLocation[locId];
            if (present.Count < 2) continue;

            string locType = spatial?.GetLocation(locId)?.Type ?? "street_segment";
            // Homes are private space — no random encounters there.
            if (locType == "home") continue;
            float pBase = locType switch
            {
                "social_venue" => P_Venue,
                "workplace" or "office" or "warehouse" or "shop" => P_Workplace,
                _ => P_Street
            };
            stats.LocationsWithCompany++;

            present.Sort((a, b) => a.NpcId.CompareTo(b.NpcId));
            float p = 1f - MathF.Pow(1f - pBase, windowMinutes / TimeQuantumMinutes);

            int allPairs = present.Count * (present.Count - 1) / 2;
            if (allPairs <= MaxPairsPerLocation)
            {
                for (int i = 0; i < present.Count; i++)
                {
                    for (int j = i + 1; j < present.Count; j++)
                    {
                        stats.PairsSampled++;
                        _tryEncounter(present[i], present[j], locId, p, rng, st, stats, gameNow, onEncounter);
                    }
                }
            }
            else
            {
                // Sample random pairs up to the cap (deterministic via rng).
                for (int k = 0; k < MaxPairsPerLocation; k++)
                {
                    int i = rng.Next(present.Count);
                    int j = rng.Next(present.Count);
                    if (i == j) continue;
                    stats.PairsSampled++;
                    _tryEncounter(present[i], present[j], locId, p, rng, st, stats, gameNow, onEncounter);
                }
            }
        }

        return stats;
    }


    private void _tryEncounter(NpcSchedule a, NpcSchedule b, int locationId, float p, Random rng,
        ClusterTickState st, TickStats stats, DateTime gameNow,
        Action<NpcSchedule, NpcSchedule, DateTime, GroupRelationRules.EncounterContext> onEncounter)
    {
        long pairKey = RelationshipTracker.PairKey(a.NpcId, b.NpcId);
        if (st.DailyDedup.Contains(pairKey)) return;
        if (rng.NextDouble() >= p) return;

        st.DailyDedup.Add(pairKey);
        stats.Encounters++;

        // Mutual trust before the encounter steers the interaction type.
        float trustAtoB = a.Trust != null && a.Trust.TryGetValue(b.NpcId, out float t1) ? t1 : 0f;
        float trustBtoA = b.Trust != null && b.Trust.TryGetValue(a.NpcId, out float t2) ? t2 : 0f;
        float avgTrust = (trustAtoB + trustBtoA) / 2f;

        string type;
        float delta;
        try
        {
            var registry = I.Get<InteractionTypeRegistry>();
            type = registry.EvaluateConditions(a, b, avgTrust, rng) ?? "greet";
            delta = registry.GetTrustDelta(type);
        }
        catch
        {
            // Registry unavailable (bare unit tests): neutral greeting.
            type = "greet";
            delta = 0.04f;
        }

        a.Trust ??= new Dictionary<int, float>();
        b.Trust ??= new Dictionary<int, float>();
        a.Trust[b.NpcId] = Math.Clamp(trustAtoB + delta, 0f, 1f);
        b.Trust[a.NpcId] = Math.Clamp(trustBtoA + delta, 0f, 1f);

        // KAR-595: one more meeting, group detection's tie-break (the DES counts the same).
        a.Meetings ??= new Dictionary<int, int>();
        b.Meetings ??= new Dictionary<int, int>();
        a.Meetings[b.NpcId] = a.Meetings.GetValueOrDefault(b.NpcId) + 1;
        b.Meetings[a.NpcId] = b.Meetings.GetValueOrDefault(a.NpcId) + 1;

        // Parity with DES ProcessEncounter: remember the partner for
        // conditional postconditions.
        a.LastEncounterPartnerId = b.NpcId;
        b.LastEncounterPartnerId = a.NpcId;

        Trace(_dc, $"Encounter: npc {a.NpcId} × npc {b.NpcId} [{type}] trust {avgTrust:F2} → " +
              $"{(a.Trust[b.NpcId] + b.Trust[a.NpcId]) / 2f:F2}");

        // S2b-c (KAR-488): what else the meeting means - claims, escalation, interrupts -
        // by the shared rules, after the trust change, as in the DES's ProcessEncounter.
        // S4-b: where and what, so the rules can change how the two groups regard each other.
        onEncounter?.Invoke(a, b, gameNow, new GroupRelationRules.EncounterContext(locationId, type, delta));
    }


    /// <summary>
    /// Re-run community detection over the evolved trust graph and reconcile
    /// with the existing group table. Mutates npc.GroupId and
    /// social.Groups; returns stats for the caller's trace line.
    /// </summary>
    public RedetectStats Redetect(
        int clusterIndex,
        ClusterSocialState social,
        IReadOnlyDictionary<int, NpcSchedule> npcs,
        Func<int, int, string, string> nameProvider)
    {
        if (npcs.Count == 0) return new RedetectStats();
        return Reconcile(clusterIndex, social, Detector.DetectFromSchedules(npcs, MeetingsOf(npcs)), npcs, nameProvider);
    }


    /**
     * KAR-595: how often two NPCs met, from their Meetings (the larger of the two counts: they
     * agree unless one side's snapshot is older), for detection's tie-break.
     */
    public static Func<int, int, int> MeetingsOf(IReadOnlyDictionary<int, NpcSchedule> npcs) => (a, b) =>
    {
        int ab = npcs.TryGetValue(a, out var na) && na.Meetings != null ? na.Meetings.GetValueOrDefault(b) : 0;
        int ba = npcs.TryGetValue(b, out var nb) && nb.Meetings != null ? nb.Meetings.GetValueOrDefault(a) : 0;
        return Math.Max(ab, ba);
    };


    /// <summary>
    /// Reconcile a fresh detection with the cluster's group table: each community continues the
    /// group it most overlaps (GroupMatching), keeping its id, name, hangout and relations;
    /// authored groups survive with the members no community claimed; the rest dissolve, and
    /// their relations with them (S4-b). Rewrites npc.GroupId to the table's ids. Shared by the
    /// live re-detection and, since TALE S4-b, the DES's detection, so group ids are stable in
    /// both.
    /// </summary>
    public static RedetectStats Reconcile(
        int clusterIndex,
        ClusterSocialState social,
        GroupDetectionResult detection,
        IReadOnlyDictionary<int, NpcSchedule> npcs,
        Func<int, int, string, string> nameProvider,
        GroupTypeRegistry? types = null)
    {
        var stats = new RedetectStats();
        stats.Communities = detection.TotalGroups;

        var newTable = new Dictionary<int, RuntimeGroup>();

        // Find the existing group each community most plausibly continues
        // (GroupMatching: best member intersection, claimed at most once, the
        // overlap covering at least half of the existing group's roster).
        var continues = GroupMatching.Match(
            detection.Groups.Select(c => (IReadOnlyCollection<int>)c.MemberIds).ToList(),
            social.Groups.Values.Select(g => (g.GroupId, (IReadOnlyCollection<int>)g.MemberIds)));

        for (int i = 0; i < detection.Groups.Count; i++)
        {
            var community = detection.Groups[i];
            RuntimeGroup group;
            if (continues[i] != -1)
            {
                group = social.Groups[continues[i]];
                group.Type = _typeOfKept(community, group.Type, npcs, types);
                group.MemberIds = new List<int>(community.MemberIds);
                stats.KeptIdentity++;
            }
            else
            {
                int id = social.NextGroupId++;
                group = new RuntimeGroup
                {
                    GroupId = id,
                    Type = community.Type,
                    Name = nameProvider?.Invoke(clusterIndex, id, community.Type) ?? "",
                    MemberIds = new List<int>(community.MemberIds)
                };
                stats.Created++;
            }
            newTable[group.GroupId] = group;

            // The detector assigned its own internal ids; overwrite with the
            // reconciled table id.
            foreach (int memberId in group.MemberIds)
            {
                if (npcs.TryGetValue(memberId, out var npc))
                    npc.GroupId = group.GroupId;
            }
        }

        // Authored (storylet-formed) groups survive detection even when the
        // trust graph doesn't reproduce them; members not claimed by a
        // detected community stay in their authored group. A member a
        // community claimed has left it (KAR-466): the roster keeps only the
        // members whose GroupId is still this group, and like a storylet
        // leave (GroupActions) a group of fewer than two dissolves.
        foreach (var existing in social.Groups.Values)
        {
            if (newTable.ContainsKey(existing.GroupId)) continue;
            if (!existing.Authored)
            {
                stats.Dissolved++;
                continue;
            }

            var kept = new List<int>();
            foreach (int memberId in existing.MemberIds)
            {
                if (!npcs.TryGetValue(memberId, out var npc))
                {
                    kept.Add(memberId);
                    continue;
                }
                if (npc.GroupId == -1) npc.GroupId = existing.GroupId;
                if (npc.GroupId == existing.GroupId) kept.Add(memberId);
            }

            if (kept.Count < 2)
            {
                foreach (int memberId in kept)
                {
                    if (npcs.TryGetValue(memberId, out var npc)) npc.GroupId = -1;
                }
                stats.Dissolved++;
                continue;
            }

            existing.MemberIds = kept;
            newTable[existing.GroupId] = existing;
        }

        social.Groups = newTable;
        social.Relations.Prune(newTable.Keys);
        return stats;
    }


    /**
     * KAR-595: the type of a group a community continues. The detector classified the community
     * as new; the same group keeps its type while its members stay within the type's limits
     * loosened by GroupTypeRegistry.TypeHysteresis. <paramref name="types"/> null: the
     * registered one. Without a registry, or one that does not know the old type (bare unit
     * tests): the detector's type.
     */
    private static string _typeOfKept(DetectedGroup community, string previousType,
        IReadOnlyDictionary<int, NpcSchedule> npcs, GroupTypeRegistry? types)
    {
        if (string.IsNullOrEmpty(previousType) || previousType == community.Type) return community.Type;
        if (types == null)
        {
            try { types = I.Get<GroupTypeRegistry>(); }
            catch { /* Registry not available (bare unit tests). */ }
        }
        if (types == null || !types.Has(previousType)) return community.Type;
        return types.ClassifyGroup(community.MemberIds, npcs, previousType);
    }


    private ClusterTickState _getTickState(int clusterIndex)
    {
        if (!_tickStates.TryGetValue(clusterIndex, out var st))
        {
            st = new ClusterTickState();
            _tickStates[clusterIndex] = st;
        }
        return st;
    }
}
