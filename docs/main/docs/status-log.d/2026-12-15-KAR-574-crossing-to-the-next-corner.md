### KAR-574: a crossing runs to the next pavement corner there is; the start area joins the city (2026-12-15)

**Why:** KAR-573 found routes from the start area of Yelukhdidru (about -340, -372) returning no
path to anywhere 240-815 m away. Those NPCs stood still, and NPC 121 floated (KAR-578).

**Measured** (shipped world "mydear", terrain city, grade separation on,
`GenerateNavMapOperator.ContentOf` per cluster):
- Yelukhdidru's walking network had 290 pavement junctions in two pieces: 284, and the 6 of the
  triangular block 47-48-88 where the player starts.
- Every road around that triangle has the open land outside the city on its other side. A crossing
  is built per arm between the two pavement corners flanking it. On those arms one corner does not
  exist, so the crossing was dropped. With every crossing out of the triangle dropped, it was an
  island.
- 42 of the 70 shipped cities had such a split: 126 pieces, 578 of 418297 junctions off the
  largest piece of their city.

**Change:** at a junction of three or more arms, the crossings join each pavement corner that exists
to the next one that exists around the junction (`GenerateNavMapOperator.CrossingsAround`). Where
a corner is missing, the walker crosses both carriageways, from the corner before it to the corner
after it. Where every corner exists, the crossings are exactly the old ones (one per arm).

**Second change, needed by the first:** once the triangle's NPCs had routes, `tale-feet` caught
two of them 0.5 m and 0.95 m below the junction they crossed. A route was the walker's position,
then the far end of each lane the A* found. The A* starts at the junction of the walker's lane
nearest it, so that junction was never a waypoint. The walker went straight from where it stood
to the far end of the first lane, cutting the corner at a blended height (from 32.44 inside the
triangle to 34.19 at the next block). This bug predates KAR-574, but along a straight pavement
it did no harm.

`StreetRouteBuilder` now adds that junction as a waypoint when the path turns there
(`PedestrianRoute.JoinWaypointFor`). It adds none when the path goes on along the walker's own
lane, so a walker between two junctions does not turn back. Tested in `PedestrianRouteJoinTests`.

**After:**
- Yelukhdidru is one network of 290, and the start junction reaches all of it over directed lanes.
- World-wide, 15 cities are still split (88 pieces, 195 of 418357 junctions).
- `PedestrianNetworkConnectivityTests` (xUnit) pins the corner rule and the start city's
  connectivity. On master's crossing loop it fails: 6 of 290 reached.
- `tale-feet`: 23 of 24 local runs found no NPC sunk; master passed 6 of 6. The one failure (run
  without trace categories) fell at the second measurement and does not say which NPC sank. In two
  passing runs the worst were -0.30 and -0.28 (the limit is 0.3): NPCs walking the triangle's
  sloped pavement 2.5 m from its corner (-305, -302). There the check measured them against the
  flat junction lane next to it (34.20), while the built surface was only 0.06-0.21 m above them.
  Before this change those NPCs had no route and stood still. That corner is the likeliest cause
  of the failure, and `tale-feet` may now fail there now and then.

**Seen, not fixed** (KAR-580):
- The remaining islands have other causes. Tayel's two islands (34 and 8 junctions) are blocks
  reached only over a ramp or bridge, which carry no pavement by design.
- Yikhree's triangle hangs off the city by roads through open land, which have no pavement on
  either side.
- Akhvip and Akika were not inspected.
