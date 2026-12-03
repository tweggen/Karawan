### 2026-12-03 — KAR-520 (TALE S4-e): rivalries for the player; TALE S4 done

- **Standing:** `PlayerStandingLevel.Measure` counts rival groups — a group the player stands
  "connected" with that has a rival (tension ≥ 0.5) the player also has standing with. One
  rivalry with both sides known gives 2, entangled's enter count, so entangled is reachable.
- **Dialogue:** props `npc.group_rival_name`, `npc.group_at_war`; an `at_war` branch ("Stay away
  from {rival}. We are not on good terms.") in the generic, routine, drifter, worker and merchant
  scripts, after any offer.
- **Debug:** the TALE overlay shows the group's top rival and tension ("vs g9 Name 0.64"); the
  TALE panel lists the group relations; the social metrics gain `rival_pairs`, `allied_pairs`,
  `mean_tension` (DES and live; live copies the relations under its lock).
- **Acceptance** (`LiveRivalryAcceptanceTests`, the live path as S2b's): hostile meetings at a
  hangout make rivals, the aggregates name them, the shipped `raid_rival` gate holds for the
  poorer gang, and the player known to both sides counts two rival groups.
- **TALE S4 is done:** the plan moved to `docs/tale/plans/done/`; the roadmap's §S4 notes it.
- **Tests:** `RivalriesForThePlayerTests` (4), `LiveRivalryAcceptanceTests`, `ConversationOfferTests`
  (+5). xUnit outside `engine.streets` 1432; TALE 133/133.
