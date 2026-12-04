### 2026-12-04 — KAR-532: a hull without volume no longer aborts the game

- **Symptom:** found by the KAR-531 headless probe, reproducible. The walker standing beside a
  TALE NPC near the start aborted the (debug) game with Bepu's assertion "Convex hull appears to be
  degenerate; convex hull must have volume or ray tests will fail" - raised by the walker's ground
  probe (`HoverSurfaceProbe.SurfaceBelow`) ray-testing a building compound. In release the
  assertion is compiled out and the ray test against that hull silently fails.
- **Cause:** `ExtrudePoly`'s collider ignored `ConvexHullHelper.CreateShape`'s `false` ("no volume";
  Bepu has already released the hull then) and put the hull into the compound anyway. The street
  colliders (`GenerateClusterStreetsOperator._hullStatic`) already checked it.
- **Fix:** `ExtrudePoly.TryAddHull` adds a hull only when it has volume; the skipped ones are
  counted in a Trace. Also: the point list taken from Bepu's buffer pool for each hull was never
  returned - now it is, on both paths.
- **Tests:** `ExtrudePolyHullTests` (a prism, a sliver on one line, a flat prism); with the return
  value ignored again the run crashes on Bepu's assertion. The probe spot no longer aborts.
- **Gates:** xUnit outside `engine.streets` 1445.
