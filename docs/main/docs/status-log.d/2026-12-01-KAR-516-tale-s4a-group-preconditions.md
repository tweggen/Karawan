### 2026-12-01 — KAR-516 (TALE S4-a): a group's state, and storylets that test it

- **What:** `engine.tale.GroupAggregates` reads each group from its members: size, mean wealth,
  fear, anger, morality and reputation, authority and trader ratios, its type, and (from S4-b)
  its highest tension. Storylets test it with `group.*` preconditions — `group.size`,
  `group.wealth_mean`, `group.fear_mean`, `group.anger_mean`, `group.morality_mean`,
  `group.tension_max`, `group.type` (string), `group.has_rival` — through an `IGroupView` the
  shared `TaleSocialRules` hold and pass to `StoryletSelector` (one selector serves every
  cluster, so the view is keyed by cluster and group id). The DES refreshes it at each day
  boundary, after the day's resolution and any detection; live after each re-detection and at
  populate. No storylet uses it yet (S4-c).
- **Classification:** `GroupTypeRegistry` classifies from the same aggregation, with its old
  defaults and arithmetic; the two count fields nothing read are gone.
- **Load errors (plan D6):** an unknown `group.*` key, a precondition value that is not an
  object (`desperation_min` / `morality_max` stay numbers, `group.type` a string) and an unknown
  `location` now fail the file; `LoadFromAssets` logs the reason as an Error (it used to list the
  file only). `prepare_arrest`'s `"tags": ["evidence_found"]`, which the parser always dropped,
  is deleted — no change in behaviour. `NpcLookup` on the rules is wired for S4-c's claim
  matching.
- **Bake:** the 13 shipped scenarios baked from master and from this branch are byte-identical.
- **Tests:** `GroupPreconditionTests` (16). xUnit outside `engine.streets` 1395; TALE 133/133.
