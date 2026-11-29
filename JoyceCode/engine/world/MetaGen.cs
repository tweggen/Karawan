
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using static engine.Logger;
using System.Threading.Tasks;
using engine.meta;

namespace engine.world;

public class MList<T>
{
    private readonly object _lo;
    private List<T> _list = new();

    public void Add(T o)
    {
        lock (_lo)
        {
            _list.Add(o);
        }
    }


    public void Remove(T o)
    {
        lock (_lo)
        {
            _list.Remove(o);
        }
    }
    
    
    public IImmutableList<T> List()
    {
        lock (_lo)
        {
            return _list.ToImmutableList();
        }
    }

    public MList(object lo)
    {
        _lo = lo;
    }
}


public class MetaGen
{
    private static readonly engine.Dc _dc = engine.Dc.MetaGen;

    public static float FragmentSize = 400f;
    public static Vector3 FragmentSize3 = new(FragmentSize, FragmentSize, FragmentSize);
    public static Vector2 FragmentSize2 = new(FragmentSize, FragmentSize);
    public static float MaxWidth = 90000f;
    public static float MaxHeight = 90000f;
    public static Vector2 MaxSize = new(MaxWidth, MaxHeight);

    public static readonly geom.AABB AABB = new(
        new Vector3(-MaxWidth, -10000, -MaxHeight),
        new Vector3(MaxWidth, 10000, MaxHeight));

    public static float ClusterNavigationHeight = 3f;
    public static float VoidNavigationHeight = 3.5f;
    public static float ClusterStreetHeight = 2.0f;
    public static float QuarterSidewalkOffset = 0.15f;

    /**
     * How tall one storey of a building is.
     *
     * One copy, because three things have to agree on it: QuarterGenerator sizes a
     * building in storeys, nogame's house operator sizes a shop window in them, and
     * streets.generation.BuildingFooting snaps a shopfront to the lowest storey at or
     * above the pavement in front of it. A shop half a storey out is a shop whose window
     * and whose interaction point are on different floors.
     */
    public static float StoryHeight = 3f;

    /**
     * The smallest piece of ground anybody builds a building on, in square metres.
     *
     * ⚠️ AN OWNER-GIVEN REAL-WORLD NUMBER, in the same sense StoryHeight above is one, and
     * it is beside StoryHeight for that reason rather than because two subsystems read it:
     * these are the two dimensions of "what a building is" that the generator is not free
     * to derive. The owner's words, 2026-09-08:
     *
     *      "I think it's safe to assume that in real world, the smallest buildings (apart
     *      from temporary things like tents) would be a 10m2 building, in the context of
     *      slums or small convenience stores, but not really in city centers."
     *
     * Do not tune it and do not scale it with downtownness without saying so. The second
     * half of that sentence is an observation about where such buildings occur and not an
     * instruction to make the floor depend on where the block is - measured, the floor
     * fires on about 1 % of downtown blocks and 0.4 % of outlying ones, so it binds a
     * little MORE downtown rather than less, and it is a flat floor everywhere (§7y.1).
     *
     * It is an AREA and nothing else, which is what was asked for. Area alone does not
     * bound a sliver - §7y.6 counted fourteen buildings of the shipped world under two
     * metres thick, the thinnest 0.32 m thick with a 95.7 m perimeter round 17.2 m² of
     * floor, and every one of them clears this floor several times over. That is the
     * second decision and it is MinBuildingWidth below.
     */
    public static float MinBuildingArea = 10f;

