### 2026-12-03 — KAR-518 (TALE S4-c): groups act on their relations

- **Mechanics:** `claim_trigger.group_match` (`other` / `rival` / `type:<t>`) and
  `min_age_minutes`; branch `target_group` (`rival` / `other`) and `then.group_tension` /
  `group_affinity`; location references `rival_hangout` and `request_location` (a claim carries
  the request's place on its interrupt, `ArcStack.PendingInterruptLocationId` →
  `NpcSchedule.InterruptLocationId`); the group aggregate names its top rival.
- **Content** (`models/tale/group_aims.json`): `raid_rival`, `seek_protection`,
  `answer_protection` (police, at once), `offer_protection` (a criminal group, after an hour),
  `contest_territory` (the rival answers a territory claim), `leave_group_at_war`, `make_peace`;
  `defend_territory` needs a rival; authority may resolve `protection` (live).
- **Gate** (Testbed, 500 NPCs × 365 days, on top of KAR-522): 40 rival pairs on day 365, 48
  groups; 869 raids, 9,474 protection answers by the police, 64 by criminals, 1,715 members
  leaving a group at war, 4,276 peace talks. 5.3 minutes.
- **Changed against the plan** (its §6.1): no `raid` / `peace_talk` interaction ids (branch
  effects on the relation instead); contests by the rival only; thresholds from the measured
  mood (angry, not afraid); relations half-life 7 days, affinity at a quarter rate.
- **Live CPU unchanged:** Ufyo one game day with all rules, measured alternately against master
  on a quiet machine — slice mean 0.247 / 0.257 ms (master 0.253 / 0.246), `TickEncounters` mean
  0.779 / 0.793 ms (master 0.817 / 0.795). A first measurement under load average 15-23 had read
  0.699 ms; even the rule-less variant swung fivefold then.
- **Open:** single pairs still reach tension 1.0; group anger is high.
- **Bake:** `BakeVersions.Scenario` 5. **Tests:** `GroupStoryletMechanicsTests` (7). xUnit
  outside `engine.streets` 1418; TALE 133/133.
