### KAR-580: every shipped city is one walking network (2026-12-15)

**Why:** after KAR-574, 15 of the 70 shipped cities still had walking islands: 88 pieces, 195 of
418357 pavement junctions cut off from the rest of their city.

**Measured** (shipped world "mydear", terrain, grade separation on). Each island was classed by the
roads joining its junctions to the rest of the city:
- **Road only** (13 islands, 115 junctions): a block reached only by roads with no block, and so no
  pavement, on either side. Some run through open land (Yikhree), some are the one road into a loop
  of streets (Lueesosrurre, Epee, Avu).
- **Structure and road** (3 islands, 48 junctions: Tayel ×2, Eflrombing): beside a ramp foot,
  reached otherwise only by roads with no pavement.
- **Shared junction** (2 islands, 32 junctions: Sior, Koruapis): the island and the city both had
  corners at one junction, yet no crossing joined them. The island's corner there is the mitre
  a block draws *across* a dead-end spur peeled out of the block graph (WP-O1). That corner is
  not between two adjacent arms, so the crossing lookup never found it.

**Owner decisions:**
- A road with no block on either side gets a walking lane along each side at the kerb line, at
  road height on the graded verge, joined to the pavement corners at both ends. Nothing new is
  drawn.
- Walkers may use ramps and bridges, beside the deck. That is KAR-581: no island depends
  on it any more.

**Changes** (`GenerateNavMapOperator`):
- **Verge lanes:** every road of the block graph's 2-core that no block outline runs along gets
  a lane on each side (`VergeSidesOf`). Dead-end spurs are excluded, because they stand inside a
  block that goes round them. The lane's corners are the section corners the crossings look up,
  so crossings reach them and a block corner already there is shared.
- **Filed corners in the ring:** a corner filed under a junction that the arm-order lookup does
  not hold goes into the crossing ring, in the sector between the two arms its angle falls
  between (`WithFiledCorners`). With no such corner the ring is unchanged.

- **Verge corners are for walking, not standing:** no block floor is drawn under a verge corner.
  It is marked `NavJunction.OnVerge`, which `NavJunction.Between` carries to the points a long
  lane is split at. `SpatialModel` takes no stand corner from it, and snaps no door onto a lane
  that runs only along a verge. Without this, `TaleStandHeightTests` found 4-12 street stand
  corners per city with no floor under them.

**After:**
- All 70 cities are one walking network each (master: 15 split).
- Pedestrian lanes 1,137,236 → 1,153,790 (+1.5 %).
- `PedestrianNetworkConnectivityTests` follows the network of one city per cause (Yelukhdidru from
  the start, Sior, Yikhree, Lueesosrurre, Tayel), and pins the ring rule.
- `CrossingAtARampFootTests` counts re-baselined:
  - The verge corners add crossings.
  - A crossing that now runs to a mitre corner is no longer counted, because the test counts only
    crossings between two section corners.

**tale-feet's floor:** the check took the nearest lane's height as the floor. Near a block corner
a walker keeps up to 2 m in from the kerb, so the other edge's lane can be nearer. Where the two
edges climb differently, NPCs walking their own sloped lane read 0.28-0.47 m "sunk" against the
flat one, while the built surface was only 0.06-0.21 m above them. This caused the occasional
tale-feet failure since KAR-574. The floor is now the lowest lane within 2.5 m
(`TestVerbs.LowestLaneFloor`). An NPC is sunk only if it is below every lane it could be walking.
The lanes are queried 50 m wide and filtered in plan. `NavClusterContent.GetLanesNear` cuts its
box at the cluster's mid height (its TXWTODO), so a 2.5 m box missed lanes more than 2.5 m off that
height, and the first try still read 0.31-0.48 m "sunk". After the fix, 8 of 8 traced runs read
worst 0.00, none sunk.

**Seen, not fixed:** a verge lane interpolates between its two junction heights. The road beside it
is flat, ramp, flat (`RoadSurface`), and where it climbs the verge lane can stand off it by the
grade times a junction cap's reach.
