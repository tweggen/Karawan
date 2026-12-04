### 2026-12-04 — KAR-531 (headless game H-b): the player's verbs for game scripts, and what the game reports

- **What:** `nogame.testing.TestVerbsModule` (inert without a test script) carries out injected
  events - `test.player.teleport`, `test.player.mode` (→ `test.player.inMode`), `test.tale.need`
  (→ `test.tale.needs`), `test.tale.talkTo` `offer:`/`role:`/`npc:` (→ `test.tale.talking`),
  `test.quest.arrive`. The game reports `quest.request.phase`, `quest.request.passenger` and
  `tale.npc.held`/`released` (via new `TaleManager.NpcHeld`/`NpcReleased`). A verb that cannot be
  done pushes `test.fail`, and `TestDriverModule` fails the script at once. The conversation starts
  through `TaleConversationBehavior.TriggerAction()` on the one chosen NPC, never through the
  shared action event; quest goals carry a `QuestGoal` component naming their quest.
- **`models/tests/game/test-verbs-smoke.json`:** a food delivery from offer to the handover point,
  headless, ~27 s, 3 of 3 runs green.
- **Measured on the way:**
  - A new game's NPCs have no needs: hunger 0.002–0.08 around the start against `food_delivery`'s
    0.35; 0 of 71 NPCs ready to talk offered anything. Hence `test.tale.need`, which refuses what a
    test cannot make up honestly (trust gate, in transit, desperation). Whether players should meet
    offers at the start is a tuning question for the S5 density target, not settled here.
  - 3 s after kickoff the ship is still being set up and `MainPlayModule` rejects a switch; the mode
    verb waits for the player to settle.
  - `SubscriptionManager` delivers an event to the subscribers of every *prefix* of its path: a
    reply `test.player.mode.done` reached the `test.player.mode` handler and looped forever inside
    one event pass - events kept being handled, no frame went past it. Replies now lie outside
    the request's path, handlers take only their exact type, and `TestVerbsTests` fails if a verb
    event lies below another (mutation checked).
  - Event handlers already run on the logical thread; queueing a verb through
    `QueueMainThreadAction` made it wait behind 500–700 actions while a cluster generated.
  - It found KAR-532 (a building hull without volume aborting the debug game), fixed separately.
- **Tests:** `TestVerbsTests` (22: parsing, selector, need value, honest needs, no event below
  another).
- **Gates:** xUnit outside `engine.streets` 1467; TALE 133/133; startup, world-gen,
  narration save/restore and test-verbs-smoke headless all PASS.
