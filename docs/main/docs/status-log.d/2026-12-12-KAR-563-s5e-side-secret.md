## 2026-12-12 — TALE S5-e1b: the secret of taking sides, and the traitor (KAR-563)

Owner D5: the cost with the rival comes only if it finds out; owner, 2026-12-12: a player found
out is a traitor, and the rival's fighters come after them. Plan §11.5 of
`docs/tale/plans/proposed/TALE-S5-SURFACING.md`.

**Built.**
- Paying a take-sides ask stamps `player_fact.sided_day` on the asker (saved with it).
- `TaleManager._sideLeak` in `TickLiveSocial`'s encounter loop: a member of a group whose asker
  holds a secret (within 7 game days) meets a member of a group at war with it, and the deed leaks
  with `LeakChance` 0.5 - its own seeded source, drawn only when such a meeting finds a secret.
- `TaleManager.FoundOut`: every rival member who knows the player gets new interaction
  `sided_against_us` (−0.25, anger +0.1, fact, a day's cooldown); the secret is cleared (one deed,
  found out once); `SideFoundOut` → game event `tale.side.foundOut`. Retold as heard fact
  `takes_sides`; dialogue node `sided_against` in all seven scripts, before any offer.
- **The traitor is hunted:** `ConfrontationRules.HoldsGrudge` counts `sided_against_us` while the
  NPC's trust is below 0.30 (fighting roles, fear ceiling as before). Not the hit's 0.05: −0.25 takes
  a 0.35 friend to 0.10, which would never reach it.
- Verbs `test.tale.war <asker> <rival>` (declared war: two authored groups of peaceful NPCs at
  tension 1.0, the player known to each side), `test.tale.side`, `test.tale.leak`; pane node
  "Secrets", overlay tag `secret`. Game script `tale-sides.json` (CI lane B): the asker walks up to
  the Entangled player, the player pays 60, the deed leaks, and a rival member says it knows.

**Measured** (`SideLeakPerfTests`, Perf; Ufyo 4095 NPCs, baked medium/3, 7 live days, 8 wars, one
deed per group):
- With one asker holding the secret, only 13 % of askers ever met a rival member - so **the group
  holds it** (the plan's §11.9 fallback): deeds found out within 7 days at chance 1 / 0.5 / 0.3:
  62 % / 50 % / 12 %. `LeakChance` = 0.5 (target about half). Eight wars is a small sample.
- **All 8 baked wars fall below tension 0.5 within 7 live days** (5/8 after day 1, 0/8 after day
  7): tension decays (half-life 7 days) and is barely renewed live; members of two warring groups
  meet in only half the wars, almost all on the first day. Logged on KAR-553 (conflict rate) - it
  also limits how often anyone is asked to take sides.

**Gates:** xUnit 2681 pass, 53 fail (the known `engine.streets` set, as on master; `TakingSidesTests` now 27); TALE 133/133; bugfix pass; game scripts 15/15, and `tale-sides` 3 more runs, all passing.
