### 2026-12-05 — KAR-533 (headless game H-c, part 2): the lift passenger in CI

- **What:** the CI game-script set gains `request-lift-passenger.json` (a whole ride: accept,
  held, stand-in, drive, arrive, success, released, handed over) and the pair
  `request-lift-save.json` + `request-lift-load-verify.json` (save during the ride; a second
  process loads it, holds the NPC again, recreates the stand-in and finishes the ride). The set:
  nine scripts, 164-190 s locally, green twice in a row.
- **Mutation-checked:** a handover that never releases the NPC fails the lift script at
  `tale.npc.released`.
- **What these scripts found before they could join** (each its own PR): KAR-534 hull assertion
  (#245), KAR-535 heat map covering half the world (#247), KAR-536 drifting kinematic bodies -
  the cause of the frozen conversation (#248), KAR-537 a save made during a quest crashing on load
  (#249).
- **Gates:** xUnit outside `engine.streets` 1480; TALE 133/133; the CI set 9/9 twice.
