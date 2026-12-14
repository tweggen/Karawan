### KAR-576: a moving car hitting the walker costs health (2026-12-14)

**Why:** owner decision (2026-12-14), after KAR-575 made every contact on foot free: "a car
hitting me shall cost me health".

**Rule** (`nogame.modules.playerhover.CarHitsWalker`, pure): a contact with a car moving at 2 m/s
or more costs the walker 17 - the ship's price for a car, per contact like the ship's - with the
crash sound and particles. Walking into a standing car costs nothing. The knockout overlay says
"Last hit: a car hit you." (`KnockoutCause.Kind.CarHitWalker`).

**How fast a car moves** (`DriveCarCollisionsController.SpeedOf`): a driving traffic car is
kinematic, and its body's velocity says nothing - measured, 137 cars all at 0.0 m/s. It moves at
its navigator's speed (30-50+ km/h, set at creation) and does not stop; the only standing cars are
wrecks, which are dynamic and whose body velocity is real. The car itself does not notice the
walker (it is not sensitive to `PlayerCharacter`).

**Measured:** new verb `test.player.inFrontOfCar` puts the walker 4 m ahead of the nearest car
moving at 4 m/s or more and waits for the hit (up to five cars). First try: a car at 9.5 m/s,
two contacts, 1000 -> 966. Game script `walk-car-hit` in CI (lane A, 21 scripts); `walk-health`
stays 1000 -> 1000. xUnit `CarHitsWalkerTests` and the knockout text.
