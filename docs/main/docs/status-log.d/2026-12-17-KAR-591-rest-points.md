### KAR-591: polytopes are rest points, and losing a fight wakes you at the last one (combat B2) (2026-12-17)

**What.** Plan `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md` §9.2, owner decisions D7 and D8.
This changes S4b D1.

- **Resting.** On foot, within 5 m of a polytope's ball, "E to rest" shows (`RestBehavior`, an
  `ANearbyBehavior` like "E to Talk"). Resting:
  - heals to 1000;
  - counts in `NumberPolytopes`;
  - saves `GameState.LastRestPoint` (`RestPointRecord`): the cluster `IdString`, the fragment index,
    the ball's position and the spot the player stood on.
  - It touches no TALE state.
- **Identity.** `(cluster IdString, fragment index)`: at most one polytope per fragment, placed seeded
  per cluster. A stable name, never a registration order.
- **Touching the ball** no longer consumes it or heals the ship. `PolytopeVanishBehaviour` is gone.
- **Losing.** After the 3 s band, `KnockoutModule` puts the player on foot back on the spot they
  rested at, with 1000 health. `RestPoints.WakeSpot` decides:
  - the polytope as placed this session: the spot moves with it if it moved;
  - else the saved spot, if the cluster at the saved ball is still the saved one;
  - else where they fell, with 300 health, as before.
  - Knocked out in the ship: the player gets out first; the ship stays where it was.
  - The mugging stays.
- `ANearbyBehavior.IsAvailable`: a prompt can be off for reasons other than the narration.
- New `GameState` field with a null default: no `DbVersion` bump; an old save means "never rested".

**Measured (headless, seed `mydear`).** The nearest polytope to the start is
`cluster-clusters-mydear-0/-1,0,-1`.
- The player rested 2 m from its ball.
- They lost a fight 650 m away and woke on the rest spot with 1000 health.
- After a load in a second process they lost again 70 m away and woke there again.

**Not done.** Flasks are refilled at a rest once B3 (KAR-593) exists.

**Tests.**
- `RestPointTests`: the identity, never rested, placed this session, a moved polytope, a vanished
  cluster, the registry.
- `SelfDoomingBehaviorTests`: the floor of its liveness guard drops from 4 to 3 (the vanish behaviour
  is gone).
- Game scripts `rest-respawn` and `rest-respawn-load-verify` (same rwpath, lane B), with new verbs
  `test.player.walkToRest` and `test.player.restPoint`.
