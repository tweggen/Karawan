using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using engine.behave.components;
using engine.behave.systems;
using engine.geom;
using engine.joyce;
using engine.world;
using static engine.Logger;

namespace engine.behave;


/**
 * This modules counts the behaviors per fragment. This allows
 * the actual spawn operators to bring characters to life.
 */
public class SpawnController : AController
{
    private static readonly engine.Dc _dc = engine.Dc.SpawnController;

    private SpawnSystem _spawnSystem = new();
    private MetaGen _metaGen = I.Get<world.MetaGen>();

    private Queue<Action> _queueSpawnActions = new();


    /**
     * We run only Every nth frame. 
     */
    public int Every
    {
        get;
        set;
    } = 40;
    
    /**
     * Map of the actual spawn operators.
     */
    private Dictionary<Type, ISpawnOperator> _mapSpawnOperators = new();

    private Loader _loader;

    private bool _trace = false;
    
    BehaviorStats _behaviorStats = new();


    private void _findPopulatedFragments()
    {
        /*
         * This is the list of modules we need to fill with life.
         * Also, only within this list of fragments we need to keep characters
         * that have SpawnOperators associated.
         */
        var listPopulatedFragments = _loader.GetPopulatedFragments(FragmentVisibility.Visible3dNow);
        _populatedNow = new HashSet<Index3>(listPopulatedFragments);

        /*
         * Increase the generation.
         */
        _behaviorStats.ClearPerFrame();

        /*
         * Build the empty tree for the fragments that shall be visible and the
         * behaviors we want to monitor.
         */
        lock (_lo)
        {
            foreach (var kvpOperators in _mapSpawnOperators)
            {
                var perBehaviorStat = _behaviorStats.FindPerBehaviorStats(kvpOperators.Value, kvpOperators.Key);
                foreach (var idxFragment in listPopulatedFragments)
                {
                    var perFragmentStats = perBehaviorStat.FindPerFragmentStats(idxFragment);

                    /*
                     * Update the spawn status for popuplated areas.
                     */
                    perFragmentStats.SpawnStatus = kvpOperators.Value.GetFragmentSpawnStatus(
                        kvpOperators.Key, idxFragment);
                }
            }
        }
    }


    /**
     * KAR-598: the fragments populated in this round. The per-fragment stats outlive a fragment's
     * population (a fragment once populated keeps its last spawn status; an entity standing in a
     * fragment creates an entry), so spawning and polling the operators is limited to these -
     * polling a fragment tells TALE it is resident.
     */
    private HashSet<Index3> _populatedNow = new();


    private int _callCounter = 0;
    

