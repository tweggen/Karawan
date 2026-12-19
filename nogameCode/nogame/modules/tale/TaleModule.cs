using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using builtin;
using builtin.modules.satnav.desc;
using engine;
using engine.narration;
using engine.navigation;
using engine.news;
using engine.tale;
using engine.world;
using nogame.modules.story;
using static engine.Logger;

namespace nogame.modules.tale;

/// <summary>
/// Module that bootstraps the TALE narrative system.
/// Loads the storylet library, creates the TaleManager singleton,
/// and hooks into cluster lifecycle for population management.
/// </summary>
public class TaleModule : AModule
{
    private static readonly engine.Dc _dcSocial = engine.Dc.TaleSocial;

    private TaleManager _taleManager;
    public TaleManager TaleManager => _taleManager;
    private ClusterList _clusterList;
    private PipeNetwork _pedestrianNetwork;
    private PipeController _pipeController;

    /*
     * TALE-SOCIAL Phase E3: runtime social evolution. Every
     * SocialTickGameMinutes of game time, one populated cluster (round-robin)
     * gets an encounter tick; every RedetectGameHours per cluster the
     * community structure is re-detected from the evolved trust graph.
     * All of it runs on the logical-frame thread.
     */
    private readonly RuntimeSocialEvolver _socialEvolver = new();
    private DateTime _lastSocialTickGameTime = DateTime.MinValue;
    private DateTime _lastMetricsDate = DateTime.MinValue;
    private static readonly engine.Dc _dcMetrics = engine.Dc.TaleMetrics;
    private static readonly engine.Dc _dcEntity = engine.Dc.TaleEntity;
    private static readonly engine.Dc _dcTaleManager = engine.Dc.TaleManager;
    private readonly Dictionary<int, DateTime> _lastRedetectGameTime = new();
    private int _socialTickRoundRobin;

    public double SocialTickGameMinutes = 10.0;
    public double RedetectGameHours = 2.0;

    /*
     * S0 W4: a cluster no loaded fragment has touched for this long (real
     * time) is depopulated. Longer than the loader's KeepFragmentMinTime
     * (25 s), so the purged fragments' entities are gone and driving along a
     * cluster edge does not depopulate and repopulate it back and forth.
     */
    public double DepopulateGraceSeconds = 60.0;
    private DateTime _lastResidencyCheck = DateTime.MinValue;

    /*
     * S0 W8: the snapshot hand-over to the ImGui TALE panel.
     */
    private readonly TaleDebugState _debugState = new();
    private DateTime _lastDebugSnapshot = DateTime.MinValue;

    /*
     * S0 W5: the background tick advances the schedules no entity runs, a
     * slice per logical frame. Stats are summed and traced once per game hour.
     */
    // 16 advances per frame: at 4095 NPCs, p99.9 0.07 ms per slice; 64 gave
    // longer bursts with no gain (BackgroundTickTests perf, S0 W5).
    public int AbstractTickScanBudget = 512;
    public int AbstractTickAdvanceBudget = 16;
    private readonly AbstractTickStats _abstractTickStats = new();
    private DateTime _abstractTickStatsHour = DateTime.MinValue;

    /// <summary>
    /// Get the pedestrian pipe controller for NPC movement.
    /// </summary>
    public PipeController GetPipeController() => _pipeController;


