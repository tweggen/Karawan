using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using engine.geom;
using engine.joyce;
using static engine.Logger;

namespace engine.world
{
    /*
     * This class takes care the world is loaded according to the ranges defined by
     * viewer objects registered here.
     *
     * TXWTODO: Maybe terrain generation is a bit too interweaved into this class.
     */
    public class Loader
    {
        private static readonly engine.Dc _dc = engine.Dc.MetaGen;

        private object _lo = new();

        private Engine _engine;

        private int _lastLoadedIteration = 0;
        private bool _traceLoad = false;

        /**
         * Keep all fragments we created by their PosKey.
         */
        private SortedDictionary<uint, world.Fragment> _mapFrags = new();
        
        /**
         * Keep all visibility requests we have right now, keyed by PosKey.
         */
        private SortedSet<FragmentVisibility> _setVisib = new(FragmentVisibility.PosComparer);
        
        private engine.behave.systems.WiperSystem _wiperSystem;

        public int NFragments
        {
            get
            {
                lock (_lo)
                {
                    return _setVisib.Count;
                }
            }
        }


        public int NViewers
        {
            get
            {
                lock (_lo)
                {
                    return _listViewers.Count;
                }
            }
        }


        /*
         * We keep a fragment at least as long it takes to drive through it wiht 60 km/h.
         */
        public readonly float KeepFragmentMinTime = MetaGen.FragmentSize / (60*1000/3600);
        
        
        private void _releaseFragmentList(IList<uint> eraseList )
        {
            List<Fragment> fragList = new();

            lock (_lo)
            {
                foreach (var posKey in eraseList)
                {
                    if (_mapFrags.TryGetValue(posKey, out var frag))
                    {
                        if (world.MetaGen.TRACE_WORLD_LOADER)
                        {
                            Trace(_dc,$"Discarding fragment {frag.GetId()}");
                        }

                        fragList.Add(frag);
                        _mapFrags.Remove(posKey);
                    }
                }
            }

            foreach (var frag in fragList)
            {
                I.Get<engine.behave.SpawnController>().PurgeFragment(frag.IdxFragment);
                frag.RemoveFragmentEntities();
                frag.Dispose();
            }
        }


        /**
         * Reload the current fragments
         */
        public void WorldLoaderReleaseFragments()
        {
            List<uint> fragments = new();
            lock (_lo)
            {
                foreach (var kvp in _mapFrags)
                {
                    fragments.Add(kvp.Key);
                }
                _releaseFragmentList(fragments);
            }
        }


        private List<IViewer> _listViewers = new();


        /*
         * Try to find a loaded fragment.
         */
        public bool TryGetFragment(in Index3 idxFragment, out world.Fragment worldFragment)
        {
            lock (_lo)
            {
                return _mapFrags.TryGetValue(idxFragment.AsKey(), out worldFragment);
            }
        }
        
        
        /**
         * Add this viewer to this list of viewers that shall be rendered.
         */
        public void AddViewer(IViewer iViewer)
        {
            lock (_lo)
            {
                _listViewers.Add(iViewer);
            }
        }


        public void RemoveViewer(IViewer iViewer)
        {
            lock (_lo)
            {
                _listViewers.Remove(iViewer);
            }
        }


        private void _findFragment(FragmentVisibility visib)
        {
            /*
             * Look, whether the corresponding fragment still is in the
             * cache, or whether we need to load (i.e. generate) it.
             */
            Fragment fragment = null;
            lock (_lo)
            {
                if (_mapFrags.TryGetValue(visib.PosKey(), out fragment))
                {
                    // Mark as used.
                    if (world.MetaGen.TRACE_WORLD_LOADER)
                    {
                        // Trace(_dc,$"Using existing version of {visib}");
                    }

                    fragment.LastIteration = _lastLoadedIteration;
                }
            }

            if (null == fragment)
            {

                if (world.MetaGen.TRACE_WORLD_LOADER)
                {
                    Trace(_dc,$"Creating fragment {visib}");
                }

                /*
                 * This creates a new world fragment.
                 *
                 * World fragments are the containers for everything that
                 * comes on that please of the world. When they are created,
                 * they basically contains a canvas, in which the world is
                 * created.
                 */
                fragment = new Fragment(_engine, this, visib) { LastIteration = _lastLoadedIteration };


                lock (_lo)
                {
                    /*
                     * The following operators already might want to access this client.
                     */
                    _mapFrags.Add(visib.PosKey(), fragment);
                }
            }

            /*
             * No matter, if newly created or just found again, we need to have all requested
             * aspects of the fragment visible.
             * Apply all fragment operators.
             */
            try
            {
                fragment.EnsureVisibility(visib);
            }
            catch (Exception e)
            {
                Trace(_dc,$"Exception calling applyFragmentOperators(): {e}");
            }
        }


