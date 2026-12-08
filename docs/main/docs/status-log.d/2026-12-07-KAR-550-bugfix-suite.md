### KAR-550: the TestRunner bugfix suite is green again (2026-12-07)

`./run_tests.sh bugfix` failed two tests on master; CI does not run that suite, so neither failure showed. Both broke because S4b changed what the test reached by reflection or relied on, not because behaviour regressed:

- **KAR-493, talking twice:**
  - KAR-548 (#263) dropped `TaleWalkBehavior._pauseWalking`'s parameter, but the test still passed it one ("Parameter count mismatch").
  - The test now calls it without arguments, and the assertion is unchanged.
- **S2b-e, the bystander flees:**
  - Since KAR-541, `TaleEntityStrategy.GiveUpStrategy` ignores a give-up from a part that is not active (a stale, queued "done").
  - The test gave up `activity` while the NPC was still travelling to its flight, so the flight never ended.
  - The test now ends the flight as the game does: the active part gives up, travel then activity.
  - It still asserts that the NPC resumes `work_manual` with nothing paused.
