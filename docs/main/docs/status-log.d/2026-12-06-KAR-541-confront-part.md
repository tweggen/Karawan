### 2026-12-06 — KAR-541 (TALE S4b B-a): an NPC confronts the player

- **What:** the first work package of docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md. A
  drifter or hustler the player punches **hits back** (T1) - it turns to the player, closes in
  on the walking floor and stands at striking distance (the strike itself is B-b); one holding a
  grudge (hit by the player, trust "feared", fear ≤ 0.5) **confronts the player at the next
  meeting** within 15 m (T2). The fight breaks off when the player gets 30 m away or boards the
  ship, after 30 s, when the NPC gets too afraid, when its line of sight is blocked, or when a
  vehicle knocks it over; every end is reported (`tale.confront.ended <npc>:<reason>`) and stamps
  a two-game-hour cooldown. Live only: the DES and the scenario bake are untouched.
- **New:** `RoleDefinition.OnAssault` (drifter, hustler: `fight`; 9.1 % of a population by
  weight), `ConfrontationRules` / `ConfrontationBook`, the fifth `TaleEntityStrategy` part
  `ConfrontStrategyPart` + `ConfrontBehavior`, the T2 driver in `TaleModule`, `ConfrontEvents`;
  test verbs `test.tale.approach`, `test.tale.provoke`, `test.player.punch`;
  `models/tests/game/tale-confront.json`, and the CI runner in two parallel lanes (11 scripts,
  ~105 s locally).
- **Fixed on the way:** a route arriving asynchronously no longer cuts short a flee, recover or
  confrontation (it is resumed afterwards); a stale give-up from an inactive part is ignored.
- **Found on the way:** KAR-542 (the punch never hit an NPC - colliders centred on the feet, fixed
  in #257), KAR-544 (some NPCs stand up to a metre below the walking floor, open), KAR-543 (a
  flaky save/load lift script, open - seen twice).
- **Tests:** `ConfrontationRulesTests` (5: the T1 arithmetic, roles, grudge, one instigator and
  the cooldown, the shipped fighting roles; mutation: dropping the fear ceiling fails);
  `tale-confront.json` 8 of 8 headless; event names in `NoVerbEventLiesBelowAnother`.
- **Gates:** xUnit outside `engine.streets` 1487; TALE 133/133; the CI set 11/11 (and 10/11 with
  KAR-543's flake).
