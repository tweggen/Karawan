### 2026-12-04 — Proposed: baked ambient occlusion for the generated city

- New plan `docs/roadmap/proposed/BAKED-AMBIENT-OCCLUSION.md`, asked for by the owner: cheap ambient occlusion, no screen space, computed when the city geometry is generated.
- **Findings it rests on:**
  - The lit shader has one uniform ambient term.
  - There is no free vertex channel: `vertexTexCoord2` shares the UV buffer and feeds the emissive lookup.
  - The renderer has no per-fragment texture path, because materials are shared between fragments.
  - Walls are single quads from base to top.
- **Design:**
  - Two optional vertex channels (`Mesh.Ambient`, `Mesh.AmbientParam`, locations 11/12, absent → no change). The lit shader multiplies only the ambient term.
  - Horizon sampling against building prisms and bridge decks gives wall, pavement and street values.
  - Per-pixel gradients come from interpolated helpers: height above the pavement for wall feet, distance to the facade for pavements.
  - Blob shadows under cars and characters.
  - A per-fragment ground texture is deferred until screenshots show it is needed.
- **Five work packages** (carrier, walls, ground, blob shadows, judging) and four owner questions.
