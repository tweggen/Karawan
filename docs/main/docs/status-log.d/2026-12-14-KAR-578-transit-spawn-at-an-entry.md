### KAR-578: a mid-transit NPC with no road path is spawned at an entry, not in the air (2026-12-14)

**Why:** KAR-577 found NPC 121 standing 4.7 m (CI) and 11-18 m (locally) above any floor near
(-85..-95, -426) in the start city. It sank under a deck when it walked up to the player.

**Measured (probe traces, since removed):**
- A TALE NPC spawned mid-transit gets the chord position (`NpcSchedule.PositionAt`): a straight
  line between its two entries, at a height blended from both.
- KAR-573 replaces it with a sample on the road path, or else with the nearest pedestrian lane
  (`_onPavement`). For NPC 121 both failed. There was no route (its network is cut off, KAR-574),
  and no pedestrian lane within the cursor's reach (about ±50 m, the longest lane).
- In one run, 13 of 172 in-transit spawn positions got no cursor. They lay 70-280 m from the
  nearest pedestrian lane, because the chord crossed ground with no pedestrian network.

**Change:** when neither a road path nor a pavement is found, the NPC spawns at the entry of the
nearer end (`NpcSchedule.NearerTransitEntry`: the source in the first half of the transit, the
destination in the second). An entry is a place someone can stand. Measured 10 s after spawning,
within 120 m of the player: 36 entries, 24 within 0.5 m of the floor and none more than 0.8 m off.

**After:** in four `tale-confront` runs, `provoke` met no floating NPC. Before the change it met one
in every run (NPC 121); NPC 121 now spawns at its entry (-107.5, 19.7, -430.9).
`NearerTransitEntryTests` (xUnit).

**Seen, not fixed:**
- `PlayerApproach.StandsOnNothing` (KAR-577) measured far from the player can see no collider
  and fall back to the terrain height (one NPC read 34 m "above" a floor of 2.2, then fought
  normally once the player was there). A walk-up is always near the player, so the game check is
  unaffected; the test verbs' side search may skip such a far NPC.
- Near the start area, 15 of 30 road-path or pavement spawn positions measured 1.1-2.7 m below
  the floor probe. Above the probe's start, that floor can only be the terrain fallback. Not
  investigated.
