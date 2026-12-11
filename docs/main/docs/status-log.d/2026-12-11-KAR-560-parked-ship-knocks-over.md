### KAR-560: the parked ship knocked NPCs over; tale-confront under paired load (2026-12-11)

`tale-confront`, run beside another game script as CI's two lanes do, failed 2 of 12 locally
(KAR-559). Two different failures.

**1. "A vehicle hit it" with traffic off: the player's own ship, parked or creeping.**
- A new trace in `CitizenCollisionRouter` names the vehicle of every crash on an NPC. In 12 pairs
  (24 runs), 47 of 48 crashes came from the player's ship and 1 from a car (before traffic-off).
  45 of the 47 came at 1.2 m/s or less, most at about 1 m/s: NPCs walking into the parked ship.
- S1-d already said a ship below `RunOverMinSpeed` (4 m/s) "only touches": no run-over is
  reported. But the router still sent a Crash, so the NPC fell with the death animation, and a
  fight in progress ended as a crash. This was a game bug, not only a test one: pedestrians fell
  over when they brushed against the parked ship.
- **Fix:** `PlayerActionClassifier.KnocksOver` (NPC car: yes; player's ship: only at run-over
  speed). Below it the router sends a Bump, as for the player's body, and the walker side-steps.
  `TaleWalkBehavior` and `TaleConversationBehavior` end a conversation as violence on the same
  test (`CitizenCollisionRouter.KnocksOver`). A crash by the ship is now always a run-over the NPC
  reports, and the other way round (xUnit `KnocksOver_OnlyACarOrAShipAtRunOverSpeed`).
- ⚠️ Gameplay change: creeping into a crowd at walking pace no longer knocks anyone over.

**2. A punch that registered nothing** (no hit, no miss, no fight within 5 s) was **not
reproduced**: in the 36 punches of the new runs, every one landed on its first try. So that the
next occurrence names its cause, `test.player.punch` now traces each try (under `taleentity`, on in
CI): how many punches the walk controller actually threw, the hits, the distance to the target
and the facing. Not changed without evidence: a release that arrives before the walk controller's
frame clears an unconsumed `<fire>` press, so a tap shorter than one frame is lost - a candidate
if a trace shows "0 punch(es) thrown".

**3. New, once: the walker rose 107 m in one frame** (y 31 -> 138, x/z unchanged) right after the
test walked it in. The fight's NPC could not see the player and broke off ("blocked"). Neither the
floor probe (it looks 2 m up) nor the terrain height can say 138, so the cause sits in the walk
controller's ray adjustments or the jump impulse. Not found; `WalkController` now warns when a
walker rises more than 5 m in one frame, with its inputs: KAR-561.

**4. CI's `tale-racket` walk-up failure (KAR-559's unexplained cause 3) is now named: "blocked".**
CI's first run of this PR hit it, with the KAR-559 traces on. Part 3's walk-up started 5.0 m from
the player and broke off about a second later because its sight line to the player was blocked.
No other NPC was sent, and the step waiting for the dialogue timed out. What blocked it is not in
that log. `SightLine` now records its blocker (named body, or a body without properties, and how
far along), and the walk-up and the fight trace it when they break off as blocked.

Measured, `tale-confront` paired with `tale-racket` (24 pairs each):
- before the fix: 24/24 passed, but 45 of the 48 crashes on NPCs came from a parked or creeping
  ship;
- after it: racket 24/24, confront 23/24 (the failure is cause 3). Only 3 crashes on NPCs remained,
  all real ones: the ship at 6.5 and 10.4 m/s, and one car before traffic-off. All 70 punches
  landed on their first try.
