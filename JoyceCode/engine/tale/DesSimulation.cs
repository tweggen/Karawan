using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace engine.tale;

/// <summary>
/// Tier 3 Discrete Event Simulation engine.
/// NPCs advance from storylet to storylet by jumping between events.
/// No per-frame ticking. Production code used for background NPCs.
/// </summary>
public class DesSimulation
{
    private EventQueue _queue;
    private Dictionary<int, NpcSchedule> _npcs;
    private EncounterResolver _encounters;
    private SpatialModel _spatial;
    private StoryletLibrary _library;
    private StoryletSelector _storylets;
    private IEventLogger _logger;
    private RelationshipTracker _relationships;
    private MetricsCollector _metrics;
    private CommunityDetector _groupDetector;

    /// <summary>
    /// TALE-SOCIAL Phase E4: sim-local group table for storylet group verbs.
    /// NextGroupId starts far above CommunityDetector's id sequence so
    /// verb-formed and detected group ids never collide. Note the 30-day
    /// detection pass may still reorganize verb-formed memberships from the
    /// trust graph — gangs need trust maintenance to survive in the DES.
    /// </summary>
    private ClusterSocialState _simSocial;

    /* TALE S4-a: what the group.* preconditions read, refreshed at each day boundary. */
    private readonly GroupAggregateTable _groupAggregates = new();
    public IGroupView GroupView => _groupAggregates;
    private InteractionPool _interactionPool;
    private TaleSocialRules _rules;
    private DateTime _clock;

    /** The simulation time reached (S4-d: relations are exported as they stand then). */
    public DateTime Clock => _clock;
    private DateTime _startTime;
    private Random _rng;
    private int _lastGroupDetectionDay;
    private SocialMetricsHistory _socialHistory;

    // Reusable buffer for property deltas
    private readonly ConcurrentDictionary<string, float> _deltasBuffer = new();

    public int EventsProcessed { get; private set; }
    public EncounterResolver Encounters => _encounters;
    public RelationshipTracker Relationships => _relationships;
    public MetricsCollector Metrics => _metrics;
    public IReadOnlyDictionary<int, NpcSchedule> Npcs => _npcs;
    public GroupDetectionResult LastGroupDetection { get; private set; }
    public InteractionPool InteractionPool => _interactionPool;
    public SocialMetricsHistory SocialHistory => _socialHistory;

    // Trace collection for sampled NPCs
    public record struct TraceEntry(
        int NpcId, string Storylet, DateTime Start, DateTime End, int LocationId,
        string LocationType, float TravelMinutes,
        Dictionary<string, float> PropsSnapshot, Dictionary<string, float> Deltas);

    public record struct TraceEncounter(
        int NpcId, int OtherId, string OtherRole, string InteractionType,
        DateTime Time, float TrustBefore, float TrustAfter);

    private List<TraceEntry> _traces;
    private List<TraceEncounter> _traceEncounters;
    private HashSet<int> _tracedNpcs;

    public IReadOnlyList<TraceEntry> Traces => _traces;
    public IReadOnlyList<TraceEncounter> TraceEncounters => _traceEncounters;


    public void SetTracedNpcs(IEnumerable<int> npcIds)
    {
        _tracedNpcs = new HashSet<int>(npcIds);
        _traces = new List<TraceEntry>();
        _traceEncounters = new List<TraceEncounter>();
    }


    public void Initialize(SpatialModel model, List<NpcSchedule> npcs,
        StoryletLibrary library, IEventLogger logger, DateTime startTime, int seed = 42,
        Random rng = null)
    {
        _spatial = model;
        _library = library;
        _logger = logger;
        _startTime = startTime;
        _clock = startTime;
        // An injected source lets tests count the simulation's draws (KAR-497).
        _rng = rng ?? new Random(seed);
        _queue = new EventQueue();
        _encounters = new EncounterResolver();
        _storylets = new StoryletSelector(library);
        _relationships = new RelationshipTracker();
        _metrics = new MetricsCollector();
        _groupDetector = new CommunityDetector();
        _simSocial = new ClusterSocialState { NextGroupId = 100000 };
        _interactionPool = new InteractionPool();
        _rules = new TaleSocialRules(_library, _storylets, _interactionPool, _logger, _metrics)
        {
            Groups = _groupAggregates,
            NpcLookup = id => _npcs.GetValueOrDefault(id),
            RelationsOf = _ => _simSocial.Relations,
            TensionFactor = GroupRelationRules.RegistryTensionFactor()
        };
        _lastGroupDetectionDay = 0;
        _socialHistory = new SocialMetricsHistory();

        _npcs = new Dictionary<int, NpcSchedule>(npcs.Count);
        foreach (var npc in npcs)
        {
            _npcs[npc.NpcId] = npc;
            _metrics.RegisterNpc(npc.Role);
            _metrics.InitializePropertyRanges(npc.NpcId, npc.Properties);

            // Log NPC creation
            _logger.LogNpcCreated(npc.NpcId, npc.Seed, npc.Role,
                npc.HomeLocationId, npc.WorkplaceLocationId,
                npc.SocialVenueIds, npc.Properties, startTime);

            SeedNpc(npc, startTime);
        }

        _socialHistory.Start(startTime, _npcs.Values);
    }


