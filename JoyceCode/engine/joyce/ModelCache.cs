
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using BepuPhysics;
using BepuPhysics.Collidables;
using builtin.loader;
using builtin.tools;
using engine;
using engine.geom;
using engine.joyce.components;
using engine.physics;
using static engine.Logger;

namespace engine.joyce;


public class ModelCache
{
    private static readonly engine.Dc _dc = engine.Dc.Animation;

    private engine.Engine _engine = I.Get<engine.Engine>();

    /**
     * The fbx importer, if one is present in this process (WP-4.4).
     *
     * A hook rather than a direct call because the importer no longer ships with
     * the game: it lives in JoyceFbx, referenced by Chushi and the test suite
     * only, which is what keeps Silk.NET.Assimp and libassimp.so out of the
     * runtime binaries. Chushi assigns this during startup.
     */
    public static Func<string, ModelProperties, Task<Model>>? FbxLoader = null;


    internal class ConsumerEntry
    {
        public SemaphoreSlim Sem = new(0);
    }
    
    
    internal class ModelCacheEntry
    {
        public object LockObject = new();

        public List<ConsumerEntry> ConsumerList = new();
        
        public enum EntryState
        {
            Placeholder,
            PlaceholderLoading,
            Loaded,
            Error
        };
        public Model Model;
        public EntryState State;
        public readonly ModelCacheParams ModelCacheParams;

        public ModelCacheEntry(ModelCacheParams mcp)
        {
            ModelCacheParams = mcp;
        }
    };

    
    /**
     * This protects the dictionary.
     */
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyLocks = new ConcurrentDictionary<string, SemaphoreSlim>();

    
    /**
     * This is the actual cache of models we keep.
     */
    private readonly ConcurrentDictionary<string, ModelCacheEntry> _cache = new ConcurrentDictionary<string, ModelCacheEntry>();
    
    
    private Task<Model> _instantiateModelParams(
        Model model,
        ModelProperties modelProperties,
        InstantiateModelParams? p)
    {
        return _engine.Run(() =>
        {
            var mnInstance = model.FirstInstanceDescNode;
            if (mnInstance != null && !model.IsHierarchical)
            {
                var id = mnInstance.InstanceDesc;

                /*
                 * If this is an non-hjierarchical model, we bake the model params
                 * directly into the instancedesc.
                 *
                 * The model adjustment matrix is
                 * stored inside the InstanceDescription's ModelTranslation matrix.
                 */

                Matrix4x4 m = Matrix4x4.Identity;
                /*
                 * Note that the results of the adjust matrix always are
                 * relative to the mesh itself.
                 *
                 * So when baking in other transforms, it's mesh adjustment
                 * first, then other transforms, such as the nodes above
                 * the mesh in the model tree.
                 */
                id.ComputeAdjustMatrix(p, ref m);
                id.ModelTransform *= m;
                id.ModelTransform *= model.FirstInstanceDescTransformWithInstance;
                id.MaxDistance = p!=null?p.MaxVisibilityDistance:200f;
            }
            return model;
        });
    }
    
    
    private Task<Model> _fromFile(
        string url, ModelProperties modelProperties)
    {
        /*
         * Baked first (WP-4.3). A mo-{hash} file is the same graph the importer
         * would have produced - AC-4.2 asserts that per model - so preferring it
         * is not a fallback but the normal route, and the importer below is what
         * remains for assets that have not been baked.
         *
         * Only fbx is probed. The bake exists because fbx has no runtime importer
         * any more; obj and glb still have theirs, so probing them just asked the
         * asset layer for a file that was never going to be there and logged a
         * warning per model - which is what a Windows run of the first cut showed,
         * one "Attempt to open unknown resource mo-..." per car.
         */
        if (url.EndsWith(".fbx")
            && Model.TryLoadBaked(url, modelProperties, out var bakedModel)
            && bakedModel != null)
        {
            return _engine.Run(() =>
            {
                bakedModel.FinishBaked(modelProperties);
                return bakedModel;
            });
        }

        if (url.EndsWith(".obj"))
        {
            return I.Get<Obj>().LoadModelInstance(url, modelProperties);
        } else if (url.EndsWith(".fbx"))
        {
            /*
             * WP-4.4: fbx import is a BUILD-TIME capability now. The importer lives
             * in JoyceFbx, which only Chushi and the tests reference, so it is
             * absent from the shipped game together with Assimp. Chushi installs
             * itself here; in the game this is null, and reaching this point means
             * something asked for an fbx that was never baked.
             */
            var fbxLoader = FbxLoader;
            if (null == fbxLoader)
            {
                ErrorThrow($"No fbx importer is available for url {url}. Models must be baked "
                           + "into mo-{hash} files by Chushi; fbx import is build-time only.",
                    m => new InvalidOperationException(m));
                return _engine.Run(() => new Model());
            }

            return fbxLoader(url, modelProperties);
        } else if (url.EndsWith(".glb"))
        {
            return GlTF.LoadModelInstance(url, modelProperties);
        }
        else
        {
            ErrorThrow($"Unsupported file format for url {url}.", m => new ArgumentException(m));
            return _engine.Run(() => new Model());
        }
    }