    /**
     * The narrowest a building may be, in metres, measured across rather than along.
     *
     * ⚠️ THE SECOND HALF OF "WHAT IS A BUILDING", asked for by the owner on 2026-09-09 with
     * the number left to be derived, and derived rather than chosen (§7z.1):
     *
     *   - `QuarterGenerator._designBuilding` has held a building whose shortest side is
     *     2.0 m or less to a SINGLE STOREY since long before any of this work. The tree
     *     already states that below two metres of side, a thing is barely a building; this
     *     is the same magnitude in the same domain, deciding existence where that decides
     *     height.
     *   - Measured over the seventy shipped cities, that is where the sliver population
     *     ends. Fourteen flag-on buildings are under 2 m thick and every one of them is a
     *     ribbon - the thinnest 0.32 m over a 95.7 m perimeter. Flag off there are none at
     *     all, so this floor does not move the flat city by a single building.
     *
     * ⚠️ IT IS A FLOOR AND NOT THE NATURAL BREAK, which is said out loud because the two
     * are half a metre apart. The distribution's own cliff is at about 2.55 m: four more
     * ribbons stand between 2.0 and 2.5 m (the worst 140 m² of floor 2.17 m thick round a
     * 206 m perimeter), and immediately above them begins the run of perfectly good compact
     * triangles that sit exactly on MinBuildingArea - an equilateral triangle of 10 m² is
     * 2.77 m thick, so anything much over 2.5 would start refusing the smallest building
     * the owner's own area rule permits. Two metres was the derived number and safely
     * below that; moving it was left to the owner.
     *
     * ⚠️ OWNER DECISION 2026-11-29 (KAR-510): 2.5 m, at the natural break - the four ribbons
     * between 2.0 and 2.5 m go too. Still below the 2.77 m of the smallest equilateral
     * building the area floor allows, so no compact 10 m² building is refused by width.
     *
     * The instrument is NOT minHouseSide. A polygon's shortest SIDE is short at a mitred
     * corner as often as on a sliver - 1442 flag-off and 921 flag-on BUILDINGS still have a
     * side under 2 m after this rule and they are ordinary fat ones, against the 0 and 14
     * it removed - so the question is asked as "does this piece of land survive being inset
     * by MinBuildingWidth / 2 all round", through
     * streets.generation.BlockGraph.SurvivesInsetBy, which is §7x's half-width expression
     * at one radius.
     */
    public static float MinBuildingWidth = 2.5f;

    public Vector3 MaxPos;
    public Vector3 MinPos;

    /**
     * FragmentSize / 20. We should compute this
     */
    public static int GroundResolution = 20;

    public static bool TRACE_WORLD_LOADER = false;
    public static bool TRACE_FRAGMENT_OPEARTORS = false;
    public static bool TRACE_CLUSTER_OPEARTORS = false;

    public static float CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE = 2.0f;

    private Loader _loader = null;

    public Loader Loader
    {
        get => _loader;
    }

    /**
     * This is our seed. It also will be used for other sub-parts of
     * the world-
     */
    private string _myKey;

    private object _lo = new();

    public MList<engine.world.IWorldOperator> WorldBuildingOperators { get; }
    public MList<engine.world.IWorldOperator> WorldPopulatingOperators { get; }
    public MList<world.IClusterOperator> ClusterOperators;
    
    private meta.ExecDesc _edRoot;
    private meta.AExecNode _enRoot;
 
    
    public meta.ExecDesc EdRoot
    {
        get => _getEdRoot();
        set => _setEdRoot(value);   
    }


    private meta.ExecDesc _getEdRoot()
    {
        lock (_lo)
        {
            return _edRoot;
        }
    }


    private AExecNode _getEnRoot()
    {
        ExecDesc edRoot;
        lock (_lo)
        {
            if (_enRoot != null)
            {
                return _enRoot;
            }

            edRoot = _edRoot;
        }
        /*
         * Yes, this is a race condition.
         */
        AExecNode enRoot = null;
        if (edRoot != null)
        {
            try
            {
                enRoot = engine.meta.ExecNodeFactory.CreateExecNode(
                    edRoot,
                    new ExecScope(
                        new Dictionary<string, object>()
                        {
                            { "strKey", _myKey }
                        },
                        new Dictionary<string, Func<IEnumerable<object>>>()
                        {
                            { "clusterDescList", I.Get<ClusterList>().GetClusterList }
                        }
                    )
                );
                lock (_lo)
                {
                    _enRoot = enRoot;
                }
            }
            catch (Exception e)
            {
                Error($"Exception compiling fragment operator tree: {e}.");
                enRoot = null;
            }
        }
        return enRoot;
    }
    

    private void _setEdRoot(meta.ExecDesc edRoot)
    {
        Trace(_dc, $"Setting new execdescription.");

        lock (_lo)
        {
            _enRoot = null;
            _edRoot = edRoot;
        }
    }


    static public void GetFragmentRect(int i, int k, out engine.geom.Rect2 rect2)
    {
        float fs = FragmentSize;
        rect2 = new()
        {
            A = new((float)((i * fs) - fs / 2.0), (float)((k * fs) - fs / 2.0)),
            B = new((float)(((i + 1) * fs) - fs / 2.0), (float)(((k + 1) * fs) - fs / 2.0))
        };
    }

