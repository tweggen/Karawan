### KAR-597: `test.world.traffic off` really stops traffic now; the camera script waits for the camera (2026-12-17)

**What.** `tale-fight-down` failed once: a stopped NPC car (`car3`) touched the fighter, which
ends a fight as a crash (KAR-551). The script had turned traffic off.

- **Measured.** The verb removed the living cars (120 in `walk-health`) and set the car densities
  to 0. A sweep every 0.5 s afterwards then found about 89 *new* cars per sweep, in every
  traffic-off script. Traffic was never off: the spawner refilled what the verb removed.
- **Cause.** `car3.SpawnOperator` computed each fragment's `Min/MaxCharacters` once, on first
  sight, and cached it. `_areParametersDirty` was set on a property change but never read. A
  density change therefore reached only fragments loaded later. This is the likely source of the
  car contacts in fight scripts and of KAR-596's parked-car scrape.
- **Fix.**
  - On a density change, `car3.SpawnOperator` recomputes the limits of every fragment it knows.
  - Its termination cleanup skips an entity that is already gone, because the spawn controller
    and the verb may both terminate a car.
  - `test.world.traffic off` keeps sweeping every 0.5 s for the rest of the run, as a backstop for
    a spawn that was in flight. With the fix the sweep found 0 cars in all 15 traffic-off scripts.
- **Camera script.** The same run failed `camera-distance` (KAR-582) once: under two parallel
  world generations the hover camera took 4.75 s to settle, and the script measured at 4 s.
  `test.camera.distance "<min> <max>"` now waits up to 10 s for the distance to come within range,
  then reports it.

**Not fixed.** `citizen.SpawnOperator` has the same dirty flag but clears it after recomputing
only the first fragment it looks at. Nothing changes citizen densities at runtime, so the defect
is latent.