    public void RunUntil(DateTime endTime)
    {
        DateTime lastCleanup = _clock;
        DateTime nextDayBoundary = _startTime.Date.AddDays(1);

        while (!_queue.IsEmpty && _queue.NextTime <= endTime)
        {
            var evt = _queue.Pop();
            _clock = evt.GameTime;

            // Day boundary processing
            while (_clock >= nextDayBoundary && nextDayBoundary <= endTime)
            {
                int completedDay = (int)(nextDayBoundary - _startTime.Date).TotalDays;
                EmitDaySummaries(completedDay);
                ApplyMoralityDrift();

                // Interaction pool cleanup and abstract resolution
                ResolveInteractionsDaily(nextDayBoundary, completedDay);

                // Group detection every 30 days
                if (completedDay - _lastGroupDetectionDay >= 30)
                {
                    LastGroupDetection = _groupDetector.Detect(_relationships, _npcs);
                    _metrics.OnGroupDetection(LastGroupDetection, completedDay);
                    _reconcileGroups();
                    _recordSocialSnapshot(completedDay);
                    _lastGroupDetectionDay = completedDay;
                }

                RefreshGroupAggregates();

                _socialHistory.RollDay(nextDayBoundary, _npcs.Values);

                _metrics.OnDayEnd();
                _encounters.ClearDailyDedup();

                // Re-initialize property ranges for the new day
                foreach (var npc in _npcs.Values)
                    _metrics.InitializePropertyRanges(npc.NpcId, npc.Properties);

                nextDayBoundary = nextDayBoundary.AddDays(1);
            }

            switch (evt.Type)
            {
                case SimEventType.NodeArrival:
                    ProcessNodeArrival(evt);
                    break;
                case SimEventType.EncounterCheck:
                    break;
                case SimEventType.InterruptResolution:
                    break;
            }

            EventsProcessed++;

            // Periodic cleanup of old presence data
            if ((_clock - lastCleanup).TotalHours >= 24)
            {
                _encounters.ClearBefore(_clock - TimeSpan.FromHours(24));
                lastCleanup = _clock;
            }
        }

        // Final day summary
        int finalDay = (int)(_clock.Date - _startTime.Date).TotalDays + 1;
        EmitDaySummaries(finalDay);

        // Final group detection
        LastGroupDetection = _groupDetector.Detect(_relationships, _npcs);
        _metrics.OnGroupDetection(LastGroupDetection, finalDay);
        _reconcileGroups();
        RefreshGroupAggregates();

        _metrics.OnDayEnd();
        _logger.Flush();
    }


    /// <summary>
    /// The shared social metrics of this run (S0 W6): trust from the
    /// RelationshipTracker, membership from the schedules, types from the last
    /// detection and from verb-formed groups, churn from the day history.
    /// </summary>
    public SocialMetrics ComputeSocialMetrics()
    {
        // Since S4-b the DES keeps one group table, reconciled at each detection as live.
        var table = new Dictionary<int, RuntimeGroup>(_simSocial.Groups);

        return SocialMetricsCalculator.Compute(
            _npcs.Values.ToList(), TrustPair.FromTracker(_relationships, _npcs.Keys), table,
            bake: null, history: _socialHistory, relations: _simSocial.Relations, relationsAt: _clock);
    }