    protected override void OnLogicalFrame(object? sender, float dt)
    {
        if (--_callCounter > 0) return;
        _callCounter = Every;
        
        /*
         * Make sure we have behavior status for every populated fragment, marking them
         * as current as required for this iteration.
         */
        _findPopulatedFragments();
        
        _spawnSystem.Update(_behaviorStats);

        /*
         * Now that we have the stats, iterate over it to trigger spawning
         * or killing of characters wherever required
         */
        foreach (var kvpBehavior in _behaviorStats.MapPerBehaviorStats)
        {
            ISpawnOperator op;

            lock (_lo)
            {
                if (!_mapSpawnOperators.TryGetValue(kvpBehavior.Key, out op))
                {
                    continue;
                }
            }

            /*
             * Help ourselves to optimize the are the operator may work in.
             */
            AABB aabb = op.AABB;

            /*
             * Now iterate through all fragments which might be populated
             * only in parts but actually should be.
             */
            foreach (var kvpFrag in kvpBehavior.Value.MapPerFragmentStats)
            {
                if (!aabb.Intersects(Fragment.GetAABB(kvpFrag.Key)))
                {
                    continue;
                }

                if (!_populatedNow.Contains(kvpFrag.Key))
                {
                    /*
                     * KAR-598: not populated (any more): nothing is spawned here, and the
                     * operator is not asked - asking would mark it resident again.
                     */
                    continue;
                }

                SpawnStatus? opStatus;
                PerFragmentStats perFragmentStats = kvpFrag.Value;
                opStatus = perFragmentStats.SpawnStatus;
                if (null == opStatus)
                {
                    try
                    {
                        opStatus = op.GetFragmentSpawnStatus(kvpBehavior.Key, kvpFrag.Key);
                    }
                    catch (Exception e)
                    {
                        Warning($"Exception while callinng GetFragmentSpawnStatus on ISpawnOperator: {e}");
                    }

                    perFragmentStats.SpawnStatus = opStatus;
                }

                /*
                 * We not only need to count the living characters, but also other characters
                 * that still are in creation or failed to be created at all.
                 */
                int nHopingCharacters = perFragmentStats.NumberEntities + opStatus.ResidentCharacters;

                /*
                 * Look if we need to create characters
                 */
                if (nHopingCharacters < opStatus.MinCharacters)
                {
                    var needCharacters = opStatus.MinCharacters - nHopingCharacters;
                    if (_trace)
                    {
                        Trace(_dc, $"@{kvpFrag.Key}: id {opStatus.Id} add {needCharacters} type {kvpBehavior.Key.FullName} "
                              + $"found {perFragmentStats.NumberEntities} creat {opStatus.InCreation} "
                              + $"dead {opStatus.Dead} min {opStatus.MinCharacters}");
                    }

                    for (int i = 0; i < needCharacters; ++i)
                    {
                        /*
                       * Note that we are calling an async method synchronously, thereby
                       * having several of them run in the background.
                       */
                        try
                        {
                            Action spawnAction = op.SpawnCharacter(kvpBehavior.Key, kvpFrag.Key, perFragmentStats);
                            _engine.Run(spawnAction);
                        }
                        catch (Exception e)
                        {
                            Error($"Exception spawning character: {e}");
                        }
                    }
                }

                int nLivingCharacters = perFragmentStats.NumberEntities + opStatus.ResidentCharacters - opStatus.IsDying;

                /*
                 * Then look if we need to terminate characters.
                 * Note that we only can kill characters that are not in creation any more
                 * and have not been born dead.
                 */
                if (nLivingCharacters > opStatus.MaxCharacters)
                {
                    /*
                     * The number of characters too much.
                     */
                    int basicallyTooMuch = nLivingCharacters - opStatus.MaxCharacters;

                    if (_trace)
                    {
                        Trace(_dc, $"@{kvpFrag.Key}: id {opStatus.Id} basicallyTooMuch {basicallyTooMuch} type {kvpBehavior.Key.FullName} "
                              + $"found {perFragmentStats.NumberEntities} creat {opStatus.InCreation} "
                              + $"dead {opStatus.Dead} min {opStatus.MinCharacters}");
                    }

                    /*
                     * We would be able to kill that much.
                     */
                    int realLiving = perFragmentStats.NumberEntities;

                    /*
                     * this is the number of items we still can spell dead.
                     */
                    int livingNotDoomed = realLiving - perFragmentStats.ToKill;

                    /*
                     * So we would increase the kill count by this
                     */
                    int increaseKillTargetTo = Int32.Min(livingNotDoomed, basicallyTooMuch);

                    perFragmentStats.ToKill += increaseKillTargetTo;

                    /*
                     * If ToKill is non-zero, spawn system will add specific entities to a list
                     * in the next iteration.
                     */
                }

            }
        }
        
        /*
         * After that, iterate through fragments that might still be overpopulated,
         * identifying characters to kill.
         *
         * Unfortunately, we need to iterate through all fragments, not only over the populated ones.
         */
        
        foreach (var kvpBehavior in _behaviorStats.MapPerBehaviorStats)
        {
            var op = kvpBehavior.Value.SpawnOperator;
            
            foreach (var kvpFrag in kvpBehavior.Value.MapPerFragmentStats)
            {
                var perFragmentStats = kvpFrag.Value;
                
                if (perFragmentStats.PossibleVictims != null)
                {
                    if (perFragmentStats.ToKill > 0 && perFragmentStats.PossibleVictims.Count > 0)
                    {
                        /*
                         * We need to kill something.
                         * At this point, we could do an educated prioritization of what to kill.
                         * However, for now, before we analysed any of the performance metrics,
                         * just kill anything.
                         */
                        int killNow = Int32.Min(perFragmentStats.ToKill, perFragmentStats.PossibleVictims.Count);
                        List<(Index3, DefaultEcs.Entity)>? listKills = null;
                        if (killNow > 0)
                        {
                            listKills = new(killNow);
                            if (_trace) Trace($"@{kvpFrag.Key}: Adding {killNow} doomed entities.");
                            perFragmentStats.ToKill -= killNow;
                            for (int i = 0; i < killNow; ++i)
                            {
                                var si = perFragmentStats.PossibleVictims[i];
                                ref var cBehavior = ref si.Entity.Get<Behavior>();
                                if (cBehavior.MayBePurged())
                                {
                                    cBehavior.MaxDistance = -1;
                                    listKills.Add((kvpFrag.Key, si.Entity));
                                }
                                else
                                {
                                    Error($"Should not be here at all with entity ${si.Entity}");
                                    perFragmentStats.ToKill++;
                                }
                            }
                            try
                            {
                                op.TerminateCharacters(listKills);
                            }
                            catch (Exception e)
                            {
                                Warning($"Exception while TerminateCharacter on SpawnOperator: {e}");
                            }

                        }
                    }

                    /*
                     * In any case, reset the list.
                     */
                    perFragmentStats.PossibleVictims.Clear();
                }
            }
        }
    }


