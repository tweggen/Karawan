### KAR-551: tale-confront was flaky because a fight could never end (2026-12-08)

The game script `tale-confront` failed at random, locally and in CI. Measured over repeated
headless runs with `TaleEntity` traces: part 4 failed 6 of 8 runs. After the fixes below,
**12 of 12** runs passed (and 19 of 20, 11 of 12, 12 of 12 at the intermediate steps; each
remaining failure measured and named below).

**Cause (a game bug, not the script):**
- A backup that had been walking somewhere when it joined broke off at the ship like the
  instigator. Its give-up resumed its walk, whose route arrives asynchronously.
- When the route came back, `TaleEntityStrategy._triggerUnlessInterrupted` saw the confront
  part still active and deferred the walk "until the interruption ends" (KAR-541). But the
  interruption had already ended: nothing came afterwards. The NPC stayed in the ended confront
  part for good - frozen, and `tale.confront.ended` never fired.
- The same path hangs an NPC after flee or recover when what it resumes is asynchronous.

**Fix:** the deferral holds only while the interruption runs. `GiveUpStrategy` marks the part
that ended (`_endedInterruption`); an arrival for that part is taken; the next interruption
(`_capturePreInterruptStrategy`) clears the mark. Bugfix-suite test
`KAR-551: an ended interruption takes the walk it resumes, ...` - fails without the guard
("it stays in the ended part").

**Also fixed, found on the way:**
- **A fight was culled exactly where it would break off.** `ConfrontStrategyPart` and
  `WalkUpStrategyPart` set `Behavior.MaxDistance` to their own break-off distance (30 m), and
  `BehaviorSystem` stops calling `Behave` from `MaxDistance` on - so a fighter 30 m or more from
  the player (a backup joins from up to 25 m beside the instigator) was never called again: it
  never ended and turned invisible. Both now use `short.MaxValue`; the same bugfix test checks it.
- **The headless game lost the end of its log.** `ConsoleLogger` drains on a low-priority thread,
  30 lines per 100 ms, and the process exited with the rest unwritten - with traces on, the last
  minute (the part that says why a run failed). `Logger.Flush()` now runs before every headless
  exit (`DesktopMain`, `TestDriverModule`).
- Traces (category `TaleEntity`): a confrontation's start distance, a missed punch in a fight
  (distance, angle), the confront behaviour going in or out of range, and a vehicle or a foreign
  weapon ending a fight.
- **A passing NPC car ended a scripted fight.** Any vehicle touching an attacker ends its fight
  as `crash` (KAR-541, game behaviour, kept). Measured with the new trace: in 1 of ~25 runs an NPC
  car - not the player's - hit the attacker of part 2 right after the first punch, so the script's
  wait for the second hit timed out. New test verb `test.world.traffic off` (reports
  `test.world.trafficStopped "<removed>"`): the car spawner's densities go to 0 and every living
  car is terminated through its spawn operator (`SpawnController.TryGetSpawnOperator`,
  `TerminateCharacters`, which keeps the spawn counts right) - ~100-115 cars per run.
  `tale-confront` uses it; `tale-racket` has the same exposure and does not yet.

**Seen once, not reproduced (in the 32 runs after it):** part 2's attacker started its fight 100.2 m
from the player although the verb had just walked the player to 8 m of it; with nothing in sight
it broke off as `blocked`. The provoke verb now traces both positions and how many materialised
entities carry the NPC's id, so a recurrence explains itself.

Debug categories come from `models/nogame.properties.json` (Props), not `--setting`.
