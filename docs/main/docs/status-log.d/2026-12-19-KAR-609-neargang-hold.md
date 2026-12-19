### KAR-609: `test.tale.nearGang` holds the gang member it picks standing (2026-12-19)

**What.** `tale-racket` part 2 timed out in a local gate run for KAR-608. The member that
`nearGang make` picked (NPC 55) started its walk-up 5.9 m from the player instead of 5 m. After one
0.3 m step it met a rising step (floor 32.6 → 34.8) and broke off as `blocked` (KAR-562).

- **Cause.** KAR-577's straight-walk check (`_clearApproach` → `PlayerApproach.LedgeOnTheWay`) ran
  from where the member stood at the pick. The member then walked on during the walk-in (12
  frames) and the driver's scan (up to 1 s), so its walk-up went along a different line, which
  nobody had checked. Both paths (`make` and the plain one) share this code, so both had the gap.
- **Fix.** The picked member is held standing (`TaleEntityStrategy.HoldForTest`, `HoldSeconds`,
  test state as in `test.tale.hold`/`pair`). The driver still sends it: its scan does not look at the
  strategy part. Once the player stands, `_traceWalkUpLine` checks the walk-up's real line, from the
  NPC to the player. If that line is blocked it logs a warning, so a `blocked` walk-up gets
  explained in the log.