    private DateTime? _tryGetGameNow()
    {
        DateTime now;
        try { now = M<modules.daynite.Controller>().GameNow; }
        catch { return null; }
        // KAR-559: a clock that has not started yet reads default(DateTime); warming NPCs up at
        // DateTime.MinValue overflowed and failed TALE's whole initialisation. No time is better.
        if (now.Year < nogame.GameState.GameT0.Year) return null;
        return now;
    }


    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        new SharedModule<modules.daynite.Controller>(),
        new SharedModule<Saver>(),
        // Player position for the density cross-check (S0 W9); the save hook
        // already read it from here.
        new SharedModule<nogame.modules.AutoSave>(),
        // TALE S3-b: accepting a request starts its quest (S3-c).
        new SharedModule<nogame.quests.Request.RequestQuestModule>()
    };


    // TXWTODO: Let's investigate if it would make sense to make TaleModule a WorldOperator that triggers after clusters can be made
    private void _onClusterCompleted(Event ev)
    {
        Trace($"TALE: _onClusterCompleted fired! Type='{ev.Type}' Code='{ev.Code}'");
        if (_taleManager == null)
        {
            Warning("TALE: _onClusterCompleted called but _taleManager is null!");
            return;
        }

        // Find the ClusterDesc by name (event Code carries the cluster name)
        ClusterDesc clusterDesc = null;
        foreach (var cd in _clusterList.GetClusterList())
        {
            if (cd.Name == ev.Code)
            {
                clusterDesc = cd;
                break;
            }
        }

        if (clusterDesc == null)
        {
            Warning($"TALE: ClusterCompletedEvent for unknown cluster '{ev.Code}'.");
            return;
        }

        // Find NavCluster for this cluster (if NavMap available)
        builtin.modules.satnav.desc.NavCluster navClusterForCluster = null;
        try
        {
            var navMap = I.Get<NavMap>();
            if (navMap?.TopCluster?.Content != null)
            {
                navClusterForCluster = navMap.TopCluster.Content.Clusters.FirstOrDefault(nc => nc.Id == clusterDesc.IdString);
            }
        }
        catch (Exception e)
        {
            Trace($"TALE: Failed to find NavCluster: {e.Message}");
        }

        // Extract spatial model for location assignment
        // Pass NavCluster so street_segment NPCs get positioned on pedestrian NavLanes
        var spatialModel = SpatialModel.ExtractFrom(clusterDesc, navClusterForCluster);

        // Validate that all location entry points are reachable via NavMap (Phase 1 stuck NPC fix)
        try
        {
            if (navClusterForCluster != null)
            {
                spatialModel.ValidateReachability(navClusterForCluster, clusterDesc);
            }
        }
        catch (Exception e)
        {
            Trace($"TALE: Reachability validation failed: {e.Message}");
        }

        _taleManager.PopulateCluster(clusterDesc, spatialModel, _tryGetGameNow());

        Trace($"TALE: Populated cluster '{ev.Code}' (index {clusterDesc.Index}). " +
              $"Spatial: {spatialModel.BuildingCount} buildings, {spatialModel.ShopCount} shops, " +
              $"{spatialModel.StreetPointCount} street points.");
    }


    private void _initializePipeSystem()
    {
        try
        {
            // Get NavMap if available
            var navMap = I.Get<NavMap>();
            if (navMap == null)
            {
                Trace("TALE: NavMap not available, pipe system disabled for this session");
                return;
            }

            // Create pedestrian pipe network from NavMap
            // For Phase B5 (rest state): 1:1 NavLane-to-Pipe mapping
            _pedestrianNetwork = new PipeNetwork
            {
                SupportedType = TransportationType.Pedestrian
            };

            int pipeId = 0;
            if (navMap.AllLanes != null)
            {
                foreach (var lane in navMap.AllLanes)
                {
                    // Only add pedestrian-accessible lanes
                    if (!lane.AllowedTypes.HasFlag(TransportationType.Pedestrian))
                        continue;

                    var pipe = new Pipe
                    {
                        Id = pipeId++,
                        NavLanes = new List<builtin.modules.satnav.desc.NavLane> { lane },
                        StartPosition = lane.Start.Position,
                        EndPosition = lane.End.Position,
                        SupportedType = TransportationType.Pedestrian,
                        Length = lane.Length
                    };

                    _pedestrianNetwork.Pipes.Add(pipe);
                }

                // Create controller
                _pipeController = new PipeController(_pedestrianNetwork);
                I.Register<PipeController>(() => _pipeController);

                Trace($"TALE: Pipe system initialized with {_pedestrianNetwork.Pipes.Count} pedestrian pipes");
            }
        }
        catch (Exception e)
        {
            Warning($"TALE: Failed to initialize pipe system: {e.Message}");
        }
    }


    private void _onBeforeSaveGame(object sender, object args)
    {
        if (_taleManager == null) return;

        var autoSave = M<nogame.modules.AutoSave>();

        var deviated = _taleManager.GetAllDeviatedNpcs();
        if (deviated.Count > 0)
        {
            if (autoSave != null && autoSave.GameState != null && autoSave.GameState.TaleDeviations != null)
            {
                autoSave.GameState.TaleDeviations = NpcScheduleJson.WriteDeviations(deviated);
            }

            Trace($"TALE: Saved {deviated.Count} deviated NPCs.");
        }

        // TALE-SOCIAL Phase E6: persist the per-cluster social fabric. Snapshot
        // the currently populated clusters first so the save carries their live
        // evolved state, not just previously-departed clusters'.
        _taleManager.SnapshotPopulatedClusters();
        var socialStates = _taleManager.GetAllSocialStates();
        if (socialStates.Count > 0 && autoSave?.GameState != null)
        {
            var jStates = new JsonArray();
            foreach (var social in socialStates.OrderBy(s => s.ClusterIndex))
            {
                jStates.Add(social.ToJson());
            }
            autoSave.GameState.TaleSocialState = jStates.ToJsonString();
            Trace(_dcSocial, $"Saved social state for {socialStates.Count} clusters " +
                  $"({socialStates.Sum(s => s.Groups.Count)} groups, " +
                  $"{socialStates.Sum(s => s.Snapshots.Count)} NPC snapshots).");
        }
    }


    private void _onAfterLoadGame(object sender, object objGameState)
    {
        // KAR-548 (plan §2.9): a conversation is not restored on load, but its session survived -
        // and silenced the grudge, racket and offer drivers until some conversation ended.
        if (TaleNarrationBindings.Session != null) TaleNarrationBindings.ClearNpcProps();
        if (_taleManager == null) return;
        // S5-b: a test's standing override is never saved, and the surfaced set is chosen again.
        _taleManager.StandingOverride = null;
        _taleManager.Surfacing.Clear();
        _taleManager.WalkUps.Clear();
        _taleManager.Sides.Clear();
        _taleManager.PlayerRequests.SideOverride.Clear();
        // S6-a: the leave and return rules start again from the loaded position.
        _awayRestart = true;
        if (objGameState is not GameState gs) return;

        if (!string.IsNullOrEmpty(gs.TaleDeviations))
        {
            try
            {
                var loaded = NpcScheduleJson.ReadDeviations(gs.TaleDeviations);
                foreach (var schedule in loaded)
                {
                    _taleManager.RegisterNpc(schedule);
                }

                Trace($"TALE: Loaded {loaded.Count} deviated NPCs from save.");
            }
            catch (Exception e)
            {
                Warning($"TALE: Failed to load deviated NPCs: {e.Message}");
            }
        }

        // TALE-SOCIAL Phase E6: restore per-cluster social states. The next
        // PopulateCluster of each cluster overlays the contained snapshots
        // onto its regenerated schedules (snapshot wins over the baked
        // scenario). Old saves have an empty string here — skipped.
        var savedClusters = new HashSet<int>();
        if (!string.IsNullOrEmpty(gs.TaleSocialState))
        {
            try
            {
                var jStates = JsonNode.Parse(gs.TaleSocialState)?.AsArray();
                if (jStates != null)
                {
                    int count = 0;
                    foreach (var jNode in jStates)
                    {
                        var social = ClusterSocialState.FromJson(jNode);
                        if (social != null)
                        {
                            _taleManager.ReplaceSocialState(social);
                            savedClusters.Add(social.ClusterIndex);
                            count++;
                        }
                    }
                    Trace(_dcSocial, $"Loaded social state for {count} clusters from save.");
                }
            }
            catch (Exception e)
            {
                Warning($"TALE: Failed to load social state: {e.Message}");
            }
        }
        // S6-a: a city's away stamp is the save's; a city the save does not carry has none.
        _taleManager.ClearPlayerLeftAtExcept(savedClusters);
    }




    protected override void OnModuleActivate()
    {
        try
        {
            // Load the storylet library through the asset system rather than off
            // the filesystem: on Android the model tree lives inside the APK and
            // there is no models/tale directory to enumerate. The files ship
            // because /resources/list names them; that same list tells us which
            // tags to open, so declaration and loading cannot drift apart.
            var storyletTags = StoryletLibrary.CollectDeclaredTags();
            if (storyletTags.Count == 0)
            {
                Error($"TALE: no storylet resources declared (expected entries of type "
                      + $"'{StoryletLibrary.ResourceType}' in /resources/list). TALE stays disabled.");
                return;
            }

            var library = new StoryletLibrary();
            int nLoaded = library.LoadFromAssets(storyletTags, out var failedTags);
            if (failedTags.Count > 0)
                Warning($"TALE: {failedTags.Count} storylet resource(s) could not be read: "
                        + string.Join(", ", failedTags));

            if (nLoaded == 0)
            {
                Error($"TALE: none of the {storyletTags.Count} declared storylet resources "
                      + "could be loaded. TALE stays disabled.");
                return;
            }

            Trace($"TALE: Loaded {library.All.Count} storylets from {nLoaded} resource(s) "
                  + $"({library.GetCandidates("worker").Count} candidates for role 'worker').");

            // Create and register Role and Interaction registries
            TaleRegistryLoader.Register();

            // TALE-SOCIAL Phase D2: register the runtime scenario library + selector.
            // These are lazy singletons; the library only touches disk when something
            // actually asks for a scenario, and falls through to in-process baking
            // if the file is missing or unparsable. The asset implementation has
            // already populated AvailableScenarios at this point because
            // InterpretConfig ran during engine setup.
            I.Register<engine.tale.bake.ScenarioLibrary>(() => new engine.tale.bake.ScenarioLibrary());
            I.Register<engine.tale.bake.ScenarioSelector>(() => new engine.tale.bake.ScenarioSelector());
            // TALE-SOCIAL Phase D3: applicator that re-attaches scenario state
            // onto real cluster NPCs. Stateless; called from TaleManager.PopulateCluster.
            I.Register<engine.tale.bake.ScenarioApplicator>(() => new engine.tale.bake.ScenarioApplicator());
            Trace("TALE: ScenarioLibrary, ScenarioSelector and ScenarioApplicator registered.");

            // Create and register TaleManager
            _taleManager = new TaleManager();
            _taleManager.Initialize(library);

            // TALE-SOCIAL Phase E2: deterministic faction naming for the
            // runtime group table (game-layer flavor, engine stays content-free).
            _taleManager.GroupNameProvider = GroupNameGenerator.Generate;
            _taleManager.NameProvider = nogame.characters.citizen.TaleSpawnOperator.NameOf;   // TALE S5-d (owner D4)
            // TALE S5-e1b (KAR-563): what a test (and later a UI) can see of a deed found out.
            _taleManager.SideFoundOut += (asker, group, count) => nogame.characters.citizen.ConfrontEvents.Push(
                nogame.characters.citizen.ConfrontEvents.SideFoundOut, $"{asker}:{group}:{count}");

            I.Register<TaleManager>(() => _taleManager);
            I.Register<TaleDebugState>(() => _debugState);
            Trace("TALE: TaleManager registered.");

            // Register narration bindings for NPC conversations
            try
            {
                TaleNarrationBindings.Register();
                TaleNarrationBindings.GameNowProvider = _gameNowOrStart;

                // Phase C4: Subscribe to ScriptEndedEvent for trust increment
                Subscribe(engine.narration.ScriptEndedEvent.EVENT_TYPE, _onScriptEnded);

                // Phase C4: Register tale.npc.remember event handler for memory facts
                var narrationMgr = I.Get<NarrationManager>();
                if (narrationMgr != null)
                {
                    narrationMgr.RegisterEventHandler("tale.npc.remember", desc =>
                    {
                        var currentSchedule = TaleNarrationBindings.GetCurrentSchedule();
                        if (currentSchedule == null || !desc.Params.TryGetValue("fact", out var factObj))
                            return Task.CompletedTask;
                        string fact = factObj?.ToString();
                        return _onLogicalThread("tale.npc.remember", () =>
                        {
                            PlayerConversation.Remember(currentSchedule, fact);
                            _taleManager.MarkPlayerContact(currentSchedule);
                            Trace($"TALE: NPC {currentSchedule.NpcId} remembered fact '{fact}'");
                        });
                    });

                    // TALE S1-c: the script applies an interaction to its NPC.
                    narrationMgr.RegisterEventHandler("tale.interact", desc =>
                    {
                        var session = TaleNarrationBindings.Session;
                        var schedule = TaleNarrationBindings.GetCurrentSchedule();
                        string id = desc.Params.TryGetValue("id", out var idObj) ? idObj?.ToString() : null;
                        if (session == null || string.IsNullOrEmpty(id)) return Task.CompletedTask;
                        return _onLogicalThread("tale.interact", () =>
                        {
                            var r = PlayerConversation.Interact(_taleManager, session, id, _gameNowOrStart());
                            TaleNarrationBindings.RefreshPlayerProps(schedule);
                            Trace($"TALE: conversation applied '{id}' to NPC {session.NpcId}: trust {r.TrustAfter:F3}");
                        });
                    });

                    /*
                     * TALE S3-b (KAR-505): the player takes what the NPC asked for. The offer was
                     * found when the conversation began; accepting claims it (or emits it claimed
                     * by the player) and starts the request quest (S3-c).
                     */
                    narrationMgr.RegisterEventHandler("tale.request.accept", desc =>
                    {
                        var offer = TaleNarrationBindings.CurrentOffer;
                        string type = desc.Params.TryGetValue("request", out var tObj) ? tObj?.ToString() : offer?.Type;
                        if (offer == null || type != offer.Type)
                        {
                            Warning($"TALE: tale.request.accept for '{type}' without a matching offer; nothing started.");
                            return Task.CompletedTask;
                        }
                        return _onLogicalThread("tale.request.accept", () =>
                        {
                            var module = M<nogame.quests.Request.RequestQuestModule>();
                            if (module.HasActiveQuest) return;
                            var request = _taleManager.AcceptPlayerOffer(offer.RequesterId, offer.Type, _gameNowOrStart());
                            if (request == null)
                            {
                                Trace($"TALE: the offer of NPC {offer.RequesterId} no longer holds.");
                                return;
                            }
                            _ = module.StartAsync(request);   // catches and logs its own failure
                            Trace($"TALE: player accepted {offer.Type} from NPC {offer.RequesterId}.");
                        });
                    });

                    // TALE S3-b: "Not now" - the NPC does not ask again for a while.
                    narrationMgr.RegisterEventHandler("tale.request.decline", desc =>
                    {
                        var offer = TaleNarrationBindings.CurrentOffer;
                        if (offer == null) return Task.CompletedTask;
                        return _onLogicalThread("tale.request.decline", () =>
                            _taleManager.DeclinePlayerOffer(offer.RequesterId, offer.Type, _gameNowOrStart()));
                    });

                    // TALE S1-c: the player pays (or bribes) the NPC from GameState.Cash.
                    narrationMgr.RegisterEventHandler("tale.pay", desc =>
                    {
                        var session = TaleNarrationBindings.Session;
                        var schedule = TaleNarrationBindings.GetCurrentSchedule();
                        string id = desc.Params.TryGetValue("id", out var idObj) ? idObj?.ToString() : "pay";
                        int amount = !desc.Params.TryGetValue("amount", out var amountObj) ? 0
                            : amountObj is double d ? (int)Math.Round(d)
                            : int.TryParse(amountObj?.ToString(), System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int a) ? a : 0;
                        if (session == null) return Task.CompletedTask;
                        return _onLogicalThread("tale.pay", () =>
                        {
                            var gameState = TaleNarrationBindings.TryGetGameState();
                            if (gameState == null)
                            {
                                Warning($"TALE: tale.pay before the game state exists; nothing paid.");
                                return;
                            }
                            int cash = gameState.Cash;
                            bool paid = PlayerConversation.Pay(_taleManager, session, id, amount, ref cash, _gameNowOrStart());
                            gameState.Cash = cash;
                            TaleNarrationBindings.RefreshPlayerProps(schedule);
                            Trace($"TALE: tale.pay {id} {amount} to NPC {session.NpcId}: {(paid ? "paid" : "refused")}, cash now {cash}");
                            // KAR-548: what a test (and later a UI) can see of a payment.
                            if (paid) nogame.characters.citizen.ConfrontEvents.Push(
                                nogame.characters.citizen.ConfrontEvents.Paid, $"{session.NpcId}:{amount}:{cash}");
                        });
                    });

                    /*
                     * TALE S5-e (KAR-558, plan §11.2): the player pays a take-sides ask (side_pay) - the
                     * cash and fund_war through PlayerConversation.Pay, then the side's success and war
                     * effects. One event, so the effects never follow a payment that did not happen. The
                     * asker and the rival come from the offer found when the conversation began.
                     */
                    narrationMgr.RegisterEventHandler("tale.side.pay", desc =>
                    {
                        var session = TaleNarrationBindings.Session;
                        var offer = TaleNarrationBindings.CurrentOffer;
                        var schedule = TaleNarrationBindings.GetCurrentSchedule();
                        if (session == null || offer == null || !offer.IsTakeSides || offer.Amount <= 0
                            || offer.RequesterId != session.NpcId)
                        {
                            Warning($"TALE: tale.side.pay without a matching take-sides offer; nothing paid.");
                            return Task.CompletedTask;
                        }
                        return _onLogicalThread("tale.side.pay", () =>
                        {
                            var gameState = TaleNarrationBindings.TryGetGameState();
                            if (gameState == null)
                            {
                                Warning($"TALE: tale.side.pay before the game state exists; nothing paid.");
                                return;
                            }
                            var now = _gameNowOrStart();
                            int cash = gameState.Cash;
                            bool paid = PlayerConversation.Pay(_taleManager, session, SideRules.PayInteraction,
                                offer.Amount, ref cash, now);
                            gameState.Cash = cash;
                            if (paid) _taleManager.PlayerRequests.CompleteTakeSides(offer, now);
                            TaleNarrationBindings.RefreshPlayerProps(schedule);
                            Trace($"TALE: tale.side.pay {offer.Amount} to NPC {session.NpcId} against group "
                                  + $"{offer.RivalGroupId}: {(paid ? "paid" : "refused")}, cash now {cash}");
                            if (paid) nogame.characters.citizen.ConfrontEvents.Push(
                                nogame.characters.citizen.ConfrontEvents.SidePaid,
                                $"{session.NpcId}:{offer.RivalGroupId}:{offer.Amount}:{cash}");
                        });
                    });
                }
            }
            catch (Exception e)
            {
                Warning($"TALE: Failed to register narration bindings: {e.Message}");
            }

            // Load roles and interaction types from config
            TaleRegistryLoader.LoadFromConfig(I.Get<engine.casette.Loader>());

            // Get cluster list for lifecycle events
            _clusterList = I.Get<ClusterList>();

            // Subscribe to cluster lifecycle
            Subscribe(ClusterCompletedEvent.EVENT_TYPE, _onClusterCompleted);

            // Catch up on clusters that completed before we subscribed
            var navMap = I.Get<NavMap>();
            foreach (var cd in _clusterList.GetClusterList())
            {
                if (cd.IsCompleted)
                {
                    Trace($"TALE: Catching up on already-completed cluster '{cd.Name}'.");
                    builtin.modules.satnav.desc.NavCluster navClusterForCluster = null;
                    if (navMap?.TopCluster?.Content != null)
                    {
                        navClusterForCluster = navMap.TopCluster.Content.Clusters.FirstOrDefault(nc => nc.Id == cd.IdString);
                    }
                    var spatialModel = SpatialModel.ExtractFrom(cd, navClusterForCluster);
                    _taleManager.PopulateCluster(cd, spatialModel, _tryGetGameNow());
                }
            }

            // Initialize pipe system for NPC movement (Phase B5)
            _initializePipeSystem();

            // Subscribe to save/load for deviation persistence
            M<Saver>().OnBeforeSaveGame += _onBeforeSaveGame;
            M<Saver>().OnAfterLoadGame += _onAfterLoadGame;

            // TALE-SOCIAL Phase E3: start the runtime social evolution tick.
            _engine.OnLogicalFrame += _onSocialFrame;
        }
        catch (Exception e)
        {
            Warning($"TALE: Failed to initialize: {e}");
        }
    }


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onSocialFrame;
        M<Saver>().OnBeforeSaveGame -= _onBeforeSaveGame;
        M<Saver>().OnAfterLoadGame -= _onAfterLoadGame;
    }


    /// <summary>
    /// TALE-SOCIAL Phase E3: periodic social evolution. Cheap early-outs on
    /// every logical frame; real work only once per SocialTickGameMinutes of
    /// game time (12.5 real seconds at the default 30-min game day), for one
    /// cluster at a time.
    /// </summary>
    /**
     * S0 W6: when the game date changes, close the metrics history day of every
     * populated cluster and, with debug.category.talemetrics on, log its metrics.
     */
    private void _rollSocialMetricsDay(DateTime gameNow)
    {
        if (gameNow.Date == _lastMetricsDate) return;
        _lastMetricsDate = gameNow.Date;

        foreach (int clusterIndex in _taleManager.GetPopulatedClusters())
        {
            var sample = _taleManager.RollSocialMetricsDay(clusterIndex, gameNow);
            if (sample != null && Is(_dcMetrics))
            {
                var day = sample.Value;
                string metrics = _taleManager.ComputeSocialMetrics(clusterIndex).ToLogLine();
                Trace(_dcMetrics, $"Cluster {clusterIndex} day {day.Date:yyyy-MM-dd}: " +
                      $"{day.MembershipChanges} membership changes, " +
                      $"+{day.GroupsCreated}/-{day.GroupsDissolved} groups. {metrics}");
            }
        }
    }


    /**
     * S0 W4: depopulate the clusters that have had no resident fragment for
     * the grace period. Once a second; real time, like the loader's own
     * fragment lifetimes.
     */
    private void _depopulateLeftClusters()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastResidencyCheck).TotalSeconds < 1.0) return;
        _lastResidencyCheck = now;


        var due = _taleManager.Residency.DueForDepopulate(
            _taleManager.GetPopulatedClusters(), now, TimeSpan.FromSeconds(DepopulateGraceSeconds));
        foreach (int clusterIndex in due)
        {
            Trace($"TALE: no fragment of cluster {clusterIndex} loaded for {DepopulateGraceSeconds:F0} s; depopulating.");
            _taleManager.DepopulateCluster(clusterIndex);
            _taleManager.Residency.Depopulated(clusterIndex);
            _lastRedetectGameTime.Remove(clusterIndex);
        }
    }


    /**
     * S0 W5: one slice of the background tick, and once per game hour a trace
     * of what it did (TaleManager debug category).
     */
    private void _advanceAbstractSchedules(DateTime gameNow)
    {
        _abstractTickStats.Add(_taleManager.AdvanceAbstractSchedules(
            gameNow, AbstractTickScanBudget, AbstractTickAdvanceBudget));

        var hour = new DateTime(gameNow.Year, gameNow.Month, gameNow.Day, gameNow.Hour, 0, 0);
        if (hour == _abstractTickStatsHour) return;
        if (_abstractTickStatsHour != DateTime.MinValue)
        {
            Trace(_dcTaleManager, $"Background tick {_abstractTickStatsHour:yyyy-MM-dd HH}:00: " +
                  $"{_abstractTickStats} over {_taleManager.GetPopulatedClusters().Count} populated clusters.");
        }
        _abstractTickStatsHour = hour;
        _abstractTickStats.Reset();

        if (Is(_dcMetrics)) _logDensityNearPlayer(gameNow);
    }


    /**
     * S0 W9 cross-check, once per game hour with debug.category.talemetrics:
     * NPCs within 100 m of the player by schedule (the counter the headless
     * --tale-arrival measurement uses) against the TALE entities actually there.
     */
    private void _logDensityNearPlayer(DateTime gameNow)
    {
        const float radius = 100f;
        var playerPos = M<nogame.modules.AutoSave>().GameState.PlayerPosition;

        var bySchedule = new NpcDensity(0, 0, 0);
        foreach (int clusterIndex in _taleManager.GetPopulatedClusters())
        {
            var d = NpcDensityCounter.CountNear(_taleManager.GetNpcsInCluster(clusterIndex),
                _taleManager.GetSpatialModel(clusterIndex), playerPos, radius, gameNow);
            bySchedule = new NpcDensity(bySchedule.Street + d.Street, bySchedule.Venue + d.Venue,
                bySchedule.HomeOrWork + d.HomeOrWork);
        }

        int byEntity = 0;
        foreach (var e in _engine.GetEcsWorld().GetEntities()
                     .With<engine.tale.components.TaleNpcId>()
                     .With<engine.joyce.components.Transform3ToWorld>().AsEnumerable())
        {
            var p = e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            float dx = p.X - playerPos.X, dz = p.Z - playerPos.Z;
            if (dx * dx + dz * dz <= radius * radius) byEntity++;
        }

        Trace(_dcMetrics, $"Density within {radius:F0} m of the player at {gameNow:HH:mm}: " +
                          $"schedules {bySchedule}, entities {byEntity}.");
        // S5-a (KAR-554, plan §7): the opportunities, both ways, beside the density they sit on.
        Trace(_dcMetrics, $"Opportunities near the player at {gameNow:HH:mm}: entities " +
                          $"{OpportunityProbe.NearPlayer(_engine, false).ToLogLine()}; schedules " +
                          $"{OpportunityProbe.NearPlayer(_engine, true).ToLogLine()}; " +
                          $"{_taleManager.Surfacing.Current.ToLogLine()}.");
    }


    /*
     * TALE S6-a (KAR-566; docs/tale/plans/done/TALE-S6-CROSS-CLUSTER.md §3.1): the one reading of
     * the player's city, once a real second. PlayerClusterIndex is -1 between cities; standing and
     * surfacing keep the last city (_standingClusterIndex). The reading drives the leave and return
     * rules (PlayerAwayTracker): leaving stamps the city, coming back after a while decays what its
     * NPCs think of the player. It also logs a city's arrival metrics (S0 W9).
     *
     * As built: ClusterWatch is itself a per-frame poll of ClusterList.GetClusterAt; polling the
     * same call here gives the same answer and needs no event ordering at activation and load.
     */
    private int _playerClusterIndex = -1;
    private int _standingClusterIndex = -1;
    private PlayerAwayTracker _away;
    private bool _awayRestart = true;
    private DateTime _lastClusterTrack;

    /// <summary>The city the player is in, or -1 between cities.</summary>
    public int PlayerClusterIndex => _playerClusterIndex;

    private void _trackPlayerCluster(DateTime gameNow)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastClusterTrack).TotalSeconds < 1.0) return;
        _lastClusterTrack = now;

        if (!_engine.Player.TryGet(out var ePlayer) || !ePlayer.IsAlive
            || !ePlayer.Has<engine.joyce.components.Transform3ToWorld>()) return;
        var playerPos = ePlayer.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
        int found = _clusterList?.GetClusterAt(playerPos)?.Index ?? -1;

        _away ??= new PlayerAwayTracker(_taleManager.GetPlayerLeftAt, _taleManager.SetPlayerLeftAt,
            (cluster, away, at) => _taleManager.DecayPlayerTrust(cluster, away, at));
        if (_awayRestart)
        {
            // At activation and after a load: here without having left anywhere (plan §3.1).
            _awayRestart = false;
            _away.Start(found, gameNow);
        }
        else
        {
            _away.MovedTo(found, gameNow);
        }
        _away.Tick(gameNow);

        if (found >= 0) _standingClusterIndex = found;
        if (found == _playerClusterIndex) return;
        _playerClusterIndex = found;
        if (Is(_dcMetrics) && found >= 0 && _taleManager.IsClusterPopulated(found))
        {
            Trace(_dcMetrics, $"Player entered cluster {found}: " +
                              $"{_taleManager.ComputeSocialMetrics(found).ToLogLine()}");
        }
    }


    /*
     * S1-f: once a real second, read the player's standing level in the
     * cluster the player was last inside (between clusters, the last one
     * stays; _trackPlayerCluster finds it) and publish it to the dialogue props
     * if it changed.
     */
    private DateTime _lastStandingPublish;

    private void _publishPlayerStanding()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastStandingPublish).TotalSeconds < 1.0) return;
        _lastStandingPublish = now;

        if (_standingClusterIndex < 0 || !_taleManager.IsClusterPopulated(_standingClusterIndex)) return;

        TaleNarrationBindings.PublishStanding(_taleManager.GetPlayerStanding(_standingClusterIndex,
            _tryGetGameNow() ?? default));
    }


    /*
     * S5-b (KAR-555): once a real second, the surfacing budget chooses what is shown around the
     * player - at most three within 100 m, one new one per update. Right after the standing publish,
     * so it reads the player's cluster found there.
     */
    private DateTime _lastSurfacing;

    private void _updateSurfacing()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastSurfacing).TotalSeconds < 1.0) return;
        _lastSurfacing = now;
        OpportunityProbe.UpdateSurfacing(_engine, _standingClusterIndex);
    }


    /**
     * S0 W8: while the editor is open, once a real second, copy one cluster
     * into a snapshot for the ImGui TALE panel, which renders on the render
     * thread and must not read TaleManager itself.
     */
    private void _buildDebugSnapshot(DateTime gameNow)
    {
        if (!(bool)Props.Get("engine.editor.isOpen", false)) return;
        var now = DateTime.UtcNow;
        if ((now - _lastDebugSnapshot).TotalSeconds < 1.0) return;
        _lastDebugSnapshot = now;

        Vector3 playerPos = default;
        if (_engine.Player.TryGet(out var ePlayer)
            && ePlayer.IsAlive && ePlayer.Has<engine.joyce.components.Transform3ToWorld>())
        {
            playerPos = ePlayer.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
        }

        var populated = _taleManager.GetPopulatedClusters();
        int playersCluster = _clusterList?.GetClusterAt(playerPos)?.Index ?? -1;
        int clusterIndex = _debugState.RequestedClusterIndex;
        if (clusterIndex < 0 || !populated.Contains(clusterIndex))
        {
            clusterIndex = populated.Contains(playersCluster) ? playersCluster
                : populated.Count > 0 ? populated[0] : -1;
        }

        int npcId = _debugState.RequestedNpcId;
        if (npcId < 0)
        {
            var eSelected = _debugState.SelectedEntity;
            if (eSelected != default && eSelected.IsAlive && eSelected.Has<engine.tale.components.TaleNpcId>())
                npcId = eSelected.Get<engine.tale.components.TaleNpcId>().NpcId;
        }

        try
        {
            _debugState.Latest = TaleDebugSnapshotBuilder.Build(
                _taleManager, clusterIndex, gameNow, playerPos, npcId, clusterIndex == playersCluster,
                OpportunityProbe.NearPlayer(_engine, bySchedule: false),
                OpportunityProbe.NearPlayer(_engine, bySchedule: true));
        }
        catch (InvalidOperationException)
        {
            // A spawn catch-up thread changed a schedule's dictionaries while
            // we copied them. Debug view: try again next second.
        }
    }


    private float _sinceGrudgeCheck;
    private string _driverLast;


    /*
     * KAR-559: why the approach driver sends nobody, traced when it changes (once a second it
     * would flood) - a walk-up that never starts is otherwise silent.
     */
    private void _driverState(string why)
    {
        if (why == _driverLast) return;
        _driverLast = why;
        if (why != null) Trace(_dcEntity, $"Approach driver: {why}.");
    }

    /*
     * TALE S4b T2 (KAR-541, plan §2.1): once a second, a materialised NPC within reach of the
     * walking player that holds a grudge (ConfrontationRules.HoldsGrudge) is told to confront
     * the player - its strategy decides whether its own state allows it. The nearest one only,
     * and only while nobody fights the player already. One driver for every walk-up: a grudge, the
     * racket, its offer (KAR-548) and, last, an NPC asking with its request (S5-c, KAR-556).
     */
    private void _lookForGrudges(float dt, DateTime gameNow)
    {
        _sinceGrudgeCheck += dt;
        if (_sinceGrudgeCheck < 1f) return;
        _sinceGrudgeCheck = 0f;

        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null || gameState.PlayerEntity != 1) { _driverState("the player is not on foot"); return; }
        // Nothing while a conversation or a scene runs (MayConverse stays true in a conversation,
        // KAR-548), a fight runs, or an NPC walks up.
        if (TaleNarrationBindings.Session != null) { _driverState($"NPC {TaleNarrationBindings.Session.NpcId} talks"); return; }
        if (!I.Get<nogame.modules.story.Narration>().MayStartTalking()) { _driverState("a narration runs"); return; }
        if (_taleManager.Confrontations.ActiveCount >= FightBook.MaxInstigators) { _driverState("a fight runs"); return; }
        if (_taleManager.Racket.WalkingUp >= 0) { _driverState($"NPC {_taleManager.Racket.WalkingUp} walks up"); return; }
        var roles = I.TryGet<RoleRegistry>();
        if (roles == null) return;

        Vector3 player = gameState.PlayerPosition;
        float rangeSq = RacketRules.OfferRange * RacketRules.OfferRange;
        bool canPay = gameState.Cash >= RacketRules.Fee;
        bool requestQuest = TaleNarrationBindings.PlayerHasRequestQuest();
        // T4 (KAR-548): racket statuses and group types, once per group per tick.
        var racket = new Dictionary<(int, int), RacketStatus?>();
        var entities = new List<DefaultEcs.Entity>();
        var candidates = new List<ApproachCandidate>();
        foreach (var e in _engine.GetEcsWorld().GetEntities()
                     .With<engine.tale.components.TaleNpcId>()
                     .With<engine.joyce.components.Transform3ToWorld>().AsEnumerable())
        {
            float dSq = Vector3.DistanceSquared(
                e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation with { Y = 0f },
                player with { Y = 0f });
            if (dSq > rangeSq) continue;
            int id = e.Get<engine.tale.components.TaleNpcId>().NpcId;
            var npc = _taleManager.GetSchedule(id);
            if (npc == null) continue;
            // KAR-585: a fighter is one with a fight style (its group's type, then its role).
            bool fighter = _taleManager.FightStyleOf(npc) != null;
            // The rule is shared with S5-a's opportunity scan (KAR-554).
            var code = _taleManager.ApproachCodeOf(npc, gameNow, canPay, racket);
            // S5-c (KAR-556): else it may walk up with its request - surfaced, known, the rate allows.
            if (code == ApproachCode.None && _taleManager.MayAsk(npc, gameNow, requestQuest)) code = ApproachCode.Ask;
            if (code == ApproachCode.None) continue;
            candidates.Add(new ApproachCandidate(entities.Count, dSq, code, fighter));
            entities.Add(e);
        }
        var (index, chosen) = ApproachChooser.Choose(candidates);
        if (index < 0)
        {
            /*
             * KAR-606: and say when no request can be asked because the last walk-up (a racket's
             * offer counts too) used the 2 game hours' one - a tale-sides flake hid behind this line.
             */
            string rate = _taleManager.WalkUps.RateAllows(gameNow)
                ? ""
                : $", no walk-up before {_taleManager.WalkUps.NextAllowed:HH:mm} (one per {WalkUpRateBook.GapGameHours} game hours)";
            _driverState($"nobody to send ({candidates.Count} candidates within {RacketRules.OfferRange} m, cash {gameState.Cash}{rate})");
            return;
        }
        _driverState(null);
        string evCode = chosen switch
        {
            ApproachCode.Grudge => "grudge",
            ApproachCode.Racket => nogame.characters.citizen.TaleEntityStrategy.RacketCode,
            ApproachCode.Ask => nogame.characters.citizen.TaleEntityStrategy.AskCode,
            _ => nogame.characters.citizen.TaleEntityStrategy.OfferCode
        };
        Trace(_dcEntity, $"Approach driver: sends NPC {entities[index].Get<engine.tale.components.TaleNpcId>().NpcId} ({evCode}).");
        I.Get<engine.news.EventQueue>().Push(new Event(
            nogame.characters.citizen.EntityStrategy.ConfrontEventPath(entities[index]), evCode));
    }


    private void _onSocialFrame(object sender, float dt)
    {
        if (_taleManager == null) return;
        _depopulateLeftClusters();

        var maybeNow = _tryGetGameNow();
        if (maybeNow == null) return;
        DateTime gameNow = maybeNow.Value;

        _advanceAbstractSchedules(gameNow);
        _taleManager.TickLiveSocial(gameNow);
        _lookForGrudges(dt, gameNow);
        _rollSocialMetricsDay(gameNow);
        _trackPlayerCluster(gameNow);
        _publishPlayerStanding();
        _updateSurfacing();
        _buildDebugSnapshot(gameNow);

        if (_lastSocialTickGameTime == DateTime.MinValue)
        {
            _lastSocialTickGameTime = gameNow;
            return;
        }
        if ((gameNow - _lastSocialTickGameTime).TotalMinutes < SocialTickGameMinutes) return;
        _lastSocialTickGameTime = gameNow;

        var clusters = _taleManager.GetPopulatedClusters();
        if (clusters.Count == 0) return;
        int clusterIndex = clusters[_socialTickRoundRobin++ % clusters.Count];

        // Encounters must see where the NPCs are now, not where the slice left them.
        _abstractTickStats.Add(_taleManager.CatchUpCluster(clusterIndex, gameNow));

        var npcs = _taleManager.GetNpcsInCluster(clusterIndex);
        if (npcs.Count == 0) return;
        var spatial = _taleManager.GetSpatialModel(clusterIndex);

        var stats = _socialEvolver.TickEncounters(clusterIndex, npcs, spatial, gameNow,
            (a, b, t, ctx) => _taleManager.OnLiveEncounter(clusterIndex, a, b, t, ctx));
        if (stats.Encounters > 0 || stats.PairsSampled > 0)
        {
            Trace(_dcSocial, $"Cluster {clusterIndex} tick @{gameNow:HH:mm}: " +
                  $"{stats.NpcsPresent} present, {stats.LocationsWithCompany} shared locations, " +
                  $"{stats.PairsSampled} pairs sampled, {stats.Encounters} encounters.");
        }

        _lastRedetectGameTime.TryGetValue(clusterIndex, out var lastRedetect);
        if ((gameNow - lastRedetect).TotalHours < RedetectGameHours) return;
        _lastRedetectGameTime[clusterIndex] = gameNow;

        var rstats = _taleManager.RedetectGroups(clusterIndex, _socialEvolver, GroupNameGenerator.Generate);
        if (rstats == null) return;
        string groupSummary = string.Join(", ", _taleManager.CopyGroupTable(clusterIndex).Values.Select(
            g => $"\"{g.Name}\" [{g.Type}] x{g.MemberIds.Count}"));
        Trace(_dcSocial, $"Cluster {clusterIndex} re-detect @{gameNow:HH:mm}: " +
              $"{rstats.Communities} communities ({rstats.KeptIdentity} kept identity, " +
              $"{rstats.Created} new, {rstats.Dissolved} dissolved). Groups: {groupSummary}");
    }




    private DateTime _gameNowOrStart() => _tryGetGameNow() ?? nogame.GameState.GameT0;


    /*
     * Narration event handlers may run after an await, off the logical
     * thread: run the action there and let the narration await it, so later
     * nodes of the script see the result. Nothing blocks the logical thread.
     */
    private Task _onLogicalThread(string what, Action action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.QueueMainThreadAction(() =>
        {
            try { action(); }
            catch (Exception e) { Warning($"TALE: {what} failed: {e.Message}"); }
            finally { tcs.TrySetResult(); }
        });
        return tcs.Task;
    }


    /// <summary>
    /// Handle ScriptEndedEvent (Phase C4, S1-c): when the conversation's own
    /// script ends, apply the default chat unless it was cut short by violence
    /// or the script applied an interaction itself. Another script ending — a
    /// quest narration started during the conversation — changes nothing.
    /// </summary>
    private void _onScriptEnded(engine.news.Event ev)
    {
        try
        {
            var session = TaleNarrationBindings.Session;
            if (session == null) return;
            string ended = (ev as engine.narration.ScriptEndedEvent)?.ScriptName ?? ev.Code;
            if (ended != session.ScriptName) return;

            var r = PlayerConversation.OnEnded(_taleManager, session, ended, _gameNowOrStart());
            Trace(r.Applied
                ? $"TALE: chat with NPC {session.NpcId}: trust {r.TrustBefore:F3} -> {r.TrustAfter:F3} (scale {r.Scale:F2})"
                : $"TALE: conversation with NPC {session.NpcId} ended without chat "
                  + $"(violence={session.CancelledByViolence}, explicit={session.AppliedInteraction})");
            TaleNarrationBindings.ClearNpcProps();
        }
        catch (Exception e)
        {
            Error($"TALE: Exception in _onScriptEnded: {e.Message}");
        }
    }
}