    private async Task<Model> _obtain(ModelCacheEntry mce)
    {
        var mcp = mce.ModelCacheParams;
        var model = await _fromFile(mcp.Url, mcp.Properties);

        if (mcp.Params != null && (mcp.Params.GeomFlags & InstantiateModelParams.REQUIRE_ROOT_INSTANCEDESC) != 0)
        {
            if (null == model.ModelNodeTree || null == model.ModelNodeTree.RootNode || null == model.ModelNodeTree.RootNode.InstanceDesc)
            {
                ErrorThrow($"Reading url {mcp.Url} model does not have a root model instance defined.",
                    m => new ArgumentException(m));
            }
        }

        model = await _instantiateModelParams(model, mcp.Properties, mcp.Params);

        model = FindLights.Process(model);
        
        return model;
    }


    private SemaphoreSlim _sem(string hash)
    {
        var keyLock = _keyLocks.GetOrAdd(hash, x => new SemaphoreSlim(1));
        return keyLock;
    }
    
    
    async Task _tryLoad(ModelCacheEntry mce)
    {
        var mcp = mce.ModelCacheParams;
        lock (mce.LockObject)
        { 
            /*
             * Only start loading if the model is in placeholder state.
             */
            if (mce.State != ModelCacheEntry.EntryState.Placeholder)
            {
                return;
            }

            mce.State = ModelCacheEntry.EntryState.PlaceholderLoading;
        }

        try
        {
            Model model = await _obtain(mce);

            /*
             * transition to the proper state and notify the owners.
             */
            await _engine.TaskMainThread(() =>
            {
                lock (mce.LockObject)
                {
                    mce.Model.FillPlaceholderFrom(model);
                    mce.State = ModelCacheEntry.EntryState.Loaded;
                    foreach (var ce in mce.ConsumerList)
                    {
                        ce.Sem.Release();
                    }

                    mce.ConsumerList.Clear();
                    // Trace($"Resolved #{mcp.Url}");
                }
            });

        }
        catch (Exception exception)
        {
            Error(_dc, $"Unable to load model {mcp}: {exception}.");
            lock (mce.LockObject)
            {
                mce.State = ModelCacheEntry.EntryState.Error;
                foreach (var ce in mce.ConsumerList)
                {
                    ce.Sem.Release();
                }
                mce.ConsumerList.Clear();
            }
        }
    }

    
    private ModelCacheEntry _triggerLoad(ModelCacheParams mcp)
    {
        string hash = mcp.GetHashCode();
        bool tryLoad = false;

        ModelCacheEntry modelCacheEntry;

        var keyLock = _sem(hash);
        /*
         * Deliberately a plain, unmanaged wait: this semaphore only guards the
         * cache dictionary lookup below - microseconds, and never held across
         * anything that waits for queued tasks - so it cannot take part in a
         * scheduler starvation cycle. The long waits in this class are async.
         */
        keyLock.Wait();
        try
        {
            /*
             * Obtain an existing model structure or create a new one.
             * Note, that both of these operations are atomic and return
             * a valid model structure. Which, however, might change
             * asynchronously.
             */
            if (!_cache.TryGetValue(hash, out modelCacheEntry))
            {
                modelCacheEntry = new(mcp);
                modelCacheEntry.Model = new Model() { Name = $"Lading {mcp.Url}"};
                modelCacheEntry.State = ModelCacheEntry.EntryState.Placeholder;
                _cache.TryAdd(hash, modelCacheEntry);
                
                /*
                 * Trigger async loading of item.
                 */
                tryLoad = true;

            }
            else
            {
                /*
                 * Then we have the modelCacheEntry
                 */
            }
        }
        finally
        {
            keyLock.Release();
        }

        
        /*
         * If the model had not been loaded before, trigger loading of the model.
         */
        if (tryLoad)
        {
            Task.Run(() =>
            {
                _tryLoad(modelCacheEntry);
            });
        }

        return modelCacheEntry;
    }