    public void RemoveSpawnOperator(IBehavior behavior, ISpawnOperator op)
    {
        lock (_lo)
        {
            _mapSpawnOperators.Remove(behavior.GetType());
        }
    }
    

    /**
     * Force-spawn a character of the given behavior type at the specified world position.
     */
    public void ForceSpawn(Type behaviorType, System.Numerics.Vector3 position)
    {
        ISpawnOperator op;
        lock (_lo)
        {
            if (!_mapSpawnOperators.TryGetValue(behaviorType, out op))
            {
                return;
            }
        }

        var action = op.SpawnCharacterAt(position);
        if (action != null)
        {
            _engine.Run(action);
        }
    }


    /** The operator spawning characters of <paramref name="behaviorType"/>, if one is registered. */
    public bool TryGetSpawnOperator(Type behaviorType, out ISpawnOperator op)
    {
        lock (_lo)
        {
            return _mapSpawnOperators.TryGetValue(behaviorType, out op);
        }
    }


    public void AddSpawnOperator(ISpawnOperator op)
    {
        Type behaviorType = op.BehaviorType;
        lock (_lo)
        {
            if (_mapSpawnOperators.ContainsKey(behaviorType))
            {
                ErrorThrow<ArgumentException>(
                    $"Spawn operator for behavior {behaviorType.FullName} already registered.");
            }

            _mapSpawnOperators[behaviorType] = op;
        }
    }


    /**
     * KAR-598: the fragment stays loaded but is no longer populated in 3D (the map still requests
     * it). An unloaded fragment takes everything it owns with it (Fragment.RemoveFragmentEntities);
     * this one keeps what its fragment operators made - buildings, cubes, trams, which nothing
     * makes again - and loses only the characters spawned for it: those owned by it whose
     * behaviour a spawn operator spawns. The operators then purge it; TALE also dooms the NPC
     * entities it recorded as owned there, whose behaviours it never registers.
     * Logical thread only, as the loader that calls it.
     */
    public void DepopulateFragment(Index3 idxFragment, int fragmentId)
    {
        HashSet<Type> spawnedTypes;
        lock (_lo)
        {
            spawnedTypes = new HashSet<Type>(_mapSpawnOperators.Keys);
        }

        List<DefaultEcs.Entity> listDoomed = new();
        foreach (var entity in _engine.GetEcsWorld().GetEntities()
                     .With<engine.world.components.Owner>()
                     .With<Behavior>()
                     .AsEnumerable())
        {
            if (entity.Get<engine.world.components.Owner>().Id != fragmentId) continue;
            var provider = entity.Get<Behavior>().Provider;
            if (provider != null && spawnedTypes.Contains(provider.GetType()))
            {
                listDoomed.Add(entity);
            }
        }

        Trace(_dc, $"Fragment {idxFragment} depopulated: {listDoomed.Count} spawned characters go.");
        if (listDoomed.Count > 0)
        {
            _engine.AddDoomedEntities(listDoomed);
        }

        PurgeFragment(idxFragment);
    }


    /**
     * Purge all information for a given fragment once the fragment is unloaded, or (KAR-598)
     * once it stays loaded but is no longer populated in 3D.
     */
    public void PurgeFragment(Index3 idxFragment)
    {
        IImmutableList<ISpawnOperator> ops;
        lock (_lo)
        {
            ops = _mapSpawnOperators.Values.ToImmutableList();

            /*
             * A stale spawn status would otherwise be used again for this fragment.
             */
            foreach (var kvpBehavior in _behaviorStats.MapPerBehaviorStats)
            {
                kvpBehavior.Value.MapPerFragmentStats.Remove(idxFragment);
            }
        }

        foreach (var op in ops)
        {
            try
            {
                op.PurgeFragment(idxFragment);
            }
            catch (Exception e)
            {
                Warning($"Exception while calling PurgeFragment on SpawnOperator: {e}");
            }
        }
    }
    
    
    protected override void OnModuleDeactivate()
    {
        /*
         * Purge whatever spawns would have been scheduled.
         */
        _queueSpawnActions.Clear();
    }
    
    
    protected override void OnModuleActivate()
    {
        _loader = _metaGen.Loader;
    }
}