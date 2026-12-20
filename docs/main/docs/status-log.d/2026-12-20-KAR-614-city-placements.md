### KAR-614: what the city places stands on the drawn city, not the terrain (2026-12-20)

**What.** Since KAR-613 the terrain inside a city lies below the block floors and the ground
roads. Anything placed at terrain height stands buried there. (Before, it floated wherever the
terrain rose above the floor.) Each terrain-height placement from the ticket was checked.

- **Fixed:**
  - **The rest-point stand (polytope)**, `GeneratePolytopeOperator`. It stood on the block's
    fitted pad + 2.5 at the estate centre, the error KAR-612 fixed for trees. Now it uses the
    drawn floor + 0.35 (`nogame.cities.PolytopePlacement`, linked into xUnit). That is the same
    lift over the pavement as before. Measured over the seventy "mydear" cities against the
    drawn floor mesh (`CityPlacementWorldTests`), on 12 355 estate centres:

    | | Off by > 0.1 m | Above (median / max) | Below (median / max) |
    |---|---|---|---|
    | old (pad + 2.5) | 74.3 % | 0.31 / 11.61 m | 0.30 / 12.27 m |
    | now | 0 | < 0.005 m | < 0.005 m |

    The rest-respawn stand (`RestPoints`) and the ball take the same position.
  - **The taxi's waiting passengers** (`TaxiNpcSpawnerModule`, both sites). These are 1 m cubes
    at a block's first corner junction. They stood at the terrain + 2; now their centre is
    `Loader.GetCitySurfaceHeightAt` + 0.5, so they rest on the junction's built surface (exact at
    a junction, `CitySurface`).
  - **The taxi's waiting guest** (`DrivingStrategy._spawnWaitingPerson`). It stood at
    `GetWalkingPosAt`, the terrain + 2.15. Now it uses the city surface at the destination
    junction, where the quest marker already stands.
  - **The walking fallbacks** (`GoToStrategyPart._walkingHeightAt` and
    `StreetRouteBuilder._walkingHeightAt`). These cover a walker off every lane, or a destination
    on another block. They used to fall straight back to the terrain. They now try the drawn
    floor of whichever block the point is on first (`BuildingFooting.TryFloorHeightAt`, new),
    and use the terrain only off every block. Measured at 131 468 sample points on the drawn
    floor caps, the fallback is within 5 mm everywhere, and it missed only 1 point, on a triangle
    seam. At 3 561 points more than 3 m from every block, it answers nothing.
  - **`Placer`**: removed `v3OnTerrain`, computed and never used.
- **Shown harmless:**
  - **Walking floor** (`WalkController`, `PlayerApproach`, test verbs). These probe the built
    surface first and use the terrain only when nothing is built below
    (`HoverSurfaceProbe.WalkingFloorHeight`).
  - **`StreetNavigationController._rideHeight` fallbacks.** These take the flat city, where
    `GroundHeightAt` answers the average and is the road's ground exactly, or a car with no
    stroke.
  - **Debris** (`PlaceDebrisOperator`): placed only outside clusters (biome 0).
- **Tests:** `CityPlacementWorldTests` covers three things:
  - the stand on the drawn floor;
  - the fallback answering the drawn floor on blocks and nothing off them;
  - a source scan that the taxi quest asks the city surface, not the terrain.
