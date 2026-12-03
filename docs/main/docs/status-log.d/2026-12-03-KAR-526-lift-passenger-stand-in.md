### 2026-12-03 — KAR-526 (lift passenger L-b): the passenger stand-in

- **What:** `nogame.quests.Request.LiftPassenger.Spawn(npc, at, onCreated)` creates the stand-in
  for a held TALE NPC (docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md §2.2): the NPC's own model
  (`TaleSpawnOperator.ModelFor`, now shared by the spawn operator), no Fragment (no Owner: neither
  a purge nor the wiper removes it) and no physics body (nothing runs it over). Physics name
  `nogame.quests.request.passenger`.
- **`FollowPlayerBehavior`:** reads the player's pose and mode from the GameState the
  controllers write each frame — so the player entity passing through `default` during a switch
  never reaches it. On foot it aims 1.5 m behind and 1 m beside the player, walks (player's
  8 km/h) or runs (24 km/h, above the player's 22) in a straight line, stands within 0.5 m, and
  after 3 s more than 25 m away steps back in 2 m behind (D3). While the player drives it is
  hidden at the ship; getting out, it appears beside the walker. Animation via
  `AnimationDriver`, every frame until it takes; the creation site is written so
  `CharacterAnimationDriverTests` follows it (mutation-checked).
- **Not yet used:** the lift quest's riding phase (L-c, KAR-527) creates it.
- **Tests:** `PassengerFollowTests` (3). xUnit outside `engine.streets` 1435; TALE 133/133.
