### KAR-612: each tree stands on the drawn block floor (2026-12-19)

**What.** The owner saw trees hovering, some barely reaching the ground. `GenerateTreesOperator`
gave every tree of an estate one height: the block's fitted pad (`Quarter.GroundHeightAt`) at the
estate's centre, plus 2.15. The drawn floor is the block's cap (`BlockFloor`), which is not that
plane, and the estate slopes. Buildings moved onto `BlockFloor` in WP-O2; the trees never did.

- **Measured** over the seventy "mydear" cities with grade separation, against an independent
  reading of the emitted floor mesh (`DrawnBlockFloor`), in `TreePlacementWorldTests`:

  | City | Trees | Old rule: off by > 0.1 m | Old float (median / p90 / max) | Old sink (median / p90 / max) | Now |
  |---|---|---|---|---|---|
  | terrain | 296 427 | 96.0 % | 1.39 / 3.93 / 20.40 m | 1.40 / 3.97 / 19.11 m | all < 0.005 m |
  | flat | 203 346 | 0 % | < 0.005 m | < 0.005 m | unchanged |

  - 721 terrain trees (456 flat) have no triangle under them in the mesh reading. 607 (456) stand
    on the block's edge line, because the estate outline is rounded to the decimetre; they take the
    kerb's height. 114 (61) are inside the block, where `BlockFloor` answers and only the test
    reader's vertex filter misses the triangle. None falls in neither group.
  - The tree models' origin is the foot of the trunk (the L-system starts at `Vector3.Zero`), so
    the height was the only thing wrong.
- **Fix.**
  - `BuildingFooting.FloorHeightAt(quarter, v2)` is new: the drawn floor inside a block (the
    `BlockFloor` cap + `ClusterStreetHeight` + `QuarterSidewalkOffset`), falling back to
    `PavementHeightAt` where the cap has no triangle.
  - The estate layout moved, unchanged, into the pure `nogame.cities.TreePlacement` (same random
    draws in the same order, so the same trees in the same places), which xUnit links. Each tree
    takes `FloorHeightAt` at its own position.
- **Not here:** terrain standing above the kerb and the block floor (CITY-3D ledger §2.1) is
  KAR-613.
