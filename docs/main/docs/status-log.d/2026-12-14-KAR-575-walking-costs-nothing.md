### KAR-575: walking costs no health (2026-12-14)

**Why:** the owner saw health drop while walking - on the pavement and when stepping between
pavement and street (Yelukhdidru, near (-51.4, 32.0, 156.6)).

**Cause:** `WalkModule` has had its own `DriveCarCollisionsController` since walking was added
(bc6051da, 2025-04) - the controller that charges the *ship's* contacts. The walker's body
(`WalkBehavior`) and its hand (`HandBehavior`) report their contacts under the ship's event names,
so on foot every new contact with a body without collision properties cost 14 as a ship scraping a
wall, walking into a car 17, a citizen 2 - with the crash sound and particles. Measured with a new
trace in `_decreaseHealth` (which body touched what, `Dc.Physics`) at the owner's spot: 1000 -> 927
in 14 s of running - four steps onto pavement pieces (contact normals pointing up, y 0.97-0.99) and
one parked car (traffic off). At a new game's start the walker also falls from the saved ship
height (y 137) and pays 14 on landing.

⚠️ This corrects KAR-570, which wrote that on foot the only damage is an NPC punch because the
controller is "deactivated while walking": the hover module's instance is, the walk module's is
not. The owner's unexplained knockouts on foot may well have been this.

**Fix:** `DriveCarCollisionsController.OnFoot`, set by `WalkModule`: on foot a wall, ground, car or
citizen contact costs nothing and makes no crash. Picking up cubes and polytopes on foot still
counts. Damage on foot now comes only from an NPC's strike (S4b).

**Open (owner):** a moving car hitting the walker costs nothing now either. Whether being run over
should hurt - and by how much, by impact speed - is the same open decision as the ship's
impact-speed damage.

**After:** the same walk, 1000 -> 1000. Game script `walk-health` in CI (lane A, 20 scripts).