    private void _triggerBuildEntities(DefaultEcs.Entity eTarget, Model model, ModelCacheParams mcp)
    {
#if true
        _engine.QueueMainThreadAction(() =>
        {
            /*
             * Actually build it up.
             */
            BuildPerInstance(eTarget, model, mcp);
        });
#else
        ModelBuilder modelBuilder = new(_engine, model, mcp.Params);
        modelBuilder.BuildEntity(eTarget);
#endif
    }
    
    
    /**
     * Immediately return a model which has an instance desc that we
     * already can use even if it has not been filled with content.
     * Build this instance asynchronously in the background.
     */
    public Model InstantiatePlaceholder(DefaultEcs.Entity eTarget, ModelCacheParams mcp)
    {
        // Trace($"Called with url {mcp.Url}");
        ModelCacheEntry mce = _triggerLoad(mcp);

        ConsumerEntry ce = null;
        Model? model = null;
        bool wasLoaded = false;
        
        lock (mce.LockObject)
        {
            /*
             * Look, if we already can return, because the entry has the right type.
             */
            lock (mce.LockObject)
            {
                // need to go on looping for "placeholder" as well.
                switch (mce.State)
                {
                    case ModelCacheEntry.EntryState.Error:
                        ErrorThrow<InvalidOperationException>($"Unable to load model {mcp}.");
                        // ErrorThrow never returns
                        break;
                
                    case ModelCacheEntry.EntryState.Loaded:
                        model = mce.Model;
                        wasLoaded = true;
                        break;
                    
                    case ModelCacheEntry.EntryState.Placeholder:
                    case ModelCacheEntry.EntryState.PlaceholderLoading:
                        /*
                         * Still loading, make ourselves wait.
                         */
                        ce = new();
                        mce.ConsumerList.Add(ce);
                        model = mce.Model;
                        wasLoaded = false;
                        break;
                }
            }
        }
        
        /*
         * Remember what we are built from.
         */
        _engine.QueueMainThreadAction(() =>
        {
            eTarget.Set(new FromModel() { Model = model, ModelCacheParams = mcp });
        });
        
        if (wasLoaded)
        {
            /*
             * Was loaded? Then trigger building per instance right now.
             */
            _triggerBuildEntities(eTarget, model, mcp);
        } 
        else
        {

            /*
             * Not loaded yet? then wait async.
             */

            ce.Sem.WaitAsync().ContinueWith(tWait =>
            {
                /*
                 * Look, if we already can return, because the entry has the right type.
                 */
                lock (mce.LockObject)
                {
                    // need to go on looping for "placeholder" as well.
                    switch (mce.State)
                    {
                        case ModelCacheEntry.EntryState.Error:
                        default:
                            ErrorThrow<InvalidOperationException>($"Unable to load model {mcp}.");
                            // TXWTODO: We would need to invalidate the model that already had been returned.
                            break;

                        case ModelCacheEntry.EntryState.Loaded:
                            break;
                    }
                }
                _triggerBuildEntities(eTarget, model, mcp);
            });
        }
        
        return model;
    }


    /**
     * Create an instance of the given model.
     *
     * The model might be loaded, generated or just replicated
     * from memory.
     */
    public async Task<Model> LoadModel(ModelCacheParams mcp)
    {
        // Trace($"Called with url {mcp.Url}");
        ModelCacheEntry mce = _triggerLoad(mcp);

        ConsumerEntry ce = null;
        Model? model = null;
        
        /*
         * Look, if we already can return, because the entry has the right type.
         */
        lock (mce.LockObject)
        {
            // need to go on looping for "placeholder" as well.
            switch (mce.State)
            {
                case ModelCacheEntry.EntryState.Error:
                    ErrorThrow<InvalidOperationException>($"Unable to load model {mcp}.");
                    // ErrorThrow never returns
                    break;
                
                case ModelCacheEntry.EntryState.Loaded:
                    model = mce.Model;
                    break;
                
                case ModelCacheEntry.EntryState.Placeholder:
                case ModelCacheEntry.EntryState.PlaceholderLoading:
                    /*
                     * Still loading, make ourselves wait.
                     */
                    ce = new();
                    mce.ConsumerList.Add(ce);
                    break;
            }
        }

        /*
         * We already have a model? Then trigger per instance work.
         */
        if (model == null)
        {
            /*
             * Wait, until someone wakes are callers up.
             */
            await ce.Sem.WaitAsync();
            /*
             * Look, if we already can return, because the entry has the right type.
             */
            lock (mce.LockObject)
            {
                // need to go on looping for "placeholder" as well.
                switch (mce.State)
                {
                    default:
                    case ModelCacheEntry.EntryState.Error:
                        ErrorThrow<InvalidOperationException>($"Unable to load model {mcp.Params?.Name}.");
                        // TXWTODO: We would need to invalidate the model that already had been returned.
                        break;

                    case ModelCacheEntry.EntryState.Loaded:
                        model = mce.Model;
                        break;
                }
            }
        }
        return model;
    }