    /**
     * TALE S4-a: recompute every group's aggregate from its members, after the day's abstract
     * resolution and any detection. Types come from the last detection and the verb-formed
     * groups, as in <see cref="ComputeSocialMetrics"/>. No draw, no state change: the bake
     * stays what it was.
     */
    public void RefreshGroupAggregates()
    {
        foreach (var cluster in _npcs.Values.GroupBy(n => n.ClusterIndex))
            _groupAggregates.SetCluster(cluster.Key,
                GroupAggregates.Compute(cluster.Key, cluster,
                    id => _simSocial.Groups.TryGetValue(id, out var g) ? g.Type : null,
                    HangoutOf, _simSocial.Relations, _clock));
    }


    /**
     * A group's hangout, computed on first request and kept on the group, as live
     * (TaleManager.GetGroupHangout): the same rule, GroupAggregates.ModalHangout.
     */
    public int HangoutOf(int groupId)
    {
        if (!_simSocial.Groups.TryGetValue(groupId, out var group)) return -1;
        if (group.HangoutLocationId < 0)
            group.HangoutLocationId = GroupAggregates.ModalHangout(group.MemberIds, id => _npcs.GetValueOrDefault(id));
        return group.HangoutLocationId;
    }


    /**
     * TALE S4-b: the detection's communities continue the groups they most overlap, keeping
     * ids (and so relations); authored groups survive; the rest dissolve. Live does the same
     * (RuntimeSocialEvolver.Redetect). LastGroupDetection keeps the detector's own result.
     */
    private void _reconcileGroups()
    {
        RuntimeSocialEvolver.Reconcile(_simSocial.ClusterIndex, _simSocial, LastGroupDetection, _npcs, null);
    }


    /**
     * KAR-522: the social structure at each detection, to see what grows over a long run - the
     * trust graph the detector reads, the groups it finds, the encounter rate.
     */
    public readonly record struct SocialSnapshot(
        int Day, long Encounters, int Relations, int EdgesAboveThreshold, float MeanTrust,
        int Groups, int Grouped, int Largest, int SecondLargest, string Types,
        int Saturated, int NpcsOverTopK, string TopLocations);

    private readonly Dictionary<(int Id, string Type), int> _encountersByLocation = new();

    public readonly List<SocialSnapshot> DetectionHistory = new();
    private long _encountersAtLastSnapshot;


    private void _recordSocialSnapshot(int day)
    {
        int relations = 0, above = 0, saturated = 0;
        double sum = 0;
        var strongTies = new Dictionary<int, int>();
        foreach (var (key, state) in _relationships.AllRelationships)
        {
            float avg = (state.TrustAtoB + state.TrustBtoA) / 2f;
            relations++;
            sum += avg;
            if (avg >= 0.99f) saturated++;
            if (avg >= _groupDetector.TrustThreshold)
            {
                above++;
                int a = (int)(key >> 32), b = (int)(key & 0xFFFFFFFF);
                strongTies[a] = strongTies.GetValueOrDefault(a) + 1;
                strongTies[b] = strongTies.GetValueOrDefault(b) + 1;
            }
        }
        int overTopK = strongTies.Values.Count(n => n > _groupDetector.MaxEdgesPerNode);
        var sizes = _simSocial.Groups.Values.Select(g => g.MemberIds.Count).OrderByDescending(n => n).ToList();
        var types = _simSocial.Groups.Values.GroupBy(g => g.Type ?? "?").OrderBy(t => t.Key)
            .Select(t => $"{t.Key} {t.Count()}");
        long total = Encounters.TotalEncounters;
        DetectionHistory.Add(new SocialSnapshot(day, total - _encountersAtLastSnapshot, relations, above,
            relations > 0 ? (float)(sum / relations) : 0f, sizes.Count, sizes.Sum(),
            sizes.Count > 0 ? sizes[0] : 0, sizes.Count > 1 ? sizes[1] : 0, string.Join(", ", types),
            saturated, overTopK,
            string.Join(", ", _encountersByLocation.OrderByDescending(kv => kv.Value).Take(4)
                .Select(kv => $"{kv.Key.Type}#{kv.Key.Id} {kv.Value}"))
            + $" (of {_encountersByLocation.Count} places)"));
        _encountersByLocation.Clear();
        _encountersAtLastSnapshot = total;
    }


    /** How often each storylet started in this run (S4-c measurement; Testbed prints the group ones). */
    public readonly Dictionary<string, int> StoryletsStarted = new();


    /** The DES's group table and relations, reconciled at each detection (S4-b). */
    public ClusterSocialState SocialState => _simSocial;


