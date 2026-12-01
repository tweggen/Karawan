### 2026-12-01 — KAR-517 (TALE S4-b): tension and affinity between groups

- **What:** `GroupRelations` (per cluster, in `ClusterSocialState`, saved) holds tension and
  affinity per pair of groups. `TaleSocialRules.ApplyEncounterConditionals` takes the encounter's
  place, interaction type and trust delta (`GroupRelationRules.EncounterContext`; the DES passes
  it, live carries it through `TickEncounters`' callback and the encounter queue) and, when
  members of two groups meet at either group's hangout, adds |delta| × the type pair's factor to
  tension (hostile) or delta to affinity (friendly). Both halve every 3 game days, computed from
  the time since the last change, so neither driver needs a daily hook. Factors: criminal ×
  patrol 2, criminal × trade 1.5 (`tension` in `nogame.group-types.json`, mirrored in Chushi,
  TestRunner and the tests, checked). Aggregates carry the hangout and the highest tension, so
  `group.tension_max` / `group.has_rival` work.
- **The DES keeps group ids** through its 30-day detection with live's reconcile step, now shared
  as `RuntimeSocialEvolver.Reconcile` (GroupMatching; authored groups survive; a dissolved
  group's relations go). Its social metrics read that one table. Groupmates meet at their
  hangout in the DES too (one rule, `GroupAggregates.ModalHangout`).
- **The bake changes on purpose** (plan D4): `BakeVersions.Scenario` 2 re-bakes every scenario.
- **Measured** (Testbed, real config): 200 NPCs × 365 days — master 29.5 s, 150,690 encounters,
  5 groups; S4-b 26.1 s, 184,708 encounters (+22 %: groupmates meet at the hangout), 12 groups,
  16 relations, highest tension 0.19. 500 NPCs × 90 days — 53 s, 19 groups (6 criminal), 10
  relations, highest 0.37 (criminal × social). No rivals yet: that is S4-c's content.
  Ufyo one game day with encounter rules: background slice mean 0.255 ms (master 0.256),
  `TickEncounters` mean 0.823 ms (master 0.821).
- **Testbed** prints the relations at the end of a run.
- **Tests:** `GroupRelationsTests` (12), the mirror test checks the factors. xUnit outside
  `engine.streets` 1407; TALE 133/133.
