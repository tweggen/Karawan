### KAR-573: no TALE NPC stands sunk below the pavement (2026-12-13)

**Why:** the owner saw a TALE NPC ("E to Talk") sunk into the pavement with only its head
showing, near the start in Yelukhdidru; no vehicle, no fight.

**Measured** (new verb `test.tale.feet`: each visible materialised TALE NPC's feet against the
walking height of the nearest pedestrian lane - the source every routed walk takes heights from -
else the built surface, else the terrain): 155 NPCs, 3 sunk up to 0.80 m; with the travel fixed,
walking NPCs up to 1.18 m. Three causes, one under the other:

1. **Every NPC that materialised mid-walk froze where it was placed.** `TaleEntityStrategy.OnEnter`
   calls `_setupActivity()`, which cleared `schedule.IsInTransit` ("on arrival"); `SpawnInTravel`
   comes after `OnEnter`, found the NPC "not in transit" and returned - 172 of 172 transit spawns in
   one run. The NPC stood in its destination's activity in the street, made visible by the spawn's
   transform even for an indoor activity, until the activity's time ran out. Since 49cc9cf8.
   `_setupActivity(arrived: false)` from `OnEnter` keeps the transit phase.
2. **Where such an NPC was placed** was the straight chord between two entries (no road path) -
   through buildings, at a height blended between places up to 20 m apart - or a road path sample
   measured 0.46 m below the lane. It now goes onto the pavement beside the nearest pedestrian lane
   (`PedestrianRoute.OnPavementBeside`: projected onto the lane, its kerb side, its walking height).
3. **A route with no path became a straight line.** `StreetRouteBuilder`'s fallback for "start
   and end snap to the same junction" ran whenever the two cursors' lanes differed, also when the
   pathfinder found nothing: a two-lane "route" between lanes 240 to 815 m apart (21 in one run,
   all from around the start area), walked straight through the city with linear heights. It now
   applies only when the lanes share a junction (`PedestrianRoute.LanesMeet`); otherwise no route,
   and the callers stay put rather than walk more than 10 m in a straight line.

**After:** two measurements 50 s apart, 91 and 64 NPCs, none sunk, worst 0.00 m. Transit spawns:
136 start walking, 36 stay (no path), 0 freeze. Game script `tale-feet` in CI (lane B, 19 scripts);
xUnit `PedestrianPavementTests` (4) and `FeetCode`.

**A script that leaned on the frozen NPCs:** `tale-click-crowd` waits for two NPCs standing
5-12.5 m apart; the frozen mid-walk spawns had supplied them, and with them walking on it passed
3 of 5. Its `test.tale.pair` now looks for 40 s (the script's step waited 10 s of the verb's 20),
and after half of that makes the pair as declared test state, like a provoke: two ready NPCs at
that distance are held standing (`TaleEntityStrategy.HoldForTest`, 90 s). 6 of 6 after.

**Found, not fixed:** the pedestrian network around the start area (about -340, -370) has no path
to most of the city - KAR-574.