    private int DayOf(DateTime t) => (int)(t.Date - _startTime.Date).TotalDays + 1;


    private void SeedNpc(NpcSchedule npc, DateTime startTime)
    {
        npc.CurrentLocationId = npc.HomeLocationId >= 0 ? npc.HomeLocationId : 0;
        npc.CurrentStorylet = "sleep";
        npc.CurrentStart = startTime - TimeSpan.FromHours(8);

        var roleRegistry = I.Get<RoleRegistry>();
        var roleName = npc.Role.ToLowerInvariant();
        var roleDef = roleRegistry.Has(roleName) ? roleRegistry.Get(roleName) : null;
        float baseWakeHour = roleDef?.BaseWakeHour ?? 6f;

        float jitterMinutes = (npc.Seed % 60) - 30;
        npc.CurrentEnd = startTime.AddHours(baseWakeHour).AddMinutes(jitterMinutes);
        npc.ScheduleStep = 0;

        _queue.Push(new SimEvent
        {
            GameTime = npc.CurrentEnd,
            NpcId = npc.NpcId,
            Type = SimEventType.NodeArrival
        });

        _encounters.RegisterPresence(npc.NpcId, npc.CurrentLocationId, npc.CurrentStart, npc.CurrentEnd);
    }


    private void ProcessNodeArrival(SimEvent evt)
    {
        if (!_npcs.TryGetValue(evt.NpcId, out var npc)) return;

        string previousStorylet = npc.CurrentStorylet;
        float previousDuration = (float)(npc.CurrentEnd - npc.CurrentStart).TotalMinutes;
        int day = DayOf(_clock);

        // 1. Apply postconditions from previous storylet (data-driven if definition found)
        var prevDef = _library.GetById(previousStorylet);
        var deltas = prevDef != null
            ? _storylets.ApplyPostconditions(npc, prevDef, previousDuration, _deltasBuffer)
            : _storylets.ApplyPostconditions(npc, previousStorylet, previousDuration, _deltasBuffer);

        // 1b. TALE-SOCIAL Phase E4: fire the completed storylet's group verb.
        // This is what finally emits gang_formed events (form_gang founding a
        // group from the NPC's highest-trust ungrouped neighbors).
        if (prevDef?.GroupAction != null)
            GroupActions.Apply(prevDef.GroupAction, npc, _npcs, _simSocial,
                nameProvider: null, _logger, day, _clock);

        // Track property changes for metrics
        foreach (var kvp in npc.Properties)
            _metrics.OnPropertyChanged(npc.NpcId, kvp.Key, kvp.Value);

        // 2. Select next storylet (with interrupt and escalation resolution)
        // TaleSocialRules: forced, pending interrupt, resumed arc, else routine (KAR-486).
        var (next, source) = _rules.SelectNext(npc, previousStorylet, _clock, day);
        if (next != null) StoryletsStarted[next.Id] = StoryletsStarted.GetValueOrDefault(next.Id) + 1;

        npc.ScheduleStep++;

        // 3. Resolve destination location
        int destination = ResolveLocation(npc, next);

        // 4. Compute travel time
        float travelMinutes = _spatial.GetTravelTime(npc.CurrentLocationId, destination);

        // 5. Determine duration
        float durationMinutes = next.GetDuration(_rng);

        // 6. Update NPC state
        npc.CurrentStorylet = next.Id;
        npc.CurrentLocationId = destination;
        npc.CurrentStart = _clock + TimeSpan.FromMinutes(travelMinutes);
        npc.CurrentEnd = npc.CurrentStart + TimeSpan.FromMinutes(durationMinutes);

        // 6b. Emit interaction request if postcondition specifies one (TaleSocialRules)
        _rules.EmitRequest(npc, next, destination, _clock, day);

        // 7. Register presence for encounter detection
        _encounters.RegisterPresence(npc.NpcId, destination, npc.CurrentStart, npc.CurrentEnd);

        // 8. Check for encounters at this location
        var loc = _spatial.GetLocation(destination);
        string locType = loc?.Type ?? "street_segment";
        var encounterResults = _encounters.CheckEncounters(
            npc.NpcId, destination, npc.CurrentStart, npc.CurrentEnd, locType, _rng);

        // 9. Process encounters: determine type, update trust, log
        foreach (var (otherId, encounterTime) in encounterResults)
        {
            ProcessEncounter(npc.NpcId, otherId, destination, locType, encounterTime, day);
        }

        // 10. Schedule next NodeArrival
        _queue.Push(new SimEvent
        {
            GameTime = npc.CurrentEnd,
            NpcId = npc.NpcId,
            Type = SimEventType.NodeArrival
        });

        // 11. Log node arrival
        var deltasSnapshot = new Dictionary<string, float>(deltas);
        _logger.LogNodeArrival(npc.NpcId, next.Id, destination, locType,
            _clock, day, npc.Properties, deltasSnapshot);

        // 12. Track metrics
        _metrics.OnStoryletCompleted(npc.NpcId, npc.Role);

        // 13. Collect trace
        if (_tracedNpcs != null && _tracedNpcs.Contains(npc.NpcId))
        {
            _traces.Add(new TraceEntry(
                npc.NpcId, next.Id, npc.CurrentStart, npc.CurrentEnd, destination,
                locType, travelMinutes,
                new Dictionary<string, float>(npc.Properties),
                new Dictionary<string, float>(deltas)));
        }
    }


