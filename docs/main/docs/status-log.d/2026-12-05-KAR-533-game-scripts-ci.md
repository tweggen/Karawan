### 2026-12-05 — KAR-533 (headless game H-c, part 1): game scripts in CI

- **What:** a CI job `game-scripts` builds the game and runs `tests/run-game-scripts-ci.sh`
  headless on every push and PR: startup-smoke, world-gen-smoke, narration save + restore,
  test-verbs-smoke and the new `models/tests/game/request-food-delivery.json` - a TALE NPC asks for
  food, the player accepts, fetches it and brings it home, the quest reports
  `quest.request.ended success`. ~75 s for the set locally; logs uploaded on failure. This closes
  the qualification hole of KAR-528 for quests and dialogues.
- **Mutation-checked:** with the delivery's completion removed (`_end(true)` at the destination)
  the set fails at that step.
- **Also:** the request quest reports its outcome (`quest.request.ended success|failed` -
  `quest.deactivated` carries only the id); `test.tale.need` and `talkTo` consider walking NPCs
  (`TaleWalkBehavior.TriggerAction`; a lift needs an NPC in transit, and "in transit" is never
  faked - only the property part of a need is) and prefer NPCs inside the player's fragment.
- **Not yet in CI:** `request-lift-passenger.json`. It passes (~20 s) when the nearest walking NPC
  is east of the start and fails when it is north, where the jump loads a populated neighbouring
  cluster: ~9000 queued actions, the conversation frozen for over a minute (KAR-536), twice an
  unhandled `IndexOutOfRangeException` in spawn code killing the game (KAR-535). Found on the way
  and fixed: KAR-534 (hull assertion, #245). The save/load-during-the-lift scripts follow with
  the lift.
- **Gates:** xUnit outside `engine.streets` 1470; TALE 133/133; the CI set headless 6/6.
