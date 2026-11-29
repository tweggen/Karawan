# Three-dimensional street topology

**Status:** Phase A is complete for the *road surface and everything that moves on it* —
the seam, the flag, the terrain source, gradient relaxation, per-street collision, traffic
and pedestrians, city blocks, the conforming pass (§2c), the kerb (§7e), the satnav
guideline (§7f/§7g), the block topology off-by-ones (§7h/§7i) and the pavement winding
(§7j, §7k). A terrain-following city renders, drives, is walked on, and its pavements are
level across their width.

**What Phase A did NOT touch is everything that STANDS on that surface.** Buildings,
shops, quest markers, trams and the initial coin placement were all written against a flat
city and none of them has been revisited. Those, plus the pavement cross-slope, are
carried in **[`CITY-3D-OPEN-POINTS.md`](CITY-3D-OPEN-POINTS.md)**, which is the file to
read before picking this work up. The intercity network is still on Phase A's follow-up
list, and Phase B (the crossing policy) has not been started.

**Follows:** the streets generator rework (WP-0 … WP-5) — levels, ramps, deck geometry,
deck collision and both gates are in place.

The question this answers: how do we get cities with real three-dimensional street
topology, rather than a flat plateau with the occasional bridge bolted on.

---

## 1. The city is deliberately flat, and that is the lever

`engine/elevation/ClusterBaseElevationOperator.cs` levels the **entire cluster
rectangle to its average height**, and its own comment says so:

> *"This operator evens out everything below the average height of a city to the
> average. Doesn't really make sense, just a test."*

That is why `GenerateClusterStreetsOperator` can get away with a single
`h = AverageHeight + CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE` for a whole city. The
streets are not ignoring the terrain; the terrain has been ironed flat underneath them.

So "flatten only parts of the terrain" is not a new subsystem. It is replacing one
placeholder operator that is already wired in (`GenerateClustersOperator.cs:282`) and
already has the right shape — it receives an elevation segment and rewrites it.

---

## 2. Street heights are a graph problem, and most of the machinery exists

**A junction is one node, so it has one height.** If junctions take a height and
strokes interpolate between their two ends, the network is automatically consistent:
no stroke can disagree with itself, and two streets meeting at a junction meet at
exactly one height. That means *3D streets need no bridge decisions at all* — bridges
are what you add later, where you would rather two streets did **not** meet.

Two pieces are already built:

- `_shearOntoSlope` tilts a stroke's surface from `hA` to `hB`. It was written for
  ramps, but it does not know or care where the two heights came from. A street
  running downhill is the same code path.
- `DeckCollider` produces a tilted collider for any stroke whose ends differ in height,
  again without caring why.

What is missing is where `hA` and `hB` come from, and that splits into two steps.

### 2a. Sample

Each junction takes the terrain height under it. Cheap, and immediately produces 3D
cities — but with whatever gradients the terrain happens to have, including ones no
road would ever be built on.

### 2b. Relax

Gradient limiting is a relaxation over the stroke graph, and it is exactly the kind of
pure, testable pass the reworked architecture is good at — a sibling of
`ConnectComponentsPass`:

```
repeat until converged (or N passes):
    for each stroke:
        grade = |hB - hA| / planLength
        if grade > maxGradeFor(stroke):
            move hA and hB toward each other by the excess,
            weighted so the heavier road moves less
```

Weighting by road class is not a trick, it is how roads are actually designed:
an arterial is held to a shallower maximum grade than a service alley, so the alley
does the bending. `Stroke.Weight` and `IsPrimary` already carry that hierarchy.

Junction heights are shared by every stroke meeting there, so the relaxation converges
on a network that is consistent by construction.

### 2c. Conform — **and it is not a corridor.** *(done, see §7d)*

After relaxation, `streetHeight - terrainHeight` at each junction says what the ground
has to do:

| difference | meaning |
|---|---|
| ≈ 0 | at grade, nothing to do |
| street above terrain | embankment, or a viaduct if it is large |
| street below terrain | cutting |

This section used to say the elevation operator flattens a **corridor** — a band roughly
`streetWidth + shoulder` wide along each stroke, blended out over some distance. **That is
not achievable at the resolution the elevation grid runs at, and nobody should propose it
again without changing the grid first.**

> **The resolution finding.** `MetaGen.GroundResolution = 20` over
> `MetaGen.FragmentSize = 400` is **one elevation sample every 20 m**. A street is 8–22 m
> wide (`Stroke.StreetWidth`), so `streetWidth + shoulder` is *about one cell*. Cutting a
> band that narrow into a grid that coarse does not produce a cutting; it produces
> terracing — one row of samples dropped, with a 20 m wall on either side. The shape being
> asked for is not representable. A real cutting, with batters and a shoulder, needs a
> finer grid inside cities, and that is a separate and much larger change (every fragment
> in a city gets more samples, and the terrain mesh, the cache and every operator above it
> pay for it).

What was built instead is **grading the city site toward the street height field**: every
elevation sample inside the city takes a weighted mean of the street heights near it and
is blended toward that mean, with the influence falling off over a few cells. Same
operator, same place in the pipeline, given the street graph instead of a rectangle — it
is only the *shape* the operator writes that changed. The result is ground a road sits
naturally on. Sharp cuts and embankments are explicitly not attempted.

### The ordering problem, which was the real risk here

Elevation operators run **before** streets: streets read `AverageHeight`, which the
elevation operator computes. Making the terrain depend on the streets creates a cycle.

The way out was already in the tree, and it is the **layer mechanism**. Elevation
operators register at ordered layer strings and each reads the layers strictly *below* its
own; `Loader.GetHeightAt` already took a `layer` parameter, defaulting to
`Cache.TOP_LAYER`. So the two passes are two layers:

```
/000002/fillGrid            base terrain
/000100/flattenCluster/...  ClusterBaseElevationOperator - average, biome, flatten
/000150/conformCluster/...  ClusterConformElevationOperator - the conforming pass
/000200/intercityTrails/... the intercity network
```

`TerrainStreetHeight` samples `/000150` rather than `TOP_LAYER`, which resolves to the
flattening layer and below — the terrain as it was before any city conformed it. Street
generation therefore cannot reach the conforming operator, and the conforming operator is
free to ask for the street graph. Everything else — rendering, `GetWalkingHeightAt`, the
hover probe's terrain fallback — still reads `TOP_LAYER` and sees the conformed result.

Fragments are generated on demand and cached, and the pass is deterministic in the stroke
graph rather than in what has been visited, so a fragment recomputed later comes back
identical.

---

## 3. Bridges, once the ground is no longer flat

Two things change, and the first is the interesting one.

**Many separations become free.** If two streets cross at a point where their relaxed
heights already differ by more than the clearance, there is nothing to build: simply do
not create a junction. No ramps, no deck — the terrain did the work. Real cities are
full of these, and they read as natural precisely because nobody designed them as
structures.

**A distinction that must not be blurred.** `Level` is a *topological* deck index: it
answers "do these two meet?", and WP-4a's query filtering depends on it. Terrain height
is *continuous* and answers "how far apart are they?". They are different quantities,
and collapsing one into the other would repeat the `Pos3` mistake this project already
made once — index space and world space silently becoming the same thing.

The clean arrangement: **height informs the policy; the policy sets `Level`; `Level`
drives the filtering.** A crossing the policy decides to separate gets a level
difference, and everything already built then behaves correctly.

---

## 4. What makes a crossing want separating

Every input below is already available where `IntersectionConstraint` runs, which is
the point — this is a policy over existing data, not new machinery. It fits the WP-3
rule table as another entry kind.

| input | why | data |
|---|---|---|
| **Hierarchy gap** | The dominant real-world driver. A motorway does not stop for a residential street. | `Weight` ratio, `IsPrimary` |
| **Absolute weight floor** | Nobody builds a flyover between two alleys. | `Weight` |
| **Junction spacing** | Access management: an arterial with a junction every 50 m is a bad arterial. If the heavy road already has one within N m, separate instead. | `GetAngleArray()`, distance along |
| **Crossing angle** | A very oblique at-grade junction is an ugly sliver with bad sightlines. | `Stroke.Angle` |
| **Terrain height difference** | Free separation, per §3. | relaxed junction heights |

The angle input is not a new idea in this codebase — it is a **finished thought that was
abandoned**. The original `PointNearStrokeConstraint` computed `angleVice` and
`angleVersa` and then discarded both behind `if (true || ...)`, with the comment:

> *"We might want to check here, if it is perpendicular to the stroke as opposed to
> parallel. If it is perpendicular, we might be able to keep it, it might be a
> meaningful route."*

WP-2b removed the dead operands but recorded the intent. This is where it belongs.

---

## 5. Suggested sequencing

**Phase A — 3D cities, no bridges. *Done.*** Sample, relax, conform. Every cluster changes
and caches are invalidated once. No crossing policy at all: shared junction heights keep
the network consistent, so there is nothing to decide. This is the big visual win and
it is independent of everything in §4.

**Phase B — crossing policy.** Terrain difference first (it is free and it is the most
natural-looking), then hierarchy, then spacing and angle. Each is one predicate in the
rule table, each can land separately, and the V2 fingerprints gate them.

**Phase C — structures.** Deck undersides, edges, piers, abutments where a viaduct
stands clear of the ground. Purely visual, and deliberately last: a floating slab is
unfinished, not wrong.

**Blocks, which Phase A did have to solve.** See §7c: a quarter is now a tilted planar
pad fitted to its own corner junctions, and everything standing on it reads that same
plane.

---

## 6. What landed, and what it cost

Steps 1–3 of the staging below are in. Deliberately inert: with the flag off, the V1
network baselines, the geometry baselines and all 200 TALE tests are unchanged.

| step | state |
|---|---|
| 1 — height seam, flat default | **done.** `IStreetHeightSource`, `FlatStreetHeight`, `StreetHeightSources.For` |
| 2 — flag to skip flattening | **done.** `joyce.DisableClusterFlattening` |
| 3 — terrain source | **done.** `TerrainStreetHeight`, cached per junction |
| 4 — gradient relaxation | **done.** `GradeRelaxer`, `GradePolicy`, `RelaxedStreetHeight` |
| 5 — ground colliders per stroke | **done.** `IsNeededFor(stroke, groundIsFlat)`, floor plane suppressed, walking height follows |
| 6 — the ground conforms to the roads | **done.** `ClusterConformElevationOperator`, `StreetHeightField`, and a sampling layer for `TerrainStreetHeight` (§7d) |

Three things worth recording.

**The flattening operator also computes `AverageHeight`.** `ClusterBaseElevationOperator`
sets `_clusterDesc.AverageHeight` at line 38 and only then flattens. Nearly thirty sites
across streets, quarters, buildings, navigation and TALE read that field as "the height
of the city", so unwiring the operator would put every city at zero. The flag therefore
skips the height *write* and keeps the average. The biome write stays too — "this is
city" is true whatever shape the ground has.

**All street height already funnelled through three expressions**, so the seam was a
small change rather than a rewrite, and `_shearOntoSlope` needed no change at all: it
never knew whether a height difference came from a deck or a hill.

**The physics floor plane is gone when the city follows terrain** (step 5). A flat city
still gets one plane per fragment - cheap, complete, and exactly right because every
street really is at that height. A terrain-following city has no height to put one at, so
each street carries its own collider instead. Emitting both would be worse than either:
the plane would cut through the roads it was meant to replace.

---

## 7. The junction seam — found by the step-1 tests, now fixed

`_shearOntoSlope` gave every vertex a height from its projection onto the stroke's
**centreline**. A junction's corner points are not on the centreline. At an oblique bend
one corner sits well before the junction centre and its partner well after it — measured
axial positions of **0.858 and 1.142** of the stroke length at a 15° bend, on a 160 m
stroke.

So each of the two strokes meeting at a junction read a *different* height at a corner
both of them owned, and the road split open. Measured worst case **1.8 m at an 8 %
grade**, scaling linearly with gradient.

It had never fired because it needs `hA != hB` **and** a bend. At a straight junction the
corners are pure lateral offsets and project to exactly 0 and 1, and every ramp
`OverpassBuilder` makes is straight. That is also why `RampGeometryTests` could not see
it: its linearity assertion computes `along` the same way the implementation does, so in
this one respect it restates the implementation rather than checking it. Fourth instance
of that pattern in this project.

**The fix.** The caller already lays a stroke out in three parts — a wedge filling the A
junction up to `damax`, the carriageway, and a wedge filling the B junction from `dbmin`.
Those two bounds are exactly the junction footprints, so the pass now takes them and
holds each footprint flat at its own junction's height, spreading the rise over the
carriageway between. A flat cap and a flat footprint meet exactly, and two strokes
sharing a junction now agree there by construction.

Ramps are **bit for bit unchanged**, which is the neat part: at a straight junction
`damax` is 0 and `dbmin` is the full length, so the reparametrisation is the identity.

The slope normal is taken over the run that actually climbs rather than the plan length,
or a road lights as though it were shallower than it is. Every vertex including the flat
wedges keeps that normal, so shading stays continuous across the road instead of creasing
at the junction line.

Covered by `TwoStrokesAgreeOnTheHeightOfTheJunctionTheyShare`,
`TheJunctionCapMeetsTheStrokesThatEndThere`, `TheRoadIsFlatWhereItMeetsABentJunction`,
`HeightRisesMonotonicallyAlongABentStroke` and `TheSlopeNormalMatchesTheGradientOfTheSurface`.

---

## 7a. Gradient relaxation (step 4)

`GradeRelaxer.Relax(strokes, heights, policy)` is a pure function — no terrain, no
fragments, no engine — so it is tested exhaustively and cheaply. `RelaxedStreetHeight`
wraps `TerrainStreetHeight` and runs it once over the whole cluster, because relaxing one
junction moves its neighbours: there is no per-junction answer until the network settles.

Four decisions worth keeping:

- **Only the excess comes off.** Correcting to the limit rather than to flat is what lets
  a city keep the shape of the ground it stands on. Relaxing all the way to zero also
  satisfies "every grade is now legal", so a test asserting only that cannot tell the two
  apart — a mutation proved it, and `TheCorrectedGradeStopsAtTheLimitRatherThanGoingFlat`
  now closes it.
- **A junction resists by the heaviest street on it**, and a stroke's correction splits
  inversely to its two ends' resistance. That is why arterials stay flat and side streets
  fall away from them, and it is a policy over `Stroke.Weight`, which already carries the
  hierarchy.
- ⚠️ **~~Jacobi, with one damping divisor for the whole graph.~~ SUPERSEDED 2026-09-06 —
  see Phase B §12.** The original text read: *"Per-junction damping works just as well
  against oscillation, but then the two ends of a stroke are divided by different numbers,
  the equal-and-opposite pair stops cancelling, and the network creeps uphill. Measured
  1.85 m of drift on a 50 m ridge before the change; a single divisor leaves only the
  weighting able to move the overall level, which is intended."* Every clause of that is
  still true — per-junction damping was re-measured and does creep, by up to 1.27 m of mean
  height on a small city — **and the whole argument was moot, because the sweep it defends
  never finished.** It needed 82 to 1106 sweeps against a budget of 32, so every
  terrain-following city in the game was built on an unconverged relaxation with 8 to 743
  strokes still steeper than their own weight permits. The pass is a **successive
  projection** now: each over-limit stroke is corrected as it is visited, to exactly its
  limit, which cannot overshoot and therefore needs no damping divisor at all. It settles
  in 11 to 80 sweeps against a budget of 256. The cost is that the answer now depends on
  the (fixed, `Sid`) order strokes are visited in.
- **A stroke with no starting height is reported, not skipped.** Silently skipping would
  leave exactly the unbuildable grade this pass exists to remove, with nothing in the log.

Flat in, flat out: every stroke of a flat network is already inside any grade limit, so
nothing is computed and the ground path cannot move.

**Note for whoever writes tests here.** A `StreetPoint`'s `Id` *changes* when it joins a
`StrokeStore` — the constructor hands out a provisional id and the store replaces it with
a network-local one. Keying a height table before `AddStroke` therefore keys it on a stale
id, the relaxer finds nothing, and the test silently does no work. It fails only
sometimes, because the provisional counter is static across the whole test assembly and
whether the two ids coincide depends on what ran first. That is how the star-junction test
was flaky for one run.

The grade numbers live in `GradePolicy` rather than in `models/nogame.streets.json`, only
because that file's parser refuses unknown fields by design. Moving them out is a
follow-up.

---

---

## 7b. Making it drivable (step 5)

Three changes, and one bug that stopped being dormant.

`DeckCollider.IsNeededFor(stroke, groundIsFlat)` — a stroke needs its own collider when
it leaves the ground **or** when there is no single height a floor plane could sit at.
The floor plane is emitted only in the flat case, so exactly one of the two mechanisms
covers any given city.

**The collider loop's missing fragment filter.** The operator runs once per fragment
overlapping a cluster but walks the whole cluster's stroke store, so every per-stroke
loop needs the same "only if this stroke's A point is in this fragment" guard the mesh
loop has always had. The collider loop was written without it. Harmless while it only
ever emitted for raised decks and no shipped ruleset makes any; a pile of duplicate
statics the moment ordinary streets need colliders.
`StreetFragmentOwnershipTests.EveryPerStrokeLoopIsFilteredToItsOwnFragment` scans the
source so the next such loop cannot be written without one.

**`ClusterDesc.GroundHeightAt(position)`** is the one place "where is the ground" is
answered for anything that moves. Flat city, the average - exactly, since the terrain
really has been ironed to it. Otherwise the terrain under the point. Deliberately NOT
the street surface: streets are relaxed to buildable gradients, so they cut into hills
and stand proud of dips, and the two converge only once a corridor-conforming pass (§2c)
rewrites the ground along the roads. Where a caller has a `StreetPoint` in hand -
`GenerateNavMapOperator`'s car lanes, `SpatialModel`, `TalePopulationGenerator`, the
junction annotations - it asks the height source instead and gets the exact answer.

`ClusterDesc.StreetHeightSource` is double-checked rather than lock-guarded, because
`WalkController` now reaches it every frame and taking the cluster lock there would
contend with street and quarter generation for a field written once.

**Junctions get no collider of their own.** Each stroke's box spans junction centre to
junction centre, so the boxes of the streets meeting at a junction all reach its middle
and overlap. The outer corners of a wide junction are the gap that leaves. *Closed by
"The junction cap gets a slab" below.*

### The ship hovers; it does not rest

`HoverController` holds the player's ship `ClusterNavigationHeight` (3 m) above a single
ground sample at its centre, driven by a velocity servo. Two consequences worth having
written down. (Since *The ship asks the physics world what it is over* below, that sample
is a floor rather than the whole answer — a downward raycast can raise the target onto a
built surface, and never lower it.)

**The 3 m clearance is what masks uneven ground.** The sample is one point, so a ridge
the centre misses is not seen at all; the clearance absorbs most of what would otherwise
be an intersection, and the ship reads as levitating. Sampling around the hull and taking
the highest would fix the clipping, and was **deliberately not done**: it raises the
effective hover height over any uneven ground, and every constant in that controller is
tuned against the current single sample. Not worth the retune for the clipping it buys.

**The division of labour is: physics for what is built, distance-over-ground for the
terrain.** Streets, ramps, decks, quarter floors and buildings all have colliders, so the
solver owns them. The terrain has none — outside a city the hover loop *is* the collision.

That only works if the hover loop does not overrule the solver, and it used to: it
assigned `Pose.Position.Y` outright on every frame the ship was below the sampled ground,
which no contact can argue with. It drove straight through a deck, and in a
terrain-following city it hauled the ship out of every road cutting it entered — a
cutting being below the ground beside it by definition. That is now a force, plus a
rescue for the one case forces cannot recover from: below the ground **and falling**.
Both conditions are needed. Depth alone catches a ship legitimately parked in a cutting;
falling alone catches it mid-bounce.

Note this changes the default flat path too, mildly: the ship may now dip below its hover
height for a few frames rather than being snapped back. In a city the fragment floor plane
catches it 1 m down; outside one the servo does.

**Not covered by a test.** `HoverController` needs a booted engine and a physics
simulation, and `nogameCode` has no test harness — the existing drift tests reach it by
scanning source, which suits a cross-cutting rule and not a tuning constant.

**The player's car was missed first time round, and that is what the drift test is for.**
`HoverController` does not rest the car on anything - it drives towards
`Loader.GetNavigationHeightAt` and hard-sets Y when it falls below - so the per-street
colliders never entered into it and the car sailed over the hills at a constant altitude,
with nothing failing and nothing in the log.
`ClusterGroundHeightTests.OnlyKnownSitesAssumeACityIsFlat` now scans both source trees and
fails on any read of `AverageHeight` outside a listed set, each entry carrying its reason.
It fails in both directions: an entry that stops matching is a converted subsystem whose
to-do was never struck off. Verified by mutation - reverting exactly the car bug fails it.

The list doubles as the outstanding work: quarters and everything traced on them
(quarter floors, buildings, trees, shops, `SpatialModel` estates,
`QuarterLoopRouteGenerator`), and the intercity network, which spans clusters and has its
own elevation operator.

**Not covered by a test:** that the floor plane is suppressed when the ground is not
flat. It is a one-line condition inside code that needs a fragment and a physics
simulation to run; the per-stroke decision either side of it is tested, the suppression
itself is not.

### When the ship does touch, it slides

Reported from play: *"when the car is touching ground, it is high friction and isn't
realistically capable to move. In the position where it is kept hovering it looks
better."* Hovering is the wanted state; contact was the broken one. Two mechanisms, and
the arithmetic decides between them.

**The hover height and the road disagree, and the disagreement is signed.** The hover
loop aims at `ClusterDesc.GroundHeightAt` + `ClusterNavigationHeight` — terrain + 3 m —
while the surface under the ship is `StreetHeightSource.GroundHeightAt(junction)` +
`CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE` — relaxed street + 2 m. `GradeRelaxer` takes only
the excess gradient off, so on ground steeper than 5–14 % the road cannot follow it: over
a 50 m stroke on a hillside rising 10 m, an arterial limited to 5 % may climb 2.5 m, and
the remaining 7.5 m becomes cut at one end and **fill** at the other. Wherever the fill
exceeds 1 m the road stands ABOVE the height the hover loop is aiming at, and the loop
then does the worst possible thing: it commands a descent, into the road, for as long as
the ship drives along it. In a cutting the sign flips and the ship hovers clear — which
is the state that "looks better", and is the same state a flat city is always in.

**Friction was 1.0 for every pair in the world**, from the Bepu demo the narrow-phase
callbacks were copied from. A body pressed onto a surface resists tangentially with μ
times its normal load, and here the numbers cross: the descent command was a constant
`LevelDownThrust` = 16 m/s, so a ship held above its target carried a sustained normal
load of 500 kg × 16 m/s² = 8000 N, against a maximum forward thrust of 500 kg ×
`LinearThrust` × 255/256 = 7470 N. Friction beat the engine. That is not "sticky", it is
immobile, which is exactly what was reported.

Both were fixed, because they fail in different places.

- **`engine.physics.HoverHeightServo` makes the command asymmetric.** Climbing keeps full
  authority — the terrain has no collider, so being slow to rise is being inside the hill
  — but descending is trimming and is now proportional to the height error, saturating at
  `LevelDownThrust` only beyond 2.4 m. A surface standing 1 m proud is leaned on at
  6.7 m/s instead of 16, half a metre proud at 3.3. It also ends the undershoot: with a
  constant command the ship was only told to stop descending once it had ARRIVED, and
  sank 13 cm past its own hover height each time; proportional, it arrives.
- **Friction is a property of the bodies now.** `CollisionProperties.Friction` defaults to
  1.0, so every NPC, static and piece of debris in the world is resolved exactly as
  before; the pair takes the LOWER of the two, so a body that declares itself slippery is
  slippery against everything. The player's ship declares 0.05 — it is a hover vehicle
  with nothing to grip, and `HoverController` already does the work a tyre would by
  cancelling the part of the velocity that is not along the nose.

Neither removed the cause, and the report came back: *"I still feel the car 'sticks' to
some street, does not hover over it. How would it know the height of the street at the
probe point to have the car hover?"* — see the next section, which fixes that.

**Deliberately NOT fixed: the ship's collision body**, which `HoverModule` documents at
length as a cylinder of zero length — `BB.Y - BB.Y` — and which was corrected once (#48)
and reverted (#49). It is relevant here: a zero-height cylinder is a flat disc of radius
1.4 m, and it rests on a road with its whole face, which is the largest contact manifold
and the most friction leverage the shape could possibly offer. It is still not worth
touching. Every constant in the hover controller has been tuned against that disc, the
angular runaway it was blamed for was never demonstrated, and this fix does not depend on
the shape either way.

**What is and is not covered by a test.** The command is arithmetic and is tested, and so
is the closed loop the ship flies: every term touching its vertical velocity is a constant
in `HoverController` with no dependency on the world, so `HoverHeightServoTests` integrates
exactly those terms and catches both the undershoot and the shove. Contact resolution
itself needs a running simulation and is not covered; what stands in for it is
`PairFrictionTests`, which pins the default, the combination rule, and — by scanning source,
since neither site is reachable from a test — that the callback still derives the
coefficient from the bodies and that the ship still declares one.

**Still open, deliberately:** the `damax > dbmin` branch — two junction footprints
overlapping on a very short stroke — returns before the shear, so those four vertices stay
flat at the A end's height. Harmless while everything is flat; over terrain it is a small
mis-heighted stub at a very short stroke, and it wants its own decision rather than being
guessed at here.

### The ship asks the physics world what it is over

The two mechanisms above made contact *benign*. They did not make it *rare*, because the
ship was still being commanded to fly below the surface it was standing on, and the
report came back accordingly. The mechanism the report named is the fix, and it already
exists in the tree: **the walking player finds the floor with a downward raycast**
(`WalkController`, the cast from head height), and there was never a reason the ship
could not ask the same question.

`HoverController._probeSurfaceBelow` casts straight down from `SurfaceProbeAbove` = 2 m
over the ship, `SurfaceProbeBelow` = 24 m deep, and reports the top of the nearest
surface. `engine.physics.API.RayCastSync` takes the simulation lock itself, so it is safe
from the logical thread and must not be wrapped in another. It is one ray per frame for
one entity, against a controller that already casts several for the walking player. The
ray starts *above* the ship for the same reason `WalkController`'s starts at head height:
a ray beginning inside the deck the ship is standing on begins inside a convex shape and
reports nothing.

**It is an addition, not a replacement, and that is the whole safety argument.** The ray
sees things with COLLIDERS. The terrain has none — `Fragment._createGround` adds no
physics at all — so over open country, off the edge of the world, and over any part of a
city that was never built on, the ray reports nothing and the answer has to be the
terrain height that has always been flown there. So `engine.physics.HoverSurfaceProbe`
combines the two with a **maximum**: a built surface may raise the target, never lower
it. That also settles the cutting, where the road is *below* the terrain beside it and
taking the ray's answer would fly the ship down into the cutting walls.

> ⚠️ **Superseded 2026-10-31 (KAR-472, owner decision).** The maximum floated the ship
> above the road in every cutting — at **43.8 % of ground-street points** in eight terrain
> cities, median 0.55 m, over 1 m at 10.9 %, worst 10.4 m — and once NPC traffic rode the
> road itself (KAR-470) the player visibly hovered above it. "The cutting walls" are the
> terrain *beside* the road; the ship over the road is between them. The target is now
> `HoverSurfaceProbe.VehicleTargetHeight`: the built surface + `SurfaceClearance` wherever
> the ray finds one, the terrain only over open ground, and the terrain push-up and the
> rescue apply only with nothing built under the ship. The flat-city arithmetic below is
> unchanged.

**The clearance is derived, and a flat city comes out identical.** This is the arithmetic
the change is gated on. In a flat city every drivable surface — the fragment floor plane
(top face at `AverageHeight + CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE`), the quarter floors
(`ClusterStreetHeight`, the same 2 m), a deck collider on a level stroke — is at the same
height, and the existing target is `AverageHeight + ClusterNavigationHeight`. So

    SurfaceClearance = ClusterNavigationHeight - CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE

and `surface + SurfaceClearance` reproduces the old target *exactly*, which makes the
maximum a no-op on every frame of the default game. The tempting alternative — reusing
`ClusterNavigationHeight` as the clearance, since it is the number that says "hover
height" — would raise the entire flat city by 2 m.

**The ray hovers over the world, not over the traffic in it.**
`HoverSurfaceProbe.IsHoverSurface` rejects a body whose `SolidLayerMask` is *only*
moving-kind layers (`Player`, `Npc`, either side's weapons, `Collectable`, `QuestMarker`)
and accepts anything with a bit outside that set. Deliberately not a plain intersection
test: a house declares no mask at all and keeps the default `Layers.All`, which intersects
everything, so an intersection test would reject most of the city. The reason for
excluding NPCs and vehicles at all is the servo's asymmetry — the *climb* keeps full
authority by design, so a pedestrian walking under a parked ship would not nudge it, it
would launch it. Things that move are the solver's business, and a contact is how a hover
ship should learn about something that can walk away. For the same reason a collider with
no properties is accepted only when it is `Static` or `Kinematic`: unlabelled statics are
the city's own fabric (the floor plane and every deck collider are raw statics), while an
unlabelled *dynamic* is a loose object, and hovering over loose objects is a pogo stick.
`WalkController` accepts all three because a player asking whether they are about to fall
genuinely does not care.

The terrain sample has NOT gone away and still owns two things: the one-sided shove and
the rescue both test `heightAtTarget`, not the probed target, because both are about being
inside the hill and only the terrain can say that. A ship standing on a road the probe has
raised the target to is not below anything; it has arrived.

**What is and is not covered by a test.** The combination is arithmetic and is tested —
`HoverSurfaceProbeTests` pins the flat-city identity on the TERM and not merely on the
result, the fill case, the cutting case, the no-hit fallback and the layer filter. The
cast itself and the hit filter need a booted engine and a running simulation and are NOT
exercised; a source scan stands in for them, as it does for the friction sites, and
asserts that the cast is the SYNC one, points down, starts above the ship, rejects the
ship's own body, and still feeds `HoverSurfaceProbe.HoverTargetHeight`.

**Superseded:** the earlier note in this section that the height reference was
deliberately left alone because there is no thread-safe positional road query. That was
true of `StrokeStore` — `GetClosestStroke`/`GetClosestPoint` still take a junction or a
stroke and still share `_tmp*` scratch buffers — and it was the wrong place to look. The
road already exists in the physics world as a collider; asking *it* needs no new
generation-side query and gives the height of whatever the ship is really over, road or
deck or roof. §2c (the corridor-conforming pass) is still worth doing, but it is no longer
what this depends on.

**Still open, deliberately:** the probe is one ray at the ship's centre, so the hover
height still follows a single point and the existing tilt response still reads the
TERRAIN two metres ahead rather than the road. Both are the same trade the single ground
sample has always been — every constant in the controller is tuned against one sample —
and a second ray was not added because nothing in the report needs one.

### The junction cap gets a slab

Reported from play, and it is the gap recorded at the top of this section: *"The car
still is a bit stuck on at least this junction (the surface BETWEEN the individual
branches of a junction)."* `_generateJunction` fills that area with a fan over
`StreetPoint.GetSectionArray()` and the fan had geometry and no collider at all, so
`engine.streets.generation.JunctionCollider` now gives it one — under the same two
conditions and the same fragment-ownership rule as the stroke colliders, so a flat city,
where the fragment floor plane already covers every junction on the ground, emits nothing.

**The diagnosis was half right, and the measurement is why the other half is written
down.** The obvious story is that the wedge between two branches stands on nothing. It is
true and it is smaller than it looks: sampling every cap of the baselines on a grid, the
fraction covered by no stroke box at all is **0.1 % at the median** — three or more boxes
converging on one point really do overlap across most of a junction — though about a third
of junctions have some, and the worst junction of the 3000 m city has **92 m² of cap
standing on nothing**. The bigger half is what the boxes put there where they *do* reach.
`_shearOntoSlope` holds the road MESH flat over each junction footprint and spreads the
rise over the carriageway between, precisely so that the flat cap and the road meet;
`DeckCollider` is tilted across the stroke's whole length, junction centre to junction
centre. So inside a junction the collider climbs while the picture is level, and two
branches of different slope cross there and leave a ridge nothing renders. The cap reaches
**7.6–10.6 m into its own strokes' boxes at the median and 28.4 m at the worst**, and
`GradePolicy` allows 5 % to an arterial and 14 % to an alley: **0.4 m to 4 m** of invisible
step, which is what a ship gets stuck on. A flat slab at the junction's one height wins
wherever a box has climbed above the road.

**The shape is the cap itself, not a disc over it.** A junction is one node with one
height, so a horizontal disc of the cap's own radius needs no orientation and would be the
cheapest thing that could work. Measured, the circumscribed disc is **2.75× the cap's plan
area at the median** (a three-arm cap is a triangle, and a triangle is 2.42× its own
circumcircle by construction), 5.3× at the 99th percentile and **34× at the worst
junction**, where two nearly collinear strokes push a section point 42 m out and the disc
becomes an 85 m pancake. That surplus is an *invisible apron* reaching several metres past
the road onto ground a terrain-following city may have put well below it — the artefact
this change exists to remove, not to introduce. So the slab is a Bepu `ConvexHull` over
the cap's own corners, top face on the road as `DeckCollider`'s is, one hull per junction
per fragment (about thirteen for the largest city in the baselines).

**Fewer than three section points means no cap.** The mesh emits a fan over two section
points and their own midpoint, so both of its triangles are degenerate — which is why
`_generateJunction`'s guard reads "fewer than two" and still draws nothing at two. Nothing
is missing there: two strokes meeting head on hand their surfaces to each other and their
boxes overlap across the junction.

### The stroke collider is the carriageway the mesh draws (KAR-465, 2026-10-25)

Reported from play: *"When driving up a bridge ramp, the player car collides with the
bridge top part."* ⚠️ **The paragraph above had the slab's effect half backwards.** "A flat
slab at the junction's one height wins wherever a box has climbed above the road" — where a
box has climbed above the road the BOX is higher and still wins; and on a branch FALLING
away from the junction the box sinks below the road inside the cap, so the slab's edge, flat
at the junction's height, stands up out of the road exactly where the carriageway leaves the
cap. A ship climbing that branch drives into it. Measured over the seventy shipped cities
with grade separation on: **32 484 street ends with an edge over 0.5 m and 2 812 over 1 m,
48 ramp feet over 1 m, the worst 2.3 m** (a ramp foot at a seven-arm junction). The
obvious suspect — the junction where a ramp meets its deck — **is not it**: every one of the
1 474 deck junctions has exactly two arms (no slab), runs dead straight (bend ≤ 0.21°) and
the two boxes met exactly.

The fix removes the cause rather than the slab: `engine.streets.generation.CarriagewayCollider`
builds each stroke's collider on the four corners `RoadSurface.TryCornersOf` hands the mesh,
at the two junction heights the mesh gives them, so it begins at the section chord at the
junction's height — where the slab begins at the same height — and reaches into no junction
at all. Neither the ridge nor the edge can exist. `DeckCollider` keeps only `IsNeededFor`.

**One prism is not enough, and the number is why it is written down.** Every vertex the mesh
emits lies on one of the two kerbs, each rising linearly from its A to its B corner, and the
mesh joins a left and a right kerb point at the same axial position. Where an end is oblique
the kerbs have different lengths and therefore different slopes, the drawn surface is
twisted, and one convex hull over the four corners bridges above it — **up to 1.8 m**. So
the carriageway is cut into axial slices at every corner's axial position and, where the
kerbs climb at different rates, finer, so that a slice's length times the slope difference
stays under 0.2 m; ends that overlap (the mesh's "a and b ends overlapping" quad) get one
prism over the four corners. Measured: **5.0 prisms per stroke** (was one box), the top
within **4.7 cm of the drawn road at the 99th percentile and 0.17 m at worst, never below
it**, and every branch end meets its slab within 0.1 mm. `CarriagewayColliderTests` pins
it over eight terrain cities. Not a cached artefact: no `DbVersion` bump. Flat city: only
its raised strokes have colliders, and those now end at the section chord too, where the
floor plane (ground) or the neighbouring deck stroke (two-arm deck junction) meets them.

**The height lives in `JunctionCollider.SurfaceHeightOf`, not at the call site**, and that
is the one mutation that survived the first round. Reading `AverageHeight` instead of the
junction's own relaxed height compiles, leaves a flat city bit for bit identical — so every
other test still passed — and floats a pancake at the mean height over every junction of a
terrain-following city, which is worse than the gap it was meant to close.
`ClusterGroundHeightTests` cannot catch it either: the operator is already on that allow
list for its flat floor plane, and the list is per file. The test now compares the slab
against the cap MESH, built by a separate expression in `_generateJunction`, over a sloping
source and with every other junction raised onto a deck — so either side drifting fails.

**What is and is not covered by a test.** The decision, the arithmetic and the cap's
agreement with the mesh are pure and are tested, and the "no slab anywhere in a flat city"
claim is asserted over whole generated cities rather than a fixture. The Bepu emission —
hull construction, the static, its release — needs a booted engine and a running
simulation and is NOT exercised; the fragment-ownership guard on the new loop is held by
the same source scan as the stroke loops, extended to per-junction loops.

**Still open, deliberately:** `DeckCollider` still tilts across the junction footprints
rather than flattening over them the way the mesh does, so under the cap the two disagree
by the same 0.4–4 m. Making the collider follow `damax`/`dbmin` would need those two
numbers, which are computed inside `_generateStreetRun`, and the slab covers the case from
above. Nor is the stroke collider's own height expression routed through a checkable
helper; the same `AverageHeight` mutation would survive there.

### Nav lanes are the NPC height source

Reported from play, with the design steer that fixes it: *"NPCs do not seem to honour
street height. I believe we do not want to afford raycasting for NPCs, so we need to come
up with a linear function for their elevation based on street nodes."*

**That function already existed and was being discarded.** `GenerateNavMapOperator` gives
every car-lane `NavJunction` the height of the `StreetPoint` it *is* — the relaxed street
height, cut and fill included, not a terrain sample near it — and every sidewalk junction
the height of the junction its quarter delimiter belongs to. Lanes measure themselves with
`Vector3.Distance` and split themselves with `Vector3.Lerp`, so interpolation along a lane
is already **linear in the street nodes, at no per-NPC cost and with no raycast anywhere**.
Then `StreetRouteBuilder` gave every waypoint of a route ONE Y, computed once at the
route's start and from `ClusterDesc.GroundHeightAt` — the TERRAIN — so a route across a
hill came out flat.

**The offsets are the trap, and they are why `NavJunction` now carries the ground.**
`Position.Y` is ground + `ClusterNavigationHeight` (3 m), which is the *vehicle* hover
reference; a walker's feet go at ground + `ClusterStreetHeight` (2 m) +
`QuarterSidewalkOffset` (0.15 m). Subtracting one constant to add another is exactly how
two heights drift apart with nothing failing, so the junction stores `GroundHeight` and
each consumer adds its own offset through `NavJunction.NavigationHeightOf` /
`WalkingHeightOf`. Every junction in the engine is now built by `NavJunction.At`,
`NavJunction.Between` or `NavJunction.AtNavigationHeight` — a source scan enforces it,
because an object initialiser sets whichever half its author was thinking about and leaves
the other at zero, which is *invisible*: right position, right route, and every NPC walking
over it dropped to 2.15 m above sea level. Both engine sites were of that shape before.

**The flat-city arithmetic.** A flat city's junctions stand on `AverageHeight` exactly, so
the lane is at `AverageHeight + 3` and the old route height was `AverageHeight + 2 + 0.15`
= `AverageHeight + 2.15`. `WalkingHeightOf(AverageHeight)` reproduces that number, so the
change is inert there — pinned on the term as well as on the value, since a conversion that
was merely close would also pass a test that only compared a waypoint against its own
junction. Reusing `ClusterNavigationHeight` because it is the number that says "how high a
nav junction is" would put every NPC 0.85 m into the air.

**`PedestrianRoute.WaypointFor` is in Joyce because `StreetRouteBuilder` is not.** The test
assembly references `Joyce` and not `nogameCode`, so the piece that decides a waypoint —
the lane end's own walking height, offset 1.5 m onto the right-hand sidewalk — moved into
`builtin.modules.satnav`, where a hand-built chain of lanes over a hill can be walked
directly. A source scan stands in for the call site.

**The two ends of a route are still terrain samples**, and they are the only two: the
walker and the destination are wherever they happen to be, not on a junction. The
destination now samples at the DESTINATION rather than reusing the start's height, which is
the same defect in miniature; so does `GoToStrategyPart`'s straight-line fallback, which has
no lanes to take a height from at all.

**What the other consumers turned out to be.** `NavMeshRouteGenerator` only forwards to
`StreetRouteBuilder`. `TaleEntityStrategy`, `TaleWalkBehavior` and `WalkBehavior` never
touch a waypoint's Y — `SegmentNavigator` lerps between segment positions in 3D, so the
per-waypoint heights flow through on their own. `QuarterLoopRouteGenerator` was already
correct, one `Quarter.GroundHeightAt` per waypoint since §7c. `Route.cs` synthesises a
junction where it truncates the last lane at the target, and that one is now built through
the factory so it carries a consistent ground height.

**Found and NOT changed:** `SpatialModel._computeStreetEntryCandidates` collects pedestrian
lane ENDPOINTS as NPCs' standing points, so a street location's entry candidates carry
`NavJunction.Position` — the *vehicle* clearance, 0.85 m above where a walker stands.
`TaleSpawnOperator` places a spawning NPC there, and `GoToStrategyPart` corrects it on the
first frame it moves, so it is a spawn pop rather than a persistent error. Converting it to
`WalkingHeight` would move NPCs in the default flat city, which this line of work is gated
against, so it wants its own decision.

**What is and is not covered by a test.** The conversions, the split-lane interpolation and
the waypoint are pure and are tested, including that a route over a hill is not flat and
that the same route in a flat city is unchanged. `GenerateNavMapOperator` itself needs a
stroke store, a quarter store and the container and is NOT exercised: dropping
`streetPoint.LevelElevation` from a car junction's ground height survives every test, which
is tolerable only because no shipped ruleset raises a junction off the ground. Putting a
sidewalk junction back on `AverageHeight` does fail, via `ClusterGroundHeightTests`.

---

## 8. What was prototyped first, and how it turned out

The conforming pass (§2c), because it was the only part whose fit with the existing
operator pipeline was genuinely uncertain. It fits, and it needed no new machinery at all:
one more elevation operator at one more layer, plus a `layer` argument at one call site
that `Loader.GetHeightAt` already accepted. See §7d.

What did *not* survive contact was the shape it writes. The corridor was not rejected on
taste; it is not expressible on a 20 m elevation grid, and that is recorded in §2c so
nobody re-proposes it without changing the grid first.


---

## 7c. City blocks are tilted pads (Phase A, blocks)

A quarter, its floor mesh, its buildings, its trees, its shop fronts and the doors NPCs
walk to all used one height for the whole city. `Quarter.GroundHeightAt(v2)` replaces it
with **one plane per block**, least-squares fitted to the heights of its own corner
junctions.

**Why a plane and not a surface following the terrain.** The property that matters is not
that a block is at some plausible height but that *everything on it agrees* about which
height. A plane is exactly reproducible at any point by any caller — the mesh emitting a
corner, the operator placing a house, the TALE model placing a shop door — with no
reference to each other and no shared surface to sample. Nothing else on the table has
that.

**Why tilted and not flat.** A flat pad at the mean is what a terraced hillside city
really looks like, and it was the first candidate. It steps at every block edge by up to
half the fall across the block, and nothing renders that step — you would drive off a
street into a wall that is not there. Tilting removes the step.

**What §7c originally claimed here, and what is true instead — see §7e.** It said the
block meets the streets around it "to within the fit residual, which is zero whenever the
corners happen to be coplanar". Measured, the corners are **never** coplanar on a slope:
a block's corners are section points displaced from their junctions by different amounts
in different directions, so even an exactly planar hillside gives a residual of 0.02 m at
the median and 1.66 m at the worst corner of the 3000 m city. The block's **floor** no
longer reads the pad at its boundary for that reason; the pad is what the block's
*interior* stands on, which is where the buildings are, and there the two still agree —
exactly at the centroid, by construction.

**Measured before deciding, not assumed:** `TriangulateNonPlanarTests` pins what LibTess
does with a non-coplanar outline — every vertex keeps its own height, no vertices are
invented, and naming the sweep normal changes nothing. That was run first, because it
decided whether a non-planar block floor was even on the table. It is not needed for the
plane, and it is kept because it is the evidence for the choice.

**Traps worth keeping.**

- The flat path **short circuits before the fit**, because a least-squares plane through
  equal heights does not reproduce its input bit for bit. From ten corners up, 20.1 comes
  back as 20.1000022. The whole line of work is gated on the flat path being untouched.
  A four-corner test fixture cannot show this — with four, or even seven, the
  sum-then-divide happens to round-trip and a version with no short circuit passes.
- Corners **collinear in plan** cannot determine a tilt, so the fit falls back to their
  mean rather than solving a singular system.
- `Estate` gained a back-reference to its `Quarter`, set in `AddEstate`, so that anything
  standing on an estate rather than a block — a polytope, a tree — can find the pad.

**Deliberately still on the average:** `GenerateShopsOperator`'s intensity sample. It is
a probability-field *coordinate*, not a position, and feeding it the terrain would make
which shops exist depend on the ground under them — a generation change, and not one
this work is about.

---

## 7d. The ground conforms to the roads (§2c, done)

`ClusterConformElevationOperator` grades the city site toward the street height field, so
that a road sits on ground rather than slicing through the hillside it crosses and
standing proud of the dip it spans.

### The layer, and why it sits below intercity

The cycle dissolves through the existing layer mechanism — see §2c for the stack. The
conforming operators register under `ClusterConformElevationOperator.Layer` =
`/000000/000150`, one per cluster, and `TerrainStreetHeight` samples **that same constant**
rather than `TOP_LAYER`. One constant for both halves on purpose: a layer string is read
as "the first layer strictly below this one", so the registrations sorting *after* it and
the flattening layer sorting *before* it are the two facts that make "streets read
unconformed ground" true, and splitting them into two spellings is how that stops being
true without anything failing to compile.

**Below `/000200/intercityTrails`, not above.** `IntercityTrackElevationOperator` hard-sets
the terrain to its line's own constant height along a narrow band. That is an absolute
override and not a shape a city may smooth away — and keeping intercity last also means
its relationship to the city terrain is exactly what it has always been: it overwrote the
flat plateau before, and it overwrites the graded site now.

**The recursion terminates, and the layer is why.** The operator needs
`clusterDesc.StrokeStore()`, which triggers street generation, which samples junction
heights — but through `TerrainStreetHeight`, which reads strictly *below* the conforming
layer and therefore reaches flattening and the base grid and stops. The search
`Cache._getNextFactoryEntryBelow` runs is a strict descent through a sorted list, so even
where two cities overlap, the higher-keyed one may read the lower-keyed one's conformed
ground and never the reverse. And `ClusterDesc._triggerStreets_nl` returns immediately once
the cluster has left `Created`, so the one remaining re-entry — a cluster operator that
reads `TOP_LAYER` while the cluster is still generating — bottoms out at depth two.

### What it writes

For each elevation sample, `StreetHeightField.TryHeightAt` answers with the streets'
opinion and how strongly they hold it, and `Blend` moves the terrain that far:

- **Kernel: smoothstep, `t²(3 − 2t)` with `t = 1 − d/R`.** Zero derivative at *both* ends.
  At the far end the graded ground meets untouched terrain tangentially instead of
  creasing along a circle around every street; at the near end the road sits in a flat pad
  rather than on the apex of a tent. On this grid a crease lands on a single row of samples
  and reads as exactly the terracing the corridor was rejected for.
- **Radius: three elevation cells, 60 m.** A property of the *grid*, not of roads. Below
  about two cells there are no samples inside the falloff to carry a ramp and what comes
  out is the step again; and a skirt of a few tens of metres is a plausible batter for the
  couple of metres of cut and fill `GradeRelaxer` leaves behind, so three is not merely the
  smallest number that works. It is expressed in cells, so that refining the grid inside a
  city has to come past it.
- **A weighted mean of the streets in range, not the nearest one.** Nearest-wins jumps as
  the winner changes and that seam runs down the middle of every block. Two strokes meeting
  at a junction agree there by construction, so the mean is exact where it matters most and
  only smooths between streets that genuinely differ.
- **The influence is the LARGEST single weight, not the sum.** A sum exceeds one wherever
  streets are dense and would have to be clamped, which puts a hard edge wherever the clamp
  starts biting; the largest weight is already in [0, 1] and reaches 1 exactly on a road.
- **The target is the ground height under the junction, with no offset.** That is the
  quantity §7b said the two would converge on: after this pass `ClusterDesc.GroundHeightAt`
  (the terrain) and `IStreetHeightSource.GroundHeightAt` (the relaxed junction) agree near
  a road, so pedestrians, quarter pads and street surfaces stop disagreeing by the cut or
  fill.

**Only the height is written.** `ClusterBaseElevationOperator` wrote `Biome = 1` across the
city rectangle below, and that still means "this is city" whatever shape the ground has.

**Determinism.** Strokes are iterated in `Sid` order, as `GradeRelaxer` does, so the
floating point addition order is fixed; the field is built once per city from the *whole*
stroke graph rather than from the strokes overlapping the fragment being computed, so two
neighbouring fragments cannot disagree along their shared edge and a fragment recomputed
after a different set of neighbours comes back bit for bit identical.

**Cost.** One AABB rejection per stroke per elevation sample, on a box already grown by the
radius: 441 samples per fragment × the cluster's stroke count. For the largest city in the
baselines (3000 m, 1875 strokes) that is about 830 000 four-comparison rejections per
fragment, a few milliseconds, once, at generation time; a 500 m city has 29 strokes and it
is not measurable. Deliberately *not* `StrokeStore.GetClosestStroke`/`GetClosestPoint`,
which take a junction or a stroke rather than a position and share `_tmp*` scratch buffers.

### A sample-placement bug, found and fixed here only

A segment carries `GroundResolution + 1` samples spanning `FragmentSize`, so the step is
`FragmentSize / GroundResolution` and the last sample sits on the far edge — which is
exactly the spacing `CacheEntry.GetElevationPixelAt` reads them back at.
`ClusterBaseElevationOperator` and `IntercityTrackElevationOperator` both divide the span
by the sample *count* instead, placing every sample about five percent short and restarting
the error at each fragment. **They were left alone**: each writes a constant inside a
rectangle, so the only consequence is a city boundary ragged by a sample width, and fixing
them would move the flat-city baseline. Here it would have put a step in the graded ground
along every fragment seam, so the conforming pass uses the correct spacing.

### What is and is not covered by a test

`StreetHeightField` is pure — a list of segments, a height at each end and a distance
falloff, with no terrain, no fragments and no engine — so the kernel, the blend and the
positional query are tested directly, including the determinism of the iteration order.
The write itself is tested through an extracted `Grade` that takes only elevation segments.

**The flat default path is proved, not asserted**, twice over: the operator is not
registered at all unless the flag is on (`GenerateClustersOperator`, scanned for), and the
operator short-circuits on `IStreetHeightSource.IsFlat` before it touches `StrokeStore()`,
which a test drives with a fake elevation provider and asserts hands every field of every
pixel through unchanged.

**The operator also checks its own AABB**, which the "first layer below" search would
normally do for it. `Cache.ElevationCacheGetAt` runs the TOP layer's operator for *every*
fragment in the world with the intersection test disabled (`if (true /* || …intersects */)`),
and this is the top layer in any world with no intercity network registered above it —
without the check, the first fragment loaded anywhere would generate a city's whole street
graph to grade ground a kilometre away from it. Covered by a test using a *non-flat* source,
so the flat short circuit cannot be what passes it.

**Not covered:** `ElevationOperatorProcess` on a terrain-following city, which calls
`StrokeStore()` and therefore generates a whole city and needs the `I` container, the
engine and the elevation cache; and the layer *resolution*, which lives in the
process-global `elevation.Cache` singleton that a test may not register operators into
without leaking them into every other test in the assembly. Source scans and a direct test
of the three string comparisons stand in for those.

### Still open, deliberately

- **The grid inside cities is still 20 m.** Real cuttings and embankments want a finer one,
  and that is the change §2c now says must come first.
- **The residual.** Within the radius the ground is the streets' weighted mean, so where two
  streets genuinely differ the ground splits the difference rather than meeting each of them
  exactly. That error is bounded by the *variation* between neighbouring relaxed streets,
  where the error before this pass was the whole cut or fill.
- **The two sibling operators' sample placement**, above.
- **`ClusterBaseElevationOperator` still writes `aver + 1.5`** for the flat path while
  `GroundHeightAt` returns `aver`. The flat path papers over the 1.5 m with `IsFlat`, and
  untangling it would move the flat baseline for no visible gain.

---

## 7e. The kerb (block boundaries meet the road exactly)

Reported from play of a terrain-following city: *"sidewalks still hover in the air and/or
are in the ground."*

There is no separate sidewalk geometry. `GenerateClusterQuartersOperator` extrudes the
block polygon up by `MetaGen.QuarterSidewalkOffset` (0.15 m); the **top face is the
pavement and the sides are the kerb**. So the block's outline *is* the kerb line, and its
height has to be the road's height there.

### The pairing, which is what was wrong

`QuarterGenerator` traces a block as a ring of **edges**, and the two halves of a
`QuarterDelim` belong to **different junctions**:

- `StreetPoint` is the junction the edge *leaves* (`spCurr`), and `Stroke` runs from it;
- `StartPoint` is a section point of the junction the edge *arrives at* (`spNext`) — the
  block's corner, offset outwards by roughly half a carriageway.

Everything that wanted "how high is this corner" paired `StartPoint` with `StreetPoint`,
so a corner took the height of a junction **at the far end of a whole street**. Measured
over the generated cities, that is **70–97 m away at the median and 135 m at the worst**,
against **7–12 m** (46 m worst) for the junction the corner really stands on; and
**2936 of 2936 corners** across four cities are a section point of the *next* delimiter's
junction and of no other, so there is nothing marginal about it.

What it does to the kerb, measured over `seed000`/1500 m and `Yelukhdidru`/3000 m with the
relaxed street heights the game uses:

| terrain | kerb range | corners with the pavement **below** the road |
|---|---|---|
| flat | 0.15 m exactly | 0 % |
| plane, 1 % | −1.12 … +1.47 m | 41–45 % |
| plane, 5.8 % | −7.21 … +7.86 m | 48–49 % |
| rolling, 30 m at 600 m | −20.7 … +20.7 m | 49 % |

Both engine sites were of that shape: the block pad's least-squares fit, and — added one
commit earlier — the **sidewalk `NavJunction`**, which is where an NPC's feet go. So the
pavement and the walker were consistently wrong together, which is why neither showed up
as a disagreement.

`QuarterDelim` now carries **`CornerStreetPoint`**, written together with `StartPoint` by
`SetCorner` (the two cannot be set apart — `StartPoint` is `get; private set;`), and a
source scan forbids taking a height from a delimiter's own `StreetPoint`.

**Superseded by §7i.** That was a workaround for a delimiter that straddled two edges. §7i
fixes the delimiter itself: `StreetPoint` *is* the corner's junction now, `CornerStreetPoint`
and the source scan are gone, and the description of the two halves above holds only for the
code as it stood before that.

### Snapping the boundary, and what it costs

Fixing the pairing is not enough on its own. The pad is a **plane** through corners that
are not coplanar, so it still answers at a corner with a fit residual — measured, 0.02 m
at the median, 0.36 m at p99 and 1.66 m at the worst corner on a 5.8 % plane, which still
inverts the kerb at 5 % of corners. So the floor's boundary takes
`Quarter.CornerGroundHeightAt` — the corner's own junction height, exactly — and the kerb
is exactly `QuarterSidewalkOffset` everywhere. The outline is therefore non-planar;
`TriangulateNonPlanarTests` already pins that LibTess keeps every vertex's height and
invents none, and `ExtrudePoly.BuildStaticPhys` builds convex hulls.

**The trade, stated rather than assumed.** `Quarter.GroundHeightAt` — the pad — is still
what buildings, trees, shop fronts and TALE doors stand on, and it is no longer exactly
the floor. It costs nothing where it matters: the fit is parametrised about the centroid
of the corners, so the plane **at the centroid is the mean of the corner heights
identically**, and a triangulation of those same corner heights reads the mean there too.
Measured over whole cities the difference at the centroid is 0.0000 m. The pad and the
floor part company at the **kerb**, where nothing stands, by the residual above, and
coincide in the **middle of the block**, where everything does. §7c's claim that everything
on a block agrees is weakened exactly that far and no further.

### The flat city

Untouched, and by two independent routes. `Quarter.GroundHeightAt` short-circuits on
`IsFlat` before the fit, and `FlatStreetHeight.GroundHeightAt` returns `AverageHeight`
itself — so `CornerGroundHeightAt` and the old pad read give the same float, and every
corner of every block still comes out at `AverageHeight + ClusterStreetHeight`. Asserted
over whole generated cities with an average that has no exact binary form.

### Covered, and not

The kerb, the pairing, the outline's plan geometry and offset, the sidewalk junction's
height and the flat city are all asserted against **real generated cities**. The mesh
emission and `BuildStaticPhys` need a fragment and a physics world and are not exercised;
`FloorOutlineOf` and `SidewalkJunctionFor` were hoisted out of them for that reason.

### Found and NOT fixed

- **The delimiter's `Stroke` and `StreetPoint` are off by one from the edge its corners
  span.** *(Fixed, see §7i — where the measurement also corrected the list of consumers:
  `GenerateShopsOperator` reads only `StartPoint` and was never a consumer of the pairing,
  and no shop front moves. `CornerStreetPoint` folds back into `StreetPoint` there.)*
- **`GenerateNavMapOperator` files each sidewalk corner under `delim.StreetPoint.Id`** for
  crossing generation. *(Fixed, see §7h — where the measurement also corrected this
  description: no crossing lane was actually drawn between the wrong corners, because the
  crossing loop re-derives them by position. Only the emission order moved.)*
- **No deck elevation term** in the block floor. Blocks are traced on the ground only
  (`QuarterGenerator.Generate` skips a non-zero start level), asserted rather than assumed.

---

## 7f. The satnav guideline is on the road (pre-existing, unrelated to elevation)

Reported from play: *"Navigation guideline … is a bit off street."*

`LocalPathfinder._transportType` defaulted to `TransportationType.Pedestrian`, and
`builtin/modules/satnav/Route.cs` named no type at all — neither for the pathfinder nor for
either `TryCreateCursor`. So the route the **player** follows, in a hover ship, was planned
over the **pedestrian** network: the sidewalk lanes that `GenerateNavMapOperator` traces
round every block from the quarter boundaries. The guideline ribbon is centred on whichever
lane the route used, so it has always been drawn on the pavement. Nothing about this is
elevation; it predates all of Phase A.

**The default is gone rather than corrected.** A default that is right for one of two
networks is how this happens again, and there is no answer that is right for both. So
`LocalPathfinder`, `NavCluster.TryCreateCursor`, `NavClusterContent.TryCreateCursor`,
`satnav.Module.CreateRoute` and `Route` all take the type as a required argument, and
`engine.quest.ToSomewhere.TransportType` is `required` — a new quest navigation target
cannot compile without saying which network it is for. All four shipped sites sense the
player through `MainPlayModule.PhysicsStem`, the hover ship's own physics name, so all four
are `Car`.

**Both halves must be given the same type**, and getting that wrong is worse than it looks:
`NavClusterContent.TryCreateCursor` returns `Nil` rather than a lane of the wrong kind, so a
pedestrian cursor into a car A* does not route badly, it finds no route at all.

### `RoutePlan`, and the survivor that produced it

`Route.Search` hops onto the engine's logical thread, so nothing in it was exercised.
Mutation testing found it: putting `TransportationType.Pedestrian` back at the two
`TryCreateCursor` calls — the defect, in its exact original location — passed the entire
suite. So the planning moved into `builtin.modules.satnav.RoutePlan` (two cursors, the A*,
and the truncation of the last lane at the target), which needs only a `NavCluster` and is
tested end to end over a fixture with a car lane and a pavement lane on the same street.
`Route` keeps the thread hopping and one line, which is scanned for.

The truncation went with it and gained its first test on the way.

**Deliberately unchanged:** `TransportationTypeFlags`'s parameterless constructor still
defaults to `Pedestrian`, and `NavLane.AllowedTypes` still initialises through it. That is
"what may use this lane", a different question, and both engine emission sites pass the
type explicitly.

---

## 7g. The satnav guideline lies on the road (pre-existing, unrelated to elevation)

Reported from play: *"Navigation guideline is hovering in the air."* Arithmetic, and wrong
in the flat game too.

`ToSomewhere._onJunctions` built the ribbon quads at `nl.Start.Position`, which is
`NavJunction.GroundHeight + MetaGen.ClusterNavigationHeight` — **3 m, the vehicle *hover*
reference, not a surface** — and the parent transform then took a flat `0.5f * UnitY` off.
Net: ground + 2.5 against a road surface at ground +
`CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE` = ground + 2.0. Half a metre, always.

The 0.5 was almost certainly a z-fighting margin. It was applied to the wrong base, so it
became a floating ribbon instead of a lift.

`builtin.modules.satnav.RouteRibbon` now owns the arithmetic: `SurfaceHeightOf` starts from
the junction's `GroundHeight` — which is exactly why `NavJunction` carries the ground rather
than a position with an offset baked in (§7 "Nav lanes are the NPC height source") — and
adds the offset for whichever surface the route is over. A **car** ribbon takes
`CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE`, the term the road mesh and `JunctionCollider` are
built at; a **pedestrian** ribbon takes `NavJunction.WalkingHeightOf`, one kerb higher,
because the pavement is the block floor's extruded top face. Nothing shipped asks for the
second since §7f made every quest guideline `Car`, but a ribbon that silently used the
carriageway height would be sunk into the kerb slab it is drawn on.

The parent transform's offset is gone; a blanket shift is what turned a margin into a bug.

### The lift, and why 0.1 m

`Sdl3WindowBackend` asks SDL for a **16-bit** depth buffer, and the play camera runs
near = 1, far = √3·1000 + 100. The depth quantum on a coplanar surface is then roughly
z²/65535:

| distance | quantum |
|---|---|
| 20 m | 6 mm |
| 50 m | 38 mm |
| 100 m | 0.15 m |
| 200 m | 0.61 m |

So **no fixed lift keeps a long route off the road at its far end**, and the choice is only
about the near end — the part a driver reads. 0.1 m holds out to about 80 m and is a tenth
of the clearance the player's own ship keeps over the same surface
(`HoverSurfaceProbe.SurfaceClearance` = 1 m), so it cannot read as floating. Past that the
far end of a route may shimmer against the road; that is depth precision rather than height,
and the honest fix is a 24-bit depth buffer, which is a platform change.

### The slope comes for free, and the centring was checked rather than assumed

Each end of a quad takes **its own** junction's surface height and the along-vector is the
difference of the two, so a ribbon over a climbing road climbs with it with no extra term.
Asserted on all four corners of a quad between junctions 6 m apart in height.

The 4 m quad is built as `start + (Width/2)·right` extending `−Width·right`, i.e. centred on
the lane, which is what §7f's change makes matter — it is now centred on the *carriageway*.
Confirmed by test (opposite Z of equal magnitude, and across ⟂ along), and the width is
pinned on the number.

### Not covered

`ToSomewhere._onJunctions` itself runs inside a queued main-thread action in a module that
needs a booted engine, a physics world and the satnav module. A source scan checks that it
builds through `RouteRibbon.QuadFor` and adds no offset of its own.

### Found and NOT fixed

`Vector3.Normalize` of the plan direction produces NaN for a lane with no horizontal extent.
Pre-existing, and the generator emits no such lane.

---

## 7h. A pavement corner belongs to the junction it stands on (crossings)

Recorded in §7e as found and not fixed, and now measured rather than argued — which
changed what the defect is.

`GenerateNavMapOperator` groups every block corner by a junction id so that pedestrian
crossings can be drawn at each junction between the two corners flanking each arm. It filed
each corner under `delim.StreetPoint.Id`. A `QuarterDelim` is an **edge**, so that is the
junction at the far end of it — **70–97 m away at the median** of the generated cities,
against **7–12 m** for the junction the corner really touches. Measured over the corner
lists themselves: a filed corner sat **70.3–97.3 m from the junction it was filed under at
the median and 134.9 m at the worst**; after the correction, **6.9–12.4 m at the median and
46.5 m at the worst**, i.e. half a carriageway.

### What it did NOT do, which is the part §7e got wrong

**No crossing lane moves. Not one, in any of the four baseline cities.** The crossing loop
does not use the filed list to find its corners: for a junction with three or more arms it
asks `StreetPoint.GetSectionPointByStroke` for the two section points flanking each arm and
looks *those* up by position in the city-wide corner table. The filed list is used only to
decide **which junctions are considered at all**, and that set is provably unchanged — a
block is a closed ring, so the junctions its delimiters leave and the junctions its corners
stand on are the same set rotated by one — and by the **one-arm dead-end branch**, which
connects every corner in the list pairwise. That branch never fires: dead-end junctions
exist in the graph (8 / 18 / 43 / 121 of them across the four cities) but every block traced
through one is discarded before it reaches here, so **no junction with one arm has a filed
list at all**.

| city | crossing lanes before | after | lanes only before | only after |
|---|---|---|---|---|
| `seed000` 500 m | 4 | 4 | 0 | 0 |
| `Yelukhdidru` 800 m | 14 | 14 | 0 | 0 |
| `seed000` 1500 m | 222 | 222 | 0 | 0 |
| `Yelukhdidru` 3000 m | 1411 | 1411 | 0 | 0 |

So this is a latent defect, not a live one: the list is a claim about which corners belong
to a junction that nothing checked, standing one dead-end block away from being read.

### What DOES move in the default flat city: the emission order

The filing decides the order the crossing loop runs in, and therefore the order crossing
lanes land in `NavClusterContent.Lanes` and in every junction's `StartingLanes` — which is
what an A* breaks ties on. The dictionary was a plain `Dictionary<int, …>`, so that order
was the insertion order, i.e. a function of which block the quarter store traced first *and*
of which half of a delimiter the corner was filed under.

It is a `SortedDictionary` now, by junction id, matching the car-lane junction table twelve
lines above it in the same method. That makes the order a property of the cluster rather
than of the trace, and it is the one thing here that is not invariant: **1408 of 1411
crossing lanes in the 3000 m city and 222 of 222 in the 1500 m city come out at a different
position in the list**, over an identical set. The TALE suite, which exercises pedestrian
routing heavily, is 200/200 across that.

### Covered

`FileCornerUnderItsJunction` is hoisted out of the operator for the same reason
`SidewalkJunctionFor` was — the operator needs a stroke store, a quarter store and the
container and is not exercised — and for one more: **the height and the crossing filing must
name the same junction for a corner**, and two inline reads of a delimiter is how they came
to differ. Both are asserted against real generated cities: every filed corner is a section
point of the junction it is filed under and no further than half a carriageway from it;
every crossing corner the operator will look up is in that junction's own list; and the key
set is unchanged, with the ring rotation that makes it so asserted per block.

A source scan forbids **any** read of a delimiter's own `StreetPoint` anywhere under
`builtin/modules/satnav`, because putting either the filing or the height back inline in the
operator would restore the defect with every other test still green. That is exactly what
the mutation run showed: re-inlining the filing fails only the scan.

---

## 7i. A block delimiter describes one edge

The other of §7e's two "found and NOT fixed" items, and the one that actually moves the
shipped flat city.

`QuarterGenerator` traces a block as a ring and filled each `QuarterDelim` in from **two
different steps of that trace**: `StartPoint` from the junction the step *arrived* at, and
`StreetPoint`/`Stroke` from the one it *left*. So a delimiter described two edges a street
apart, and which one a consumer got depended on which field it happened to read.

### Measured, because it is what decided which way round to fix it

Over the four baseline cities, for every boundary segment `delims[i].StartPoint →
delims[i+1].StartPoint`:

| | angle to the segment | distance to the segment's midpoint |
|---|---|---|
| `delims[i+1].Stroke` (the *next* delimiter's) | **0.00°** median | 4.9–8.9 m median, 10.4 max |
| `delims[i].Stroke` (its own) | 60–76° median | 35–51 m median, 67 max |

**2936 of 2936 edges**, no exceptions: a boundary segment runs alongside the *next*
delimiter's stroke at half a carriageway, and across its own at half a street. And
`delims[i+1].StreetPoint == delims[i].CornerStreetPoint` on all 2936, which is the identity
the fix uses.

### The fix, and why this way round and not the other

`QuarterDelim` is now **corner + the edge leaving it**: `StartPoint` is the corner,
`StreetPoint` is the junction it stands on, `Stroke` is the street from there to the next
corner. All three are `get; private set;` and written by one `SetEdge`, so a delimiter
cannot be assembled from two steps of the trace again — the precedent being `SetCorner` and
`NavJunction.At`. `CornerStreetPoint`, which §7e added as a workaround for exactly this,
folds back into `StreetPoint`: there is now one junction per delimiter and it is the right
one, so the source scan that policed the two is gone and the three private setters stand in
its place.

The generator change is one call site: all four values — `spNext`, `strokeNext` and the
section point — are already in hand at the same step, so the delimiter is simply built from
the *arriving* end throughout instead of straddling.

**Two repairs were possible and they are not equivalent.** The other is to move the corner
*back* to the junction the step left, which keeps `StreetPoint`/`Stroke` where they are.
That rotates the ring of corners by one — and the ring is the estate polygon, which
ClipperOffset shrinks into the building, which `_addShops` walks to make shop fronts, whose
order a random index then picks from. It moves buildings and shops. Moving the labels
forward instead leaves the polygon **bit for bit identical**: the outline of all 2936
corners across the four cities hashes the same before and after, so blocks, estates,
buildings, shop fronts, shops, quarter AABBs, quarter floors and the kerb do not move at
all.

### What DOES move in the default flat city

| consumer | effect | measured |
|---|---|---|
| `Placer` with `Reference.StreetPoint` + `AnyQuarter`, hence `car3.CharacterCreator.ChooseStreetPoint` | the junction picked for a given random draw is the next one round the block | **100 % of delimiters**, 75–106 m median, 136.5 m max |
| `TaxiNpcSpawnerModule` (`GetDelims().First().StreetPoint.Pos3`) | same, once per taxi quarter | 75–107 m median, 136.5 m max |
| `citizen.SpawnOperator.SpawnCharacterAt` | the nearest street point is **unchanged** (same candidate set), but its delimiter index moves one back, so the NPC starts its loop at the corner of the junction nearest the spawn instead of the next corner along | 66–89 m median, 136.3 m max |
| `citizen.EntityStrategy` (Placer-placed NPCs) | **nothing.** `QuarterDelimIndex` is the random draw and is unchanged, and the citizen path never reads `pod.StreetPoint` | — |
| `GenerateHouseDescriptionsOperator` | **nothing.** It averages `StreetPoint.Pos` over the whole ring, which is invariant under a rotation | ≤ 0.0002 m, floating-point summation order only |
| `QuarterLoopRouteGenerator`, `SegmentNavigator` | the segment's `StreetPoint` and `Stroke` labels become the segment's own; nothing in the game reads either | positions unchanged |

So the visible change is **where traffic and force-spawned pedestrians appear**: one
junction round the block, in a city where every junction of a block is as good as any
other. This is the first change in this line of work that moves the shipped flat city's
content, and §7h moved its crossing emission order; **"the flat city is bit for bit
unchanged" no longer holds unqualified from here.**

### Consumers examined and deliberately left

- **`GenerateShopsOperator`** was named as a consumer of the pairing and **is not one**. Its
  `_hasPedestrianAccess` reads `StartPoint` only, walking the polygon ring; it never touches
  `Stroke` or `StreetPoint`. Correct as written, before and after.
- **`Placer`** itself is genuinely ambiguous: it wants "a street point of this quarter", the
  candidate set is the same either way, and no consumer today reads its `StreetPoint` and
  `QuarterDelimIndex` together. It moves as a consequence of the type being fixed, not as a
  correction — but the pod it hands back is now internally consistent, which is what makes
  reading the two together safe for the next caller.

### Covered

- `QuarterDelimTests`, against generated cities: a delimiter's stroke touches its own
  junction and its far end **is** the next delimiter's junction (identity, not proximity);
  the boundary segment is under 0.5° off that stroke and within half a carriageway of it;
  and the previous delimiter's stroke — the wrong answer that used to be given — is 60°+ off
  at the median. Plus a reflection test that none of the three properties has a public
  setter.
- `QuarterLoopRouteTests`: every segment of an NPC's block loop names the junction it starts
  at and the street it runs along, and starts beside its own corner rather than the next.
- `QuarterFloorTests` gained `ThePadSitsOnTheCornersOfARealBlock`, because the pad's
  per-corner pairing was covered only by a fixture: reading a neighbouring junction still
  produces a plane, still leaves the plan geometry right and is still invisible in a flat
  city. It failed 2 tests before that and 5 after.

**Metric separation does not work here and that is worth keeping.** Two arms of a junction
can be nearly collinear, so the previous delimiter's stroke can be 0.00° off the same
segment; and a short street brings a neighbouring junction to within 25.5 m of a corner
whose own junction is 25.7 m away. Every discriminating assertion is therefore on identity —
section-point membership or `Assert.Same` on the junction — with the distances and angles
compared as medians only, to show the tests are not vacuous.

### Found and NOT fixed

`SegmentNavigator.NavigatorBehave` writes `_position.StreetPointId` from the **old**
`StreetPoint` on the line before it overwrites `StreetPoint`, so the id lags the object by
one update. Pre-existing, unrelated to the pairing, and nothing reads either.

---

## 7j. The pavement faces upwards (why "very few sidewalks")

Reported from play of a terrain-following city, after §7e put the kerb on the road:
*"I'm afraid I'm only seeing very few sidewalks."*

The suspicion going in was burial: the block floor is a **0.15 m slab**, the conforming pass
of §7d reaches three cells (60 m) and a block is 28 m deep at the median, so the terrain in
the middle of a block is only about half graded — and terrain that rises more than
`ClusterStreetHeight + QuarterSidewalkOffset` = 2.15 m above the surrounding junction
heights simply covers the pavement up.

**That is real, it was measured, and it is not what the player was seeing.**

### What the ground actually does, measured against the shipped terrain

The terrain here is not a guess. `nogame.terrain.GroundOperator` seeds a diamond-square
skeleton at fragment resolution over a 90 km world and `ElevationBaseFactory` refines each
fragment through `engine.elevation.Tools.RefineSkeletonElevation` — both reachable from a
test, so the measurement runs against the elevation grid the game really builds. Over four
3000 m windows of it:

| | |
|---|---|
| gradient over one 20 m cell | **15.6–16.6 % median**, 42.6–45.2 % p90, > 100 % max |
| relief inside a 200 m window (one block) | **57–60 m median**, 81–87 m p90, 111–129 m max |

So the ground under a city is genuinely mountainous at block scale, and `GradeRelaxer` has
a lot to take out: the relaxed junction height differs from the raw terrain by 2.9–6.5 m at
the median and up to 32 m.

### Burial, quantified

Sampling every block of the baselines on a 2 m grid, against terrain conformed by
replicating `ClusterConformElevationOperator.Grade` on the real 20 m lattice and
interpolating it as the terrain mesh does, with the floor's top face taken from the actual
LibTess triangulation of the outline:

| city | area buried | kerb rim (≤ 5 m) buried | blocks fully buried | median burial |
|---|---|---|---|---|
| `seed000`/500 | 1.6 % | 0.0 % | 0 of 3 | 0.33 m |
| `Yelukhdidru`/800 | 12.4 % | 3.3 % | 0 of 10 | 1.44 m |
| `seed000`/1500 | 24.7 % | 7.2 % | 0 of 82 | 2.30 m |
| `Yelukhdidru`/3000 | 20.7 % | 3.6 % | 0 of 445 | 2.57 m |
| `Yelukhdidru`/3000, elsewhere | 18.2 % | 3.1 % | 0 of 445 | 2.51 m |

**No block is fully buried anywhere**, and the strip that reads as "the sidewalk" — within
5 m of the kerb — is 3–7 % covered, because the conforming influence is ~0.95 that close to
a road. A fifth of the block INTERIOR is under a mound, which is a real artefact and is
where buildings stand, but it is not a missing pavement. **Deliberately not fixed** (below).

### What it actually was: the top face pointed down

`GlThreeD` runs `glEnable(GL_CULL_FACE)` with `glCullFace(BACK)` and `glFrontFace(CCW)`, so
a triangle wound the wrong way round is not drawn at all. `builtin.tools.Triangulate.ToMesh`
took **one** `v3Normal` and used it for two unrelated jobs: the plane LibTess sweeps in, and
whether to write per-vertex normals. `ExtrudePoly` therefore passed
`PairedNormals ? Vector3.Normalize(_path[0]) : Vector3.Zero` — and a zero normal makes
LibTess **derive the projection plane from the polygon itself**. For a ring that is no
longer planar, which after §7e is every block on a slope, that derivation flips.

Measured over the block outlines of the baseline cities:

| | facing up | facing down |
|---|---|---|
| `Yelukhdidru`/3000, flat | 437 | **8** |
| `Yelukhdidru`/3000, 5.8 % plane | 234 | **211** |
| `Yelukhdidru`/3000, rolling | 219 | **226** |
| `seed000`/1500, 5.8 % plane | 51 | **31** |
| with the plane named explicitly, every case | **445 / 445** | 0 |

**About half of a hillside city's pavements were being culled away.** Every mesh was
complete, every vertex was in the right place, nothing threw, and nothing was logged. The
parent investigation had already established that "445 of 445 blocks triangulate fully" —
which was true and was the wrong question.

`GenerateClusterQuartersOperator` was the **only** `ExtrudePoly` caller with a cap that does
not set `PairedNormals` — houses and the L-system's `extrudePoly` both do, and both have
always named their plane. The coupling meant the one caller that said "no vertex normals
please" was also the one caller that said "guess my plane".

### The fix

`Triangulate.ToMesh` takes the sweep plane and the vertex normal as **separate** arguments,
and **refuses a zero plane** rather than falling back to the guess — a default that is right
for one of two callers is how this recurs. `ExtrudePoly` passes `vu`, the normalised
extrusion direction it already computes, for both the ceiling and the floor.

`ExtrudePoly`'s constructor also stopped resolving `engine.physics.API` out of the `I`
container; the lookup moved into `BuildStaticPhys`, which is the only half that needs it.
That is why any of this is testable: `BuildGeom` — the geometry the class exists for — could
not previously be called at all without a booted engine, which is a large part of why a
winding bug lived in it undetected.

### The other half: block floors were culled at 400 m

`InstanceDesc.CreateFromMatMesh(mmmerged, 400f)`, against `100000f` for the road mesh in
`GenerateClusterStreetsOperator` and `3000f` for the fragment's own terrain — and 400 m is
shorter than a fragment's diagonal. `DrawInstancesSystem` culls on the camera-to-instance
distance plus the merged AABB's radius (median 302 m, max 421 m over the 3000 m city), so
pavements stopped at roughly 700–820 m while `PlayerViewer` keeps fragments out to 1131 m
and the roads on them drew the whole way. Roughly nine of the twenty-five loaded fragments
showed pavements; twenty-five showed roads.

`MaxDrawDistance` is now derived from `PlayerViewer.LoadNSurroundingFragments` — the worst
case is the camera at one corner of its own fragment and the fragment at the opposite corner
of what the loader keeps, `(N + 1/2) × FragmentSize` along each axis — with one fragment of
slack so the bound is not a knife edge. It cannot cull a fragment the loader has decided to
keep, which is the property worth having: that geometry has already been generated and paid
for. It costs nothing: a whole fragment's block floors merge to **339 vertices and 765
indices** at the worst fragment of the 3000 m city.

### Exceptions are visible now

`_generateQuarterFloor` caught **every** exception from `BuildGeom` and `BuildStaticPhys`
into a `Trace`, which is filtered off by default — so a block that failed to build produced
no geometry and no evidence. Those are `Error` now, and a source scan walks each `catch`
body by brace count and fails if it reports nothing or reports through `Trace`. The scan
counts braces rather than lines on purpose: an eight-line window passed until a comment
explaining the level pushed the `Error` call past it.

### What the flat city loses, exactly

Not nothing, and the delta was measured block by block rather than argued. Naming the plane
changes the cap of **exactly the blocks that were coming out backwards** — 8 of 445 in the
3000 m city, 1 of 82, 1 of 10, 1 of 3 — and every other block's cap comes back with the same
vertices in the same order and the same indices. Nothing moves: the flat outline is still
`AverageHeight + ClusterStreetHeight` at every corner (`QuarterFloorTests`), and the cap is
still exactly that outline raised by one kerb, before and after
(`ThePavementIsTheOutlineRaisedByExactlyOneKerb`). What changes is that eight block floors
that were being culled are drawn.

The same is true of the other `PairedNormals`-less cap in the tree, the rooftop
`powerline(P,h)` of `nogame.cities.HouseInstanceGenerator`: over 200 random orientations, 94
end caps change, **every one of them from facing backwards to facing forwards**, and none
the other way. So the whole flat-city delta is "a face that was culled is now drawn"; no
vertex moves anywhere.

### Covered

- `QuarterFloorFacingTests`, over all four baselines × {flat, 5.8 % plane, rolling}: every
  triangle of every block's pavement has a positive Y normal. The flat case is not
  redundant — eight blocks of the shipped flat city failed it.
- `TheKerbFacesOutOfTheBlock`: the sides are wound from the ring's index order and never go
  near the tessellator, so they are the control; tested against each edge's own outward
  direction rather than a centroid, since no block is convex.
- `ExtrudePolyCapTests` sweeps a powerline section along **24 non-vertical** axes and checks
  both caps look out of the extrusion. Hard-coding `UnitY` as the cap plane is right for
  every pavement in the game and wrong for every powerline; without this it survives.
- `TriangulateNonPlanarTests` gained the facing assertions its earlier version was missing,
  a `clockwise` reversal test, the zero-plane refusal, and a test that the vertex normal and
  the sweep plane are independent.
- `TheFragmentsPartitionThePlane` and `EveryBlockIsClaimedByExactlyOneFragment`:
  `Fragment.IsInsideLocal`'s half-open comparison is what makes a block emit exactly once,
  and `Fragment.PartitionContains` is now a static so a test can ask the real thing.
- `BlockFloorsAreDrawnAsFarAsTheirFragmentIsLoaded` recomputes the loader's reach
  independently rather than comparing against the operator's own expression.

**Mutation survivors found.** (1) Widening `PartitionContains` to be closed on both sides
survived the whole-city coverage test entirely — no generated block's centre lands exactly
on a 400 m boundary, so a rule that would draw a block twice is invisible to any amount of
real data; `TheFragmentsPartitionThePlane` asks about the boundary directly and catches all
three comparison mutations. (2) Hard-coding `Vector3.UnitY` as the cap plane survived every
pavement test; `ExtrudePolyCapTests` exists for it.

### Found and NOT fixed

- **Terrain buries a fifth of the block interior.** The numbers are above. Fixing it
  properly is the change §2c already deferred: the elevation grid is one sample every 20 m
  and a real cutting needs a finer grid inside cities. Widening
  `StreetHeightField.RadiusInCells` would flatten the countryside around every city instead
  of grading it, and raising the block floor above its own kerb would undo §7e. Nothing here
  should be done piecemeal.
- **`GenerateClusterQuartersOperator` does not skip `quarter.IsInvalid()`**, which every
  other quarter consumer does (`GenerateHousesOperator`, `GenerateTreesOperator`,
  `GeneratePolytopeOperator`, `SpatialModel`, `GenerateNavMapOperator`, the taxi spawner).
  It draws more, not fewer, so it is not this bug; the baselines produce no invalid quarters
  at all, so there is nothing to measure it against.
- **`Triangulate.ToConvexArrays`** — the physics half — passes no normal at all and hard
  codes `ContourOrientation.Clockwise`, so it has the same latent projection guess. It feeds
  `ExtrudePoly.BuildStaticPhys`, which builds convex **hulls** from the polygons, and a hull
  does not care which way its input was wound. Left alone.
- **A 500 m city has three blocks.** Not a rendering matter, but worth writing down: the
  block counts over the baselines are 3 / 10 / 82 / 445 for 500 / 800 / 1500 / 3000 m.


---

# §7k — The pavement is level across its width (2026-08-31)

Reported from play with the design steer: *"sidewalks shall be up/downwards only in the
direction of walking, not in the direction to the street. I understand that we might have
non-perpendicular setups."*

## What the surface was

There is no sidewalk object. `GenerateClusterQuartersOperator` extrudes the block polygon
up by `QuarterSidewalkOffset`, so the **cap is the pavement**, and since §7c every corner of
that polygon sits at its own junction's road height. The cap is a single LibTess fan over
the ring with **no interior vertices at all** — measured, the tessellated cap has exactly as
many vertices as the input ring, min 3, median 4–5, max 16, for a block up to 150 m across.
So a block whose corners differ in height is a warped quad and which way each triangle tilts
is decided by the sweep.

Measured **within a pavement's own width** (0.25 w → 0.75 w in from the kerb at each edge
midpoint, read barycentrically off the cap's own triangles) over the baselines on rolling
ground: cross-fall **7.5 % median, 16 % p95, 63 % worst**, against an along-edge slope of
7.0 %. The surface is tilted diagonally at about 45° to the street. A real footway is 2 %.

> CITY-3D-OPEN-POINTS reported 11 % / 33 % / 178 % for the same thing. That was measured
> with a **3 m** step, which exceeds the pavement width on most blocks (`sidewalkWidth` is
> 1/2/4/6 m by downtownness), so it was partly measuring the block interior.

## Why the obvious repair does not work

The ledger's Option 2 — one inset vertex per corner, at the mitre, taking that corner's
height — was implemented and measured before being discarded.

A mitre point is one width from **both** edge lines, which places it `w·cot(θ/2)` along the
leaving edge from the corner and the same distance back along the arriving one. Its two
perpendicular feet on the two edges are therefore `2·w·cot(θ/2)` apart, and the two rim
cells it serves want the outer heights at *those two different feet*. Give it either and the
surface cracks; give it the corner's own height — the average of the two — and each cell
keeps a cross-fall of `s·cot(θ/2)`:

| interior angle | 40° | 60° | **90°** | 120° | 150° |
|---|---|---|---|---|---|
| cross-fall, as a multiple of the along-slope | 2.75 | 1.73 | **1.00** | 0.58 | 0.27 |

The median block corner is **90.1–93.5°**, so the median case is *no improvement at all*,
and a sharp corner is worse than today. Measured on the real cities the construction moved
the median from 7.2 % to 6.7 %. The cross-fall is uniform over each cell, so one bad corner
contaminates a whole 66 m edge — two triangles have only one cross-gradient between them.

## The condition, stated exactly

A rim quad has no cross-gradient **precisely when every one of its vertices carries the
height the outer edge has at that vertex's own projection onto that edge**: the heights then
all lie on the plane `h = h₀ + s·x`, whose gradient runs purely along the edge. Nothing else
about the quad's shape matters — it need not be a parallelogram, or planar in plan, or
anything else.

The only thing that can violate it is a vertex shared between two edges, because the two
edges project it to different places. **So the edges do not share one.** Each edge owns a
`CapInsetEdge` — two points, both offset perpendicularly by the full width, both carrying
that edge's own interpolated height. Neighbouring cells meet only at the outer corner, where
the requirement is that both name the corner's height, which they trivially do.

Result, measured: **cross-fall 0.0 % at every percentile, on all 2823 measured edges of the
four baselines**, with 438 of 445 and 79 of 82 blocks carrying a pavement.

## The corner ramp, and the number that had to be measured

The cells meet the kerb again at each corner, so the pavement ramps back to zero width
there and that region falls to the block interior. The ramp length is **the corner's mitre
reach plus one width**. One width alone is wrong and unmistakably so: at a 90° corner the
two edges' inset points then land on *exactly the same point*, and sharper than that they
cross — which rejected **435 of 445 blocks** before the number was measured.

## What else moved

- **`Quarter.SidewalkWidth`**. The width was computed inside
  `QuarterGenerator._createBuildings`, used to inset the estate, and thrown away. The floor
  now insets its cap by the same number; if the two drifted the pavement and the building
  wall would stop meeting all the way round every block. A source scan forbids a second copy.
- **`ExtrudePoly.CapInsetEdges`**, null by default, ceiling only. The rim's winding is
  derived from the ring's own signed area about the cap plane — the property
  `Triangulate.ToMesh` already has, and worth having for the same reason §7j gives.
- **The flat city is untouched**, asserted vertex for vertex and index for index over whole
  generated cities: a flat block's corners are all at one height, so there is nothing to
  remove, and `PavementInsetOf` refuses on `IsFlat` as `Quarter.GroundHeightAt`,
  `DeckCollider` and `JunctionCollider` already do.

## Found and NOT fixed

The block **interior** now carries all of the warp that used to be spread over the whole
cap, and buildings stand on the *pad*, a third surface again. That is ledger item (a), and
it is the next thing.

---

# §7l — A building stands on its block (2026-08-31)

> Numbered §7l rather than §7k: the ledger's task note asked for "a new §7k" and that
> number was taken the same day by the pavement fix above.

Reported from play of a terrain-following city: **a building hovering in the air, with
grey/white noise on its exposed underside.** Player at `<-210.6, 50.1, 184.3>` in
`Yelukhdidru`. This is ledger item (a), and it is what §7k handed the ball to — once the
pavement rim was made level across its width, the whole of a block's warp lives in the
block INTERIOR, which is exactly where the building is.

## Three compounding causes, none of them a bug you can point at

1. **The base is one scalar.** `GenerateHousesOperator` handed the footprint to the
   L-system with `Y` forced to 0 and extruded it straight up, so a single
   `2.5f + quarter.GroundHeightAt(centroid)` IS the entire floor. The code comment
   claiming the house "tilts with" the block was false and has been removed.
2. **`GroundHeightAt` is the pad**, a least squares plane through the block's corner
   heights — not the surface the building stands on. Measured on the shipped terrain the
   residual against the real floor is median 0.00 m but p05 −3.5…−6.1 m, worst −18.3 m.
3. **The footprint is nearly the whole block.** An estate IS the block outline, and
   `_createBuildings` insets it by `Quarter.SidewalkWidth`, which is 1–6 m. Measured
   footprint diagonal on the shipped terrain: median **89.3 m**, p90 239 m, max 359 m.

So the sample was taken in the middle of a surface that rises 13 m across the thing
standing on it. **Every building in every baseline city had both a corner in the air and a
corner in the ground** — worst air median 4.3–7.1 m, worst burial median −2.6…−6.7 m.

## The decision: planar floors, and why

The owner's steer, and it is a design decision rather than a limitation:

> *"real live buildings usually have planar floors, non-planar floors exist usually out of
> later changes on the building. Shopfront entries would be usually aligned per story and
> not gradually, adding stairs (in real live). Let's for a moment ditch the stairs and
> align to stories."*

A footprint-following (per-vertex) base was offered and rejected. So the base stays one
number, and the whole of the fix is **which** number, and how it is proved.

## The guarantee, and what makes it one

`engine.streets.generation.BuildingFooting.BaseHeightOf` answers the block's **lowest
corner**, raised by `ClusterStreetHeight + QuarterSidewalkOffset`. That is a bound on the
block floor rather than a sample of it, and the bound is exact for a reason that needs no
reference to the mesh:

- an outer cap vertex is `Quarter.CornerGroundHeightAt` of its own delimiter, exactly;
- each rim inset point carries the height its own outer EDGE has at its own projection onto
  that edge (§7k), i.e. a convex combination of that edge's two corner heights;
- a piecewise linear surface over those vertices is therefore bounded below by the lowest
  corner and above by the highest.

**The premise had to be checked rather than assumed, and it is the one thing that could
leak:** if an inset point's projection ever landed *past* a corner, its height would be an
extrapolation and could fall outside the corner range. Measured over the four baselines on
three grounds: **projection overrun 0.0000 in t units, zero inset points outside their
block's corner range.** `EveryCapVertexCarriesACornerHeightOfItsOwnBlock` is that check,
and it is also the mutation guard for §7k's corner ramp — shortening the ramp to one width
pushes the insets onto each other and rejects 435 of 445 blocks, which the test catches as
"only 0 inset points".

**The bound is taken over the whole block, and that had to be measured too.** A block
carries **exactly one estate and at most one building** — 1 estate on every one of
3/10/82/445 blocks, and 3/3/81/149 buildings, never two on one estate. So a footprint IS
the block, less 1–6 m: the exact minimum of the cap over a footprint sits only
**0.19–0.61 m above the block's own minimum at the median**, 1.5 m at p90, 3.74 m at the
worst building of the four cities. That slack is what a smaller building on a larger block
would be over-sunk by, so `ABlockCarriesOneEstateAndAtMostOneBuilding` fails the day that
changes.

**No margin is subtracted.** A margin would move the shipped flat city by more than the
0.35 m below and buy nothing: `ExtrudePoly` emits the floor cap clockwise, i.e. facing
down, so it is back-face culled from above and cannot fight the pavement for the depth
buffer even where the two are coplanar.

## What it costs — burial, measured on the shipped terrain

Reproduced in `tests/.../streets/ShippedTerrain.cs`: `GroundOperator`'s diamond-square,
seed `"mydear"`, refined per fragment exactly as `ElevationBaseFactory` does, sampled with
`CacheEntry.GetElevationPixelAt`'s own two-triangle rule, then `GradeRelaxer` with the
shipped `GradePolicy`. It reproduces the ledger's independently measured figures for the
same cities to within a few per cent.

`localFloor − base` at every footprint vertex:

| city | n | min | p05 | med | p90 | max |
|---|---|---|---|---|---|---|
| seed000/500 | 16 | 0.10 | 0.10 | **4.92** | 8.58 | 9.17 |
| Yelukhdidru/800 | 11 | 0.22 | 0.22 | **6.81** | 7.36 | 7.83 |
| seed000/1500 | 392 | 0.11 | 0.38 | **7.12** | 20.36 | 42.95 |
| Yelukhdidru/3000 | 788 | 0.04 | 0.35 | **9.44** | 23.34 | 53.85 |

Burial is the accepted price of a planar floor on a block 150 m across whose kerb falls
13 m. Floating is not accepted at any price.

## The half of it the brief did not name: sinking eats the building

Sinking to the minimum with the design height unchanged pulls the roof down with the
floor. Measured before `HeightOf` existed: **the roof of 64 of the 149 buildings of
Yelukhdidru/3000 fell below the block floor somewhere over its own footprint** (22 of 81,
1 of 3, 1 of 3 in the others), and the median 24 m building showed **4.54 m** above ground
at its highest corner. **No building disappeared entirely** — 0 of 149, 0 of 81 — so it
was never total, but "a house must not be in the air" needs its converse.

`BuildingFooting.HeightOf` adds the block's corner **spread**, so the roof stands the
design height above the block's HIGHEST corner, which is the upper bound of the floor for
the same reason the base is the lower one. Height added: median **8.0 / 8.9 / 11.6 /
14.9 m**, p90 up to 30.8 m, max 55.7 m — and **exactly zero on a flat block**, where every
corner is at one height.

## Shops: snapped to a storey, never below the kerb

`StoreyGroundAt` is the block's lowest corner raised by whole `MetaGen.StoryHeight` steps
until it clears the pavement **in front of that shopfront** — not in front of its building,
which spans a block. Storey index measured: median 2–4, max 19; `sill − localPavement`
median 1.22–1.87 m, **below one storey always, by construction**.

The storey index is a difference of two GROUND heights, and that is not tidiness:
`ClusterStreetHeight` and `QuarterSidewalkOffset` cancel out of it, so it is exactly 0 on a
flat block rather than the ceiling of a rounding error — which is what lets all three
consumers stay bit for bit where they are in the shipped flat city.

Three things now ask that one function, each still adding its own constant to a ground
height:

| thing | was | is |
|---|---|---|
| shop window | `pad + 2.05` | `storeyGround + 2.05` |
| shop POI entity | `ClusterDesc.GroundHeightAt` (the **TERRAIN**) `+ 2.5 + 1` | `storeyGround + 2.5 + 1` |
| TALE shop door | `pad(**block centre**) + 2.15` | `storeyGround + 2.15` |

`ShopNearbyBehavior` scores in 3-D with `Distance = 16f`, so a window and an interaction
point one storey apart cost a fifth of the horizontal reach. TALE **home** doors and every
building `Position` now take `PavementHeightAt` at their own position instead of the pad at
the block centre — up to 9 m out at either end of a block.

## The default FLAT city moves once, by 0.35 m, and only the house moves

Pad = `AverageHeight`; pavement = `AverageHeight + 2.0 + 0.15`; the base was
`AverageHeight + 2.5`. **The flat city has floated every house by 0.35 m since the
L-system houses were written**, hidden wherever a shopfront quad skirted the gap by sitting
0.10 m *below* the pavement. It now stands on the pavement.

Everything else is asserted as equality rather than as a tolerance, over whole generated
cities: `HeightOf` adds exactly zero, `StoreyAt` is exactly 0, and the shopfront quad, the
shop POI and the TALE door land on the float they land on today — Vector3 addition is
commutative, so the shopfront's old `2.05f + pad` and the new `ground + 2.05f` are the same
number. `AFlatCityMovesOnlyTheHouseAndOnlyByAThirdOfAMetre`.

## The grey/white underside — diagnosed, deliberately not changed

The brief had it as "one constant UV in a texture atlas gutter". The UV is right and the
gutter is not the mechanism. `Triangulate.ToMesh` writes `Vector2.One/64f` for every cap
vertex; the house materials carry `AddInterior`; and `LIghtingFS.frag`'s `renderInterior`
short-circuits **only when the texel at `fragTexCoord` has alpha > 0.8**. At (1/64, 1/64)
it does not, so the cap runs the full interior-room raymarch — `fix`/`fiy`/`fiz` room
indices, a `frameNo`-driven window-lights seed — across a horizontal polygon. That is the
noise.

**It is not specific to the underside.** `ExtrudePoly` gives the ceiling cap the identical
constant UV, the identical plane and the identical material, and `AlphaInterpreter` builds
every L-system segment with `addFloor: true, addCeiling: true` — so **every building's ROOF
in the shipped flat city is the same construction** and has been since the houses were
written. Giving the caps a real planar projection would tile facade windows across every
roof in the game; giving them their own material means threading a second material through
`ExtrudePoly`. Both are visual, opinion-bearing changes to the default city and neither is
this one.

What this change does do is remove the sighting: the base is at or below the block floor
over the whole footprint, so the bottom cap is under the pavement everywhere except at a
single tangent point, and `ABuildingsBaseIsNeverAboveTheFloorUnderIt` /
`TheBaseIsUnderTheFloorAcrossTheWholeFootprint` are that statement.

## Mutation survivors

Eleven mutations, all caught, none survived — but two only by a **source scan**, and that
is worth writing down rather than counting as a pass:

| mutation | caught by |
|---|---|
| `BaseHeightOf` takes the block's MAX corner | 12 tests |
| `BaseHeightOf` takes the pad at the block centre | 12 |
| `HeightOf` does not compensate | 4 |
| `StoreyAt` floors instead of ceils | 4 |
| `StoreyAt` always answers the ground storey | 4 |
| `GroundAt` ignores its position | 8 |
| the shopfront ramps with the kerb instead of snapping | 4 |
| §7k's corner ramp is one width, without the mitre | 20 |
| §7k's corner ramp is the mitre without the width | 9 |
| **the house operator computes its own base again** | 3, of which only `OnlyOnePlaceDecidesWhereABuildingIsFounded` is causal |
| **the shop POI goes back to the terrain** | 3, likewise `TheShopPoiAsksTheBlock` |

The last two live in `nogameCode`, which the test assembly does not reference at all, so a
scan is the only instrument available — the same limitation §7j hit with
`_generateQuarterFloor`. Both scans assert the ABSENCE of the old expression as well as the
presence of the new one, because a second, correct copy would pass any test of the value.

## Found and NOT fixed

- **`GenerateHousesOperator._createLargeAdvertsSubGeo` is dead code**: defined, complete,
  never called from anywhere. It is the only consumer of the `height < 75f` rule.
- **Polytopes and trees still stand on the pad.** `GeneratePolytopeOperator` is
  `pad + 2.5` at the ESTATE CENTRE, which is the one place the pad is defensible - §7e
  measured the plane at the centroid to be the mean of the corner heights *identically* -
  so it is left. `GenerateTreesOperator` scatters over the block and does suffer the
  residual; both would move the flat city by another 0.35 m and neither was reported.
- **A one-storey building can carry a shop window taller than itself on a slope.** The
  window is `StoryHeight − 0.15` tall and sits at most one storey above the local pavement,
  so a building shorter than about 5.85 m of visible height can be overtopped by its own
  glass. `maxHeight` allows 3 m where `minHouseSide ≤ 2 m` or downtownness < 0.3; measured,
  p05 of building height is 6 m, so it is rare and it is not new — the same window on a 3 m
  building already reaches within 0.6 m of the roof in the flat city today.
- **The five catch blocks in `GenerateHousesOperator` were `Trace`**, i.e. silent by
  default — a swallowed building, sign or shop window with nothing in the log. Converted to
  `Error(_dc, …)` with distinct messages per site. That is a fix, listed here because it
  was found rather than sought.

---

# §7m — The quest marker rests on the road, and the citizen on the pavement (2026-08-31)

Ledger items **(b)** and the rest of **(d)**. Both are things that STAND on the city rather
than parts of it, and both were asking the TERRAIN how high the city is.

> **Re-measure before diagnosing.** The ledger's Part 1 numbers were taken on 2026-08-30,
> before §7k made the pavement level across its width and §7l put buildings on a bound.
> Every figure below is a re-measurement, and one of (d)'s three causes turned out to be
> **exactly zero** now rather than merely improved.

---

## (b) The quest marker — two causes, and neither is sufficient alone

`ToSomewhere._createTargetInstance` drew the goal cube scaled to
`(SensitiveRadius, 3, SensitiveRadius)` **centred on** `RelativePosition`, so its visible
bottom was always 1.5 m below the height the quest had chosen; and the three quest
strategies chose `Loader.GetHeightAt(pos) + ClusterNavigationHeight` — the **terrain** plus
the **vehicle hover** clearance, neither of which is a surface.

The flat city hid it by coincidence. `ClusterBaseElevationOperator` writes the ground at
`aver + 1.5f`, a constant unrelated to `CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE = 2.0`, so the
bottom landed exactly 1.0 m over the road and looked deliberate.

**Marker bottom minus the pavement of its own junction**, over every junction of the four
baselines on the shipped terrain with the conforming pass reproduced on its own 20 m grid:

| city | n | min | p05 | med | p95 | max | **below the pavement** |
|---|---|---|---|---|---|---|---|
| seed000/500 | 27 | −1.47 | −1.29 | **−0.64** | 0.11 | 0.27 | **92.6 %** |
| Yelukhdidru/800 | 64 | −4.17 | −1.78 | **−0.67** | 0.19 | 0.68 | **90.6 %** |
| seed000/1500 | 274 | −5.13 | −2.00 | **−0.64** | 0.83 | 7.43 | **90.5 %** |
| Yelukhdidru/3000 | 1379 | −9.77 | −2.03 | **−0.65** | 0.79 | 10.61 | **88.0 %** |

Note the positive tail: at the worst junction of the 3000 m city the marker floats **10.6 m
above** the pavement instead, because there the road is in a cutting the 20 m elevation grid
cannot cut and the conformed terrain stands 9.1 m over its own road.

### The three options, evaluated rather than picked

- **(A) route the strategies through `Loader.GetNavigationHeightAt`.** This is
  `ClusterDesc.GroundHeightAt + ClusterNavigationHeight`, i.e. **the same quantity again**,
  differing from what shipped only by the flat city's 1.5 m bias. It changes nothing on a
  slope and lowers every flat-city marker by 1.5 m. Rejected.
- **(C) offset `_eMeshMarker` by `+1.5 · UnitY` so the cube rests on `RelativePosition`.**
  The ledger called this the cheapest and honest option. **Measured, it does not meet the
  requirement**: it leaves the bottom at terrain + 3, which is still below the pavement at
  the worst junction of three of the four baselines — **−2.67 m** at Yelukhdidru/800 and
  seed000/1500 and **−8.27 m** at Yelukhdidru/3000. Only seed000/500, which has 27 junctions
  and almost no relief, would have been fixed by it.
- **(B) position by the marker's BOTTOM against a real surface height**, the shape §7g used
  for the ribbon. Taken — **with (C) as its mechanism**, because a cube that straddles its
  anchor forces every caller to carry a −1.5 m fudge that has nothing to do with the world.

### What the surface is, and why the answer is exact

`engine.streets.generation.CitySurface` answers the built surface at a plan position from
the **junction nearest it**, and `engine.quest.QuestMarker` owns the cube's height and the
offset that rests it on that answer — one copy of the 3 m, because the offset is half of it.

A junction is the one place in a city where "how high is the built surface here" has an
exact answer rather than a sample near one: it is one node of the stroke graph with one
height, and the deck, the junction cap, the kerb and every block corner meeting there read
that same number. `HeightAtJunction` is `JunctionCollider.SurfaceHeightOf` — the cap's own
height, already the one place that decides it — plus `QuarterSidewalkOffset`, because the
pavements of the blocks that corner there are one kerb **above** the carriageway and so are
the higher of the two.

**And the marker really is at a junction.** `engine.Placer` with
`Reference.StreetPoint` adds `sp.Pos3 with { Y = sp.LevelElevation }` to the cluster origin
and nothing else, so the nearest junction is the junction it was placed at — asserted by
**identity** (`Assert.Same`) over every junction of all four cities, never by distance, for
the reason this work stream keeps rediscovering.

The guarantee is then stated against all three surfaces a junction carries — the
carriageway, the cap, and the pavement of every block whose corner stands on that junction,
matched by `ReferenceEquals` on the `StreetPoint` — and holds at every junction of all four
baselines.

**Deliberately NOT `max(surface, terrain)`**, though that is the shape §7f used for the
hover probe. At the worst junction the conformed terrain is 9.1 m above the road, inside a
cutting the grid could not cut; taking the max would float the marker 9 m over the road the
player is driving on. The report was that the marker sinks, and the road is what it should
sit on.

### The default FLAT city moves, by 0.85 m

Anchor was `aver + 1.5 + 3 = aver + 4.5` with the bottom at `aver + 3.0`; it is now
`aver + 2.15` with the bottom on it. **Every quest marker in the shipped flat game drops by
0.85 m**, from hovering a metre over the road to resting on the pavement. That is the fourth
deliberate move of the default city in this work stream, after §7i, §7j and §7l.

Two consequences worth stating rather than discovering:

- the goal's **collision cylinder** is at `RelativePosition` too, so it drops 2.35 m. It is
  1000 m tall and centred, so it still spans everything it spanned before.
- `TrailVehicle` (the fishmonger quest) parents its marker to the CAR with
  `RelativePosition = Vector3.Zero`, and computes no height at all. The mesh offset applies
  there too, so **that marker now stands on the car instead of around it**, 1.5 m higher.
  Uniform on purpose: one rule for the marker's geometry.

---

## (d1) T-pose — naming a driver is not the same as having one

All six `EntityCreator` sites name a `BehaviorFactory` or an `EntityStrategyFactory`, and
one of them still had **no animation at all**: the niceday NPCs start in `RestStrategy`,
which attaches `NearbyBehavior`, an `ANearbyBehavior` that drives the "E to Talk" prompt and
never called `SetAnimation`. Their whole animation was `EntityCreator.InitialAnimName` — one
call, issued before `ModelCache` has necessarily attached `FromModel`, with nothing to retry
it.

So the criterion CLAUDE.md credited the missing drift test with — *"the site names one of
the three drivers"* — **would have passed on the day of the sighting**. A useful test asserts
that something SETS AN ANIMATION.

`nogame.characters.citizen.AnimationDriver` is that retry, extracted out of `IdleBehavior`
and now used by three sites: `IdleBehavior`, niceday's `NearbyBehavior`, and a new
`AnimationOnlyBehavior` for the **taxi passenger** — which has no `Body`, so `IdleBehavior`
is unusable there (its `OnAttach` takes a ref to that component and DefaultEcs would hand it
a reference into unused storage).

### The half-built character is doomed now, not merely hidden

`EntityCreator._createLogical`'s catch left a frozen character in the world and only made it
invisible, on the stated grounds that *"disposing someone else's entity from here risks a
double dispose"*. **That reason expired on 2026-08-29**, when `engine.DoomedEntitySet` made
dooming idempotent for exactly this case — two owners that cannot see each other doming the
same entity. Hiding alone left one hole: `SetVisible` resolves `TransformApi` out of the
container and takes a ref to a component, and if IT throws — which the inner catch there
proves was considered possible — the result is a visible, behaviour-less, physics-less
T-pose that stands until its fragment unloads.

---

## (d2) Below pavement level — one cause was already gone

Measured at the midpoint of every block edge, one `SidewalkOffset` in from the kerb, against
the block floor's OWN triangles read barycentrically, on the shipped terrain. Blocks that
§7k refuses a pavement inset (1 / 0 / 3 / 7 of the four cities) are excluded and named
rather than averaged away.

### 3. The satnav walker — **exactly zero, on every percentile**

| city | n | min | p05 | med | p95 | max | below |
|---|---|---|---|---|---|---|---|
| all four | 10 / 49 / 375 / 2448 | −0.00 | **0.00** | **0.00** | **0.00** | 0.00 | **0.0 %** |

The ledger had this at p05 −0.31…−0.48 m, worst −12.9 m, ~50 % below, and predicted §7k
would fix it. **It did, completely**: a sidewalk lane runs between two block corners at
exactly their two junction heights, and the pavement rim is now level across its width, so
the lane's own linear interpolation IS the pavement's ground height there. Including the
refused blocks the same measurement is min −1.21, max 0.92, 0.0–2.3 % below — that residual
is those 11 blocks and nothing else.

### 1. The loop walker — the ordinary citizen, and the worst offender

`QuarterLoopRouteGenerator` took `Quarter.GroundHeightAt`, the block's **pad**: a least
squares plane through the corner heights of a block up to 150 m across with 13 m between its
highest and lowest corner. Measured at the loop's **own waypoints**, not at edge midpoints:

| city | n | min | p05 | med | p95 | max | below |
|---|---|---|---|---|---|---|---|
| seed000/500 | 6 | −2.10 | −2.10 | −0.26 | 2.34 | 2.34 | 66.7 % |
| Yelukhdidru/800 | 29 | −6.66 | −4.58 | 0.06 | 3.62 | 5.78 | 44.8 % |
| seed000/1500 | 193 | −8.30 | −4.18 | 0.04 | 4.89 | 8.06 | 48.2 % |
| Yelukhdidru/3000 | 1447 | **−17.78** | **−6.55** | −0.04 | 6.80 | 17.02 | 51.0 % |

Worse than the ledger's −12.6 m, because the ledger sampled edge midpoints and the walker
stands at corners, where the pad's residual is largest.

It takes `BuildingFooting.PavementHeightAt` now — the §7l function, which answers from the
boundary edge nearest the point interpolated between its two corners' own junction heights:

| city | min | p05 | med | p95 | max | below |
|---|---|---|---|---|---|---|
| seed000/500 | −0.02 | −0.02 | 0.00 | 0.06 | 0.06 | 16.7 % |
| Yelukhdidru/800 | −0.59 | −0.04 | 0.00 | 0.08 | 0.09 | 10.3 % |
| seed000/1500 | −0.59 | −0.14 | 0.00 | 0.16 | 4.17 | 25.9 % |
| Yelukhdidru/3000 | −1.43 | −0.23 | 0.00 | 0.23 | 2.90 | 31.5 % |

**The obvious alternative was measured and is worse.** Taking the corner's own junction
height — literally the number the satnav walker uses at the same corner — gives p05 −0.09 /
−0.19 / −0.24 / −0.28 and puts the walker below the floor at **33–55 %** of corners against
10–32 %. The waypoint is 1.5 m in from the corner, i.e. inside §7k's **corner ramp**, where
the pavement runs back to the kerb; the nearest-edge interpolation follows that and the
corner's own value does not. What remains — the ±0.23 m and the ~2 m tails — IS the ramp,
and it is the honest residual of a per-corner waypoint on a ramped surface.

The two systems are compared against each other at the corner itself, where they are the
same quantity, and agree to 1e-3 m over every corner of every baseline. That disagreement is
the shape of every defect this pair has had: §7g found them offsetting to opposite SIDES of
the same kerb, and the height was the same story one layer down.

### 2. The terrain walker — and the comment that was wrong

`StreetRouteBuilder._walkingHeightAt` carried *"the terrain has to answer here, since there
is no road node to ask."* **There is one, and the route has already found it.**
`TryCreateCursor` snaps each end of the route to its nearest lane, and that lane's two
junctions carry exact street heights.

The terrain, at the point a walker stands:

| city | n | min | p05 | med | p95 | max | below |
|---|---|---|---|---|---|---|---|
| seed000/500 | 10 | −0.68 | −0.68 | 0.52 | 2.52 | 2.52 | 40.0 % |
| Yelukhdidru/800 | 49 | −2.33 | −1.53 | −0.08 | 1.47 | 2.25 | 51.0 % |
| seed000/1500 | 375 | −5.46 | −1.85 | 0.05 | 2.27 | 6.34 | 48.5 % |
| Yelukhdidru/3000 | 2448 | −5.34 | −1.59 | 0.04 | 1.69 | 4.49 | 48.2 % |

This is not the conforming pass failing; it is the conforming pass working as designed. It
grades the ground toward the streets with a 60 m smoothstep on a 20 m grid, and the median
block is 28 m deep to its kerb, so in the middle of a block the weight is only ≈0.53.

`builtin.modules.satnav.PedestrianRoute.EndWaypointFor` takes the lane's height at the
position's own projection onto it, clamped, and keeps the caller's plan position — only the
HEIGHT comes from the lane. Both route ends use it, each from **its own** cursor: the
destination used to be given the START pod's terrain sample at the destination's
coordinates, two ends of one hill answered by one height field. Nothing on a route is a
terrain sample any more.

`GoToStrategyPart`'s straight-line fallback has no lanes at all, so it asks the pod's own
block through `BuildingFooting.TryPavementHeightAt` and falls back to the terrain where the
position is not on it — which a travel destination often is not, and answering from the
wrong block would be worse than answering from the terrain.

---

## The default FLAT city

**One thing moves: the quest marker, by 0.85 m** (above). Everything else is asserted as
equality over whole generated cities:

- the **loop route** is unchanged float for float, position and height. On a flat block every
  corner is at the average, so `BuildingFooting`'s edge interpolation is `h + t·0`, which is
  `h` exactly, and the two constants are added in the order they were added before. The
  forward direction is now taken in plan rather than at a common height — the same vector,
  since both ends always had the same Y.
- **route ends** do not move: `ClusterDesc.GroundHeightAt` short-circuits to `AverageHeight`
  inside a flat cluster, and a flat lane's two junctions are at that same average.

---

## Mutation survivors

Sixteen mutations. **Three survived and each named something real.**

| mutation | outcome |
|---|---|
| the marker straddles its anchor again | caught, 9 tests |
| one quest keeps `GetHeightAt + ClusterNavigationHeight` | caught, 1 |
| the surface is the carriageway, not the pavement | caught, 8 |
| the nearest junction is always the first one | caught, 8 |
| the loop walker goes back to the pad | caught, 4 |
| `EndWaypointFor` ignores its projection | caught, 8 |
| `EndWaypointFor` moves the plan position to the lane | caught, 4 |
| the route destination goes back to the terrain | caught, 2 |
| `ToSomewhere` goes back to the literal cube | caught, 1 |
| the taxi passenger loses its `BehaviorFactory` | caught, 1 |
| `AddDoomedEntity` becomes another `SetVisible` | caught, 1 |
| the niceday driver is deleted | caught, 3 |
| **`GoToStrategyPart`'s pavement branch is `if (false)`** | **SURVIVED everything** |
| **`IdleBehavior.Behave` is gutted** | **SURVIVED, twice, for two different reasons** |
| **`Loader.GetCitySurfaceHeightAt` goes back to the terrain** | **SURVIVED everything** |

1. **`if (false)` round the pavement branch.** A scan can see that `GoToStrategyPart` NAMES
   `BuildingFooting.PavementHeightAt` and cannot see whether the branch that names it is
   ever taken, and the file is in `nogameCode`, which the test assembly does not reference.
   The decision moved into `BuildingFooting.TryPavementHeightAt`, where it is driven over
   the blocks of real cities. Same lesson as §7b's `JunctionCollider.SurfaceHeightOf`: put
   the arithmetic where a test can reach it and scan only the one line that reaches for it.
2. **Gutting `IdleBehavior`.** The reachability test says a creation site can reach A driver,
   and `WalkBehavior` is in the same closure — but every T-pose sighting so far has been a
   STATIONARY character, sitting in a behaviour with nothing to re-issue its clip. So the
   stronger statement is asserted too, per behaviour rather than per site. It then survived a
   **second** time because the scan tested for the string `AnimationDriver`, which the field
   declaration still contained: an animation driver is a CALL, not a mention.
3. **`Loader.GetCitySurfaceHeightAt` reverting to `cluster.GroundHeightAt`.** `Loader` needs
   the `I` container and the elevation cache and is exercised by nothing. Brace-scanned.

A fourth, found while building the drift test rather than by mutating: **identifiers in
COMMENTS leak a source-scan closure.** niceday's `EntityStrategy` carries a stale class
comment reading *"uses two sub-strategies: WalkStrategy and RecoverStrategy"*, neither of
which it has, and following it walks straight into the citizen strategy tree — so with
comments left in, deleting the niceday animation driver outright still passed, on somebody
else's driver, three hops away, named only in prose.

---

## An existing gate was superseded, not re-baselined

`NavJunctionHeightTests.TheRouteBuilderTakesEveryWaypointFromItsOwnLane` asserted
`_walkingHeightAt(startPod, fromPos)` and `_walkingHeightAt(startPod, toPos)` — the two
terrain samples — under the claim that the route ends *"are the only two that do"* and have
to. That claim is what this section refutes. The gate now asserts the same property (each
end takes its OWN position and its own end of the route) on the stronger expression, and its
comment records what it used to say. No network fingerprint and no `street-geometry.json`
baseline moved.

---

## Found and NOT fixed

- ⚠️ **Roughly half the loop walker's waypoints are OUTSIDE their own block.** Measured:
  5/10, 28/49, 193/375 and 1430/2448 corner waypoints are inside the block ring — **50 to
  58 %**. The offset is 1.5 m perpendicular to the LEAVING edge, taken at the corner, so at
  an interior angle over 90° it lands past the arriving edge; the median block corner is
  90.1–93.5°, which is exactly the coin toss those numbers show.
  `PedestrianKerbSideTests` already names this effect for the satnav walker and measures
  along the lane instead of at its end because of it. It is a plan-position defect, not a
  height one, and moving the waypoint onto the corner's bisector would move **every
  citizen's walk in the shipped flat city** — so it is left, stated, and ranked. The height
  consequence is mild: outside the kerb the walker is 0.15 m above the road rather than below
  anything.
- **`GoToStrategyPart` can only ask the pod's own block.** A travel destination on another
  block still falls back to the terrain. Fixing it needs a positional block lookup;
  `QuarterStore.GuessQuarter` exists and is documented in its own source as a "fast wrong
  implementation".
- **The marker's guarantee is at its own position, not over its own footprint.** A taxi goal
  has `SensitiveRadius = 10`, so the cube spans ±5 m around the junction and the road may
  rise up to the grade policy's 14 % over that — 0.7 m at the far corner. Stating it over
  the footprint would need the cap polygon, and no sighting has been about a marker corner.
- **`CitySurface` degrades away from a junction**, by design and by name: everything that
  asks it today is placed at one. A caller standing somewhere else should get a query built
  for it rather than let this quietly become a road lookup it is not.

---

# §7n — The intercity tram rides its own track, and a new game starts where its coins are (2026-08-31)

Ledger items **(e)** and **(f)**. Neither is a terrain defect: both are present, unchanged
and equally wrong in the shipped flat game, and both are things standing *beside* the city
rather than on it.

> **Re-measured first, as always.** Two of the ledger's own figures for (e) moved, one of
> them to zero, and (f)'s "hundreds of metres away" is 102 m.

---

## (e) The tram — the city one is fine, and its known tail is now gone too

`nogame.characters.tram.Behavior` flies at `ClusterDesc.GroundHeightAt(pos) +
ClusterNavigationHeight + 10`, sampling the **conformed** terrain per frame at its own
position. Measured at nine points along every stroke of the four baselines, against the
road at `StreetHeightSource.GroundHeightAt + CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE`:

| city | n | min | p05 | med | p95 | max | **below the road** |
|---|---|---|---|---|---|---|---|
| seed000/500 | 261 | 9.38 | 10.22 | **11.01** | 12.00 | 13.68 | **0.0 %** |
| Yelukhdidru/800 | 666 | 7.48 | 9.85 | **11.00** | 12.13 | 13.34 | **0.0 %** |
| seed000/1500 | 3303 | 6.52 | 9.58 | **11.01** | 12.54 | 19.08 | **0.0 %** |
| Yelukhdidru/3000 | 16875 | 1.88 | 9.50 | **11.01** | 12.57 | 22.26 | **0.0 %** |

The ledger's refutation stands and its one caveat no longer does: it recorded a tail where
*"the tram passes below the road, min −1.5 m"*, and after §7d's conforming pass and §7a's
relaxation the minimum is **+1.88 m** and not one sample of 21105 is under the road.
Nothing was changed for the city tram; the number moved because the ground under it did.

## (e) The intercity tram — 43.5 m over its own track, in the flat game too

`nogame.characters.intercity.GenerateCharacterOperator` built two `SegmentEnd`s at
`ClusterA.AverageHeight + 20` and `ClusterB.AverageHeight + 20` and flew the straight chord
between them under a plain `SimpleNavigationBehavior`, sampling nothing. Its track —
`IntercityTrackElevationOperator`, a flat ribbon burned into the terrain across a ~76 m
band — sits at `Line.Height = min(AverageHeight(A), AverageHeight(B))`, written in a
different file from a different expression.

Measured over the world the game actually builds — the real
`GenerateClustersOperator._generateClusterList` seeded `"mydear"`, **70 cities**, and the
network's own line selection, **114 lines**, 2.9–14.9 km long:

| quantity | n | min | p05 | med | p95 | max |
|---|---|---|---|---|---|---|
| \|AverageHeight(A) − AverageHeight(B)\| | 114 | 0.29 | 2.21 | **23.53** | 66.76 | **89.34** |
| vehicle above its track at the **higher** end | 114 | 20.29 | 22.21 | **43.53** | 86.76 | **109.34** |

`ClusterDesc.AverageHeight` is computed from the **unflattened** ground whether or not the
cluster is then ironed flat — `ClusterBaseElevationOperator` skips only the height write —
so **this is identical in the shipped flat game.** Not one of the 114 pairs has equal
averages, so not one line was ever right at both ends.

### What was implemented: the vehicle's height comes from the track's

`engine.world.IntercityLine` owns both numbers. `TrackHeightOf(a, b)` is the ribbon;
`VehicleHeightOf(track)` is `track + VehicleClearance`; `RouteBetween` builds the two-ended
looping `SegmentRoute` with **both ends at that one height**.

**The clearance is derived, not chosen.** For two cities of equal average the shipped
expression put the vehicle at that average + 20 and the track at that average, so 20 m is
what the game already means by "the intercity line runs up there", and a matched pair does
not move by so much as a float. That the world contains no matched pair is why the fix has
a cost at all, and it was checked rather than assumed.

**No sampling, and no navigator change — because there is nothing to sample.** The brief
allowed for interpolating along the segment or querying the line per frame. Neither is
needed: the track is ONE height for the whole line, so "the track's height at the vehicle's
own position" is that height wherever the vehicle is. The chord is level and the property
holds everywhere on it, which is what
`IntercityLineTests.TheVehicleStaysTheClearanceAboveItsTrackAllTheWayAlong` drives — 600
seconds of the **real** `builtin.tools.SegmentNavigator`, the same object
`SimpleNavigationBehavior.Behave` reads its position out of, rather than an assertion about
two endpoints. The defect was never at an endpoint: each end was individually "correct" for
its own city and it was the chord that flew.

**The layer ordering is not affected.** `IntercityTrackElevationOperator` stays at
`/000200/intercityTrails`, above `ClusterConformElevationOperator`'s `/000150`, so a city
still may not smooth an intercity line away. The fix reads `Line.Height`, which is what
that operator writes, so it follows the track wherever the layering puts it.

### The default FLAT game moves: one end of every line comes down

**114 of the 228 route ends move, every one of them downward**, by the `|dAverage|`
distribution above — median **23.53 m**, p95 66.76 m, max **89.34 m**. The other 114 — the
lower end of each line — do not move at all, and the fix's height is asserted as an
*equality* against the shipped expression at that end, because "lower than it was" is also
satisfied by any number below it. **No end rises.** This is the fifth deliberate move of
the default city in this work stream, after §7i, §7j, §7l and §7m.

**And it is honestly a trade, which is why the rest of (e) is options and not code.**
Against the terrain the intercity operator does *not* flatten — the hillside beside the
80 m ribbon — the vehicle used to be above the ground 71.7 % of the time and now is 57.3 %:

| | n | min | p05 | med | p95 | max | below terrain |
|---|---|---|---|---|---|---|---|
| before | 21501 | −105.73 | −39.18 | **20.11** | 82.87 | 164.63 | 28.3 % |
| after | 21501 | −129.30 | −56.08 | **6.90** | 72.84 | 154.18 | **42.7 %** |

That is not the vehicle getting worse; it is the vehicle finally being where its track is.
The track itself is median **−13.10 m** against the untouched terrain (p01 −101.5, min
−149.3, max +134.2, 63.8 % of it a cutting), so the flying tram was hiding a ribbon that is
typically a trench and can be a 149 m gorge or a 134 m causeway, **with no track geometry
drawn at all**. A tram in a gorge is the correct picture of the line that is there. Making
the line itself something else is the decision below.

### What an intercity line IS — three options, measured, none built

The owner has not decided this and it is not a defect to be fixed, so it is written out
rather than picked. All three keep `AverageHeight` where it is and change only what the
`/000200` operator writes and what geometry, if any, goes with it.

**1 — A graded embankment, relaxed like a street.** Run `GradeRelaxer` over the line's own
profile against the terrain, exactly as §7a does for streets, and write the relaxed profile
into the band instead of a constant. *What it costs:* the relaxer and the height field
already exist; the line is a 2-node chain, so the pass is trivial. `IntercityLine` grows a
profile instead of a scalar and `VehicleHeightOf` takes a position — the vehicle then does
have to interpolate, which is one `Lerp` in `RouteBetween` if the route gains intermediate
`SegmentEnd`s at, say, one per 400 m fragment. *What it does to the corridor:* the median
terrain gradient **along** the corridor is 14.69 % over 40 m (p95 44 %, max 100.7 %), and
the shipped `GradePolicy` allows 5–14 %, so a relaxed line is close to the ground over most
of its length and still cuts the worst 5 %. The −149…+134 m figure collapses toward the cut
and fill the policy permits. *Geometry needed:* none, strictly — the terrain is the track.
*Flat city:* moves, and by more than this fix does, since the line stops being level.

**2 — A viaduct on pylons at a roughly constant height above terrain.** *What it costs:*
the most, and it is the only option that needs geometry that does not exist — a deck mesh
and pylons along 114 lines totalling ~870 km, with a collider question attached, plus a
fragment operator to emit them per fragment as `GenerateTracksOperator` does today. *What
it does to the corridor:* removes it, in the sense that the ribbon stops being written at
all — the ground would be left alone and the deck would carry the line. That is the only
one of the three that stops the intercity network fighting the terrain instead of
negotiating with it. *Flat city:* moves, and gains geometry it has never had.

**3 — A deliberately elevated line whose ends are reconciled with their cities.** Closest
to what is there now and closest to what §7n implements: the line is above the landscape on
purpose, and the only thing that has to be true is that the vehicle and the ribbon agree.
The open question it leaves is the ribbon: either stop writing it (the line is in the air,
so why flatten the ground under it) or keep it as a right-of-way. *What it costs:*
approximately nothing — deleting the `epxDest.Height = _line.Height` write, or raising the
whole line by a clearance above the higher of the two cities rather than the lower. *What
it does to the corridor:* removes the trench entirely if the write goes; leaves it as it is
otherwise. *Flat city:* if the write goes, the ground along 870 km of corridor stops being
flattened — the largest change of the three by area, and the only one that is purely a
subtraction. **This is the cheapest option and the one §7n's fix is compatible with as it
stands.**

**Not built. The remainder of (e) is carried forward as an open point.**

---

## (f) Where a new game starts, and where its coins go

`nogame.world.DropCoinModule` dropped 19 coins in a vertical column at hard coded world
**(164, 45…99, 137)** — no cluster, no player, no terrain, no fragment. Three separate
defects, of which only the first was reported.

### 1. The hard coded position, measured

The shipped world's start cluster is `Yelukhdidru`, `cluster-clusters-mydear-0`, at
`(-5.7712326, 0, 10)`, size 1000, `AverageHeight` **37.76**. Its first estate with no
building on it is at `(97.84, 0, 202.38)`, so the player appears at
`<92.065094, 137.76129, 209.37798>`.

- The column is **102.05 m away in plan** — inside the right city, at a fixed spot in it,
  as the ledger said, but "hundreds of metres" is 102.
- It spans `AverageHeight + 7.2 … AverageHeight + 61.2`, i.e. **38.8 m below the player's
  own start at its top**. The player falls from `AverageHeight + 100` and never reaches it.

**The vertical shape was nearly right and nobody noticed.** A 57 m column of coins hanging
in the air over a spawn point that falls 100 m is a thing to fall through; it was simply
hanging 102 m to one side of the fall.

### 2. The ordering, and why the operator was told to ask instead

`DropCoinModule` is the **only** consumer of `Saver.OnCreateNewGame` in the entire tree —
checked, because the alternative was to move when that runs. It is called from
`AutoSave._loadCreateOffline` with a brand new `GameState` whose `PlayerPosition` is
`Vector3.Zero`, and that zero is precisely what makes `PlayerPosition.GetPlayerPosition`
resolve a start lazily, later. Worse, `Saver.CallOnCreateNewGame(object gs)` **never passes
`gs` to its operators at all**, and `AutoSave.GameState` is still null at that moment, so
the operator could not read it even if it wanted to.

**Chosen: the operator asks, and the answer is remembered.** Moving `CallOnCreateNewGame`
after the start resolves would restructure the load path for one caller; having the coin
module resolve a start of its own would put a second copy of the resolution in the tree,
which is the shape of half the defects in this document. So `engine.world.PlayerStart` owns
it: `Find()` resolves once and hands the same `StartPose` to everyone afterwards. That is
not tidiness — the coins are placed at create-new-game time and the player when the hover
module sets up, and **which estate is free depends on which fragments have been generated
in between**, so two calls at two times are two different answers.

**The one ordering consequence, stated rather than discovered:** the coin operator now
triggers the start cluster's street generation, so `ClusterCompletedEvent` for that cluster
fires during create-new-game instead of at preload. `TaxiNpcSpawnerModule` is already
subscribed by then (it is a `GameSetup` dependency); `TaleModule` and `Narration` are not,
because `Gameplay` activates afterwards. `TaleSpawnOperator` populates a cluster on demand
for exactly this reason and says so in its own source; `Narration`'s
`_onClusterCompletedAutoTrigger` reads `quest.autoTrigger`, which is **not set anywhere in
the shipped configuration** — it is a test-harness setting. TALE 200/200 is unchanged.

### 3. The double add, which no baseline reaches and every city would have hit

`ClusterDesc.FindStartPosition` answered in **cluster relative** coordinates on the estate
branch and in **absolute** ones on the "no free estate" branch, and both call sites —
`PlayerPosition._findStartPosition` and `joyce.ui.Clusters` — added `cluster.Pos` to
whatever came back. So the fallback spawned the player at `2 × cluster.Pos`: over the
shipped world's 70 cities, a median **36.6 km** from the city it was meant to start in, and
**outside its own city for 69 of the 70**. The exception is the start cluster, whose `Pos`
is 11.5 m from the origin — so a fixture built on a city near zero, which is what the test
harness makes, would have shown nothing at all.

`StartPose` carries the frame in the name of its one field, `V3World`, and both branches go
through `PlayerStart`, which owns the frame, the drop height and the offset.
`FindStartPosition(out, out)` is gone rather than corrected, so a caller that still adds
`Pos` does not compile.

**The fallback is not hypothetical.** `QuarterGenerator` puts a building on an estate as it
traces it, and on **seed000/500 it succeeds on all three**, so the smallest baseline city
takes the fallback branch on a freshly generated world with no fragment operator having run
at all. Which estate is free is a property of the generator, not of play.

### The column

19 coins, 3 m apart — the shipped count and the shipped spacing — hanging directly under
the start with the top one 3 m below it, so the whole 57 m of it is inside the fall and
above the ground. The player falls through all of them. Coins carry
`PHYSICS_DETECTABLE | PHYSICS_CALLBACKS` and **not** `PHYSICS_TANGIBLE`, so a column in the
flight path reports contact without pushing the ship.

### The default FLAT game moves: the coins, and only the coins

- **All 19 coins move 102.05 m in plan and +35.76 m in Y**, uniformly.
- **The player does not move at all**: `<92.065094, 137.76129, 209.37798>`, bit for bit,
  because the start cluster's `Pos.Y` is exactly 0 and the estate branch is the shipped
  expression term for term. Asserted as such, not as a tolerance.
- **The debug cluster beam drops by each city's own `Pos.Y`** — median 22.94 m, max
  38.69 m, exactly 0 for the start cluster. That is the nominal elevation
  `GenerateClustersOperator` draws at random when it lays the cities out and that
  `ClusterBaseElevationOperator` then measures and replaces; `joyce.ui.Clusters` was adding
  both. It is a debug beam, and being a debug beam is why nothing noticed.

---

## Mutation survivors

Twenty-four mutations. **Three survived, and all three were then killed; a fourth survives
and proves something.**

| mutation | outcome |
|---|---|
| the clearance becomes zero | caught, 12 |
| the track takes the HIGHER city | caught, 15 |
| one route end keeps the station's own Y | caught, 11 |
| the vehicle sits on its track | caught, 11 |
| the vehicle takes one city's average again | caught, 2 |
| the vehicle flies at a constant | caught, 1 |
| the track moves under the vehicle | caught, 1 |
| the estate branch forgets the cluster origin | caught, 3 |
| the fallback adds the origin twice again | caught, 5 |
| the estate offset flips | caught, 3 |
| the facing is taken in world space | caught, 3 |
| the coin column goes up | caught, 4 |
| the coin column outgrows the fall | caught, 4 |
| the coins go back to a fixed place | caught, 1 |
| the coin module resolves its own start | caught, 2 |
| the player resolves its own start | caught, 1 |
| `FindStartPose` always falls back | caught, 1 |
| the debug beam adds the origin again | caught, 1 |
| `Find` resolves afresh every time | caught, 1 |
| a world that is not there yet is remembered as the void | caught, 1 |
| **`Network` scales the shared track height away** | **SURVIVED** |
| **the estate branch adds the cluster's nominal `Pos.Y`** | **SURVIVED** |
| **`PoseIn` stops skipping invalid blocks** | **SURVIVED** |
| **the route direction goes back to the raw stations** | **SURVIVES, deliberately** |

1. **`Height = 0f * IntercityLine.TrackHeightOf(...)`.** `nogame.intercity.Network` is in
   nogameCode, which the test assembly does not reference, so a scan is the only
   instrument — and a scan for `IntercityLine.TrackHeightOf(` is satisfied by a call whose
   result is then scaled, offset or thrown away. This is §7m's *"a driver is a call, not a
   mention"* one turn further on: **a call is not an assignment.** The scan is a
   whitespace-insensitive regex over the whole assignment now, and the vehicle's own call
   site is matched as the complete expression `_createIntercity(line.StationA.Position,
   line.StationB.Position, line.Height)` for the same reason.
2. **Adding `clusterDesc.Pos.Y` to the estate branch's height.** Every test used the real
   start cluster, whose `Pos.Y` is 0 — so the whole fixture set was blind to the one
   component of `Pos` the fix deliberately drops. A city at `Pos.Y = 38.69`, the world's
   worst, now asserts the two agree.
3. **`if (false) continue;` round the `IsInvalid` skip in `PoseIn`.** All 3 / 10 / 82 / 445
   blocks of all four baselines come out valid, so no amount of real data distinguishes a
   `PoseIn` that skips discarded blocks from one that does not. Same shape as §7j's
   `Fragment.PartitionContains` survivor, and the same remedy: a real city with one block
   marked invalid by hand and a free estate planted on it.
4. **Taking the route direction from the raw stations instead of the levelled ends.**
   Survives everything and always will: `vuAB` feeds only `SegmentEnd.Right`, which feeds
   only `SegmentNavigator._defaultPosition`'s orientation, which the first `NavigatorBehave`
   overwrites before anything reads it. The mutation is the proof that the field is dead;
   the expression is kept in its shipped shape rather than deleted, so that the diff against
   what shipped is only the height.

---

## An existing gate caught this work, and was updated rather than relaxed

`ClusterGroundHeightTests.OnlyKnownSitesAssumeACityIsFlat` failed on both new files the
moment they were written, which is what it is for. `engine.world.IntercityLine` and
`engine.world.PlayerStart` are on the allow list with reasons — an intercity line is
defined on two cities' averages, and a new game begins above a city as a whole. The same
test's **stale** half then required removing two entries that no longer read it:
`GenerateCharacterOperator` and `IntercityTrackElevationOperator`, both of which had been
listed as "intercity, not converted yet" and now name neither city.

No network fingerprint and no `street-geometry.json` baseline moved.

---

## Found and NOT fixed

- **`Saver.CallOnCreateNewGame(object gs)` ignores its argument.** It takes the new
  `GameState` and hands its operators nothing, so an `IWorldOperator` on that list cannot
  see the state it is being created for even in principle. Left because the one consumer
  now has a better source than the `GameState` would be, and changing the signature touches
  a public engine API for no live caller.
- **`AutoSave.GameState` is null while `OnCreateNewGame` runs.** The getter checks
  `_isAutoSaveActive`, which is already true, so an operator that asked would get a
  `NullReferenceException` rather than a diagnosable refusal.
- **`IntercityTrackElevationOperator`'s AABB named `ClusterA` at both stations**, and a
  height the operator does not write. Corrected in passing and **inert**:
  `ElevationOperatorIntersects` only ever asks `IntersectsXZ`.
- **`Line.Width = 5f` is not the width of anything.** The band the operator actually writes
  is `minDist = 2 · stepX` = 40 m either side, i.e. ~80 m, while `Width` is used only by
  `ElevationOperatorIntersects`'s fine test — so the operator can reject a fragment its own
  writing pass would have touched. Not observed to matter, because the AABB test that runs
  first is far coarser.
- **Which estate is free is a race, not a place.** `FindStartPose` returns the first estate
  with no building, and buildings arrive as fragments generate. Memoising makes everyone
  agree with each other; it does not make the answer stable across a *session boundary*, so
  a new game started twice in one process gets the same start and one started in two
  processes may not.

---

# §7o — The kerb rests on the carriageway (2026-09-02)

Reported from play of the **now-default** terrain-following city, with a screenshot of a
road running diagonally past a pale pavement strip:

> *"I still can observe a small gap between the bevel of the sidewalk and the street."*

There is no sidewalk object. `GenerateClusterQuartersOperator` extrudes a block's outline up
by `MetaGen.QuarterSidewalkOffset` (0.15 m), so **the top face is the pavement, the sides are
the "bevel", and the block's outline is the line along which two independently generated
meshes — the block floor and the road — are supposed to meet.** Nothing said they did.

> **This is the first round of this work in which the flat city is no longer the shipped
> city.** `1c54a9e4` flipped `joyce.DisableClusterFlattening` to true by default. The flat
> path and its gates still exist and still matter; what follows says what each city does.

---

## What the gap is: HEIGHT, and only on a slope

Four candidates were measured before anything was diagnosed. Three of them are not it.

### It is not a plan gap — the kerb line IS the carriageway's edge

A block corner is a section point of its own junction (§7i), and the two section points
bounding one stroke at its two ends lie on the **same offset of that stroke's centre line**:
`StreetPoint._computeSectionArrayNoLock` offsets each arm's own line by that arm's own half
street width, and the direction reversal between "leaving A" and "arriving at B" cancels
against the sign of the offset. So the block edge between them is collinear with the road's
edge by construction. Measured as the deviation of a corner from `StreetWidth()/2` off the
centre line, over every boundary edge of the four baselines:

| city | edges | median | p90 | p99 | edges > 0.25 m | > 1 m |
|---|---|---|---|---|---|---|
| seed000/500 | 16 | 0.0000 | 0.0000 | 0.0084 | 0 | 0 |
| Yelukhdidru/800 | 49 | 0.0000 | 0.0000 | 0.0011 | 0 | 0 |
| seed000/1500 | 394 | 0.0000 | 0.0001 | 0.0009 | 0 | 0 |
| Yelukhdidru/3000 | 2477 | 0.0002 | 0.0008 | 0.0205 | **11** | **11** |

The median is the 0.1 m grid `StreetPoint.SetPos` quantises junction positions onto.
Nothing at all sits between 0.25 m and 1 m: the 11 outliers are a **separate, plan-level
defect** (see *Found and not fixed*), not a spread.

### It is not a missing face and it is not z-fighting

The block floor is built `addFloor: false`, so there is no underside; but the kerb's bottom
edge is exactly the carriageway's edge in plan, so where the two agree in height there is no
seam to close and where they do not the gap is a real vertical one, not a coplanar shimmer.
At the sizes measured below (median half a metre) the 16-bit depth buffer is irrelevant —
its quantum is 38 mm at 50 m.

### It IS a height gap, and it is exactly zero in the flat city

Measured against the road mesh's **own triangles**, read barycentrically at nine points along
every block edge, with the kerb's underside taken as the block floor outline's own linear
interpolation between its two corners:

| city | ground | p05 | median | p95 | worst \|Δ\| | \|Δ\| > 0.15 m | \|Δ\| > 0.5 m |
|---|---|---|---|---|---|---|---|
| seed000/500 | flat | 0.000 | 0.000 | 0.000 | **0.000** | 0.0 % | 0.0 % |
| seed000/500 | shipped terrain | −0.095 | 0.000 | +0.086 | 0.352 | 6.2 % | 0.0 % |
| Yelukhdidru/800 | flat | 0.000 | 0.000 | 0.000 | **0.000** | 0.0 % | 0.0 % |
| Yelukhdidru/800 | shipped terrain | −0.565 | 0.000 | +0.543 | 1.447 | **28.1 %** | 11.3 % |
| seed000/1500 | flat | 0.000 | 0.000 | 0.000 | **0.000** | 0.0 % | 0.0 % |
| seed000/1500 | shipped terrain | −0.553 | 0.000 | +0.562 | 3.206 | **28.2 %** | 11.4 % |
| Yelukhdidru/3000 | flat | 0.000 | 0.000 | 0.000 | **0.000** | 0.0 % | 0.0 % |
| Yelukhdidru/3000 | shipped terrain | −0.566 | 0.000 | +0.546 | **6.491** | **30.6 %** | 11.7 % |

> **The flat city is exactly 0.000 m at every percentile of every city.** So the answer to
> *"does this exist in the flat city"* — which the brief rightly called the most useful thing
> to establish — is **no**, and this is the first item in this ledger of which that is true
> without qualification. It is a pure consequence of the terrain-following city, and it
> became visible the day that became the default.

The sign is symmetric: the kerb hangs over the road as often as it sinks into it. At a
quarter to a third of positions the disagreement exceeds the whole 0.15 m kerb, which is when
you see under the pavement rather than merely see a bad kerb; at a ninth it exceeds half a
metre. At driving distance a 0.5 m band of terrain along the edge of a road is not subtle,
and the worst edge of the 3000 m city shows 6.5 m.

---

## The cause: one window along the centre line against two chords along the kerbs

`_shearOntoSlope` builds a stroke's surface flat at the A end's height and then lifts every
vertex. It used to lift by **one window measured along the stroke's centre line**: flat at
`hA` up to `damax` — the further along of the two section points at A — climbing to `dbmin`,
then flat at `hB`.

That window exists for a real reason, recorded in its own doc comment and re-proved by the
mutation testing below: a junction cap is a **flat fan at that junction's one height**, so the
road can only meet it if the road is flat over the same footprint, and heighting a corner by
its own axial projection instead tore two strokes apart by up to 1.8 m at a 15° bend.

But the kerb is not measured along the centre line. It is a **straight chord between two
section points**, one at each junction, each carrying its own junction's height. Chord and
window agree at both ends — which is why measuring at corners shows nothing, and why §7c
could fix the corners and leave this — and disagree everywhere in between by

```
(damax − d_sec) / (d_secB − d_secA) · (hB − hA)
```

on whichever side's section point is the nearer of the two at that junction. With a junction
footprint reaching 7.6–10.6 m into its stroke at the median (§7b) and a relaxed grade of
5–14 %, that is the half metre the table shows.

---

## What was implemented: each side of the road climbs between its own two corners

`engine.streets.generation.RoadSurface` owns it. Given a stroke's four section points and its
two junction heights, `HeightAt(plan)` picks the kerb line the position belongs to and
interpolates between that side's own pair.

**This is exact rather than close, and for two reasons at once:**

- at either end the chord parameter is 0 or 1, so a corner carries its junction's own height
  — the property the single window existed to protect, delivered without a window;
- in between, the axial coordinate along the stroke is an **affine** function of position
  along the chord, so interpolating in one is interpolating in the other, and the
  carriageway's edge is the same straight segment in space as the kerb's underside.

Measured on the same nine points per block edge, over the same four cities:

| city | ground | p05 | median | p95 | worst \|Δ\| | \|Δ\| > 0.15 m |
|---|---|---|---|---|---|---|
| seed000/500 | shipped terrain | −0.000 | 0.000 | +0.000 | **0.000** | 0.0 % |
| Yelukhdidru/800 | shipped terrain | −0.000 | 0.000 | +0.000 | **0.000** | 0.0 % |
| seed000/1500 | shipped terrain | −0.000 | 0.000 | +0.000 | **0.001** | 0.0 % |
| Yelukhdidru/3000 | shipped terrain | −0.000 | 0.000 | +0.000 | **0.003** | 0.0 % |

Three millimetres at the worst of 22 000 positions on a city 3 km across is single-precision
noise, not a residual.

### Which side a vertex belongs to comes from the chords, not from a sign

The obvious rule — the sign of the offset from the centre line — is right 2470 times out of
2477 and wrong where it matters. `StreetPoint`'s section array falls back to an averaged
offset when two arms are so nearly collinear that their offset lines meet more than 63 m out,
and such a corner can land on the far side of the centre line; **7 of the 2477 block edges of
`Yelukhdidru`/3000 have their two ends on opposite sides.** A corner assigned to the opposite
chord takes a height that is not its junction's, which is the defect being removed. Distance
to the chord answers it exactly, because a point ON a chord is at distance zero from it — and
the mutation that uses the sign instead is caught, on that city only.

### THE FLAT CITY DOES NOT MOVE, and neither does any ramp

`_shearOntoSlope` returns before touching a vertex when the two junction heights are equal,
which is every stroke of a flat city. `street-geometry.json` and the network fingerprints are
unmoved; `QuarterFloorTests.AFlatCitysFloorIsUnchanged` and
`KerbSeamTests.AFlatCitysRoadIsUntouched` assert it as **equality**, not as a tolerance.

A **straight** junction puts both section points at the same axial distance, so both sides
share one window and the new rule reduces to exactly the old expression. Every ramp
`OverpassBuilder` builds is straight, so `RampGeometryTests` is unchanged float for float and
multilayer geometry is untouched.

**What DOES move is the terrain-following city's carriageways**, and only their vertex
heights and normals: no vertex moves in plan, none is added or removed, and no index changes.

### The overlapping-footprint branch is sheared too, and it never was

`_generateStreetRun` returns early when the two junction footprints overlap — a stroke so
short there is no carriageway between them — after emitting a four-corner filler quad. That
branch **skipped the shear entirely**, leaving the quad flat at the A end's height while both
kerbs beside it climbed to the B end's. It is sheared now; its four vertices are the four
section points, so each lands on its own junction's height.

None of the four baselines contains such a stroke. `seed008`/500 does — the seed
`StreetGeometryTests` found by instrumenting that branch — and it is in the new gate's city
list for exactly that reason: without it, deleting the shear call there passes everything.

### One expression now says how high the road is at a junction

`RoadSurface.HeightAtJunction` — ground + `CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE` + the deck.
It was written out **five times**: the junction cap's fan, the stroke's two ends, the deck
collider's two ends, the junction collider's height (already hoisted, as
`JunctionCollider.SurfaceHeightOf`, and now folded in), and the block floor's outline. The
block floor's copy used `MetaGen.ClusterStreetHeight` — **a different constant that also
happens to be 2.0** — and dropped the deck term, so a block cornering on a raised junction
would have had its kerb a whole deck below the road it meets. Both are zero-difference in
both shipped cities today; one expression instead of two is the point, and the
`ClusterStreetHeight` / `CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE` pair is exactly the shape §7c
and §7g were both bitten by.

---

## Mutation survivors: two of fifteen, both then killed

1. ⚠️ **Deleting the shear call in the overlapping-footprint branch survived the whole
   suite.** Not because the gate was weak but because **no baseline city contains such a
   stroke** — the branch is reached by very short strokes only. Killed by adding `seed008`/500
   to the gate's city list, where it fails
   `TheCarriagewayMeetsEveryJunctionCapAtItsCorners`. This is §7j's `PartitionContains`
   lesson once more: a case that real data does not produce is invisible to any amount of it,
   and the remedy is to go and find data that does.
2. ⚠️ **Removing the clamp on the chord fraction survived everything, and provably always
   will from the operator's side.** Every vertex `_generateStreetRun` emits lies between its
   own side's two corners — the rows run from `damax` to `dbmin`, both inside every side's
   span, and the wedge points are at other corners' axial distances — so the clamp is dead
   code for the emission and alive only for a caller that asks about somewhere else. Killed
   by `RoadSurfaceTests`, which asks about somewhere else. Recorded rather than deleted:
   "this bound cannot be reached from the shipped call site" is a thing worth knowing, and
   the next caller will not be the operator.

Killed on the first attempt: reverting to the single centre-line window (5 tests); a second,
**still correct** copy of the junction height inside the streets operator (the source scan);
the block floor computing the road height itself again (the source scan); `_isRight` always
answering one side (14); height by axial projection over the whole stroke, i.e. the shape
that predates the window (15); dropping the deck term (6); dropping the street offset (25,
including three geometry baselines); a normal that is always straight up (4); never shearing
at all (21); crossing the two sides at the B end (6); the side taken from the sign of the
lateral offset (1, on the largest city only); and no guard for a side with no run
(`RoadSurfaceTests`).

---

## Two existing gates were superseded, and their old text is recorded

Both are in `StreetHeightSourceTests`, both were written **for** the single window, and both
assert a property that the surface no longer has because the surface is now warped rather
than ruled.

1. `HeightRisesMonotonicallyAlongABentStroke` sorted **every** vertex of a bent stroke by
   axial distance and required one monotone sequence, on the stated grounds that *"the road
   was held flat over each junction's footprint and climbed over a single window between
   them"*. The two sides of a bend do not span the same window, so interleaving them is no
   longer a sequence at all: it fell back by 0.04 m. Now
   `HeightRisesMonotonicallyAlongEachSideOfABentStroke`, per side, and nothing within a side
   is weakened.
2. `TheSlopeNormalMatchesTheGradientOfTheSurface` took the lowest and highest climbing vertex
   of the whole stroke and required every normal perpendicular to that one gradient. Across
   the two sides the mixture came out at **8.9 %** against the **13.1 %** each side actually
   carries. Now measured within one side, with the requirement unchanged.

`TwoStrokesAgreeOnTheHeightOfTheJunctionTheyShare`, `TheRoadIsFlatWhereItMeetsABentJunction`
and `TheJunctionCapMeetsTheStrokesThatEndThere` — the three gates the window was built for —
pass untouched, and all three fail under the "project over the whole stroke" mutation.

**No network fingerprint and no `street-geometry.json` baseline moved.**

Tests: `tests/JoyceCode.Tests/engine/streets/KerbSeamTests.cs` (27, including
`RoadSurfaceTests`), which builds each stroke's carriageway on its own and reads it
barycentrically over five real generated cities on four grounds.

---

## Found and NOT fixed

- ⚠️ **11 block edges of `Yelukhdidru`/3000 are not on their own stroke's edge at all**, by
  up to 62 m — `StreetPoint._computeSectionArrayNoLock`'s `dist2 > 4000` fallback for
  near-collinear arms, which replaces the intersection with an averaged perpendicular offset.
  **⚠️ Six of the eleven were fixed on 2026-09-03 and this attribution was wrong for all of
  them — see §7q.** The fallback is not what put them there; `geom.Line.IntersectInfinite`
  was, and the fallback itself only ever fires at 179.9999–180.2983°, where it is right. The
  remaining five are a block ring that skips a junction.
  That is a **plan** defect: those blocks' kerbs are simply somewhere else, and no height rule
  can put them on a road they do not run along. Not fixed because moving a section point
  moves the block outline, the estate, the `ClipperOffset` footprint, the building and its
  shops — i.e. it moves buildings, in both shipped cities. The gate counts them and refuses
  to let the count grow.
- **Two strokes' carriageways can OVERLAP in plan** near the same near-collinear junctions,
  by up to 45 m of a 75 m stroke, so "how high is the road here" has two answers differing by
  1.6 m. Same root cause. The gate measures a block's kerb against the carriageway it
  actually runs along, which is the honest question; the overlap itself is untouched.
- **A carriageway's rows are emitted at exactly ±`StreetWidth()/2` while one section point of
  `Yelukhdidru`/3000 is 0.19 m inside that**, so the surface overhangs its own boundary there
  by a couple of decimetres and, on a 17 % grade, shows a 0.13 m step. One corner of 9878.
  Left; the junction-cap gate asserts on the carriageway's own vertex, where the question is
  unambiguous, and says so.
- **0.2 % of the sampled kerb positions of `Yelukhdidru`/3000 are not covered by their own
  stroke's carriageway at all** (48 of 22194; 8 of 3546 on `seed000`/1500; none on the other
  two). Identical in the flat city, so it is plan coverage and pre-existing. Bounded by the
  gate at 0.5 %.
- **`DeckCollider` still tilts across each junction footprint**, and its own height expression
  is still inline — §2.3, unchanged, and now the only remaining inline copy of the road height
  in the streets operator is not this one but the flat city's fragment floor plane, which is
  built from `AverageHeight` and is a different quantity.

---

# §7p — The citizen keeps to its own pavement (2026-09-03)

The last open plan-level defect in the ledger, recorded by §7m as *found and NOT fixed*:

> ⚠️ **Roughly half the loop walker's waypoints are OUTSIDE their own block.** … The offset
> is 1.5 m perpendicular to the LEAVING edge, taken at the corner, so at an interior angle
> over 90° it lands past the arriving edge; the median block corner is 90.1–93.5°, which is
> exactly the coin toss those numbers show.

Not a terrain defect: it is **identical in the shipped flat city**, and fixing it moves that
city too. It is the loop `QuarterLoopRouteGenerator` builds for every citizen
`nogame.characters.citizen.CharacterCreator` makes — the commonest walker in the game.

## The angle condition is the other way round, and the ledger had it backwards

The measured symptom cannot distinguish the two readings, which is precisely how the
direction of an inequality survived being written down twice: the median block corner is
90.1–94.0°, so *either* reading predicts "about half".

Worked out rather than guessed: the shipped point is `corner + 1.5·n_leaving`, so it is on
the inward side of the **leaving** edge by construction and on the inward side of the
**arriving** edge exactly when `n_arriving · n_leaving > 0`. That dot product is `−cos θ`
for an interior angle θ. So it is inside for **θ > 90°** and outside for **θ < 90°** — the
**acute** corner is the failure, not the obtuse one.

Measured over the four baselines on the shipped terrain, at every corner whose two edges lie
on their own strokes (2918 of 2936; the 18 excluded are the `dist2 > 4000` near-collinear
fallback, §7o):

| | inside | outside |
|---|---|---|
| **acute** (θ < 90°) | **0** | **1243** |
| **obtuse** (θ ≥ 90°) | **1667** | **8** |

and every one of those eight exceptions is a corner of **90.000–90.002°**. Which is the
ledger's second point, also confirmed: **at exactly 90° the waypoint lands ON the kerb line**,
where inside-or-outside is a rounding decision and not a fact about the world.

## "50 % outside" is a poor description; the signed distance is the defect

Signed distance from the kerb, positive inside, at the loop's own waypoints:

| city | n | min | p05 | med | p95 | max | inside |
|---|---|---|---|---|---|---|---|
| seed000/500 | 16 | −0.55 | −0.55 | **+0.03** | 1.50 | 1.50 | 56.2 % |
| Yelukhdidru/800 | 49 | −1.15 | −0.95 | **+0.00** | 1.50 | 1.50 | 57.1 % |
| seed000/1500 | 394 | −1.14 | −1.06 | **+0.00** | 1.50 | 1.50 | 52.3 % |
| Yelukhdidru/3000 | 2459 | −1.15 | −1.02 | **+0.11** | 1.50 | 1.50 | 58.2 % |

**The median waypoint is on the kerb line**, and 14–38 % of them are within 5 cm of it. The
worst excursion into the carriageway is **1.15 m**, not the 1.5 m the offset would suggest —
because the point is 1.5 m off the leaving edge's *line*, and what it is measured against is
whichever edge is nearest.

And a walker walks the segments, not the corners. Sampled at ten positions along every
segment, the shipped walk is outside its own block at **10.2 / 13.2 / 16.8 / 15.3 %** of
positions, by up to the same 1.15 m.

## What was built, and the two candidates that were measured and rejected

**`engine.streets.generation.PavementWalk`**: the waypoint is the corner's own **mitre** —
the one point that is `offset` from **both** of the edge lines meeting there, on the inward
side of each — bounded in length by the block's own pavement width. It reuses
`SidewalkRing`'s geometry rather than deriving a second copy: `InwardNormalOf`, `MitreOf`
(hoisted out of `_mitreReach`, which was already computing exactly this vector to place
§7k's corner ramps), `SignedArea2Of` and `ContainsInPlan` are now the one place each of
those questions is answered.

**§7k rejected the mitre for the pavement SURFACE, and that reasoning does not carry over.**
A shared mitre vertex is bad in a mesh because the two rim cells meeting at it want two
different heights for it. A walker is a point: it has exactly one height and shares nothing.

**Rejected candidate 1 — the pavement's own inset ring (`SidewalkRing.InsetOf`), which was
the proposed fix.** It is tempting for exactly the right reasons: it is already validated by
`_isUsable`, it carries §7k's level-across heights, and walking on it would put the walker on
the drawn surface *by construction*. It does not work, for two independent reasons, and both
were measured rather than argued.

1. **Its points belong to EDGES and deliberately not to corners — that is its whole design —
   and a loop has to turn corners.** Joining consecutive inset points cuts across every
   corner, and where a block folds inward it leaves the block entirely. Measured over the
   four baselines, along the path: one point per corner is outside at **0.0 / 1.1 / 0.5 /
   1.2 %** of positions by up to **11.07 m**; both points of every edge, outside at **0.0 /
   0.3 / 0.1 / 0.3 %** by up to **6.20 m**. Against **0.0 %** for the mitre. 6–16 % of block
   corners are reflex, so this is not an edge case.
2. **`SegmentNavigator` cannot take two waypoints per edge.** It uses
   `PositionDescription.QuarterDelimIndex` as a *segment* index to pick the starting segment,
   and then writes it back as `(_idxNextSegment + count − 2) % count` and immediately does
   `_position.Quarter.GetDelims()[_position.QuarterDelimIndex]`. Segment index and delimiter
   index are the same number today only because the loop has exactly one segment per
   delimiter. Doubling the waypoints indexes a delimiter list of `n` with a number up to
   `2n−1` — an `ArgumentOutOfRangeException` on the first citizen to walk past the halfway
   point of its own block, not a renumbering.

**Rejected candidate 2 — a fixed 1.5 m along the bisector.** Measured: 100 % inside at
waypoints and along the path, so on the primary requirement it is as good as what was built.
It is rejected on the *width*: 1.5 m is three quarters of the way across a 2 m pavement
(887 of the baselines' 2918 corners) and is wider than a 1 m one outright.

## The offset, and the number no city can test

`PavementWalk.OffsetFor(w) = min(1.5, w/2)` — half the pavement, capped at the 1.5 m that
shipped. So the walk is *on* the pavement rather than at the edge of it, and on the 4 m and
6 m pavements that carry 67 % of the baselines' corners **the offset is unchanged from what
shipped**.

⚠️ **The four baseline cities contain no 1 m pavement at all** — 0 of 2918 corners. Widths
run 2 m / 4 m / 6 m, because `Quarter.SidewalkWidth` is 1 m only where downtownness is below
0.2 and no traced block centre of any of the four is. So the narrowest pavement the game can
build is a shape that unlimited real data cannot test — §7o's `seed008` lesson again — and it
is covered by fixture instead (`PavementWalkTests.ANarrowPavementHoldsTheWalkerOnIt`).

## What the walk is, exactly

Both ends of a segment are one offset from the **same** edge line, so **the whole segment is**:
the walk between two corners runs exactly parallel to its own kerb. Measured over the four
baselines, the perpendicular distance to the edge being walked is at most `OffsetFor(w)`
at **every one of the 32 098 sampled positions**, and never zero.

| city | n | waypoints inside | path inside | signed distance med / min |
|---|---|---|---|---|
| seed000/500 | 16 | **100 %** | **100 %** | 1.50 / 1.50 |
| Yelukhdidru/800 | 49 | **100 %** | **100 %** | 1.50 / 0.97 |
| seed000/1500 | 394 | **100 %** | **100 %** | 1.50 / 0.72 |
| Yelukhdidru/3000 | 2459 | **100 %** | **100 %** | 1.50 / 0.69 |

**No fallback for a refused block is needed**, which is the other thing the inset ring would
have cost. `SidewalkRing.InsetOf` refuses 1 / 0 / 3 / 7 blocks of the four, and the mitre is
defined at every corner of every ring regardless — it needs only the corner and its two
edges. The point is still **checked** rather than argued: a block narrow enough that one
edge's pavement reaches across to another's keeps the kerb line itself, which is where the
pavement is and is never in the road. That branch fires on **0 corners** of the four
baselines and is driven by fixture.

## The height, re-measured at the new position

Unchanged expression — `BuildingFooting.PavementHeightAt` — but the waypoint moved, so it was
re-measured against the block floor's **own triangles**:

| city | min | p05 | med | p95 | max |
|---|---|---|---|---|---|
| seed000/500 | −0.22 | −0.22 | +0.03 | 0.26 | 0.26 |
| Yelukhdidru/800 | −1.30 | −0.17 | −0.00 | 0.12 | 0.15 |
| seed000/1500 | −1.19 | −0.24 | +0.01 | 0.23 | 9.99 |
| Yelukhdidru/3000 | −3.41 | −0.28 | −0.00 | 0.29 | 2.75 |

⚠️ **§7m's ±0.23 m for the old waypoint was conditional on the waypoint landing on a block
floor at all, and 30–41 % of them did not** — they were over the road, where there is no
floor to be off. `n` was 10 / 29 / 206 / 1445 there against 16 / 49 / 394 / 2459 here.
**Every waypoint is on the block floor now**, and the residual that is left is §7k's corner
ramp, where the cap's surface is the block interior's rather than the rim's. Taking the
corner's own junction height instead was measured at the same points and is worse
(p05 −0.44 / −0.52 / −0.56 / −0.60), for the same reason §7m gave.

## THE DEFAULT FLAT CITY MOVES: every citizen's walk

The defect is a plan defect and is identical in both cities, so the fix is too. **Every
waypoint of every block moves in plan** — median 1.13–1.50 m, p95 3.2–3.5 m, worst **4.11 m**
— and **0.000 m at a corner whose two edges are collinear**, where the mitre reduces to the
shipped expression exactly. That is the sixth deliberate move of the default flat city in
this work stream, after §7i, §7j, §7l, §7m and §7n.

**Nothing moves in height in the flat city**, asserted as equality: every corner of a flat
block is at the average, so `BuildingFooting`'s edge interpolation is `h + t·0`, and moving a
waypoint in plan cannot move it in height. No network fingerprint and no
`street-geometry.json` baseline moved.

**What else changes.** `SegmentEnd.Right`/`Up` and `pod.Orientation` are now taken between
two walk points rather than two corners — the same vector to a few degrees, and
`SegmentNavigator.NavigatorBehave` overwrites the orientation on its first tick anyway
(§7n). The pod's labels — `QuarterDelimIndex`, `QuarterDelim`, `StreetPoint`, `Stroke` — are
untouched, and `EverySegmentNamesTheStreetItRunsAlong` still holds by identity.

## Mutation survivors: two of eighteen, both provably equivalent

| mutation | outcome |
|---|---|
| the generator goes back to the shipped offset | caught, 11 |
| the generator passes a constant 3 m width | caught, 4 |
| the generator passes a 100 m width | caught, 4 |
| the generator keeps the corner | caught, 8 |
| the walker goes back to the pad | caught, 4 |
| the walk uses only the leaving edge | caught, 14 |
| `OffsetFor` is always 1.5 | caught, 1 |
| `OffsetFor` drops the 1.5 cap | caught, 6 |
| the walk drops its containment check | caught, 1 |
| the walk drops its length clamp | caught, 4 |
| the walk clamps at three widths | caught, 10 |
| the walk assumes every block is clockwise | caught, 1 |
| the walk assumes every block is counterclockwise | caught, 17 |
| the zero-length-edge guard is gone | caught, 1 (only after strengthening) |
| `InwardNormalOf` flips | caught, 49 |
| `SignedArea2Of` always says counterclockwise | caught, 50 |
| the mitre is the average of the two normals | caught, 5 |
| `ContainsInPlan` always says yes | caught, 7 |
| **`MitreOf`'s two normals swapped** | **survives, and always will** |
| **`MitreOf`'s zero-denominator guard removed** | **survives, and always will** |

Both survivors are **equivalent mutants**, not holes, and both were checked rather than
assumed. `MitreOf` is `w(n₀+n₁)/(1+n₀·n₁)`, which is symmetric in its two arguments, so
swapping them cannot change any output. Removing the `denom < 1e-4f` guard lets a spike
divide by zero, and the resulting non-finite vector is refused by the `Single.IsFinite`
check on the next line — the same answer by a different route.

**One lesson, and it is the old one in a new coat.** *"The zero-length-edge guard is gone"*
survived its first attempt: `ARepeatedCornerIsLeftAlone` asserted only that the walk was
*inside* the block, and with an arbitrary direction substituted for the missing one the
point still lands inside a big convex block. The assertion is now **equality with the
corner** — a containment test cannot tell a guess from a refusal. Same shape as §7m's *"an
animation driver is a CALL, not a mention"*: the gate has to assert the thing that would be
different, not a consequence that survives being wrong.

**No source scan was needed anywhere in this fix.** `PavementWalk` and
`QuarterLoopRouteGenerator` are both in Joyce, and the test assembly drives both directly
over whole generated cities — §7m's *"put the arithmetic where a test can reach it"*, applied
before the fact rather than after a survivor.

## Two existing gates were superseded, not re-baselined

- **`QuarterLoopRouteTests.ASegmentStartsBesideItsOwnCorner`** asserted
  `(v2 − delims[i].StartPoint).Length() < 1.51f`, *"the 1.5 m is the step onto the
  pavement"*. A mitre is `offset/sin(θ/2)` from its corner and so is longer than the offset
  at every corner that turns. It now asserts the **stronger** bound the mitre is built to
  satisfy — within the block's own `SidewalkWidth` of its corner — which is what "still on
  the pavement" actually means. Measured: 0.5–3.6 m.
- **`AFlatCityLoopIsUnchangedFloatForFloat`** asserted all three components equal to the
  shipped expression. Its height half is still true and is still asserted as equality; its
  plan half is what this section refutes. Renamed `AFlatCityLoopMovesInPlanOnlyAndNotInHeight`
  and it now pins the size of the move in both directions, including that the least-moved
  corner moves under 5 cm — so the collinear reduction is exercised on real data and not only
  in a fixture.

Tests: `tests/JoyceCode.Tests/engine/streets/PavementWalkTests.cs` (15) and
`builtin/tools/QuarterLoopRouteTests.cs` (25, of which 8 are new).

## Found and NOT fixed

- ⚠️ **`SegmentNavigator` indexes a block's delimiters with a segment index, and that is
  already wrong for every route that is not the block loop.**
  `_position.Quarter.GetDelims()[_position.QuarterDelimIndex]` runs whenever the pod names a
  Quarter, and `GoToStrategyPart` hands `SegmentNavigator` a `StreetRouteBuilder` route
  together with the citizen's own pod — whose `Quarter` is its block. A street route longer
  than its block has corners therefore indexes past the end of `GetDelims()`, and
  `_setStartSegment` starts such a route partway along itself for the same reason.
  Pre-existing, untouched here, and it is the reason the walk stayed one waypoint per corner.
- **`PedestrianRoute.SidewalkOffset` is still a constant 1.5 m**, so the satnav walker has
  the width half of this defect: a lane does not know its block's `SidewalkWidth`. It is not
  visible on the baselines (no 1 m pavement, and 1.5 m ≤ w at 100 % of their corners) and it
  is not the *side* defect §7g fixed — the satnav walker offsets along a lane, between two
  corners, and is inside 100 % of the time. Left, stated.
- **Half of a block's warp still lives in §7k's corner ramp, and the walk turns its corners
  inside it.** That is the whole of the ±0.28 m height residual above. Removing it needs the
  cap's own triangulation at generation time, which the generator does not have.

---

# §7q — A junction corner is on both of the streets that meet there (2026-09-03)

§7o's *found and NOT fixed*, and the last plan-level defect the ledger carried:

> ⚠️ **11 block edges of `Yelukhdidru`/3000 are not on their own stroke's edge at all**, by up
> to 62 m — `StreetPoint._computeSectionArrayNoLock`'s `dist2 > 4000` fallback for
> near-collinear arms, which replaces the intersection with an averaged perpendicular offset.

Not a terrain defect: it is **identical in the flat city**, and fixing it moves that city too.
A junction's section array holds one point per adjacent pair of arms, and everything a city is
built out of hangs off it — the junction cap's corner, the block's corner (§7i), the end of
the carriageway (§7o), and through the block outline the estate, the `ClipperOffset`
footprint, the building and its shops.

## ⚠️ Both halves of the brief's diagnosis were wrong, and so was §7o's

The brief reasoned that the mitre sits at `w/sin(θ/2)` from the junction, so the 63.2 m
fallback must be triggered by θ → 0 — **a hairpin** — and that the fallback's own
`n = normalize(nc − np)` must then be normalising a near-zero vector and returning an
arbitrary direction. Measured over five generated cities and 4552 section points, before
changing anything:

| branch taken | n | wedge angle θ | \|nc − np\| |
|---|---|---|---|
| `doUseSide` (no intersection) | 427 | **179.9999 – 180.0001°** | 2.0000 |
| `dist2 > 4000` fallback | 46 | **179.9999 – 180.2983°** | **2.0000** |
| intersection accepted | 4079 | 28.5 – 319.0° | 0.49 – 2.00 |

> **Not one of the 473 fallbacks in five cities is a hairpin.** Every one is the
> *straight-through* case, which is exactly what the shipped code comment claims — *"these
> are pretty in-line streets"* — and that comment is right. And `|nc − np|` is **2.0000**,
> its maximum, in every single one of them: the vector being normalised is as far from zero
> as a difference of two unit vectors can be, so the fallback is not ill-conditioned at all.
> It is also *correct*: at θ = 180° the bisector at the average half width lands **on** both
> offset lines, and its worst residual over the corpus is 1.13 m against a mitre that is
> genuinely at infinity.

The blow-up is at θ → π rather than θ → 0 because that is where the two **offset** lines
become parallel, not where the arms do.

## What it actually is: `IntersectInfinite` in absolute world coordinates

`geom.Line.IntersectInfinite` solves by Cramer's rule on homogeneous line coordinates whose
constant term is `A.Y*B.X − A.X*B.Y`. On a cluster 3 km across that term is of order 2·10⁶,
and the solve then forms `g2*h3 − g3*h2` — a difference of two products of order 2·10⁸ whose
result is `det · x`. When the two arms are near-collinear the determinant `L_prev · L_curr ·
sin θ` falls to a few thousandths, the difference cancels away every significant digit, and
the answer comes back **tens of metres off both of the lines it is supposed to be the
crossing of**. The `d < 0.005` rejection inside `IntersectInfinite` does not catch it either:
that threshold is on the *unnormalised* determinant, so with 75 m arms it rejects only below
sin θ ≈ 10⁻⁶.

And the `dist2 > 4000` guard cannot see it, because it tests only **how far away** the answer
is: a cancelled intersection lands anywhere, and the eleven worst corners of
`Yelukhdidru`/3000 came back between 6.3 m and 56.3 m out — inside the guard, and accepted.

Off-line residual of every section point, measured against the two offset lines it is the
crossing of, over the four §7o baselines plus four hairpin-dense seeds:

| city | corners | median | p95 | p99 | worst | > 0.25 m |
|---|---|---|---|---|---|---|
| seed000/500 | 50 | 0.00001 | 0.00009 | 0.0008 | 0.008 | 0 |
| seed008/500 | 52 | 0.00000 | 0.00002 | 0.0000 | 0.002 | 0 |
| seed011/500 | 42 | 0.00001 | 0.00002 | 0.0000 | 0.000 | 0 |
| Yelukhdidru/800 | 130 | 0.00002 | 0.00010 | 0.0004 | 0.003 | 0 |
| seed000/1500 | 691 | 0.00004 | 0.00034 | 0.0743 | **6.16** | 2 |
| Yelukhdidru/3000 | 3629 | 0.00018 | 0.00121 | 0.0056 | **10.75** | **11** |
| seed027/1500 | 756 | 0.00004 | 0.00029 | 0.0008 | **27.30** | 1 |
| seed014/1500 | 734 | 0.00004 | 0.00050 | 0.1733 | **12.08** | 4 |
| seed013/1500 | 742 | 0.00003 | 0.00033 | 0.0023 | **25.24** | 4 |
| seed008/1500 | 718 | 0.00004 | 0.00044 | 0.0017 | **26.22** | 1 |

The four seeds were found by sweeping forty seeds at three sizes for junctions that take the
distance fallback — §7o's `seed008` lesson: a shape real data does not produce cannot be
caught by any amount of it, so go and find data that does. **The two baselines under 1 km
show nothing at all**, which is why this survived every previous round.

## What was implemented

`engine.streets.generation.SectionMitre.OffsetOf` answers the corner **from two unit normals
and two half widths**, and never forms an absolute coordinate — so its accuracy no longer
depends on where in the world the junction is. Writing the wedge angle as θ, the average half
width as `S` and half the difference of the two half widths as `D`, the mitre is

```
S / sin(θ/2)   along the bisector      +       D / cos(θ/2)   across it
```

and the two terms fail in two completely different places. The first is unbounded only as
θ → 0, a genuine hairpin. The second is unbounded only as θ → π **and only if the two arms
have different widths**, where two parallel offset lines a width apart have no common point.
Neither is a numerical artefact; both are the honest answer that there is no corner.

The symmetric term is exactly `SidewalkRing.MitreOf` — hoisted by §7p for the pavement walk,
reused here rather than written a second time — whose denominator `1 + n₀·n₁` is `2sin²(θ/2)`
and is therefore well conditioned in precisely the place `IntersectInfinite` is not.

Residual afterwards, same measurement, same cities: **0.00001 – 0.00006 m at every percentile
of every city**, with the only values above 0.25 m being the corners that were deliberately
cut back (below).

## The bound: relative to the width, and 3 rather than Clipper's 2

`dist2 > 4000f` is 63.24 m, which is a mitre limit of **6.7** on the narrowest street the
generator builds and **13** on the widest — i.e. no bound at all where an over-long corner
does the most harm. `SectionMitre.MitreLimit` is a multiple of the average half width, which
is what `ClipperOffset` already does with `JoinType.jtMiter` twenty lines away in
`QuarterGenerator._createBuildings`.

**It is not Clipper's default of 2, and the reason is measured.** A cut-back corner is by
construction **not on either carriageway edge**, so the limit is the one thing in this change
that can damage §7o's kerb seam. Corners cut back, over the eight cities and 7544 corners:

| limit | 1.5 | 2 | 2.5 | **3** | 4 | 6 | 10 |
|---|---|---|---|---|---|---|---|
| corners cut back | 1980 | 888 | 339 | **42** | 34 | 33 | 32 |
| block edges > 0.25 m off their own stroke | — | **1018** | — | **5** | 5 | 5 | 5 |

A limit of 2 cuts back one corner in eight and leaves a thousand block edges off their own
carriageway — worse than the defect being fixed. Thirty-two of the 42 cut back at 3 are the
degenerate straight-widening kind that no limit can help, so **the bound itself bites on ten
corners in eight cities**, and raising it to 4 or 6 buys nothing.

## §7o's three counts

Measured on the shipped terrain, before and after, over whole generated cities:

| city | off-line block edges | footprint reach into its own stroke, worst | kerb positions uncovered |
|---|---|---|---|
| seed000/500 | 0 → 0 | 13.6 → 13.6 | 0 / 144 → 0 / 144 |
| seed008/500 | 0 → 0 | 24.1 → 24.1 | 0 → 0 |
| seed011/500 | 0 → 0 | 16.3 → 16.3 | 0 → 0 |
| Yelukhdidru/800 | 0 → 0 | 23.0 → 23.0 | 0 / 441 → 0 / 441 |
| seed000/1500 | 0 → 0 | 31.6 → **24.3** | 8 / 3546 → 8 / 3546 |
| Yelukhdidru/3000 | **11 → 5** | 56.1 → **23.2** | **101 / 22293 → 63 / 22293** |
| seed027/1500 | 0 → 0 | 32.0 → **24.3** | 25 / 4023 → **41 / 4023** ⚠ |
| seed014/1500 | 0 → 0 | 44.0 → **27.1** | 54 / 4806 → 56 / 4806 ⚠ |
| seed013/1500 | **2 → 0** | 37.7 → **27.5** | **32 / 3483 → 0 / 3483** |
| seed008/1500 | 0 → 0 | 58.1 → **22.3** | 17 / 4365 → 17 / 4365 |
| **total** | **13 → 5** | | **237 → 185** |

and the block-edge collinearity §7o measured improves at **every** percentile, on the city
that had the defect: median 0.00015 → 0.00002 m, p95 0.00141 → 0.00005, p99 0.02046 →
0.00007.

⚠️ **Kerb coverage goes UP on two of the ten cities and that is not the mitre limit.** It is
identical at limits 3, 4 and 6, so it is the corrected mitre itself moving corners onto
ground the carriageway does not reach — the pre-existing plan-coverage defect §7o recorded as
*found and not fixed*, which is 0.2–1.2 % either way and identical in the flat city. It is
also why `seed027`/1500 is deliberately **not** in `KerbSeamTests`' city list: at 1.02 %
uncovered it exceeds that file's 0.5 % bound, and it did at 0.62 % before this change too, so
admitting it would mean tripling a bound for every city to accommodate one.

## BOTH CITIES MOVE, and here is how much

The defect and its fix are pure plan geometry, so they are identical in the flat city and in
the terrain one. **Seventh deliberate move of the default flat city**, after §7i, §7j, §7l,
§7m, §7n and §7p.

| what moves | n | median | p95 | p99 | worst | > 1 cm | > 1 m |
|---|---|---|---|---|---|---|---|
| section points | 6084 | 0.00012 | 0.0095 | 0.091 | **56.07** | 444 | 40 |
| block corners | 3934 | 0.00012 | 0.0053 | 0.057 | **48.12** | 145 | 10 |

Per block, which is the number that matters because a block carries one estate, one building
and its shops:

| city | blocks | with a corner moved > 5 cm | > 1 m |
|---|---|---|---|
| seed000/500 | 3 | 1 | 0 |
| seed008/500 | 4 | 0 | 0 |
| seed011/500 | 2 | 0 | 0 |
| Yelukhdidru/800 | 10 | **0** | 0 |
| seed000/1500 | 82 | 1 | 0 |
| Yelukhdidru/3000 | 445 | **27** | **6** |
| seed027/1500 | 84 | 2 | 2 |
| seed014/1500 | 96 | 7 | 1 |

So on the largest baseline city **27 blocks of 445 have a corner that moves more than 5 cm
and six move by more than a metre**; two blocks in the corpus move far enough that their own
centre point changes. Their estate, `ClipperOffset` footprint, building, shopfronts, shops,
TALE locations and nav crossings move with them. Everything else moves by less than a
millimetre, which is single precision on a different expression.

## ⚠️ `street-geometry.json` MOVED — all five entries

Reported rather than quietly rewritten. **No network fingerprint moved**: the section array is
computed from a stroke graph and never feeds back into it, so the streets themselves are
unchanged.

| city | before | after |
|---|---|---|
| seed000@500 | `v=439,i=618,h=01E3B517DC2BC4C8` | `v=439,i=618,h=425494645E2939AC` |
| seed008@500 | `v=421,i=594,h=197C48A833D476F4` | `v=421,i=594,h=A692D41F9EC531C1` |
| seed011@500 | `v=343,i=480,h=51FF5A9D211A92C6` | `v=343,i=480,h=7EBC56BCD8EE7098` |
| Yelukhdidru@800 | `v=1148,i=1626,h=B6C0B3FC54DD99AF` | `v=1148,i=1626,h=D56C2DBE869CC644` |
| seed000@1500 | `v=5912,i=8457,h=53D525E3341A0D26` | **`v=5900,i=8439,h=14DBCA63B9A9D93E`** |

Four of the five keep every vertex and every index and change only their hash, which is
sub-millimetre movement crossing the fingerprint's own `F3` rounding — those cities have no
corner that moves as much as 10 cm. `seed000`/1500 loses **12 vertices and 18 indices**: one
stroke's carriageway is emitted with a different number of rows because its junction
footprint no longer reaches 31.6 m into it. That one is the deliberate move.

## Mutation survivors: three of seventeen — one hole, one dead line, one equivalent

| mutation | outcome |
|---|---|
| restore the `IntersectInfinite` rule in `StreetPoint` | caught, 18 |
| no clamp on the mitre | caught, 6 |
| an absolute 63.24 m limit instead of a relative one | caught, 6 |
| drop the width-difference term | caught, 26 |
| the prev arm's inward normal flipped | caught, 39 |
| the average half width becomes the maximum | caught, 25 |
| `MitreLimit = 2` | caught, 18 |
| no parallel guard on the width-difference term | caught, 6 |
| the arm direction is not flipped for a stroke that ENDS at the junction | caught, 34 |
| the width-difference term's sign flipped | caught, 24 |
| reports a corner as cut back without cutting it back | caught, 5 |
| no clamp on the width-difference term | caught, 1 |
| `isClamped` is never reported | caught, 14 |
| **the hairpin direction is always the current arm's own normal** | **survived**, then caught, 1 |
| **the final "if that is still not finite" guard removed** | **survived**, and the guard was deleted |
| **`MitreOf`'s two normals swapped** | **survives, and always will** |
| `SidewalkRing.MitreOf`'s zero-denominator guard removed | survives, equivalent — §7p |

1. ⚠️ **The hairpin branch was not reached by anything.** Below about 1.3° the mitre's own
   denominator has cancelled away and the direction has to be recovered from the sum of the
   two normals instead; substituting the current arm's own normal — which is what the
   parallel case answers, and is *perpendicular* to the right answer — passed the whole
   suite, because the two cities with corners that sharp do not exist and the fixture stopped
   at 2°. Killed by `AnAlmostReversedCornerStillRunsAlongTheBisector`, which asserts
   **equality with the bisector** rather than that the point is somewhere between the arms:
   §7p's *"a containment test cannot tell a guess from a refusal"*, in the same shape again.
2. ⚠️ **The final `Single.IsFinite` fallback was unreachable AND ineffective, and mutation
   testing is how that got said out loud.** Every path already ends in a finite vector for
   finite input; for a NaN direction the fallback is built out of the same NaN. Deleted
   rather than tested, because a defensive branch nothing can reach is worse than no branch.
3. **`MitreOf`'s two normals swapped survives and always will** — it is `w(n₀+n₁)/(1+n₀·n₁)`,
   symmetric in its two arguments, so no output can differ. Recorded by §7p already.

## Two existing gates were superseded, not re-baselined

Both in `KerbSeamTests`, and both about the **count** of off-line block edges rather than the
seam itself.

1. `PlanTolerance`'s comment said all eleven off-line edges of `Yelukhdidru`/3000 were the
   section array's distance fallback: *"StreetPoint._computeSectionArrayNoLock falls back to
   an averaged offset when two arms are so nearly collinear that their offset lines meet more
   than 63 m out, and such a corner lands up to 62 m off the line. 11 of 2477 edges in
   Yelukhdidru/3000 and none at all in the other three."* The count was right and the cause
   was not — see *found and not fixed* below.
2. `TheKerbRestsOnTheCarriagewayAlongEveryBlockEdge` bounded them at `nOffLine <= 12`, *"up
   from the 11 the section array's near-collinear fallback produces"*. Now `<= 5`.

And one outside this file: `QuarterFloorTests.ThePadStillAgreesWithTheFloorInTheMiddleOfTheBlock`
asserted `Assert.Equal(mean, pad, 2)`, which **rounds both sides** to two decimals — so a
corner moving by 2·10⁻⁶ m took 18.3149986 and 18.3150005 to opposite sides of 18.315 and
failed a property that is exact. It now asserts `|Δ| < 0.005` directly, which is what two
decimal places means and is not a knife edge.

Tests: `tests/JoyceCode.Tests/engine/streets/SectionMitreTests.cs` (32).

## Found and NOT fixed

- ⚠️ **The five block edges still more than 0.25 m off their own stroke are a different
  defect, and §7o attributed them to the wrong thing.** Their corner is on its own edge lines
  to 10⁻⁵ m; what is wrong is that `delims[i].Stroke` is not the street that edge runs along.
  The block ring **skips a junction**: at the block centred on `(-56.7, 374.6)` of
  `Yelukhdidru`/3000, delimiter *i* names stroke 751 running from junction #586 to #656 while
  delimiter *i+1* stands on junction **#655**; likewise stroke 1752 (#123 → #1316) followed
  by #155, and stroke 1157 (#942 → #957) followed by #946. Three such edges, plus two of
  1.13 m that are genuinely cut-back corners. This is `QuarterGenerator`'s trace, it is
  identical in the flat city, and moving it moves blocks — so it is exactly the shape of what
  was just done, one layer up.
- **The kerb is still not covered by its own carriageway at 0.2–1.2 % of positions**, and on
  two cities that got slightly worse. Pre-existing, plan-level, identical in the flat city,
  and §7o already recorded it.
- **`geom.Line.IntersectInfinite` is unchanged**, and after this it has exactly one caller
  left in the shipping tree: `Line.Intersect`, used by
  `nogame.intercity.IntercityTrackElevationOperator` as a *boolean* rectangle test, where a
  cancelled intersection point is never read. The function itself would be well conditioned
  if it subtracted a local origin first; that is a one-line change with an unknown blast
  radius and nothing left that needs it.
- **`_isDebugPoint` and the `myVerbose` flag** are still hard-coded `false` locals in
  `StreetPoint`, one of them naming a world position from a debugging session long past.

---

# §7r — The satnav guideline follows the road's own profile (2026-09-05)

Reported from play of the now-default terrain-following city, with the owner's own
diagnosis attached:

> *"the navmesh being partially below the street. Seems logical to me if we draw navmesh
> streetpoint to streetpoint, without considering the flat junctions, whereas the street
> level has a flat junction between."*

**The diagnosis is right**, which is not how these have usually gone — it was wrong in
about half of the previous rounds. What follows checks it, measures it, and says what the
brief that came with it got wrong.

---

## What is actually drawn: the satnav guideline, and nothing else

**There is no navmesh in the shipped game.** `engine.joyce.components.NavMesh` and its whole
emission block in `GenerateClusterStreetsOperator` are inside `#if false`; the `//ng.p(...)`
navmesh vertex emission inside `_generateStreetRun` is commented out;
`engine.streets.GenerateClusterNavLanesOperator` is `#if false` from line 1 and does not even
compile as written. Searched exhaustively: `joyce.mesh.Tools.AddQuadXYUV` and
`Mesh.CreateListInstance` have exactly **one** caller anywhere that consumes a nav lane —
`engine.quest.ToSomewhere._onJunctions`, which builds the quest guideline ribbon.

So the thing the player is looking at is `builtin.modules.satnav.RouteRibbon`, the object §7g
already brought down off the vehicle hover height. The brief said this was "almost certainly"
it; it is it, and the two dead systems it warned against are dead exactly as described.

---

## The defect, measured

A car `NavLane` runs junction centre to junction centre and everything reading it
interpolates linearly between the two `NavJunction.GroundHeight`s — including the
intermediate junctions `_createBidirectionalLanes` inserts every 50 m, which
`NavJunction.Between` places by `Lerp`. So the ribbon is a straight **chord**.

The road is not that shape. `_generateJunction` fills each junction with a flat fan at
`RoadSurface.HeightAtJunction`, and §7o then gave each side of a stroke its own chord between
its own two section points. Along a street the profile is therefore **flat, ramp, flat**, and
chord and profile agree at the two junctions and nowhere between them: above the road over
the first cap by `Δ·a/L` and below it over the last by `Δ·b/L`.

Measured over five generated cities on the shipped terrain, at 21 points along every car lane
and at five lateral offsets across the ribbon's own 4 m width, against the road mesh's **own
triangles** read barycentrically:

| city | lanes | positions | median | p95 | p99 | worst | below the road |
|---|---|---|---|---|---|---|---|
| `seed000`/500 | 130 | 13 590 | 0.076 | 0.450 | 0.565 | 0.698 | 48.0 % |
| `seed008`/500 | 118 | 12 326 | 0.085 | 0.581 | 0.829 | 1.863 | 52.7 % |
| `Yelukhdidru`/800 | 330 | 34 490 | 0.143 | 0.706 | 1.063 | 1.602 | 48.2 % |
| `seed000`/1500 | 1 534 | 160 448 | 0.191 | 0.934 | 1.332 | 2.214 | 51.0 % |
| `Yelukhdidru`/3000 | 7 306 | 762 898 | 0.155 | 0.820 | 1.223 | 2.447 | 49.0 % |

Signed, it is symmetric: p05 −0.40…−0.74 m, p95 +0.28…+0.71 m. **Half of the guideline is
inside the road it is drawn on**, and the 0.1 m lift §7g derived is used up at a quarter to
a third of positions.

> ⚠️ **The brief's estimate of "on the order of a metre" is right at p99 and its own worst
> case is not reachable.** It reasoned from §7q leaving section points up to 27.5 m out; the
> worst actually observed is 2.45 m, and the largest deviations are ordinary long strokes on
> a 13 % grade rather than the pathological corners.

**In the FLAT city the same measurement is exactly 0.000 m at every percentile of every
city**, as expected and as asserted rather than assumed: all junction heights are equal, so
`RoadSurface.IsLevel` holds, chord and profile are the same constant.

---

## What was implemented: the lane carries the road it runs along

`NavLane.Surface` is the `engine.streets.generation.RoadSurface` of the stroke the lane runs
along — set on both directions and on every 50 m subdivision, for the same reason `KerbSide`
is (§7g): it describes the ground, not the direction of travel. `RouteRibbon` then takes
every ribbon corner's height from it.

**It is the same surface object the road was emitted from, not a second derivation of it.**
The four section points bounding a carriageway were thirty lines of angle-array and
section-array indexing inside `_generateStreetRun`; they are `RoadSurface.TryCornersOf` now,
called by the emission and by `RoadSurface.OfStroke`, which is what the nav map builds a
lane's surface with. That hoist is the whole mechanism: a ribbon built from its own reading
of "where does this carriageway begin and end" agrees with the road until one of the two is
edited, and the ribbon is drawn *on* the road, where a decimetre is the visible defect.

Three things follow on their own and were checked rather than assumed:

- **The ends do not move.** `RoadSurface` clamps each side's chord fraction, so a position
  over a junction cap gets that junction's own height — and `HeightAtJunction` is
  `GroundHeightAt(sp) + CLUSTER_STREET_ABOVE_CLUSTER_AVERAGE + LevelElevation`, which is
  exactly what `RouteRibbon.SurfaceHeightOf` computes from `NavJunction.GroundHeight`.
  Asserted as **equality**, over whole cities.
- **The flat city does not move at all** — `IsLevel` short-circuits the breakpoints, so a
  flat city gets one quad per lane at the same four floats as before.
- **The slope across the road comes for free**, and it is not negligible: the two kerbs climb
  between different pairs of section points, so at a bend the carriageway carries a real
  cross fall — measured between the two kerb lines at 0.10–0.15 m at the median, 1.0–1.2 m at
  p95 and up to **3.59 m**. A ribbon flat across its own width would sit a fifth of that off
  the road at each edge.

### The lift is unchanged, and its reasoning is now written where it can be violated

`Lift` stays 0.1 m and its derivation stays: the 16-bit depth buffer's quantum (6 mm at 20 m,
38 mm at 50 m, 0.15 m at 100 m) makes no fixed lift work at a route's far end, so the choice
is about the near end, and a tenth of `HoverSurfaceProbe.SurfaceClearance` cannot read as
floating. What is added to its doc comment is the thing this round proves: **a lift is not a
licence to be wrong by less than it** — the chord was a median 0.08–0.19 m out, i.e. more
than the lift, and 44–51 % of positions below the road.

### One quad per lane becomes one per straight piece of the road under it

The profile along a lane is piecewise affine with **four** breaks — one per section point,
because the two sides do not share theirs — so `RouteRibbon.BreaksAlong` subdivides at
exactly those, clipped to the lane's own span. That is exact for the surface rather than
merely finer, which uniform sampling would not be.

Cost, measured: **median 3 quads per lane, p95 3, max 5** — 12 vertices at the median against
4, and 0.98–2.5 quads per lane more than before. Over a whole 3 km city's 7 306 car lanes
that is 17 953 quads; a *route* is a few dozen lanes, so the real cost is a few hundred
vertices in a mesh drawn at `MaxDrawDistance` 10 000.

A quad also stopped being a **parallelogram**: `AddQuadXYUV` takes a corner and two edges and
computes the fourth corner, which forces the same cross fall at both ends of a span, and the
cross fall varies along a stroke. `joyce.mesh.Tools.AddQuadCornersUV` takes four corners in
the same order and builds the same two triangles.

### After

Same five cities, same 983 752 positions, same measurement:

| city | median | p95 | p99 | worst | more than its own lift below the road |
|---|---|---|---|---|---|
| `seed000`/500 | **0.011** | 0.160 | 0.250 | 0.379 | 5.68 % |
| `seed008`/500 | **0.002** | 0.161 | 0.293 | 1.246 | 3.23 % |
| `Yelukhdidru`/800 | **0.015** | 0.175 | 0.315 | 0.687 | 7.69 % |
| `seed000`/1500 | **0.021** | 0.248 | 0.457 | 0.938 | 9.45 % |
| `Yelukhdidru`/3000 | **0.018** | 0.180 | 0.322 | 1.298 | 6.74 % |

An order of magnitude at the median, 3.7–5.1× at p95, and signed p05/p95 of −0.05…−0.17 /
+0.10…+0.16 against −0.40…−0.74 / +0.28…+0.71.

---

## ⚠️ The residual is the ROAD's tessellation, and that is a finding, not an excuse

It is not zero, and where the remaining 0.16–0.25 m at p95 comes from was established rather
than assumed. **The surface reproduces the road mesh at the road's own vertices exactly**:
over the five cities, `RoadSurface.SurfaceHeightAt` at all 32 680 emitted carriageway vertices
is **0.000000 m off at the median and 8·10⁻⁶ m at p99**, with a tail of 0.07–0.21 m at the
handful of section points that are not exactly half a street width off the centre line (§7o
measured one of `Yelukhdidru`/3000's at 0.19 m inside).

So the model is right and **the mesh is a coarse triangulation of it**. A carriageway's rows
are emitted one texture length apart, and a texture length is `StreetWidth() * 4` — up to
88 m. Each row quad is split into two triangles whose diagonal departs from the bilinear
surface it is cut from by `s·u·(ΔR − ΔL)`, i.e. by a quarter of the difference between the
two sides' rise over that row at the quad's centre. That is where the worst cases sit
(`Yelukhdidru`/3000's 1.298 m is mid-lane on the centre line of a wide street), and it is a
property of the road, not of the ribbon: it is **invisible to the kerb**, which is why §7o
measured 0.003 m — a kerb line is where the road's vertices are.

Fixing it means shorter rows, which would move `street-geometry.json` for every city and
every seed. Not done, and recorded below.

### The lateral fraction was chosen by measurement

Where across the road a point is comes from the **ratio of its distances to the two kerb
chords** rather than from its offset off the centre line divided by the half width. Both were
built and measured; the offset form is **2.5 to 3× worse** — p95 0.29 / 0.40 / 0.44 / 0.49 /
0.53 m against 0.15 / 0.15 / 0.17 / 0.23 / 0.16, worst 2.07 m against 1.25 — because the
chords *are* the two lines the surface is emitted between, while the ±half-width offset is
only approximately where they are. The ratio is also exactly 0 and exactly 1 at every emitted
vertex, which is what lets `SurfaceHeightAt` agree with `HeightAt` identically at the kerbs
and leaves the road mesh untouched by its existence.

---

## The pedestrian ribbon does NOT share the defect, and the brief was right to ask

They are not symmetric, and it is not a nuance. A pavement lane runs from one block corner to
the next, each at `heightSource.GroundHeightAt(delim.StreetPoint)`, and the block floor's
outline is `RoadSurface.HeightAtJunction` at exactly those two junctions with the extrusion
adding `QuarterSidewalkOffset` — so `NavJunction.WalkingHeightOf` of the chord **is** the kerb
line, identically, and a 50 m subdivision stays on the same chord. Measured over every
sidewalk lane matched to its own block edge — 660 / 572 / 2 156 / 101 772 samples — the
ribbon is **2.3·10⁻⁵ m off the pavement at the worst**, 0.000000 at the median: single
precision on 1500 m coordinates, not a residual.

So `NavLane.Surface` is set on car lanes only, `RouteRibbon.SurfaceHeightAt` refuses it for a
pedestrian ribbon explicitly, and the pedestrian path is unchanged. A **crossing** is a third
thing again: both its ends are section points of one junction, so it is level at that
junction's walking height and stands exactly one kerb above the flat cap it crosses — which
is where a walker's feet go, and is deliberate.

Nothing shipped draws a pedestrian ribbon at all (§7f made every quest guideline `Car`), so
the guard is covered by a fixture rather than by a city — a guard no real data can make false
is a guard that can be deleted without anything noticing.

---

## Who else reads a lane's height — searched, and it is nobody

The brief asked for the scope check and the answer is narrow:

- **Cars are immune, confirmed.** No car entity uses a nav lane at all: `car3.CharacterCreator`
  places traffic from street points, and the player's ship takes its height from
  `HoverSurfaceProbe`'s raycast against the collider (§7b/§7f). `TransportationType.Car`
  appears in exactly four places outside the nav map, all of them quest guidelines.
- **Pedestrians are immune, confirmed, and for two different reasons.** The ordinary citizen's
  loop walker never touches a lane (§7p: `QuarterLoopRouteGenerator` + `PavementWalk` +
  `BuildingFooting.PavementHeightAt`). The satnav walker does take lane Y — through
  `PedestrianRoute.WaypointFor`, which reads `lane.End.WalkingHeight` — but that is a
  pedestrian lane, whose chord is the kerb line exactly, as measured above.
- **`engine.navigation.PipeController` and `RoutingGraph`** are built by `TaleModule` from the
  **pedestrian** network only.
- **Lane `Length`** is `Vector3.Distance` between junction positions and feeds A\* costs. The
  chord's length differs from the true profile's by well under a percent, and a cost is not a
  height.

So the guideline is the only genuinely affected consumer, and the fix is where the symptom is.

---

## What each city does

- **The terrain-following (shipped) city:** every quest guideline moves, by the distribution
  in the two tables above — median 0.08–0.19 m, up to 2.45 m — from cutting across the road's
  profile to lying on it. Nothing else moves: no lane, no junction, no route, no cost.
- **The flat city: the guideline does not move at all.** One quad per lane, and all four
  corners equal to the old construction's floats — asserted as `Assert.Equal` on `Vector3`,
  over every lane of five whole generated cities, and the arithmetic is written the old way
  (a rail at half a width, one width across) so that it is the same float and not the same
  place to within a rounding.

### ⚠️ One thing does move in the terrain city that is not the ribbon: 7–12 % of road vertices, by one ulp

`RoadSurface`'s per-side interpolation goes through `Single.Lerp` instead of
`HeightA + f·(HeightB − HeightA)`. The two differ by a unit in the last place at `f = 1` — the
sum of a height and a difference of two heights is not the second height — and `f` is exactly
1 at every corner of a stroke's B end and everywhere over its cap, which is where the whole
network is supposed to meet **at one number**. Without it the ribbon's B-end corner and the
junction's own height differ in the last bit, and the equality gate above cannot be written.

Measured over the five cities on the shipped terrain: **40 of 370, 26 of 350, 86 of 972, 549
of 4 978 and 3 188 of 26 010 emitted carriageway vertices move, by at most 7.63·10⁻⁶ m** — one
ulp at 60 m. **No `street-geometry.json` entry and no network fingerprint moved** (the
recorded geometry is emitted on a level source, where the shear returns before touching a
vertex), and no baseline file was rewritten. Stated because it is a change to the shipped
city's mesh, however small, and this stream states them before they land.

---

## Mutation survivors: five of thirty-eight, all then killed, and four of them named something real

1. ⚠️ **Drawing only the FIRST quad of each lane passed the entire suite.** Every corner stays
   right and only what is between them is lost — which is the defect itself — because the loop
   was at `ToSomewhere._onJunctions`, which needs a booted engine and is covered by a source
   scan, and **a scan sees the name of a call and not how many of its results are used**. The
   loop moved into `RouteRibbon.MeshFor`, which needs only lanes; the call site is one line;
   and `EveryQuadOfEveryLaneReachesTheMesh` compares the mesh's vertices against the quads
   **in order**, not merely their count. That second half matters: swapping two corners in
   `MeshFor` keeps the count, turns every quad inside out and faces the ribbon away from the
   camera — §7j's culled pavements in a mesh four vertices wide — and survived the count-only
   version.
2. ⚠️ **Dropping the cluster offset from `RoadSurface.OfStroke` passed everything.** Every
   generated city in every test file sits at `ClusterDesc.Pos = Vector3.Zero`, so asking a
   carriageway in cluster coordinates about a junction in world ones is invisible to all of
   them — while the shipped world puts 70 cities at a median 36 km out (§7n). Exactly §7n's
   own survivor (ii) in a new coat. Killed by `ACityAwayFromTheOriginKeepsItsRibbonOnItsRoad`,
   which builds `seed000`/1500 at (1234, −567) and measures it against its own road.
3. **`MeshFor` ignoring the transport type** — a pedestrian route silently drawn at
   carriageway height, one kerb into the slab it is drawn on. Killed by comparing the two
   meshes for the same lanes and asserting the difference is `QuarterSidewalkOffset` exactly.
4. **The `0/0` guard on the lateral fraction** survived twice. The first attempt at a fixture
   was a carriageway with no width, which does not reach it: two coincident kerbs have the
   same axial span, so the `hLeft == hRight` shortcut answers first. It is reachable only
   where the two kerb lines **cross** with different spans, and it is asserted there as
   equality with the exact blended height (35 m, 0.4 up one side and 0.3 up the other) rather
   than as "the answer is finite" — §7p again: *a containment test cannot tell a guess from a
   refusal*.
5. **Deleting `_generateStreetRun`'s `ErrorThrow` for a malformed junction** passed
   everything, and always would: no generated city has a stroke missing from its own junction's
   angle array. Pre-existing — the code it replaced had the same throw with the same
   reachability — and now covered two ways: `TryCornersOf` itself is driven by a fixture with
   an orphan stroke and asserted to return `false` with a reason, and
   `OnlyOneExpressionSaysWhereACarriagewayBeginsAndEnds` scans for the throw and for the
   absence of any second angle-array read in the file.

Killed on the first attempt: the ribbon ignoring its lane's surface, i.e. the defect restored
(5 tests); never subdividing (10); the `IsLevel` early return removed (5); car lanes given no
surface (15); pedestrian lanes given one (10); the lateral fraction pinned at the centre (10);
the lateral fraction taken from the centre-line offset, i.e. the measured alternative (10);
`SurfaceHeightAt` collapsing to `HeightAt` (5); left and right swapped at a stroke's B end
(20) and at its A end (19); the dead-end fallback losing the half width (10); `OfStroke`
taking the B height at both ends (20); reverting the interpolation to `hA + f·(hB − hA)`, i.e.
the one-ulp form (1); the two rails of a quad swapped (10); breaks clamped instead of clipped
(10); only the A-end breakpoints used (10); `BreaksAlong` measuring from the wrong end (5) or
not sorting (3); the lift removed (6); the corner read re-inlined (1, the scan); a corner
taking the height at the lane centre instead of its own position (2); `ContentOf` ignoring the
cluster position (1); the surface set on one direction only (16); `_endOf` never falling back
for a dead end (106); and `AxialAt` measuring from the wrong origin (13).

---

## Covered, and not

Everything above is driven over **real generated cities** through the shipping code:
`GenerateNavMapOperator.ContentOf` builds the lanes, `RouteRibbon.MeshFor` builds the ribbon,
`StreetGeometryHarness` builds the road, and the comparison is against the road mesh's own
triangles. `ContentOf` is new only in that its two stores are arguments — `ClusterDesc`'s own
accessors trigger street generation through the `I` container and the cluster cache, so as
long as they were read inside the method **nothing in the nav map operator could be driven at
all**, which is why §7 and §7h both had to stand in with source scans.

`ToSomewhere._onJunctions` still needs a booted engine and is still a scan — now for one line.

Tests: `tests/JoyceCode.Tests/builtin/modules/satnav/RouteRibbonRoadTests.cs` (60 across five
cities), plus `RouteRibbonTests` adapted to the strip form and
`KerbSeamTests.OnlyOneExpressionSaysWhereACarriagewayBeginsAndEnds`.

---

## Found and NOT fixed

- ⚠️ **A carriageway's rows are up to 88 m long, so the road mesh does not represent its own
  surface.** `texlen = StreetWidth() * 4`, and each row is two triangles; against
  `RoadSurface`, which reproduces every one of its vertices to 8·10⁻⁶ m, the emitted surface
  deviates by up to 0.92 m mid-row on the shipped terrain. It is invisible at the kerbs (where
  the vertices are, and where §7o measured 0.003 m) and invisible in a flat city, and it is
  the entire remaining residual of this round. Shortening the rows would move
  `street-geometry.json` for every recorded city, so it is a decision rather than a fix.
- **`seed008`'s overlapping-footprint strokes have two road heights at the same place.**
  Where two junction footprints overlap there is no carriageway between them, only the filler
  quad and both caps, and they disagree by up to 1.25 m — which is the whole of that city's
  worst case. §7o recorded the same thing for two overlapping *carriageways*; this is the cap
  version of it.
- **`RoutePlan`'s truncation junction** is built with `NavJunction.AtNavigationHeight` at a
  projected point part way along the last lane, so its `GroundHeight` is the chord's, not the
  road's — and the lane it belongs to is the real one, so the ribbon's last quad is right and
  only the synthetic junction's own field is off. Nothing reads it for a height.
- **`Vector3.Normalize` of a lane with no horizontal extent is still NaN**, unchanged from §7g,
  and the generator still emits no such lane.

---

# §7s — The road mesh represents its own surface (2026-09-05)

§7r's one *found and NOT fixed*, and the last item in the chain between the satnav
guideline and the carriageway it is drawn on:

> **The road mesh does not represent its own surface.** `RoadSurface` reproduces all
> 32 680 emitted carriageway vertices to 0.000000 m median / 8·10⁻⁶ m p99, so the surface
> definition is exact — but a carriageway's vertex rows are placed one texture length
> apart, `StreetWidth() * 4`, i.e. **up to 88 m**, and each row-to-row span is two
> triangles.

The owner authorised the consequence in advance: *"It's fine if street-geometry.json would
be changed."* **In the event no vertex and no index of it moved** — the flat city emits
exactly the mesh it always did, and the reason is the whole shape of the fix. Its five
recorded **hashes** did move, for an unrelated reason found by the mutation testing below:
the fingerprint never covered the index values at all. Old and new are recorded under *What
each city does*.

---

## Where the error actually comes from — the brief's hypothesis is REFUTED

The brief proposed, explicitly as a hypothesis to be measured rather than inherited:

> *the error is concentrated where a row STRADDLES a kink, not spread along the row … If
> that holds, the fix is not "shorter rows" but "a row AT each break".*

**It does not hold, and one count refutes it: over the five cities, 0 of 4 608 row spans
contain a section point strictly inside them.** They cannot. `_generateStreetRun` runs its
rows from `damax` — the further along of the two section points at A — to `dbmin`, the
nearer of the two at B, and each side's climbing window is `[dal, dbl]` or `[dar, dbr]`, so
`[damax, dbmin]` lies inside **both**. Every row span is entirely within one affine piece of
both rails by construction. The measurement was run before anything was changed and the
count is exactly zero on every city.

### What it is instead: the surface is TWISTED, and twist is length times slope difference

A carriageway is a **ruled** surface. At every axial distance the road runs straight from
its left kerb to its right one, and §7o gave each kerb its own chord between its own two
section points — so the two rails have different slopes whenever the two spans differ, i.e.
whenever the stroke's ends are skewed. A surface ruled between two straight lines of
different slope is a hyperbolic paraboloid, and no triangulation reproduces one exactly.

For a row quad the twist is `τ = L · (slopeRight − slopeLeft)`; the two triangles it is cut
into depart from the surface by **`|τ| / 4`**, at the midpoint of the diagonal they share,
in **one** direction over the whole quad — a diagonal ridge or valley across the
carriageway, not a wobble.

Measured over the five cities on the shipped terrain, per row span:

| city | rows | row length m med / p95 / max | \|slopeR − slopeL\| med / p95 / max | \|τ\| med / p95 / max | predicted \|τ\|/4 med / p95 / max |
|---|---|---|---|---|---|
| `seed000`/500 | 49 | — | 0.0048 / 0.0395 / 0.0628 | — | 0.038 / 0.253 / **0.311** |
| `seed008`/500 | 43 | 45.1 / 75.2 / 75.2 | 0.0010 / 0.0577 / 0.1315 | 0.043 / 0.937 / 1.302 | 0.011 / 0.234 / **0.326** |
| `Yelukhdidru`/800 | 132 | 42.4 / 66.3 / 75.2 | 0.0044 / 0.0214 / 0.0612 | 0.149 / 0.855 / 2.516 | 0.037 / 0.214 / **0.629** |
| `seed000`/1500 | 694 | 35.3 / 61.4 / 74.9 | 0.0072 / 0.0427 / 0.1132 | 0.172 / 1.404 / 3.292 | 0.043 / 0.351 / **0.823** |
| `Yelukhdidru`/3000 | 3 690 | 32.9 / 39.9 / 75.2 | 0.0061 / 0.0346 / 0.1896 | 0.175 / 1.009 / 4.000 | 0.044 / 0.252 / **1.000** |

and the prediction is the measurement: sampling each emitted triangle barycentrically and
comparing against `RoadSurface.SurfaceHeightAt` gives per row quad **median 0.039 m, p95
0.25 m, worst 1.000 m** — the same numbers to three decimal places at every percentile. So
row length matters, **but only in proportion to the slope difference**, which is exactly
zero in a flat city (both slopes are 0) and exactly zero on a straight stroke (both spans
are equal). That is what makes a gate possible at all.

### ⚠️ And the worse half is the END WEDGE, which nobody had looked at

Between a junction's **seam** — the straight line joining its two section points, beyond
which there is no carriageway at all, only the flat cap — and the first row that spans the
full width, the carriageway is a single **triangle**: `_streetTriangle(al, cl, ar)`. That is
where a kink is genuinely straddled, because over it one rail is still flat on its cap while
the other has started to climb. Measured per wedge triangle against the surface:

| city | wedges | median | p95 | p99 | worst |
|---|---|---|---|---|---|
| `seed000`/500 | 44 | — | — | — | **0.362** |
| `seed008`/500 | 36 | 0.046 | 0.242 | 0.328 | **0.328** |
| `Yelukhdidru`/800 | 119 | 0.081 | 0.368 | 0.487 | **0.549** |
| `seed000`/1500 | 627 | 0.070 | 0.410 | 0.742 | **0.884** |
| `Yelukhdidru`/3000 | 3 323 | 0.064 | 0.356 | 0.538 | **0.898** |

**Worse than the rows at every percentile**, on every city — median 0.064 against 0.039, p95
0.36 against 0.25 — and 30 % of a carriageway's triangles are wedges. Any fix that shortened
rows and left the wedges alone would have moved p95 from 0.25 to 0.36 and called it done.

The third population, for completeness: `seed008`'s two **filler quads**, emitted where two
junction footprints overlap and there is no carriageway between them, are **1.25 m and
1.59 m** off — §7r's other open item, untouched here and still open.

---

## What was implemented: a plane where the surface is a plane, and a bound where it is not

### The wedge is a PLANE, and that is exact rather than fine

The wedge's three corners are fixed by the seams: two on the seam at the junction's own
height, one on the kerb of whichever side is already climbing. **Three corners admit exactly
one linear surface**, so there is no tessellation choice to make there and nothing to
converge to — the plane *is* the surface, and the model was simply wrong to say otherwise.
`RoadSurface.SurfaceHeightAt` now answers with that plane over each end wedge, and with the
junction's own height beyond the seam, which the plane itself gives *along* the seam so the
two join without a step.

It costs **nothing**: no vertex, no index, no change to `HeightAt` — which is what the shear
calls, and which already answered each rail's own height at every emitted vertex. Measured
after: **0.00000 to 0.00003 m** per wedge triangle over the five cities, against up to
0.898 m before. Asserted at 10⁻³ m rather than at the row bound, because "the plane" and "a
fine enough approximation" are different claims and only the tighter number distinguishes
them.

### The rows are cut until they are within a stated bound

`RoadSurface.MaxSag = 0.02 m` — how far the emitted road may depart from the surface it is
cut from — and `MaxRowSpan = 4 · MaxSag / |slopeRight − slopeLeft|`, which is
`Single.PositiveInfinity` exactly when the two slopes are equal. `_generateStreetRun` cuts
each texture length into `ceil(span / MaxRowSpan)` rows.

**The number is derived rather than chosen.** It is one fifth of `RouteRibbon.Lift`, the
only quantity in this chain that has a derivation of its own (§7g: the 16-bit depth buffer),
so the road's own contribution leaves the guideline four fifths of its clearance; and it is
below the depth quantum at 36 m, i.e. below what can be resolved at the distance from which
the middle of a carriageway is seen.

Three details, each of which is the difference between this working and not:

- **The extra rows are inside one texture length and take the same `vStart`.**
  `UVProjector.GetUV` computes `v` from the position's own distance along the stroke minus a
  whole-tile offset, so an extra row at an arbitrary distance is harmless **if and only if**
  it keeps that offset. The loop used to increment it once per emitted row, which was the
  same thing while every row was a whole tile; incrementing it per sub-row instead restarts
  the texture at each one. Verified rather than assumed, and asserted: within a stroke, `v`
  advances at one rate per metre whatever the rows are cut at.
- **Rows are shared within a subdivided span and still duplicated between spans.** Sharing
  across spans would be cheaper and would change the un-subdivided case's vertex list, which
  is the flat city.
- **The last sub-row is `nextD` itself**, not `currD + (nextD − currD) · 1`, so an
  undivided row is the same float it always was rather than the same place to within a
  rounding — §7n's lesson, and the mutation below that proves it matters.

### ⚠️ The guideline had the SAME defect, and §7r said it did not

§7r attributed its whole residual to the road: *"the residual is the ROAD's tessellation,
not the ribbon's"*. **That is wrong, and only measuring the two separately showed it.** With
the carriageway held to `MaxSag`, the guideline was still

| city | median | p95 | p99 | worst | more than its own lift below the road |
|---|---|---|---|---|---|
| `seed000`/500 | 0.006 | 0.035 | 0.101 | 0.232 | 0.46 % |
| `seed008`/500 | 0.002 | 0.031 | 0.178 | 1.246 | 0.71 % |
| `Yelukhdidru`/800 | 0.008 | 0.054 | 0.168 | 0.460 | 1.45 % |
| `seed000`/1500 | 0.010 | 0.076 | 0.223 | 0.851 | 1.82 % |
| `Yelukhdidru`/3000 | 0.010 | 0.067 | 0.176 | 0.793 | 1.33 % |

— every metre of it the ribbon's own quads. A ribbon quad is 4 m of the same twisted
surface, split into the same two triangles, and it spanned the whole distance between two
section points. So `RoadSurface.MaxSpanAcross(across)` generalises `MaxRowSpan`: a strip
covering a fraction `f` of the road's width carries `f` of the twist and may span `1/f` as
far. `RouteRibbon.BreaksAlong` bounds itself with it.

**The two are cut at different distances on purpose.** A ribbon that derived where the
road's rows are would agree with the road until one of the two was edited — the trap §7r
exists to avoid. The price is that the worst case is the sum, `2 · MaxSag`, and that is what
is observed.

### ⚠️ Four section points are not enough breaks for a strip, and that was the tail

The remaining 0.85 m was not twist at all. Over a wedge the surface is the plane on one side
of the seam and the junction's height on the other, and **the seam runs across the road at
an angle** — so a strip down the middle of the carriageway crosses it strictly between the
two section points, and each of the strip's two edges crosses it somewhere else again. A
quad that bends only at the section points ramps straight through the kink.
`RoadSurface.BreakpointsBetween` takes the strip's two edges and returns **six** distances:
`daMax`, `dbMin`, and each edge's own crossing of each seam. That is what took the worst
case from 0.85 m to 0.29 m and p99 from 0.15 m to 0.032 m.

### ⚠️ And the LAST lane of every route was not following the road at all

Found while checking §7r's other open item rather than by measurement.
`RoutePlan.PlanAsync` truncates the last lane at the target and **replaces it with a new
`NavLane`**, copying only `Start`, `Length` and `MaxSpeed` — so the new lane carried no
`Surface`, and `RouteRibbon.SurfaceHeightAt` fell back to the chord between its two
junctions. That is exactly the defect §7r removed from every other lane, on the segment
nearest the destination, i.e. the one the driver is looking at when it matters.

§7r recorded this junction as harmless and said why: *"the lane it belongs to is the real
one, so the ribbon's last quad is right and only the synthetic junction's own field is off"*.
**It is not the real one; it is a new object with a new lane's defaults.** One line, and
nothing moves in a flat city because a level surface answers one height everywhere, which is
what a chord between two equal junction heights answered before.

`KerbSide` and `AllowedTypes` are lost the same way and are deliberately NOT restored here:
a pedestrian route's truncated last lane therefore keeps the lane centre line rather than
stepping onto the pavement (§7g), and putting that back would move the satnav walker's last
waypoint by 1.5 m in the **shipped flat city** — a move to be measured and stated on its own
rather than smuggled in with this one. Recorded below.

---

## After

Same five cities
Per road triangle, against `RoadSurface`, over the five cities on the shipped terrain
(excluding the two populations named above — §7o's skew strokes and `seed008`'s filler
quads):

| city | row quads: med / p95 | end wedges: med / worst |
|---|---|---|
| `seed000`/500 | 0.0193 / 0.0199 | 0.00000 / **0.00001** |
| `seed008`/500 | 0.0181 / 0.0199 | 0.00001 / **0.00401** |
| `Yelukhdidru`/800 | 0.0185 / 0.0199 | 0.00000 / **0.00001** |
| `seed000`/1500 | 0.0191 / 0.0199 | 0.00001 / **0.00003** |
| `Yelukhdidru`/3000 | 0.0186 / 0.0199 | 0.00001 / **0.00003** |

with the worst of every triangle of every stroke **under 0.021 m** — the gate's own bound,
asserted per triangle rather than at a percentile — against 1.000 m for a row and 0.898 m for
a wedge before. The bound binds by design: each sub-row is cut as long as it is allowed to
be, so the median moved only from 0.039 to 0.019 while the worst moved by a factor of fifty.
(The two populations the gate excludes still show through in an unfiltered sample: §7o's skew
strokes at up to 0.233 m and `seed008`'s filler quads at 1.59 m, both named below.)

And the guideline, the consumer this whole chain exists for, measured by
`RouteRibbonRoadTests` over 983 000 positions against the road mesh's **own** triangles:

| city | median | p95 | p99 | worst | more than its own lift below the road |
|---|---|---|---|---|---|
| `seed000`/500 | **0.0039** | 0.0209 | 0.0280 | 0.081 | **0.00 %** |
| `seed008`/500 | **0.0011** | 0.0179 | 0.0650 | 1.246 | 0.71 % |
| `Yelukhdidru`/800 | **0.0053** | 0.0215 | 0.0286 | 0.174 | **0.03 %** |
| `seed000`/1500 | **0.0063** | 0.0230 | 0.0323 | 0.290 | **0.09 %** |
| `Yelukhdidru`/3000 | **0.0070** | 0.0233 | 0.0313 | 0.386 | **0.12 %** |

against §7r's 0.002–0.021 / 0.16–0.25 / 0.24–0.46 / 0.38–1.30 and **3.2–9.5 %** buried. p95
is 7–11× better, p99 4.5–14×, and the fraction of the guideline actually inside the road it
is drawn on falls by a factor of 8 to 60. `seed008`'s 1.246 m is its overlapping-footprint
filler quad, unchanged and still open.

---

## The cost

| city | road vertices before → after | road indices before → after | worst FRAGMENT's road vertices |
|---|---|---|---|
| `seed000`/500 | 370 → **638** (+72 %) | 468 → 1 272 | 124 → **188** |
| `seed008`/500 | 350 → **510** (+46 %) | 438 → 918 | 180 → **312** |
| `Yelukhdidru`/800 | 972 → **1 776** (+83 %) | 1 236 → 3 648 | 274 → **552** |
| `seed000`/1500 | 4 978 → **10 568** (+112 %) | 6 366 → 23 136 | 532 → **1 298** |
| `Yelukhdidru`/3000 | 26 010 → **50 382** (+94 %) | 33 390 → 106 506 | 748 → **1 448** |

22 to 29 vertices per stroke against 12 to 17. For scale, §7j measured the worst fragment's
merged block floors at ~339 vertices; the road mesh is drawn at `MaxDrawDistance` 100 000,
so every loaded fragment draws its own, and the worst of them roughly doubles.

The guideline's own cost: **median 4 quads per lane, p95 5 to 9, max 40**, against a median
of 3 and a max of 5. A whole 3 km city's 7 306 car lanes come to 33 539 quads, but a
*route* is a few dozen lanes, so a guideline costs a few hundred vertices.

Both subdivisions carry an arithmetic cap — `MaxRowsPerTextureLength = 64` and
`MaxQuadsPerLane = 64` — because what is asked for is a length over a slope difference and a
stroke whose two section points nearly coincide has a nearly unbounded slope. Neither binds:
the most actually asked for over the five cities is **51 rows** and **40 quads**, and both
tests assert strictly below the cap, since a city that reaches it is a city whose surface is
silently coarser than `MaxSag` rather than one that is merely expensive.

---

## What each city does

- **The terrain-following (shipped) city:** every carriageway is cut into more rows and
  every quest guideline into more quads; the road's departure from its own surface goes from
  up to 1.00 m to 0.020 m and the guideline's from up to 1.30 m to 0.39 m. **No vertex
  moves** — the rows that were emitted before are still emitted, at the same floats, with new
  ones between them, and `_shearOntoSlope` heights every vertex from the same unchanged
  `HeightAt`.
- **The flat city does not move at all, and this is the first round of the stream since the
  flip whose flat-city story is bit for bit.** `MaxRowSpan` is infinite exactly when the two
  sides climb at the same rate, and in a flat city both rates are zero, so no row is
  subdivided and no ribbon quad is split. **Every one of `street-geometry.json`'s five
  recorded cities keeps its vertex count and its index count exactly** — `v=439,i=618`,
  `v=343,i=480`, `v=1148,i=1626`, `v=5900,i=8439`, `v=421,i=594`, unchanged — and
  `GeometryMatchesRecordedBaseline` passed untouched against the old hashes before the
  fingerprint itself was strengthened.

### ⚠️ `street-geometry.json`'s five hashes DID move, and not because the geometry did

Mutation testing found that **swapping two indices of every carriageway row passed the
entire suite**, geometry baseline included. `StreetGeometryFingerprint` hashed the vertex
list — position, normal, UV — and reported the index COUNT beside the hash, but never the
index VALUES. So any change that kept every vertex and the number of triangles was invisible
to it, including one that reverses a triangle's winding: §7j is the round where exactly that
happened to the block floors, half a hillside city's pavements were culled away, and nothing
failed.

The indices are hashed with the vertices now. That moved every recorded hash **with `v=` and
`i=` identical on all five**, which is the whole evidence that the geometry itself did not
move:

| city | old | new |
|---|---|---|
| `seed000@500` | `v=439,i=618,h=425494645E2939AC` | `v=439,i=618,h=111513A7931F7D25` |
| `seed011@500` | `v=343,i=480,h=7EBC56BCD8EE7098` | `v=343,i=480,h=EAD539C45B34A856` |
| `Yelukhdidru@800` | `v=1148,i=1626,h=D56C2DBE869CC644` | `v=1148,i=1626,h=3186E65937B8BDF3` |
| `seed000@1500` | `v=5900,i=8439,h=14DBCA63B9A9D93E` | `v=5900,i=8439,h=A1E2E34665C544B6` |
| `seed008@500` | `v=421,i=594,h=A692D41F9EC531C1` | `v=421,i=594,h=1EDB46E33561F333` |

This is the one baseline rewrite of this round, and it is a gate getting stronger rather
than a city moving.
- **Every ramp is unchanged float for float** for the same reason at one remove:
  `OverpassBuilder` builds every ramp straight, so its two sides span the same axial window
  and their slopes are equal even though the stroke climbs.
- **No network fingerprint moved.** Nothing here touches the stroke graph, the section
  arrays, the block outlines or any position in plan.

---

## Mutation survivors: two of twenty-nine, and the two that were killed second are the finding

⚠️ **Four of the first round's five survivors were real holes, and one of them was a hole in
the geometry baseline itself.**

1. ⚠️ **Swapping two indices of every carriageway row passed the entire suite,
   `street-geometry.json` included.** `StreetGeometryFingerprint` hashed the vertex list and
   reported the index COUNT beside the hash, so it could not see a triangle change that kept
   the vertices and the count — including one that reverses a winding, which is §7j's culled
   pavements in the road's own mesh. The indices are hashed now; both winding mutations fail
   five tests each, and dropping the indices from the hash again fails five. **This is the
   round's most useful finding and it is not about roads.**
2. ⚠️ **Forcing the wedge planes on where two junction footprints OVERLAP passed everything,
   `seed008` included.** The branch is reached by that one seed's short strokes, whose filler
   quad the measurement already excludes as a known open defect, so real data cannot break a
   rule about it. Killed by a fixture: `AnOverlappingCarriagewayGetsNoWedgePlanes` asserts
   equality with the exact blend of the two rails.
3. ⚠️ **Giving both edges of the ribbon the same lateral fraction — i.e. one seam crossing
   instead of two — passed every distribution in `RouteRibbonRoadTests`,** because the
   difference is 0.1 % of positions and a percentile cannot see it. Killed twice, at both
   levels, by equality with the exact crossings:
   `RoadTessellationTests.EachEdgeOfAStripGetsItsOwnCrossingOfEachSeam` on the surface and
   `RouteRibbonRoadTests.ALanesBreaksIncludeBothEdgesOwnCrossingOfEachSeam` on the lane.
   §7p's *"a containment test cannot tell a guess from a refusal"* in its third coat.
4. **Dropping the truncated last lane's `Surface`** — the defect described above — was not
   in the first round at all; it was found by reading §7r's open items and is covered by
   `TheTruncatedLastLaneStillCarriesItsOwnCarriageway`.

**The two that survive:**

1. ⚠️ **Taking the ribbon's two edge points at the lane's START rather than at its midpoint
   survives, and always will on this geometry.** The two edges' lateral fractions are what
   decide their seam crossings, and the two kerb chords are parallel to within the 0.1 m grid
   junction positions are quantised to — so the fraction is the same anywhere along the lane
   and only the *count* of distinct crossings is load-bearing. The mutation that collapses
   the two edges onto one point, which is the thing that matters, fails.
2. **Computing the last sub-row as `currD + (nextD − currD) · 1` instead of as `nextD`
   itself survives, and it is one unit in the last place.** It cannot be recovered from any
   measurement of the mesh: the row's distance is read back out of a vertex that was built as
   `origin + unit · d` and then projected again, which loses more precision than the ulp;
   and `street-geometry.json` rounds coordinates to the millimetre by design, so that a
   baseline is stable across runtimes. Written the exact way regardless, for §7n's reason —
   *the same float, not the same place to within a rounding* — and recorded rather than
   pretended to be caught.

Killed on the first attempt: `MaxSag` loosened to 1 m, i.e. the defect restored (8 tests);
`MaxRowSpan` forced infinite (14); `MaxSpanAcross` ignoring its argument, i.e. the ribbon
bounding itself by the road's full width (3); the wedge-plane branch removed, i.e. §7r's
blend restored (16); the A seam test's sign flipped (28) and the B one's (27);
`_climbsLeftAtA` inverted (23) and `_climbsLeftAtB` (22); `_crossA` sign flipped (21) and
`_crossB` (21); the wedge's lateral fraction not mirrored for a right-climbing side (20); the
carriageway's width hard-coded to 1 m (3); the seam breakpoints replaced by the four section
points, i.e. §7r's own breaks (4); `nSub` forced to 1 (13); `MaxRowsPerTextureLength` cut to 1
so the cap binds (13); `vStart` incremented per sub-row, i.e. the texture restarted at every
extra row (10); a row emitted 5 cm from where it belongs (19); the ribbon's own subdivision
removed (3); `MaxQuadsPerLane` cut to 4 so that cap binds (5); and — after the four fixes
above — both windings, both single-crossing mutations, the overlapping-wedge mutation, the
truncated lane's lost surface and the fingerprint's lost indices.

---

## Two existing gates superseded, and their old text recorded

1. `RouteRibbonRoadTests.ALaneOverAClimbingRoadIsBrokenWhereTheRoadBreaks` required at most
   five quads per lane, on the stated grounds that *"a stroke has only four section points to
   break at"*. **Both halves are now wrong**: a lane also breaks where each of the ribbon's
   two edges crosses a seam, which is not a section point and is a different distance for
   each edge, and then again as often as its own sag requires. The bound is now the
   arithmetic cap, asserted *not* to bind, and the cost bound moved from `3 · nCar` to
   `6 · nCar`.
2. `RouteRibbonRoadTests.TheCarriagewaySurfaceReproducesEveryVertexOfTheRoadItDescribes`
   asserted `p99 < 1e-3` with a comment reading *"The tail is the handful of section points
   that are not exactly half a street width off the centre line … Bounded, not zero."* It now
   splits the two populations by name: on every stroke whose section points **are** half a
   width off its centre line the surface reproduces every vertex at the **maximum**, 0.00004 m
   over 63 000 vertices; the rest are §7o's own recorded defect — the mesh's rows and the
   mesh's kerbs being two different lines — counted (0, 2, 0, 8 and 12 strokes of 29, 30, 74,
   367 and 1 875), bounded at one stroke in ten and at 0.25 m, and no longer hidden behind a
   percentile. ⚠️ **That percentile is how this round nearly passed unnoticed**: cutting the
   rows finer put more vertices on the same wrong lines, which moved p99 past its bound
   without anything having become less true.

3. `StreetGeometryFingerprint` itself, above: it reported an index count and hashed only the
   vertices, and its own doc comment said *"a mesh is an ordered thing: triangles are built
   from consecutive vertices, so two meshes with the same vertices in a different order are
   different meshes"* — which is true and was only half of what it needed to check.

Tests: `tests/JoyceCode.Tests/engine/streets/RoadTessellationTests.cs` (28 over five cities
including `seed008`/500), plus `RouteRibbonRoadTests` (68) and
`SatnavRouteTransportTests.TheTruncatedLastLaneStillCarriesItsOwnCarriageway`. A green run is
1164 xUnit against 1134 before.

---

## Found and NOT fixed

- ⚠️ **The last of the guideline's tail is the seam's own obliquity inside one quad, and the
  remedy is known and was not built.** Between an edge's seam crossing and the other edge's,
  the surface is the wedge plane on one side of a **diagonal** and the junction's height on
  the other, and two triangles cut by the *other* diagonal cannot represent that. The
  diagonal in question **is** the quad's own — it runs from one edge's crossing corner to the
  other's — so splitting that one quad along it would be exact at zero vertex cost. It needs
  a per-quad choice of diagonal, `joyce.mesh.Tools.AddQuadCornersUV` has a fixed one, and
  reordering the corners flips the winding (§7j, and §7r's own first survivor). Worth 0.29 to
  0.39 m at the worst position of the two largest cities, 0.032 m at p99, and 0.09–0.12 % of
  positions.
- **`seed008`'s overlapping junction footprints are unchanged**, and are now the worst thing
  in the measurement by a factor of three: the filler quad is 1.25–1.59 m off the surface,
  the two caps give the road two heights 1.25 m apart at one place, and the wedge planes are
  deliberately not applied there because the two wedge regions would overlap. §7r's item,
  still open.
- **§7o's skew strokes are unchanged and are now measured rather than averaged.** A
  carriageway's rows are emitted at exactly ±`StreetWidth()/2` off the centre line while its
  section points are wherever the section array put them, so on 0/2/0/8/12 strokes of the
  five cities the mesh's rows and the mesh's kerbs are two different lines and no surface can
  be on both. Up to 0.208 m at a road vertex. Fixing it would move the road's PLAN geometry,
  hence `street-geometry.json`, hence the flat city — a different decision from this one.
- **`RoutePlan`'s truncated last lane still loses its `KerbSide` and its `AllowedTypes`**,
  along with the `Surface` this round restored. The `KerbSide` half is a real defect with a
  measurable cost: a pedestrian route's last waypoint keeps the lane centre line instead of
  stepping 1.5 m onto the pavement, which is §7g's defect on one segment, and putting it back
  moves the satnav walker in the shipped **flat** city. Left for a round that measures it.
- **`RoutePlan`'s truncation junction** still carries the chord's `GroundHeight` rather than
  the road's, unchanged from §7r; nothing reads it for a height.

---

# §7t — A block outline is not always made of streets (measured 2026-09-06, NOT fixed)

Reported from play of the shipped world — `joyce.DisableClusterFlattening=true` **and**
`joyce.EnableGradeSeparation=true`, both defaults:

> *"I do see a street trunk running off into a building, forward in direction of the
> viewer."*

Player at `<262.81406, 48.246273, 209.27583>`, city `Yelukhdidru`, which is the start
cluster `cluster-clusters-mydear-0` — 1000 m, at `(-5.77, 0, 10)`, so local
`(268.6, 199.3)`. A second sighting followed at `<249.48778, 48.565266, 193.55681>`, local
`(255.3, 183.6)`, twenty metres away.

**Cause established, size measured, fix NOT made**: the repair is a decision about what the
city should look like, and §7t.5 is the number that decision needs.

⚠️ **A SECOND ROUND OF MEASUREMENT FOLLOWED, and it is §7t.10 at the end of this file.**
The owner proposed a notch-or-split policy on top of §7t.5's repair (b); the answer is
**mostly-notch (99.6 % / 96.6 %)**, it needs **no threshold constant**, and it turns out the
decision is **twenty times larger** than the 222 / 272 counted here — repair (b) creates
4 778 / 4 439 blocks where 4 559 / 4 167 holes are drawn today. Read §7t.10 before acting on
§7t.5.

## §7t.1 ⚠️ Both obvious suspects are refuted, and the second one by a measurement

**Grade separation is not the cause.** The owner re-ran with
`joyce.EnableGradeSeparation=false` and the defect still appears. Independently, over the
seventy cities of the shipped world:

> **Not one building anywhere overlaps a `Ramp`, `Bridge` or `Tunnel` carriageway, by any
> area, with the flag either way** — 24 293 buildings against 0 structure strokes flag off,
> 22 036 against **2 211** flag on.

That is worth saying on its own: WP-B5's structure-footprint exclusion (§14.4) was measured
over the seven pinned seeds, which hold **20** structures. It holds over the world's **737**
as well. The brief's strongest hypothesis — *"zero overlap was established on 2.7 % of the
population"* — is a correct worry with a clean answer.

**The terrain-following city is not the cause either.** The flag-off plan network is the
**same graph on all seventy cities** whether the ground under it is flat or the shipped
terrain, asserted junction position by junction position: the height source reaches
`Generator` only through `GroundHeightOf`, which nothing but the structure placement pass
reads, and that pass does not run with the flag off. So every flag-off count below is a
count taken on the **flat city**, and this predates the entire three-dimensional-city work
stream.

## §7t.2 THE DEFECT — a block's last edge is a chord, not a street

`QuarterGenerator.Generate()` walks a face of the street graph and stops here:

```csharp
if (spNext == spStart) break;
```

That is a **vertex** test. A face walk must stop on the (junction, outgoing stroke) **pair**
it started from, because a face can pass through one junction twice — which is exactly what
a face does when a dead-end spur cuts a slit into a block. When the doubly-visited junction
happens to be the one the walk started at, the walk stops half way round.

The ring is then closed by a straight chord from the last delimiter back to the first. That
chord is not a street. Over the shipped world:

| | flag off (= the flat city) | flag on |
|---|---|---|
| quarters | 36 327 | 33 432 |
| rings that do not close | **219** | **274** |
| ...broken at the wrap-around edge and nowhere else | **219 of 219** | **274 of 274** |
| chord length, p50 / p95 / worst | 75.0 / 99.9 / 119.5 m | 117.5 / 129.8 / 147.3 m |

⚠️ **The "wrap-around edge and nowhere else" line is the diagnosis, in one number.** §7e's
defect — a delimiter filled from two different steps of the trace — looked exactly like
this and was broken at *every* edge. This one is broken only at the edge the walk never
traversed, which is the edge the termination invented.

The test is on **identity** — the two `StreetPoint` objects of `delims[i].Stroke` against
`delims[i].StreetPoint` and `delims[i+1].StreetPoint` — not on distance, for §7e's reason:
two junctions of one city can be metres apart, so a metric test cannot tell a skipped
junction from a short street.

## §7t.3 What it costs: the building stands on the street

The estate is that outline, `_createBuildings` insets it by the pavement width, and the
building goes on whatever the chord ran over.

| | flag off | flag on |
|---|---|---|
| broken rings carrying a building | 146 | 191 |
| ...of which the building is over a `Street` carriageway | **146** | **190** |
| overlap area p50 / p95 / worst | 622 / 1025 / **2042 m²** | 1503 / 2088 / **2458 m²** |
| cities affected, of 70 | 49 | 51 |

⚠️ **The control is the point.** *"Every broken ring's building is on a street"* would also
be satisfied by a city in which every building is on a street. Over all 24 293 / 22 036
buildings of the world, the blocks whose ring **does** close contribute **10** and **1** —
and the ten flag-off ones are 1 to 13 m² slivers at a corner, three orders of magnitude
below the broken-ring cases. So the correspondence is 146/156 and 190/191, not a
correlation.

Two things measured and refuted along the way:

- **The junction cap is not it.** Widening the test from the stroke rectangle to each
  junction's own section-array cap — §7q's near-collinear corners can push a section point
  tens of metres out — adds **2** cases flag off and **8** flag on, and every one of them
  already overlapped a stroke box. Nothing is caused by the cap alone.
- **One flag-on outlier at 1881 m² sits on a ring that closes** (`cluster-clusters-mydear-969`,
  stroke 808, #549→#655). It is a second and far smaller mechanism, recorded and **not**
  explained.

## §7t.3a ⚠️ WHAT THE STREET IS: the dead-end spur the truncation cut out of the block

The owner's follow-up settles the shape:

> *"the road stem went right into a building, that's what caught my attention. I don't know
> if it was a legitimate dead end, at least not legitimate judging from the building on
> it."*

Both halves are one thing, and §7t.2 already contains the reason. A face is pinched at a
junction **because** a dead-end spur cuts a slit into the block. The truncation drops the
slit. The estate is then a solid polygon over ground the spur occupies, and the building
goes on top of it. So it *is* a legitimate dead end, and the building on it is not.

Measured over the shipped world, the spurs whose stub carriageway lies under a building are
**146** and **190** — the very counts of §7t.3. **It is one class, not two.**

⚠️ **And the obvious second mechanism is empty.** *"A spur enclosed by a block whose ring
closed correctly"* would need no chord, no wrap-edge break and no truncation, and would be
a separate defect with a separate fix. Measured:

| | flag off | flag on |
|---|---|---|
| dead-end spurs | 9 840 | 8 100 |
| ...inside a block whose ring **closes** | **0** | **2** |
| ...inside a block whose ring is **broken** | 222 | 272 |
| ...whose stub carriageway is under a building | **146** | **190** |
| tip depth inside the building, p05 / p50 / p95 | −58.5 / −29.9 / −21.4 m | −56.2 / −26.6 / −10.0 m |

Zero and two, of nearly ten thousand. So the truncation is not one of two ways this
picture arises, it is essentially the only one — which is what decides §7t.5 below.

⚠️ **It also re-reads §14.2 of the Phase B plan.** That section found *"four junctions
inside three blocks of `Yelukhdidru@3000` and two inside two of `seed017@2400`, flag off"*
and called them pre-existing and unrelated dead-end spurs. Those two seeds carry **3** and
**2** broken rings (§7t.6), and 0 of the world's 9 840 spurs sit inside a block that closed
— so §14.2's six junctions are **this defect seen from the other side**, not a separate one.

## §7t.4 ⚠️ The context is two orders of magnitude larger than the defect

| | flag off | flag on |
|---|---|---|
| directed block edges | 304 150 | 228 348 |
| ...that land in a stored quarter | 203 037 | 163 558 |
| ...**in faces discarded for `hasNullSection`** | **101 113 (33.2 %)** | **64 790 (28.4 %)** |
| junctions with exactly one block arm (dead-end spurs) | 9 840 of 111 254 | 8 100 of 78 149 |

**A third of the street graph's faces produce no block at all** — no estate, no building,
no pavement — because they touch a dead-end spur, and a junction with fewer than two block
arms has no corner. That is pre-existing, untouched here, and it is the reason the fix is a
decision rather than a line.

## §7t.5 ⚠️ THE FINDING THAT MAKES THIS A DESIGN DECISION

Walk the same faces again with the termination the walk should have had, and look at what
comes back:

| | flag off | flag on |
|---|---|---|
| broken rings | 219 | 274 |
| ...the completed walk terminates | 219 | 274 |
| ...visits a junction more than once | **219** | **274** |
| ...contains a junction with fewer than two block arms | **219** | **272** |

Every completed face is pinched at a junction, and essentially every one of them contains a
dead-end spur — which is precisely what `hasNullSection` **discards**.

> **So terminating correctly does not repair these blocks. It deletes them.** 219 blocks of
> the flat city and 272 of the shipped one would stop existing, leaving no estate, no
> building and no pavement where one is drawn today.

The early termination is a **discard that failed to happen**: it cuts the spur out of the
ring before the trace can see it, so the face is never refused. §11.4's shape inverted —
not a refusal that looks like a result, but a result that should have been a refusal.

Two answers, and the choice is the owner's. §7t.3a is what separates them: because 0 and 2
spurs sit inside a block that closed, **(a) removes essentially the whole reported class**,
and (b) is a larger change wanted for its own reasons rather than for this one.

- **(a) Terminate on the directed edge.** One line. Correct by construction, and every gate
  in this file then says what it should. Costs 219 / 272 blocks — 0.6 % / 0.8 % of the city
  — as holes in the pavement rather than as buildings across roads. **What it leaves
  behind**: the 0 / 2 spurs inside a closed block, the 10 / 1 sliver overlaps of §7t.3, and
  the whole 33 % of §7t.4, which it does not touch.
- **(b) Peel the block graph to its 2-core first.** Iteratively drop every junction with
  fewer than two block arms, so a dead-end spur is not a block edge at all. The face then
  has no pinch, the ring closes, **and the block stands** — correctly, going round the spur
  rather than across it. It also recovers a large part of the 33 %. ⚠️ **But it cannot be
  done without the estate exclusion, and that is not optional here**: a 2-cored block
  contains its spurs by construction, so without subtracting them from the estate the way
  `BlockGraph.ExcludeStructures` already subtracts a ramp, (b) produces **exactly the
  reported picture on far more blocks than the 222 that have it today**. With the
  exclusion it is strictly better than (a); without it, strictly worse.
  `BlockGraphTests` already computes a 2-core for its own assertion, so that half exists.

## §7t.6 What this would move in the recorded baselines

The seven pinned seeds are a fixture, not the world, and between them carry **ten** of
these — reading the defect off them would have found three cities in seven and called it
rare, against 49 of 70 in the world.

| seed | quarters / broken, flag off | quarters / broken, flag on |
|---|---|---|
| `seed000@500` | 3 / 0 | 2 / 0 |
| `seed011@500` | 2 / 0 | 3 / 0 |
| `Yelukhdidru@400` | 0 / 0 | 0 / 0 |
| `Yelukhdidru@800` | 10 / 0 | 7 / 0 |
| `seed000@1500` | 82 / 0 | 61 / **1** |
| `seed017@2400` | 221 / **2** | 165 / **2** |
| `Yelukhdidru@3000` | 445 / **3** | 282 / **4** |
| `seed008@500` | 4 / 0 | 5 / **1** |

`street-geometry.json` pins block geometry for `seed000@500`, `seed011@500`,
`Yelukhdidru@800`, `seed000@1500` and `seed008@500` — **of those, only `seed008@500`
carries one at all, and only with the flag on**, which no baseline records. So a fix of
kind (a) moves **no recorded baseline file**; it moves the flag-on block census in
`BlockGraphTests` on `seed000@1500`, `seed017@2400`, `Yelukhdidru@3000` and `seed008@500`,
and the flag-off census on `seed017@2400` and `Yelukhdidru@3000`.

## §7t.7 ⚠️ What is NOT established: the sighting itself

The start city carries **no broken ring, no building over a street, and no spur inside any
block, in either flag state**. Its blocks near the two sightings were enumerated by name
and every one of them closes:

- the player stands on the carriageway of stroke `sid=102`, `#4 (239.7, 229.1)` →
  `#59 (279.8, 148.9)` with the flag on, and of `sid=24`, `#21 (246.1, 157.0)` →
  `#23 (271.1, 198.6)` with it off — 5.8 m off its centre line, i.e. on the road;
- the nearest building corner is `(256, 195)`, 11.1 m from `sid=24`'s centre line against
  the 11.2 m its half-width plus pavement asks for. It is where it should be;
- what IS anomalous there, flag off, is **junction `#24` at `(287.2, 225.4)`, a one-armed
  dead end** 32 m away, reached by the 31 m stub `sid=25`. The face containing that stub is
  discarded for `hasNullSection`, so the whole quadrant north-east of the player has **no
  block, no estate and no pavement at all** — §7t.4's third of the city, at the sighting.

**The reproduction was then checked rather than trusted**, because a faithful-looking
harness that builds a different city would explain all of this: `_generateClusterList`
hard-codes the first cluster at `Size = 1000f` and `Pos = (-10·rnd, 0, 10)`; street
generation reads only `Size`, `Id` and a **fresh** `ClusterDesc.Rnd` (nothing consumes it
first); the shipped ruleset is value-identical to `ExpansionRuleTable.Defaults()` and there
is a gate saying so; `PolishStreetPoints` only removes strokeless junctions; and
`HouseInstanceGenerator` only ever `Extend(-ShrinkAmount)`s its footprint, so the drawn
house is contained in the polygon every measurement here uses. The start city this file
measures **is** the one the game builds.

So the class is established and the instance is not. **Every metric that describes the
report is zero in the start city**, and the nearest building to any of its twenty dead-end
tips is 43 m away. Either the reported coordinates and the screenshot are from different
moments, or there is a mechanism outside the block → estate → building pipeline that this
round did not reach. Whoever picks this up should ask the owner for the screenshot's
heading, and for confirmation that the position and the picture are from the same session.

## §7t.8 The mutations

Five driven against `QuarterGenerator`, restoring with `cp` + `touch` so MSBuild actually
rebuilds (§15's lesson). Failures are against
`tests/JoyceCode.Tests/engine/streets/BlockRingClosureTests.cs` alone (19 assertions).

| # | mutation | failures |
|---|---|---|
| 1 | terminate on the directed edge — i.e. the fix under §7t.5(a) | **14** |
| 2 | the `hasNullSection` discard removed | **18** |
| 3 | a one-armed junction still gets a corner (`ArmCountOf < 1`) | **18** |
| 4 | the delimiter names the ARRIVING stroke — §7e's defect, back again | **14** |
| 5 | the block trace may start on a structure | ⚠️ **survived** |

**1 is the one that matters.** The proposed fix is not a silent no-op: it moves fourteen of
these nineteen assertions, which is what makes §7t.5's table a decision rather than a
guess.

⚠️ **5 survives this file, and it should — it is WP-B5's rule, not this one's.** Driven
against `BlockGraphTests` as well it fails **6**, including
`TheBlockTraceNeverTouchesAStructure`, which reads `Stroke.TraversedAB`/`TraversedBA` — the
trace's own record of where it went — rather than inspecting what it produced. Recorded
here so that nobody reads this file's green assertions as covering the structure filter;
they do not.

## §7t.9 Found and NOT fixed

- **The defect itself**, pending the decision in §7t.5.
- **A third of all faces are discarded** (§7t.4), silently, with a `Trace`.
- **The 1881 m² flag-on outlier on a ring that closes** (§7t.3), unexplained.
- **The 0 / 2 spurs inside a block that closed** (§7t.3a) — no chord is involved, so §7t.5(a)
  does not reach them.
- **The sighting is not reproduced** (§7t.7).

---

# §7t.10 — Notch or split? The 2-cored block, measured (2026-09-07, MEASUREMENT ONLY)

Second round on ledger item (o). Nothing is fixed, no file under `JoyceCode/` is touched,
no baseline moves and `ClusterStorage.DbVersion` is untouched. The owner proposed a third
policy on top of §7t.5's repair **(b)**:

> when a dead-end spur cuts a slit into a city block, decide by a heuristic whether that
> block carries ONE estate with a notch cut out of it, or TWO estates, one either side of
> the spur.

…together with a structural claim that the heuristic needs no new constant:

> a dead-end spur cannot split a polygon by subtraction alone — the corridor stops at the
> tip, so land wraps round the tip and one polygon comes back with a slot in it — **but**
> the estate is the block inset by `Quarter.SidewalkWidth` on every side, so a neck
> narrower than 2 × `SidewalkWidth` insets to nothing and Clipper returns TWO polygons by
> itself. Inset, then count polygons.

**The conclusion is right and the reasoning is half wrong**, which is §7t.10.3 below.

Measured over the shipped world — the real `GenerateClustersOperator._generateClusterList`
seeded `"mydear"`, 70 cities — with `joyce.EnableGradeSeparation` both ways, injected into
`Generator` as `StreetHarness` already does and never read from the process global. The
2-core is `BlockGraphTests.TwoCoreOf`, hoisted to `internal` rather than copied; the world
is `BlockRingClosureTests.World`, reused rather than rebuilt; the new geometry is
`tests/JoyceCode.Tests/engine/streets/SpurBlocks.cs` and the assertions are
`BlockSpurEstateTests.cs`.

## §7t.10.1 ⚠️ THE BLAST RADIUS IS TWENTY TIMES WHAT §7t's NUMBERS SUGGEST

§7t.3a counted **222 / 272** spurs inside a stored block and 0 / 2 inside one whose ring
closes. That is a count of the blocks the game *stores*, and §7t.4 is the reason it is
small: a third of all faces are discarded for `hasNullSection`, so most spurs stand in
ground that has no block on it at all. Peeling to the 2-core gives **every** one of them a
block.

| | flag off (= the flat city) | flag on |
|---|---|---|
| 2-cored interior faces | 40 891 | 37 609 |
| ...with no spur inside (i.e. the city as it stands) | 36 113 | 33 170 |
| **...with at least one dead-end spur inside** | **4 778** | **4 439** |
| ...whose spur is inside a stored quarter today | 219 | 272 |
| ...of those, the quarter's ring is broken | 219 | 271 |
| **...whose spur is in NO stored quarter today (a hole)** | **4 559** | **4 167** |
| dead-end spurs | 9 840 | 8 100 |
| ...inside a 2-cored face | 6 422 | 5 498 |
| stored quarters today | 36 327 | 33 432 |

> **Repair (b) is not a repair of 222 blocks. It creates 4 778 / 4 439, of which 4 559 /
> 4 167 are holes in the pavement today.** That is §7t.4's third of the city read forwards,
> and it is the size of the decision.

⚠️ **The control that says the reconstruction is not a lookalike**: away from the spurs the
2-cored face and the block the game stores are the *same* face. 36 113 spur-free 2-cored
faces against 36 108 stored quarters whose ring closes — **five apart** — and 33 170
against 33 158, **twelve apart**. And the 219 / 272 that do exist today are exactly §7t's
broken rings, counted independently in a second file.

## §7t.10.2 ⚠️ THE HEADLINE: THE POLICY IS MOSTLY-NOTCH, AND IT IS NOT CLOSE

For each of those blocks: build the estate exactly as `_createBuildings` does — the ring in
Clipper's tenth metres, `ClipperOffset` inwards by the block's own `Quarter.SidewalkWidth` —
then subtract each spur corridor's carriageway widened by that same `SidewalkWidth`, which
is the rule `BlockGraph.ExcludeStructures` already applies to a ramp. Count the polygons.

| pieces the estate comes back in | flag off | flag on |
|---|---|---|
| **one — a notch** | **4 757** | **4 289** |
| two | 21 | 142 |
| three | 0 | 8 |
| none | 0 | 0 |
| ...of the splits, the INSET ALONE already split the block | 1 | 43 |

**99.6 % and 96.6 % notch.** So this is not a balance to be struck: it is a rule with a
rare exception, and the exception announces itself — Clipper returns two polygons.

⚠️ **43 of the 150 flag-on splits are not the spur's doing.** The pavement inset splits
those blocks on its own, which is §14.4's pre-existing pinch (4 of 714 on the pinned seeds)
seen over the world; `BlockGraph.LargestOf` throws the second piece away today.

⚠️ **The ORDER of the two steps decides eight times as many blocks as the geometry does.**
`_createBuildings` insets first and `ExcludeStructures` subtracts afterwards, which is what
is counted above. Subtracting first and insetting the remainder insets the *notch* as well,
widening it by a second pavement width: **163 / 646** blocks come back in two and 14 / 113
in three or more. If (b) is built it goes where `ExcludeStructures` already is, and this is
the number that says the choice is not cosmetic.

`BlockGraph.ExcludeStructures` itself **cannot be called** on a spur: it filters its clips
on `StrokeKinds.IsStructure`, so handing it a `Street` returns the estate untouched. The two
lines it would run are replicated in `SpurBlocks` over `BlockGraph.FootprintOf` — the
production expression for "a carriageway widened by a margin" — with the same `ClipType`
and the same fill rules. `LargestOf` is deliberately **not** replicated: discarding every
piece but the biggest is the question being asked.

## §7t.10.3 ⚠️ THE STRUCTURAL CLAIM IS HALF WRONG, AND SAYING SO IS THE POINT

**Clause one — *"a dead-end spur cannot split a polygon by subtraction alone"* — is false,
narrowly.** Subtract each spur's **bare** carriageway from the block outline, margin zero,
no inset:

| | flag off | flag on |
|---|---|---|
| two polygons from the bare carriageway alone | **9** of 4 778 | **11** of 4 439 |
| ...in a block with more than one spur root on its ring | 5 of 9 | 3 of 11 |
| two polygons from the carriageway widened by one pavement width, still no inset | 13 | 25 |
| three or more | 0 | 1 |

True 9 998 times in 10 000, and not universally. The exceptions are what they sound like: a
block holding several spur trees whose carriageways meet in the middle, and a spur whose own
carriageway is wide enough to reach the block's far side. Neither needs a new rule, because
both come back as two polygons and the rule is to count polygons — but *"cannot"* is the
wrong word.

**Clause two names the wrong mechanism.** The claim is that the land bridge is
(tip → block boundary) − 2 × `SidewalkWidth` and that the estate splits when that goes
negative. Measured along the spur's own direction:

| | flag off | flag on |
|---|---|---|
| blocks in ONE piece whose axial gap is ≤ 0 | **0** of 4 757 | **0** of 4 289 |
| axial gap on those, p05 / p50 / p95 | 20.2 / 51.6 / 114.2 m | 16.8 / 43.2 / 112.3 m |
| blocks that SPLIT whose axial gap is > 0 | **12** of 21 | **139** of 150 |
| ...the narrowest gate between the two pieces lies beyond the tip | 7 of 21 | 78 of 150 |

The half that holds is the one that matters for correctness: **no block comes back in one
piece with its tip land bridge closed.** But the split, when it happens, is the land bridge
round the tip in only 7 of 21 and 78 of 150 cases. The rest are pinched somewhere along the
corridor's flank — a spur running close to a block edge, or two spurs running towards each
other.

> **It does not change the answer, and that is why it was measured.** The rule is still
> "inset, then count polygons", and counting polygons does not care where the split is.
> What is refuted is the *reasoning*, and a rule believed for a reason that is false is one
> ruleset change away from being believed for nothing.

## §7t.10.4 ⚠️ NO THRESHOLD IS NEEDED, AND ONLY THE MINORITY VERDICT IS FRAGILE

Both halves of the rule **are** `Quarter.SidewalkWidth` — the estate is inset by it and the
corridor is widened by it — so moving that one number moves the whole rule. How far it has
to move before the answer changes is the entire sensitivity of the policy, wherever in the
block the narrowest place happens to be. Bisected per block:

| how much the pavement width would have to change | flag off | flag on |
|---|---|---|
| **notch → split**, p50 | +9.4 m | +7.1 m |
| ...within 0.5 m | 6 of 4 757 | 91 of 4 289 |
| ...within 1 m | 14 | 184 |
| ...within 2 m | 41 | 413 |
| ...never splits, up to a 32 m cap | 117 | 122 |
| **split → notch**, p50 | −2.21 m | −0.73 m |
| ...within 0.1 m | **3 of 21** | **15 of 150** |
| ...within 0.25 m | 3 | 34 |
| ...within 0.5 m | **4 of 21** | **58 of 150** |
| ...within 1 m | 5 | 86 |

> **A block that comes back as one piece is nowhere near the decision. A block that comes
> back as two often is**: 4 of 21 and 58 of 150 become one estate again on half a metre of
> pavement, and 15 of the flag-on splits turn on a single decimetre.

That is an argument for the notch being the **default** and the split being the exception it
already is, and against reading any individual split as a design statement. **No threshold
constant is needed beyond the inset that already exists** — but the split verdict should be
understood as "the geometry insisted", not "the city chose".

## §7t.10.5 The second estate is worth having, when there is one

| the smaller of the two pieces | flag off | flag on |
|---|---|---|
| area p05 / p50 / p95 | 310 / **2 412** / 13 120 m² | 36 / **1 671** / 13 058 m² |
| `minHouseSide` p05 / p50 / p95 | 0.71 / **19.3** / 40.0 m | 1.20 / **18.1** / 70.2 m |
| capped to one storey by `minHouseSide <= 2` | 2 of 21 | 11 of 150 |
| ...or by `downtownness < 0.3` anyway | 2 | 0 |
| under 100 m² | 1 | 20 |
| **empty (`mn == 0`)** | **0** | **0** |

A median second estate is comparable with a whole ordinary block, and nothing ever comes
back with no points at all, so `_createBuildings`' `mn == 0` return is never reached. The
tail is real and small.

## §7t.10.6 A quarter of these blocks hold more than one spur

| | flag off | flag on |
|---|---|---|
| one spur tip inside | 3 617 | 3 628 |
| **more than one** | **1 161** | **811** |
| most in one block | 8 | 9 |
| spur roots on their block's ring | 6 220 | 5 333 |
| ...the ring passes through that root twice | 3 | 1 |
| 2-cored rings that revisit any junction | 21 | 5 |

A policy phrased as *"one estate either side of the spur"* would therefore have to mean
three or more estates a quarter of the time, and it has no way to say which side is which.
Counting polygons has no such problem — the geometry answers "how many estates", not the
policy. That is the third reason to prefer it.

The pinch §7t.2 is about is all but gone from the 2-cored ring, which is what peeling is for.

## §7t.10.7 ⚠️ THE COUPLING, CHECKED RATHER THAN ARGUED: two estates need two footings

`BuildingFooting.BaseHeightOf` answers the **block's** lowest corner and everything on the
block stands on it. Its justification is written into the class and is about to stop being
true — *"a block carries exactly one estate and at most one building"*, which is what made
the block-wide minimum only 0.19–0.61 m below the exact footprint minimum at the median.

Split the block in two and the higher piece is buried by the difference between the two
pieces' own lowest corners. Measured on the **shipped terrain** (`ShippedTerrain`'s
relaxation, i.e. what `RelaxedStreetHeight` over `TerrainStreetHeight` answers in the game),
corners assigned to the piece they are nearest to:

| extra burial imposed on the higher piece | flag off | flag on |
|---|---|---|
| p05 / p50 / p95 / worst | 0.73 / **7.46** / 18.39 / **21.17 m** | 0.61 / **6.21** / 16.10 / **28.08 m** |
| over 0.5 m | 20 of 21 | 145 of 150 |
| over 2 m | 17 | 123 |
| over 5 m | 12 | 84 |

> **A "two estates" policy cannot be built without giving each estate its own footing.** On
> a flat city this coupling costs exactly nothing, which is why it had to be measured on the
> ground the game ships.

## §7t.10.8 The mutations

Five driven against the production expressions this measurement reads, restored with `cp` +
`touch` so MSBuild rebuilds (§15). Failures are against `BlockSpurEstateTests` (18
assertions).

| # | mutation | file | failures |
|---|---|---|---|
| 1 | `FootprintOf` ignores its margin | `BlockGraph.cs` | **13** |
| 2 | `Quarter.SidewalkWidth` is a constant 2 m | `Quarter.cs` | **14** |
| 3 | `ArmCountOf` counts every arm, not only block arms | `BlockGraph.cs` | **6** |
| 4 | the block walk terminates on the directed edge — §7t.5(a) itself | `QuarterGenerator.cs` | **2** |
| 5 | a section point is the junction's own position | `StreetPoint.cs` | **18** |

**None survived.** 4 is the interesting one: the proposed repair (a) moves exactly the two
assertions about which spurs are inside a stored quarter and nothing else, which is what
says this file measures the 2-core rather than today's blocks. 3 fails on the flag-on half
only, since a flag-off city has no structure arm for the filter to remove.

## §7t.10.9 What this round moved

**Nothing.** No file under `JoyceCode/` is touched; `street-fingerprints.json`,
`street-fingerprints-gradesep.json`, `street-geometry.json`, `street-cost-baseline.json` and
`street-relaxed-heights.json` are untouched; `ClusterStorage.DbVersion` is untouched. Tests:
`tests/JoyceCode.Tests/engine/streets/{SpurBlocks,BlockSpurEstateTests}.cs` (18 new; **1744
xUnit** against 1726, TALE 200/200). `BlockGraphTests._twoCoreOf` became
`BlockGraphTests.TwoCoreOf` and `BlockRingClosureTests` grew `World`, `RingIsBroken` and
`InsidePlan` as `internal`, so that both files ask the same questions rather than two copies
of them.

## §7t.10.10 The answer, in one paragraph

**Mostly-notch, overwhelmingly.** 99.6 % / 96.6 % of these blocks come back as one estate
with a slot cut out of it, and the split is a rare exception the geometry announces by
itself. **No threshold constant is needed** beyond the `Quarter.SidewalkWidth` the estate is
already inset by — inset, then count polygons — provided the subtraction goes where
`ExcludeStructures` already is, *after* the inset and not before it. **The second estate is
worth having when it appears** (median 2 412 / 1 671 m², one storey in only 2 / 11 cases),
but it comes with a coupling that is not optional: `BuildingFooting.BaseHeightOf` would bury
the higher piece by a median 6–7 m and up to 28 m. And **the decision is much larger than
§7t's counts made it look** — repair (b) creates 4 778 / 4 439 blocks where 4 559 / 4 167
holes are drawn today.

## §7t.10.11 Found and NOT fixed

- Everything in §7t.9, unchanged: the defect itself, the 33 % of discarded faces, the
  1881 m² outlier, the 0 / 2 spurs inside a closed block, and the unreproduced sighting.
- **`BuildingFooting.BaseHeightOf` is block-wide** and its stated justification stops being
  true the moment a block carries two estates (§7t.10.7).
- **`_createBuildings` still concatenates every polygon** into one ring, so any (b) that
  produced two pieces without also fixing that would design one self-crossing building
  across both — the same TXWTODO §14.4 already names.
- **The 43 flag-on blocks whose pavement inset splits them with no spur involved** are
  §14.4's pre-existing defect over the world rather than the seven pinned seeds, and nothing
  records them.
- **The order of inset and subtraction is worth eight times the geometry**, and nothing in
  the tree states which order is intended (§7t.10.2).

---

# §7u — WP-O1: the block trace runs over the 2-core (2026-09-07, FIXED)

Ledger item (o), repair **(b)**, first of three work packages. The owner chose (b) in full:
*peel the block graph to its 2-core so a dead-end spur is not a block edge — the ring then
closes AND the block stands, going round the spur — then subtract the spur from the estate
and keep every polygon the inset returns.* WP-O1 is the peel and the termination.
Deliberately NOT here: the estate subtraction, `_createBuildings`' polygon concatenation,
and `BuildingFooting`. Those are WP-O2 (§7v) and WP-O3 (§7w).

## §7u.1 What was built

`engine.streets.generation.BlockGraph` gains three expressions, and `QuarterGenerator`
uses all three:

- **`TwoCoreOf(store)`** — peel every junction with fewer than two block arms, iteratively
  until a fixed point (peeling one spur can leave its neighbour with one arm). Returns the
  `StreetPoint` objects, by reference, so the trap of §11 — *a junction's identity changes
  when it joins the store* — cannot be walked into.
- **`AcceptWithin(core)`** — `IsBlockEdge(s) && core.Contains(s.A) && core.Contains(s.B)`.
  One delegate per city, used both as the trace's start filter and as
  `StreetPoint.GetNextAngle`'s filter, so the two cannot disagree about what a block arm
  is.
- **`IsInteriorFace(ring)`** — see §7u.3.

`QuarterGenerator.Generate()` then terminates on the **(junction, outgoing stroke) pair**:

```csharp
if (spNext == spStart && strokeNext == stroke)
```

`BlockGraphTests.TwoCoreOf` is now a view of the production expression rather than a second
copy of it (`BlockGraph.TwoCoreOf(store).Select(sp => sp.Id)`), which is what §7e's whole
lesson is about. Two dead locals went with the rewrite — `solestroke`, never true, and
`sumOfAngles`, computed and never read.

## §7u.2 The headline: the defect closes, and a third of the city comes back

| | flag off (= the flat city) | flag on |
|---|---|---|
| quarters | 36 327 → **40 891** | 33 432 → **37 609** |
| rings that do not close | 219 → **0** | 274 → **0** |
| directed block edges in a stored block | 203 037 (66.8 %) → **260 283 (85.6 %)** | 163 558 (71.6 %) → **198 275 (86.8 %)** |
| ...on an arm the peel removed | — | — |
| | 28 596 (9.4 %) | 19 246 (8.4 %) |
| ...**in a discarded face** | 101 113 (**33.2 %**) → **15 271 (5.0 %)** | 64 790 (**28.4 %**) → **10 827 (4.7 %)** |

§7t.4's third of the street graph was faces refused for `hasNullSection`. What is discarded
now is the **outer face of each of the seventy components and nothing else** — 5.0 % and
4.7 % of the directed block edges, i.e. the outside of the city. The rest of the old 33 %
either became a block or stopped being a block edge at all.

⚠️ **The quarter count lands exactly on §7t.10.1's prediction** — 40 891 and 37 609 were
that section's *"2-cored interior faces"*, measured by an independently written face walk in
`SpurBlocks`. That is the control that says the production trace and the measurement agree
face for face, and `BlockSpurEstateTests` now asserts it as an equality rather than as
"within five".

## §7u.3 ⚠️ THE OUTER FACE NEEDED A RULE OF ITS OWN, and nothing in the plan said so

`QuarterGenerator` never had a rule for the outside. Its comment said so:

> `// TXWTODO: We do not explicitely detect the "outside".`
> `/* However, most likely, the "outside" does have dead ends, so do not add them as quarters. */`

That was true and it was an **accident**. The outer face of a component ran through some
dead-end spur on the city's edge, so it was refused as `hasNullSection`. Peel the spurs away
and the outer face becomes a perfectly good closed ring of junctions that all have corners —
and without a rule of its own the generator stores **one city block per connected component
covering the entire city**, with an estate and a building on it.

The rule is the winding. The walk always turns to the next arm clockwise, so every interior
face comes out one way round and the single outer face of each component the other.
Measured over the seventy cities: **exactly 70 faces of 40 961 wind the other way flag off
and 70 of 37 679 flag on** — one per component — and in every city the largest face by area
is one of them.

⚠️ **It is NOT `SidewalkRing.SignedArea2Of`, and that is measured rather than argued.** That
expression accumulates absolute coordinates in float, which is right for a pavement ring a
few tens of metres across. A face ring may run round a 3800 m city, where the products reach
4·10⁶ and one float step is a quarter of a square metre; the shipped world puts seventy
cities at a median 36 km out. `IsInteriorFace` translates to the ring's own first corner and
accumulates in double. **The mutation that replaces it with `SidewalkRing.SignedArea2Of`
fails 3.**

## §7u.4 ⚠️ WP-O1 ALONE MAKES THE REPORTED SYMPTOM WORSE, by twenty times

A 2-cored block contains its spurs by construction and nothing here subtracts them from the
estate. That is why the three work packages are ordered this way, and the cost is measured
rather than left to be discovered:

| | flag off | flag on |
|---|---|---|
| dead-end spurs | 9 840 | 8 100 |
| ...inside a stored block | 222 → **6 422** | 272 → **5 498** |
| ...**whose stub carriageway is under a building** | 146 → **4 328** | 190 → **3 696** |
| buildings | 24 293 → **27 384** | 22 036 → **24 858** |
| ...**over a `Street` carriageway** | 156 → **3 247** | 191 → **2 986** |
| overlap p50 / p95 / worst | 622 / 1025 / 2042 → **654 / 956 / 2215 m²** | 1503 / 2088 / 2458 → **1609 / 2205 / 2525 m²** |
| cities affected, of 70 | 49 → **69** | 51 → **68** |

`TwoCoreBlockTests.TheSpurIsInsideTheBlockAndTheBuildingIsStillOnIt` asserts every one of
these, and it is WP-O2's positive control: the estate exclusion has to drive the last row to
zero and move the rest deliberately.

## §7u.5 ⚠️ THE FINDING: the block corner across a skipped arm is NOT WP-O1's, and six gates could not see it

Five property gates broke, and every one of them broke for one reason. A junction's section
array pairs arms **adjacent in the angle array**. When the block graph skips an arm, the two
arms the block turns between are not adjacent there, so the corner is the mitre **across**
the skipped arm — geometrically right (it lies on both arms' carriageway edge lines, which is
`SectionMitre`'s own guarantee), and not one of the junction's section points.

⚠️ **WP-B5 §14.3 established exactly this for a ramp leaving a foot, and it has been in the
shipped flag-on city since 2026-09-06.** What made it invisible is that
`QuarterFloorTests`, `QuarterFloorFacingTests`, `PavementCrossFallTests`, `KerbSeamTests`,
`PedestrianCrossingTests` and `QuarterLoopRouteTests` all build a **flag-off** city, where
nothing skipped an arm — and `BlockGraphTests.NoBlockOutlineCrossesItself` does not include
`seed008@500`, the one pinned seed that already had a self-crossing outline from it. WP-O1
gives the flag-off city skipped arms too, so the class becomes visible where the gates look.
**It was measured on the pre-WP-O1 tree with the flag on, not inferred**, by restoring both
production files and re-running.

| pinned seed, flat | corners across a skipped arm, flag off | flag on |
|---|---|---|
| `seed000@500` | 0 of 16 | 0 → 6 of 32 |
| `seed011@500` | 0 of 8 | 0 of 12 |
| `Yelukhdidru@800` | 0 → 1 of 56 | 2 of 36 |
| `seed000@1500` | 0 → 14 of 523 | 27 → 36 of 416 |
| `seed017@2400` | 0 → 38 of 1629 | 76 → 100 of 1197 |
| `Yelukhdidru@3000` | 0 → 68 of 3153 | 110 → 155 of 1988 |
| world | **6 223 of 260 283 (2.4 %)** | **6 481 of 198 275 (3.3 %)** |

Three consequences, each measured:

**(a) The pavement is not culled. It stands vertical.** Where the two arms either side of the
skipped one are collinear — a spur hanging off the middle of a straight street — the mitre
lands on the same kerb line as the corners either side of it, giving three plan-collinear
corners. ⚠️ **The triangle's normal `Y` is then EXACTLY 0.000000, on every ground, never
negative**: zero plan area, a vertical sliver rather than a back-facing pavement. **The §7j
class this repository has a reported symptom for is intact** and both gates now assert
`n.Y >= 0` unconditionally, with the exactly-zero ones counted (1 block flag-off on
`seed000@1500` and 2 on `Yelukhdidru@3000`, worth up to 735 m² of edge-on wall on rolling
ground).

**(b) The kerb leaves the carriageway there, and NOT only on that edge.** `RoadSurface` ends
a carriageway at the section points (`TryCornersOf` reads the section array), so along an
edge whose corner is the mitre across a skipped arm the kerb runs past the end of its own
road. ⚠️ **The mitre also lies on the NEIGHBOURING stroke's kerb line, at a different
distance along it from where that road ends**, so the neighbouring edge's endpoint moves and
its interpolation parameter stops matching the road's chord parameter — measured, a
per-EDGE exclusion still left 0.433 m on the edge next to a skipped corner, which is why
`KerbSeamTests` excludes at the block level. ⚠️ **This is a real weakening and it is said out
loud: 22 % of the sampled kerb on `Yelukhdidru@3000` and 25 % on `seed000@1500` now carry a
2 m bound instead of the 1 cm the rest keeps**, worst measured **1.674 m** on rolling ground.

**(c) A self-crossing outline, once.** At a reflex wedge the mitre stands as far out as
`SectionMitre.MitreLimit` allows — three average half widths, up to 33 m on a wide street —
which can poke it out of its own block. Flag off it is **0 on every pinned seed**; flag on it
is 1 on `Yelukhdidru@3000` flat and terrain, against **1 on `seed008@500` before WP-O1**.
The gate now asserts the property — a self-crossing outline only ever happens where the block
turns across a skipped arm — and records the count.

## §7u.6 What each city does, per pinned seed

Block / estate / building / shop census, old → new. `seed000@500` and `seed011@500` do not
move at all flag off, which is the control: they have no spur whose face was being discarded.

| seed | flag off | flag on, flat | flag on, terrain |
|---|---|---|---|
| `seed000@500` | 3,3,3,69 → **3,3,3,69** | 2,2,2,0 → **4,4,4,0** | 3,3,3,51 → **6,6,6,282** |
| `seed011@500` | 2,2,2,40 → **2,2,2,40** | 3,3,3,83 → **3,3,3,83** | 3,3,3,83 → **4,4,4,190** |
| `Yelukhdidru@400` | 0 → **0** | 0 → **0** | 0 → **0** |
| `Yelukhdidru@800` | 10,10,3,113 → **11,11,4,198** | 7,7,6,251 → **8,8,6,251** | 11,11,7,339 → **14,14,8,339** |
| `seed000@1500` | 82,82,81,1336 → **94,94,93,2006** | 61,61,57,914 → **73,73,69,1669** | 85,85,81,1525 → **98,98,94,1950** |
| `seed017@2400` | 221,221,134,3015 → **250,250,150,4055** | 165,165,80,1050 → **189,189,95,2572** | 233,233,118,2076 → **261,261,131,3061** |
| `Yelukhdidru@3000` | 445,445,148,2904 → **497,497,164,3571** | 282,282,81,1273 → **327,327,100,1894** | 379,379,111,2023 → **431,431,126,2023** |
| `seed008@500` | 4,4,4,41 → **4,4,4,41** | 5,5,5,97 → **5,5,5,97** | — → **7,7,6,203** |

## §7u.7 ⚠️ NOT ONE BASELINE FILE MOVED, INCLUDING THE ONE THE BRIEF EXPECTED TO

The owner authorised a `street-geometry.json` change. **It needs none.**
`street-fingerprints.json`, `street-fingerprints-gradesep.json`, `street-geometry.json`,
`street-cost-baseline.json` and `street-relaxed-heights.json` are byte-identical to
`ddf9a6e2`. The first two, the fourth and the fifth record the stroke NETWORK, which the
block trace does not touch — expected. `street-geometry.json` records the **road mesh**,
which `GenerateClusterStreetsOperator` builds from the section arrays and not from the
quarters, so it does not move either. Every recorded number that did move is a block census
in a test file, and none of those is a baseline JSON.

**`ClusterStorage.DbVersion` is NOT bumped, checked rather than assumed.** It persists
`Stroke` and `StreetPoint` only; `ClusterDesc._triggerStreets` calls `_findQuarters()` on
every start whether the strokes came from the cache or from the generator, so nothing
persisted changes shape and no player's `worldcache` needs deleting.

## §7u.8 The gate that is worth more than the counts: Euler

`TwoCoreBlockTests.TheBlocksAreEveryFaceOfTheCoreButTheOutsideOfEachComponent` asserts

> quarters == E − V + C

over the 2-core, per seed and per flag state. It is an arithmetic statement about the graph
and knows nothing about how `QuarterGenerator` walks it, so it says at once that no face is
missed, that no face is discarded for `hasNullSection` or a dead end, and that the outer face
— and only the outer face — is refused. It is what makes the surviving mutation below an
equivalence rather than a hole.

## §7u.9 The mutations

Eleven driven against `BlockGraph.cs` and `QuarterGenerator.cs`, restored with `cp` + `touch`
so MSBuild rebuilds (§15). Failures are against `TwoCoreBlockTests` + `BlockGraphTests`,
120 assertions.

| # | mutation | failures |
|---|---|---|
| 1 | the peel is a single pass | **20** |
| 2 | the peel drops `degree < 1` instead of `< 2` | **35** |
| 3 | `AcceptWithin` ignores the core | **29** |
| 4 | `AcceptWithin` checks only the `A` end | **28** |
| 5 | terminate on the junction, not the directed edge — §7t.5(a) | **4** |
| 6 | `IsInteriorFace` accepts every face | **43** |
| 7 | `IsInteriorFace`'s sign flipped | **45** |
| 8 | `IsInteriorFace` is `SidewalkRing.SignedArea2Of` | **3** |
| 9 | the `hasNullSection` discard removed | ⚠️ **survived** |
| 10 | nothing is ever peeled | **39** |
| 11 | the peel counts structure arms too | **25** |

**9 is the one survivor and it is provably equivalent given the peel**, not a hole:
`hasNullSection` is set only where `BlockGraph.ArmCountOf(spNext) < 2`, and every junction
left in the core has at least two arms inside it. It used to discard a third of all faces
(§7t.4) and now discards none. It is **kept rather than deleted** — it is the only thing
between a loosened peel and a corner left at the origin — and what says it is unreachable
rather than untested is the Euler gate, which would see a block go missing.

**5 is worth reading twice.** Reverting the termination to the vertex test still fails 4,
because the peel does not remove a **bridge**: an edge whose two ends both lie on cycles
survives a 2-core, and the face beside it runs along it twice. 31 stored blocks flag off and
10 flag on have a ring that passes through one junction twice, so the directed-edge test is
load bearing on real cities and not only on the fixture. The fixture is a small square inside
a big one joined by a single street — an annulus with a slit — and it is in
`AFaceThatPassesThroughOneJunctionTwiceIsStillWalkedWhole`.

## §7u.10 Gates superseded, with their old text

None re-baselined silently; each carries what it used to say in its own doc comment.

- `BlockGraphTests.FlagOffCensus` / `FlagOnCensus` — the two census tables (§7u.6).
- `BlockGraphTests.NoBlockOutlineCrossesItself` → `ABlockOutlineCrossesItselfOnlyWhereItTurnsAcrossASkippedArm`. Was *"zero on every seed with either flag, flat or on terrain"*; it was not, and `seed008@500` is why.
- `BlockRingClosureTests` — five Theories deleted, their numbers and their successors written into the file header: `ABlockRingIsClosedByStreetsExceptWhenItIsNot`, `ABuildingOnABrokenRingStandsOnAStreet`, `TheStreetThatRunsIntoTheBuildingIsADeadEndSpur`, `AThirdOfTheBlockEdgesAreInFacesNobodyBuildsOn`, `CompletingTheWalkWouldDiscardTheBlockAltogether`, `ThePinnedSeedsCarryThisMany`. What stays is the world harness and `TheFlagOffNetworkIsTheFlatCity`.
- `BlockSpurEstateTests.TheTwoCoreGivesABlockToGroundThatHasNoneToday` → `...ThatHadNoneBeforeWpO1`. Its "in a stored quarter / broken / hole" counts were 219/219/4559 and 272/271/4167; they are now all / none / none, and the control it lost is replaced by the stronger `CoreFaces == StoredQuarters`.
- `QuarterFloorTests.ACornerIsASectionPointOfItsOwnJunctionAndNoOther` → `ACornerIsTheMitreOfItsOwnJunctionAndNoOther`. Membership of the section array becomes exact equality with `StreetPoint.SectionPointBetween`, which is strictly stronger and reduces to the old statement wherever the two arms are adjacent.
- `QuarterFloorFacingTests.EveryBlocksPavementFacesUpward` and `PavementCrossFallTests.EveryPavementTriangleFacesUpward` — `n.Y > 0` becomes `n.Y >= 0`, with the exactly-zero ones counted and confined to blocks that turn across a skipped arm.
- `KerbSeamTests.TheKerbRestsOnTheCarriagewayAlongEveryBlockEdge` — a third population, §7u.5(b).
- `PedestrianCrossingTests.ACornerIsFiledUnderTheJunctionItStandsOn` — *"within 5 cm of a section point of the junction it is filed under"* becomes that, or within 40 m of the junction itself, capped at one corner in twenty. The off-by-one this gate exists for was 70–97 m.
- `QuarterLoopRouteTests.EverySegmentNamesTheStreetItRunsAlong` — section-array membership becomes equality with `SectionPointBetween`, as in `QuarterFloorTests`.
- `CrossingAtARampFootTests.AFlagOffCityGetsExactlyTheCrossingLanesItAlwaysGot` → `AFlagOffCityGetsTheseCrossingLanes`; 8/0/0/28/444/1398/2822 → 8/0/0/36/650/1926/3876. `ARampFootStillGetsItsPedestrianCrossings` 2/4/8/28 → 2/6/8/37, `ACrossingAtAFootPassesTheRampMouthAtGroundLevel` 0/2/4/14 → 0/4/4/16. More blocks means more pavement corners means more crossings; the crossing rule itself did not move.

Tests: `tests/JoyceCode.Tests/engine/streets/TwoCoreBlockTests.cs` (37 new; **1763 xUnit**
against 1744, TALE 200/200).

## §7u.11 Found and NOT fixed

- **The reported symptom is worse until WP-O2** (§7u.4), by construction and by design.
- ⚠️ **The block corner across a skipped arm** (§7u.5) — the kerb leaving the carriageway
  at a spur mouth or a ramp mouth, the vertical pavement sliver, and the one self-crossing
  outline. Pre-existing in the flag-on city since WP-B5 and now in the flag-off one too. The
  repair is known and is not small: `RoadSurface.TryCornersOf` would have to end a
  carriageway at the corner the BLOCK turns at rather than at the section point, which moves
  the road mesh and therefore `street-geometry.json`. Not WP-O1's.
- **The outer face of a component is refused by its winding**, which is correct for a planar
  embedding and says nothing about a component nested inside another one's block. No such
  city exists today; nothing checks for one.
- Everything in §7t.9 and §7t.10.11 that WP-O1 does not reach: the 1881 m² outlier on a ring
  that closed (now a ring like any other), `BuildingFooting.BaseHeightOf`'s block-wide bound,
  `_createBuildings` concatenating every polygon, the 43 flag-on blocks the inset splits on
  its own, and the inset/subtract order.
- ⚠️ **THE SIGHTING IS NOW REPRODUCIBLE AT THE START CITY, WHICH IS THE OPPOSITE OF §7t.7.**
  That section established that `cluster-clusters-mydear-0` — 1000 m, named `Yelukhdidru`,
  where the player stood — had **no broken ring, no building over a street and no spur inside
  any block, in either flag state**, and that the class was established while the instance
  was not. After WP-O1 it has **42 quarters and 5 buildings over a `Street` carriageway flag
  off, worst 1231 m², and 28 quarters and 4 flag on, worst 1630 m²**, over 19 and 21 dead-end
  spurs. So WP-O1 alone puts the reported picture *at the reported place*, and WP-O2 is what
  takes it away again. It does not settle whether the original sighting was this mechanism —
  it was not, in that city, before today — and §7t.7's question for the owner still stands.

---

# §7v — WP-O2: the spur comes out of the estate, and every piece gets a building (2026-09-07, FIXED)

Ledger item (o), repair **(b)**, second of three work packages. WP-O1 (§7u) peeled the block
graph to its 2-core so that a face pinched by a dead-end spur closes round it instead of
being cut short by a chord — and left the spur **inside** the block with nothing subtracting
it, which is why it made the reported symptom twenty times worse on purpose. WP-O2 is the
subtraction and the polygon count. Deliberately NOT here: `BuildingFooting.BaseHeightOf`,
which is still the **block's** lowest corner and is now wrong for a block carrying two
estates. That is WP-O3 (§7w).

## §7v.1 What was built

Three changes, in two files.

- **`BlockGraph.SpurCorridorsOf(store, core)`** — every block edge with an end outside the
  2-core, i.e. the dead-end spur trees. It is the exact complement of `AcceptWithin`, written
  from the same two terms, and `SpurEstateTests.ASpurCorridorIsExactlyAnArmThePeelRemoved`
  asserts that per stroke on twelve cities: a road the block trace runs **along** is never
  subtracted from the estate, and a road it refuses always is.
- **`BlockGraph.ExcludeCarriageways(estate, strokes, margin)`** — the one expression for
  *this road is not buildable land*: the estate less each carriageway widened by `margin` on
  every side. `ExcludeStructures` is now its structure-filtered wrapper, so a ramp and a spur
  are removed by the same two lines with the same margin — the block's own
  `Quarter.SidewalkWidth`, the number the estate is already inset by, so no new constant
  enters the rule.
- **`QuarterGenerator.BuildableLandOf(quarter, estate, structures, spurs)`** — inset,
  subtract, and hand back the polygons. `_createBuildings` designs **one building per
  polygon**; its `TXWTODO: What if we would have multiple polygons?` and the concatenation
  under it are gone, and so is `BlockGraph.LargestOf`.

`minHouseSide` is now measured round the polygon it belongs to. It used to be measured round
the concatenation of all of them, so the step from the last corner of one piece to the first
corner of the next counted as a side — and it is the *shortest* side that decides whether a
building may be more than one storey.

## §7v.2 ⚠️ THE HEADLINE: the report closes, on both flags and at the start city

Over the shipped world — `GenerateClustersOperator`'s own cluster list seeded `"mydear"`,
seventy cities — a building's outline against every carriageway of its own city at its
**bare** width, so this is *is the house on the road* and not *is the house near the road*.

| | flag off (= the flat city) | flag on |
|---|---|---|
| buildings **over a `Street` carriageway** | 3247 → **13** | 2986 → **0** |
| ...of those, **on a dead-end spur** | (not split out) → **0** | (not split out) → **0** |
| ...on a street the block **runs along** | (not split out) → **13** | (not split out) → **0** |
| buildings over a `Ramp`, `Bridge` or `Tunnel` | 0 → **0** | 0 → **0** |
| spurs whose **stub is under a building** | 4328 → **0** | 3696 → **0** |
| spurs | 9840 | 8100 |
| ...inside a block (unchanged, the control) | 6422 | 5498 |
| buildings | 27 384 → **27 403** | 24 858 → **26 054** |
| cities with a building over a road, of 70 | 69 → **12** | 68 → **0** |

**The start city, by name**, because it is the city the owner plays and because §7u.11 put the
reported picture there for the first time: `cluster-clusters-mydear-0`, 1000 m, named
`Yelukhdidru`, went from **5 buildings over a `Street` flag off (worst 1231 m²) and 4 flag on
(worst 1630 m²)** to **0 and 0**, over 42 quarters / 41 buildings and 28 / 28.

## §7v.3 ⚠️ WHAT IS LEFT IS NOT THIS CLASS, and §7t already counted it

The 13 flag-off residuals are not spurs and not structures. Every one of them overlaps a
street **its own block runs along**, by **0.9 to 13.4 m²**, on a block with a 2 m pavement, in
twelve cities of 800–3800 m. Three of the thirteen are on a block that turns across a skipped
arm (§7u.5) and ten are not; none is on a self-crossing ring and none has a self-crossing
outline.

> **That is §7t's own control seen again.** Before WP-O1, §7t measured the buildings on
> blocks whose ring *did* close and found **10 flag off and 1 flag on**, describing them as
> *"1–13 m² corner slivers"*. Same size, same shape, same rate against 12 % more blocks. It
> is the estate's inset meeting the carriageway rectangle near a junction; it predates every
> work package on this page, and the gate names it rather than rounding it into zero.

## §7v.4 Mostly-notch, and the flag-off half lands on §7t.10's prediction

For each stored block: the land `BuildableLandOf` returns, counted.

| pieces | flag off | flag on |
|---|---|---|
| none | 9 | 522 |
| **one** | **40 850** | **35 514** |
| two | 32 | 1448 |
| three | 0 | 113 |
| four | 0 | 12 |

Restricted to the blocks that hold a dead-end spur:

| | flag off | flag on |
|---|---|---|
| blocks holding a spur | **4780** (§7t.10 reconstructed 4778) | 4444 (4439) |
| ...in one piece | **4757** (§7t.10: **4757**) | 3848 (4289) |
| ...in two | 23 (21) | 524 (142) |
| ...already split before the spur is subtracted | 1 | 348 |

⚠️ **The flag-off half is the control that says the measurement and the shipped rule are the
same rule.** §7t.10 reconstructed the 2-cored block off to one side, with its own face walk
and its own copy of the accept rule, and got 4757 of 4778; the production expression on the
blocks the game stores gets 4757 of 4780. Two blocks and two splits apart.

⚠️ **The flag-on half does NOT land on it, and the reason is stated rather than absorbed.**
§7t.10 subtracted only the spur. A flag-on block may also hold a ramp, a deck or a bore, and
the production expression subtracts those too: **348** of these blocks are already in more
than one piece before a spur is subtracted at all, against §7t.10's 43 for the inset alone.
The extra splits are structures, not a disagreement about spurs.

**No threshold constant was needed**, which is §7t.10's answer built: inset by the block's own
`SidewalkWidth`, subtract the corridor widened by the same, count the polygons.
`minHouseSide <= 2.0f` and the `mn == 0` return are untouched and still do what they did.

## §7v.5 ⚠️ THE ORDER IS THE ONE THING THAT COULD HAVE BEEN GOT WRONG SILENTLY

Both orders remove the spur from the estate, so **both drive the report to zero**. They
disagree only about how often the block comes back in two pieces — 21 / 150 this way against
163 / 646 the other (§7t.10.2), eight times the geometry from identical input — and nothing in
the tree stated which was intended.

`SpurEstateTests.TheSubtractionHappensAfterTheInsetAndNotBefore` drives it as the
**threshold** rather than as one case, because a single spur depth can only ever say that two
answers differ somewhere. On a 400 m square block, the shallowest spur that still leaves one
piece is measured under each order:

- inset first, then subtract: the land bridge is (tip → boundary) − **2** × `SidewalkWidth`;
- subtract first, then inset: the inset takes a **third** pavement width out of the notch too.

Measured, the two thresholds differ by exactly one pavement width. That also pins both uses of
`SidewalkWidth` at once: a corridor widened by nothing would put the production threshold at
one pavement width instead of two, so the fixture kills the margin as well as the order.

## §7v.6 ⚠️ TWO THINGS REMOVING `LargestOf` COULD HAVE GOT SILENTLY WRONG

**(a) A hole is a polygon too.** Clipper's flat path output puts a hole in the same list as
the piece it is a hole in, distinguished only by its winding. "One building per polygon" over
that list would design a building whose outline is exactly the hole — a house standing
precisely on the road that made it — and it never happened while only the largest piece
survived. `ExcludeCarriageways` takes the top-level contours of a `PolyTree` instead, and
`BlockGraph.DifferenceOf` exposes the tree so the count can be asserted rather than assumed:
**0 holes flag off and 0 flag on**, over 40 891 and 37 609 blocks. It is not luck — a
carriageway standing inside a block hangs off a junction **on that block's ring**, so its
footprint always reaches the boundary and cuts a notch rather than an island.

**(b) A building might not be a piece at all.**
`EveryBuildingIsOnePieceOfItsBlocksBuildableLand` asserts the identity — the building's points
are one of `BuildableLandOf`'s polygons, reversed, corner for corner — rather than a count or
an area, because a count cannot tell a building designed on one piece from one designed on the
union of two, and an area cannot tell it from a building on the largest. **0 exceptions on
either flag.** Blocks carrying more than one building: **13 flag off and 793 flag on**.

⚠️ **One thing is recorded and NOT asserted at zero.** 1 building of 27 403 flag off and 2 of
26 054 flag on have an outline that **touches itself**. Those are pinches at Clipper's own
decimetre — two parts of one contour meeting within 0.1 m where the inset all but split the
block — returned as one self-touching path rather than two polygons
(`Clipper.SimplifyPolygon` splits the flag-off one in two). **Two of the three come back
identically with no spur subtracted at all**, so it is the pavement inset's own pinch,
§14.4's class at the resolution limit, and not this work package's.

## §7v.7 The second estate

| the smaller of two pieces | flag off | flag on |
|---|---|---|
| how many | 32 | 1573 |
| area p50 | **2280 m²** (§7t.10: 2412) | **5104 m²** |
| `minHouseSide` p50 | **17.0 m** (§7t.10: 19.3) | **20.0 m** |
| capped to one storey by `minHouseSide <= 2` | 4 | 295 |
| under 100 m² | 2 | 27 |
| **empty (`mn == 0`)** | **0** | **0** |

The flag-on figures are larger because most flag-on splits are structures rather than spurs: a
deck cuts a block into two large halves where a spur takes a slice off one end. Nothing ever
comes back with no points, so `_createBuildings`' `mn == 0` return is still never reached.

## §7v.8 ⚠️ THE COUPLING WP-O2 DELIBERATELY DOES NOT FIX

`BuildingFooting.BaseHeightOf` answers the **block's** lowest corner and everything on the
block stands on it, justified in its own class by *"a block carries exactly one estate and at
most one building"*. **WP-O2 falsifies that on 13 blocks flag off and 793 flag on.** §7t.10.7
measured the cost on the shipped terrain — the higher piece is buried by a median **7.46 /
6.21 m** and up to **28.1 m**, over 5 m on 12 of 21 and 84 of 150 — and it is **exactly zero
on a flat city**, which is why it had to be measured on the ground the game ships.

That is WP-O3 and it is left alone deliberately. It does not make any gate here dishonest: the
gates in this file are all about **plan** geometry, which the footing does not touch.

## §7v.9 What each city does, per pinned seed

Block / estate / building / shop census, WP-O1 → WP-O2. **Quarters and estates do not move
anywhere**, because WP-O2 does not touch the trace; what moves is what stands on a block.

| seed | flag off | flag on, flat | flag on, terrain |
|---|---|---|---|
| `seed000@500` | 3,3,3,69 → **unchanged** | 4,4,4,0 → **4,4,6,92** | 6,6,6,282 → **6,6,6,320** |
| `seed011@500` | 2,2,2,40 → **unchanged** | 3,3,3,83 → **unchanged** | 4,4,4,190 → **4,4,4,223** |
| `Yelukhdidru@400` | 0 → **0** | 0 → **0** | 0 → **0** |
| `Yelukhdidru@800` | 11,11,4,198 → **11,11,4,222** | 8,8,6,251 → **8,8,7,319** | 14,14,8,339 → **14,14,10,406** |
| `seed000@1500` | 94,94,93,2006 → **94,94,94,2123** | 73,73,69,1669 → **73,73,86,1717** | 98,98,94,1950 → **98,98,98,2104** |
| `seed017@2400` | 250,250,150,4055 → **250,250,150,4410** | 189,189,95,2572 → **189,189,148,3389** | 261,261,131,3061 → **261,261,138,3437** |
| `Yelukhdidru@3000` | 497,497,164,3571 → **497,497,165,3888** | 327,327,100,1894 → **327,327,173,3985** | 431,431,126,2023 → **431,431,137,2327** |
| `seed008@500` | 4,4,4,41 → **unchanged** | 5,5,5,97 → **5,5,8,134** | 7,7,6,203 → **7,7,8,240** |

`seed000@500`, `seed011@500` and `seed008@500` do not move at all flag off, which is the
control: no spur of any of them reaches an estate. The flag-on building counts move a long way
(100 → 173 on `Yelukhdidru@3000` flat) and that is `LargestOf` going away, not the spur: a
flag-on block often holds a structure that cuts its land in two, and only the larger half used
to be built on.

## §7v.10 ⚠️ NOT ONE BASELINE FILE MOVED

`street-fingerprints.json`, `street-fingerprints-gradesep.json`, `street-geometry.json`,
`street-cost-baseline.json` and `street-relaxed-heights.json` are byte-identical to
`6c228797`. The first two, the fourth and the fifth record the stroke NETWORK, which nothing
here touches. `street-geometry.json` records the **road mesh**, which
`GenerateClusterStreetsOperator` builds from the section arrays and not from the quarters — the
same reason it did not move for WP-O1, re-checked rather than assumed.

**`ClusterStorage.DbVersion` is NOT bumped**, checked the same way: it persists `Stroke` and
`StreetPoint` only, and `ClusterDesc._triggerStreets` calls `_findQuarters()` on every start
whether the strokes came from the cache or from the generator. No player's `worldcache` needs
deleting.

## §7v.11 The mutations

Driven against `BlockGraph.cs` and `QuarterGenerator.cs`, restored with `cp` + `touch` so
MSBuild rebuilds (§15). Failures are against `SpurEstateTests` + `BlockGraphTests`.

| # | mutation | failures |
|---|---|---|
| 1 | the spur exclusion is not called at all | **21** |
| 2 | `SpurCorridorsOf` keeps only strokes with BOTH ends outside the core | **29** |
| 3 | `SpurCorridorsOf` returns every block edge | **27** |
| 4 | the spur exclusion runs BEFORE the inset | **20** |
| 5 | the corridor margin is 0 rather than the block's `SidewalkWidth` | **20** |
| 6 | only the first polygon gets a building (`LargestOf` in spirit) | **12** |
| 7 | every polygon is concatenated into one ring again | **17** |
| 8 | `ExcludeCarriageways` returns the flat path list, holes and all | ⚠️ **survived**, then **1** |
| 9 | `Reaching` yields every stroke it is given, AABB ignored | **2** |
| 10 | `ExcludeStructures` drops its `IsStructure` filter | **2** |
| 11 | the building's points are not reversed | **11** |

**NONE SURVIVES IN THE FINAL STATE, and the two that were expected to are both findings.**

⚠️ **8 survived the first round and it is a real hole rather than an equivalence.** Clipper's
flat path list and the `PolyTree`'s top-level contours are the same list exactly when the hole
count is zero — which is what `NoPieceOfBuildableLandHasAHoleInIt` asserts over both worlds,
so **no amount of real data can kill this mutation**. §7o's lesson in a new place: data you do
not have cannot catch anything. `AHoleIsNotAPieceOfBuildableLand` reaches the branch
deliberately — a road that stops short of the block on *both* sides leaves an island — and
asserts that one piece comes back and that it is the OUTER one, by its corners rather than by
its area.

⚠️ **9 was PREDICTED to be an equivalence and is not**, which is the other thing worth
recording. The AABB looks like a pure prefilter on a difference, so a stroke it lets through
that does not reach the estate should contribute an empty clip — but `ExcludeCarriageways`
returns the **same list** when there is nothing to subtract, and once a distant structure gets
past the filter that short-circuit stops firing and Clipper re-emits the subject contour.
Re-emitting is not the identity: the flag-on census moves. So the AABB is load bearing because
the identity is, not merely because it is 3.5× faster (207 s against 59 s over the same gates).

**10 is worth reading twice.** Dropping `ExcludeStructures`' kind filter now subtracts a
ConnectorBridge from every block it bounds, which is what that filter has always been for
(§14.4) — and WP-O2 makes the same stroke kind subtractable through the *other* rule when it
is a spur. `AConnectorBridgeLeadingNowhereIsASpur` asserts both on one stroke, so the two
rules are pinned against each other rather than each on its own fixture.

## §7v.12 Gates superseded, with their old text

- `BlockGraphTests.OnlyTheLargestPieceSurvivesAStructureThatCutsAnEstateInTwo` →
  `BothPiecesSurviveAStructureThatCutsAnEstateInTwo`. It asserted `Assert.Single(cut)` and
  that the survivor was the southern half, on the reasoning that *"the caller cannot cope
  with that: `_createBuildings` concatenates every polygon of the solution into one ring."*
  The premise is gone; the new gate keeps the old assertion about the southern half and adds
  the northern one, so it says what was recovered rather than that something changed.
- `BlockGraphTests.ASplitInsetIsResolvedToItsLargestPiece` and
  `AnUnsplitInsetIsTheVeryListItWas` — **deleted with `BlockGraph.LargestOf`**, their text
  recorded in the file where they stood. Discarding the smaller piece is exactly the thing
  that had to stop, so the expression is deleted rather than left unreferenced (§13.8).
- `BlockGraphTests.FlagOffCensus` and `FlagOnCensus` — the two tables in §7v.9, with the
  WP-O1 values recorded beside them.

Tests: `tests/JoyceCode.Tests/engine/streets/SpurEstateTests.cs` (21 new, against four
gate cases retired: **1780 xUnit** against 1763, TALE 200/200).

## §7v.13 Found and NOT fixed

- ⚠️ **`BuildingFooting.BaseHeightOf` is block-wide** and its stated justification is now
  false on 13 / 793 blocks (§7v.8). **WP-O3.**
- ⚠️ **The 13 flag-off corner slivers** (§7v.3): an estate overlapping a street its own block
  runs along by up to 13.4 m². §7t counted 10 of them before WP-O1 and nobody has looked at
  where they come from.
- ⚠️ **The three self-touching outlines** (§7v.6): a Clipper pinch at the decimetre, two of
  the three with no spur involved.
- **A block that holds no spur of its own loses land to one on 121 blocks flag off and 10 flag
  on**, a median 1.0 m² off a corner where a neighbour's corridor pokes past their shared
  junction — which is correct, since that ground is road — with **one unexplained flag-off
  outlier at 1180 m²**.
- **522 flag-on blocks have no buildable land at all** after their structures are subtracted,
  against 9 flag off. Nothing looks at what a block with no estate should be.
- Everything in §7u.11 that WP-O2 does not reach: the block corner across a skipped arm and
  the kerb leaving the carriageway there, the outer face rule's silence about a nested
  component, and §7t.7's unanswered question about the original sighting.

---

# §7w — WP-O3: a building is founded on its own piece of ground (2026-09-07, FIXED)

Ledger item (o), repair **(b)**, last of three work packages. WP-O1 (§7u) peeled the block
graph to its 2-core, WP-O2 (§7v) subtracted the dead-end spur from the estate and gave every
remaining polygon its own building — and left `BuildingFooting` founding all of them on the
**block's** lowest corner, which is the bound the class was written round when a block
carried one estate and at most one building. WP-O3 makes the bound belong to the piece.

**The owner's design decision is untouched**: floors are planar, shopfronts align per storey,
and a footprint-following base was offered in ledger item (a) and rejected. This work package
changes *which* single scalar a planar floor sits at, and nothing else.

## §7w.1 ⚠️ THE BRIEF'S OWN FIX IS NOT A BOUND, AND THAT IS THE FINDING

The brief asked for the bound to be re-established for a piece whose boundary is no longer
all block corners: *"WP-O2's subtraction introduces boundary vertices that are not block
corners… their heights come from somewhere. Say where, and prove or measure the bound holds.
If it does not, that is the finding and it decides the shape of the fix."*

**It does not hold, and the reason is not the subtraction at all.** Ledger item (a)'s
argument is that every vertex of the block floor's cap carries a corner height or a blend of
two of one edge's pair, so a piecewise linear surface over them cannot leave the block's
corner range. That is a statement about the **whole block** and it says nothing whatever
about a sub-region of it: the cap's INTERIOR is one tessellation of the ring left inside the
pavement rim, and the tessellator is free to run a triangle clean across the block, so the
height of a corner the piece never comes near appears underneath it.

Measured, taking the lowest of a piece's own boundary heights — `BuildingFooting.GroundAt`
at each footprint corner, which is exactly the rule the brief describes:

| the cheap per-piece rule | flag off | flag on |
|---|---|---|
| footprint corners it leaves in the air, of 192 676 / 149 556 | **5402** | **4842** |
| worst float, over the seventy shipped cities | **1.58 m** | **5.61 m** |
| buildings it floats on the four pinned baselines | 0 / 2 / 28 / **45** | — |
| worst float on the pinned baselines (`Yelukhdidru@3000`) | **9.77 m** | — |

A 9.77 m float is the reported sighting of ledger item (a) put back. So the rule had to
change shape: **the answer is read off the surface**, not modelled from the corners.

## §7w.2 What was built

- **`engine.streets.generation.BlockFloor`** — a block's floor as the cap it is DRAWN as,
  in GROUND terms, cached on the `Quarter` beside its pad. `TryBoundsOver(polygon)` answers
  the EXACT lowest and highest the floor gets over a plan polygon, by the standard
  enumeration for a function that is affine on each triangle: at the polygon's own corners,
  at the cap's corners inside the polygon, and where the two boundaries cross.
- **`builtin.tools.ExtrudePoly.BuildCap`** — the ceiling-cap construction hoisted out of
  `BuildGeom` into a static, so that `BlockFloor` asks for the cap through the very call the
  block floor is emitted through. A second derivation of *"the rim is a quad per edge and
  the interior is what is left"* would agree with the drawn floor until one of the two was
  edited, which is §7r's and §7s's shape exactly.
- **`BuildingFooting`** — `MinGroundOf`, `MaxGroundOf`, `BaseHeightOf`, `HeightOf`,
  `StoreyAt` and `StoreyGroundAt` all take the `Building` now. **The block-wide overloads of
  `BaseHeightOf`, `HeightOf`, `StoreyAt` and `StoreyGroundAt` are deleted**, so a call site
  that has only a `Quarter` does not compile — §7f's `FindStartPose` rule. `MinGroundOf(q)`
  and `MaxGroundOf(q)` survive as the block's corner range, which is the fallback and the
  sanity bound.
- Call sites: `GenerateHousesOperator` (base, height, shopfront), `GenerateShopsOperator`
  (the POI's storey, which needed the chosen building carried out of the loop that picked
  it), `SpatialModel` (the TALE shop door).
- **The per-building range is cached on the `Building`**, the way the cap is cached on the
  `Quarter`: the exact range of a piecewise linear surface over a polygon is not free, the
  footprint and the block's height source are both fixed once the block is traced, and the
  base, the height and each shopfront's storey all ask for it. Measured, without it the
  whole-world gates take over two minutes instead of 42 s.

⚠️ **THE SURFACE IS IN GROUND TERMS AND THAT IS LOAD BEARING.** The drawn cap is this
surface plus `ClusterStreetHeight` plus `QuarterSidewalkOffset`, vertex for vertex — asserted
as such over three grounds — and it is built that way round rather than by subtracting the
two constants from the drawn cap, because the storey index is a difference of two GROUND
heights with no constant in it, which is what makes it exactly zero on a flat city, and
because `(g + 2) − 2` is not `g` in single precision. The tessellation is decided by the plan
and the plane only, so a constant height offset cannot change which triangles come out; that
is what makes the relationship an equality rather than an approximation.

⚠️ **AND THE BLEND IS WRITTEN AS AN OFFSET FROM ONE CORNER**, `c + l₁(a−c) + l₂(b−c)`, not as
`l₁a + l₂b + l₃c`. The three weights add to one only to within a rounding error, so the
weighted sum over a LEVEL triangle comes back a unit in the last place away from the level it
is at — and `StoreyAt`'s `rise > 0f` then makes every shop in the flat city one storey up.
The mutation that writes it the other way fails 5.

## §7w.3 The headline: what the block-wide bound cost, and what is left of it

Over the seventy shipped cities on the shipped terrain, per building, the **over-sink** — how
far the floor's own minimum over that footprint stands above the block's lowest corner, i.e.
exactly what the block-wide bound sank it by and exactly what this removes:

| over-sink, all buildings | flag off (27 403) | flag on (26 054) |
|---|---|---|
| p05 / p50 / p90 / p95 | 0.045 / **0.445** / 1.302 / 1.692 m | 0.028 / **0.256** / 0.897 / 1.375 m |
| worst | **15.20 m** | **33.09 m** |
| below the block's lowest corner | 0 | 0 |

and per block that carries more than one building, the worst of its buildings — which is
§7t.10.7's *"extra burial imposed on the higher piece"* seen through the pieces WP-O2
actually builds rather than through a nearest-corner reconstruction:

| the higher piece of a split block | flag off | flag on |
|---|---|---|
| blocks with more than one building | **13** | **793** |
| p05 / p50 / p95 / worst | 0.70 / **5.84** / 15.20 / 15.20 m | 0.65 / **5.00** / 15.66 / 33.09 m |
| over 0.5 m / 2 m / 5 m | 13 / 10 / **8** | 775 / 602 / **397** |
| **after** | **0.000 m** | **0.000 m** |

⚠️ **§7t.10.7 PREDICTED 7.46 / 6.21 m AT THE MEDIAN AND 21.2 / 28.1 m AT THE WORST, and the
production pieces give 5.84 / 5.00 and 15.2 / 33.1.** The medians come in about 20 % lower
because §7t.10.7 assigned each block corner to the piece it was nearest to, while a piece's
real floor minimum is on its own boundary and generally above its nearest corner. The
flag-on **worst** comes in *higher* than predicted, 33.1 m against 28.1 — a split block whose
two halves are 33 m apart in ground height, which the reconstruction did not have.

⚠️ **AND THE STANDARD THE CLASS COMMENT SET IS ONLY HALF MET BY THE WORLD.** Ledger item (a)
recorded *"0.19–0.61 m at the median, 3.74 m at the worst building of the four cities"*. The
median lands inside that band — 0.256 / 0.445 m — but the worst over seventy cities is
**15.2 / 33.1 m**, four to nine times the four-city worst. The old comment's median was a
fair description of the world and its worst was not, which is what the coverage buys.

**Afterwards the over-sink is zero by construction**, because the base IS the minimum. That
is not a tolerance being met, it is the quantity ceasing to exist.

## §7w.4 The guarantee, over the whole shipped world

**No corner of any building's footprint stands above the floor under it**: 0 of 192 676 flag
off and 0 of 149 556 flag on, worst float exactly 0.000 m, over seventy cities. Every block
of both worlds has a floor to be founded on — 40 891 and 37 609 caps built, **0 fallbacks**.

On the four pinned baselines the same guarantee is asserted against `DrawnBlockFloor`, which
reads the cap back out of the mesh `ExtrudePoly.BuildGeom` emits and picks it out by vertex
position — a different call from the one production uses — and it is asserted as an
**IDENTITY**: `BaseHeightOf` equals that independent enumeration's minimum, and
`HeightOf(…, 0)` equals its spread. A tolerance would be satisfied by anything that answers
low; the block-wide bound would satisfy a distribution on most blocks.

## §7w.5 ⚠️ THE THING THAT MOVED THAT NOBODY ASKED ABOUT: a shop's storey

`StoreyGroundAt` snaps a shopfront to whole storeys **above a reference**, and until WP-O2
"the block's lowest corner" and "the building's own floor" were the same sentence. They are
not any more, and the difference is the over-sink above.

Reverting the storey reference to the block-wide minimum **passes every other gate in this
work package**, because both references are below the pavement in front of the shop and both
keep the shop within one storey OF THE PAVEMENT — which is what the reachability gates ask.
What it breaks is the alignment to the building: a shop window at an arbitrary height inside
its own second storey, by a median 0.26–0.45 m and up to 33 m. The mutation survived its
first round and named the gate: **a shop's sill is a whole number of storeys above its own
building's base**, 0 of **572 404 / 527 807** shopfronts off the grid.

## §7w.6 ⚠️ ONE TERM OF THE MINIMUM CANNOT BE KILLED BY ANY AMOUNT OF REAL DATA

The exact minimum of a piecewise linear surface over a region needs three kinds of candidate,
and the middle one — the **cap's own corners inside the region** — decides nothing the game
builds. Deleting it passes every gate over seventy cities.

⚠️ **AND THE OBVIOUS EXPLANATION IS WRONG, WHICH IS WHY THIS IS A COUNT AND NOT A ZERO.**
*"A cap has no vertex inside a footprint"* sounds right — every cap vertex is on the block's
outline or on the pavement's inner edge, and a footprint is that outline inset by exactly the
width the inner edge stands at, so the two coincide rather than nest. It is not true:
**164 924 cap corners are inside a footprint flag off and 114 207 flag on**. They are inside
because they are **on** the footprint's boundary and Clipper works in whole decimetres, so
which side they land on is a rounding decision.

⚠️ **NOR IS *"it is never the minimum"* TRUE**: **432 of them ARE the minimum flag off and
414 flag on**. What holds is one step weaker again, and it is the one that matters — such a
vertex lies **on** the footprint's boundary, so a crossing of the two boundaries answers with
the same height at the same place, and dropping the term changes no answer anywhere. Two
guesses at the reason, both refuted by a count, before the third one held.

Kept, and driven directly: `OnlyTheCapsOwnCornersCanAnswerForAPolygon` hands `TryBoundsOver`
the block's own bounding box grown by a metre, which has no other candidate in it — none of
its corners is on the cap and no cap edge crosses its boundary — and asserts the answer is
the block's corner range exactly. §7o's *"data you do not have cannot catch anything"*, met
with a fixture rather than a deletion (§13.8's decision goes the other way only for code that
is both unreachable and ineffective).

## §7w.7 What each city does

**THE FLAT CITY DOES NOT MOVE AT ALL**, and it cannot: every vertex of a flat block's cap is
at the cluster's own average height and the blend of equal heights is that height exactly, so
`MinGroundOf` and `MaxGroundOf` answer `AverageHeight` whatever polygon they are given.
Asserted as equality on the four baselines — the base is `AverageHeight + ClusterStreetHeight
+ QuarterSidewalkOffset` exactly, `HeightOf` is the design height exactly, the storey index
is exactly 0, and the shopfront quad, the shop POI and the TALE door land on the floats they
land on today.

The terrain city moves every building that stands on a block whose floor is not level under
it, which is nearly all of them: the base rises by the over-sink of §7w.3 — median 0.26–0.45 m,
up to 33 m — and the roof rises with it, since `HeightOf` now adds the floor's spread over the
footprint rather than the block's whole corner spread.

## §7w.8 ⚠️ NOT ONE BASELINE FILE MOVED, and `ClusterStorage.DbVersion` is NOT bumped

`street-fingerprints.json`, `street-fingerprints-gradesep.json`, `street-geometry.json`,
`street-cost-baseline.json` and `street-relaxed-heights.json` are byte-identical to
`36f4acd1`. The first two, the fourth and the fifth record the stroke NETWORK, which nothing
here touches. `street-geometry.json` records the **road mesh**, which
`GenerateClusterStreetsOperator` builds from the section arrays; the block floor is a
different operator and is not recorded anywhere, and in any case no vertex of it moves — this
work package reads the cap, it does not change it.

`ClusterStorage.DbVersion` stays 1040: it persists `Stroke` and `StreetPoint` only, and
`ClusterDesc._triggerStreets` calls `_findQuarters()` on every start whether the strokes came
from the cache or from the generator. No player's `worldcache` needs deleting.

## §7w.9 The mutations

Fourteen, driven against the production expressions, restored with `cp` + `touch` so MSBuild
rebuilds (§15). Failures are against `BuildingFootingTests` + `BuildingFootingWorldTests`.

| # | mutation | failures |
|---|---|---|
| 1 | the floor is never consulted — the block range answers always (WP-O2's rule back) | **8** |
| 2 | `TryBoundsOver` skips the crossings of the two boundaries | **11** |
| 3 | `TryBoundsOver` skips the cap's own corners inside the polygon | ⚠️ **survived**, then **4** |
| 4 | `TryBoundsOver` skips the polygon's own corners | **23** |
| 5 | the barycentric blend is a weighted sum of three heights again | **5** |
| 6 | the cap is built with no pavement inset | **25** |
| 7 | `HeightOf` adds the BLOCK's corner spread again | **4** |
| 8 | the storey index is measured from the block's lowest corner again | ⚠️ **survived**, then **2** |
| 9 | the shops operator names the block's first building, not the shopfront's own | **1** (the scan) |
| 10 | the ground outline takes the block's PAD, not each corner's own junction | **32** |
| 11 | a crossing anywhere on the footprint edge's infinite line | **8** |
| 12 | the first triangle whose BOX contains the point answers | **24** |
| 13 | `ExtrudePoly.BuildCap` emits no rim at all | **17** |
| 14 | the per-building footing cache is never read | ⚠️ **survives** |

**ONE SURVIVOR OF FOURTEEN, AND IT IS PROVABLY EQUIVALENT.** 14 makes `_boundsOf` recompute
the range every time instead of reading what it stored on the `Building`, and the two are the
same expression over the same immutable footprint and the same immutable height source — no
output can differ, and no test can be written that would tell them apart. It is a performance
measure and it is a real one: without it `StoreyGroundAt` runs the exact enumeration twice per
shopfront, and the whole-world gates go from 42 s to over two minutes.

**The two that survived their first round are both findings** — 3 is §7w.6 and 8 is §7w.5.

**9 is worth naming as well**: it is killed by a **source scan only**, because
`GenerateShopsOperator` lives in `nogameCode`, which the test assembly does not reference; and
the scan names the **variable** rather than the call, since a call whose argument is the wrong
building compiles and passes everything (§7m's *"a driver is a call, not a mention"*, one turn
further on — a call is not the right ARGUMENT either).

## §7w.10 Gates superseded, with their old text

- `BuildingFootingTests.TheBaseIsTheLowestPavementOnTheBlock` →
  `TheBaseIsTheLowestPavementOverTheFootprint`. It asserted
  `Assert.Equal(lo + ClusterStreetHeight + QuarterSidewalkOffset, BaseHeightOf(q), 3)` over
  the block's corner range. The block's corner range survives as a bound and as the fallback,
  both asserted; the identity is now against the drawn surface, which is strictly stronger.
- `BuildingFootingTests.TheBaseIsUnderTheFloorAcrossTheWholeFootprint` — the **sampling**
  changed and the assertion did not. It walked each footprint corner toward the footprint's
  centre in eighths, `Vector3.Lerp(pts[i], centre, k / 8f)`; a footprint is a block outline
  inset by a pavement width and is very often not convex, so that segment leaves the
  footprint. That did not matter while the bound was the whole block's and is a false failure
  the moment it belongs to the piece. Samples are filtered to the footprint's interior now,
  and a grid is added to the spokes.
- `BuildingFootingTests.ABlockCarriesOneEstateAndThatEstateMayCarrySeveral` keeps its counts;
  its ⚠️ note that the coupling is WP-O3's is now answered rather than pending.
- `JoyceCode.Tests.engine.streets.BlockFloor` → `DrawnBlockFloor`, renamed rather than folded
  into the production class: it reads the whole emitted mesh and picks the cap out of it by
  position, so it is an independent reading of what is drawn, and every identity in §7w.4 is
  against it.

Tests: `tests/JoyceCode.Tests/engine/streets/BuildingFootingWorldTests.cs` (10 new) and
`BuildingFootingTests.cs` (14 new against two gate cases reshaped): **1804 xUnit** against
1780, TALE 200/200.

## §7w.11 Found and NOT fixed

- ⚠️ **The block floor's interior is a tessellation artefact and it is metres deep.** The
  finding in §7w.1 is not only about the bound. The gap it measures — between the lowest
  height anywhere on a footprint's own boundary and the lowest the floor actually gets over
  that footprint — is **9.77 m at the worst building of `Yelukhdidru@3000`** and 1.58 / 5.61 m
  at the worst of the seventy shipped cities. That gap is the interior tessellation: LibTess
  ran a triangle across the block and carried a distant corner's height under the middle of
  the piece. §7c confined the cross-fall to the block's interior on purpose and this is what
  the interior looks like from underneath. Nothing here changes it — the footing follows the
  floor, which is correct — but the floor itself is worth a round.
- **The over-sink's worst case is 33 m** (§7w.3), i.e. one flag-on block whose two buildings
  stand 33 m apart in ground height. Nothing looks at whether a block that steep should carry
  two buildings at all.
- Everything in §7v.13 that WP-O3 does not reach: the 13 flag-off corner slivers, the three
  self-touching outlines, the 121 / 10 blocks losing land to a neighbour's corridor with its
  1180 m² outlier, the **522 flag-on blocks with no buildable land at all**, and §7u.5's block
  corner across a skipped arm.
- §7t.7's unanswered question about the original sighting: the class is established and the
  instance never was.

---

# §7x — The blocks with no buildable land, measured: they are traffic islands (2026-09-08, MEASUREMENT ONLY)

Ledger item (o)'s last open number. WP-O2 (§7v.13) recorded it as one line under *found and
not fixed*:

> **522 flag-on blocks have no buildable land at all** after their structures are subtracted,
> against 9 flag off. Nothing looks at what a block with no estate should be.

Its whole basis was one cell of §7v.4's table. Nobody had looked at what those blocks are.
This section is what they turned out to be.

**⚠️ NOT ONE BYTE UNDER `JoyceCode/` CHANGED.** No baseline moved, `ClusterStorage.DbVersion`
is untouched, and the one repair this turned up is a design decision left to the owner exactly
as §7t.5 was.

## §7x.1 ⚠️ THE ANSWER FIRST: THIS IS CORRECT BEHAVIOUR AND THE NUMBER IS MERELY SURPRISING

A block with no buildable land is **a block that is entirely pavement**, and the equivalence
is exact rather than approximate. Over all 40 891 + 37 609 blocks of both worlds, in **both
directions with 0 exceptions**:

> the buildable land is empty **exactly when** the block's own half-width — the widest uniform
> inset its outline survives — is less than the `Quarter.SidewalkWidth` the estate is inset by.

That is the definition of *every square metre of this block is inside the pavement strip*.
They are small triangles wedged between three roads: a median **68 m² flag on** against a
block median of 7692 m², narrowest width a median **7.0 m** where the pavement asks for 12,
minimum interior angle 40–59°, 517 of 522 with exactly three corners. The largest is a
**1136 m² ribbon 11 m wide and 100 m long** between two parallel arterials, which is a
boulevard median.

A traffic island is what that is, and a paved traffic island with no building is what the
generator makes of it. **There is nothing to fix here.**

Note that this is not the same statement as *"this block has no building"*, which is ordinary
and common: `_designBuilding` refuses **30 %** of all blocks outright on a random draw, so
13 492 flag off and 11 871 flag on carry no building while having perfectly good land. The
531 are 0.02 % and 1.39 % of blocks, and a rounding error of the building-less population.

## §7x.2 ⚠️ THE OBVIOUS READING IS WRONG IN BOTH OF ITS HALVES

**(1) "after their structures are subtracted" is not what happens.** Asked four ways of every
block, through `QuarterGenerator.BuildableLandOf` itself each time — with an empty stroke list
standing in for the step being left out, which is exactly the state a city with no structure
in it is already in, so the same code runs:

| | flag off | flag on |
|---|---|---|
| blocks with no buildable land | **9** | **522** |
| …empty after the **pavement inset alone**, nothing subtracted | **9** | **522** |
| …emptied by a **structure** carriageway coming out | **0** | **0** |
| …emptied by a **spur** corridor coming out | **0** | **0** |
| blocks the inset leaves standing that the **production** expression empties | **0** | **0** |

The last row is the one that closes it: there is no block anywhere whose land survives the
inset and is then taken away. Every one of the 531 is gone before either subtraction is
reached, and neither subtraction empties a single block in either world.

**(2) Ledger item (o) did not make them, and this was measured rather than reasoned about.**
`6c228797^` — the tree before WP-O1 — was restored into a worktree and the same seventy cities
built there. That tree tagged **exactly 9 and exactly 522** blocks `estateTooSmall`; every one
of today's 531 has a **byte-identical outline** in it; every one of its 531 is still present
today with an identical outline; and **not one of them carried a building there either**, nor
did any pre-(o) building stand on that ground. (Context: 36 108 / 33 158 of the two trees'
rings are byte-identical, so these sit inside the part of the world (o) never touched.)

So there is no regression: WP-O1/O2/O3 neither created these blocks nor took a building off
one. From a *player's* point of view the 522 arrived on 2026-09-06 with **WP-B6**, when
`joyce.EnableGradeSeparation` became the default — and that is the next paragraph.

## §7x.3 ⚠️ 9 → 522 IS THE HEAVY-FIRST CITY'S ROADS, NOT ITS STRUCTURES

The street graph's own face — the polygon through the junctions themselves rather than through
the section points — is **never small**: the smallest of the 531 is **471 m² flag off and
486 m² flag on**, median 617 / 915 m². And on **all 531** that face is wide enough to carry the
pavement. What eats the block is the strip between the centre line and the kerb.

The arithmetic is one line and it holds to a few centimetres:

> outline half-width  =  face half-width  −  street width / 2

| | flag off | flag on |
|---|---|---|
| face half-width − outline half-width, p50 | **4.98 m** | **9.43 m** |
| half the mean street width at the same blocks, p50 | 4.99 m | 9.46 m |
| mean street width, whole world, p50 | **9.85 m** | **18.82 m** |
| minimum stroke weight at the empty blocks, p50 | 0.20 | 1.17 |

That is §13's finding followed through to what stands on the network for the first time: **a
heavy-first city has no alleys in it** (`Yelukhdidru@3000` flag off is 1875 strokes with 1308
at exactly weight 0.200; flag on the minimum weight anywhere is 0.786), so every street in it
is an arterial and every block outline is the graph face inset by twice as much.

**⚠️ THE CONTROL, so that this does not rest on the correlation.** Ten of the seventy cities
get **no structure at all** with the flag on. Those same ten cities go from **0 empty blocks of
441 flag off to 4 of 355 flag on** — 0.00 % to 1.13 % — against 1.39 % in the sixty cities that
do get structures. Whatever is doing this does not need a structure to do it. Separately, **515
of the 522 have no structure whose footprint even reaches them**, and the seven that do are not
emptied by it.

## §7x.4 What they are, in numbers

| | flag off | flag on |
|---|---|---|
| blocks | 40 891 | 37 609 |
| with no buildable land | **9** (0.02 %) | **522** (1.39 %) |
| corners: 3 / 4 | 9 / 0 | 517 / 5 |
| outline area, p50 (min … max) | **162 m²** (80 … 206) | **68 m²** (0.00 … 1136) |
| perimeter, p50 | 58 m | 39 m |
| narrowest width, p50 | 11.2 m | 7.0 m |
| `SidewalkWidth`: 2 / 4 / 6 m | 0 / 0 / 9 | 13 / 152 / 357 |
| downtownness, p50 (world 0.60) | 0.80 | 0.80 |
| minimum interior angle, p50 (min) | 53.3° (41.4°) | 46.0° (40.0°) |
| distance from city centre / half-size, p50 (world 0.71 / 0.72) | 0.45 | 0.52 |
| cities affected, of 70 | 8 | **59** |
| most in one city | 2 | 18 |
| `SidewalkWidth` − half-width, p50 | 0.42 m | 1.50 m |
| …within 1 m of surviving | 6 of 9 | 170 of 522 |

They sit **nearer the middle of their city than the average block**, which follows: a 6 m
pavement only exists above downtownness 0.7, and the heaviest roads are downtown too.

The smallest of them all is worth naming — `cluster-clusters-mydear-726`, a triangle whose
**perimeter is 2.3 cm**: three carriageways whose mitre corners have collapsed onto one point,
i.e. a 501 m² graph face that is **100.00 % road**. That is not a defect either; it is the
correct answer to *there is no ground here that is not carriageway*.

## §7x.5 Nothing could stand there even if the pavement gave way

The most generous repair that keeps the block's shape is to inset by whatever the block can
take rather than by the pavement width. Measured at nine tenths of the widest inset the
outline survives — an upper bound on every such rule:

| | flag off | flag on |
|---|---|---|
| land recovered, p50 (max) | **1.56 m²** (2.2) | **0.75 m²** (104) |
| under 20 m² | 9 of 9 | 519 of 522 |
| `minHouseSide` ≤ 2 m, i.e. capped to **one storey** | 7 of 9 | **516 of 522** |

The whole recoverable stock is a one-storey shed on a square metre. **The refusal is not
throwing anything away**, and no threshold anywhere recovers anything worth having. That is
what makes this correct behaviour rather than a defect, and it is why option (b) below is
strictly worse than doing nothing.

## §7x.6 Two expressions already agree, and one of them has been writing it down all along

**`_createBuildings` tags every one of them `estateTooSmall`** and has done since the file was
written. The tag is *exactly* this set — **0 disagreements in either direction over 78 500
blocks** — so "which blocks have no buildable land" was answerable from the debug map the whole
time and nothing has ever read it. (Its sibling `estateWithoutPoints`, the null return for an
outline with no points, fires on nothing.)

**`SidewalkRing.InsetOf` refuses all 531 too.** That is §7c's pavement rim, a rule written for
a completely different purpose — *are these edges long enough to carry both of their corner
ramps* — and it says the same thing about the same blocks. So such a block is drawn as one
plain fan at pavement height across its whole area, which is the picture the geometry asks for,
arrived at independently. The control is that the refusal is not universal: over 90 % of the
blocks that do have land get their rim.

⚠️ **Which of `InsetOf`'s guards does it was found by mutation and not by reading**: it has
two, the corner-ramp length test and `_isUsable`'s self-intersection scan, and **either alone
is sufficient on this class** — deleting one passes, deleting the other passes, deleting both
fails. `_isUsable`'s own comment predicted it: *"the interior ring crosses itself … this is
what happens once a block is narrower than twice its pavement."*

## §7x.7 What a player sees, and what else keys off an estate

The block still has a quarter, an estate and a floor. The floor is the block outline extruded
up by `MetaGen.QuarterSidewalkOffset`, so its top face is pavement — the whole 68 m² of it.
**It reads as a small paved triangle with nothing on it**, which is what it should read as.

Searched, and what each consumer does with a building-less estate:

- `GenerateShopsOperator`, `SpatialModel.ExtractFrom` — both walk estates to buildings, so no
  building means no shopfront, no shop, no TALE home or shop location. Correct.
- `Placer`, `GenerateNavMapOperator` — neither reads an estate or a building at all: the
  first draws a quarter and a delimiter, the second walks junctions and section points. An
  island is an ordinary quarter to both, which is right — it has a pavement to stand on.
- ⚠️ `GenerateTreesOperator` — plants on **30 %** of building-less estates, at
  `areaPerTree = 1.6 m²` over the **whole block outline**, capped at 80. A 68 m² island would
  get about forty-three trees. That density is what *every* building-less block gets and is not
  specific to these; what is specific is that here every one of those trees stands on pavement.
- `GeneratePolytopeOperator` — picks one building-less estate per fragment for a polytope.
  These are candidates like any other.
- ⚠️ `PlayerStart.PoseIn` — a new game starts on **the first estate of the start city that
  carries no building**, and one of these carries none by construction, so it is a candidate
  and its centre is a point on a traffic island between three arterials.
  **`cluster-clusters-mydear-0` has none of them in either flag state** (42 and 28 blocks, 0
  and 0), so the branch cannot be reached there today. Nothing protects against it, which is
  why the number is pinned.

## §7x.8 ⚠️ THE ONE THING THAT IS WRONG IS ON THE OTHER SIDE OF THE SAME CLIFF

The rule refuses a block with 0 m² of buildable land and accepts one with **0.005 m²**.

| blocks whose smallest building has a footprint | flag off | flag on |
|---|---|---|
| under **1 m²** | **4** | **53** |
| under 4 m² | 8 | 126 |
| under 10 m² | 16 | 194 |
| under 25 m² | 26 | 344 |
| under 50 m² | 50 | 499 |
| under 100 m² | 91 | 733 |
| smallest anywhere | 0.030 m² | **0.005 m²** |

Fifty square centimetres, three metres tall. They stand on **exactly the same population** as
the 531 — tiny triangles of a median 124 m² whose half-width is barely over their pavement
width, 122 of 126 with three corners. `_designBuilding`'s `minHouseSide <= 2.0f` catches them
for **height** — every building in the world whose shortest side is 2 m or less is exactly one
storey, 1445 and 814 of them — and nothing catches them for **existence**; `_addShops` gives
them no shopfront only because no side of one reaches its 5 m minimum.

**So the interesting number in this investigation is not the 522 — those are right — it is the
53 on the other side of a boundary that nobody chose.** Whether a block should need a minimum
area to be built on at all is a design decision and is left to the owner.

## §7x.9 The repair options, costed and NOT built

**(a) Do nothing.** These blocks are correct: entirely pavement, nothing to build on, already
recorded by the generator, already drawn as a plain paved fan by a rule that agrees. Costs
nothing. Leaves §7x.8's matchboxes.

**(b) Relax the pavement inset on a narrow block** — inset by `min(SidewalkWidth, k ×
half-width)` so that something always survives. **Strictly worse than (a)**, and §7x.5 is the
measurement that says so: it recovers a median 0.75 m² and puts a one-storey shed on 516 of
522 traffic islands. It would also break the one thing `Quarter.SidewalkWidth`'s own comment
exists to protect — the block floor insets its cap by the *same* number so that the pavement
and the building wall meet — so the floor's rim would have to learn the same relaxation or the
two would stop meeting all the way round every such block. Not recommended.

**(c) Refuse a block below a minimum buildable area**, which is §7x.8's half rather than this
one. It removes the 4 / 53 sub-1 m² buildings, or 8 / 126 at 4 m², or 50 / 499 at 50 m² — the
threshold is the decision. ⚠️ **It would be the first threshold constant this rule carries**:
§7t.10 and §7v were built specifically so that notch-or-split needed none, and this adds one
that nothing derives. What moves: no baseline file records a block or a building, so
`street-fingerprints.json`, `street-fingerprints-gradesep.json`, `street-geometry.json`,
`street-cost-baseline.json` and `street-relaxed-heights.json` all stand; what moves is
`BlockGraphTests.FlagOffCensus` / `FlagOnCensus`, `SpurEstateTests`'
`NoBuildingStandsOnASpurOrAStructure` and `EveryBuildingIsOnePieceOfItsBlocksBuildableLand`,
`BuildingFootingWorldTests`' totals and §7x.8's own table. `ClusterStorage.DbVersion` would
not need bumping.

**(d) Put something there deliberately** — a plaza, planting, a monument. That is content
rather than a repair: the estate exists, and `GeneratePolytopeOperator` and
`GenerateTreesOperator` already reach it. The one thing that would help is a name: nothing in
`Quarter.QuarterAttributes` says *this block is an island*, so a consumer cannot tell one from
an ordinary block that merely lost its 30 % building draw.

## §7x.10 The mutations

Driven against `QuarterGenerator.cs`, `BlockGraph.cs`, `SidewalkRing.cs` and `Quarter.cs`,
restored with `cp` + `touch` so MSBuild rebuilds (§15). Failures are against `EmptyBlockTests`
(18 cases).

| # | mutation | failures |
|---|---|---|
| 1 | the estate is not inset at all | **13** |
| 2 | the inset is a constant 2 m rather than the block's own pavement | **13** |
| 3 | the generator stops recording `estateTooSmall` | **2** |
| 4 | `SidewalkRing.InsetOf` drops its corner-ramp length refusal | ⚠️ **survived** |
| 4b | `SidewalkRing.InsetOf` drops its `_isUsable` check | ⚠️ **survived** |
| 4c | it drops both of them | **2** |
| 5 | `Reaching` ignores its AABB | **3** |
| 6 | the one-storey cap stops looking at `minHouseSide` | **2** |
| 7 | `ExcludeCarriageways` subtracts nothing | **2** |
| 8 | every pavement is 2 m wide | **13** |
| 9 | the peel takes only the truly isolated junctions | **10** |

⚠️ **THE TWO SURVIVORS ARE ONE FINDING AND 4c IS ITS PROOF**: `InsetOf` has two guards that
both refuse this class, so neither is load bearing here on its own and deleting both is what
fails. That is §7x.6's second paragraph, and it was found by mutation rather than by reading
the function.

**Two others survived their FIRST round and each named something.**

- **6** was first gated as *"a building under 4 m² is never taller than 6 m"*, and passed:
  removing `minHouseSide <= 2.0f` drops such a building into the very next branch of the same
  chain, `minHouseSide <= 5.0f`, which caps at **two** storeys — so a 6 m bound cannot tell the
  two rules apart. The gate is the implication now (*shortest side ≤ 2 m ⟹ exactly one
  storey*), which is the rule rather than a consequence of it.
- **7** was predicted to survive this file altogether, since every one of these blocks is empty
  before any subtraction runs. It does not: removing the subtraction changes which polygons a
  block's land comes back as, so the world's smallest building moves and §7x.8's census fails
  on both flags. The counterfactual columns really are inert here; the building census is not.

One more is worth recording because it is what a reader would expect to be load bearing and is
not: **5**, `Reaching` without its AABB, fails on three cases rather than on the counterfactual
columns — the structure-reaching count in §7x.3 and the building census — and takes 3 m 16 s
instead of 50 s, which is §7v.11's own note about that prefilter seen again.

Tests: `tests/JoyceCode.Tests/engine/streets/EmptyBlockTests.cs` (18 new, no gate retired
because nothing here changes behaviour): **1830 xUnit** against 1812, TALE 200/200.

## §7x.11 Found and NOT fixed

- ⚠️ **§7x.8's matchboxes**: 4 / 53 blocks carrying a building under one square metre, the
  smallest 0.005 m², on the same tiny triangles. The design decision is the owner's.
- **`GenerateTreesOperator` plants over the block OUTLINE**, not over the buildable land, at
  1.6 m² per tree — so a building-less block gets its trees on the pavement, and one of these
  islands would get about forty-three of them on 68 m². True of every building-less block; the
  islands are only where it is unambiguous.
- **Nothing names an island.** `Quarter.QuarterAttributes` has `Building` and `Forest` and no
  way to say *this block is entirely pavement*, so §7x.7's consumers cannot distinguish one
  from a block that merely lost its 30 % draw. `estateTooSmall` is a debug string.
- **`PlayerStart.PoseIn` is unguarded** against starting a new game on one; today's start city
  has none.
- ⚠️ **A PRE-EXISTING FLAKE IN THE SUITE, found on the way and confirmed on the CLEAN tree.**
  `DBStorageCollectionTests.AnUnreadableCollectionSaysWhatItIsThrowingAway` failed once in a
  full run of `7755a7b1` with nothing of this round applied, and passes in isolation and on
  re-run. It asserts on captured log output, so it is WP-B5's own `LogCapture` finding in
  another file: `Logger.SetLogTarget` is a process global and xUnit runs collections in
  parallel. Not this round's, not fixed, and named here because it will fail somebody's gate
  run and look like their change.
- **NOT ONE BASELINE FILE MOVED and `ClusterStorage.DbVersion` is NOT bumped**, which is
  trivially true here — nothing under `JoyceCode/` was touched — and is checked rather than
  asserted: all five are byte-identical to `7755a7b1`.
- Everything in §7w.11 that this does not reach.

---

# §7y — A piece of land under ten square metres carries no building (2026-09-08, FIXED)

§7x measured a cliff nobody had chosen: `QuarterGenerator._createBuildings` refused a piece of
buildable land at 0 m² and accepted one at **0.005 m²**, so 4 blocks flag off and 53 flag on
carried a building under a square metre — the smallest fifty square centimetres and three
metres tall — on the tiny triangles between three roads. §7x.9 costed the options and left the
threshold to the owner, exactly as §7t.5 was left. The owner decided, on 2026-09-08:

> *"I think it's safe to assume that in real world, the smallest buildings (apart from
> temporary things like tents) would be a 10m2 building, in the context of slums or small
> convenience stores, but not really in city centers."*

This section is that decision implemented, and what it moved.

## §7y.1 ⚠️ LEAD WITH THE THING THE BRIEF HAD BACKWARDS: THE FLOOR BINDS MORE DOWNTOWN

The brief written round the owner's sentence read its second half as *"a downtown block is
large enough that the floor will rarely bind anyway"*, and asked for that to be measured before
anything was built on it. Measured, it is **the wrong way round in both flag states**, and flag
off it is not close:

| refusal rate, by the block's own downtownness | flag off | flag on |
|---|---|---|
| below 0.3 | 0 of 1932 (**0.00 %**) | 7 of 1777 (0.39 %) |
| 0.3 … 0.5 | 0 of 11 512 (**0.00 %**) | 57 of 10 863 (0.52 %) |
| 0.5 … 0.7 | 2 of 13 196 (0.02 %) | 114 of 11 925 (0.96 %) |
| 0.7 and up | **18** of 14 251 (0.13 %) | **132** of 13 044 (**1.01 %**) |

Flag off the rule fires **only downtown** — not one refusal anywhere below downtownness 0.5,
and 18 of its 20 cases above 0.7. Flag on it fires two and a half times as often downtown as
in the outskirts.

The mechanism is §7x's and needed no new measurement to explain: `Quarter.SidewalkWidth` is 6 m
only above downtownness 0.7, and a heavy-first city's heaviest roads are downtown too, so **the
block outline that gets eaten down to a scrap is a downtown outline**. §7x.4 had already
recorded that the blocks with no land at all sit at a median downtownness of 0.80 against the
world's 0.60; this is the same population one step up the size scale.

**The floor ships flat everywhere anyway**, and the table is the reason rather than an
objection to it: at about one per cent of blocks at the worst there is nothing for a
downtownness-dependent rule to fix, and it would be a second rule and a second constant. What
the table does say is that the owner's *"not really in city centers"* describes the real world
and not this generator — the matchboxes were **concentrated** in the city centres, and the
floor is removing them exactly there.

## §7y.2 What was built: one constant, one predicate

**`engine.world.MetaGen.MinBuildingArea = 10f`**, beside `MetaGen.StoryHeight`. That is the
precedent named in the brief and it is the right one for a reason worth writing down: these are
the two dimensions of *what a building is* that the generator is not free to derive — one
storey is three metres because buildings are like that, and the smallest building is ten square
metres because buildings are like that. `StoryHeight` is in `MetaGen` because three subsystems
have to agree on it; `MinBuildingArea` is there because it is the same kind of number, and the
comment on it says so, quotes the owner and says explicitly that it is not to be tuned or
scaled with downtownness without saying so.

**`QuarterGenerator.CanCarryABuilding(List<IntPoint>)`** is the one predicate:

```csharp
internal static bool CanCarryABuilding(List<IntPoint> land)
    => Math.Abs(Clipper.Area(land)) >= 100.0 * world.MetaGen.MinBuildingArea;
```

⚠️ **IT REPLACES A RULE RATHER THAN JOINING ONE.** The loop over `BuildableLandOf`'s polygons
began `if (0 == polygon.Count) continue;`, which is this rule with its threshold at zero — so
there is one predicate and not two, and the degenerate cases fall out of it: a polygon with no
points, one point, two points or three collinear points has no area and is refused by the same
expression that refuses a 9 m² triangle. The comparison is scaled rather than the area, so
Clipper's integers are compared against an integer and there is no rounding anywhere: Clipper
works in tenth metres, its `Area` comes back in hundredths of a square metre, and a rectangle
10 m by 1 m is exactly 1000 of them.

**The `estateTooSmall` debug tag moves with the predicate**, deliberately. It used to mean
*"this block has no buildable land at all"* and now means *"not one piece of this block's land
can carry a building"* — the same sentence with the same predicate in it. Two records of one
rule is how the two would drift, and §7x.6 had just finished pointing out that this tag has
been the generator's own record of the refusal since the file was written.

## §7y.3 ⚠️ THE HEADLINE: what goes, and it is the population §7x counted

| | flag off | flag on |
|---|---|---|
| pieces of buildable land | 40 914 | 38 797 |
| …refused by the floor | **20** | **310** |
| of which carried a building | **16** | **195** |
| buildings, before → after | 27 403 → **27 387** | 26 054 → **25 860** |
| blocks carrying a building | 27 390 → **27 374** | 25 216 → **25 025** |
| shopfronts | 572 404 → **572 402** | 527 807 → **527 794** |
| blocks with more than one building | 13 → 13 | 793 → **791** |
| smallest building in the world | 0.030 → **11.92 m²** | 0.005 → **10.05 m²** |
| `estateTooSmall` | 9 → **29** | 522 → **828** |

Both flag states move and both are stated: **grade separation defaults to true since WP-B6, so
the flag-on column is the shipped game.** Buildings fall by **16 and 194**, i.e. 0.06 % and
0.75 % of the world's building stock.

The refused land is small even against the ten square metres it is refused by — median
**4.00 m² flag off and 2.65 m² flag on**, the largest 8.72 and 9.98 — so nothing is being taken
away in bulk near the boundary. And **the smallest surviving building is 11.92 m² and 10.05 m²**,
which is the number that says the floor is a floor and not a filter with a margin: a piece a
twentieth of a square metre over ten still gets its building.

`estateTooSmall` goes from 9 to 29 and from 522 to 828, i.e. §7x's traffic islands plus the 20
and 306 blocks whose only land is under the floor. The 9 and 522 survive as a subset and
`EmptyBlockTests` still pins them.

## §7y.4 The refusal per block, and what is left with nothing

16 blocks flag off and **191** flag on go from carrying a building to carrying none. That is 16
of the 16 and 191 of the 194 blocks that held a matchbox — the other three are §7y.5.

⚠️ **AND THAT IS NOT A NEW BRANCH ANYWHERE, which is the question worth asking rather than the
count.** A block with an estate and no building is the **ordinary** case and always was:
`_designBuilding` refuses 30 % of blocks on a random draw, so **13 517 flag off and 12 584 flag
on** carry no building. This rule adds 16 and 191 to a population of thousands. Every consumer
was searched and every one of the six either skips a building-less estate, retries past it, or
is looking for one on purpose:

- `GenerateShopsOperator` — walks estates until it finds one with a building, and discards the
  shop if none has one. Correct, and reached on every start already.
- `SpatialModel.ExtractFrom` (TALE) — iterates `estate.GetBuildings()`, so no building means no
  TALE home and no TALE shop location on that block. Correct.
- `GenerateHousesOperator`, `GenerateHouseDescriptionsOperator` — iterate the same list.
- `GenerateTreesOperator` — plants on 30 % of **building-less** estates, so 16 and 191 more
  blocks become tree candidates. It plants over the whole block outline at 1.6 m² per tree,
  which is §7x.11's own open item and not this round's.
- `GeneratePolytopeOperator` — picks one building-less estate per fragment. Same.
- ⚠️ `PlayerStart.PoseIn` — starts a new game on the **first** building-less estate of the
  start city, so a rule that takes buildings off blocks can move the player. **It does not**:
  `cluster-clusters-mydear-0` has no piece of land under the floor in either flag state, its
  first building-less block is the one it always was (index 13 flag off, 26 flag on), and the
  start pose is `<92.0651, 137.76129, 209.378>` flag off and `<-337.45218, 137.76129,
  -336.24365>` flag on, unmoved to the float. That is asserted, because it is the one
  downstream consumer where "reached more often" would have been a visible change.

**Shopfronts: 2 and 13 of half a million.** `_addShops` needs 5 m of a building's own perimeter
for one shopfront, and a matchbox rarely has that much; the 195 buildings removed flag on
carried 13 shopfronts between them, and everything downstream of a shopfront — the shop window,
the shop POI, the TALE shop door, the nogame shop — goes with them. Not one of them is on a
pinned seed, which is why no shop count in `BlockGraphTests`' flag-on census moves.

## §7y.5 ⚠️ THE FINDING NOBODY ASKED FOR: A 1450 m² BUILDING APPEARS WHERE A 3.5 m² ONE STOOD

The flag-on total falls by **194** and 195 buildings were removed. The missing one is a real
building, and it is the consequence of unifying with the `0 == polygon.Count` gate rather than
adding a second gate inside `_designBuilding`: **the refusal happens before the 30 % design
draw**, so a refused piece no longer consumes that draw and every later piece of the same block
sees the sequence the piece in front of it used to see.

It can only reach a block that holds **both** a refused piece and a piece over the floor, and
the whole world has **three**, all flag on. Measured by building the world at `91244e45` and at
this tree and diffing them block by block, not inferred from the totals:

| block | before | after |
|---|---|---|
| `cluster-clusters-mydear-474` (333.4, −205.0) | 1.32, 1.09, **132.60** | 132.60 |
| `cluster-clusters-mydear-580` (−86.0, 174.0) | **3.50** | **1450.10** |
| `cluster-clusters-mydear-590` (565.3, 1222.3) | **9795.16**, 1.20 | 9795.16 |

The middle one is the finding. That block's 1450 m² piece had lost its own 30 % draw and its
3.5 m² neighbour had won one, so the block carried a matchbox and nothing else. With the
matchbox refused before it draws, the good piece takes the draw the matchbox used to take, wins
it, and the block gets the building it should always have had.

Flag off there is no such block at all: all 20 refused pieces are the only piece their block
has, so the flag-off world moves by exactly the 16 removed and nothing else.

This is also visible from a completely different file, which is the control that says it is
real: `BuildingFootingWorldTests.ACornerOfTheFloorInsideAFootprintIsAlwaysOnItsBoundary` counts
cap vertices inside a footprint and goes **114 207 → 114 210** flag on — **up by three** —
while the flag-off count does not move at all. 195 matchbox footprints are far too small to
contain a cap vertex; one 1450 m² footprint contains three.

## §7y.6 ⚠️ AREA ALONE DOES NOT BOUND A SLIVER — recorded, and NOT a second rule

The brief asked for this to be measured and reported rather than acted on, and it is worth
more than the reporting: **area is not the shape question**.

| | flag off | flag on |
|---|---|---|
| buildings under **2 m thick** (inset by 1 m leaves nothing) | **0** | **14** |
| thinnest building | 2.90 m | **0.32 m** |
| …its area / perimeter | 11.96 m² / 16.4 m | 17.23 m² / **95.7 m** |
| the largest thin one | — | 83.5 m², 1.64 m thick, 172 m perimeter |

The thinnest building in the shipped world is **0.32 m thick** with a 95.7 m perimeter round
17.2 m² of floor, and it clears the ten square metre floor by seventy per cent. **No area
threshold a city would survive can reach that shape** — one of these has 83 m² of floor.

⚠️ **AND `minHouseSide` IS THE WRONG INSTRUMENT FOR IT**, which is why this is measured with a
half-width and not with the number `_designBuilding` already has. A polygon's shortest SIDE is
short at a mitred corner as often as on a sliver: **1439 flag-off and 725 flag-on blocks** have
a smallest building with a side under 2 m, and they are ordinary fat buildings. That is the same
population §7x found `minHouseSide <= 2.0f` holding to one storey, and it is not the sliver
population. The measurement that separates them is *does this outline survive being inset by a
metre* — one `ClipperOffset` per building, exact, no prefilter to be wrong about.

**Whether a minimum WIDTH is wanted as well is a second owner decision and is not made here.**
The count is recorded and asserted at 14 rather than at zero, so a later change that removes
them fails this gate and has to say so.

## §7y.7 What did NOT move

- **NOT ONE BASELINE FILE MOVED.** `street-fingerprints.json`, `street-fingerprints-gradesep.json`,
  `street-geometry.json`, `street-cost-baseline.json` and `street-relaxed-heights.json` are
  byte-identical to `7755a7b1` — checked with `git hash-object`, and their own gates pass. Four
  of them record the **stroke network**, which nothing here touches, and `street-geometry.json`
  records the **road mesh**, which is built from the junctions' section arrays and not from the
  quarters. WP-O1, WP-O2 and WP-O3 each re-checked exactly this and it holds for the same
  reason a fourth time.
- **`ClusterStorage.DbVersion` is NOT bumped.** Only `Stroke` and `StreetPoint` are persisted,
  and `ClusterDesc` calls `_findQuarters()` on every start whether the strokes came from the
  cache or not, so a quarter, an estate and a building are rebuilt from the stored network
  every time. Nothing in a `worldcache` file can be stale under this change.
- **Quarters and estates do not move anywhere**, on any pinned seed or in either world: the
  rule is downstream of the block trace and downstream of `BuildableLandOf`. `BlockGraphTests`'
  two census tables move only in their **building** columns and only on three of seven seeds.

## §7y.8 The mutations

Twelve, driven against `QuarterGenerator.cs` and `MetaGen.cs`, restored with `cp` **plus
`touch`** so MSBuild rebuilds (§15's lesson). Failures are against the whole 1847-case suite.

| # | mutation | failures |
|---|---|---|
| 1 | `CanCarryABuilding` is the old rule, `land.Count > 0` | **31** |
| 2 | the floor is one square metre | **29** |
| 3 | the floor is a hundred square metres | **34** |
| 4 | the floor is exclusive, `>` for `>=` | ⚠️ **1** |
| 5 | `Math.Abs` dropped, so the winding decides | ⚠️ **1** |
| 6 | the units are metres, so the floor is 0.1 m² | **31** |
| 7 | the refusal happens AFTER the 30 % design draw | **4** |
| 8 | `estateTooSmall` stops following the predicate | **5** |
| 9 | the floor does not apply above downtownness 0.7 | **27** |
| 10 | a refused piece stops the whole block (`break` for `continue`) | **10** |
| 11 | `MetaGen.MinBuildingArea` is zero | **31** |
| 12 | the floor is asked of the block OUTLINE rather than of the piece | **27** |

**None survived.**

⚠️ **4 and 5 ARE THE ENTRY WORTH READING: each is killed by exactly ONE test, and no amount of
real data could kill either.** The world's smallest survivor is 10.05 m² and its largest
refusal 9.98 m², so `>=` and `>` agree on every block there is; and every piece
`BuildableLandOf` returns is wound the same way, so a signed comparison agrees with `Math.Abs`
on all 79 711 of them. Both are §7o's *"data you do not have cannot catch anything"* again, met
with fixtures rather than with hope: `TheFloorIsInclusiveAndTheBoundaryIsExact` hands the
predicate a rectangle of exactly 1000 Clipper units and one of 999, and
`ThePredicateSubsumesTheRuleItReplaced` hands it a mirrored pair.

**7 and 10 are the two ways of getting §7y.5 wrong** and they fail on 4 and 10 cases — 7 puts
the refusal after the draw, which is the version that does not exist, and 10 makes one refused
piece take the rest of its block with it. **9 is the downtownness rule §7y.1 argues against**,
and it fails on 27: a rule that exempts downtown leaves most of the matchboxes standing,
because most of them are downtown.

## §7y.9 Gates superseded, with their old text

Five, each with its old numbers written into the file beside the new ones rather than
re-baselined silently.

- **`EmptyBlockTests.AMatchboxStandsOnTheOtherSideOfTheSameCliff`** — §7x's own record of the
  defect, and the gate this change makes false. Old text:

      [InlineData(false, 4, 8, 0.01, 0.05, 1445)]
      [InlineData(true, 53, 126, 0.001, 0.01, 814)]
      Assert.Equal(underOne, withA.Count(b => b.MinBuildingArea < 1.0));
      Assert.Equal(underFour, withA.Count(b => b.MinBuildingArea < 4.0));
      Assert.InRange(withA.Min(b => b.MinBuildingArea), smallLo, smallHi);

  It now asserts zero under the floor and carries the smallest building there is. Its second
  half — *shortest side ≤ 2 m ⟹ exactly one storey* — is unchanged as a rule and its counts
  move from 1445 / 814 to **1439 / 725**, because the count is per block and removing a
  matchbox changes which building on a block is the smallest.

- **`EmptyBlockTests.TheGeneratorAlreadyTagsThemAndTheCountIsOlderThanLedgerItemO`** — old
  text `[InlineData(false, 9)] [InlineData(true, 522)]` with
  `Assert.Equal(0, all.Count(b => b.TooSmall != (0 == b.Pieces)))`, i.e. the tag was **exactly**
  "this block has no buildable land", 0 disagreements in both directions. The tag now follows
  the predicate, so it also covers the blocks whose only land is under the floor: 29 and 828.
  The half that is about §7x's population — every block with no land at all is tagged — is
  unchanged, and the other direction moved to
  `MinBuildingAreaTests.TheGeneratorRecordsTheRefusalWithTheSamePredicateItMakesItWith`.

- **`BlockGraphTests.FlagOnCensus`** — building columns only, on three of seven seeds:
  `seed000@1500` flat 86 → 83 and terrain 98 → 95; `seed017@2400` 148 → 146 and 138 → 136;
  `Yelukhdidru@3000` 173 → 170 and 137 → 134. No quarter, estate or shop count moves anywhere
  in the table, and `FlagOffCensus` does not move at all.

- **`SpurEstateTests.NoBuildingStandsOnASpurOrAStructure`** (buildings 27 403 / 26 054 →
  27 387 / 25 860; the 13 flag-off corner slivers do not move — none of them is a matchbox) and
  **`EveryBuildingIsOnePieceOfItsBlocksBuildableLand`** (blocks with more than one building
  793 → 791; the self-touching outlines do not move).

- **`BuildingFootingWorldTests`** — four theories:
  `AShopIsOnAWholeStoreyOfItsOwnBuilding` 572 404 / 527 807 → **572 402 / 527 794**;
  `TheObviousPerPieceBoundIsNotABound` 5402 / 4842 → **5392 / 4785**;
  `TheBlockWideBoundOverSankTheHigherPieceOfASplitBlock` 793 / 775 / 602 / 397 → **791 / 773 /
  600 / 395**, the same two blocks throughout; and
  `ACornerOfTheFloorInsideAFootprintIsAlwaysOnItsBoundary` 114 207 → **114 210**, which goes
  UP and is §7y.5 seen from another file.

Tests: `tests/JoyceCode.Tests/engine/streets/MinBuildingAreaTests.cs` (17 new): **1847 xUnit**
against 1830, TALE 200/200.

## §7y.10 Found and NOT fixed

- ⚠️ **The sliver, §7y.6.** Fourteen flag-on buildings under two metres thick, the thinnest
  0.32 m, and a minimum width is a second owner decision. If it is ever taken, the instrument
  is the outline's own half-width and **not** `minHouseSide`, which fires on a mitred corner
  far more often than on a sliver (1439 / 725 blocks against 0 / 14).
- **A thin ribbon still gets its shopfronts**: `_addShops` walks the perimeter, so the 0.32 m
  thick building with a 95.7 m perimeter carries about nineteen 5 m shopfronts on a wall you
  could not walk into. Same class as the item above, and it is what makes it worth deciding.
- **`GenerateTreesOperator` plants over the block OUTLINE** at 1.6 m² per tree, so the 16 and
  191 blocks that just lost their building become tree candidates at that density — §7x.11's
  item, now reachable on a few hundred more blocks.
- **Nothing names a block that cannot be built on.** `Quarter.QuarterAttributes` still has no
  way to say *this block carries no building because there is no room*, so `estateTooSmall`
  remains a debug string and §7x.9(d)'s "the one thing that would help is a name" is still
  true — now of 29 and 828 blocks rather than 9 and 522.
- ✅ ⚠️ **THE PRE-EXISTING FLAKE §7x.11 NAMED IS FIXED, AND §7x.11'S DIAGNOSIS OF IT WAS
  WRONG.** `DBStorageCollectionTests.AnUnreadableCollectionSaysWhatItIsThrowingAway` failed
  three full runs in four here, so it was chased rather than named again. It is **not** a
  `LogCapture` race — the capture works and the line it wants is captured. The test asserted
  that LiteDB's exception names **`FlatStreetHeight`**, and in the shipped configuration a
  `ClusterDesc` gets a **`RelaxedStreetHeight`** instead: which one it gets is
  `StreetHeightSources.FollowsTerrain`, i.e. `GlobalSettings.Get("joyce.DisableClusterFlattening")`,
  and whether that setting is loaded at all depends on whether some **other** test in the
  assembly has loaded the game's global settings first. So it passed or failed on the run
  order — near-deterministically in a tree that has baked assets under `nogame/generated/`
  (where the model tests load the configuration) and never in one without, which is why
  §7x.11 saw it once and called it intermittent. The gate now takes the type off the very
  objects it is about to store, `clusters[0].StreetHeightSource.GetType().Name`, which is an
  identity rather than a guess and is right under either setting. Two full runs green in a
  row after it. **This is a superseded gate and its old text is in the file**; it is recorded
  here rather than in §7y.9 because it is nothing to do with the ten square metre floor.
- Everything in §7x.11 that this does not reach.

---

# §7z — A piece of land under two metres across carries no building (2026-09-09, FIXED)

§7y shipped the owner's ten square metre floor and reported, without acting on it, the half
of *what is a building* that an area cannot answer:

> **Area alone does not bound a sliver.** 14 flag-on buildings are under **2 m thick**,
> thinnest **0.32 m with a 95.7 m perimeter over 17.2 m²**; the largest thin one has
> **83 m²**, so no area threshold reaches them. And `minHouseSide` is the wrong instrument:
> it is short at a mitred corner on **1439 / 725** blocks of ordinary fat buildings. A
> minimum width is a second owner decision.

The owner asked for it on 2026-09-09 and left the number to be derived. This section is that
decision implemented, the derivation that produced the number, and what it moved.

## §7z.1 ⚠️ THE DERIVATION HOLDS, AND THE ONE THING TO LEAD WITH IS THAT IT IS A FLOOR AND NOT THE NATURAL BREAK

The brief's derivation was `MetaGen.MinBuildingWidth = 2f`, from `_designBuilding`'s
`minHouseSide <= 2.0f` — the tree has held a building whose shortest side is 2 m or less to a
**single storey** since long before any of this work, so the same magnitude in the same
domain deciding existence rather than height. It was checked before it was adopted, and it
survives the check: **refusing at two metres takes no plainly reasonable building anywhere.**

Cumulative count of flag-on buildings below a thickness, measured over the seventy shipped
cities *before* the rule (flag off the whole column is zero — see §7z.3):

| thickness | buildings below it | what they are |
|---|---|---|
| < 2.00 m | **14** | §7y's ribbons, 0.32 … 1.99 m thick, perimeters 27.8 … 172 m |
| < 2.25 m | 16 | two more ribbons: 140 m² over a **206 m** perimeter, and 137 m² over 179 m |
| < 2.50 m | 18 | two more, 19.9 m² and 79.4 m², both still strips |
| < 2.75 m | **37** | ⚠️ the cliff — the compact triangles begin at 2.560 m |
| < 3.00 m | 67 | |

⚠️ **THE CLIFF IS AT ABOUT 2.55 m AND THE FLOOR IS AT 2.00, AND THE HALF METRE BETWEEN THEM
IS THE HONEST COST OF THIS ROUND.** Four ribbons stand in it and survive; the worst is
**140.36 m² of floor 2.17 m thick round a 206.3 m perimeter**, which is a sliver by any
reading. What arrives immediately above them is not more ribbons: it is a run of
three-cornered buildings of 10.05 … 11.9 m² with 15 m perimeters, sitting exactly on
`MetaGen.MinBuildingArea` — nineteen of them in the quarter metre from 2.50 to 2.75 against
four in the whole half metre below.

The arithmetic says why they are there and why the two numbers cannot both be pushed up: an
**equilateral triangle of exactly 10 m² is 2.77 m thick**. So any width floor much over 2.5
starts refusing the smallest building the owner's own area rule permits, and the two rules
would begin to fight. Two metres is derived, is safely below that, and is what shipped;
moving it up to 2.5 would take the four remaining ribbons and is an owner decision, not a
free tightening.

## §7z.2 What was built: one constant, one expression, one predicate

**`engine.world.MetaGen.MinBuildingWidth = 2f`**, beside `MinBuildingArea` and `StoryHeight`,
with the derivation written on it rather than presented as taste — including the sentence
that it is a floor and not the break, so that the next reader does not raise it by half a
metre thinking it free.

**`engine.streets.generation.BlockGraph.SurvivesInsetBy(poly, metres)`** is the instrument,
and it is **§7x's own expression hoisted into production rather than a second copy**. §7x
defined a block's half-width as *"the widest uniform inset its outline survives"* and used it
to establish that a block with no buildable land is one that is entirely pavement — 0
exceptions in either direction over 78 500 blocks. That measurement is this predicate binary
searched; this rule is the predicate at one radius. It goes through the very `ClipperOffset`
the estate's own inset goes through (`jtMiter`, `etClosedPolygon`, tenth metres), so *wide
enough for the pavement* and *wide enough for a building* are the same code asked twice.

⚠️ **AND THE JOIN TYPE IS PART OF THAT AND NOT AN IMPLEMENTATION DETAIL, which mutation 10
found rather than a reading of the function.** "Does a disc of radius r fit inside" is a
*round* erosion; a mitred inset is the same thing exactly for a **convex** polygon and not at
a reflex corner, where a mitre cuts a point in where a round join arcs. Swapping `jtMiter` for
`jtRound` passes the whole 1865-case suite over 79 711 real pieces — no city block
distinguishes them — so the brief's "does a disc fit" framing is the intuition and the mitre
is the rule, because the mitre is what the estate's own inset does. It is gated by a fixture
rather than left as a survivor: a **dart** of 10.50 m² — a triangle with a notch cut into its
base, `(0,0) (3.0,2.5) (6.0,0) (3.0,6.0)` in metres — clears the area floor, survives a
**round** inset of one metre and does **not** survive the mitred one.

**`QuarterGenerator.CanCarryABuilding`** gains a second term rather than a second gate:

```csharp
internal static bool CanCarryABuilding(List<IntPoint> land)
    => Math.Abs(Clipper.Area(land)) >= 100.0 * world.MetaGen.MinBuildingArea
       && generation.BlockGraph.SurvivesInsetBy(
           land, 0.5f * world.MetaGen.MinBuildingWidth);
```

⚠️ **THE TWO TERMS ARE INDEPENDENT AND NEITHER SUBSUMES THE OTHER**, which is why they are
two terms and not one dressed as the other: the disc the width rule insists on has an area of
π·1² ≈ **3.14 m²**, well under ten. A 1 m × 20 m ribbon clears the area floor and fails the
width one; a 2.2 m square clears the width floor and fails the area one. Both directions are
fixtures, because the shipped world only ever exercises one of them at a time.

⚠️ **AND THE TWO HALVES NEED DIFFERENT CARE FOR WINDING, checked rather than assumed.**
`Clipper.Area` is signed and the area term carries a `Math.Abs` that §7y drove a mirrored pair
through. `ClipperOffset` fixes the orientation of what it is handed **before** it offsets, so
a mirrored polygon shrinks rather than growing and the width term needs nothing — adding a
normalisation is a provably equivalent line (mutation 14). It is recorded as a fixture anyway,
because *"a negative delta grows a clockwise path"* is true of some offsetters and would put a
building on every sliver in the world without failing anything else.

⚠️ **AND THE BOUNDARIES POINT OPPOSITE WAYS.** The area floor is **inclusive**: a piece of
exactly 10.00 m² is built on. The width floor is **exclusive**, and not by a comparison
operator — there is none — but because a strip exactly two metres across inset by one metre
encloses nothing and Clipper returns no contour for a result of no area. A strip 2.1 m across
survives. That leaves one decimetre of slack, which is Clipper's own grid; no real data can
pin either side of it, since the thinnest surviving piece in the world is 2.17 m across and
the thickest refused one 1.99 m.

The `estateTooSmall` debug tag follows the predicate, as it did at §7y: it now means *not one
piece of this block's land is big enough OR wide enough to carry a building*.

## §7z.3 ⚠️ THE HEADLINE: 21 pieces flag on, NOT ONE FLAG OFF

| | flag off | flag on |
|---|---|---|
| pieces of buildable land | 40 914 | 38 797 |
| …refused for **width** | **0** | **21** |
| …refused for area (§7y, unmoved) | 20 | 310 |
| of which carried a building | **0** | **14** |
| buildings, before → after | 27 387 → **27 387** | 25 860 → **25 846** |
| blocks carrying a building | 27 374 → **27 374** | 25 025 → **25 012** |
| blocks with more than one building | 13 → 13 | 791 → **790** |
| shopfronts | 572 402 → **572 402** | 527 794 → **527 523** |
| thinnest building in the world | 2.90 → **2.90 m** | 0.32 → **2.17 m** |
| smallest building in the world | 11.92 → **11.92 m²** | 10.05 → **10.05 m²** |
| `estateTooSmall` | 29 → **29** | 828 → **846** |

**14 removed against §7y.6's predicted 14** — the number that says this is the rule that was
asked for rather than a rule that happens to be shaped like it. The piece count is 21 rather
than 14 because seven of those pieces had already lost their own 30 % design draw and carried
nothing; refusing them still matters, because it is where §7z.5 comes from.

The refused shapes are the argument for the instrument, and they are not near the boundary of
the *area* rule at all: **12.75 m² to 93.97 m² of floor**, perimeters **27.8 m to 172 m**,
thickness 0.32 m to 1.99 m. The largest of them clears the owner's area floor **nine times
over**.

⚠️ **THE FLAT CITY DOES NOT MOVE BY A SINGLE BUILDING, AND THAT IS ASSERTED RATHER THAN
ARGUED.** Not one piece of land in any of the seventy flag-off cities is under two metres
across, so every flag-off count above is byte-for-byte §7y's — verified block by block against
`88fde8ac` rebuilt in a worktree, all 40 891 blocks carrying an identical list of building
areas. **Grade separation is the shipped default, so the flag-on column is the game.**

That makes this §9's lesson for the fifth time in this work stream — *a rule can be invisible
to unlimited real data* — and what drives it on that ground is the fixtures of §7z.2, with the
invisibility itself asserted (`TheFlatCityDoesNotMove`).

## §7z.4 What a removed ribbon takes with it, and it is not proportional to its area

**271 shopfronts of 527 794**, against the **13** that §7y's 195 removed matchboxes cost.

`_addShops` walks a building's own perimeter at 5 m a shopfront, so it sizes the shop count by
**perimeter** while everything else about a building is sized by area — which is §7y.10's own
open item, and a ribbon is the case that makes it expensive. The thinnest of these carried
about nineteen 5 m shopfronts on a wall **0.32 m thick** that a player could not have walked
into; §7y.10 had named exactly that building as the reason the decision was worth taking.

Everything downstream of a shopfront goes with it — the shop window, the shop POI, the TALE
shop door, the nogame shop. `SpatialModel.ExtractFrom` gives a building with no shop **one**
home/warehouse/office location and a building with shops **one location per shop-tagged
shopfront**, so the 14 buildings and the 271 shopfronts take theirs with them either way. **No consumer reaches a new
branch**: a block with an estate and no building is the ordinary case and always was (13 517
flag off and 12 597 flag on), because `_designBuilding` refuses 30 % of pieces on a draw, so
this adds 13 blocks to a population of twelve thousand. §7y.4 searched all six consumers and
that search is unchanged.

`PlayerStart.PoseIn` is the one that could have moved the player and does not: the start city
has no piece of land under either floor in either flag state, and the start pose is asserted
on the float.

## §7z.5 ⚠️ THE FINDING NOBODY ASKED ABOUT: §7y.5 HAS A SIGN, AND HERE IT IS NEGATIVE

§7y found that refusing a piece **before** `_designBuilding`'s 30 % draw hands the pieces
behind it the draws their neighbour used to take, and that this **gave** one flag-on block a
1450 m² building where a 3.5 m² one had stood. The same mechanism can take one away, and here
it does.

Measured by building the world at `88fde8ac` and at this tree and diffing them **block by
block** over all 37 609 flag-on blocks, not inferred from the totals. Fifteen blocks differ:

| block | before | after | |
|---|---|---|---|
| twelve blocks | one ribbon each | *(none)* | the ribbons |
| `cluster-clusters-mydear-1432` (−299.5, −815.8) | 46.84, **47 573.45** | 47 573.45 | ribbon only |
| `cluster-clusters-mydear-190` (−212.7, −340.1) | **36.59** | **154.94** | ⚠️ **gained** |
| `cluster-clusters-mydear-505` (−115.4, −106.9) | **28 411.36** | *(none)* | ⚠️ **LOST** |

So the flag-on total falls by exactly 14 — the fourteen ribbons — and **that clean number is a
coincidence of one gain cancelling one loss, not a subtraction.** Block `-505` held a 49.31 m²
ribbon and a 28 411 m² piece; the ribbon used to lose its draw and the big piece to win one,
and with the ribbon refused before it draws, the big piece takes the ribbon's draw and loses
it. It is one of the largest buildings in the world and it is gone.

⚠️ **This is not a defect and it is not repairable without moving the refusal behind the
draw**, which is the shape §7y.8's mutation 7 fails on and this round's mutation 12 fails on
again: a block's draw sequence is a function of which pieces reach the draw, so *any* rule
that removes a piece moves it. Mixed blocks — holding both a refused piece and an accepted one
— go from **3 to 6**, all flag on; flag off there are none at all, because every refused piece
there is the only piece its block has.

It is visible from a different file, which is the control that says it is real:
`BuildingFootingWorldTests.ACornerOfTheFloorInsideAFootprintIsAlwaysOnItsBoundary` goes
**114 210 → 114 207** flag on, *down* by three where §7y moved it *up* by three, while the
flag-off count does not move. That it lands exactly back on §7y's pre-change number is a
coincidence of three and three.

## §7z.6 `minHouseSide` would have been wrong by two orders of magnitude

Measured over the world **after** this rule, so it is a statement about what a `minHouseSide`
refusal would have deleted rather than about what it did: **1442 flag-off and 921 flag-on
buildings still have a side of 2 m or less**, and they are ordinary fat buildings — a mitred
corner is short. The width rule removed **0 and 14**.

(§7y's own 1439 / 725 counted the *blocks* whose smallest building has a short side, which is
a different measure of the same population; that count moves to 1439 / **713**, because
thirteen of the fourteen ribbons happened to be their block's smallest building.)

The ratio between 921 and 14 is the whole argument for asking the question as a half-width,
and `TheShortestSideIsNotTheWidth` asserts it so that the economy of reusing the number
`_designBuilding` already has cannot be taken later without failing a gate.

## §7z.7 What did NOT move

- **NOT ONE BASELINE FILE MOVED.** `street-fingerprints.json`,
  `street-fingerprints-gradesep.json`, `street-geometry.json`, `street-cost-baseline.json` and
  `street-relaxed-heights.json` are byte-identical to `7755a7b1` — checked with
  `git hash-object`, and their own gates pass. Four record the **stroke network** and
  `street-geometry.json` records the **road mesh**, built from the junctions' section arrays
  and not from the quarters. WP-O1, WP-O2, WP-O3 and §7y each re-checked exactly this; it
  holds for the same reason a fifth time.
- **`ClusterStorage.DbVersion` is NOT bumped** (still 1040). Only `Stroke` and `StreetPoint`
  are persisted and `ClusterDesc` calls `_findQuarters()` on every start whether the strokes
  came from the cache or not, so a quarter, an estate and a building are rebuilt every time.
- **Quarters and estates do not move anywhere**, on any pinned seed or in either world: the
  rule is downstream of the block trace and downstream of `BuildableLandOf`.
- **`BlockGraphTests`' two census tables do not move at all**, either column, on any of the
  seven pinned seeds — none of them carries a ribbon. §7y moved three of them.
- **The player start does not move**, in either flag state, on the float.

## §7z.8 The mutations

Fourteen, driven against `MetaGen.cs`, `BlockGraph.cs` and `QuarterGenerator.cs`, restored
with `cp` **plus `touch`** so MSBuild rebuilds (§15's lesson). Failures are against the whole
suite (1865 cases before the fixture mutation 10 asked for, 1866 after).

| # | mutation | failures |
|---|---|---|
| 1 | the width term is dropped, i.e. the §7y rule | **21** |
| 2 | `MetaGen.MinBuildingWidth` is zero | **24** |
| 3 | the floor is one metre | **23** |
| 4 | the floor is four metres | **40** |
| 5 | the radius is the whole width rather than half of it | **37** |
| 6 | `SurvivesInsetBy` offsets outward | **30** |
| 7 | the units are metres, so the floor is 0.2 m | **30** |
| 8 | the fewer-than-three-points guard is gone | ⚠️ **survived** |
| 9 | a solution LIST that is not empty counts as a piece | ⚠️ **survived** |
| 10 | the join is `jtRound` rather than the estate inset's `jtMiter` | ⚠️ **survived, then 1** |
| 11 | either term is enough (`\|\|` for `&&`) | **39** |
| 12 | the width refusal happens AFTER the 30 % design draw | **11** |
| 13 | a refused piece stops the whole block (`break` for `continue`) | **13** |
| 14 | the winding is normalised before offsetting | ⚠️ **survived** |

⚠️ **THREE SURVIVORS, ALL THREE PROVABLE EQUIVALENCES INSIDE CLIPPER — `SurvivesInsetBy`
cannot be handed a degenerate path, cannot be handed back one, and cannot be handed a path
whose winding matters.**

- **8** — `ClipperOffset.AddPath` returns immediately for an `etClosedPolygon` path with fewer
  than three points, so the guard answers the same as Clipper does. It is kept as the backstop
  it reads as (and as what makes the answer independent of that internal early return) rather
  than deleted, and the fixture that drives it — an empty path and a two-point path — passes
  either way, which is what says the equivalence rather than the coverage.
- **9** — Clipper's union output never contains an empty path, so *some path is non-empty* and
  *the list is non-empty* agree on every input there is. The loop is written the long way
  because it is §7x's own expression and because the short way is only correct by a property
  of a library.
- **14** — `ClipperOffset` runs its own `FixOrientations` before it offsets, so a mirrored
  polygon shrinks rather than growing and normalising in front of it is a no-op. It is the
  measured counterpart to the `Math.Abs` the AREA term genuinely needs, and the fixture
  (`AMirroredPieceIsTheSamePieceOfGround`) records the property rather than gating it.

None of the three is a hole: no output of the production predicate can differ under any.

⚠️ **AND ONE MORE SURVIVED ITS FIRST ROUND, WHICH IS THE FINDING OF THIS TABLE — 10.** The
brief's framing was *does a disc of `MinBuildingWidth / 2` fit inside*, and that is a **round**
erosion; swapping `jtMiter` for `jtRound` passed the whole suite, so no city block in either
world distinguishes the two. The rule is the estate's own mitred inset, for §7z.2's reason,
and it is now gated by the **dart** fixture — 10.50 m² of floor, clearing the area floor,
surviving a round inset of a metre and not the mitred one — which kills it on exactly one
case. It is §7o's *"data you do not have cannot catch anything"* in a new place: here the data
exists in unlimited quantity and simply does not separate the two rules.

**12 and 13 are the two ways of getting §7z.5 wrong** and they fail on 11 and 13 cases — 12
puts the refusal behind the design draw, which is the version that does not exist, and 13
makes one refused piece take the rest of its block with it.

## §7z.9 Gates superseded, with their old text

- **`MinBuildingAreaTests.ATenSquareMetreFloorDoesNotBoundASliver`** — §7y's own record of the
  thing this section removes, and the gate this change makes false. Old text:

      [InlineData(false, 0, 0.0, 0.0)]
      [InlineData(true, 14, 0.30, 0.35)]
      Assert.Equal(thin, m.Thin.Count);
      Assert.InRange(2.0 * m.Thin.Min(t => t.HalfWidth), thinnestLo, thinnestHi);
      Assert.Equal(0, m.Thin.Count(t => t.Area < MetaGen.MinBuildingArea));

  Its successor is `AreaAloneStillDoesNotBoundASliverAndTheSecondTermDoes` in the same file,
  which keeps the half that is about **area** — the 21 pieces the width term refuses have
  12.75 to 93.97 m² of floor, so no area threshold could have reached them — and asserts the
  thin count at zero. `MinBuildingWidthTests.NoBuildingIsUnderTheWidthFloor` carries the
  zero and the thinnest survivor.

- **`MinBuildingAreaTests.World`** — everything that file counts is now the **area term**
  specifically rather than the whole predicate, so that §7y's recorded numbers keep meaning
  what they said. `TheFloorBindsMoreDowntownAndNotLess` and
  `AGoodPieceOfLandGetsTheDrawTheMatchboxUsedToTake` therefore do **not** move; the four that
  are about the world do: buildings 25 860 → **25 846**, blocks with a building 25 025 →
  **25 012**, shopfronts 527 794 → **527 523**, building-less blocks 12 584 → **12 597**,
  blocks with more than one building 791 → **790**, `estateTooSmall` 828 → **846**.

- **`MinBuildingAreaTests.TheFloorIsInclusiveAndTheBoundaryIsExact`** — its fixtures were
  10 m × 1 m and 99.9 m × 0.1 m rectangles, which the width term now refuses whatever their
  area. Every rectangle in it is at least 2.1 m across now (4 × 2.5 m for exactly ten square
  metres, 3.7 × 2.7 m for a hundredth under), so the area term is still the only one deciding,
  and the fixture asserts that the width term accepts them.

- **`EmptyBlockTests.TheGeneratorAlreadyTagsThemAndTheCountIsOlderThanLedgerItemO`**
  828 → **846** flag on, unmoved flag off — and
  **`AMatchboxStandsOnTheOtherSideOfTheSameCliff`** 725 → **713**, unmoved flag off, whose
  second half (*shortest side ≤ 2 m ⟹ exactly one storey*) is unchanged as a rule and is now
  also the argument for §7z.6.

- **`SpurEstateTests.NoBuildingStandsOnASpurOrAStructure`** (buildings 25 860 → **25 846**;
  the 13 flag-off corner slivers do not move — none of them is a ribbon) and
  **`EveryBuildingIsOnePieceOfItsBlocksBuildableLand`** (blocks with more than one building
  791 → **790**; the three self-touching outlines do not move).

- **`BuildingFootingWorldTests`** — four theories, flag-on columns only:
  `AShopIsOnAWholeStoreyOfItsOwnBuilding` 527 794 → **527 523**;
  `TheObviousPerPieceBoundIsNotABound` 4785 → **4782**;
  `TheBlockWideBoundOverSankTheHigherPieceOfASplitBlock` 791 / 773 / 600 / 395 → **790 / 772 /
  599 / 394**, the same block throughout; and
  `ACornerOfTheFloorInsideAFootprintIsAlwaysOnItsBoundary` 114 210 → **114 207**, which is
  §7z.5 seen from another file.

- **`EmptyBlockTests._halfWidthOf` and `MinBuildingAreaTests._halfWidthOf`/`_survivesInsetBy`**
  are deleted as expressions and delegate to `BlockGraph.SurvivesInsetBy` and to
  `MinBuildingWidthTests.HalfWidthOf`. There were two copies of the half-width search in the
  tree and no copy in production; there is one of each now, and
  `TheSearchAndThePredicateAgreeOnEveryPieceOfTheWorld` asserts they answer the same at the
  threshold over all 79 711 pieces.

Tests: `tests/JoyceCode.Tests/engine/streets/MinBuildingWidthTests.cs` (19 new): **1866 xUnit**
against 1847, TALE 200/200.

## §7z.10 Found and NOT fixed

- ⚠️ **The four ribbons between 2.0 and 2.5 m**, §7z.1 — the worst 140 m² of floor 2.17 m
  thick round a 206 m perimeter. They are the difference between a derived floor and the
  distribution's own break, they are named rather than removed, and moving the floor to 2.5
  is an owner decision that would still not reach the compact 10 m² triangles at 2.56.
- ⚠️ **`_addShops` sizes a building's shop count by PERIMETER**, which is §7y.10's item and is
  what made §7z.4's number 271 rather than 13. A 2.17 m thick building 60 m long still gets
  about two dozen shopfronts along a wall nobody can walk into; the width floor makes that
  rarer and does not change the rule.
- **The 28 411 m² building of §7z.5**, which is a consequence of where the refusal sits and
  not a defect, and would be traded for a different one by moving it.
- **Nothing names a block that cannot be built on.** `Quarter.QuarterAttributes` still has no
  way to say *this block carries no building because there is no room*, so `estateTooSmall`
  remains a debug string — now of 29 and 846 blocks.
- **`GenerateTreesOperator` plants over the block OUTLINE** at 1.6 m² per tree, so the 13
  blocks that just lost their building become tree candidates at that density — §7x.11's item,
  reachable on a few more blocks.
- Everything in §7y.10 that this does not reach.

## §7z.11 2026-11-29: the floor moves to 2.5 m (owner decision, KAR-510)

The four commits of §7x–§7z reached master on 2026-11-29 (KAR-510), three months after they
were written, with the first item of §7z.10 decided: **the width floor is 2.5 m**, at the
natural break. Measured on CI, the reference — this machine's street counts drift by a few
(KAR-461), the flat city's do not differ on CI from September:

- flag on: **27 pieces refused for width** (was 21 at 2 m), the thickest refused 2.463 m, the
  largest 166.4 m² of floor; **25 842 buildings** (was 25 846), 25 008 pieces carrying one;
  the **thinnest building is now 2.560 m** — exactly the compact population §7z.1 put the break
  at, so no compact 10 m² building is refused by width. Blocks tagged `estateTooSmall`: 852.
- flag off: unchanged — no piece of buildable land in the flat city is under 2.5 m across
  either (27 387 buildings, thinnest 2.90 m).
- The equilateral 10 m² triangle is 2.77 m thick, still above the floor; the area term and the
  width term stay independent (the width floor's disc is now 4.9 m², half the area floor).

The fixtures of §7z that sat on the old boundary were re-cut: the exclusive boundary strips are
2.4 / 2.5 / 2.6 m; the dart that separates a mitred from a round inset is
(0,0)–(30,21)–(60,0)–(30,63), 12.6 m²; the inclusive 10 m² area fixture is 3.2 × 3.1 m with a
0.08 m² gable, because no rectangle on the decimetre grid is both exactly 10 m² and wider than
2.5 m. `NoBuildingIsUnderTwoMetresAcross` became `NoBuildingIsUnderTheWidthFloor`.
