using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using engine.joyce;
using engine.world;
using static engine.Logger;

namespace engine.tale;

/// <summary>
/// Runtime TALE manager. Cluster-aware registry of NpcSchedules.
/// Manages Tier 3 background population with seed-based regeneration
/// and deviation-only persistence.
/// </summary>
public class TaleManager
{
    private static readonly engine.Dc _dc = engine.Dc.TaleManager;

    private StoryletLibrary _library;
    private StoryletSelector _selector;
    /*
     * Spawn workers call AdvanceNpc and the queries below from pool threads
     * while the logical thread populates, registers and ticks, so every
     * collection here is concurrent. Sets are ConcurrentDictionary<int, byte>.
     * This guards the collections, not a single schedule: two threads
     * advancing the SAME NPC at once is still a caller error.
     */
    private readonly ConcurrentDictionary<int, SpatialModel> _spatialModels = new();

    /// <summary>
    /// All schedules by NpcId. Includes both generated (primary) and deviated NPCs.
    /// </summary>
    private readonly ConcurrentDictionary<int, NpcSchedule> _schedules = new();

    /// <summary>
    /// The NpcIds of each cluster's schedules, ascending (S0 W5), so the
    /// background tick and the per-cluster queries need not scan every
    /// schedule. Copy-on-write: a published array is never modified.
    /// </summary>
    private readonly ConcurrentDictionary<int, int[]> _clusterNpcIds = new();

    /// <summary>
    /// Track which clusters are currently populated.
    /// </summary>
    private readonly ConcurrentDictionary<int, byte> _populatedClusters = new();

    /// <summary>
    /// Deviation skip masks per cluster: cluster index → set of NPC indices to skip on regeneration.
    /// Copy-on-write: a published set is never modified, so readers may hold it.
    /// </summary>
    private readonly ConcurrentDictionary<int, HashSet<int>> _deviationSkipMasks = new();

    /// <summary>
    /// NPC IDs that are currently materialized as Tier 2/1 ECS entities.
    /// </summary>
    private readonly ConcurrentDictionary<int, byte> _materializedNpcIds = new();

    /// <summary>
    /// NPC IDs that are currently in Tier 2 (noticed but dematerialized, map icon visible).
    /// These remain in _materializedNpcIds; strategy is frozen.
    /// </summary>
    private readonly ConcurrentDictionary<int, byte> _tier2NpcIds = new();

    /// <summary>
    /// Per-thread buffer for property deltas in ApplyPostconditions. It only
    /// feeds logging (the deltas are written to npc.Properties directly), and
    /// one buffer per thread keeps concurrent advances from clearing each other's.
    /// </summary>
    [ThreadStatic] private static ConcurrentDictionary<string, float> _deltasBuffer;

    private readonly TalePopulationGenerator _generator = new();

    /// <summary>
    /// Which loaded fragments keep each cluster populated (S0 W4). The spawn
    /// operator writes it, TaleModule depopulates what it reports as due.
    /// </summary>
    public TaleClusterResidency Residency { get; } = new();

    /// <summary>
    /// Per-cluster social state (group table + depopulation snapshots).
    /// Deliberately NOT cleared on DepopulateCluster — the snapshots carry
    /// evolved trust/groups across populate cycles within a session.
    /// Guarded by _loSocial: AdvanceNpc runs concurrently during spawn
    /// catch-up and later phases mutate the table there.
    /// </summary>
    private readonly Dictionary<int, ClusterSocialState> _socialStates = new();

    /* TALE S4-a: what the group.* preconditions read, per cluster. */
    private readonly GroupAggregateTable _groupAggregates = new();
    public IGroupView GroupView => _groupAggregates;
    private readonly object _loSocial = new();


    /*
     * TALE S2b-b (KAR-487): what a populated cluster needs to run requests, claims and
     * interrupts live - its request pool, its arrival encounter model and the shared rules
     * over them. Created when the cluster is populated, dropped when it is depopulated, never
     * saved: requests live minutes.
     *
     * Lock is taken around every use; _advanceNpc runs on spawn workers and on the logical
     * thread. Lock order: Lock first, then _loSocial - never the other way round. _loSocial
     * guards every ArcStack write, the partner's included.
     */
    private sealed class LiveSocial
    {
        public readonly object Lock = new();
        public readonly InteractionPool Pool = new();
        /* Like RuntimeSocialEvolver.MaxPairsPerLocation: a crowded place does not roll against everyone. */
        public readonly EncounterResolver Encounters = new() { MaxCandidatesPerCheck = 12 };
        public TaleSocialRules Rules;
        public DateTime ResolvedDay = DateTime.MinValue;

        /* S2 (KAR-499): close ties hear once per game hour; each pair once per game day. */
        public long NetworkHour = -1;
        public int NetworkCursor = int.MaxValue;
        public DateTime ToldDay = DateTime.MinValue;
        public readonly HashSet<long> ToldToday = new();
        public readonly Queue<(NpcSchedule A, NpcSchedule B, DateTime Time, GroupRelationRules.EncounterContext? Context)> PendingEncounters = new();
    }

    private readonly ConcurrentDictionary<int, LiveSocial> _liveSocial = new();

    /**
     * S2b-d: set when an interrupt is set on an NPC, with its id. The game layer
     * (TaleSpawnOperator) tells the NPC's entity, if it has one; a Tier-3 NPC needs nothing,
     * the background tick steps it. Called under TALE's locks, from spawn workers or the
     * logical thread: a handler only hands off.
     */
    public Action<int> OnInterruptSet;

    /**
     * KAR-525: an NPC was held for the player; the game takes its entity out of the world (the
     * spawn operator dematerialises it on the logical thread). Called with the NPC id.
     */
    public Action<int> OnHold;

    /**
     * KAR-531: observers of holds and releases (test scripts see them as events). Separate from
     * OnHold, which the spawn operator owns.
     */
    public event Action<int> NpcHeld;
    public event Action<int> NpcReleased;

    /* KAR-525: the NPCs the player has with them, by id - independent of whether the schedule
       is registered yet (a quest restored from a save holds before TALE registers). */
    private readonly ConcurrentDictionary<int, byte> _heldByPlayer = new();

    /* KAR-611: the NPCs killed in this game, by id - independent of whether the schedule is
       registered yet, as _heldByPlayer. */
    private readonly ConcurrentDictionary<int, byte> _dead = new();

    /** KAR-611: not in the world - held by the player, or dead. */
    private bool _outOfWorld(int npcId) => _heldByPlayer.ContainsKey(npcId) || _dead.ContainsKey(npcId);

    /**
     * KAR-611: a dead NPC's body has lain long enough; the game takes its entity out of the world
     * (the spawn operator dematerialises it on the logical thread). Called with the NPC id.
     */
    public Action<int> OnRemoveDead;

    /** KAR-611: observers of a kill (test scripts see it as an event): the NPC id and the cause. */
    public event Action<int, string> NpcKilled;


    /** Off: _advanceNpc runs no live social rules (routine selection only), for baseline measurements. */
    internal bool LiveSocialRules = true;

    private TaleSocialRules _orphanRules;


    /** The cluster's live request pool, for tests and the debug panel; null when not populated. */
    internal InteractionPool GetRequestPool(int clusterIndex) =>
        _liveSocial.TryGetValue(clusterIndex, out var live) ? live.Pool : null;

