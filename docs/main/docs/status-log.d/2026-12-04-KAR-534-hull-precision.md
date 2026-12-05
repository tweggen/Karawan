### 2026-12-04 — KAR-534: thin slabs far from the origin no longer abort the game

- **Symptom:** found by the KAR-533 lift script, reproducible while a far cluster generates: the
  (debug) game aborted with Bepu's assertion "Convex hull procedure should not output degenerate
  faces", inside `ConvexHullHelper.CreateShape`, called by a building's floor-cap collider.
- **Measured:** the hull points of every worker thread were captured until an abort, then each set
  was put through `CreateShape` on its own. One aborted: a 0.15 m thick, 108 m long, 3.4° tilted
  slab at world coordinates around (2500, 55, 4100). The same points pass once centred on their
  centroid - at 4000 m a float resolves about half a millimetre, at ±60 m about a hundred times
  finer.
- **Fix:** `engine.physics.HullShapes.Create` centres the points, builds the hull and returns the
  centre in world space. Used by `ExtrudePoly.TryAddHull` and the street colliders
  (`GenerateClusterStreetsOperator._hullStatic`); no direct `CreateShape` call is left. A side
  effect: the centre is now exact - for a prism at (1000, 50, 2000) Bepu on the raw points was
  about a centimetre off.
- **Tests:** `ExtrudePolyHullTests` +2 - the captured slab (aborts the run without the
  centring) and the centre of a prism far from the origin.
- **Gates:** xUnit outside `engine.streets` 1469; the collider-related street tests 27.
