### 2026-11-30 — KAR-515: NPCs who would ask the player for something carry a marker

- **What:** `nogame.modules.tale.RequestMarkerModule` puts a small "!" over every materialised NPC
  for which `TaleManager.FindPlayerOffer` returns an offer — the same call the conversation makes
  when it opens (TALE S3), so a marked NPC is one that asks. Amber for a low-stakes request (food,
  a lift home), red for someone in trouble (the trust-gated lift). Hidden while a request quest
  runs (then nobody asks). Visible up to 40 m, refreshed about once a second. Property
  `nogame.tale.requestMarkers`, on by default.
- **Shared:** the label bookkeeping (one label per NPC id, removed with the NPC) moved out of the
  TALE debug overlay into `nogame.tools.NpcLabels`, which both use.
- **Related, not here:** KAR-514 (show the benefit when a request is offered) and KAR-513 (accept
  key consistency, the lift passenger's lines, following the player, a visible timer).
- **Tests:** `RequestMarkerTests` (2: property declared and on; the marker asks FindPlayerOffer
  like the conversation and is hidden during a request quest). xUnit outside `engine.streets`
  1376 green; TALE 133/133.
