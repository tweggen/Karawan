using System;
using System.Collections.Generic;
using System.Numerics;
using engine.streets;
using engine.world;
using static engine.Logger;

namespace engine.tale;

public class Location
{
    public int Id;
    public string Type; // "home", "workplace", "shop", "social_venue", "street_segment"
    public Vector3 Position;
    public Vector3 EntryPosition; // Door/shop front position at street level
    public int Capacity;  // people it holds (KAR-482); 0 = no limit worth weighing (a junction)
    public string ShopType; // null if not a shop, else "Eat", "Drink", "Game2"
    public int QuarterIndex;
    public int EstateIndex;

    // True when EntryPosition has a pedestrian NavLane within reach. Defaults to true
    // so call sites without a NavCluster (bake, testbed) don't accidentally filter the
    // location out. Set to false in ExtractFrom / ValidateReachability when navigation
    // info is available and the entry point can't be reached on foot.
    public bool IsPedestrianReachable = true;

    // Where NPCs stand: for a junction its sidewalk corners, for a building's home,
    // office or warehouse its footprint corners (KAR-482); null for shops (single
    // entry). EntryPosition is always EntryCandidates[0]. Lets NPCs bound to one place
    // spread over it instead of stacking on one point — pick with EntryPositionFor.
    public List<Vector3> EntryCandidates;

    /// <summary>
    /// The entry position an individual NPC should stand at. Distributes NPCs
    /// deterministically across EntryCandidates (sidewalk corners) when the
    /// location has several; otherwise behaves exactly like EntryPosition.
    /// </summary>
    public Vector3 EntryPositionFor(int npcId)
    {
        if (EntryCandidates != null && EntryCandidates.Count > 0)
        {
            int n = EntryCandidates.Count;
            return EntryCandidates[((npcId % n) + n) % n];
        }
        return EntryPosition != Vector3.Zero ? EntryPosition : Position;
    }
}

public class Route
{
    public int OriginId;
    public int DestinationId;
    public float TravelTimeMinutes;
    public List<int> StreetSegmentIds;
}

public class SpatialModel
{
    private static readonly engine.Dc _dc = engine.Dc.SpatialModel;

    public List<Location> Locations = new();
    public List<Route> Routes = new();

    public int BuildingCount;
    public int ShopCount;
    public int StreetPointCount;

    private Dictionary<int, Location> _locationsById;
    private List<Location> _streetLocations;
    private const float WalkingSpeedMetersPerMinute = 75f; // ~4.5 km/h

    // Single source of truth for "a pedestrian lane counts as within reach".
    // Used by entry-point snapping, street corner collection and ValidateReachability.
    private const float PedestrianSnapRadius = 50f;


    public void BuildIndex()
    {
        var byId = new Dictionary<int, Location>(Locations.Count);
        var streets = new List<Location>();
        foreach (var loc in Locations)
        {
            byId[loc.Id] = loc;
            if (loc.Type == "street_segment") streets.Add(loc);
        }
        _streetLocations = streets;
        _locationsById = byId;
    }


    /// <summary>
    /// All street_segment locations, in Locations order. Built with the id
    /// index; like it, call BuildIndex again after changing Locations.
    /// </summary>
    /**
     * The street a storylet with location "random_street" / "street_segment" sends the NPC to:
     * one of the cluster's street locations, drawn per NPC and schedule step from its own seed,
     * so it draws from no shared random stream. One rule for the live game and the DES (KAR-522:
     * the DES sent NPCs to the street nearest to where they stood, and over a year most of a
     * 500-NPC population piled up on one street segment). -1 without street locations.
     */
    public int RandomStreetFor(int npcId, int scheduleStep)
    {
        var streets = StreetLocations;
        if (streets.Count == 0) return -1;
        var rng = builtin.tools.RandomSource.Mixed(npcId.ToString() + "-street-" + scheduleStep);
        int idx = Math.Min(rng.GetInt(streets.Count), streets.Count - 1);
        return streets[idx].Id;
    }


