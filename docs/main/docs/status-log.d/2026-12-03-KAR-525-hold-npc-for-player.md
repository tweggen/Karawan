### 2026-12-03 — KAR-525 (lift passenger L-a): the player can hold a TALE NPC

- **What:** `TaleManager.HoldForPlayer(npcId)` / `ReleaseFromPlayer(npcId, locationId,
  fallbackPosition, gameNow)` — the engine half of the lift passenger
  (`docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md` §2.1, §2.5). A held NPC leaves the world
  (`OnHold` → `TaleSpawnOperator.DematerializeNpc`, on the logical thread; an entity still being
  created is dropped by the creation closure) and stands still: it is left out of
  `GetNpcIdsInCluster` / `GetNpcsInCluster` / `GetNpcsInFragment` (so no background tick,
  encounter or gossip), `AdvanceNpc` does nothing, depopulating keeps it.
- **The hold is an id set**, independent of the schedule: a quest restored from a save holds
  before TALE registers the schedule, and `RegisterNpc` honours it; the schedule also saves
  `heldByPlayer` (an old save loads without it).
- **Release** places the NPC at the location's entry (the fallback position when the cluster's
  spatial model is gone) with its storylet ended, so the next spawn or tick moves it on. Released
  without a location it stands at the drop point: `NpcSchedule.PositionAt` returns
  `CurrentWorldPosition` for `CurrentLocationId < 0` (home while that is unset) — no schedule had
  a negative location before.
- **Not yet used:** the passenger (L-b) and the lift quest's riding phase (L-c) come next.
- **Tests:** `HeldByPlayerTests` (5). xUnit outside `engine.streets` 1437; TALE 133/133.
