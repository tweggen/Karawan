### KAR-613: the terrain stays below the city's own ground, and the hills keep their shape (2026-12-19)

**What.** The owner saw terrain rising over a kerb, with NPCs walking through it. The rule they
set: keep the terrain below the city's ground without sacrificing the hills and valleys. This
was CITY-3D ledger §2.1, deferred since §7j.

- **Measured first** (`TerrainUnderCityTests`): seventy "mydear" cities with grade separation, a
  4 m grid, against ShippedTerrain's conformed ground (the operator's `Grade` on the real 20 m
  grid, read back with the mesh's two-triangle rule).

  | | Today | After |
  |---|---|---|
  | block area under terrain | 31.3 % (median 3.6 m, max 63.6 m) | 0 % |
  | kerb rim (≤ 5 m) | 14.3 % | 0 % |
  | ground carriageways | 4.6 % (median 0.6 m, max 12.5 m) | 0.32 % |
  | verge (2 m) of roads with no block | 5.0 % | 3.4 % |
  | open-ground samples lowered | – | 3 079 of 2.26 M (median 1.0 m, max 16.4 m) |

  - At the owner's spot (Yelukhdidru, about (-42.6, 24.6), on the road), the reconstruction shows
    the terrain rising above block floors and road from about 18 m away (+0.2 m at 18 m, +10 m at
    58 m), matching the screenshot. After: none.
- **Fix.** `streets.generation.TerrainCeiling`, applied after the grading in
  `ClusterConformElevationOperator` (the same layer, so every reader of the terrain sees it:
  mesh, collider, `GetWalkingHeightAt`).
  - **Block floors:** a sample stays below the floor's lowest point within one grid cell of it,
    minus 5 cm. That is exact (`BlockFloor.TryBoundsOver`), and enough for the whole
    two-triangle mesh, not only the samples.
  - **Roads:** a sample on a ground carriageway or its verge stays below the road surface there
    (`RoadReach` 0 m).
  - The quarters are read through `QuarterStore()`. They are traced in the same trigger as the
    streets and read only the street heights, never this layer, so there is no cycle.
  - No cache bump: the elevation is not stored in `worldcache`.
- **Not done, an owner decision:** the remaining 0.32 % of carriageway and 3.4 % of verge is
  mostly roads in cuttings. Clearing it with the same full-cell reach would flatten the hillside
  beside them by up to 40.5 m (53 246 open-ground samples). Next step: retaining walls along
  cuttings, or a finer grid inside cities.
- **What the lowered terrain exposed.**
  - **The niceday NPC** (`npcs/niceday/FragmentOperator`) was placed on the terrain
    (`GetWalkingPosAt`). With the terrain now under the block floor, it stood 0.76 m under the
    floor, three metres from a rest point, and took the player's "E" in `rest-respawn`/`flasks`
    and their load variants. It now stands on the drawn floor.
  - **`test.player.walkToRest`** now walks in with the ball ahead of the camera. "E" goes to the
    best-scored prompt, and the score weights what lies ahead of the camera ×0.5 and behind it
    ×2. The ball had been behind the camera, and the scripts passed only because the NPC used
    to stand on terrain several metres higher.
  - **KAR-614** audits the other things the city places on the terrain height: the taxi
    passengers, the waiting guest, the debris, a navigation fallback, and the polytope stand on
    the pad (the tree error of KAR-612).