    public IReadOnlyList<Location> StreetLocations
    {
        get
        {
            if (_streetLocations == null) BuildIndex();
            return _streetLocations;
        }
    }


    public Location GetLocation(int id)
    {
        if (_locationsById == null) BuildIndex();
        return _locationsById.TryGetValue(id, out var loc) ? loc : null;
    }


    /// <summary>
    /// Travel time in minutes between two locations using Euclidean distance.
    /// For Tier 3 background simulation this is sufficient; actual pathfinding
    /// is only needed for Tier 2/1 visible NPCs.
    /// </summary>
    public float GetTravelTime(int fromId, int toId)
    {
        if (fromId == toId) return 0f;
        var from = GetLocation(fromId);
        var to = GetLocation(toId);
        if (from == null || to == null) return 0f;
        return Vector3.Distance(from.Position, to.Position) / WalkingSpeedMetersPerMinute;
    }


    public int FindNearestOfType(int fromId, string type, string shopType = null)
    {
        var from = GetLocation(fromId);
        if (from == null) return -1;

        float bestDist = float.MaxValue;
        int bestId = -1;

        foreach (var loc in Locations)
        {
            if (loc.Type != type) continue;
            if (shopType != null && loc.ShopType != shopType) continue;
            float dist = Vector3.DistanceSquared(from.Position, loc.Position);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestId = loc.Id;
            }
        }

