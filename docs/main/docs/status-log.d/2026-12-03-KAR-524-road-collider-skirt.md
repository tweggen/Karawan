### 2026-12-03 — KAR-524: the ship no longer gets trapped under a ground street

- **Report** (owner, Yelukhdidru, world <234.5, 40.16, 132.5>): the ship sat 0.1 m below the
  drawn road (40.26) in a cutting (terrain 43.35) with vel.y = +16 m/s and could not rise. The
  owner had left the road onto the terrain and driven back into the cutting.
- **Cause:** ground streets in the terrain city got carriageway and junction colliders only
  0.1 m thick, with nothing under them (the terrain has no collider). The ship's body is a
  zero-height disc (HoverModule, a known bug left in place) and descends at up to 16 m/s,
  0.27 m per 1/60 s step: dropping 3 m into the cutting it passed through the slab, and from
  below its probe saw the slab's top and pushed it against the underside. Beside an embankment
  it could also pass under a road standing higher than the terrain.
- **Fix:** a ground street's (and ground junction's) collider reaches `StreetSkirt.Depth` =
  1.0 m below the road; ramps, bridges, tunnels and streets on decks keep 0.1 m, since they are
  driven under. Not a "surface above the ship → put it on top" rescue (owner: it would lift a
  ship under a low deck onto it).
- **Depth measured** over the 70 shipped cities (`StreetSkirtClearanceTests`, Perf): a tunnel's
  road is at least 2.89 m below a ground street (median 9.49), 5.06 m below a junction; a ramp
  at most 0.50 m (its foot). A ship under a street hovers 1 m over its own road, so it meets a
  skirt of depth t only for gaps in [1, 1 + t] — no sample in any city is. Gate: Depth +
  SurfaceClearance + 0.5 ≤ the generator's MinDeckClearance (3 m), and Depth ≥ two descent steps.
- **Not verified in game** (no display here). **Tests:** `StreetSkirtClearanceTests` (3 + the
  measurement). xUnit outside `engine.streets` 1418, collider/hover/junction 302; TALE 133/133.
