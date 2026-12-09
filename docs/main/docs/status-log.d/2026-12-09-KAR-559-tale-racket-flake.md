### KAR-559: tale-racket flake - TALE sometimes never started; bystanders with a grudge (2026-12-09)

The game script `tale-racket` failed in CI on a docs-only PR (#271). Part 2's walk-up started
but never reached the player; the CI log had no NPC traces. Running it locally, **two game
scripts at a time as CI's two lanes do** (serial runs hide most of it), gave three different
causes. The fixes address two of them and make the third explain itself next time.

**1. A real game bug: TALE's initialisation sometimes failed (2 of ~100 runs).**
- `daynite.Controller` held `default(DateTime)` (`DateTime.MinValue`) from activation until its
  first logical frame, because the saved time is applied in a queued main-thread action.
- `TaleModule` activates in between often enough. Its catch-up population then warmed the NPCs
  up at `MinValue` ± 45 min and overflowed in `DateTime.AddTicks`.
- The exception was swallowed as a warning, "TALE: Failed to initialize", and the social tick
  was never hooked up.
- For the whole session: no NPC walked up or confronted the player, the live social rules did not
  run, and no standing was published. The first frame also wrote `MinValue` into
  `GameState.GameNow`.
- **Fix:** the controller sets its clock at activation (the saved time, or the game's start).
  `TaleModule._tryGetGameNow` treats a time before `GameT0` as unknown.

**2. A bystander with a grudge got in first.**
- Part 1 ends with the player boarding the ship, and the arriving ship knocks bystanders over.
- A fighting-role bystander then holds a grudge. In part 2 the approach driver ranks a grudge
  (within 15 m) before the racket's offer.
- That bystander fought the player, knocked them out and took a fifth of the cash. The offer came
  20 s late, and "40 paid, 60 left" failed.
- **Fix:** `test.tale.nearGang` skips a gang member with any grudge-holder within 30 m
  (`NearGangGrudgeFree`).

**3. CI's own failure** (the walk-up started but never reached the player within 30 s) was not
reproduced. The changes below make the next occurrence say why:
- **`JOYCE_DEBUG_CATEGORIES`** (`DebugFilter.ApplyOverrides`, applied after the properties) turns
  categories on or off (`-name`) for one run. `tests/run-game-scripts-ci.sh` sets it to
  `taleentity`, so CI's game-script logs now carry the NPC traces.
- **Silent gates now trace why**, under `Dc.TaleEntity`:
  - the approach driver traces why it sends nobody (when that changes) and whom it sends;
  - `TaleEntityStrategy` traces why it ignores a confront event or does not walk up;
  - `WalkUpBehavior` traces its start distance and the distance at a timeout.
- **`tale-racket`** now turns traffic off (as `tale-confront`, KAR-551). It waits 40 s for
  "talking", longer than the walk-up's own 30 s timeout, so a walk-up that gives up shows its
  reason first.

Measured in paired runs: after fix 2, 1 failure in 24, which was cause 1; after both fixes, 24
of 24 pass. `tale-confront` under the same paired load failed 2 of 12 for other reasons (a vehicle
with traffic off; a punch registering nothing): KAR-560.
