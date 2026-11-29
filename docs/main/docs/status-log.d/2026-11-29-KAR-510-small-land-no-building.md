### 2026-11-29 — KAR-510: the September street-generator work reaches master; width floor 2.5 m

Four commits written on 2026-09-09 on `claude/streets-generator-architecture-cfrsy6` were never
merged; an analysis on 2026-11-29 found all four still needed, their files untouched on master
since, and only CLAUDE.md in conflict (master's kept; their long CLAUDE.md entries are this
fragment instead). Taken in order:

1. **The world cache says when it throws something away** — `DBStorage._readCollection` logs the
   collection it drops (it was silent; the 70-city cluster list was written and dropped on every
   start because `FlatStreetHeight` has no parameterless constructor), and the read and write
   error paths no longer throw a NullReferenceException of their own (`c.GetType()` on null).
   Logging only. `DBStorageCollectionTests` (8).
2. **The blocks with no buildable land are traffic islands** — measurement: the 522 flag-on blocks
   without land are pavement triangles between three roads. `EmptyBlockTests` (18).
3. **Under 10 m² no building** (owner, September) — `MetaGen.MinBuildingArea`,
   `QuarterGenerator.CanCarryABuilding`. `MinBuildingAreaTests` (17).
4. **Too thin for a building** — `MetaGen.MinBuildingWidth`, `BlockGraph.SurvivesInsetBy`;
   **2.5 m by owner decision (2026-11-29)** instead of the derived 2 m, at the natural break.
   `MinBuildingWidthTests` (19).

**Measured on CI** (the reference; this machine's street counts drift by a few, KAR-461): flag on
27 pieces refused for width, 25 842 buildings, thinnest building 2.560 m, 852 blocks tagged
`estateTooSmall`; flag off unchanged from September (27 387 buildings). Fixtures on the old 2 m
boundary re-cut (STREETS-3D-TOPOLOGY §7z.11). No `ClusterStorage.DbVersion` bump: the world cache
stores strokes and street points, buildings are regenerated. CLAUDE.md: the silent-drop item left
"Known and NOT fixed"; the city bullet names the two floors.
