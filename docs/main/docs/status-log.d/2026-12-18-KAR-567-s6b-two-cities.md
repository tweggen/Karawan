### KAR-567: TALE S6-b - two cities: standing per city, a group remembers, a return fades; the start city depopulates (2026-12-18)

Work package S6-b of `docs/tale/plans/done/TALE-S6-CROSS-CLUSTER.md` (as-built notes in §11). It
proves KAR-445's done-when, and S6 is done.

- **The xUnit acceptance.** It runs on `TaleManager` with two cities (`PlayerAwayTests.TwoCities_…`):
  - Two members of A's group and three others at 0.55 make A Connected; B reads Anonymous.
  - After a depopulate and a repopulate of A, the members are the same objects, the group keeps its
    id, and its standing is unchanged.
  - After 10 days away (0.299), hysteresis holds Connected. After 14 days (0.25), A falls to
    Anonymous, while all five NPCs still know the player.
- **The game script `tale-two-cities`** (in CI, lane B, `SCRIPT_TIMEOUT=420`, about 107 s locally):
  - A, the start city, reads `connected`;
  - after `test.player.teleport city:next`, B reads `anonymous`;
  - A depopulates;
  - `test.tale.away 14`;
  - the ship returns near the known NPC: its trust is 0.25 and A reads `anonymous`;
  - the player walks in to that NPC.
  - `test-verbs-smoke` proves the teleport to another city first.
- **Found and fixed: the start city never depopulated in the shipped game.**
  - In mini mode, the map module requested its 2D detail around the fullscreen map's centre, the
    world origin, where the start city lies. The loader keeps a fragment while any viewer requests
    it, and a fragment's visibility only gains bits, so the start city's fragments kept counting as
    3D: traffic and NPCs went on spawning there, and TALE never depopulated it.
  - Measured: with the map's range cleared, the start city depopulated 62 s after a beam.
  - The fix (owner, 2026-12-18): in mini mode the range follows the player, snapped to the fragment
    grid.
  - KAR-598 is filed for the general defect: the fullscreen map still keeps an area it shows counted
    as 3D.
- **Found and fixed: a city decays when it comes back to life.**
  - A city repopulates about a second before the once-a-second tracker notices the return. In that
    second, its first gossip tick spread the pre-decay opinion as fresh hearsay, and the city read
    Recognised (14 NPCs had heard) instead of Anonymous.
  - Now `PopulateClusterWith` decays a city whose away stamp is at least `AwayMin` old, before its
    society resumes, and restarts the stamp. The factors compose, so the return decays only the
    rest.
- **Verbs.**
  - `test.tale.away` ages the city's hearsay by the same days, in memory and in the snapshots.
  - `test.tale.know … <count ≥ 2>` forms a group of two when the NPC has none (declared state).
  - `test.tale.cluster [here|left] [populated|depopulated]` waits for that state.
  - `test.player.teleport city:next` beams to the next city, and every teleport reports
    `test.player.teleported`: the beam is a queued action and landed late behind a new city's NPC
    spawns.
  - The teleport exception to KAR-538 is recorded in thinktank.
- **Not as planned.** Step 7 walks to the known NPC but does not talk: after the trip it was indoors
  at a social venue, where no NPC talks. Step 6 (trust 0.25) proves that it still knows the player.