    public void ApplyClusterOperators(ClusterDesc clusterDesc)
    {
        if (null == clusterDesc)
        {
            throw new System.ArgumentException($"WorldMetaGen.applyClusterOperators(): clusterDesc is null.");
        }

        if (TRACE_CLUSTER_OPEARTORS) Trace(_dc,$"WorldMetaGen: Calling cluster operators for {clusterDesc.Name}...");

        var e = I.Get<Engine>();

        foreach (var opCluster in ClusterOperators.List())
        {
            try
            {
                opCluster.ClusterOperatorApply(clusterDesc);
            }
            catch (Exception x)
            {
                Error($"Caught exception while applying cluster operator for cluster {clusterDesc.Name}: {x}");
            }
        }
    }
    

    /**
     * Some major work is lifted here, so there are some basic optimizations.
     * So we perform an (inefficient) clipping, which operator shall be scheduled
     * at all. And if there are too much, we offload the task creation to a task
     * of its own.
     */
    public void ApplyFragmentOperators(world.Fragment fragment, engine.world.FragmentVisibility visib)
    {
        if (null == fragment)
        {
            throw new System.ArgumentException($"WorldMetaGen.applyFragmentOperators(): fragment is null.");
        }

        if (TRACE_FRAGMENT_OPEARTORS) Trace(_dc,$"WorldMetaGen: Calling fragment operators for {fragment.GetId()}...");
        
        var e = fragment.Engine;


        /*
         * Get and possibly compile the fragment operator tree.
         */
        AExecNode enRoot = _getEnRoot();

        if (null != enRoot)
        {
            e.Run(() => {
                Task tApplyFragmentOperators = enRoot.Execute((object instance) =>
                {
                    var op = instance as IFragmentOperator;
                    if (null != op)
                    {
                        op.FragmentOperatorGetAABB(out var aabb);
                        if (!aabb.IntersectsXZ(fragment.AABB))
                        {
                            return null;
                        }

                        if (TRACE_FRAGMENT_OPEARTORS) Trace(_dc,$"Running Fragment Operator \"{op.FragmentOperatorGetPath()}\".");

                        return e.Run(() =>
                        {
                            try
                            {
                                return op.FragmentOperatorApply(fragment, visib)();
                            }
                            catch (Exception e)
                            {
                                Trace(_dc,$"Exception calling fragment operator: {e}.");
                            }
                            return Task.CompletedTask;
                        });
                    }
                    else
                    {
                        ErrorThrow("Invalid operator instance specified.", m => new InvalidOperationException(m));
                        return null;
                    }
                });
                fragment.Visibility.How |= visib.How;
            });

        }
    }
    

    /**
     * Execute all world operators for this metagen.
     * This can be terrain generatation, cluster generation etc. .
     */
    private void _applyWorldOperators(MList<IWorldOperator> operators)
    {
        Trace(_dc, $"WorldMetaGen: Calling operators...");
        Task applyTask = new Task(async () =>
        {
            foreach (var o in operators.List())
            {
                try
                {
                    var oppath = o.WorldOperatorGetPath();
                    Trace(_dc,$"WorldMetaGen.applyWorldOperators(): Applying operator '{oppath}'...");
                    // var t0 = Sys.time();
                    await o.WorldOperatorApply()();
                    // var dt = Sys.time() - t0;
                    // trace( 'WorldMetaGen.applyWorldOperators(): Applying operator "$oppath" took $dt.');
                }
                catch (Exception e)
                {
                    Warning($"WorldMetaGen.applyWorldOperators(): Unknown exception applying world operator: {e}");
                }
            }
        });
        applyTask.RunSynchronously();

        Trace(_dc, $"WorldMetaGen: Done calling world operators.");
    }
    

    /**
     * Call this after you added all of the modules.
     * This invokes all the world-building operators. Calling this might be
     * required to create vital infrastructure.
     * They may not call the world loader.-
     */
    public void SetupComplete()
    {
        _applyWorldOperators(WorldBuildingOperators);
    }


    /**
     * Call this after the world has been globally initialised.
     * It initializes global, non-per-fragment characters and objects.
     * They already may use the world loader.
     */
    public void Populate()
    {
        _applyWorldOperators(WorldPopulatingOperators);
    }
    
    
    public MetaGen()
    {
        _myKey = "mydear";

        WorldBuildingOperators = new(_lo);
        WorldPopulatingOperators = new(_lo);
        ClusterOperators = new(_lo);
        
        MaxPos = new Vector3(MaxWidth / 2f - 1f, 0f, MaxHeight / 2f - 1f);
        MinPos = new Vector3(-MaxWidth / 2f + 1f, 0f, -MaxWidth / 2f + 1f);

        WorldBuildingOperators.Add(new engine.world.GenerateClustersOperator(_myKey));

        MetaGenLoader metaGenLoader = new(this);
    }


    public void SetLoader(in world.Loader loader)
    {
        _loader = loader;
    }
}


