### KAR-596: `walk-health` was hit by traffic that was not off; the health verb now names what took health (2026-12-17)

**What.** `walk-health` failed once on CI (run 49987984365): the walker went 1000 -> 983 while
running across the street, with traffic turned off.

- **Cause.** 17 is `CarHitsWalker.Damage`, the price of a car moving at 2 m/s or more hitting the
  walker (KAR-576). Since KAR-575/576, nothing else costs health on foot: a car standing still
  costs nothing, and a punch costs 100. The ticket's guess of a parked car scraping the walker was
  wrong, as was the same guess in KAR-597's entry. It was a moving car: `test.world.traffic off`
  did not stop the spawner from refilling the street (about 89 new cars per 0.5 s), which KAR-597
  fixed.
- **Verified.** On master with KAR-597, `walk-health` passed 20 runs in a row locally; health was
  1000 at the end of every run.
- **Log.**
  - Every health loss in `DriveCarCollisionsController` now notes a detail with its hit
    (`KnockoutCause.Hit.Detail`, for the log only): which body touched which, the other body's
    layers, and for a car its speed.
  - `test.player.health` traces the last hit since health was last set. Setting health forgets
    the last hit (`KnockoutModule.ForgetHit`), so the trace covers only hits after that.
  - `TestVerbsModule` traces under `taleentity`, which CI's game-script job turns on, so a CI log
    will name the cause.
  - Measured with a car hit (`walk-car-hit` plus a health read): `last hit: Last hit: a car hit
    you. [-17: nogame.playerhover.person touched nogame.characters.car3 (layers NpcVehicle), the
    car at 20.0 m/s at <…>]`.
