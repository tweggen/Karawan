### 2026-12-05 — KAR-536: a kinematic body stops when its target stops

- **Symptom:** in the KAR-533 lift script a conversation froze for over a minute whenever the
  passenger stood north of the start; the logical queue held up to 9999 actions; a fragment 45 km
  away got populated (which also exposed KAR-535). The ticket's first diagnosis - narration
  waiting behind world generation - was a consequence, not the cause.
- **Measured:** a diagnostic in the loader showed the *player's own viewer* leaving: 9 s after the
  conversation began it asked for fragments 8 km away, then crossed four more fragments in half a
  second - about 3000 m/s, while the walker stood still in the conversation.
- **Cause:** `MoveKineticsSystem` moves a kinematic body (walker, walking NPC, car) to its
  transform only when the transform changed, with velocity = step / dt - and never reset that
  velocity when the transform stopped. Physics kept moving the body on its own. The test's
  teleport made that step 150 m in one frame: 9000 m/s; the player viewer reads the body, not the
  transform, and raced across the world loading fragment after fragment. In normal play the same
  happens at walking speed after every stop: the body drifts from the standing figure until it
  moves again.
- **Fix:** a body whose target did not move is put back onto it at rest; a jump faster than
  500 m/s (`MaxKinematicSpeed`) is a placement, not a velocity (`KinematicVelocity`).
- **Evidence:** headless, the jump north: no fragment beyond 8 km, the queue at most ~350
  (before 9999); the lift script 5 of 5 green, 4 of them with the northern passenger that failed
  every time before. `KinematicVelocityTests` (3).
- **Gates:** xUnit outside `engine.streets` 1472; TALE 133/133; startup, world-gen,
  narration save/restore and test-verbs-smoke headless PASS.