        /**
         * Unload fragments that are not required any more.
         *
         * We are using different criteria to unload
         * - if a fragment is required by the current set of visible items, we keep it.
         * - if a fragment is younger than KeepFragmentMinTime seconds, we keep it.
         * - if a fragment has been loaded in just this iteration, we keep it.
         * A fragment kept but no longer populated in 3D - KeepFragmentMinTime without a 3D
         * request (FragmentPopulation) - loses its characters as if it was purged (KAR-598).
         */
        private void _purgeFragments()
        {
            /*
             * Describe an AABB of things not to be deleted.
             */
            AABB aabb = new();

            /*
             * We do some timeout tests to avoid constant reloading.
             * So let's take the current time.
             */
            DateTime now = DateTime.Now;
            
            /*
             * Now create a list of fragments that may be deleted, and of fragments that stay
             * loaded but are no longer populated in 3D (KAR-598).
             */
            var eraseList = new List<uint>();
            var depopulateList = new List<Fragment>();
            lock (_lo)
            {
                /*
                 * Find out the list of fragments we do not need any more.
                 *
                 * Keep the fragments in memory for a time.
                 */
                foreach (KeyValuePair<uint, Fragment> kvp in _mapFrags)
                {
                    var frag = kvp.Value;

                    /*
                     * Is there a visibility request for this fragment? Do not delete any
                     * fragment too soon.
                     */
                    bool isRequested = _setVisib.TryGetValue(frag.Visibility, out var visib);
                    bool isYoung = (now - frag.LoadedAt).TotalSeconds < KeepFragmentMinTime;

                    if (!isRequested && !isYoung && frag.LastIteration < _lastLoadedIteration)
                    {
                        /*
                         * Well, not required, not loaded to soon, so purge it.
                         */
                        if (_traceLoad) Trace(_dc,$"Purging fragment {frag.Visibility}");
                        eraseList.Add(kvp.Key);
                        continue;
                    }

                    /*
                     * KAR-598: what the fragment counts as populated for is what it is requested
                     * as now, not everything it was ever loaded as - the map requests 2D detail
                     * over fragments the player has left. One that stops being populated in 3D
                     * loses its characters as if it was purged, though it stays loaded.
                     */
                    byte requestedHow = isRequested ? visib.How : (byte)0;
                    if (0 != (requestedHow & FragmentVisibility.Visible3dAny))
                    {
                        frag.LastRequested3dAt = now;
                    }
                    byte populatedHow = FragmentPopulation.PopulatedHow(
                        frag.Visibility.How, requestedHow, _requested3dRecently(frag, now));
                    if (FragmentPopulation.Lost3d(frag.PopulatedHow, populatedHow))
                    {
                        if (_traceLoad) Trace(_dc,$"Fragment {frag.Visibility} no longer populated in 3D.");
                        depopulateList.Add(frag);
                    }
                    frag.PopulatedHow = populatedHow;

                    /*
                     * Remember the aabb inside of which we want to keep all
                     * [character]entites: every fragment that stays loaded in 3D. Not only the
                     * populated ones - the wiper would take the characters its fragment operators
                     * made (cubes, trams), which no operator makes again.
                     */
                    if (0 != (frag.Visibility.How & FragmentVisibility.Visible3dAny))
                    {
                        aabb.Add(frag.AABB);
                    }
                }
            }


            if (eraseList.Count > 0)
            {
                /*
                 * Remove behaviors outside aabb, which is the bounding box of fragments loaded.
                 *
                 * FIXME: This makes entities vanish over time, because they diffuse away from
                 * their original world fragment over time which in turn won't produce any new.
                 * And because the entities in addition have their FragmentId set, they would be
                 * deleted even if they currently are somewhere else.
                 */
                Trace(_dc,$"Purging behaviors outside of fragment {aabb.ToString()}.");
                _engine.QueueCleanupAction(() => _wiperSystem.Update(aabb));

                /*
                 * Actually do release the list of fragments we do not need anymore.
                 */
                _releaseFragmentList(eraseList);
            }

            /*
             * A fragment no longer populated in 3D loses the characters spawned for it, and the
             * spawn operators forget it as they forget an unloaded one: TALE dematerialises its
             * NPCs and stops counting it as resident, so its city can depopulate. Requested in 3D
             * again, it is polled and populated anew.
             */
            foreach (var frag in depopulateList)
            {
                I.Get<engine.behave.SpawnController>().DepopulateFragment(frag.IdxFragment, frag.NumericalId);
            }
        }