        return bestId;
    }


    /**
     * The junctions of a cluster that get a street_segment location.
     *
     * ⚠️ A DECK END IS NOT A PLACE. With joyce.EnableGradeSeparation on, a lifted corridor
     * invents two junctions in the air carrying nothing but a ramp and the deck it holds
     * up. Nothing corners on them, no pavement reaches them and no pedestrian route
     * touches them - so a street location there is an NPC standing on a bridge deck with
     * no way up, scheduled to spend hours of game time on it, and TALE assigns homes and
     * workplaces to street locations.
     *
     * engine.streets.generation.BlockGraph.StandsOnTheGround is the one expression for
     * "anything may stand here", and it is true of every junction of every city with the
     * flag off - so this returns exactly the junctions this model has always been built
     * from. The routes follow on their own: a route needs both of its ends filed as
     * locations, and a structure member has an end that is not.
     *
     * A static of its own because ExtractFrom needs ClusterDesc.StrokeStore(), which
     * reaches the I container, so nothing in it can be driven from a test - and a rule
     * nothing can drive is a rule a source scan asserts the NAME of.
     */
    internal static List<StreetPoint> StreetLocationJunctionsOf(
        IReadOnlyList<StreetPoint> streetPoints)
    {
        var kept = new List<StreetPoint>();
        foreach (var sp in streetPoints)
        {
            if (streets.generation.BlockGraph.StandsOnTheGround(sp)) kept.Add(sp);
        }

        return kept;
    }


    public static SpatialModel ExtractFrom(ClusterDesc cluster, builtin.modules.satnav.desc.NavCluster navCluster = null)
        => ExtractFrom(cluster, cluster.QuarterStore(), cluster.StrokeStore(), navCluster);


    /**
     * The same from stores already in hand: ClusterDesc.QuarterStore() generates through
     * MetaGen, which a test does not have (KAR-482 measures the shipped cities here).
     */
    internal static SpatialModel ExtractFrom(ClusterDesc cluster, QuarterStore quarterStore, StrokeStore strokeStore,
        builtin.modules.satnav.desc.NavCluster navCluster = null)
    {
        var model = new SpatialModel();
        int locationId = 0;

        var streetPointToLocation = new Dictionary<int, int>();

        var heightSource = cluster.StreetHeightSource;

        var quarters = quarterStore.GetQuarters();
        for (int qi = 0; qi < quarters.Count; qi++)
        {
            var quarter = quarters[qi];
            if (quarter.IsInvalid()) continue;

            var estates = quarter.GetEstates();
            for (int ei = 0; ei < estates.Count; ei++)
            {
                var estate = estates[ei];
                var buildings = estate.GetBuildings();

                for (int bi = 0; bi < buildings.Count; bi++)
                {
                    var building = buildings[bi];
                    model.BuildingCount++;

                    /*
                     * A door stands on the PAVEMENT in front of it, and where that is
                     * depends on where round the block you are: a block is up to 150 m
                     * across and its kerb falls 13 m over that on the shipped terrain.
                     * This used to be the pad - a least squares plane through the corner
                     * heights - sampled once at the block CENTRE, so every door on a
                     * block got one height, out by up to 9 m at either end of it.
                     * BuildingFooting.PavementHeightAt reads the block's own boundary at
                     * the door's own position instead, which is exactly the surface the
                     * rim of the block floor carries there.
                     *
                     * A flat block answers with the cluster's own flat height at every
                     * corner, so this is the same number the pad gave, arrived at the
                     * same way.
                     */
                    float streetHeight = streets.generation.BuildingFooting.PavementHeightAt(
                        quarter, _plan(building.GetCenter()));

                    var shopFronts = building.GetShopFronts();
                    bool hasShop = false;

                    foreach (var sf in shopFronts)
                    {
                        string shopType = null;
                        if (sf.Tags.Contains("shop Game2"))
                            shopType = "Game2";
                        else if (sf.Tags.Contains("shop Drink"))
                            shopType = "Drink";
                        else if (sf.Tags.Contains("shop Eat"))
                            shopType = "Eat";

                        if (shopType != null)
                        {
                            hasShop = true;
                            model.ShopCount++;

                            string locationType = shopType switch
                            {
                                "Drink" => "social_venue",
                                "Eat" => "social_venue",
                                "Game2" => "shop",
                                _ => "shop"
                            };

                            /*
                             * The door of a shop is on the shop's own storey, not on the
                             * pavement: the window is snapped up in whole storeys until it
                             * clears the kerb in front of it, and an entrance a storey
                             * below its own window is an entrance in the wall.
                             */
                            float shopHeight =
                                streets.generation.BuildingFooting.StoreyGroundAt(
                                    quarter, building,
                                    streets.generation.BuildingFooting.PlanOf(sf))
                                + MetaGen.ClusterStreetHeight
                                + MetaGen.QuarterSidewalkOffset;

                            var buildingCenter = building.GetCenter() + cluster.Pos;
                            buildingCenter.Y = shopHeight;
                            var entryPos = ComputeShopEntryPosition(sf, cluster, shopHeight);
                            var (snappedEntry, isReachable) = _snapToPedestrianLane(navCluster, entryPos);

                            model.Locations.Add(new Location
                            {
                                Id = locationId++,
                                Type = locationType,
                                Position = buildingCenter,
                                EntryPosition = snappedEntry,
                                Capacity = ShopCapacity,
                                ShopType = shopType,
                                QuarterIndex = qi,
                                EstateIndex = ei,
                                IsPedestrianReachable = isReachable
                            });
                        }
                    }

                    /*
                     * What the building is used for, whether or not it has shops (KAR-482):
                     * shops take the ground floor, the floors above still house people and
                     * jobs. Shops used to erase that, and a building used one way only, so
                     * Yelukhdidru - 28 buildings, 11 with shops - had ONE home for 279 NPCs.
                     */
                    var doors = _buildingDoors(building, quarter, cluster, navCluster);
                    var buildingCentre = building.GetCenter() + cluster.Pos;
                    buildingCentre.Y = streetHeight;

                    foreach (var use in UsesOf(building))
                    {
                        model.Locations.Add(new Location
                        {
                            Id = locationId++,
                            Type = use,
                            Position = buildingCentre,
                            EntryPosition = doors.Candidates[0],
                            EntryCandidates = doors.Candidates,
                            Capacity = CapacityOf(building, use),
                            ShopType = null,
                            QuarterIndex = qi,
                            EstateIndex = ei,
                            IsPedestrianReachable = doors.IsReachable
                        });
                    }
                }
            }
        }

        var streetPoints = StreetLocationJunctionsOf(strokeStore.GetStreetPoints());
        foreach (var sp in streetPoints)
        {
            int locId = locationId++;
            streetPointToLocation[sp.Id] = locId;
            var pos = sp.Pos3 + cluster.Pos;

            /*
             * Y is set outright rather than accumulated, so the deck height goes here
             * rather than onto Pos3 - which is the planar octree key and must stay so.
             */
            pos.Y = heightSource.GroundHeightAt(sp)
                    + MetaGen.ClusterStreetHeight
                    + MetaGen.QuarterSidewalkOffset
                    + sp.LevelElevation;

            // The street point itself is the junction center — the middle of the
            // roadway. NPCs standing there (street storylets, drifter homes, ...)
            // must be moved to a sidewalk corner instead. Note that
            // _snapToPedestrianLane is NOT suitable here: the nearest pedestrian
            // lane to a junction center is usually a crossing, whose interior is
            // also in the roadway.
            var (entryCandidates, isReachable) = _computeStreetEntryCandidates(navCluster, sp, cluster.Pos, pos);

            model.Locations.Add(new Location
            {
                Id = locId,
                Type = "street_segment",
                Position = pos,
                EntryPosition = entryCandidates[0],
                EntryCandidates = entryCandidates,
                Capacity = 0,
                ShopType = null,
                QuarterIndex = -1,
                EstateIndex = -1,
                IsPedestrianReachable = isReachable
            });
        }
        
        /*
         * The street locations that were actually made, which is every junction of a
         * flag-off city and every junction but the deck ends of a flag-on one.
         */
        model.StreetPointCount = streetPointToLocation.Count;

        var strokes = strokeStore.GetStrokes();
        foreach (var stroke in strokes)
        {
            if (stroke.A == null || stroke.B == null) continue;
            if (!streetPointToLocation.TryGetValue(stroke.A.Id, out int originId)) continue;
            if (!streetPointToLocation.TryGetValue(stroke.B.Id, out int destId)) continue;

            float distMeters = stroke.Length;
            float travelTimeMinutes = distMeters / WalkingSpeedMetersPerMinute;

            model.Routes.Add(new Route
            {
                OriginId = originId,
                DestinationId = destId,
                TravelTimeMinutes = travelTimeMinutes,
                StreetSegmentIds = new List<int> { stroke.Sid }
            });

            model.Routes.Add(new Route
            {
                OriginId = destId,
                DestinationId = originId,
                TravelTimeMinutes = travelTimeMinutes,
                StreetSegmentIds = new List<int> { stroke.Sid }
            });
        }

        model.BuildIndex();

        // Log location distribution for debugging
        var homeCount = model.Locations.FindAll(l => l.Type == "home").Count;
        var officeCount = model.Locations.FindAll(l => l.Type == "office").Count;
        var warehouseCount = model.Locations.FindAll(l => l.Type == "warehouse").Count;
        var shopCount = model.Locations.FindAll(l => l.Type == "shop").Count;
        var socialVenueCount = model.Locations.FindAll(l => l.Type == "social_venue").Count;
        var streetCount = model.Locations.FindAll(l => l.Type == "street_segment").Count;
        Logger.Trace($"SPATIAL MODEL for cluster: {homeCount} homes, {officeCount} offices, {warehouseCount} warehouses, {shopCount} shops, {socialVenueCount} social_venues, {streetCount} streets. Total: {model.Locations.Count}");

        return model;
    }


    /// <summary>
    /// Snap a position to the closest point on the nearest pedestrian-accessible NavLane.
    /// Returns the snapped point and a flag indicating whether snapping succeeded
    /// (i.e. a pedestrian lane was found within <paramref name="snapRadius"/>).
    /// When <paramref name="navCluster"/> is null (bake / testbed paths) or no pedestrian
    /// lane is in range, returns the original position and reports it as reachable so the
    /// caller doesn't accidentally drop locations in environments without nav data.
    /// </summary>
    /** People one storey of a building holds, by what it is used for (KAR-482). */
    public static int PeoplePerStorey(string use) => use switch
    {
        "home" => 4,
        "office" => 8,
        "warehouse" => 2,
        _ => 4
    };

    /** People a shop or venue location holds - one shopfront's worth. */
    public const int ShopCapacity = 8;


    /**
     * The location types a building provides, one per use (KAR-482): residential is a home,
     * office an office, warehouse a warehouse, and a building with no role a home.
     *
     * An office building of MixedUseStoreys or more also houses people - flats above the
     * offices. QuarterGenerator gives the residential role only near the centre of the
     * Living field, so a city built mostly of office towers had a handful of homes for
     * hundreds of NPCs (Yelukhdidru: 5 homes for 279 even once shops stopped erasing them).
     */
    public static IReadOnlyList<string> UsesOf(Building building)
    {
        var uses = new List<string>(3);
        bool office = building.Tags.Contains("office");
        if (building.Tags.Contains("residential")
            || (office && StoreysOf(building) >= MixedUseStoreys))
        {
            uses.Add("home");
        }
        if (office) uses.Add("office");
        if (building.Tags.Contains("warehouse")) uses.Add("warehouse");
        if (uses.Count == 0) uses.Add("home");
        return uses;
    }


    public const int MixedUseStoreys = 3;


    public static int StoreysOf(Building building) => (int)MathF.Max(1, building.GetHeight() / 3f);


    /**
     * The people one use of a building holds: its share of the storeys - a building used
     * three ways gives each a third, not all of them every floor - at that use's density.
     */
    public static int CapacityOf(Building building, string use) =>
        Math.Max(1, StoreysOf(building) * PeoplePerStorey(use) / UsesOf(building).Count);


    /**
     * Where NPCs stand at a building: a point at each corner of its footprint and at the
     * middle of each wall, each 2 m from it towards the centre at the pavement's height
     * there, snapped to the pedestrian network. The first is the single door every NPC used to share; NPCs of
     * one building now spread over its corners (Location.EntryPositionFor), as they
     * already did over a junction's.
     */
    private static (List<Vector3> Candidates, bool IsReachable) _buildingDoors(
        Building building, Quarter quarter, ClusterDesc cluster,
        builtin.modules.satnav.desc.NavCluster navCluster)
    {
        var centre = building.GetCenter() + cluster.Pos;
        var points = building.GetPoints();
        var reachable = new List<Vector3>();
        var unreachable = new List<Vector3>();

        /*
         * Every corner and the middle of every wall: a building's NPCs share these, so
         * the more there are the fewer stand on any one.
         */
        var spots = new List<Vector3>(points.Count * 2);
        for (int i = 0; i < points.Count; ++i)
        {
            spots.Add(points[i]);
            spots.Add((points[i] + points[(i + 1) % points.Count]) / 2f);
        }

        foreach (var p in spots)
        {
            var corner = p + cluster.Pos;
            corner.Y = 0f;
            var flatCentre = centre with { Y = 0f };
            var toCentre = flatCentre - corner;
            if (toCentre.LengthSquared() < 1e-6f) continue;
            var at = corner + Vector3.Normalize(toCentre) * 2f;
            var door = new Vector3(at.X,
                streets.generation.BuildingFooting.PavementHeightAt(
                    quarter, new Vector2(at.X - cluster.Pos.X, at.Z - cluster.Pos.Z)),
                at.Z);

            var (snapped, isReachable) = _snapToPedestrianLane(navCluster, door);
            (isReachable ? reachable : unreachable).Add(snapped);
        }

        if (reachable.Count > 0) return (reachable, true);
        if (unreachable.Count > 0) return (unreachable, false);

        var fallback = centre with
        {
            Y = streets.generation.BuildingFooting.PavementHeightAt(quarter, new Vector2(centre.X - cluster.Pos.X, centre.Z - cluster.Pos.Z))
        };
        return (new List<Vector3> { fallback }, true);
    }


    private static (Vector3 snapped, bool isReachable) _snapToPedestrianLane(
        builtin.modules.satnav.desc.NavCluster navCluster,
        Vector3 position,
        float snapRadius = PedestrianSnapRadius)
    {
        if (navCluster?.Content?.Lanes == null || navCluster.Content.Lanes.Count == 0)
            return (position, true);

        float minDist = float.MaxValue;
        Vector3 closestLanePoint = position;

        // Only scan lanes near the position (octree-backed once Recompile ran).
        var nearbyLanes = new List<builtin.modules.satnav.desc.NavLane>();
        navCluster.Content.GetLanesNear(position, snapRadius, nearbyLanes);

        foreach (var lane in nearbyLanes)
        {
            if (!lane.AllowedTypes.HasFlag(engine.navigation.TransportationType.Pedestrian))
                continue;
            // KAR-580: a lane along a road's verge is no pavement for a door to open onto.
            if (lane.Start.OnVerge && lane.End.OnVerge)
                continue;

            var laneStart = lane.Start.Position;
            var laneEnd = lane.End.Position;
            var laneVec = laneEnd - laneStart;
            float laneLen2 = Vector3.Dot(laneVec, laneVec);

            float t = 0f;
            if (laneLen2 > 0.0001f)
            {
                t = Vector3.Dot(position - laneStart, laneVec) / laneLen2;
                t = Math.Clamp(t, 0f, 1f);
            }

            var lanePoint = laneStart + t * laneVec;
            float dist = Vector3.Distance(position, lanePoint);

            if (dist < minDist)
            {
                minDist = dist;
                closestLanePoint = lanePoint;
            }
        }

        if (minDist <= snapRadius)
            return (closestLanePoint, true);

        return (position, false);
    }


    // Nav-based street corners: keep every corner no farther than the nearest
    // one plus this tolerance, so all corners of the same junction qualify but
    // corners of the next junction down the street usually don't.
    private const float CornerSpreadTolerance = 15f;
    private const int MaxEntryCandidates = 6;

    /// <summary>
    /// Compute the entry (standing) positions for a street point (junction)
    /// location. A junction center is in the middle of the roadway, so NPCs must
    /// never be placed there. Preference order:
    /// 1. Pedestrian NavLane *endpoints* (sidewalk corners) around the junction.
    ///    Endpoints are used instead of lane projections because the lane nearest
    ///    to a junction center is typically a crossing, whose interior crosses
    ///    the roadway. All corners within CornerSpreadTolerance of the nearest
    ///    are returned (nearest first) so NPCs can spread across the junction.
    /// 2. Without nav data: the street point's section array — the geometric
    ///    sidewalk corner points, already offset by half the street width —
    ///    each nudged 1 m further away from the junction center.
    /// 3. The raw junction center only if neither is available.
    /// The returned list is never empty; index 0 is the canonical EntryPosition.
    /// Reachability semantics mirror _snapToPedestrianLane: reachable defaults to
    /// true when no nav data exists so bake/testbed callers don't drop locations.
    /// </summary>
    internal static (List<Vector3> candidates, bool isReachable) _computeStreetEntryCandidates(
        builtin.modules.satnav.desc.NavCluster navCluster,
        StreetPoint sp,
        Vector3 clusterPos,
        Vector3 junctionCenter,
        float snapRadius = PedestrianSnapRadius)
    {
        bool haveNav = navCluster?.Content?.Lanes != null && navCluster.Content.Lanes.Count > 0;

        if (haveNav)
        {
            /*
             * Each corner stands at its OWN walking height (KAR-544). They all used to get the
             * junction centre's, deck level included: a corner up to CornerSpreadTolerance
             * further out, or a ground corner beside a bridge junction, then stood metres
             * above or below the floor drawn there (measured on Yelukhdidru/3000: 101 of 3391
             * corners more than 0.3 m below it, worst -29.7 m; 128 above, worst +56 m).
             */
            var corners = _pedestrianCornersNear(navCluster, junctionCenter, snapRadius);
            if (corners.Count > 0)
            {
                return (corners, true);
            }

            // Nav data exists but no pedestrian corner in range: geometrically
            // computed corners, flagged unreachable so role assignment skips it.
            return (_sectionCornersOrCenter(sp, clusterPos, junctionCenter), false);
        }

        return (_sectionCornersOrCenter(sp, clusterPos, junctionCenter), true);
    }


    /// <summary>
    /// Distinct pedestrian lane endpoints within snapRadius of the position,
    /// nearest first, trimmed to the nearest-corner distance plus
    /// CornerSpreadTolerance and capped at MaxEntryCandidates. Empty when no
    /// pedestrian endpoint is in range.
    /// </summary>
    private static List<Vector3> _pedestrianCornersNear(
        builtin.modules.satnav.desc.NavCluster navCluster,
        Vector3 position,
        float snapRadius)
    {
        var nearbyLanes = new List<builtin.modules.satnav.desc.NavLane>();
        navCluster.Content.GetLanesNear(position, snapRadius, nearbyLanes);

        // Dedupe endpoints by ~0.5 m X/Z grid cell — sidewalk corners are shared
        // by several lanes (sidewalk + crossing) and must only be counted once.
        // (Cell-based, so this merges coincident corners, not a true distance
        // threshold — good enough for real 8-16 m junction geometry.)
        var seen = new HashSet<(int, int)>();
        var corners = new List<(Vector3 pos, float dist)>();

        void addEndpoint(builtin.modules.satnav.desc.NavJunction j)
        {
            // KAR-580: a verge corner is for walking past; no floor is drawn there to stand on.
            if (j.OnVerge) return;
            // A lane endpoint's Position is at the vehicle height; a walker stands at WalkingHeight.
            var p = j.Position with { Y = j.WalkingHeight };
            float dist = Vector3.Distance(position, p);
            if (dist > snapRadius) return;
            var key = ((int)MathF.Round(p.X * 2f), (int)MathF.Round(p.Z * 2f));
            if (!seen.Add(key)) return;
            corners.Add((p, dist));
        }

        foreach (var lane in nearbyLanes)
        {
            if (!lane.AllowedTypes.HasFlag(engine.navigation.TransportationType.Pedestrian))
                continue;
            addEndpoint(lane.Start);
            addEndpoint(lane.End);
        }

        if (corners.Count == 0)
            return new List<Vector3>();

        corners.Sort((a, b) => a.dist.CompareTo(b.dist));
        float maxDist = corners[0].dist + CornerSpreadTolerance;

        var result = new List<Vector3>();
        foreach (var (p, dist) in corners)
        {
            if (dist > maxDist) break;
            result.Add(p);
            if (result.Count >= MaxEntryCandidates) break;
        }
        return result;
    }


    /// <summary>
    /// The sidewalk corners from the street point's section array (offset by
    /// half street width during street generation), each nudged 1 m further
    /// outward. Falls back to the junction center for degenerate street points.
    /// Never returns an empty list.
    /// </summary>
    private static List<Vector3> _sectionCornersOrCenter(StreetPoint sp, Vector3 clusterPos, Vector3 junctionCenter)
    {
        List<Vector2> sections;
        try
        {
            sections = sp.GetSectionArray();
        }
        catch (Exception e)
        {
            // Degenerate street point (e.g. no strokes attached). Falls back to the
            // junction center — trace it, so a regression to mid-junction NPCs is visible.
            Trace(_dc, $"Street point {sp.Id}: GetSectionArray failed ({e.Message}), entry stays at junction center.");
            return new List<Vector3> { junctionCenter };
        }
        if (sections == null || sections.Count == 0)
            return new List<Vector3> { junctionCenter };

        var result = new List<Vector3>(sections.Count);
        foreach (var s in sections)
        {
            var corner = new Vector3(s.X, 0f, s.Y) + clusterPos;
            corner.Y = junctionCenter.Y;

            var outward = corner - junctionCenter;
            outward.Y = 0f;
            if (outward.LengthSquared() > 0.01f)
                corner += Vector3.Normalize(outward) * 1f;

            result.Add(corner);
            if (result.Count >= MaxEntryCandidates) break;
        }
        return result;
    }


    /**
     * A cluster-space position's plan coordinates, which is what the block's boundary is
     * described in.
     */
    private static Vector2 _plan(in Vector3 v3Cluster) => new(v3Cluster.X, v3Cluster.Z);


    private static Vector3 ComputeShopEntryPosition(ShopFront shopFront, ClusterDesc cluster, float streetHeight)
    {
        var points = shopFront.GetPoints();
        if (points.Count == 0)
            return cluster.Pos;

        Vector3 entry;
        if (points.Count >= 2)
        {
            // Use midpoint of first two points
            entry = (points[0] + points[1]) / 2f;
        }
        else
        {
            // Single point: use it directly
            entry = points[0];
        }

        // Project to world space and street height
        entry += cluster.Pos;
        entry.Y = streetHeight;
        return entry;
    }


    /// <summary>
    /// Re-check pedestrian reachability for every location and update <see cref="Location.IsPedestrianReachable"/>.
    /// ExtractFrom already does this when a NavCluster is supplied; this pass is the safety net for
    /// locations built without nav info, and also surfaces a per-cluster summary for diagnostics.
    /// </summary>
    public void ValidateReachability(builtin.modules.satnav.desc.NavCluster navCluster, ClusterDesc clusterDesc)
    {
        if (navCluster == null)
        {
            Trace(_dc, $"⚠️ ValidateReachability: NavCluster null for cluster '{clusterDesc.Name}', skipping validation");
            return;
        }

        int unreachableCount = 0;
        foreach (var loc in Locations)
        {
            if (loc.EntryPosition == Vector3.Zero)
            {
                Trace(_dc, $"⚠️ UNREACHABLE_LOCATION: Cluster '{clusterDesc.Name}' Location {loc.Id} ({loc.Type}) has zero entry point");
                loc.IsPedestrianReachable = false;
                unreachableCount++;
                continue;
            }

            // Street (junction) locations are validated with the same endpoint-based
            // check ExtractFrom used — the projection-based _snapToPedestrianLane
            // would flip "unreachable" street corners back to reachable whenever a
            // crossing lane's interior passes within range of the geometric corner.
            bool isReachable;
            if (loc.Type == "street_segment")
            {
                isReachable = _pedestrianCornersNear(navCluster, loc.EntryPosition, PedestrianSnapRadius).Count > 0;
            }
            else
            {
                (_, isReachable) = _snapToPedestrianLane(navCluster, loc.EntryPosition);
            }
            loc.IsPedestrianReachable = isReachable;

            if (!isReachable)
            {
                Trace(_dc, $"⚠️ UNREACHABLE_LOCATION: Cluster '{clusterDesc.Name}' Location {loc.Id} ({loc.Type}) " +
                     $"entry point {loc.EntryPosition} has no pedestrian NavLane within reach.");
                unreachableCount++;
            }
        }

        if (unreachableCount > 0)
        {
            Trace(_dc, $"⚠️ ValidateReachability: {unreachableCount}/{Locations.Count} locations unreachable in cluster '{clusterDesc.Name}'");
        }
        else
        {
            Trace(_dc, $"✓ ValidateReachability: All {Locations.Count} locations reachable in cluster '{clusterDesc.Name}'");
        }
    }
}
