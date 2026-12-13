### KAR-571: a fleeing TALE NPC runs along the pavement, not through buildings or under streets (2026-12-13)

**Why:** the owner punched NPCs; those that ran away ran straight through buildings, and one
walked "under" a sloping street. `TaleEntityStrategy._fleeFromPlayer` (S4b, KAR-546) gave the
flee two points: where the NPC stood, and 30 m straight away from the player **at the same
height**. No wall was considered, and where the street rises the end point stayed at the start's
height - below the road. A hit that was not the player's used the strategy's fallback navigator,
the same shape: 14 m diagonally away and back, looping.

**What:**
- `builtin.modules.satnav.FleeWalk` (Joyce, pure): from the pedestrian lane the NPC stands beside
  (its twin the other way round if that end is nearer the threat), at every junction the
  walkable lane whose far end is farthest from the threat in plan; never straight back, never a
  junction twice; up to ~40 m or 12 lanes. Waypoints from `PedestrianRoute` - the walker's own
  position at its lane's height, then each lane's end at its junction's walking height.
- `TaleEntityStrategy._prepareFlee(threat)` uses it for every flee: away from the player for a
  player hit or a lost fight, away from behind the NPC otherwise. The lane lookup
  (`TryCreateCursor`) is a Task: used at once when complete; else the flee starts straight and
  `FleeStrategy.ReplaceNavigator` swaps in the lane route on the logical thread (latest flee
  only, while still fleeing). Without a lane the straight 30 m route stays, traced.
- 8 xUnit cases on a hand-built sloping grid (`FleeWalkTests`).

**Seen, not changed:** `GoToStrategyPart`'s straight-line fallback (when route finding fails)
also walks through buildings; `_advanceAndTravel` already stays put rather than use it beyond
10 m, `SpawnInTravel` likewise.