        /**
         * KAR-598: the grace period of a fragment's 3D population - as long as the loader keeps
         * a fragment at least, so a gap in the 3D request (the viewer handing over from the
         * walker to the ship) does not depopulate the player's own surroundings.
         */
        private bool _requested3dRecently(Fragment frag, DateTime now)
            => (now - frag.LastRequested3dAt).TotalSeconds < KeepFragmentMinTime;


        /**
         * Return a list of fragments that currently might be populated by characters: loaded as
         * <paramref name="visibKind"/> and requested so now (FragmentPopulation, KAR-598).
         */
        public ImmutableList<Index3> GetPopulatedFragments(byte visibKind)
        {
            List<Index3> listPopulatedFragments = new();
            lock (_lo)
            {
                DateTime now = DateTime.Now;
                foreach (var kvp in _mapFrags)
                {
                    /*
                     * KAR-598: requested as that kind now, not merely loaded as it once.
                     */
                    var frag = kvp.Value;
                    byte requestedHow = _setVisib.TryGetValue(frag.Visibility, out var visib) ? visib.How : (byte)0;
                    bool recently3d = 0 != (requestedHow & FragmentVisibility.Visible3dAny)
                                      || _requested3dRecently(frag, now);
                    byte populatedHow = FragmentPopulation.PopulatedHow(
                        frag.Visibility.How, requestedHow, recently3d);
                    if (0 == (populatedHow & visibKind))
                    {
                        continue;
                    }
                    listPopulatedFragments.Add(frag.Visibility.Pos());
                }
            }

            return listPopulatedFragments.ToImmutableList();
        }


        private new SortedSet<FragmentVisibility> _updateSetVisib()
        {
            List<IViewer> lsViewers;
            lock (_lo)
            {
                /*
                 * If we have no viewers installed, just return the previous
                 * set of visibility requests.
                 */
                if (0 == _listViewers.Count)
                {
                    return _setVisib;
                }
                lsViewers = new (_listViewers);
            }

            /*
             * Collect the requests.
             */
            IList<FragmentVisibility> lsVisib = new List<FragmentVisibility>();
            foreach (var iViewer in lsViewers)
            {
                iViewer.GetVisibleFragments(ref lsVisib);
            }

            /*
             * Merge the visibility requests of the current iteration.
             */
            SortedSet<FragmentVisibility> setVisib = new(FragmentVisibility.PosComparer);
            foreach (var visib in lsVisib)
            {
                if (setVisib.TryGetValue(visib, out var oldVisib))
                {
                    byte newHow = (byte) (visib.How | oldVisib.How);
                    if (newHow > oldVisib.How)
                    {
                        setVisib.Remove(oldVisib);
                        oldVisib.How = newHow;
                        setVisib.Add(oldVisib);
                    }
                }
                else
                {
                    setVisib.Add(visib);
                }
            }
            
            lock (_lo)
            {
                /*
                 * Update the current generation.
                 */
                ++_lastLoadedIteration;

                _setVisib = new SortedSet<FragmentVisibility>(setVisib, FragmentVisibility.PosComparer);
            }

            return setVisib;
        }


        /**
         * Load the fragments required for a given position into the
         * current world.
         *
         * This function triggers application of all operators required for
         * that specific world fragment.
         *
         * This function must be called in the logical thread only!
         */
        public void WorldLoaderProvideFragments()
        {
            var setVisib = _updateSetVisib();

            /*
             * Now we need to trigger actions
             * - load / modify fragment if it shall be visible.
             *   This is reflected by our local setVisib state.
             * - have everything purged that is not supposed to
             *   be visible.
             */
            foreach (var visib in setVisib)
            {
                _findFragment(visib);
            }

            _purgeFragments();
        }


        public float GetWalkingHeightAt(ClusterDesc cd, in Vector3 v3Position)
        {
            /*
             * A flat city has one walking height, which is the whole reason this used to
             * be able to ignore the position it is given. Once the city keeps its
             * terrain that stops being true, and taking the average anyway would put the
             * player and every NPC in mid air on a hill and inside the ground in a
             * valley.
             */
            return cd.GroundHeightAt(v3Position)
                   + engine.world.MetaGen.ClusterStreetHeight +
                   engine.world.MetaGen.QuarterSidewalkOffset;
        }