    private void ProcessEncounter(int npcA, int npcB, int locationId,
        string locationType, DateTime encounterTime, int day)
    {
        // Record encounter partners for interrupt context
        var schedA = _npcs.GetValueOrDefault(npcA);
        var schedB = _npcs.GetValueOrDefault(npcB);
        if (schedA != null) schedA.LastEncounterPartnerId = npcB;
        if (schedB != null) schedB.LastEncounterPartnerId = npcA;

        // Check for interaction requests that either NPC can claim
        _rules.ClaimRequests(schedA, encounterTime, day);
        _rules.ClaimRequests(schedB, encounterTime, day);

        // Determine interaction type using NPC-aware overload
        float currentTrust = _relationships.GetTrust(npcA, npcB);

        string interactionType;
        if (schedA != null && schedB != null)
            interactionType = _relationships.DetermineInteractionType(currentTrust, schedA, schedB, _rng);
        else
        {
            float angerA = schedA?.Properties.GetValueOrDefault("anger", 0f) ?? 0f;
            float angerB = schedB?.Properties.GetValueOrDefault("anger", 0f) ?? 0f;
            interactionType = _relationships.DetermineInteractionType(currentTrust, angerA, angerB, _rng);
        }

        // Update trust
        var (oldTrust, newTrust, oldTier, newTier) = _relationships.RecordInteraction(npcA, npcB, interactionType, day);

        /*
         * TALE S2 (KAR-497): opinions of the player travel. The DES keeps NPC trust per pair,
         * symmetric, so both directions get it. Draws from _rng only when either side has
         * something to tell: the bake has no player, so it draws nothing and stays as it was.
         */
        if (schedA != null && schedB != null)
            PlayerGossip.Exchange(schedA, schedB, newTrust, newTrust, encounterTime, _rng);

        // Log encounter
        _logger.LogEncounter(Math.Min(npcA, npcB), Math.Max(npcA, npcB),
            interactionType, locationId, locationType, encounterTime, day,
            oldTrust, newTrust);

        // Log tier change if applicable
        if (oldTier != newTier)
        {
            var state = _relationships.GetOrCreate(npcA, npcB);
            _logger.LogRelationshipChanged(Math.Min(npcA, npcB), Math.Max(npcA, npcB),
                oldTier, newTier, newTrust, state.TotalInteractions, encounterTime, day);
        }

        // Track metrics
        _metrics.OnEncounter(npcA, npcB, interactionType, locationId, day);
        _encountersByLocation[(locationId, locationType)] = _encountersByLocation.GetValueOrDefault((locationId, locationType)) + 1;

        // Trace encounters
        if (_tracedNpcs != null)
        {
            if (_tracedNpcs.Contains(npcA))
            {
                string otherRole = schedB?.Role ?? "?";
                _traceEncounters.Add(new TraceEncounter(
                    npcA, npcB, otherRole, interactionType, encounterTime, oldTrust, newTrust));
            }
            if (_tracedNpcs.Contains(npcB))
            {
                string otherRole = schedA?.Role ?? "?";
                _traceEncounters.Add(new TraceEncounter(
                    npcB, npcA, otherRole, interactionType, encounterTime, oldTrust, newTrust));
            }
        }

        // Phase 5: conditional postconditions, escalation and interrupts (TaleSocialRules)
        _rules.ApplyEncounterConditionals(schedA, schedB, encounterTime, day,
            new GroupRelationRules.EncounterContext(locationId, interactionType, _relationships.TrustDelta(interactionType)));
    }


