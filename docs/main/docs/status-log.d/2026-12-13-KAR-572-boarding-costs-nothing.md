### KAR-572: getting into the ship costs no health (2026-12-13)

**Why:** the owner noticed that switching from walking to driving drains health. Owner decision
(2026-12-13): switching must not harm the player; the ship is placed sensibly and respects
buildings. Chosen: a boarding grace plus placement - not impact-speed damage, which stays open.

**Measured:** `HoverModule._setupPlayer` created the ship body (a disc of radius 1.4 m) at the
walking figure's saved position - at the pavement. Getting out and back in on an open pavement
took health from 1000 to 986: one wall-or-ground contact (14) while the physics pushed the ship
out. Beside a building the disc also starts inside the wall.

**What:**
- `engine.physics.ShipPlacement` (pure): 12 horizontal probes; each step pushes the ship straight
  back from the NEAREST wall by its overlap (radius + 0.3 m), re-probing up to 3 times (a corner
  clears in two), never more than 3 m from where the player stood. 6 xUnit cases.
- `HoverModule._placeShip`: the ship appears at the hover controller's own target height there
  (`HoverSurfaceProbe.VehicleTargetHeight` over the surface below) - only ever lifted, so a new
  game's ship, which starts high, still descends - and pushed clear of walls (ray probes at that
  height; walls are any static, non-moving collider, `HoverSurfaceProbe.IsProbeSurface`). Traced (Physics):
  where it stood, how far it moved and was lifted.
- `DriveCarCollisionsController`: for 1.5 s after the ship appears (`StartBoardingGrace`) its
  contacts cost no health and make no crash.
- `test.player.health [<n>]` sets/reports the health (`test.player.healthIs`); the game script
  `ship-boarding` (CI lane A, 18 scripts) gets out and in and expects 1000. After the change: the
  ship appears 3.3 m above the pavement, health stays 1000.

**Not measured in the game:** the push away from a building wall (the script boards on an open
pavement); covered by the xUnit cases against simulated walls.
