### 2026-11-29 — KAR-512: the block floor's collider is the drawn pavement

- **Report (owner, Yelukhdidru):** the walking player stood at about shop height, NPCs on the
  visible sidewalk; walking, the player's height looked interpolated between street and shop.
- **Cause:** the walker stands on the block floor's collider (`HoverSurfaceProbe.SurfaceBelow`,
  KAR-480), and `ExtrudePoly.BuildStaticPhys` built it from the bare outline: convex pieces of
  up to 20 corners (`Triangulate.ToConvexArrays`), each the convex hull of its corners. A hull's
  top is the upper envelope of its corners — the drawn height on the piece's edges, above it
  inside — and it never saw the level pavement ring (`CapInsetEdges`). NPCs walk on the drawn
  rim.
- **Measured before (70 shipped terrain cities, 361 462 pavement points):** collider above the
  drawn pavement by more than 0.1 m at 42 %, 0.3 m at 17 %, 1 m at 4.2 %, worst 12.0 m; below it
  by more than 0.1 m at 23 %, worst 8.5 m.
- **Fix:** a floor with a pavement ring builds its collider from the drawn cap's own triangles
  (`ExtrudePoly.CapTrianglesOf`, through `BuildCap`, the call the picture comes from), one thin
  prism each; small corner triangles are kept (they are pavement). A flat block has no ring
  and keeps the old path bit for bit.
- **After:** collider top equals the drawn pavement, worst deviation 0.00 m over 54 556 points in
  ten cities (`BlockFloorColliderTests.TheColliderIsTheDrawnPavement`, gating; the before
  measurement stays as a Perf test).
- **Cost:** about 22 collider pieces per block instead of 1.6 (max 123), static compound
  children for loaded fragments only. Merging the two coplanar triangles of each pavement quad
  would halve it, if fragment loading shows it.
- **Found, not fixed:** at 39 of 54 556 points the drawn cap itself is folded (two overlapping
  triangles); the collider follows the top layer, as seen from above.