    private void ResolveInteractionsDaily(DateTime dayBoundary, int completedDay)
        => _rules.ResolveDaily(dayBoundary, completedDay, _npcs.Values, GetCapableRoles, _rng);


    private HashSet<string> GetCapableRoles(string requestType)
    {
        var registry = I.Get<RoleRegistry>();
        var capable = new HashSet<string>();
        var roleIds = registry.GetKeys();
        foreach (var roleId in roleIds)
        {
            var roleDef = registry.Get(roleId);
            if (roleDef?.FulfillableRequestTypes?.Contains(requestType) ?? false)
                capable.Add(roleId);
        }
        return capable;
    }


    /// <summary>
    /// Drift morality based on desperation. Called once per sim day.
    /// </summary>
    private void ApplyMoralityDrift()
    {
        foreach (var npc in _npcs.Values)
        {
            float morality = npc.Properties.GetValueOrDefault("morality", 0.7f);
            float desperation = StoryletSelector.ComputeDesperation(npc);

            // Desperation pushes morality down
            float drift = 0f;
            if (desperation > 0.4f)
                drift -= (desperation - 0.4f) * 0.03f;

            // Low desperation allows slow morality recovery
            if (desperation < 0.2f)
                drift += 0.003f;

            if (drift != 0f)
                npc.Properties["morality"] = Math.Clamp(morality + drift, 0f, 1f);
        }
    }


    private void EmitDaySummaries(int day)
    {
        if (!_logger.WantsDaySummary) return;
        foreach (var npc in _npcs.Values)
        {
            int storylets = _metrics.GetDailyStorylets(npc.NpcId);
            int encounters = _metrics.GetDailyEncounters(npc.NpcId);
            var topRels = _relationships.GetTopRelationships(npc.NpcId, 5);
            _logger.LogDaySummary(npc.NpcId, day, storylets, encounters,
                npc.Properties, topRels);
        }
    }


    private int ResolveLocation(NpcSchedule npc, StoryletDefinition storylet)
    {
        int resolved = storylet.ResolveLocationType() switch
        {
            StoryletLocationType.Home => npc.HomeLocationId,
            StoryletLocationType.Workplace => npc.WorkplaceLocationId,
            StoryletLocationType.SocialVenue => ResolveSocialVenue(npc),
            StoryletLocationType.EatVenue => ResolveEatVenue(npc),
            StoryletLocationType.Street => ResolveStreet(npc),
            StoryletLocationType.RivalHangout or StoryletLocationType.RequestLocation
                => StoryletSelector.ResolveGroupLocation(storylet.ResolveLocationType(), npc, _groupAggregates),
            _ => npc.CurrentLocationId
        };

        if (resolved < 0) resolved = npc.CurrentLocationId;
        return resolved;
    }


    private int ResolveSocialVenue(NpcSchedule npc)
    {
        if (npc.SocialVenueIds == null || npc.SocialVenueIds.Count == 0)
            return npc.HomeLocationId;

        // TALE S4-b: groupmates meet at their hangout, as live (Phase E5) - so encounters on
        // contested ground happen in the bake by more than chance.
        if (npc.GroupId >= 0)
        {
            int hangout = HangoutOf(npc.GroupId);
            if (hangout >= 0) return hangout;
        }

        int idx = npc.ScheduleStep % npc.SocialVenueIds.Count;
        return npc.SocialVenueIds[idx];
    }


    private int ResolveEatVenue(NpcSchedule npc)
    {
        int eatId = _spatial.FindNearestOfType(npc.CurrentLocationId, "social_venue", "Eat");
        if (eatId >= 0) return eatId;
        if (npc.SocialVenueIds != null && npc.SocialVenueIds.Count > 0)
            return npc.SocialVenueIds[0];
        return npc.HomeLocationId;
    }


    private int ResolveStreet(NpcSchedule npc)
    {
        // KAR-522: the live game's rule (a street drawn per NPC and step), not the nearest street.
        int streetId = _spatial.RandomStreetFor(npc.NpcId, npc.ScheduleStep);
        return streetId >= 0 ? streetId : npc.CurrentLocationId;
    }
}
