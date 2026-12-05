### 2026-12-05 — KAR-538: master's game-scripts job green again - the test walker walks into a goal

- **Symptom:** since #248 (KAR-536) the CI job failed on master and on every PR, always at the food
  delivery's second arrival: `test.quest.arrive` put the walker on the requester's home goal and
  the goal's sensor never reported the contact (`ToSomewhere._onCollision` absent from the CI log;
  locally, even pinned to two cores, it fires at once and the script passes).
- **Likely cause, not proven:** before #248 a placed walker drifted on with the velocity of its
  placement, so physics always saw it moving; since #248 it rests, and whether its contact with a
  sensor is generated then depends on timing (a body at rest may fall asleep). A player never
  arrives by placement, so the verb now does what a player does.
- **Fix:** on foot `test.quest.arrive` puts the walker 3 m before the goal, on the side it came
  from, and walks it in over 12 frames (0.25 m a frame) - `TestVerbs.WalkInPath`. The ship still
  arrives by placement (a dynamic body; the lift passed in CI).
- **Tests:** `TestVerbsTests` +1 (the path). Locally the food delivery 3 of 3 with both goal
  contacts, the CI set 6/6; the evidence that matters is this PR's own CI run.