    /**
     * S2b-e: the cluster's requests that have not timed out, claimed or not, oldest first,
     * copied under the pool's lock for the TALE panel. Empty when the cluster has no live state.
     */
    public List<TaleDebugRequest> CopyOpenRequests(int clusterIndex, DateTime gameNow)
    {
        var list = new List<TaleDebugRequest>();
        if (!_liveSocial.TryGetValue(clusterIndex, out var live)) return list;
        lock (live.Lock)
        {
            foreach (var r in live.Pool.Requests.Values)
            {
                if (r.Timeout <= gameNow) continue;
                list.Add(new TaleDebugRequest(r.Id, r.Type, r.RequesterId, r.StoryletContext, r.LocationId,
                    r.Urgency, r.EmittedAt, r.Timeout, r.ClaimerId ?? -1));
            }
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
    }


    /**
     * TALE S3-a: run <paramref name="f"/> on the cluster's live request pool under its lock;
     * default when the cluster has no live state (not populated).
     */
    internal T InspectPool<T>(int clusterIndex, Func<InteractionPool, T> f)
    {
        if (!_liveSocial.TryGetValue(clusterIndex, out var live)) return default;
        lock (live.Lock) return f(live.Pool);
    }


    /** The cluster's live encounter model, for tests (they set its probabilities); null when not populated. */
    internal EncounterResolver GetLiveEncounters(int clusterIndex) =>
        _liveSocial.TryGetValue(clusterIndex, out var live) ? live.Encounters : null;

    /// <summary>
    /// What the scenario bake did to each cluster at its last populate (S0 W6).
    /// Guarded by _loSocial.
    /// </summary>
    private readonly Dictionary<int, SocialBakeInfo> _bakeInfo = new();

    /// <summary>
    /// Hook for game-layer group naming (flavor text is game content, not
    /// engine). Args: clusterIndex, groupId, groupType. Null → empty names.
    /// </summary>
    public Func<int, int, string, string> GroupNameProvider;


    /// <summary>
    /// The seed is unused since S0 W2: AdvanceNpc draws from per-(NPC, step)
    /// sources, so results don't depend on call order. Kept for callers.
    /// </summary>
    public void Initialize(StoryletLibrary library, int seed = 42)
    {
        _library = library;
        _selector = new StoryletSelector(library);
    }


    #region Cluster Lifecycle

    /// <summary>
    /// Populate a cluster: generate NPC schedules from seed, skipping deviated indices.
    /// Called on ClusterCompletedEvent. SpatialModel is used for location assignment.
    /// gameNow anchors the warmup at the live game clock so the resulting transit
    /// windows align with the time TaleSpawnOperator will materialize NPCs at.
    /// When null, falls back to a deterministic constant (engine-layer callers
    /// without a daynite clock, e.g. tests).
    /// </summary>
    public void PopulateCluster(ClusterDesc clusterDesc, SpatialModel spatialModel, DateTime? gameNow = null)
    {
        PopulateClusterWith(clusterDesc.Index, spatialModel, gameNow,
            skipMask => _generator.Generate(clusterDesc, spatialModel, skipMask));
    }


    /// <summary>
    /// PopulateCluster with the schedule generation passed in, so tests can
    /// populate without a generated ClusterDesc (S0 W4). <paramref name="generate"/>
    /// gets the cluster's skip mask (may be null) and returns the fresh
    /// schedules. <paramref name="applyScenario"/>, when given, replaces the
    /// scenario bake lookup and returns the groups it applied.
    /// </summary>
    internal void PopulateClusterWith(
        int clusterIndex, SpatialModel spatialModel, DateTime? gameNow,
        Func<HashSet<int>, List<NpcSchedule>> generate,
        Func<List<NpcSchedule>, IReadOnlyList<bake.ScenarioApplicator.AppliedGroup>> applyScenario = null)
    {
        if (_populatedClusters.ContainsKey(clusterIndex))
        {
            Trace(_dc, $"Cluster {clusterIndex} already populated, skipping.");
            return;
        }
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        if (spatialModel != null)
        {
            _spatialModels[clusterIndex] = spatialModel;
            if (spatialModel.Locations.Count == 0)
            {
                Warning(_dc, $"Cluster {clusterIndex} spatial model has ZERO locations! " +
                        $"({spatialModel.BuildingCount} buildings, {spatialModel.ShopCount} shops, " +
                        $"{spatialModel.StreetPointCount} street points). NPCs may spawn at Y=0.");
            }
            else
            {
                Trace(_dc, $"Cluster {clusterIndex} spatial model: " +
                      $"{spatialModel.Locations.Count} locations, {spatialModel.BuildingCount} buildings, " +
                      $"{spatialModel.ShopCount} shops, {spatialModel.StreetPointCount} street points.");
            }
        }
        else
        {
            Warning(_dc, $"Cluster {clusterIndex} has NO spatial model!");
        }

        _deviationSkipMasks.TryGetValue(clusterIndex, out var skipMask);
        var schedules = generate(skipMask);

        foreach (var schedule in schedules)
        {
            _schedules[schedule.NpcId] = schedule;
        }
        _rebuildClusterIndex(clusterIndex);

        // Warm up newly generated schedules so NPCs are mid-storylet when the player
        // first encounters them, instead of all parked at their home location. Anchor
        // the warmup at the live game clock when supplied so the resulting transit
        // windows align with the time TaleSpawnOperator and PositionAt will use moments
        // later. The ±45-minute per-NPC offset desynchronizes schedule positions; the
        // second pass re-aligns everyone so some transits straddle gameStartTime.
        DateTime gameStartTime = gameNow ?? new DateTime(2000, 1, 1, 0, 0, 0)
            .AddDays(1).AddHours(22).AddMinutes(46);

        // S0 W4: the warm-up fires no group verbs. They would run against the
        // group table before the snapshot overlay restores GroupId, and on a
        // first population a group formed here would keep _buildGroupTable
        // from seeding the bake's groups at all.

        foreach (var schedule in schedules)
        {
            // Deterministic per-NPC offset: seed RNG from NpcId
            var offsetRng = builtin.tools.RandomSource.Mixed(schedule.NpcId.ToString());
            int offsetMinutes = offsetRng.GetInt(91) - 45; // ±45 minutes: 0-90 becomes -45 to 45
            DateTime npcTime = gameStartTime.AddMinutes(offsetMinutes);

            _advanceNpc(schedule.NpcId, npcTime, applyGroupVerbs: false, runSocialRules: false);
            Trace(_dc, $"Warm-up step 1 of 2 for NPC {schedule.NpcId} at {npcTime:HH:mm} " +
                  $"(offset {offsetMinutes:+0;-0} min), now at location {schedule.CurrentLocationId}");
        }

        // Final advance to actual game start time so all transit phases align with spawn time
        foreach (var schedule in schedules)
        {
            _advanceNpc(schedule.NpcId, gameStartTime, applyGroupVerbs: false, runSocialRules: false);
        }

        // TALE-SOCIAL Phase D3: re-attach a baked scenario's groups, trust edges
        // and post-365-day property snapshot onto the real cluster NPCs. Runs
        // AFTER both warmup advance loops on purpose: the warmup desynchronizes
        // schedule positions but its property drift is then overwritten by the
        // scenario's settled state, so the cluster starts with realistic
        // post-simulation social structure but staggered storylet timing.
        // Skipped silently if no scenarios are configured (selector returns null).
        if (applyScenario != null)
        {
            _buildGroupTable(clusterIndex, applyScenario(schedules), gameStartTime);
        }
        else try
        {
            var selector = I.Get<engine.tale.bake.ScenarioSelector>();
            var library = I.Get<engine.tale.bake.ScenarioLibrary>();
            var applicator = I.Get<engine.tale.bake.ScenarioApplicator>();
            if (selector != null && library != null && applicator != null && schedules.Count > 0)
            {
                var bakeRequest = selector.Pick(schedules.Count, clusterIndex);
                if (bakeRequest != null)
                {
                    var scenario = library.GetOrLoad(bakeRequest);
                    if (scenario != null)
                    {
                        var stats = applicator.Apply(scenario, schedules);
                        _buildGroupTable(clusterIndex, stats.Groups, gameStartTime);
                        lock (_loSocial)
                        {
                            _bakeInfo[clusterIndex] = new SocialBakeInfo
                            {
                                Category = bakeRequest.CategoryName,
                                Index = bakeRequest.Index,
                                RealNpcCount = schedules.Count,
                                ScenarioNpcCount = scenario.NpcCount,
                                MatchedNpcCount = stats.MatchedNpcCount,
                                RelationshipsApplied = stats.RelationshipsApplied,
                                RelationshipsSkipped = stats.RelationshipsSkipped,
                                GroupsTouched = stats.GroupsTouched
                            };
                        }
                        Trace(_dc, $"Applied scenario {bakeRequest.CategoryName}/{bakeRequest.Index} " +
                              $"to cluster {clusterIndex}: matched {stats.MatchedNpcCount}/{schedules.Count} npcs " +
                              $"(unmatched scenario={stats.UnmatchedScenarioRanks}, real={stats.UnmatchedRealNpcs}), " +
                              $"applied {stats.RelationshipsApplied} trust edges (skipped {stats.RelationshipsSkipped}), " +
                              $"touched {stats.GroupsTouched} groups. " +
                              $"Per-role: {string.Join(", ", stats.MatchedByRole.Select(kv => $"{kv.Key}={kv.Value}"))}");
                    }
                    else
                    {
                        Trace(_dc, $"ScenarioLibrary returned null for {bakeRequest.CategoryName}/{bakeRequest.Index}; skipping scenario application.");
                    }
                }
                else
                {
                    Trace(_dc, $"No scenario available for cluster {clusterIndex} ({schedules.Count} npcs); skipping scenario application.");
                }
            }
        }
        catch (Exception ex)
        {
            Warning(_dc, $"Scenario application failed for cluster {clusterIndex}: {ex.Message}");
        }

        // Phase E2: overlay depopulation snapshots AFTER scenario application —
        // evolved social state from a previous visit trumps the static bake.
        lock (_loSocial)
        {
            if (_socialStates.TryGetValue(clusterIndex, out var social) && social.Snapshots.Count > 0)
            {
                int restored = 0;
                foreach (var schedule in schedules)
                {
                    if (social.RestoreNpc(schedule)) restored++;
                }
                Trace(engine.Dc.TaleSocial, $"Cluster {clusterIndex}: restored social snapshots " +
                      $"for {restored}/{schedules.Count} NPCs ({social.Groups.Count} groups in table).");
            }
        }

        // Diagnostic: show transit distribution and fragment distribution of generated NPCs
        var inTransit = new List<NpcSchedule>();
        var fragmentCounts = new Dictionary<string, int>();
        foreach (var schedule in schedules)
        {
            Vector3 pos = schedule.CurrentWorldPosition != Vector3.Zero
                ? schedule.CurrentWorldPosition : schedule.HomePosition;
            var frag = Fragment.PosToIndex3(pos);
            string key = $"({frag.I},{frag.K})";
            fragmentCounts[key] = fragmentCounts.GetValueOrDefault(key) + 1;

            if (schedule.IsInTransit)
                inTransit.Add(schedule);
        }
        string distrib = string.Join(", ", fragmentCounts.Select(kv => $"{kv.Key}={kv.Value}"));
        Trace(_dc, $"Populated cluster {clusterIndex} with {schedules.Count} NPCs " +
              $"in {stopwatch.ElapsedMilliseconds} ms. " +
              $"Total schedules now: {_schedules.Count}. Fragment distribution: {distrib}");
        Trace(_dc, $"{inTransit.Count}/{schedules.Count} NPCs in transit at spawn time ({gameStartTime:HH:mm})");

        // Show NPCs in transit for debugging
        if (inTransit.Count > 0)
        {
            Trace(_dc, $"NPCs in transit:");
            for (int i = 0; i < Math.Min(10, inTransit.Count); i++)
            {
                var s = inTransit[i];
                var fromLoc = spatialModel?.GetLocation(s.TransitFromLocationId);
                var toLoc = spatialModel?.GetLocation(s.TransitToLocationId);
                string fromName = fromLoc?.Type ?? "unknown";
                string toName = toLoc?.Type ?? "unknown";
                float travelMinutes = (float)(s.TransitEnd - s.TransitStart).TotalMinutes;
                Trace(_dc, $"  NPC {s.NpcId} ({s.Role}): {fromName} → {toName} " +
                      $"({travelMinutes:F1} min, {s.TransitStart:HH:mm}-{s.TransitEnd:HH:mm})");
            }
        }

        // Show first few NPCs for debugging
        for (int i = 0; i < Math.Min(3, schedules.Count); i++)
        {
            var s = schedules[i];
            Trace(_dc, $"  NPC[{i}] id={s.NpcId} role={s.Role} home={s.HomePosition} " +
                  $"worldPos={s.CurrentWorldPosition} homeLoc={s.HomeLocationId} inTransit={s.IsInTransit}");
        }

        // S2b-b: the live social state, after the warm-up, which emits no requests.
        var live = new LiveSocial();
        live.Rules = new TaleSocialRules(_library, _selector, live.Pool, new NullEventLogger(), metrics: null)
        {
            InterruptSet = npc => OnInterruptSet?.Invoke(npc.NpcId),
            Groups = _groupAggregates,
            NpcLookup = id => _schedules.GetValueOrDefault(id),
            RelationsOf = _relationsOf,
            TensionFactor = GroupRelationRules.RegistryTensionFactor(),
            // S5-a: only the live rules record whom the society presses (plan §3.1).
            Pressure = Pressure
        };
        _liveSocial[clusterIndex] = live;
        RefreshGroupAggregates(clusterIndex);

        /*
         * KAR-567 (S6-b): a city the player is away from decays when it comes back to life, before
         * its society resumes. A city repopulates when its fragments come in reach - often before
         * the player is inside its box, where the return is noticed (once a real second). Its first
         * gossip tick then told the NPCs' closest ties the old opinion, fresh, and the hearsay kept
         * the city Recognised after the decay (measured in tale-two-cities). The stamp restarts now,
         * so a later return decays only what remains: the factors compose, 0.5^(a/h) · 0.5^(b/h).
         */
        if (gameNow is { } populatedAt && GetPlayerLeftAt(clusterIndex) is { } leftAt
            && populatedAt - leftAt >= PlayerAway.AwayMin)
        {
            SetPlayerLeftAt(clusterIndex, populatedAt);
            DecayPlayerTrust(clusterIndex, populatedAt - leftAt, populatedAt);
        }

        _populatedClusters[clusterIndex] = 0;

        // S0 W9: what the player meets in this cluster.
        if (Is(engine.Dc.TaleMetrics))
        {
            Trace(engine.Dc.TaleMetrics, $"Cluster {clusterIndex} populated: " +
                  $"{ComputeSocialMetrics(clusterIndex).ToLogLine()}");
        }
    }


    /// <summary>
    /// Depopulate a cluster: remove the schedules that can be regenerated.
    /// An NPC known to the player (IsKnownToPlayer) is kept as the same object
    /// and put into the cluster's skip mask, so the next PopulateCluster does
    /// not generate the same NpcId over it. Every NPC's social state is
    /// snapshotted first and restored on return. Clears the materialised and
    /// Tier-2 flags of all of the cluster's NPCs and drops its spatial model.
    /// Called by TaleModule once no fragment of the cluster has been loaded for
    /// a grace period (S0 W4, TaleClusterResidency), so its entities are gone.
    /// </summary>
    public void DepopulateCluster(int clusterIndex)
    {
        if (!_populatedClusters.ContainsKey(clusterIndex))
            return;

        var toRemove = new List<int>();
        int kept = 0;
        foreach (var kvp in _schedules)
        {
            var schedule = kvp.Value;
            if (schedule.ClusterIndex != clusterIndex) continue;

            _materializedNpcIds.TryRemove(kvp.Key, out _);
            _tier2NpcIds.TryRemove(kvp.Key, out _);

            _checkPlayerFlag(schedule);
            if (schedule.IsKnownToPlayer || _outOfWorld(kvp.Key))
            {
                // Flagged NPCs normally are in the mask already; make sure.
                MarkPlayerContact(schedule);
                kept++;
            }
            else
            {
                toRemove.Add(kvp.Key);
            }
        }

        // Phase E2: snapshot the cluster's social state (groups, trust, social
        // props) before the schedules are thrown away, so the evolved fabric
        // survives the player leaving and returning. Deviated NPCs are
        // snapshotted too — RestoreNpc only touches regenerated schedules, and
        // a stale entry is overwritten on the next depopulate.
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social))
            {
                social = new ClusterSocialState { ClusterIndex = clusterIndex };
                _socialStates[clusterIndex] = social;
            }
            int snapshotted = 0;
            foreach (var kvp in _schedules)
            {
                if (kvp.Value.ClusterIndex == clusterIndex)
                {
                    social.SnapshotNpc(kvp.Value);
                    snapshotted++;
                }
            }
            Trace(engine.Dc.TaleSocial, $"Cluster {clusterIndex}: snapshotted social state " +
                  $"for {snapshotted} NPCs on depopulate.");
        }

        foreach (var npcId in toRemove)
        {
            _schedules.TryRemove(npcId, out _);
            _advanceBackoff.Remove(npcId);
        }
        _rebuildClusterIndex(clusterIndex);
        Trace(_dc, $"Depopulated cluster {clusterIndex}: removed {toRemove.Count} schedules, " +
              $"kept {kept} known to the player. Total schedules now: {_schedules.Count}.");

        _populatedClusters.TryRemove(clusterIndex, out _);
        _spatialModels.TryRemove(clusterIndex, out _);
        _liveSocial.TryRemove(clusterIndex, out _);
        _groupAggregates.RemoveCluster(clusterIndex);
    }


    /// <summary>
    /// Check if a cluster is currently populated.
    /// </summary>
    public bool IsClusterPopulated(int clusterIndex) => _populatedClusters.ContainsKey(clusterIndex);


    /// <summary>
    /// Currently populated cluster indices, sorted (Phase E3 social tick
    /// iterates these round-robin).
    /// </summary>
    public List<int> GetPopulatedClusters()
    {
        var list = _populatedClusters.Keys.ToList();
        list.Sort();
        return list;
    }


    /// <summary>
    /// All schedules belonging to a cluster.
    /// </summary>
    public List<NpcSchedule> GetNpcsInCluster(int clusterIndex)
    {
        var result = new List<NpcSchedule>();
        foreach (int npcId in GetNpcIdsInCluster(clusterIndex))
        {
            if (_schedules.TryGetValue(npcId, out var schedule))
                result.Add(schedule);
        }
        return result;
    }


    /// <summary>
    /// The NpcIds of a cluster's schedules, ascending. The array is a
    /// snapshot; do not modify it.
    /// </summary>
    public IReadOnlyList<int> GetNpcIdsInCluster(int clusterIndex)
    {
        var ids = _clusterNpcIds.TryGetValue(clusterIndex, out var all) ? all : Array.Empty<int>();
        if (_heldByPlayer.IsEmpty && _dead.IsEmpty) return ids;
        // KAR-525: a held NPC takes part in nothing - no tick, no encounter, no gossip. KAR-611: nor a dead one.
        return ids.Where(id => !_outOfWorld(id)).ToArray();
    }


    public bool IsHeldByPlayer(int npcId) => _heldByPlayer.ContainsKey(npcId);

    /** KAR-611: was this NPC killed? */
    public bool IsDead(int npcId) => _dead.ContainsKey(npcId);


    /// <summary>
    /// KAR-611: the NPC is killed - run over, or it lost a fight (owner: both kill). It is dead for
    /// good: never materialised again (GetNpcsInFragment), out of every tick, encounter and gossip
    /// (GetNpcIdsInCluster), out of its group, and saved (marked deviated, so the cluster never
    /// regenerates it from the seed). Its entity, if it has one, lies dead until the game calls
    /// RemoveDeadFromWorld. The id is recorded even when no schedule is registered yet. False when it
    /// was dead already.
    /// </summary>
    public bool Kill(int npcId, string cause)
    {
        if (!_dead.TryAdd(npcId, 0)) return false;
        if (_schedules.TryGetValue(npcId, out var npc))
        {
            npc.IsDead = true;
            npc.IsInTransit = false;
            MarkPlayerContact(npc);
            lock (_loSocial)
            {
                if (npc.GroupId >= 0 && _socialStates.TryGetValue(npc.ClusterIndex, out var social)
                    && social.Groups.TryGetValue(npc.GroupId, out var group))
                {
                    group.MemberIds.Remove(npcId);
                }
                npc.GroupId = -1;
            }
        }
        Trace(_dc, $"NPC {npcId} is killed ({cause}).");
        NpcKilled?.Invoke(npcId, cause);
        return true;
    }


    /// <summary>
    /// KAR-611: a dead NPC's body has lain long enough - take its entity out of the world. A no-op for
    /// an NPC that is not dead.
    /// </summary>
    public void RemoveDeadFromWorld(int npcId)
    {
        if (!_dead.ContainsKey(npcId)) return;
        OnRemoveDead?.Invoke(npcId);
    }

    /** KAR-527: the NPCs held right now, copied (a handful at most). */
    public IReadOnlyList<int> HeldNpcIds => _heldByPlayer.Keys.ToList();


    /// <summary>
    /// KAR-525: the player takes this NPC along (a lift passenger). The NPC leaves the world - the
    /// game dematerialises its entity (OnHold) - and its schedule stands still until
    /// ReleaseFromPlayer: no tick, encounter or advance touches it, and depopulating its cluster
    /// keeps it. The id is held even when no schedule is registered yet; RegisterNpc honours it.
    /// </summary>
    public void HoldForPlayer(int npcId)
    {
        _heldByPlayer[npcId] = 0;
        if (_schedules.TryGetValue(npcId, out var npc))
        {
            npc.HeldByPlayer = true;
            MarkPlayerContact(npc);
        }
        Trace(_dc, $"NPC {npcId} is held by the player.");
        OnHold?.Invoke(npcId);
        NpcHeld?.Invoke(npcId);
    }


    /// <summary>
    /// KAR-525: the player lets the NPC go. With a location, it stands at that location's entry
    /// (or at <paramref name="fallbackPosition"/> when the cluster's spatial model is gone);
    /// without one (locationId &lt; 0) it stands at <paramref name="fallbackPosition"/> with no
    /// location until its next storylet gives it one. Either way its storylet has ended, so the
    /// next spawn or tick advances it; nothing is materialised here.
    /// </summary>
    public void ReleaseFromPlayer(int npcId, int locationId, Vector3 fallbackPosition, DateTime gameNow)
    {
        _heldByPlayer.TryRemove(npcId, out _);
        if (!_schedules.TryGetValue(npcId, out var npc)) return;

        npc.HeldByPlayer = false;
        npc.IsInTransit = false;
        npc.CurrentStart = gameNow;
        npc.CurrentEnd = gameNow;
        npc.CurrentLocationId = locationId;
        Vector3 position = fallbackPosition;
        if (locationId >= 0 && _spatialModels.TryGetValue(npc.ClusterIndex, out var model) && model != null)
        {
            var location = model.GetLocation(locationId);
            if (location != null) position = location.EntryPositionFor(npcId);
        }
        npc.CurrentWorldPosition = position;
        Trace(_dc, $"NPC {npcId} released by the player at location {locationId}, {position}.");
        NpcReleased?.Invoke(npcId);
    }


    private void _rebuildClusterIndex(int clusterIndex)
    {
        var ids = new List<int>();
        foreach (var kvp in _schedules)
        {
            if (kvp.Value.ClusterIndex == clusterIndex) ids.Add(kvp.Key);
        }
        ids.Sort();
        _clusterNpcIds[clusterIndex] = ids.ToArray();
    }


    private void _addToClusterIndex(NpcSchedule schedule)
    {
        _clusterNpcIds.AddOrUpdate(schedule.ClusterIndex,
            _ => new[] { schedule.NpcId },
            (_, ids) =>
            {
                int at = Array.BinarySearch(ids, schedule.NpcId);
                if (at >= 0) return ids;
                at = ~at;
                var grown = new int[ids.Length + 1];
                Array.Copy(ids, 0, grown, 0, at);
                grown[at] = schedule.NpcId;
                Array.Copy(ids, at, grown, at + 1, ids.Length - at);
                return grown;
            });
    }


    #endregion


    #region Social State (Phase E2)

    /// <summary>
    /// Seed the runtime group table from the applied scenario's groups.
    /// Existing table entries (from a previous visit's snapshots) win: the
    /// bake only fills a table that evolution hasn't already shaped.
    /// </summary>
    private void _buildGroupTable(int clusterIndex, IReadOnlyList<bake.ScenarioApplicator.AppliedGroup> appliedGroups,
        DateTime gameNow)
    {
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social))
            {
                social = new ClusterSocialState { ClusterIndex = clusterIndex };
                _socialStates[clusterIndex] = social;
            }

            if (social.Groups.Count > 0)
            {
                Trace(engine.Dc.TaleSocial, $"Cluster {clusterIndex}: group table already has " +
                      $"{social.Groups.Count} groups (evolved state); not reseeding from bake.");
                return;
            }

            /*
             * S0 W4: a cluster that was depopulated before is a return visit. Its
             * snapshots restore every NPC's GroupId, so seeding the bake's groups
             * into an emptied table would list members that belong to no group.
             */
            if (social.Snapshots.Count > 0)
            {
                Trace(engine.Dc.TaleSocial, $"Cluster {clusterIndex}: snapshots exist (return visit); " +
                      $"not reseeding the group table from bake.");
                return;
            }

            int maxId = 0;
            foreach (var ag in appliedGroups)
            {
                social.Groups[ag.GroupRank] = new RuntimeGroup
                {
                    GroupId = ag.GroupRank,
                    Type = ag.Type,
                    Name = GroupNameProvider?.Invoke(clusterIndex, ag.GroupRank, ag.Type) ?? "",
                    MemberIds = new List<int>(ag.RealMemberIds),
                    Authored = ag.Authored
                };
                if (ag.GroupRank > maxId) maxId = ag.GroupRank;
            }
            social.NextGroupId = maxId + 1;

            // TALE S4-d: the bake's relations between those groups, as they stood at its end.
            foreach (var ag in appliedGroups)
            {
                foreach (var (other, tension, affinity) in ag.Relations)
                {
                    if (social.Groups.ContainsKey(other))
                        social.Relations.Grow(ag.GroupRank, other, tension, affinity, gameNow);
                }
            }

            if (social.Groups.Count > 0)
            {
                var byType = social.Groups.Values
                    .GroupBy(g => g.Type)
                    .Select(g => $"{g.Key}={g.Count()}");
                Trace(engine.Dc.TaleSocial, $"Cluster {clusterIndex}: group table seeded with " +
                      $"{social.Groups.Count} groups ({string.Join(", ", byType)}).");
            }
        }
    }


    /// <summary>
    /// The cluster's social state, or null if the cluster was never populated.
    /// </summary>
    public ClusterSocialState GetSocialState(int clusterIndex)
    {
        lock (_loSocial)
        {
            return _socialStates.TryGetValue(clusterIndex, out var social) ? social : null;
        }
    }


    /// <summary>
    /// The cluster's social state, created on demand. Used by save-game
    /// restore and tests; regular runtime paths create states lazily anyway.
    /// </summary>
    public ClusterSocialState GetOrCreateSocialState(int clusterIndex)
    {
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social))
            {
                social = new ClusterSocialState { ClusterIndex = clusterIndex };
                _socialStates[clusterIndex] = social;
            }
            return social;
        }
    }


    /// <summary>
    /// What the scenario bake did to the cluster at its last populate, or null
    /// when no scenario was applied.
    /// </summary>
    public SocialBakeInfo GetBakeInfo(int clusterIndex)
    {
        lock (_loSocial)
        {
            return _bakeInfo.GetValueOrDefault(clusterIndex);
        }
    }


    /// <summary>
    /// The shared social metrics of one populated cluster (S0 W6): trust from
    /// the schedules, types and mismatch from the group table, the bake result
    /// and the churn history. Logical thread: it reads the schedules' Trust
    /// dictionaries, which the social frame mutates there.
    /// </summary>
    public SocialMetrics ComputeSocialMetrics(int clusterIndex)
    {
        var npcs = GetNpcsInCluster(clusterIndex);
        Dictionary<int, RuntimeGroup> table = null;
        SocialMetricsHistory history = null;
        SocialBakeInfo bake;
        GroupRelations relations = null;
        lock (_loSocial)
        {
            if (_socialStates.TryGetValue(clusterIndex, out var social))
            {
                table = new Dictionary<int, RuntimeGroup>(social.Groups);
                history = social.MetricsHistory;
            }
            bake = _bakeInfo.GetValueOrDefault(clusterIndex);

            // S4-e: a copy of the relations, taken under the lock they change under (a few dozen pairs).
            if (_socialStates.TryGetValue(clusterIndex, out var s)) relations = GroupRelations.FromJson(s.Relations.ToJson());
        }

        return SocialMetricsCalculator.Compute(npcs, TrustPair.FromSchedules(npcs), table, bake, history,
            relations, _lastSocialTickTime);
    }


    /// <summary>
    /// A game day ended for this cluster: close its metrics history day.
    /// Returns the day's sample, or null when this only started the history.
    /// </summary>
    public SocialDaySample? RollSocialMetricsDay(int clusterIndex, DateTime gameDate)
    {
        var npcs = GetNpcsInCluster(clusterIndex);
        var social = GetOrCreateSocialState(clusterIndex);
        lock (_loSocial)
        {
            return social.MetricsHistory.RollDay(gameDate, npcs);
        }
    }


    /// <summary>
    /// The cluster's metrics history samples, oldest first, copied (S0 W8).
    /// </summary>
    public List<SocialDaySample> GetSocialMetricsSamples(int clusterIndex)
    {
        lock (_loSocial)
        {
            return _socialStates.TryGetValue(clusterIndex, out var social)
                ? social.MetricsHistory.Samples.ToList()
                : new List<SocialDaySample>();
        }
    }


    /// <summary>
    /// A copy of the cluster's group table, each group copied too, so it can
    /// be read while the social frame changes the original (S0 W8).
    /// </summary>
    public Dictionary<int, RuntimeGroup> CopyGroupTable(int clusterIndex)
    {
        lock (_loSocial)
        {
            var copy = new Dictionary<int, RuntimeGroup>();
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return copy;
            foreach (var (id, g) in social.Groups)
            {
                copy[id] = new RuntimeGroup
                {
                    GroupId = g.GroupId, Type = g.Type, Name = g.Name,
                    MemberIds = new List<int>(g.MemberIds),
                    HangoutLocationId = g.HangoutLocationId, Authored = g.Authored
                };
            }
            return copy;
        }
    }


    /// <summary>
    /// Re-detect the cluster's groups (Phase E3) under _loSocial: it rewrites
    /// the group table, which storylet group verbs change concurrently during
    /// spawn catch-up (_applyGroupVerb). Null when the cluster has no social
    /// state.
    /// </summary>
    public RuntimeSocialEvolver.RedetectStats RedetectGroups(
        int clusterIndex, RuntimeSocialEvolver evolver, Func<int, int, string, string> nameProvider)
    {
        var npcs = GetNpcsInCluster(clusterIndex);
        RuntimeSocialEvolver.RedetectStats stats;
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return null;
            stats = evolver.Redetect(clusterIndex, social, npcs.ToDictionary(n => n.NpcId), nameProvider);
        }
        RefreshGroupAggregates(clusterIndex);
        return stats;
    }


    /// <summary>
    /// TALE S4-a: recompute the aggregates of the cluster's groups from their members, with
    /// the types of the group table. Called after re-detection and at populate; between those,
    /// a group verb's change of membership shows up only at the next refresh.
    /// </summary>
    public void RefreshGroupAggregates(int clusterIndex)
    {
        var npcs = GetNpcsInCluster(clusterIndex);
        Dictionary<int, GroupAggregate> aggregates;
        lock (_loSocial)
        {
            // Under the lock: the relations change there (the rules run under it).
            _socialStates.TryGetValue(clusterIndex, out var social);
            aggregates = GroupAggregates.Compute(clusterIndex, npcs,
                id => social != null && social.Groups.TryGetValue(id, out var g) ? g.Type : null,
                id => GetGroupHangout(clusterIndex, id), social?.Relations, _lastSocialTickTime);
        }
        _groupAggregates.SetCluster(clusterIndex, aggregates);
    }


    /*
     * The relations of a cluster, for the rules. They run under _loSocial (TickLiveSocial), so
     * the lock taken here is re-entrant.
     */
    private GroupRelations? _relationsOf(int clusterIndex)
    {
        lock (_loSocial)
        {
            return _socialStates.TryGetValue(clusterIndex, out var social) ? social.Relations : null;
        }
    }


    /// <summary>
    /// TALE S4-e: the cluster's group relations at <paramref name="gameNow"/>, highest tension
    /// first, copied (S0 W8 debug panel).
    /// </summary>
    public List<TaleDebugRelation> CopyGroupRelations(int clusterIndex, DateTime gameNow)
    {
        var list = new List<TaleDebugRelation>();
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return list;
            foreach (var (a, b, _) in social.Relations.Pairs())
            {
                var (tension, affinity) = social.Relations.Get(a, b, gameNow);
                list.Add(new TaleDebugRelation(a, social.Groups.GetValueOrDefault(a)?.Name ?? "",
                    b, social.Groups.GetValueOrDefault(b)?.Name ?? "", tension, affinity));
            }
        }
        list.Sort((x, y) => y.Tension.CompareTo(x.Tension));
        return list;
    }


    /* The game time of the last social tick: the time relations are read at when aggregates refresh. */
    private DateTime _lastSocialTickTime;


    /// <summary>
    /// All social states, for save-game serialization (Phase E6).
    /// </summary>
    public List<ClusterSocialState> GetAllSocialStates()
    {
        lock (_loSocial)
        {
            return _socialStates.Values.ToList();
        }
    }


    /// <summary>
    /// Snapshot every schedule of every populated cluster into its cluster's
    /// social state. Called before saving so the CURRENT clusters' evolved
    /// social fabric lands in the save, not just previously-departed ones.
    /// </summary>
    public void SnapshotPopulatedClusters()
    {
        lock (_loSocial)
        {
            foreach (int clusterIndex in _populatedClusters.Keys)
            {
                if (!_socialStates.TryGetValue(clusterIndex, out var social))
                {
                    social = new ClusterSocialState { ClusterIndex = clusterIndex };
                    _socialStates[clusterIndex] = social;
                }
                foreach (var kvp in _schedules)
                {
                    if (kvp.Value.ClusterIndex == clusterIndex)
                        social.SnapshotNpc(kvp.Value);
                }
            }
        }
    }


    /// <summary>
    /// Install a social state loaded from a save, replacing any state derived
    /// so far for that cluster (Phase E6). The next PopulateCluster overlay
    /// then restores the saved snapshots onto regenerated schedules.
    /// </summary>
    public void ReplaceSocialState(ClusterSocialState social)
    {
        if (social == null) return;
        lock (_loSocial)
        {
            _socialStates[social.ClusterIndex] = social;
        }
    }


    /// <summary>
    /// Look up a runtime group, or null. groupId -1 (ungrouped) yields null.
    /// </summary>
    public RuntimeGroup GetGroup(int clusterIndex, int groupId)
    {
        if (groupId < 0) return null;
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return null;
            return social.Groups.TryGetValue(groupId, out var group) ? group : null;
        }
    }


    /// <summary>
    /// Move an NPC into another group of its cluster (KAR-548: declared test state - a game script
    /// that needs a gang pair standing together; group membership is decided at runtime and differs
    /// between runs). False if the NPC or the group is unknown.
    /// </summary>
    public bool MoveNpcToGroup(int npcId, int groupId)
    {
        var npc = GetSchedule(npcId);
        if (npc == null) return false;
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(npc.ClusterIndex, out var social)) return false;
            if (!social.Groups.TryGetValue(groupId, out var target)) return false;
            if (npc.GroupId >= 0 && social.Groups.TryGetValue(npc.GroupId, out var old)) old.MemberIds.Remove(npcId);
            if (!target.MemberIds.Contains(npcId)) target.MemberIds.Add(npcId);
            npc.GroupId = groupId;
        }
        return true;
    }


    /// <summary>
    /// TALE S6-b (KAR-567, test.tale.know with a count): declared test state - a new authored group of
    /// the given members, moved out of their old groups. Group membership is otherwise decided at
    /// runtime (rule c024cefd). Returns the group id, or -1.
    /// </summary>
    public int DeclareGroup(int clusterIndex, IReadOnlyList<int> members, string type)
    {
        if (members == null || members.Count == 0) return -1;
        int id;
        lock (_loSocial)
        {
            id = _declareGroup_nl(GetOrCreateSocialState(clusterIndex), clusterIndex, members, type);
            Trace(_dc, $"S6-b: declared group {id} [{string.Join(",", members)}]");
        }
        RefreshGroupAggregates(clusterIndex);
        return id;
    }


    private int _declareGroup_nl(ClusterSocialState social, int clusterIndex, IReadOnlyList<int> members, string type)
    {
        int id = social.NextGroupId++;
        var group = new RuntimeGroup
        {
            GroupId = id, Type = type, Authored = true, MemberIds = new List<int>(),
            Name = GroupNameProvider?.Invoke(clusterIndex, id, type) ?? $"group {id}"
        };
        social.Groups[id] = group;
        foreach (int npcId in members)
        {
            if (!_schedules.TryGetValue(npcId, out var npc)) continue;
            if (npc.GroupId >= 0 && social.Groups.TryGetValue(npc.GroupId, out var old)) old.MemberIds.Remove(npcId);
            npc.GroupId = id;
            group.MemberIds.Add(npcId);
        }
        return id;
    }


    /// <summary>
    /// TALE S5-e1b (KAR-563, test.tale.war): declared test state - two new authored groups of the given
    /// members (moved out of their old groups), at war (tension 1.0). Group membership is otherwise
    /// decided at runtime (rule c024cefd). Returns the two group ids, or (-1, -1).
    /// </summary>
    public (int GroupA, int GroupB) DeclareWar(int clusterIndex, IReadOnlyList<int> membersA, IReadOnlyList<int> membersB,
        string type, DateTime gameNow)
    {
        if (membersA == null || membersB == null || membersA.Count == 0 || membersB.Count == 0) return (-1, -1);
        int a, b;
        lock (_loSocial)
        {
            var social = GetOrCreateSocialState(clusterIndex);
            a = _declareGroup_nl(social, clusterIndex, membersA, type);
            b = _declareGroup_nl(social, clusterIndex, membersB, type);
            social.Relations.Grow(a, b, 1f, 0f, gameNow);
            Trace(_dc, $"S5-e: declared war between group {a} [{string.Join(",", membersA)}] and {b} [{string.Join(",", membersB)}]");
        }
        // KAR-564: the view the storylets read (rival_hangout, group.*) knows the new groups at once.
        RefreshGroupAggregates(clusterIndex);
        return (a, b);
    }


    /// <summary>
    /// TALE S5-e2 (KAR-564, test.tale.war): declared test state - the group's hangout, if nearer than
    /// <paramref name="minDistance"/> to <paramref name="from"/>, moves to the nearest social venue at
    /// least that far. Returns the hangout's location id, or -1.
    /// </summary>
    public int MoveHangoutAway(int clusterIndex, int groupId, Vector3 from, float minDistance)
    {
        var model = GetSpatialModel(clusterIndex);
        int current = GetGroupHangout(clusterIndex, groupId);
        if (model == null) return current;
        float FlatSq(Vector3 p) { float dx = p.X - from.X, dz = p.Z - from.Z; return dx * dx + dz * dz; }
        float minSq = minDistance * minDistance;
        var here = current < 0 ? null : model.GetLocation(current);
        if (here != null && FlatSq(here.EntryPosition) >= minSq) return current;
        Location best = null;
        foreach (var loc in model.Locations)
        {
            if (loc.Type != "social_venue" || FlatSq(loc.EntryPosition) < minSq) continue;
            if (best == null || FlatSq(loc.EntryPosition) < FlatSq(best.EntryPosition)) best = loc;
        }
        if (best == null) return current;
        lock (_loSocial)
        {
            if (_socialStates.TryGetValue(clusterIndex, out var social) && social.Groups.TryGetValue(groupId, out var g))
                g.HangoutLocationId = best.Id;
        }
        RefreshGroupAggregates(clusterIndex);
        return best.Id;
    }


    /// <summary>
    /// TALE-SOCIAL Phase E4: execute a storylet group verb for an NPC.
    /// Runs under _loSocial because AdvanceNpc is called concurrently during
    /// spawn catch-up.
    /// </summary>
    private void _applyGroupVerb(NpcSchedule npc, string action, DateTime gameNow)
    {
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(npc.ClusterIndex, out var social))
            {
                social = new ClusterSocialState { ClusterIndex = npc.ClusterIndex };
                _socialStates[npc.ClusterIndex] = social;
            }

            var byId = new Dictionary<int, NpcSchedule>();
            foreach (int npcId in GetNpcIdsInCluster(npc.ClusterIndex))
            {
                if (_schedules.TryGetValue(npcId, out var other))
                    byId[npcId] = other;
            }

            GroupActions.Apply(action, npc, byId, social, GroupNameProvider,
                logger: null, day: 0, gameTime: gameNow);
        }
    }


    /// <summary>
    /// TALE S1-e: the standing of the NPC's group with the player, and how many
    /// of the other members know the player; None when ungrouped. Logical thread.
    /// </summary>
    public GroupStanding GetGroupStanding(int npcId)
    {
        var npc = GetSchedule(npcId);
        if (npc == null || npc.GroupId < 0) return GroupStanding.None;
        return GetGroupStanding(npc.ClusterIndex, npc.GroupId, npcId);
    }


    /// <summary>TALE S1-e: a group's standing with the player; <paramref name="excludeId"/> is left out of Known.</summary>
    public GroupStanding GetGroupStanding(int clusterIndex, int groupId, int excludeId = int.MinValue)
    {
        var group = GetGroup(clusterIndex, groupId);
        if (group == null) return GroupStanding.None;
        var members = group.MemberIds.Select(GetSchedule).ToList();
        return PlayerStandingCalculator.ForGroup(members, excludeId);
    }


    /// <summary>TALE S1-f: thresholds of the standing levels (first guesses, tunable).</summary>
    public StandingThresholds StandingThresholds { get; set; } = new();

    private readonly object _loStanding = new();
    private readonly Dictionary<int, (int TrustVersion, long Hour, long GroupSignature, StandingReading Reading)> _standingCache = new();
    private readonly Dictionary<int, StandingLevel> _standingLevels = new();


    /// <summary>
    /// TALE S1-f: the player's standing level in a cluster, with hysteresis
    /// against the level this cluster had last time it was read. Cached until
    /// a player-trust write or a group-table change; the previous levels are
    /// transient (nothing saved), so after a load only the enter conditions
    /// apply. Logical thread.
    /// </summary>
    public StandingReading GetPlayerStanding(int clusterIndex, DateTime gameNow = default)
    {
        var reading = _measurePlayerStanding(clusterIndex, gameNow);
        return StandingOverride is { } level ? reading with { Level = level } : reading;
    }


    /// <summary>
    /// TALE S5-b (test.player.standing): a level every standing reading reports instead of the measured
    /// one - the dialogue props, the surfacing mix, the debug pane. A test override: never saved, and
    /// cleared on game load. The measured level's hysteresis is kept underneath.
    /// </summary>
    public StandingLevel? StandingOverride { get; set; }


    private StandingReading _measurePlayerStanding(int clusterIndex, DateTime gameNow)
    {
        int trustVersion = PlayerTrustVersion;
        /*
         * S2: hearsay changes without a trust write (gossip) and fades with time, so a reading
         * holds for a game hour at most: a new rumour shows within an hour.
         */
        long hour = gameNow == default ? 0 : gameNow.Ticks / TimeSpan.TicksPerHour;
        long signature = _groupSignature(clusterIndex);
        lock (_loStanding)
        {
            if (_standingCache.TryGetValue(clusterIndex, out var cached)
                && cached.TrustVersion == trustVersion && cached.Hour == hour && cached.GroupSignature == signature)
                return cached.Reading;
        }

        var groupIds = new List<int>();
        var rivals = new Dictionary<int, List<int>>();
        lock (_loSocial)
        {
            if (_socialStates.TryGetValue(clusterIndex, out var social))
            {
                groupIds.AddRange(social.Groups.Keys);
                // TALE S4-e: who is whose rival now, for entangled.
                foreach (var (a, b, _) in social.Relations.Pairs())
                {
                    if (social.Relations.Get(a, b, gameNow).Tension < GroupAggregate.RivalTension) continue;
                    (rivals.TryGetValue(a, out var la) ? la : rivals[a] = new List<int>()).Add(b);
                    (rivals.TryGetValue(b, out var lb) ? lb : rivals[b] = new List<int>()).Add(a);
                }
            }
        }
        var groups = groupIds.Select(id => (id, GetGroupStanding(clusterIndex, id))).ToList();
        var inputs = PlayerStandingLevel.Measure(GetNpcsInCluster(clusterIndex), groups, StandingThresholds, gameNow,
            id => rivals.TryGetValue(id, out var r) ? r : Enumerable.Empty<int>());

        lock (_loStanding)
        {
            StandingLevel? previous = _standingLevels.TryGetValue(clusterIndex, out var p) ? p : null;
            var reading = new StandingReading(PlayerStandingLevel.Evaluate(inputs, previous, StandingThresholds), inputs);
            _standingLevels[clusterIndex] = reading.Level;
            _standingCache[clusterIndex] = (trustVersion, hour, signature, reading);
            return reading;
        }
    }


    /* Changes whenever a group appears, disappears or changes its roster size. */
    private long _groupSignature(int clusterIndex)
    {
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return 0;
            long sig = social.Groups.Count;
            foreach (var (id, g) in social.Groups)
                sig = sig * 1000003L + id * 7919L + g.MemberIds.Count;
            return sig;
        }
    }


    /// <summary>
    /// The NPC's groupmates (excluding the NPC itself); empty when ungrouped
    /// or unknown.
    /// </summary>
    public IReadOnlyList<int> GetGroupmates(int npcId)
    {
        var npc = GetSchedule(npcId);
        if (npc == null || npc.GroupId < 0) return Array.Empty<int>();
        var group = GetGroup(npc.ClusterIndex, npc.GroupId);
        if (group == null) return Array.Empty<int>();
        return group.MemberIds.Where(id => id != npcId).ToList();
    }

    #endregion


    #region NPC Registration & Query

    /// <summary>
    /// Register a single NPC schedule (used for deviated NPCs loaded from save).
    /// </summary>
    public void RegisterNpc(NpcSchedule schedule)
    {
        // KAR-525: held before it was registered (a quest restored first), or saved as held.
        if (schedule.HeldByPlayer || _heldByPlayer.ContainsKey(schedule.NpcId))
        {
            schedule.HeldByPlayer = true;
            _heldByPlayer[schedule.NpcId] = 0;
        }
        // KAR-611: saved dead, or killed before it was registered.
        if (schedule.IsDead || _dead.ContainsKey(schedule.NpcId))
        {
            schedule.IsDead = true;
            _dead[schedule.NpcId] = 0;
        }
        _schedules[schedule.NpcId] = schedule;
        _addToClusterIndex(schedule);

        if (schedule.HasPlayerDeviation)
            _addToSkipMask(schedule);
    }


    private void _addToSkipMask(NpcSchedule schedule)
    {
        _deviationSkipMasks.AddOrUpdate(schedule.ClusterIndex,
            _ => new HashSet<int> { schedule.NpcIndex },
            (_, mask) => mask.Contains(schedule.NpcIndex)
                ? mask
                : new HashSet<int>(mask) { schedule.NpcIndex });
    }


    /// <summary>
    /// TALE S0 W3: the one place that marks an NPC as touched by the player.
    /// Call it whenever Trust[-1] or a player_fact.* is written. It sets
    /// HasPlayerDeviation, so the save includes the NPC, and puts the NPC into
    /// its cluster's skip mask, so a repopulation cannot regenerate the same
    /// NpcId over it.
    /// </summary>
    /// <summary>TALE S4b T4: the racket's per-group stamps (KAR-548).</summary>
    public RacketBook Racket { get; } = new();


    /// <summary>TALE S5-a (KAR-554): whom the society presses, stamped by the live rules only.</summary>
    public PressureBook Pressure { get; } = new();


    /// <summary>
    /// TALE S4b T4 (KAR-548): write a player fact that is a VALUE (a game day number), not a count -
    /// marks the contact like every player-fact writer. Never through the clamped property path.
    /// </summary>
    public void StampPlayerFact(NpcSchedule schedule, string key, float value)
    {
        if (schedule == null) return;
        schedule.Properties ??= new Dictionary<string, float>();
        schedule.Properties[key] = value;
        MarkPlayerContact(schedule);
    }


    /// <summary>TALE S4b T4: the racket status of a group with the player (any member's stamps).</summary>
    public RacketStatus GetGroupRacket(int clusterIndex, int groupId, DateTime gameNow)
    {
        var group = GetGroup(clusterIndex, groupId);
        if (group == null) return RacketStatus.None;
        return RacketRules.StatusOf(group.MemberIds.Select(GetSchedule), gameNow);
    }


    /// <summary>
    /// KAR-585: how <paramref name="npc"/> fights the player (FightStyles.For: its group's type, then
    /// its role); null when it does not fight.
    /// </summary>
    public FightStyle FightStyleOf(NpcSchedule npc)
    {
        if (npc == null) return null;
        string groupType = npc.GroupId >= 0 ? GetGroup(npc.ClusterIndex, npc.GroupId)?.Type : null;
        return FightStyles.For(npc, RoleOf(npc.Role), groupType);
    }


    /// <summary>
    /// KAR-588: who joins a fight <paramref name="npc"/> leads (FightJoinPolicies.For: its group's type,
    /// then its role); null when nobody does.
    /// </summary>
    public IFightJoinPolicy JoinPolicyOf(NpcSchedule npc)
    {
        if (npc == null) return null;
        string groupType = npc.GroupId >= 0 ? GetGroup(npc.ClusterIndex, npc.GroupId)?.Type : null;
        return FightJoinPolicies.For(npc, RoleOf(npc.Role), groupType);
    }


    /// <summary>
    /// Why the approach driver would send <paramref name="npc"/> to the player now (<see cref="ApproachRules"/>
    /// over this manager's groups, books and cooldowns). <paramref name="racketCache"/> keeps the group
    /// statuses of one pass. Logical thread.
    /// </summary>
    public ApproachCode ApproachCodeOf(NpcSchedule npc, DateTime gameNow, bool canPay,
        Dictionary<(int, int), RacketStatus?> racketCache = null)
    {
        if (npc == null || Confrontations.InCooldown(npc.NpcId, gameNow)) return ApproachCode.None;
        RacketStatus? status = null;
        if (npc.GroupId >= 0)
        {
            var key = (npc.ClusterIndex, npc.GroupId);
            if (racketCache == null || !racketCache.TryGetValue(key, out status))
            {
                // KAR-607: a suspended racket is as no criminal group - neither offer nor enforcement.
                status = !Racket.Suspended && GetGroup(npc.ClusterIndex, npc.GroupId)?.Type == "criminal"
                    ? GetGroupRacket(npc.ClusterIndex, npc.GroupId, gameNow)
                    : null;
                if (racketCache != null) racketCache[key] = status;
            }
        }
        return ApproachRules.CodeOf(npc, FightStyleOf(npc), status,
            npc.GroupId >= 0 && Racket.EnforcedToday(npc.ClusterIndex, npc.GroupId, gameNow),
            npc.GroupId >= 0 && Racket.ApproachedToday(npc.ClusterIndex, npc.GroupId, gameNow),
            canPay);
    }


    public void MarkPlayerContact(NpcSchedule schedule)
    {
        if (schedule == null) return;
        schedule.HasPlayerDeviation = true;
        _addToSkipMask(schedule);
    }


    private int _playerTrustVersion;

    /// <summary>
    /// Bumped by every ApplyPlayerTrust: a cheap dirty flag for readers that
    /// aggregate player trust (S1-f's standing level).
    /// </summary>
    public int PlayerTrustVersion => Volatile.Read(ref _playerTrustVersion);


    /// <summary>
    /// TALE S1-a: the one writer of an NPC's trust in the player (Trust[-1]).
    /// A first contact starts at PlayerTrust.FirstContact; the result is
    /// clamped to [0, 1]; the NPC is marked as touched by the player. Returns
    /// the new value.
    /// </summary>
    public float ApplyPlayerTrust(NpcSchedule schedule, float delta, DateTime gameNow = default)
    {
        // S2: a first contact starts from what the NPC heard, at gameNow (PlayerTrust.StartFor).
        float next = PlayerTrust.Apply(schedule, delta, gameNow);
        MarkPlayerContact(schedule);
        Interlocked.Increment(ref _playerTrustVersion);
        // S6-a: dealing with a city the player has left restarts its away clock (plan §3.2).
        // Only with a time: a write without one must not stamp the year 1.
        if (gameNow != default) _restampIfAway(schedule.ClusterIndex, gameNow);
        return next;
    }


    /*
     * TALE S6-a (KAR-566; docs/tale/plans/done/TALE-S6-CROSS-CLUSTER.md §3.1, §3.2): the away
     * stamps live in each city's ClusterSocialState, which is saved; the leave and return rules
     * are PlayerAwayTracker's.
     */

    /// <summary>When the player left this city, or null.</summary>
    public DateTime? GetPlayerLeftAt(int clusterIndex)
    {
        lock (_loSocial)
        {
            return _socialStates.TryGetValue(clusterIndex, out var social) ? social.PlayerLeftAt : null;
        }
    }


    /// <summary>Stamp (or with null clear) the time the player left this city.</summary>
    /// <summary>
    /// TALE S6-b (KAR-567, test.tale.away): declared test state - everything the city's NPCs heard of
    /// the player is <paramref name="by"/> older, in memory and in the city's snapshots (a depopulated
    /// city keeps its regenerated NPCs' hearsay only there). Moving the away stamp alone leaves the
    /// hearsay fresh, a city no real absence produces: hearsay halves every 3 game days on the clock.
    /// Returns how many NPCs' hearsay aged.
    /// </summary>
    public int AgePlayerHearsay(int clusterIndex, TimeSpan by)
    {
        int n = 0;
        lock (_loSocial)
        {
            foreach (var npc in _schedules.Values)
            {
                if (npc.ClusterIndex != clusterIndex || npc.Hearsay == null) continue;
                npc.Hearsay = npc.Hearsay.Aged(by);
                n++;
            }
            if (_socialStates.TryGetValue(clusterIndex, out var social))
            {
                foreach (var (id, snap) in social.Snapshots)
                {
                    if (snap.Hearsay == null) continue;
                    snap.Hearsay = snap.Hearsay.Aged(by);
                    if (!_schedules.TryGetValue(id, out var live) || live.ClusterIndex != clusterIndex) n++;
                }
            }
        }
        Interlocked.Increment(ref _playerTrustVersion);   // the standing readings measure again
        return n;
    }


    public void SetPlayerLeftAt(int clusterIndex, DateTime? at)
    {
        if (clusterIndex < 0) return;
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social))
            {
                if (at == null) return;
                social = new ClusterSocialState { ClusterIndex = clusterIndex };
                _socialStates[clusterIndex] = social;
            }
            social.PlayerLeftAt = at;
        }
    }


    /// <summary>The cities the player has left and not come back to, with their stamps.</summary>
    public List<(int ClusterIndex, DateTime LeftAt)> GetPlayerLeftCities()
    {
        lock (_loSocial)
        {
            return _socialStates.Values.Where(s => s.PlayerLeftAt != null)
                .OrderBy(s => s.ClusterIndex)
                .Select(s => (s.ClusterIndex, s.PlayerLeftAt.Value)).ToList();
        }
    }


    /// <summary>After a load: the stamps are the save's - drop those of cities the save did not carry.</summary>
    public void ClearPlayerLeftAtExcept(ICollection<int> savedClusters)
    {
        lock (_loSocial)
        {
            foreach (var social in _socialStates.Values)
            {
                if (!savedClusters.Contains(social.ClusterIndex)) social.PlayerLeftAt = null;
            }
        }
    }


    private void _restampIfAway(int clusterIndex, DateTime gameNow)
    {
        lock (_loSocial)
        {
            if (_socialStates.TryGetValue(clusterIndex, out var social)
                && social.PlayerLeftAt != null && gameNow > social.PlayerLeftAt.Value)
            {
                social.PlayerLeftAt = gameNow;
            }
        }
    }


    /// <summary>NPCs of a city held in memory that know the player (populated or not).</summary>
    public int CountKnownToPlayer(int clusterIndex)
        => _schedules.Values.Count(n => n.ClusterIndex == clusterIndex && PlayerTrust.Knows(n));


    /// <summary>The last decay on a return, for the TALE pane. Transient.</summary>
    public record AwayDecay(int ClusterIndex, double AwayDays, float Factor, int Npcs, DateTime At);

    public AwayDecay LastAwayDecay { get; private set; }


    /// <summary>
    /// S6-a: the player is back in <paramref name="clusterIndex"/> after <paramref name="away"/>.
    /// Every NPC of the city held in memory that knows the player - the NPCs the city remembers the
    /// player by: a known NPC is never regenerated - has its trust pulled toward first contact
    /// (PlayerAway.Decay), through the one writer and without a time, so the writes do not stamp the
    /// city again. A passenger in the ship is skipped. Its snapshot, the saved second copy, is
    /// rewritten so the two agree. The caller clears the stamp first. Returns the NPCs decayed.
    /// </summary>
    public int DecayPlayerTrust(int clusterIndex, TimeSpan away, DateTime gameNow)
    {
        double days = away.TotalDays;
        float factor = PlayerAway.Factor(days);
        int count = 0;
        foreach (var npc in _schedules.Values)
        {
            if (npc.ClusterIndex != clusterIndex || !PlayerTrust.Knows(npc)) continue;
            if (npc.HeldByPlayer || _outOfWorld(npc.NpcId)) continue;
            float trust = PlayerTrust.Get(npc);
            ApplyPlayerTrust(npc, PlayerAway.Decay(trust, days) - trust);
            lock (_loSocial)
            {
                if (_socialStates.TryGetValue(clusterIndex, out var social)
                    && social.Snapshots.ContainsKey(npc.NpcId))
                {
                    social.SnapshotNpc(npc);
                }
            }
            count++;
        }
        LastAwayDecay = new AwayDecay(clusterIndex, days, factor, count, gameNow);
        Trace(_dc, $"S6: back in cluster {clusterIndex} after {days:0.0} game days: " +
                   $"{count} NPCs' trust in the player x{factor:0.00} toward first contact.");
        return count;
    }


    private PlayerInteractions _playerInteractions;

    /// <summary>
    /// TALE S1-b: the player interaction model. Built on first use from the
    /// registered InteractionTypeRegistry; tests may set their own.
    /// </summary>
    public PlayerInteractions PlayerInteractions
    {
        get => _playerInteractions ??= new PlayerInteractions(this, I.Get<InteractionTypeRegistry>());
        set => _playerInteractions = value;
    }


    private PlayerRequests _playerRequests;

    /// <summary>TALE S4b (KAR-541): who is confronting the player, and the cooldowns.</summary>
    /** KAR-588: the fight running now (a FightEncounter) and the cooldowns. */
    public FightBook Confrontations { get; } = new();


    /// <summary>
    /// TALE S3-a: requests NPCs make of the player. Built on first use from the registered
    /// PlayerRequestRegistry (empty if none is registered); tests may set their own.
    /// </summary>
    public PlayerRequests PlayerRequests
    {
        get => _playerRequests ??= new PlayerRequests(this,
            I.Instance.TryGetInstance<PlayerRequestRegistry>() ?? new PlayerRequestRegistry());
        set => _playerRequests = value;
    }

    /// <summary>TALE S3-a: what the NPC would ask the player now, or null (logical thread).</summary>
    public PlayerOffer FindPlayerOffer(int npcId, DateTime gameNow) => PlayerRequests.FindOffer(npcId, gameNow);

    /// <summary>
    /// TALE S5-a (KAR-554): the opportunities around <paramref name="centre"/> among <paramref name="npcs"/>
    /// (<see cref="OpportunityScan"/>) - offers, the approach driver's offer walk-ups (the same
    /// <see cref="ApproachCodeOf"/>), and this manager's pressure records. Logical thread.
    /// </summary>
    public OpportunityReading ScanOpportunities(Vector3 centre, DateTime gameNow, IReadOnlyList<OpportunityNpc> npcs,
        bool canPay, bool requestQuestRunning, float radius = OpportunityScan.Radius)
    {
        var racket = new Dictionary<(int, int), RacketStatus?>();
        return OpportunityScan.Scan(centre, radius, npcs,
            id => FindPlayerOffer(id, gameNow)?.Type,
            id =>
            {
                var npc = GetSchedule(id);
                if (npc == null || npc.GroupId < 0) return null;
                return ApproachCodeOf(npc, gameNow, canPay, racket) == ApproachCode.Offer
                    ? $"the racket's offer (g{npc.GroupId})" : null;
            },
            Pressure.Active(gameNow), requestQuestRunning,
            _hooksNear(npcs, gameNow), id => GetSchedule(id)?.GroupId ?? -1);
    }


    // The hooks of the clusters the scanned NPCs are in (usually one).
    private List<Hook> _hooksNear(IReadOnlyList<OpportunityNpc> npcs, DateTime gameNow)
    {
        var clusters = new HashSet<int>();
        foreach (var n in npcs)
            if (GetSchedule(n.NpcId) is { } s) clusters.Add(s.ClusterIndex);
        var all = new List<Hook>();
        foreach (int c in clusters) all.AddRange(Hooks(c, gameNow));
        return all;
    }


    /// <summary>TALE S5-b (KAR-555): what is surfaced around the player; in memory, chosen again after a load.</summary>
    public SurfacingBudget Surfacing { get; } = new();


    /// <summary>
    /// TALE S5-b: what the budget needs beyond the scan - whether the player knows the NPC (a
    /// Trust[-1] entry, a favour either way, or its group's standing at the connected threshold; for a
    /// situation either side), whether a request is trust-gated, and its variety. Logical thread.
    /// </summary>
    public OpportunityTraits TraitsOf(Opportunity o)
    {
        if (o == null) return default;
        // A hook is about someone the player knows by definition (S5-d), even when the member it is
        // shown on is a stranger.
        bool known = o.Kind == OpportunityKind.Hook
                     || _knowsPlayer(o.NpcId) || (o.OtherNpcId >= 0 && _knowsPlayer(o.OtherNpcId));
        var def = o.Kind == OpportunityKind.Request && o.Type != null ? PlayerRequests.Registry.Get(o.Type) : null;
        bool gated = def is { IsGated: true };
        string variety = o.Kind == OpportunityKind.Request ? $"request:{o.Type}" : o.Kind.ToString();
        return new OpportunityTraits(known, gated, variety, def is { IsTakeSides: true });
    }


    private bool _knowsPlayer(int npcId)
    {
        var npc = GetSchedule(npcId);
        if (npc == null) return false;
        if (PlayerTrust.Knows(npc) || PlayerFavours.HasOwed(npc)) return true;
        return npc.GroupId >= 0
               && GetGroupStanding(npc.ClusterIndex, npc.GroupId).Standing >= StandingThresholds.ConnectedStanding;
    }


    /// <summary>TALE S5-b: update the budget with a scan around the player (radius ≥ SurfacingBudget.KeepRadius).</summary>
    public SurfacingReading UpdateSurfacing(OpportunityReading scan, StandingLevel level, bool requestQuestRunning) =>
        Surfacing.Update(scan, level, TraitsOf, requestQuestRunning);


    /// <summary>TALE S5-e (KAR-558): which groups asked the player to take sides today; in memory, cleared on load.</summary>
    public SideBook Sides { get; } = new();


    /// <summary>
    /// TALE S5-e: the group <paramref name="groupId"/> is at war with - its top rival with tension at
    /// least <see cref="GroupAggregate.RivalTension"/> - or -1.
    /// </summary>
    public int GetRival(int clusterIndex, int groupId, DateTime gameNow)
    {
        if (groupId < 0) return -1;
        lock (_loSocial)
        {
            var relations = _relationsOf(clusterIndex);
            if (relations == null) return -1;
            int rival = relations.TopRival(groupId, gameNow);
            if (rival < 0 || relations.Get(groupId, rival, gameNow).Tension < GroupAggregate.RivalTension) return -1;
            return _socialStates[clusterIndex].Groups.ContainsKey(rival) ? rival : -1;
        }
    }


    /// <summary>
    /// TALE S5-e (plan §11.4): the player's help tips the war - the outcome's rival properties on every
    /// member of <paramref name="rivalId"/>, its own properties on every member of
    /// <paramref name="groupId"/>, and its tension on the pair. Clamped to [0, 1]; writes no trust. With
    /// the rival gone nothing is applied; an own group that is gone gets nothing. Logical thread.
    /// </summary>
    public void ApplyWarEffects(int clusterIndex, int groupId, int rivalId, PlayerRequestOutcome outcome, DateTime gameNow)
    {
        if (outcome == null) return;
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return;
            // No rival left (dissolved, or its id is gone): the war is over, nobody is touched (§11.3).
            if (!social.Groups.TryGetValue(rivalId, out var rival))
            {
                Trace(_dc, $"S5-e: group {rivalId} is gone; no war effects for group {groupId}'s ask.");
                return;
            }
            _addToMembers(rival, outcome.RivalProperties);
            bool hasOwn = social.Groups.TryGetValue(groupId, out var own);
            if (hasOwn) _addToMembers(own, outcome.OwnProperties);
            if (hasOwn && outcome.Tension != 0f)
                social.Relations.Grow(groupId, rivalId, outcome.Tension, 0f, gameNow);
            Trace(_dc, $"S5-e: war effects on group {rivalId}, by group {groupId}'s ask (own {(hasOwn ? "yes" : "gone")}), "
                       + $"tension {outcome.Tension:+0.00;-0.00}");
        }
    }


    private void _addToMembers(RuntimeGroup group, Dictionary<string, float> deltas)
    {
        if (deltas == null || deltas.Count == 0) return;
        foreach (int id in group.MemberIds)
        {
            if (!_schedules.TryGetValue(id, out var npc)) continue;
            npc.Properties ??= new Dictionary<string, float>();
            foreach (var (key, delta) in deltas)
            {
                float v = npc.Properties.TryGetValue(key, out var x) ? x : 0.5f;
                npc.Properties[key] = Math.Clamp(v + delta, 0f, 1f);
            }
        }
    }


    /// <summary>TALE S5-c (KAR-556): when NPCs last walked up unasked; in memory, cleared on load.</summary>
    public WalkUpRateBook WalkUps { get; } = new();


    /// <summary>
    /// TALE S5-c (KAR-556, plan §3.5b): may <paramref name="npc"/> walk up to the player with its
    /// request now (<see cref="AskRules"/> over the surfaced set, the NPC's trust, its request and
    /// the rate book)? Not while it cools down from a fight. Logical thread.
    /// </summary>
    public bool MayAsk(NpcSchedule npc, DateTime gameNow, bool requestQuestRunning)
    {
        if (npc == null || Confrontations.InCooldown(npc.NpcId, gameNow)) return false;
        var surfacing = Surfacing.Current;
        if (!surfacing.IsSurfaced(npc.NpcId, OpportunityKind.Request)) return false;
        var offer = FindPlayerOffer(npc.NpcId, gameNow);
        if (offer == null) return false;
        bool gated = PlayerRequests.Registry.Get(offer.Type) is { IsGated: true };
        float? trust = PlayerTrust.Knows(npc) ? PlayerTrust.Get(npc) : null;
        return AskRules.MayAsk(surfacing.Level, true, gated, trust,
            WalkUps.RateAllows(gameNow), WalkUps.AskedToday(npc.NpcId, gameNow), requestQuestRunning);
    }


    /// <summary>
    /// TALE S5-d (KAR-557, owner D4): the NPC's generated name, from the game's provider (the NPC's seed
    /// and the model it wears, <see cref="NpcNames"/>); empty without one. Never saved.
    /// </summary>
    public Func<NpcSchedule, string> NameProvider { get; set; }

    public string NameOf(NpcSchedule npc)
    {
        if (npc == null || NameProvider == null) return "";
        try { return NameProvider(npc) ?? ""; }
        catch (Exception e)
        {
            Warning($"TALE: the name of NPC {npc.NpcId}: {e.Message}");
            return "";
        }
    }


    /// <summary>
    /// TALE S5-d (plan §3.4): does the player know <paramref name="npc"/> for a hook - Trust[-1] at
    /// the recognised threshold, a favour either way, or its group at the connected standing?
    /// </summary>
    public bool KnowsForHook(NpcSchedule npc)
    {
        if (npc == null) return false;
        if (PlayerTrust.Knows(npc) && PlayerTrust.Get(npc) >= StandingThresholds.RecognisedLiked) return true;
        if (PlayerFavours.HasOwed(npc)) return true;
        return npc.GroupId >= 0 && GroupHasStanding(npc.ClusterIndex, npc.GroupId);
    }


    /// <summary>A group the player has standing with: at the connected standing.</summary>
    public bool GroupHasStanding(int clusterIndex, int groupId) =>
        groupId >= 0 && GetGroupStanding(clusterIndex, groupId).Standing >= StandingThresholds.ConnectedStanding;


    /// <summary>TALE S5-d: H1-H3 of a cluster now (<see cref="HookDetector"/>). Logical thread.</summary>
    public List<Hook> Hooks(int clusterIndex, DateTime gameNow)
    {
        var hooks = new List<Hook>();
        Func<int, bool> knows = id => KnowsForHook(GetSchedule(id));
        Func<int, bool> standing = g => GroupHasStanding(clusterIndex, g);
        Func<int, int> groupOf = id => GetSchedule(id)?.GroupId ?? -1;

        if (_liveSocial.TryGetValue(clusterIndex, out var live))
        {
            List<InteractionRequest> open;
            lock (live.Lock) open = live.Pool.Requests.Values.ToList();
            hooks.AddRange(HookDetector.Unclaimed(clusterIndex, open, knows,
                type => PlayerRequests.Registry.Get(type) != null, groupOf, gameNow));
        }
        hooks.AddRange(HookDetector.Pressure(Pressure.Active(gameNow).Where(p => p.ClusterIndex == clusterIndex),
            knows, standing));
        List<int> groupIds;
        lock (_loSocial)
            groupIds = _socialStates.TryGetValue(clusterIndex, out var social) ? social.Groups.Keys.ToList() : new List<int>();
        hooks.AddRange(HookDetector.War(clusterIndex, groupIds, GroupView, standing));
        return hooks;
    }


    /// <summary>
    /// TALE S5-d (plan §3.5c): the rumour <paramref name="speaker"/>, standing at
    /// <paramref name="speakerPosition"/>, would tell: one hook it knows about (<see cref="RumourChoice"/>),
    /// from Recognised on (§3.3). Names only people the player knows, and a place by
    /// <see cref="PlacePhrase"/>. <see cref="Rumour.None"/> otherwise. Logical thread.
    /// </summary>
    public Rumour RumourFor(NpcSchedule speaker, Vector3 speakerPosition, DateTime gameNow)
    {
        if (speaker == null) return Rumour.None;
        if (GetPlayerStanding(speaker.ClusterIndex, gameNow).Level < StandingLevel.Recognised) return Rumour.None;
        var hook = RumourChoice.Choose(speaker, Hooks(speaker.ClusterIndex, gameNow), id => GetSchedule(id)?.GroupId ?? -1);
        if (hook == null) return Rumour.None;

        var subjectNpc = hook.SubjectNpcId >= 0 ? GetSchedule(hook.SubjectNpcId) : null;
        string groupName(int g) => GetGroup(hook.ClusterIndex, g)?.Name ?? "";
        string subject = subjectNpc != null ? NameOf(subjectNpc) : groupName(hook.SubjectGroupId);
        if (string.IsNullOrEmpty(subject)) return Rumour.None;

        // Where: the hook's own place, else where the subject is (a group: its hangout).
        int locationId = hook.LocationId;
        if (locationId < 0 && subjectNpc != null) locationId = subjectNpc.CurrentLocationId;
        if (locationId < 0 && hook.SubjectGroupId >= 0)
            locationId = GroupView.Get(hook.ClusterIndex, hook.SubjectGroupId)?.HangoutLocationId ?? -1;
        var location = locationId >= 0 ? GetSpatialModel(hook.ClusterIndex)?.GetLocation(locationId) : null;
        string place = location != null ? PlacePhrase.Of(location, speakerPosition) : "around here";

        string group = hook.Kind switch
        {
            HookKind.Pressure => groupName(hook.OtherGroupId),
            HookKind.War => groupName(hook.OtherGroupId),
            _ => subjectNpc != null && subjectNpc.GroupId >= 0 ? groupName(subjectNpc.GroupId) : ""
        };
        if (hook.Kind == HookKind.War && string.IsNullOrEmpty(group)) return Rumour.None;
        if (hook.Kind == HookKind.Pressure && string.IsNullOrEmpty(group)) group = "some people";
        return new Rumour(hook.KindName, subject, place, group, hook);
    }


    /// <summary>
    /// TALE S5-a: the NPCs of a cluster its schedules put on the street at <paramref name="gameNow"/>
    /// (in transit or at a street segment, <see cref="NpcDensityCounter"/>'s "street"), where they are.
    /// The by-schedule side of the scan; everyone else is indoors.
    /// </summary>
    public List<OpportunityNpc> StreetNpcsBySchedule(int clusterIndex, DateTime gameNow)
    {
        var result = new List<OpportunityNpc>();
        var model = GetSpatialModel(clusterIndex);
        var npcs = GetNpcsInCluster(clusterIndex);
        var located = NpcDensityCounter.Locate(npcs, model, gameNow);
        for (int i = 0; i < npcs.Count; i++)
            if (located[i].Where == NpcWhereabouts.Street) result.Add(new OpportunityNpc(npcs[i].NpcId, located[i].Position));
        return result;
    }


    /** A role's definition, or null: the RoleRegistry's by default, settable by tests. */
    public Func<string, RoleDefinition> RoleOf = _roleOf;

    private static RoleDefinition _roleOf(string roleId)
    {
        try { return I.Get<RoleRegistry>().Get(roleId ?? ""); }
        catch (Exception) { return null; }   // no registry (bare tests), or no such role
    }


    /// <summary>TALE S3-a: the player accepted; null if the offer no longer holds (logical thread).</summary>
    public PlayerRequest AcceptPlayerOffer(int npcId, string type, DateTime gameNow) =>
        PlayerRequests.Accept(npcId, type, gameNow);

    /// <summary>TALE S3-a: the player said "Not now" (logical thread).</summary>
    public void DeclinePlayerOffer(int npcId, string type, DateTime gameNow) =>
        PlayerRequests.Decline(npcId, type, gameNow);

    /// <summary>TALE S3-a: the player delivered (logical thread).</summary>
    public bool CompletePlayerRequest(PlayerRequest request, DateTime gameNow) =>
        PlayerRequests.Complete(request, gameNow);

    /// <summary>TALE S3-a: the deadline passed or the player gave up (logical thread).</summary>
    public bool FailPlayerRequest(PlayerRequest request, DateTime gameNow) =>
        PlayerRequests.Fail(request, gameNow);


    /// <summary>TALE S1-b: the player did <paramref name="interactionId"/> to the NPC (logical thread).</summary>
    public PlayerInteractionResult ApplyPlayerInteraction(int npcId, string interactionId, DateTime gameNow,
        float cashPaid = 0f)
        => PlayerInteractions.Apply(npcId, interactionId, gameNow, cashPaid);


    /// <summary>TALE S1-b: a bystander saw the player do it to the victim (logical thread).</summary>
    public PlayerInteractionResult ApplyWitnessedPlayerInteraction(int witnessId, int victimId,
        string interactionId, DateTime gameNow, float distance)
        => PlayerInteractions.ApplyWitnessed(witnessId, victimId, interactionId, gameNow, distance);


    /// <summary>TALE S1-d: a world action of the player, to the victim and its witnesses (logical thread).</summary>
    public PlayerActionReport ReportPlayerAction(int victimId, string interactionId, Vector3 at, DateTime gameNow,
        IEnumerable<(int NpcId, Vector3 Position)> candidates, Func<int, Vector3, bool> lineOfSight = null,
        float cashPaid = 0f)
        => PlayerInteractions.Report(victimId, interactionId, at, gameNow, candidates, lineOfSight, cashPaid);


    private int _unflaggedPlayerContacts;

    /// <summary>
    /// How many schedules were found known to the player but not flagged
    /// (each is warned about and flagged). Nonzero means a writer of Trust[-1]
    /// or player_fact.* bypassed MarkPlayerContact.
    /// </summary>
    public int UnflaggedPlayerContacts => _unflaggedPlayerContacts;

    private void _checkPlayerFlag(NpcSchedule schedule)
    {
        if (schedule.HasPlayerDeviation || !schedule.IsKnownToPlayer) return;
        Interlocked.Increment(ref _unflaggedPlayerContacts);
        Warning(_dc, $"NPC {schedule.NpcId} is known to the player (Trust[-1] or player_fact.*) "
                     + "but was never marked; marking it now. Its writer must call MarkPlayerContact.");
        MarkPlayerContact(schedule);
    }


    public NpcSchedule GetSchedule(int npcId)
    {
        return _schedules.GetValueOrDefault(npcId);
    }


    public IReadOnlyDictionary<int, NpcSchedule> AllSchedules => _schedules;


    /// <summary>
    /// Get all NPC schedules whose current position falls in the given fragment.
    /// Used by TaleSpawnOperator to decide which NPCs to materialize.
    /// Uses CurrentWorldPosition (the current location's entry position, or where
    /// the entity last stood when it was dematerialised), else HomePosition.
    /// This is where the NPC is, not which fragment owns its entity: despawn
    /// follows the owner (TaleEntityOwnership), never this bucket.
    /// </summary>
    public List<NpcSchedule> GetNpcsInFragment(Index3 idxFragment)
    {
        var result = new List<NpcSchedule>();
        foreach (var kvp in _schedules)
        {
            var npc = kvp.Value;
            if (_outOfWorld(kvp.Key)) continue;   // KAR-525: held, KAR-611: dead - not in the world
            // Use current world position if set, otherwise use home position
            Vector3 checkPos = npc.CurrentWorldPosition != Vector3.Zero ? npc.CurrentWorldPosition : npc.HomePosition;
            var npcFragment = Fragment.PosToIndex3(checkPos);
            if (npcFragment.I == idxFragment.I && npcFragment.K == idxFragment.K)
            {
                result.Add(npc);
            }
        }
        return result;
    }


    /// <summary>
    /// Get all deviated NPCs for a given cluster (for persistence).
    /// </summary>
    public List<NpcSchedule> GetDeviatedNpcs(int clusterIndex)
    {
        var result = new List<NpcSchedule>();
        foreach (var kvp in _schedules)
        {
            if (kvp.Value.ClusterIndex == clusterIndex && kvp.Value.HasPlayerDeviation)
            {
                result.Add(kvp.Value);
            }
        }
        return result;
    }


    /// <summary>
    /// Get all deviated NPCs across all clusters (for save).
    /// </summary>
    public List<NpcSchedule> GetAllDeviatedNpcs()
    {
        var result = new List<NpcSchedule>();
        foreach (var kvp in _schedules)
        {
            _checkPlayerFlag(kvp.Value);
            if (kvp.Value.HasPlayerDeviation)
            {
                result.Add(kvp.Value);
            }
        }
        return result;
    }


    /// <summary>
    /// Get the deviation skip mask for a cluster. The returned set is a
    /// snapshot: never modify it.
    /// </summary>
    public HashSet<int> GetDeviationSkipMask(int clusterIndex)
    {
        return _deviationSkipMasks.GetValueOrDefault(clusterIndex);
    }

    #endregion


    #region Materialization Tracking

    public bool IsMaterialized(int npcId) => _materializedNpcIds.ContainsKey(npcId);

    public void SetMaterialized(int npcId) => _materializedNpcIds[npcId] = 0;

    public void SetDematerialized(int npcId) => _materializedNpcIds.TryRemove(npcId, out _);


    /// <summary>
    /// TALE S0 W3: an NPC's entity is gone (its owner fragment unloaded, or the
    /// wiper took it). Records where the entity last stood, when known, so the
    /// NPC is bucketed there, and clears the materialised flag. It never removes
    /// the schedule: Trust[-1] and player_fact.* survive.
    /// </summary>
    public void OnNpcDematerialized(int npcId, Vector3? worldPos)
    {
        if (_schedules.TryGetValue(npcId, out var schedule))
        {
            if (worldPos.HasValue)
                schedule.CurrentWorldPosition = worldPos.Value;
            _checkPlayerFlag(schedule);
        }
        _tier2NpcIds.TryRemove(npcId, out _);
        SetDematerialized(npcId);
    }


    /*
     * Tier 2 (an entity kept alive with a frozen strategy after despawn) is
     * unused since S0 W3 (KAR-447): the only path that entered it,
     * TaleSpawnOperator.TerminateCharacters, never ran, because TALE NPCs are
     * never despawned by distance. These members stay for a later stage to
     * remove or revive.
     */

    /// <summary>
    /// Check if an NPC is currently in Tier 2 (noticed but with frozen strategy).
    /// </summary>
    public bool IsTier2(int npcId) => _tier2NpcIds.ContainsKey(npcId);

    /// <summary>
    /// Demote an NPC to Tier 2: entity stays alive but strategy is frozen.
    /// </summary>
    public void SetTier2(int npcId) => _tier2NpcIds[npcId] = 0;

    /// <summary>
    /// Clear Tier 2 flag when promoting back to Tier 1 or destroying.
    /// </summary>
    public void ClearTier2(int npcId) => _tier2NpcIds.TryRemove(npcId, out _);

    /// <summary>
    /// True iff a schedule with this id is still tracked. Cheap guard for callers
    /// (e.g. quest steps) that hold an NpcId across time and need to know whether
    /// the NPC has been forgotten / re-randomized.
    /// </summary>
    public bool IsScheduleAlive(int npcId) => _schedules.ContainsKey(npcId);

    /// <summary>
    /// A 30-minute wall-clock window for <see cref="HasRecentConversation"/>.
    /// Unused since S0 W3 (KAR-447): the decay path that read it, which would
    /// have forgotten NPCs the player talked to, was dead code and is removed.
    /// </summary>
    public const double ConversationMemorySeconds = 1800.0;

    /// <summary>
    /// Stamp <see cref="NpcSchedule.LastConversationTime"/> to UtcNow.
    /// Called from the Tale*Behavior.OnAction methods every time the player
    /// initiates a conversation. No-op if NPC unknown.
    ///
    /// This used to double as an anti-spam cooldown; that gate has been removed.
    /// It is a memory signal only; nothing in the game decides on it since
    /// S0 W3 removed the decay path.
    /// </summary>
    public void RecordConversation(int npcId)
    {
        if (_schedules.TryGetValue(npcId, out var schedule))
            schedule.LastConversationTime = DateTime.UtcNow;
    }

    /// <summary>
    /// Returns true if the player has talked to this NPC within the last
    /// <paramref name="withinSeconds"/> real seconds. The window is per-callsite
    /// policy; the canonical default is <see cref="ConversationMemorySeconds"/>.
    /// Returns false for unknown NPCs and for NPCs that have never been talked to.
    /// </summary>
    public bool HasRecentConversation(int npcId, double withinSeconds)
    {
        if (!_schedules.TryGetValue(npcId, out var schedule)) return false;
        if (schedule.LastConversationTime == DateTime.MinValue) return false;
        return (DateTime.UtcNow - schedule.LastConversationTime).TotalSeconds
               < withinSeconds;
    }

    #endregion


    #region Storylet Advancement

    /// <summary>
    /// Advance an NPC to its next storylet. Called when the entity strategy
    /// completes its current verb sequence, or when an NPC is first spawned
    /// and needs its current activity.
    ///
    /// Time randomization (±5 minutes per NPC per step) ensures workers don't all
    /// arrive/depart at exact scheduled times — more realistic scheduling variation.
    /// </summary>
    public StoryletDefinition AdvanceNpc(int npcId, DateTime gameNow)
        => _advanceNpc(npcId, gameNow, applyGroupVerbs: true);


    private StoryletDefinition _advanceNpc(int npcId, DateTime gameNow, bool applyGroupVerbs,
        bool runSocialRules = true)
    {
        if (!_schedules.TryGetValue(npcId, out var npc)) return null;
        if (_outOfWorld(npcId)) return null;   // KAR-525: frozen while held; KAR-611: dead

        // Apply postconditions from the completed storylet
        string previousStorylet = npc.CurrentStorylet;
        if (previousStorylet != null)
        {
            _deltasBuffer ??= new ConcurrentDictionary<string, float>();
            float previousDuration = (float)(npc.CurrentEnd - npc.CurrentStart).TotalMinutes;
            var prevDef = _library.GetById(previousStorylet);
            if (prevDef != null)
                _selector.ApplyPostconditions(npc, prevDef, previousDuration, _deltasBuffer);
            else
                _selector.ApplyPostconditions(npc, previousStorylet, previousDuration, _deltasBuffer);

            // TALE-SOCIAL Phase E4: fire the completed storylet's group verb
            // (form/join/leave), e.g. form_gang founding a criminal group.
            if (applyGroupVerbs && prevDef?.GroupAction != null)
                _applyGroupVerb(npc, prevDef.GroupAction, gameNow);
        }

        /*
         * Select the next storylet. In a populated cluster through the shared rules
         * (S2b-b): a forced storylet, then a pending interrupt, then a paused arc, then
         * routine. The populate warm-up and clusters without live state select routine only.
         */
        LiveSocial live = null;
        if (runSocialRules && LiveSocialRules) _liveSocial.TryGetValue(npc.ClusterIndex, out live);

        StoryletDefinition next;
        try
        {
            if (live != null)
            {
                lock (live.Lock)
                lock (_loSocial)
                {
                    next = live.Rules.SelectNext(npc, previousStorylet, gameNow, 0).Next;
                }
            }
            else if (runSocialRules && LiveSocialRules)
            {
                /*
                 * No live state (an NPC registered outside a populated cluster): still the
                 * shared selection order, so a pending interrupt or paused arc is honoured
                 * (S2b-d). Without one it is routine selection, as before.
                 */
                _orphanRules ??= new TaleSocialRules(_library, _selector, new InteractionPool(),
                    new NullEventLogger(), metrics: null)
                {
                    Groups = _groupAggregates,
                    NpcLookup = id => _schedules.GetValueOrDefault(id)
                };
                lock (_orphanRules)
                lock (_loSocial)
                {
                    next = _orphanRules.SelectNext(npc, previousStorylet, gameNow, 0).Next;
                }
            }
            else
            {
                next = _selector.SelectNext(npc, gameNow, _groupAggregates);
            }
        }
        catch (InvalidOperationException ex)
        {
            Warning(_dc, $"StoryletSelector failed for npc={npc.NpcId} role={npc.Role}: {ex.Message}. " +
                    $"Using fallback stay at current location.");
            return null; // Can't advance this NPC
        }

        if (next == null)
        {
            Warning(_dc, $"SelectNext returned null for npc={npc.NpcId} role={npc.Role}. " +
                    $"Using fallback stay at current location.");
            return null; // Can't advance this NPC
        }

        npc.ScheduleStep++;
        npc.LastAdvanceTime = gameNow;

        // Resolve destination
        int destination = ResolveLocation(npc, next);

        // Compute travel time from spatial model
        float travelMinutes = 0f;
        if (_spatialModels.TryGetValue(npc.ClusterIndex, out var spatialModel) && spatialModel != null)
        {
            travelMinutes = spatialModel.GetTravelTime(npc.CurrentLocationId, destination);
        }

        // Determine duration (per NPC and step, independent of other NPCs)
        float durationMinutes = next.GetDuration(
            builtin.tools.RandomSource.Mixed(npc.NpcId.ToString() + "-dur-" + npc.ScheduleStep));

        // Time randomization: ±5 minutes per NPC per schedule step
        // E.g., worker scheduled to arrive at 8:00 might arrive at 7:55-8:05
        var timeRng = builtin.tools.RandomSource.Mixed(npc.NpcId.ToString() + "-time-" + npc.ScheduleStep);
        int timeOffsetMinutes = timeRng.GetInt(11) - 5; // ±5 minutes: 0-10 becomes -5 to 5
        DateTime actualStart = gameNow + TimeSpan.FromMinutes(travelMinutes + timeOffsetMinutes);

        // Populate transit phase if travel needed
        if (travelMinutes > 0)
        {
            npc.IsInTransit = true;
            npc.TransitFromLocationId = npc.CurrentLocationId; // capture BEFORE overwrite
            npc.TransitToLocationId = destination;
            npc.TransitStart = gameNow;
            npc.TransitEnd = gameNow + TimeSpan.FromMinutes(travelMinutes);
        }
        else
        {
            npc.IsInTransit = false;
        }

        // Update NPC state
        npc.CurrentStorylet = next.Id;
        npc.CurrentLocationId = destination;
        npc.CurrentStart = actualStart;
        npc.CurrentEnd = actualStart + TimeSpan.FromMinutes(durationMinutes);

        // Update current world position from location: where this NPC stands
        // (PositionAt uses the same entry position), so fragment bucketing in
        // GetNpcsInFragment agrees with where the entity appears.
        if (_spatialModels.TryGetValue(npc.ClusterIndex, out spatialModel) && spatialModel != null)
        {
            var loc = spatialModel.GetLocation(destination);
            if (loc != null)
                npc.CurrentWorldPosition = loc.EntryPositionFor(npc.NpcId);
        }

        if (live != null)
        {
            _runArrival(live, npc, next, destination, gameNow, spatialModel);
        }

        return next;
    }


    /*
     * S2b-c (KAR-488): an encounter the social tick lets happen (RuntimeSocialEvolver) runs
     * the shared encounter rules: each side may claim a request, and each side's storylet's
     * conditional postconditions may force an escalation and interrupt the partner.
     *
     * Queued here and run by TickLiveSocial a few per frame, in order, at the encounter's
     * time. Measured at 4095 NPCs (Ufyo), a claim walks ~750 open requests, ~32 us per
     * encounter and ~50 encounters per social tick: run inline that doubled TickEncounters
     * to 4.9 ms p99. An index by request type would claim a different request first than
     * the DES does, which changes every bake.
     */
    public void OnLiveEncounter(int clusterIndex, NpcSchedule a, NpcSchedule b, DateTime time,
        GroupRelationRules.EncounterContext? context = null)
    {
        if (a == null || b == null) return;
        if (!_liveSocial.TryGetValue(clusterIndex, out var live)) return;
        lock (live.Lock)
        {
            live.PendingEncounters.Enqueue((a, b, time, context));
        }
    }


    /** How many NPCs the hourly close-tie pass (S2) looks at per TickLiveSocial call and cluster. */
    public int NetworkScanBudget = 512;


    /** How many queued encounters TickLiveSocial runs per call and cluster. */
    public int EncountersPerTick = 4;


    /*
     * S2b-c: the social frame's request housekeeping for every populated cluster. Expired
     * requests are purged on every call; at each day boundary the day is resolved as in the
     * DES (unclaimed requests a capable role exists for are fulfilled abstractly), and the
     * arrival encounter model forgets the day's pairs and presence older than two hours.
     */
    public void TickLiveSocial(DateTime gameNow) => TickLiveSocial(gameNow, EncountersPerTick);


    public void TickLiveSocial(DateTime gameNow, int encounterBudget)
    {
        _lastSocialTickTime = gameNow;
        foreach (var (clusterIndex, live) in _liveSocial)
        {
            lock (live.Lock)
            {
                if (live.PendingEncounters.Count > 0)
                {
                    lock (_loSocial)
                    {
                        for (int i = 0; i < encounterBudget && live.PendingEncounters.Count > 0; i++)
                        {
                            var (a, b, time, context) = live.PendingEncounters.Dequeue();
                            live.Rules.ClaimRequests(a, time, 0);
                            live.Rules.ClaimRequests(b, time, 0);
                            live.Rules.ApplyEncounterConditionals(a, b, time, 0, context);
                            _gossip(a, b, time, new Random(_gossipSeed(a.NpcId, b.NpcId, time)));
                            _sideLeak(a, b, time);
                        }
                    }
                }

                if (live.ResolvedDay == DateTime.MinValue)
                {
                    live.ResolvedDay = gameNow.Date;
                }
                else if (gameNow.Date != live.ResolvedDay)
                {
                    live.ResolvedDay = gameNow.Date;
                    int day = (int)(gameNow.Date - new DateTime(2000, 1, 1)).TotalDays;
                    var rng = new Random(unchecked(clusterIndex * 73856093 ^ day * 19349663));
                    live.Rules.ResolveDaily(gameNow.Date, day,
                        GetNpcsInCluster(clusterIndex), CapableRolesOf, rng);
                    live.Encounters.ClearDailyDedup();
                }
                live.Pool.PurgeExpired(gameNow);
                live.Encounters.ClearBefore(gameNow.AddHours(-2));

                /*
                 * S2 (owner, 2026-11-23): once a game hour, everyone with something to tell
                 * tells its closest ties, no chance meeting needed - phones and social media.
                 */
                long hourNow = gameNow.Ticks / TimeSpan.TicksPerHour;
                if (hourNow != live.NetworkHour)
                {
                    live.NetworkHour = hourNow;
                    live.NetworkCursor = 0;
                    if (gameNow.Date != live.ToldDay)
                    {
                        live.ToldDay = gameNow.Date;
                        live.ToldToday.Clear();
                    }
                }

                /*
                 * The pass walks the city in slices of NetworkScanBudget NPCs per call, like the
                 * background tick: in one go it took 1.5 ms median at 4095 NPCs (KAR-499).
                 */
                var ids = GetNpcIdsInCluster(clusterIndex);
                if (live.NetworkCursor < ids.Count)
                {
                    int end = Math.Min(ids.Count, live.NetworkCursor + NetworkScanBudget);
                    lock (_loSocial)
                    {
                        for (int i = live.NetworkCursor; i < end; i++)
                        {
                            if (!_schedules.TryGetValue(ids[i], out var teller)) continue;
                            PlayerGossip.TellCloseTies(teller, id => _schedules.TryGetValue(id, out var n) ? n : null,
                                gameNow, (t, l) => new Random(_gossipSeed(t, l, gameNow)), live.ToldToday);
                        }
                    }
                    live.NetworkCursor = end;
                }
            }
        }
    }


    /*
     * TALE S5-e1b (KAR-563, plan §11.5): a member of a group whose asker holds the secret of the
     * player's deed meets a member of a group at war with its own - the deed may leak. The group holds
     * the secret, not the asker alone: measured live in Ufyo, a single asker met a rival member within
     * seven days in 13 % of cases, a whole group in half of them. Its own source (not the gossip's), so
     * the gossip's draws do not move; it draws only when such a meeting finds a secret. Live encounters
     * of the social tick only: on the logical thread, where trust may be written. Caller holds the
     * cluster lock and _loSocial.
     */
    private void _sideLeak(NpcSchedule a, NpcSchedule b, DateTime time)
    {
        if (a.GroupId < 0 || b.GroupId < 0 || a.GroupId == b.GroupId) return;
        if (!_socialStates.TryGetValue(a.ClusterIndex, out var social)) return;
        float tension = social.Relations.Get(a.GroupId, b.GroupId, time).Tension;
        if (tension < GroupAggregate.RivalTension) return;
        Random rng = null;
        foreach (var (teller, partner) in new[] { (a, b), (b, a) })
        {
            var holder = _secretHolderOf(social, teller.GroupId, time);
            if (holder == null) continue;
            rng ??= new Random(_gossipSeed(a.NpcId, b.NpcId, time) ^ 0x51DE5);
            if (SideRules.Leaks(holder, teller.GroupId, partner.GroupId, tension, time, rng, LeakChance))
                FoundOut(holder, partner.GroupId, time);
        }
    }


    /* The member of the group holding a secret of the player's (the lowest id), or null. */
    private NpcSchedule _secretHolderOf(ClusterSocialState social, int groupId, DateTime time)
    {
        if (!social.Groups.TryGetValue(groupId, out var group)) return null;
        NpcSchedule best = null;
        foreach (int id in group.MemberIds)
        {
            if (_schedules.TryGetValue(id, out var m) && SideRules.HoldsSecret(m, time) && (best == null || id < best.NpcId))
                best = m;
        }
        return best;
    }


    /// <summary>
    /// TALE S5-e2 (KAR-564, plan §11.4): <paramref name="npcId"/> starts <paramref name="storyletId"/>
    /// next, replacing what it does - set as an interrupt and announced (OnInterruptSet), as the rules
    /// announce theirs; a bare ArcStack.SetInterrupt reaches no materialised NPC. False when the NPC or
    /// the storylet is unknown, or its role may not run it. Logical thread.
    /// </summary>
    public bool InterruptNpc(int npcId, string storyletId, DateTime gameNow, int locationId = -1)
    {
        if (!_schedules.TryGetValue(npcId, out var npc) || string.IsNullOrEmpty(storyletId)) return false;
        var storylet = _library?.GetById(storyletId);
        if (storylet == null || (storylet.Roles != null && storylet.Roles.Length > 0
                                 && !Array.Exists(storylet.Roles, r => string.Equals(r, npc.Role, StringComparison.OrdinalIgnoreCase))))
            return false;
        lock (_loSocial)
        {
            npc.ArcStack.SetInterrupt(storyletId, InterruptScope.Replace, gameNow, locationId);
        }
        Trace(_dc, $"S5-e: npc={npcId} starts {storyletId} next");
        OnInterruptSet?.Invoke(npcId);
        return true;
    }


    /// <summary>
    /// TALE S5-e3 (KAR-565, plan §11.2): whom <paramref name="asker"/> wants taught a lesson - a member of
    /// <paramref name="rivalGroupId"/> with a schedule, not held: one the player knows first (a name the
    /// player has met, §3.5d), then the one the asker trusts least (no entry counts 0), then the lower id.
    /// </summary>
    public NpcSchedule SideTargetOf(NpcSchedule asker, int rivalGroupId)
    {
        var group = GetGroup(asker?.ClusterIndex ?? -1, rivalGroupId);
        if (group == null) return null;
        NpcSchedule best = null;
        foreach (int id in group.MemberIds.ToList())
        {
            if (!_schedules.TryGetValue(id, out var m) || _outOfWorld(id)) continue;
            if (best == null || SideRules.TargetBefore(m, best, asker)) best = m;
        }
        return best;
    }


    /// <summary>
    /// TALE S5-e3: (npc, interaction id) after the player's interaction applied to it - a punch, a fight
    /// won. Raised by PlayerInteractions.Apply on the logical thread.
    /// </summary>
    public event Action<int, string> PlayerInteracted;

    internal void RaisePlayerInteracted(int npcId, string interactionId)
    {
        try { PlayerInteracted?.Invoke(npcId, interactionId); }
        catch (Exception e) { Warning(_dc, $"S5-e: a PlayerInteracted handler failed: {e.Message}"); }
    }


    /// <summary>S5-e1b: the chance a secret leaks per encounter with a rival member (SideRules.LeakChance; tunable, tests).</summary>
    public float LeakChance { get; set; } = SideRules.LeakChance;


    /// <summary>
    /// TALE S5-e1b: <paramref name="rivalGroupId"/> found out that the player acted for
    /// <paramref name="holder"/>'s group. Every member of it who knows the player gets
    /// <see cref="SideRules.FoundOutInteraction"/> (through ApplyPlayerInteraction, rule 6da1a279), and
    /// the secret is cleared: one deed is found out once. Raises <see cref="SideFoundOut"/>. Returns how
    /// many members paid it. Logical thread.
    /// </summary>
    public int FoundOut(NpcSchedule holder, int rivalGroupId, DateTime gameNow)
    {
        if (holder == null) return 0;
        holder.Properties?.Remove(SideRules.FactSidedDay);
        var rival = GetGroup(holder.ClusterIndex, rivalGroupId);
        int count = 0;
        if (rival != null)
        {
            foreach (int id in rival.MemberIds.ToList())
            {
                if (!_schedules.TryGetValue(id, out var member) || !PlayerTrust.Knows(member)) continue;
                if (ApplyPlayerInteraction(id, SideRules.FoundOutInteraction, gameNow).Applied) count++;
            }
        }
        Trace(_dc, $"S5-e: group {rivalGroupId} found out the player worked for npc={holder.NpcId}'s group; {count} member(s) turned");
        try { SideFoundOut?.Invoke(holder.NpcId, rivalGroupId, count); }
        catch (Exception e) { Warning(_dc, $"S5-e: a SideFoundOut handler failed: {e.Message}"); }
        return count;
    }


    /// <summary>S5-e1b: (asker, rival group, members who turned) when a deed is found out. Logical thread.</summary>
    public event Action<int, int, int> SideFoundOut;


    /** Which roles can fulfil a request type, for day resolution; the RoleRegistry's by default, settable by tests. */
    internal Func<string, HashSet<string>> CapableRolesOf = _capableRoles;


    /*
     * TALE S2 (KAR-497): an encounter passes on opinions of the player (PlayerGossip), with
     * each side's own trust in the other - after the encounter's trust change. Caller holds
     * the cluster lock and _loSocial.
     */
    private static void _gossip(NpcSchedule a, NpcSchedule b, DateTime time, Random rng)
    {
        float trustAB = a.Trust != null && a.Trust.TryGetValue(b.NpcId, out float tab) ? tab : 0f;
        float trustBA = b.Trust != null && b.Trust.TryGetValue(a.NpcId, out float tba) ? tba : 0f;
        PlayerGossip.Exchange(a, b, trustAB, trustBA, time, rng);
    }


    /** The social tick's gossip source: from the queued pair and time (the tick index is not queued). */
    private static int _gossipSeed(int a, int b, DateTime time)
    {
        long pair = RelationshipTracker.PairKey(a, b);
        ulong z = (ulong)pair ^ (ulong)time.Ticks ^ 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)(z ^ (z >> 31));
    }


    private static HashSet<string> _capableRoles(string requestType)
    {
        var capable = new HashSet<string>();
        RoleRegistry registry;
        try { registry = I.Get<RoleRegistry>(); }
        catch (Exception) { return capable; }   // no registry (bare tests): nothing resolves abstractly
        foreach (var roleId in registry.GetKeys())
        {
            var roleDef = registry.Get(roleId);
            if (roleDef?.FulfillableRequestTypes?.Contains(requestType) ?? false)
                capable.Add(roleId);
        }
        return capable;
    }


    /*
     * S2b-b: what happens when an NPC arrives, as in the DES's node arrival: the request its
     * new storylet emits, its presence at the destination, and the encounters it has there -
     * by the DES's encounter model (probability by location type and overlap, daily pair
     * dedup), with claims in both directions. The partner may be the claimer: a threatener
     * arrives and emits, the target already standing there claims it and flees.
     */
    private void _runArrival(LiveSocial live, NpcSchedule npc, StoryletDefinition next, int destination,
        DateTime gameNow, SpatialModel spatialModel)
    {
        string locationType = spatialModel?.GetLocation(destination)?.Type ?? "street_segment";

        // Per NPC and step, so the outcome does not depend on what other NPCs do.
        var rng = new Random(unchecked(npc.NpcId * 7919 + npc.ScheduleStep * 104729));

        lock (live.Lock)
        {
            live.Rules.EmitRequest(npc, next, destination, gameNow, 0);
            live.Encounters.RegisterPresence(npc.NpcId, destination, npc.CurrentStart, npc.CurrentEnd);

            var encounters = live.Encounters.CheckEncounters(
                npc.NpcId, destination, npc.CurrentStart, npc.CurrentEnd, locationType, rng);
            foreach (var (otherId, time) in encounters)
            {
                if (!_schedules.TryGetValue(otherId, out var partner)) continue;
                lock (_loSocial)
                {
                    live.Rules.ClaimRequests(npc, time, 0);
                    live.Rules.ClaimRequests(partner, time, 0);
                    // After CheckEncounters' draws, so gossip does not change who meets.
                    _gossip(npc, partner, time, rng);
                }
            }
        }
    }

    
    /// <summary>
    /// Get the current storylet definition for an NPC without advancing.
    /// </summary>
    public StoryletDefinition GetCurrentStorylet(int npcId)
    {
        if (!_schedules.TryGetValue(npcId, out var npc)) return null;
        if (npc.CurrentStorylet == null) return null;
        return _library.GetById(npc.CurrentStorylet);
    }


    /// <summary>
    /// Get the world position for an NPC at a given game time.
    /// </summary>
    public Vector3 GetWorldPosition(int npcId, DateTime gameNow)
    {
        if (!_schedules.TryGetValue(npcId, out var npc)) return Vector3.Zero;
        var spatialModel = _spatialModels.TryGetValue(npc.ClusterIndex, out var model) ? model : null;
        return npc.PositionAt(gameNow, spatialModel);
    }


    /// <summary>
    /// Test seam: install a cluster's spatial model without PopulateCluster
    /// (which needs a generated ClusterDesc).
    /// </summary>
    internal void SetSpatialModelForTests(int clusterIndex, SpatialModel spatialModel)
    {
        _spatialModels[clusterIndex] = spatialModel;
    }


    /// <summary>
    /// Get the spatial model for a cluster.
    /// </summary>
    public SpatialModel GetSpatialModel(int clusterIndex)
    {
        return _spatialModels.TryGetValue(clusterIndex, out var model) ? model : null;
    }

    #endregion


    #region Background Tick (S0 W5)

    /// <summary>Most AdvanceNpc steps one catch-up takes before it resyncs at now.</summary>
    public const int MaxCatchUpSteps = 32;

    /// <summary>A schedule further behind than this is resynced with one step at now.</summary>
    public static readonly TimeSpan MaxCatchUpLag = TimeSpan.FromHours(24);

    /// <summary>How long a schedule whose selection failed waits before the tick retries it.</summary>
    public static readonly TimeSpan FailedAdvanceBackoff = TimeSpan.FromMinutes(10);

    /*
     * Only the logical thread runs the tick, so its cursor and the backoff
     * table need no lock. Spawn workers advance only materialised NPCs, which
     * the tick skips; SetMaterialized happens on the logical thread before
     * a worker starts.
     */
    private int _tickClusterIndex = int.MinValue;
    private int _tickNpcPos;
    private readonly Dictionary<int, DateTime> _advanceBackoff = new();


    /// <summary>
    /// Advance the schedules no entity runs (Tier 3) of all populated
    /// clusters to <paramref name="now"/>, a slice per call: a cursor walks the
    /// clusters and their NPCs and stops after <paramref name="scanBudget"/>
    /// schedules looked at or <paramref name="advanceBudget"/> advanced. Call it
    /// every logical frame. Each schedule steps at the end of its storylets
    /// (event time), so the result does not depend on how often this runs.
    /// </summary>
    public AbstractTickStats AdvanceAbstractSchedules(DateTime now, int scanBudget = 512, int advanceBudget = 16)
    {
        var stats = new AbstractTickStats();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();

        var clusters = GetPopulatedClusters();
        if (clusters.Count > 0)
        {
            // Resume at the cursor's cluster, or the next one if it went away.
            int ci = clusters.FindIndex(c => c >= _tickClusterIndex);
            if (ci < 0) ci = 0;
            if (clusters[ci] != _tickClusterIndex) _tickNpcPos = 0;

            int clustersEntered = 0;
            while (stats.Scanned < scanBudget && stats.Advanced < advanceBudget)
            {
                int clusterIndex = clusters[ci];
                _tickClusterIndex = clusterIndex;
                var ids = GetNpcIdsInCluster(clusterIndex);
                if (_tickNpcPos >= ids.Count)
                {
                    // Past this cluster's end: on to the next. A full lap with
                    // nothing left to scan ends the slice.
                    if (++clustersEntered > clusters.Count) break;
                    ci = (ci + 1) % clusters.Count;
                    _tickClusterIndex = clusters[ci];
                    _tickNpcPos = 0;
                    continue;
                }

                int npcId = ids[_tickNpcPos++];
                _catchUpNpc(npcId, now, stats);
            }
        }

        stats.ElapsedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return stats;
    }


    /// <summary>
    /// Advance every Tier-3 schedule of one cluster to <paramref name="now"/>,
    /// without a budget. Run before anything reads the cluster's current
    /// locations (the encounter tick).
    /// </summary>
    public AbstractTickStats CatchUpCluster(int clusterIndex, DateTime now)
    {
        var stats = new AbstractTickStats();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (int npcId in GetNpcIdsInCluster(clusterIndex))
        {
            _catchUpNpc(npcId, now, stats);
        }
        stats.ElapsedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return stats;
    }


    private void _catchUpNpc(int npcId, DateTime now, AbstractTickStats stats)
    {
        stats.Scanned++;
        if (!_schedules.TryGetValue(npcId, out var npc)) return;
        if (_materializedNpcIds.ContainsKey(npcId))
        {
            stats.SkippedMaterialised++;
            return;
        }
        /*
         * S2b-d: a pending interrupt counts as an ended storylet, stepped at the time it was
         * set (not before the last step: the monotonic guard below).
         */
        bool interrupted = npc.ArcStack.HasPendingInterrupt;
        if (npc.CurrentEnd > now && !interrupted) return;
        if (_advanceBackoff.TryGetValue(npcId, out var retryAt))
        {
            if (now < retryAt) return;
            _advanceBackoff.Remove(npcId);
        }

        stats.Advanced++;

        if (!interrupted && now - npc.CurrentEnd > MaxCatchUpLag)
        {
            // Game time jumped (a pause, a load): don't replay a day per NPC.
            stats.Resynced++;
            _advanceOrBackOff(npc, now, now, stats);
            return;
        }

        int steps = 0;
        while (npc.CurrentEnd <= now || npc.ArcStack.HasPendingInterrupt)
        {
            if (steps == MaxCatchUpSteps)
            {
                stats.Capped++;
                _advanceOrBackOff(npc, now, now, stats);
                return;
            }

            // Step where the storylet ended, but strictly after the last step:
            // a short storylet with negative jitter can end before it started.
            /*
             * A pending interrupt is stepped at the time it was set - never earlier, even when
             * the storylet ended before it and the tick had not got to it yet (KAR-490): the
             * selection would take the interrupt there, before it existed, and the catch-up
             * would run on past it.
             */
            DateTime evt = npc.ArcStack.HasPendingInterrupt
                ? npc.ArcStack.PendingInterruptAt
                : npc.CurrentEnd;
            DateTime notBefore = npc.LastAdvanceTime + TimeSpan.FromMinutes(1);
            if (evt < notBefore) evt = notBefore;
            if (evt > now) return;

            if (!_advanceOrBackOff(npc, evt, now, stats)) return;
            steps++;
        }
    }


    private bool _advanceOrBackOff(NpcSchedule npc, DateTime evt, DateTime now, AbstractTickStats stats)
    {
        if (_advanceNpc(npc.NpcId, evt, applyGroupVerbs: true) == null)
        {
            // Selection keeps failing for some schedules; don't retry (and
            // warn) every slice.
            stats.BackedOff++;
            _advanceBackoff[npc.NpcId] = now + FailedAdvanceBackoff;
            return false;
        }
        stats.Steps++;
        return true;
    }

    #endregion


    #region Location Resolution

    private int ResolveLocation(NpcSchedule npc, StoryletDefinition storylet)
    {
        // Null safety: if no storylet selected, use current location
        if (storylet == null)
        {
            Warning(_dc, $"ResolveLocation received null storylet for npc={npc.NpcId} role={npc.Role}, " +
                    $"using currentLoc={npc.CurrentLocationId}.");
            return npc.CurrentLocationId;
        }

        var locType = storylet.ResolveLocationType();
        int resolved = locType switch
        {
            StoryletLocationType.Home => npc.HomeLocationId,
            StoryletLocationType.Workplace => npc.WorkplaceLocationId,
            StoryletLocationType.SocialVenue => ResolveSocialVenue(npc),
            StoryletLocationType.EatVenue => ResolveEatVenue(npc),
            StoryletLocationType.Street => ResolveStreet(npc),
            StoryletLocationType.RivalHangout or StoryletLocationType.RequestLocation
                => StoryletSelector.ResolveGroupLocation(locType, npc, _groupAggregates),
            _ => npc.CurrentLocationId
        };

        if (resolved < 0)
        {
            Warning(_dc, $"ResolveLocation fallback for npc={npc.NpcId} role={npc.Role} " +
                    $"storylet={storylet.Id} locType={locType}: resolved={resolved}, using currentLoc={npc.CurrentLocationId}.");
            resolved = npc.CurrentLocationId;
        }

        // Check if resolved location is a street_segment
        if (_spatialModels.TryGetValue(npc.ClusterIndex, out var sm) && sm != null)
        {
            var loc = sm.GetLocation(resolved);
            if (loc != null && loc.Type == "street_segment")
            {
                Warning(_dc, $"NPC {npc.NpcId} role={npc.Role} resolved to street_segment " +
                        $"for locType={locType} storylet={storylet.Id} (locId={resolved}).");
            }
        }

        return resolved;
    }


    private int ResolveSocialVenue(NpcSchedule npc)
    {
        if (npc.SocialVenueIds == null || npc.SocialVenueIds.Count == 0)
        {
            Warning(_dc, $"ResolveSocialVenue fallback for npc={npc.NpcId} role={npc.Role}: " +
                    $"no social venues assigned, using home={npc.HomeLocationId}.");
            return npc.HomeLocationId;
        }

        // TALE-SOCIAL Phase E5: groupmates share a hangout, so factions are
        // SEEN together. Applies only to social-venue storylets — work/home
        // schedules keep NPCs dispersed, no runaway convergence.
        if (npc.GroupId >= 0)
        {
            int hangout = GetGroupHangout(npc.ClusterIndex, npc.GroupId);
            if (hangout >= 0) return hangout;
        }

        int idx = npc.ScheduleStep % npc.SocialVenueIds.Count;
        return npc.SocialVenueIds[idx];
    }


    /// <summary>
    /// The group's hangout venue, computed lazily on first request: the
    /// modal first social venue among members (ties broken by lowest venue
    /// id) — deterministic, and by construction a real venue in the cluster.
    /// Cached on the RuntimeGroup; re-detection creating a new group yields
    /// a fresh computation.
    /// </summary>
    public int GetGroupHangout(int clusterIndex, int groupId)
    {
        lock (_loSocial)
        {
            if (!_socialStates.TryGetValue(clusterIndex, out var social)) return -1;
            if (!social.Groups.TryGetValue(groupId, out var group)) return -1;
            if (group.HangoutLocationId >= 0) return group.HangoutLocationId;

            int best = GroupAggregates.ModalHangout(group.MemberIds, id => _schedules.GetValueOrDefault(id));
            if (best < 0) return -1;
            group.HangoutLocationId = best;
            Trace(engine.Dc.TaleSocial, $"Group {groupId} (cluster {clusterIndex}) hangout: " +
                  $"venue {best} (the members' most common first choice).");
            return best;
        }
    }


    private int ResolveEatVenue(NpcSchedule npc)
    {
        var spatialModel = _spatialModels.TryGetValue(npc.ClusterIndex, out var model) ? model : null;
        if (spatialModel != null)
        {
            int eatId = spatialModel.FindNearestOfType(npc.CurrentLocationId, "social_venue", "Eat");
            if (eatId >= 0) return eatId;
            Warning(_dc, $"ResolveEatVenue fallback for npc={npc.NpcId} role={npc.Role}: " +
                    $"no 'Eat' venue found near loc={npc.CurrentLocationId}.");
        }
        if (npc.SocialVenueIds != null && npc.SocialVenueIds.Count > 0)
        {
            Warning(_dc, $"ResolveEatVenue using first social venue={npc.SocialVenueIds[0]} " +
                    $"for npc={npc.NpcId}.");
            return npc.SocialVenueIds[0];
        }
        Warning(_dc, $"ResolveEatVenue final fallback for npc={npc.NpcId} role={npc.Role}: " +
                $"no venues at all, using home={npc.HomeLocationId}.");
        return npc.HomeLocationId;
    }


    private int ResolveStreet(NpcSchedule npc)
    {
        var spatialModel = _spatialModels.TryGetValue(npc.ClusterIndex, out var model) ? model : null;
        if (spatialModel != null)
        {
            // CRITICAL: Only pick street locations from the SAME cluster as the NPC
            // Street points are cluster-relative, so mixing clusters causes pathfinding to fail
            // (NavCluster.TryCreateCursor checks AABB containment for both start and end positions)
            // ScheduleStep was already incremented for this advance.
            int streetId = spatialModel.RandomStreetFor(npc.NpcId, npc.ScheduleStep);
            if (streetId >= 0) return streetId;
        }
        return npc.CurrentLocationId;
    }

    #endregion
}
