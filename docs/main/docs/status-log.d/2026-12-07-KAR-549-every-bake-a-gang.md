### KAR-549: every city has a gang - every scenario bake ends with a criminal group (2026-12-07)

**Problem.** The S4b racket (KAR-548) never happened in the start city: cluster 0 had no
criminal group.

**Cause (measured).** A city takes its social structure from one baked 365-day scenario.
`ScenarioSelector.Pick` takes the category nearest the city's NPC count (`medium` for every
shipped city while `large` is disabled) and the variant `clusterIndex mod 8`, so cluster 0
always gets `medium/0`. Three of the 13 bakes had ended without a criminal group:
`medium/0`, `medium/3` and `small/2`. Every city drawing one of them (index mod 8 = 0 or 3)
had no gang, no racket and no criminal group storylets. The members' means stayed above the
typing thresholds (wealth > 0.3, morality > 0.4), so runtime evolution did not make one either.

**Fix (owner decision, 2026-12-07: every bake has a gang).**
- `ScenarioCompiler.CompileInMemory` repeats a run that ends without a `criminal` group with
  the next simulation seed (`seed + attempt * 100000`, clear of every other variant's seed),
  up to `MaxGangAttempts` = 8, and warns if none succeeds.
- The scenario keeps its requested `Seed` (identity, file name) and records the run's
  `SimulationSeed` (new field; 0 in older bakes).
- `BakeVersions.Scenario` 6 → 7 (re-bake).

**Measured after the re-bake.**
- All 13 scenarios hold 1-3 criminal groups.
- Retries: `medium/0` took four runs (seed 320000; 18 groups, 1 criminal),
  `medium/3` and `small/2` took two runs each.
- The other 10 scenarios decode identical to before.
- The whole bake took 2 min 44 s.

**Tests.**
- `ScenarioGangTests`:
  - the gang check;
  - retry seeds never hit another variant;
  - the scenario keeps its seed and records the run's;
  - Perf: every shipped scenario holds a gang.
