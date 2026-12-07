### KAR-544: TALE NPCs at street locations stand on the drawn floor (2026-12-07)

**Reported** by S4b B-a (KAR-541), headless: a hustler stood 1.1 m below the walking floor of
the player beside it, and the player's punch passed over its collider.

**Measured** with `TaleStandHeightTests` before diagnosing:
- every stand corner (`EntryCandidates`) of every reachable street location, Y minus the block
  floor drawn under it (`DrawnBlockFloor`);
- the shipped terrain over four cities.

Before the fix, on Yelukhdidru/3000, 66 of 3330 corners stood more than 0.3 m below the
floor (worst −11.7 m) and 103 above it (worst +29.7 m). The median was 0.

**Cause.**
- `SpatialModel._computeStreetEntryCandidates` gave every corner the junction centre's
  height: the relaxed street height plus `LevelElevation`.
- A corner's floor carries the height of its own delimiter's junction.
- So corners up to `CornerSpreadTolerance` further out, and ground corners beside a bridge
  junction, stood off the floor.
- The ledger (CITY-3D-OPEN-POINTS §2.7) had called these candidates "correct". That holds in
  the flat city only; it is corrected there.

**Fix.**
- Each corner keeps its own `NavJunction.WalkingHeight`.
- `_pedestrianCornersNear` reads it from the lane's junction, rather than from `Position`,
  which is at the vehicle height.
- The flat city is unchanged.

**After.** Every corner of every reachable street location is within 0.01 m of the drawn
floor in all four cities.
- This is now gating: `AStreetStandCornerIsOnTheDrawnFloor`.
- `StreetEntryPositionTests.Nav_SnappedEntry_KeepsJunctionHeight` became
  `..._StandsAtItsOwnWalkingHeight`.

**Not measured here, still suspect** (from reading the code):
- a mid-transit spawn without a route lerps Y between two entry points;
- route ends without a lane, and `GoToStrategyPart`'s straight-line fallback (a TALE pod has
  no `Quarter`), use the terrain;
- unreachable street locations fall back to the junction itself.

The ticket's walking-NPC outliers (5 of 39 more than 0.3 m below) may come from these.
