### 2026-12-05 — KAR-529: a click on a TALE NPC's prompt talks to that NPC

- **Symptom (measured headless):** with two TALE NPCs in range, clicking the prompt that shows -
  the best candidate's - started the conversation with the *other* NPC in 3 of 4 runs ("clicked
  NPC 272's prompt, the conversation is with NPC 55"). Touch players click; E was unaffected.
- **Cause:** `ANearbyBehavior.ActionEvent` was `"{Name}.action"` - the same for every TALE NPC -
  and its subscription has no distance selector. The click pushed that shared event, every NPC in
  range was subscribed, and the first one (the NPC that came into range earliest) handled it and
  marked it handled. (Not "every NPC reacts", as the ticket first guessed: `OnAction` marks the
  event handled, so exactly one does - the wrong one.)
- **Fix:** one action event per behaviour (`"{Name}.action.{n}"`); the prompt's click factory and
  the subscription use it, so a click reaches its own NPC. Shops and the niceday NPCs share the
  base class and get the same fix.
- **Test:** `models/tests/game/tale-click-crowd.json` (new verbs `test.tale.pair` - A alone in
  range, then the player beside B - and `test.tale.click`, a finger on the prompt that shows):
  before the fix 3 of 4 runs failed, after it 5 of 5 pass; now in the CI set (10 scripts, 160 s
  locally). `TestVerbsTests` +1.
- **Gates:** xUnit outside `engine.streets` 1482; TALE 133/133; the CI set 10/10.