    enum ModelShape
    {
        Sphere,
        Cylinder,
        Cuboid
    }

    public void BuildPerInstancePhysics(in DefaultEcs.Entity eRoot,
        ModelBuilder modelBuilder, Model model, ModelCacheParams mcp)
    {
        /*
         * We do need to have a model node tree to build a physics.
         */
        InstanceDesc id = model.FirstInstanceDescNode?.InstanceDesc ?? null;
        if (null == id)
        {
            return;
        }

        Matrix4x4 m4Id = model.FirstInstanceDescTransformWithInstance;
        
        if ((mcp.Params.GeomFlags & InstantiateModelParams.BUILD_PHYSICS) != 0)
        {
            /*
             * Create the physics into eTarget based on a lot of assumptions.
             */
            ShapeFactory shapeFactory = I.Get<ShapeFactory>();

            engine.physics.Object po;

            /*
             * Naming physics makes them identifiable. Pull the name from the
             * entity name if no name has been given.
             */
            string strPhysicsName = "unnamed";
            if (eRoot.Has<EntityName>())
            {
                strPhysicsName = eRoot.Get<EntityName>().Name;
            }

            // TXWTODO: Find a smart way to build the physics inside the modelbuilder.
            ModelShape modelShape = ModelShape.Sphere;
            float radius = 1f;
            float height = 1f;
            AABB aabbPhysics;

            {
                /*
                 * If we have aabbs, we can create a cuboid.
                 */
                modelShape = ModelShape.Cuboid;
                if (mcp.Params.PhysicsAABB != null)
                {
                    //Trace($"id.AABBTransformed would have been {id.AABBTransformed}");
                    aabbPhysics = mcp.Params.PhysicsAABB.Value;
                }
                else
                {
                    aabbPhysics = id.AABBTransformed;
                }
                // aabb.Transform(m4Id);
                Vector3 v3Size = aabbPhysics.BB - aabbPhysics.AA;

                float rMin = Single.Min(v3Size.X, Single.Min(v3Size.Y, v3Size.Z));
                float rMax = Single.Max(v3Size.X, Single.Max(v3Size.Y, v3Size.Z));

                if (rMax > 0f)
                {
                    float ratio = rMin / rMax;
                    if (0.8f < ratio && 1.2f > ratio)
                    {
                        radius = aabbPhysics.Radius;
                        modelShape = ModelShape.Sphere;
                    }
                }

                if (v3Size.X > 0f)
                {
                    float topviewratio = v3Size.Z / v3Size.X;

                    if (0.5f <= topviewratio && 1.85f > topviewratio)
                    {
                        radius = (v3Size.X+v3Size.Z)/2.0f;
                        height = v3Size.Y;
                        modelShape = ModelShape.Cylinder;
                    }
                }
            }

            var collisionProperties = new CollisionProperties
            {
                Entity = eRoot,
                Name = strPhysicsName,
                Flags =
                    (((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_TANGIBLE) != 0)
                        ? CollisionProperties.CollisionFlags.IsTangible
                        : 0)
                    | (((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_DETECTABLE) != 0)
                        ? CollisionProperties.CollisionFlags.IsDetectable
                        : 0)
                    | (((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_CALLBACKS) != 0)
                        ? CollisionProperties.CollisionFlags.TriggersCallbacks
                        : 0),
                SolidLayerMask = mcp.Params.SolidLayerMask,
                SensitiveLayerMask = mcp.Params.SensitiveLayerMask
            };

            lock (_engine.Simulation)
            {
                if ((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_STATIC) != 0)
                {
                    /*
                     * build a static physics object.
                     */
                    
                    Vector3 v3Pos = Vector3.Zero;

                    /*
                     * Statics must be placed absolute, they are not dynamically moved.
                     * So we fall back on the transform 3 property, which probably is not the best idea.
                     */
                    if (eRoot.Has<Transform3>())
                    {
                        v3Pos = eRoot.Get<Transform3>().Position;
                    }

                    TypedIndex shape;
                    switch (modelShape)
                    {
                        default:
                        case ModelShape.Cuboid:
                            /*
                             * TXWTODO: Create cuboids.
                             */
                            shape = shapeFactory.GetSphereShape(aabbPhysics.Radius);
                            break;
                        case ModelShape.Sphere:
                            shape = shapeFactory.GetSphereShape(radius);
                            break;
                        case ModelShape.Cylinder:
                            shape = shapeFactory.GetCylinderShape(radius, height);
                            break;
                    }
                    StaticHandle staticHandle = _engine.Simulation.Statics.Add(
                        new StaticDescription(
                            v3Pos,
                            Quaternion.Identity,
                            shape
                        ));
                    
                    po = new(eRoot, staticHandle)
                    {
                        CollisionProperties = collisionProperties
                    };
                    
                    if ((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_OWN_CALLBACKS) != 0)
                    {
                        po.AddContactListener();
                    }

                    eRoot.Set(new engine.physics.components.Statics(po, staticHandle));
                }
                else
                {
                    /*
                     * Build a non-static object.
                     * Depending on the mass, this is a dynamic or kinetmatic object.
                     * Be on the save side and try to assign it to a position as taken from a
                     * TransformToWorld.
                     */

                    Vector3 v3Pos = Vector3.Zero;

                    if (eRoot.Has<Transform3ToWorld>())
                    {
                        v3Pos = eRoot.Get<Transform3ToWorld>().Matrix.Translation;
                    }

                    BodyReference prefSphere;
                    TypedIndex shape;
                    // Trace($"Creating {modelShape}");
                    switch (modelShape)
                    {
                        default:
                        case ModelShape.Cuboid:
                            /*
                             * TXWTODO: Create cuboids.
                             */
                            shape = shapeFactory.GetSphereShape(aabbPhysics.Radius);
                            break;
                        case ModelShape.Sphere:
                            shape = shapeFactory.GetSphereShape(radius);
                            break;
                        case ModelShape.Cylinder:
                            shape = shapeFactory.GetCylinderShape(radius, height);
                            break;
                    }
                    
                    /*
                     * KAR-542: a shape is centred on its body. A PhysicsAABB says where the body
                     * is relative to the figure - a citizen's is (-0.3,0,-0.15)-(0.3,1.85,0.15),
                     * from the feet up - so the body sits at the box's centre. Without the offset
                     * the cylinder was centred on the feet, half underground with its top at the
                     * waist, and the player's punch (the hand at 1.46 m) went over every NPC.
                     * MoveKineticsSystem adds BodyOffset to the figure's position every move.
                     * Models without a PhysicsAABB keep their behaviour.
                     */
                    Vector3 v3BodyOffset = mcp.Params.PhysicsAABB != null ? aabbPhysics.Center : default;
                    po = new(_engine, eRoot, shape, v3Pos, Quaternion.Identity, v3BodyOffset)
                    {
                        CollisionProperties = collisionProperties
                    };
                    
                    if ((mcp.Params.GeomFlags & InstantiateModelParams.PHYSICS_OWN_CALLBACKS) != 0)
                    {
                        po.AddContactListener();
                    }
                    
                    prefSphere = _engine.Simulation.Bodies.GetBodyReference(new BodyHandle(po.IntHandle));
                    prefSphere.Awake = false;
                    
                    eRoot.Set(new engine.physics.components.Body(po, prefSphere));
                }
            }
        }
    }


    /**
     * Build the model's physics into the actual model's root.
     */
    public void BuildPerInstance(in DefaultEcs.Entity eRoot, Model model, ModelCacheParams mcp)
    {
        if (model.ModelNodeTree == null || model.ModelNodeTree.RootNode == null || model.ModelNodeTree.RootNode.InstanceDesc == null)
        {
            return;
        }

        ModelBuilder modelBuilder = new(_engine, model, mcp.Params);

        /*
         * Create the geometry into eTarget.
         */
        // TXWTODO: Not only build geometry, but also physics and sound.
        modelBuilder.BuildEntity(eRoot);
        
        BuildPerInstancePhysics(eRoot, modelBuilder, model, mcp);
    }
}
