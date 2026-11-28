### 2026-11-28 — KAR-509: an NPC with a NaN position crashed the interact key

- **Symptom (owner, Windows):** pressing E threw `ArithmeticException` in
  `SubscriptionManager.Handle`: the "E to talk" subscribers are sorted by distance, one NPC's
  distance was NaN, and `Single.Sign(NaN)` throws.
- **Root cause:** `SegmentNavigator._prepareSegment` divided by the segment length. A route with
  two consecutive waypoints at one position — `StreetRouteBuilder` joins the walker's own
  position, the lane waypoints and the destination without removing duplicates, and since
  KAR-482 NPCs stand on pedestrian lane ends — gives a segment of length 0; a frame ending on it
  set the position to 0/0 and the forward direction to NaN, and the NPC stayed NaN. Reproduced
  by `SegmentNavigatorZeroLengthTests` (a duplicate mid-route went NaN at frame 79).
- **Fixes:**
  - The navigator keeps the previous direction on a segment shorter than 0.1 mm and puts the
    walker at its end (the root cause; NPCs, traffic and the intercity line share it).
  - The subscriber sort compares with `SubscriptionDistances.Compare`: a non-finite distance is
    farthest, in a consistent order — the dispatch can no longer throw on one bad subscriber.
  - `ANearbyBehavior` treats an NPC with a non-finite position as out of reach and warns once,
    naming the entity, so any other source of NaN poses shows up in the log.
- **Tests:** `SegmentNavigatorZeroLengthTests` (2), `SubscriptionDistancesTests` (2). xUnit 2386 + the
  26 known KAR-461 failures; TALE 133/133.
