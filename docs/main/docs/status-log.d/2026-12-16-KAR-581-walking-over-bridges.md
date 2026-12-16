### KAR-581: walkers cross ramps and bridges, beside the deck (2026-12-16)

**Why:** owner decisions. Walkers may use ramps and bridges, walking beside the deck
(2026-12-15). Tunnels and the ramps down to them stay car-only (2026-12-16). Until now no
structure carried a pedestrian lane: `BlockArmsOf` excludes structures, and quarters are traced
on the ground only.

**Measured first** (shipped world "mydear", terrain, grade separation on, all 70 cities):
- 1474 ramps, 643 bridges, 94 tunnels. A deck is the carriageway and nothing else: there is no
  footway to walk on.
- Along each side of a stroke, the straight line between its two section corners, at the
  heights of the junctions at either end, IS the carriageway's edge, up a ramp too
  (`RoadSurface`).
- At a ramp foot, the ramp's mouth corners lie on the kerb lines of the block the ramp rises
  over: 53 % inside its outline, and 9 of 2880 on an existing pavement junction. So a deck edge
  has to be joined to the pavement at its foot explicitly.
- Deck junctions carry only structure arms (two), so a deck edge runs on unbroken from ramp to
  bridge to ramp.

**Changes:**
- `GenerateNavMapOperator`, deck lanes:
  - `CarriesWalkersOnItsDeck` picks ramps and bridges up to a deck.
  - `DeckEdgesOf` gives both edges, from the carriageway's own corners.
  - Each edge gets a walking lane whose kerb side points onto the deck, so a walker steps
    1 to 2 m in from the edge, not off it.
  - At each foot the edge joins the nearest pavement corner of that junction.
  - Deck corners are keyed by level as well, so an edge passing over a pavement corner does not
    merge with it. They are `OnVerge`: places to walk past, not to stand on.
  - A run of structures with no foot to join is left out, because it would be an island.
- **Heights** (`DeckEdgeProfile`):
  - A deck is not level across. Near a ramp foot its two sides climb over different stretches,
    so 2 m in from the edge the deck stood up to 0.58 m below the edge's own line. The lane
    therefore bends wherever the surface does along the line the walker walks, 1.5 m in
    (`RoadSurface.BreakpointsBetween`), and takes the surface's height there.
  - A foot corner takes the deck height at the walker too. A foot's seam can run across the
    ramp at a slant, up to 57 m along it in Luyovuppeefe, so beside the corner the walker is
    already partway up the ramp.
- **`NavClusterContent.TryCreateCursor`:**
  - Which lane is nearest is now measured from the caller's real height, not from the
    cluster's middle height (TXWTODO): measured from the middle height, 1274 of 8899 pavement
    positions near a deck took the deck lane above them.
  - The search box now spans the cluster's whole height. A box 100 m tall about the middle
    missed a walker's own lane on low ground, as in Epee, and found a deck instead.

**After** (all 70 cities):
- A walker 1 to 2 m in from a deck edge stands 0.002 to 0.296 m above the drawn deck: median
  0.150 m (the kerb), over 593,010 samples.
- Every city is still one walking network.
- 640 of 643 bridges can be reached on foot.
- For every bridge with two feet, the pedestrian A* finds a route between the pavements at its
  two feet. In most cities most of these routes go over the deck; the rest are shorter round on
  the ground.
- Pavement positions near a deck that take a deck lane more than 3 m above them: 0.
- `WalkingOverABridgeTests` covers Yelukhdidru (start city, 1 bridge), Luyovuppeefe (the slanted
  foot), Koruapis and Tipur (tunnels):
  - deck height within 0.3 m and never below the deck;
  - a route over a bridge;
  - no deck lane on a tunnel;
  - the cursor under a deck.
  Reverting the cursor fix fails the cursor test (4 and 18 snaps up). Reverting the foot height
  fails the height test (a walker 0.346 m inside the deck).

**Seen, not fixed:** 3 bridges (Jeeslufa, Amonggeeshitlu, Eesdi) stand between dead-end roads
that no walking lane reaches at all: no pavement, and no verge lane, since verge lanes cover only
the block graph's 2-core.

**Also fixed by the cursor change:** `ShippedWorldStructureTests.ADeckCanBeDrivenTo` on
Yelukhdidru@3000. Car routes reach the deck itself at 20 of 20 deck ends, up from 18: two had been
targeted onto the road underneath. This is the open point recorded in CITY-3D-OPEN-POINTS
("`TryCreateCursor` has no notion of level"), now struck through there.

**Gates:**
- xUnit: only the 53 known street-count drifts on this machine fail.
- TALE 133/133.
- bugfix passed.
- All 21 game scripts passed.
