### 2026-12-03 — KAR-522: the DES's groups no longer wither over a year

- **Symptom:** a 500-NPC × 365-day DES (Testbed, real config) ended with 3–7 groups, all
  social, 54–89 NPCs grouped, after 6.7–8.5 M encounters and 18–32 minutes — before and after
  TALE S4-b alike. TALE S4-c's gate (rivalries on day 365) could not be met (owner, 2026-12-02:
  fix the collapse first).
- **Measured first** (new: the DES records the social structure at each 30-day detection —
  `DesSimulation.DetectionHistory`, printed by Testbed — and encounters per place):
  encounters per day rose 4,500 → 34,000 while one street segment took 58 % of all
  encounters by day 90 and 73 % by day 120; ties saturated at trust 1.0 (451 → 30,281) and by
  day 90 nearly every NPC had more than K = 6 of them; grouped NPCs fell 398 → 54.
- **Cause 1 — streets:** the DES sent street storylets to the street *nearest* the NPC; NPCs
  drifted into one local sink. The live game draws a street per NPC and step. Fix: one rule,
  `SpatialModel.RandomStreetFor`, for both (the live result is unchanged).
- **Cause 2 — the detector's tie-break:** with more saturated ties than K, the mutual top-K broke
  ties by the lower partner id; every NPC nominated its K lowest-id partners, nominations stopped
  being mutual and the groups withered from the high ids down. Fix: tie-breaks that read the pair
  the same from both ends — how often the two met (the DES's `TotalInteractions`), then a mix of
  the pair (`CommunityDetector.SparsifyMutualTopK`). Live detection uses the pair mix.
- **Result, 500 × 365:** 48 groups on day 360 (19 criminal, 29 social), 381 grouped, largest 20;
  steady 42–48 groups and ~385 grouped from day 90 on; 3,000–3,500 encounters per day; 2.5
  minutes. 200 × 365: 24 groups, 177 grouped on day 360 (was 12 and 92), 49 s.
- **Bake:** `BakeVersions.Scenario` 4 (publish Chushi first; 3 minutes).
- **Tests:** `DesGroupCollapseTests` (3; the two detector tests fail with the old tie-break).
  xUnit outside `engine.streets` 1411; TALE 133/133; `GossipReachPerfTests` passes on the new bake.
