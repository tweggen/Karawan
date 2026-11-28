### 2026-11-28 — KAR-506 (TALE S3-c): the request quests — delivery and lift

- **What:** `nogameCode/nogame/quests/Request/`.
  - `RequestQuestModule` holds the accepted `PlayerRequest` for the quest factory (which takes no
    payload) and owns the creator; it depends on `HelloFishmongerModule`, so creator ids keep
    their registration order (saves store them).
  - Quest `nogame.quests.Request.Quest` (registered in `NarrationBindings`): phases pickup →
    deliver, each a `GoToStrategy` marker for a car (`ToLocation`, shown only while followed);
    the diner shows the Eat icon. One request quest at a time (plan D4).
  - Reaching the delivery point → `TaleManager.CompletePlayerRequest` →
    `DeactivateQuest(isSuccess: true)`. The deadline (checked about once a real second in game
    time) or **Give up** → `FailPlayerRequest` → `DeactivateQuest(isSuccess: false)`, the first
    caller of the failure path ("Missed"). Ends exactly once.
  - `RequestQuestData` (persistable) carries the whole request and the phase; the creator
    rebuilds the strategy after a load.
  - Quest log: `canGiveUp` in `getQuestList`, `giveUpQuest(id)`, and a **Give up** option next to
    Follow/Unfollow in `models/menu/menu.xml` (request quests only).
  - The lift (`lift_home`) uses the same quest: pickup where the requester stood when it asked,
    then its home. It does not show the NPC boarding; it keeps walking home.
- **Not verified in a running game yet:** nothing starts the quest before S3-b's conversation,
  and neither the TestRunner nor a desktop run without a session reaches the root scene. First in-game
  check with S3-b; the owner's check is S3-e's.
- **Tests:** `RequestQuestDataTests` (5): request ↔ quest data, save/load with the phase,
  deadline, titles. xUnit 2362 + the 26 known KAR-461 failures; TALE 133/133.
