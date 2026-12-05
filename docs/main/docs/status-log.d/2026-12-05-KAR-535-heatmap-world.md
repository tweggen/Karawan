### 2026-12-05 — KAR-535: the spawn heat maps cover the whole world; no more crash beyond 45 km

- **Symptom:** found by the KAR-533 lift script; reproduced headless by jumping the walker to an
  NPC north of the start: 3 of 4 runs died with an unhandled `IndexOutOfRangeException` on the
  logical thread - in `ClusterHeatMap.GetClusterDesc`, called by the car spawn operator, or (the
  same call, inlined) "in" `SpawnController.OnLogicalFrame`.
- **Cause:** a diagnostic logged the fragment: (48, 0, 114), i.e. z = 45.6 km. `MetaGen.MaxWidth`
  and `MaxHeight` are *half* extents (the world runs from -90 km to +90 km, `MetaGen.AABB`), but
  `AHeatMap` sized its arrays as if they were the whole width - `_si + 1` cells centred on
  `_si / 2`, covering only ±45 km. The 70 shipped clusters reach out to 44.2 km, so computing the
  map never overflowed; a populated fragment outside them, beyond 45 km, did.
- **Fix:** the arrays are `2 * _si + 1` wide, centred on `_si`; both heat maps index through one
  `_tryIndex`, and a fragment outside the world has no cluster and no density instead of throwing.
  Also fixed on the way: the constructor initialised the array one row and column short, and
  `_computeDensity` used `_si` for the K axis.
- **Tests:** `HeatMapCoverageTests` (4: the fragment that killed the game, every world fragment
  its own cell, outside the world nothing and no throw, the shipped clusters inside the map);
  with the old geometry two fail. Headless: the north jump 4 of 4 green (before 1 of 4).
- **Open, for KAR-536:** why a fragment 45 km away is populated at all after a 150 m jump - the
  same moment the logical queue fills with ~9000 actions.
- **Gates:** xUnit outside `engine.streets` 1473; TALE 133/133; startup, world-gen and
  test-verbs-smoke headless PASS.
