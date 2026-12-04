# Baked ambient occlusion for the generated city

> **Status:** proposed, for review · **Written:** 2026-12-04 · **Asked for by:** the owner
> ("how would you precompute and render basic ambient occlusion for buildings vs buildings
> and the sidewalks? Render cheap, so no screen space").
> Spans rendering (Splash, the shaders), the street generator and the building generator,
> hence `docs/roadmap/`.

The city has one flat ambient term: every wall, pavement and street gets the same
`col4Ambient`, so buildings stand on the ground without touching it, narrow streets are as
bright as plazas, and the foot of a wall is as bright as its top. This plan adds ambient
occlusion that is **computed once, when the geometry is generated, and costs almost nothing
to render**: no screen-space pass, no extra render target, nothing that runs per frame
beyond one multiply in the lit shader. It must run on Android.

What makes it cheap is the shape of the city: it is 2.5-dimensional. Ground (streets,
pavements, block floors) is a height field, and buildings are vertical prisms extruded from
footprints. Occlusion can therefore be computed from 2D footprints and heights alone, with
horizon sampling instead of 3D ray tracing.

Line numbers are on master at the time of writing.

---

## 1. What the code has today

### 1.1 Rendering

- **One ambient term, uniform per draw.** `models/shaders/LIghtingFS.frag:403-406`:
  `col4AmbientTotal = col4Ambient;` and the lit colour is
  `diffuse × (ambient + Σ lights) + emissive`. Occlusion belongs on the ambient term only;
  the sun and lamps are direct light, neon is emissive.
- **No free vertex channel.** The vertex shader's inputs (`LIghtingVS.vert:6-16`):
  position (0), UV (1), `vertexTexCoord2` (2), normal (3), bone ids (4), weights (5), the
  instance matrix (6–9), the frame number (10). Location 2 is not free: the VAO binds it to
  the **same buffer** as location 1 (`Splash.OpenGL/VertexArrayObject.cs:63-78`), and the
  emissive lookup reads it (`LIghtingFS.frag:367`). Vertex colour (old location 4) is
  commented out.
- **`engine.joyce.Mesh`** carries `Vertices`, `Indices`, `UVs`, `Normals` and optional bone
  data (`Mesh.cs:102-132`), and nothing else.
- **Batching by mesh and material.** Geometry becomes `InstanceDesc`s, and identical ones
  are drawn instanced. City geometry is unique per fragment (below), so it does not
  instance anyway; but **materials are shared** between fragments, and there is no path to
  bind a per-fragment texture without a per-fragment material.

### 1.2 Generation

- **Fragments** are 400 m squares (`MetaGen.FragmentSize`, `MetaGen.cs:54`), built and
  rebuilt on load by fragment operators on worker threads.
- **Buildings:** `GenerateHousesOperator` extrudes each footprint into walls
  (`builtin.tools.ExtrudePoly`, `GenerateHousesOperator.cs:189-196`), and merges a
  fragment's houses into one mesh, one `InstanceDesc` (`:681-682`). A wall is one quad
  from base to top: no vertices in between. Buildings have planar floors and
  storey-aligned shopfronts (`BlockFloor`, owner decision), and a known height
  (`Building.GetHeight`, `Building.cs:113`).
- **Pavements and block floors:** `GenerateClusterQuartersOperator` extrudes each block's
  pavement; its top face is the pavement, with the kerb `QuarterSidewalkOffset` above the
  carriageway (`GenerateClusterQuartersOperator.cs:79-80`), and an inner edge along the
  block (`PavementInsetOf`, `:137`; `generation.SidewalkRing`).
- **Streets:** `GenerateClusterStreetsOperator` builds the carriageways as strips.
- **Grade separation is on:** bridges and tunnels exist (`StrokeKinds.IsStructure`,
  `Stroke.cs:98`); ground below a deck is not open to the sky.

---

## 2. The design

### 2.1 One occlusion value per vertex (the carrier)

A new optional vertex channel **`Mesh.Ambient`**, one value per vertex in [0, 1] (1 = open
sky), uploaded as a normalised unsigned byte at a new attribute location (11).
- **Absent → 1.** A mesh without the channel (characters, cars, baked models, everything
  existing) disables the array and sets the constant attribute value 1
  (`glVertexAttrib1f(11, 1)`). Nothing else changes and nothing needs re-baking.
- `Mesh.CreateFrom` (merging) carries the channel and fills 1 for parts without it.
- **Shader:** `LIghtingVS.vert` passes it on as a varying; `LIghtingFS.frag` multiplies the
  ambient term by it — `col4AmbientTotal = col4Ambient * fragAmbient;` — and leaves direct
  light and emissive alone.
- **Per-pixel helpers in the same channel family**, where linear interpolation between two
  vertices is exact (§2.3, §2.4): a second optional channel, `Mesh.AmbientParam`, one
  float, at location 12. It carries a distance or a height that the fragment shader turns
  into a smooth gradient. Absent → a value that yields no darkening.

Recommended over a per-fragment ground texture as the first step, because the renderer has
no per-fragment texture path (§1.1) and vertices are enough for most of the look (§2.6).

### 2.2 The occluder model

For a fragment, the occluders are:
- **building prisms:** footprint polygon, base height, top height — from the cluster's
  `Building`s, including those of neighbouring fragments within a margin (64 m), so that
  values match across fragment borders;
- **bridge decks** (`Bridge` strokes): their deck as a horizontal slab with its underside
  height, so ground and walls below a deck are occluded.

A small 2D grid (8 m cells) over the fragment plus margin indexes the prisms, so a march
reads a handful of footprints per step. Building the grid is O(buildings).

### 2.3 Walls

For every wall vertex (position, outward normal):

1. **Neighbour occlusion (horizon sampling).** March `N = 5` directions spread over ±60°
   around the outward normal, in steps of 2 m up to 48 m. In each direction keep the
   highest elevation angle to any occluder top above the vertex:
   `θ = atan((top − y) / distance)`. Visibility of that direction ≈ `1 − sin θ` (the
   cosine-weighted share of sky above the horizon). The vertex's value is the mean over
   the directions, times 0.5 + 0.5 (a vertical wall sees only half the sky to begin with)
   — normalised so a free-standing wall reads 1.
   - A wall facing a tall neighbour 8 m away darkens towards its foot, a concave corner
     between adjoining buildings darkens, and a free facade over a plaza stays bright.
2. **Contact darkening at the foot.** A wall quad has vertices only at its base and top,
   so a gradient at the foot cannot come from vertex values. Instead `AmbientParam` holds
   the vertex's **height above the pavement** (0 at the base, the wall height at the top);
   interpolated linearly, that is exact per pixel, and the fragment shader applies
   `contact = mix(0.55, 1.0, smoothstep(0.0, 1.5, h))` on top of the vertex value.
   No extra geometry.

Roofs: neighbour occlusion only (a lower roof next to a taller building darkens near its
wall); `AmbientParam` set to "far" (no contact darkening).

### 2.4 Pavements and block floors

A pavement strip has vertices at the facade (inner edge) and at the kerb.
- **Distance to the facade** in `AmbientParam`: 0 at the inner edge, the strip's width at
  the kerb. Interpolated, that is exact per pixel, and the fragment shader darkens
  `1 − k · exp(−d / 0.7 m)` (`k` 0.35) — the dark band along the foot of every building.
  For a pavement edge that is not a facade (a block with open land), the distance is set
  to "far".
- **Canyon openness** in `Ambient`: the horizon method of §2.3 with `N = 8` directions
  over the full circle, at each vertex. Pavements in a narrow street read darker than
  those on a wide one.

### 2.5 Streets

Carriageway vertices get the canyon openness of §2.4 (8 directions), no contact term (the
kerb separates them from walls). Strips are coarse along their length; the value varies
slowly with street width, so that is acceptable for the first step (§2.6 says what would
make it finer).

### 2.6 What vertices cannot do, and the later step

Long carriageway strips and big block floors have few vertices, so canyon openness is
sampled sparsely there. If that shows (blotches or missing dark under a single tall
building beside a wide street), the next step is a **per-fragment ground occlusion
texture**: a 400 m fragment at 1 texel per 2 m is 200 × 200 R8 = 40 KB, computed with the
same horizon marching (8 directions × 16 steps ≈ 5 M simple operations), sampled by world
XZ. It needs a way to bind a per-fragment texture: either a per-fragment variant of the
ground materials (about 25 live fragments × a few ground materials), or a texture array
with the fragment's layer passed per instance. That is renderer work with its own review;
this plan does not do it unless WP-E's comparison says it is needed.

### 2.7 Cheap extras

- **Blob contact shadows** under cars and characters: a soft dark quad on the ground,
  following the entity, alpha-blended, no lighting. The biggest gain per cost for things
  that move, and independent of §2.1–2.5.
- **Tunnels:** walls and road inside a tunnel get a constant low value (0.35).

### 2.8 Cost

- **Render time:**
  - two extra vertex attributes (a byte and a float);
  - one varying each, a `smoothstep`, an `exp` and a multiply in the fragment shader;
  - no new pass, target or texture.
- **Generation time** (worker threads, per fragment):
  - a fragment has on the order of 10⁴ wall and ground vertices;
  - 5–8 directions × 24 steps × a few grid lookups ≈ 10⁶–10⁷ cheap operations, expected
    a few milliseconds to a few tens of milliseconds per fragment (measured in WP-B).
  - Fragments are rebuilt on load, so this repeats on reload; it is deterministic, so
    nothing is saved or cached.
- **Memory:** 5 bytes per vertex on the city meshes.

---

## 3. Work packages

| WP | What | Needs |
|---|---|---|
| **A — carrier** | `Mesh.Ambient` / `AmbientParam` (optional, merged by `CreateFrom`, default 1 / far); upload at locations 11/12 in `Splash.OpenGL` with constant defaults when absent; varyings and the ambient multiply in `LIghtingVS/FS`. Baked models and every existing mesh unchanged (verify the model bake format tolerates the optional channels). | — |
| **B — occluders and walls** | The occluder model and grid (§2.2); wall and roof values (§2.3) in `GenerateHousesOperator`; contact height in `AmbientParam`. Measure the generation time per fragment. | A |
| **C — ground** | Pavement distance and canyon openness (§2.4) in the quarter operator; street openness (§2.5); bridge decks and tunnels (§2.2, §2.7). | A, B (occluders) |
| **D — blob shadows** | Contact quads under cars and characters. | — |
| **E — judge** | Screenshots of fixed spots (narrow street, plaza, under a bridge, a corner) before and after, on desktop and Android; frame-time comparison; decide on §2.6. | B, C |

Each WP is a PR with a status-log fragment; a debug property (`debug.render.ao`) switches
the multiply off for comparison.

## 4. Verification

- **Unit (B, C):** the horizon sampler on hand-built scenes — a free wall reads 1, a wall
  facing an equal wall at distance d matches the analytic value within 0.02, a pavement
  between two tall walls reads darker than one beside a single wall, a point under a deck
  reads below 0.5; deterministic.
- **Seams:** two neighbouring fragments' vertices on their shared border get equal values
  (margin occluders).
- **Regression:** a mesh without the channels renders exactly as before (absent → 1).
- **Performance:** generation time per fragment (B, C) and frame time with and without the
  multiply (E).

## 5. Open questions for the owner

1. **Strength:** how dark should the foot of a wall and a narrow street get (the constants
   0.55 and 0.35 above are first guesses)? WP-E's screenshots are where to decide.
2. **Night:** ambient is low at night anyway; should occlusion also darken emissive light
   spill (it does not in this plan)?
3. **Blob shadows (D):** wanted for all characters and cars, or only near the player?
4. **Android budget:** is a few tens of milliseconds more per fragment build acceptable on
   the slowest target device?

## 6. Not in this plan

- Screen-space or real-time AO, shadow maps, global illumination.
- Occlusion inside buildings (interiors are not modelled).
- Occlusion on trees and props (trees could get a simple per-vertex height gradient later).
