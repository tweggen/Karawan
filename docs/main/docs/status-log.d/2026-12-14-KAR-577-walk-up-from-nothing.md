### KAR-577: no walk-up from a spot with no floor under it (2026-12-14)

**Why:** `tale-racket` flaked on CI (run 49291805507, on the unrelated #292). The gang member the
test picked started its walk-up 5 m from the player at y 20.7. Its first step put it on the floor
the walk-up's probe found under it, about 4.7 m lower, under a deck. One second later it lost sight
of the player and broke off as "blocked".

**Measured:** the NPC (121, mid-transit, no path, so it stays where it was spawned) stands on a
pavement position that KAR-573 put it on. There is nothing walkable near its feet there. Locally, in
four `tale-confront` runs, the same NPC stood at y 21.2-21.4 near (-85..-88, -426), with the floor
6.5-9.8 m below. Other NPCs stand at most about 0.5 m above their floor. Why the pavement position
floats is filed as KAR-578 (not fixed here).

**Change:**
- `PlayerApproach.StandsOnNothing`: the NPC's feet are more than `StandTolerance` (1 m) above the
  walking floor under it.
- `WalkUpBehavior` does not start walking from such a spot. It breaks off as blocked, with the
  reason in the trace, instead of sinking the NPC under the deck.
- `PlayerApproach.LedgeOnTheWay` reports it too, so the test verbs' stand search
  (`_approachDirection`) finds no clear side for such an NPC.
- `test.tale.nearGang` now skips a gang member with no clear straight walk to the player from any
  side. Its failure message counts these.

**Verified:** see the PR (paired `tale-racket` + `tale-confront` runs).
