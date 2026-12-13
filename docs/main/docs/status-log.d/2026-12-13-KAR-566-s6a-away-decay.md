### KAR-566 — TALE S6-a: away from a city, opinions fade on return (2026-12-13)

Work package S6-a of `docs/tale/plans/proposed/TALE-S6-CROSS-CLUSTER.md` (§3, §4, as built in §11),
following the owner's decisions D1-D6 of 2026-12-13.

**What was built:**
- **One reading of the player's city.** `TaleModule._trackPlayerCluster` reads it once a real
  second (`PlayerClusterIndex`, −1 between cities) and replaces the two old polls. Standing and
  surfacing keep the last city.
- **The leave and return rules**, in the pure `PlayerAwayTracker` (`PlayerAway.cs`):
  - leaving stamps `ClusterSocialState.PlayerLeftAt`, which is saved as ticks;
  - a return at least 2 game hours later clears the stamp and decays the city;
  - a shorter return keeps the stamp: a leave soon after keeps the earliest stamp, and a stay of
    2 game hours clears it;
  - after activation and after a load, the tracker begins again from the player's position.
- **The decay**, `TaleManager.DecayPlayerTrust`:
  - every in-memory NPC of the city that knows the player moves toward first contact:
    `0.15 + (t − 0.15) · 0.5^(days / 7)`;
  - the write goes through `ApplyPlayerTrust` without a time; passengers in the ship are skipped;
  - each NPC's snapshot, the saved second copy, is rewritten;
  - no entry is removed, so a fully decayed city reads anonymous while its NPCs still know the
    player.
- **Contact restarts the clock.** `ApplyPlayerTrust` with a time re-stamps the NPC's city if it
  carries a stamp.
- **Loads.** A load drops the stamps of cities the save does not carry.
- **The TALE pane** shows an "Away from" node and the last return.
- **Verbs:**
  - `test.tale.away <days> [cluster]`;
  - `test.tale.cluster`;
  - `test.tale.trust <selector>`;
  - `test.tale.know <selector> <trust> [count]`;
  - `test.player.teleport <selector>`.

**Found while building:**
- A hit grudge (trust 0) cools after about **4** game days with the 7-day half-life, not the 11
  that the plan and the owner's D2 question said. The plan is corrected.
- The bake cannot write a trust tie to another city: `ScenarioApplicator` maps ranks only onto
  the NPCs it is given. A test pins this.

**Tests:** `PlayerAwayTests` (14) cover:
- the curve;
- once per return;
- short trips;
- edge-crossing;
- a long stay after a short return;
- a stamp at start;
- passengers, the snapshot and no entry removed;
- the re-stamp only with a time;
- a fully decayed city reading anonymous;
- the save field and old saves;
- the load drop;
- the bake's ties;
- the verbs' pure parts.

**Not done here:** S6-b (KAR-567), the two-city acceptance test and the game script `tale-two-cities`.
