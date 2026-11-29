### 2026-11-29 — KAR-511: the E that opens a conversation no longer chooses in it

- **Symptom (owner):** talking to an NPC flickered; with E auto-repeat a choice menu appeared and
  closed at once.
- **Cause:** E opens a conversation as `<interact>` (`ANearbyBehavior`), and
  `Narration.InputPartOnInputEvent` took `<interact>` — and the raw key "e" — as select. The same
  press or its auto-repeat advanced the first line or chose option 1 before it could be read; on
  a request NPC (TALE S3) that is "I'll get it." / "Get in.", accepting a request unread.
- **Fix:** `NarrationSelectGate` — a select counts only once the select key (`<interact>`, space,
  enter) was released since the node appeared; the held state is tracked even while no
  narration runs, since the opening press comes first. One press chooses once. A press 3 s after
  the node appeared counts anyway, so a swallowed release cannot hang a conversation. The raw
  "e" is dropped: `<interact>` comes from the scancode bindings (and the raw letter was wrong on
  AZERTY anyway). Number keys still choose directly.
- **Tests:** `NarrationSelectGateTests` (4). xUnit 2394 + the 26 known KAR-461 failures; TALE 133/133.
