### 2026-12-05 — KAR-537: a save made during a quest loads again

- **Symptom:** found by the KAR-533 lift save/load scripts, reproducible: loading a save made
  during a request quest killed the game 3 s after start - `KeyNotFoundException '514'` in
  `CreatorRegistry.GetCreator`, from `EntitySaver.LoadAll`, unhandled in a thread-pool task.
- **Measured:** creator ids were handed out in registration order and stored in the save. In the
  session that saved: taxi 512, fishmonger 513, request quest 514. In the session that loaded only
  the taxi's creator existed when loading began - the other two modules activate with the root
  scene, after it. A test (`TheChaseCreatorRegistersAfterTheTaxis`) even pinned the module order to
  keep the taxi at 512.
- **Fix:**
  - A creator's id comes from its type's full name (`CreatorRegistry.StableIdOf`, FNV-1a into
    512..65535); a collision is refused at registration, and `CreatorIdTests` scans the code base
    for every `ICreator` so a colliding newcomer fails there.
  - `GameSetup` registers the taxi, fishmonger and request creators before any load
    (`CreatorRegistry.Ensure<T>`); the modules get the same instances and no longer unregister.
  - An unknown creator id at load is an error in the log and the entity loads without its
    creator, not an exception.
  - Two follow-ups the same scripts found: the restored request quest ticked before the TALE
    module existed and `I.Get<TaleManager>` threw on the logical thread - it now waits for TALE;
    and its hold was reported only once the module had subscribed, which after a load came a
    frame too late - `RequestQuestEvents.EnsureReporting` is called by whoever holds first.
- **Old saves:** development saves made before this lose their quests (the ids changed) - logged,
  no crash, no migration, as decided for player trust.
- **Evidence:** headless, save during the lift and load in a second process: 3 of 3 green (held
  again, stand-in recreated, the ride ends with success and the handover). `CreatorIdTests` (3).
- **Gates:** xUnit outside `engine.streets` 1480; TALE 133/133; the CI game-script set 6/6.