        public float GetWalkingHeightAt(in Vector3 position)
        {
            /*
             * Are we in a cluster? Do an inefficient search.
             */
            ClusterDesc cluster = I.Get<ClusterList>().GetClusterAt(position);
            if (cluster != null)
            {
                return GetWalkingHeightAt(cluster, position);
            }
            else
            {
                return GetHeightAt(position.X, position.Z) + 0.1f;
            }
        }


        public Vector3 GetWalkingPosAt(in Vector3 v3Position)
        {
            float height = GetWalkingHeightAt(v3Position);
            return v3Position with { Y = height };
        }


        public Vector3 GetWalkingPosAt(ClusterDesc cd, in Vector3 v3Position)
        {
            float height = GetWalkingHeightAt(v3Position);
            return v3Position with { Y = height };
        }
        

        /**
         * How high the surface the city is BUILT on is at this position - the road and the
         * pavement standing on it - as opposed to the terrain under it.
         *
         * For anything that must sit on the city rather than near it. GetHeightAt and
         * GetNavigationHeightAt both answer from the terrain, and in a city that keeps its
         * terrain the two quantities differ by whatever GradeRelaxer took out and the
         * conforming pass could not put back on a 20 m grid: measured at every junction of
         * the four baseline cities, the conformed terrain runs from 9.1 m above the
         * pavement to 8.3 m below it. See streets.generation.CitySurface for what is
         * actually asked, and for why the answer is exact at a junction and an
         * extrapolation away from one.
         *
         * Outside every cluster there is nothing built, so the terrain is the surface.
         */
        public float GetCitySurfaceHeightAt(in Vector3 position)
        {
            ClusterDesc cluster = I.Get<ClusterList>().GetClusterAt(position);
            if (null != cluster)
            {
                var v2Cluster = new Vector2(
                    position.X - cluster.Pos.X, position.Z - cluster.Pos.Z);

                if (streets.generation.CitySurface.TryHeightAt(
                        cluster.StreetHeightSource,
                        cluster.StrokeStore().GetStreetPoints(),
                        v2Cluster, out float height, out _))
                {
                    return height;
                }
            }

            return GetHeightAt(position.X, position.Z);
        }


        /**
         * Return the default navigational height for a given
         * position. This is the terrain's height, if no road
         * is present there.
         */
        public float GetNavigationHeightAt(in Vector3 position)
        {
            /*
             * Are we in a cluster? Do an inefficient search.
             */
            ClusterDesc cluster = I.Get<ClusterList>().GetClusterAt(position);
            if (cluster != null)
            {
                /*
                 * This is what the player's car flies at. HoverController does not rest
                 * the car on anything - it drives towards this height and hard-sets Y
                 * when it falls below - so the road colliders never enter into it, and a
                 * hilly city with this still on the average leaves the car sailing over
                 * the streets at a constant altitude.
                 */
                return cluster.GroundHeightAt(position) + MetaGen.ClusterNavigationHeight;
            }
            else
            {
                return GetHeightAt(position.X, position.Z) + MetaGen.VoidNavigationHeight;
            }
        }


        /**
         * Return the default walking height for this position.
         * Return the height at the given position of the world.
         * If the position is unknown, it might very well be 0.0.
         * This method does not force loading the particular are of 
         * the world.
         *
         * TXWTODO: This does not require the entire worldLoader 
         * but only the elevation.
         */
        public engine.elevation.ElevationPixel GetElevationPixelAt(
            in Vector3 v3Pos,
            string layer = engine.elevation.Cache.TOP_LAYER
            )
        {
            /*
             * Convert global  to fragment-local coordinates
             */
            Index3 idxFragment = Fragment.PosToIndex3(v3Pos); 

            // TXWTODO: find a more suitable "new" API for this.
            var elevationCache = engine.elevation.Cache.Instance();
            var entry = elevationCache.ElevationCacheGetBelow(idxFragment.I, idxFragment.K, layer);

            Vector3 v3Local = v3Pos with {Y = 0f} - Fragment.Index3ToPos(idxFragment);

            var epx = entry.GetElevationPixelAt(v3Local);

            return epx;
        }


        public float GetHeightAt(
            float x0,
            float z0,
            string layer = engine.elevation.Cache.TOP_LAYER
        )
        {
            return GetElevationPixelAt(new Vector3(x0, 0f, z0), layer).Height;
        }


        public float GetHeightAt(
            in Vector3 v3Pos,
            string layer = engine.elevation.Cache.TOP_LAYER
        )
        {
            return GetElevationPixelAt(v3Pos, layer).Height;
        }


        /**
         * Constructor
         */
        public Loader()
        {
            _engine = I.Get<Engine>();
            _wiperSystem = new();
        }
    }
}
