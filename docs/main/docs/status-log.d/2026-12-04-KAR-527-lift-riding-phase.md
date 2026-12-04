### 2026-12-04 — KAR-527 (lift passenger L-c): the passenger rides along

- **What:** a lift (`"quest": "lift"` in the registry: `lift_home`, `help_request`) now carries
  its passenger (docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md §2.3). `RequestQuestData.IsLift`
  (saved; an older quest loads as an ordinary request) starts it in the deliver phase. Once the
  conversation that offered the lift has ended - the strategy polls
  `TaleNarrationBindings.Session` - the requester is held where its entity stands (L-a) and the
  stand-in (L-b) appears there and follows the player.
- **The handover** (`PassengerHandover`, on its own frame hook because the quest has ended): at
  the destination the stand-in walks to the entry (≤ 6 s), the NPC is released there, and the
  stand-in goes once the real entity exists (≤ 2 s) — no gap, no double. Failure or give-up:
  released where the stand-in stands (or beside the player if it was in the ship), no location.
  The passenger's line ("That's me. Thanks for the lift." / "I'll walk from here.") shows under
  the completion toast.
- **Save and load:** the restored quest holds again before TALE registers the schedule and spawns
  the stand-in once it is there, beside the player. `RequestQuestModule` releases a held NPC that
  has had no request quest and no handover for 10 s of real time. A quest that disappears without
  ending (new game) removes its stand-in.
- **Deviation from the plan:** no TestRunner script — the TestRunner does not activate the root
  scene, so the quest entity and the conversation are, as in S3-e, the owner's in-game check. The
  orphan check lives in `RequestQuestModule`, not the spawn operator, which since L-a never sees a
  held NPC.
- **Tests:** `RequestQuestDataTests` (+2). xUnit outside `engine.streets` 1442; TALE 133/133.
