### 2026-12-03 — KAR-519 (TALE S4-d): a fresh city starts with its rivalries

- **What:** the scenario bake exports the DES's reconciled group table (detected and authored
  groups, `Authored` kept) instead of the last detection alone, and the relations between those
  groups as they stand at the end of the run (`Scenario.GroupRelations`, by group rank; format
  version 2). The applicator carries them with each surviving group (`AppliedGroup.Relations`,
  `Authored`); `TaleManager._buildGroupTable` seeds them at populate, so the aggregates name each
  group's rival from the first NPC advance. `DesSimulation.Clock` is new.
- **Measured** on the shipped bake (`BakedGroupRelationsTests.MeasureTheShippedBakesRivalries`,
  Perf): every medium scenario carries 5–21 rival pairs (14–29 groups, 40–203 relations);
  small ones 0–1. A freshly populated Ufyo (medium/3) starts with **5 rival pairs** in 17 groups —
  the plan's gate (≥ 1). The "large" category stays off (plan D3). No scenario ends with an
  authored group: by day 365 detection has absorbed the verb-formed ones into its communities.
- **Bake:** `BakeVersions.Scenario` 6 (publish Chushi first; 1½ minutes).
- **Tests:** `BakedGroupRelationsTests` (3 + the Perf measurement),
  `ScenarioCompilerTests.TheExport_IsTheReconciledTable_WithItsRelations`. xUnit outside
  `engine.streets` 1422; TALE 133/133.
