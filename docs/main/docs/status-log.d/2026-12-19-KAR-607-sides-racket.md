### KAR-607: `tale-sides` can no longer be satisfied by a gang's racket walk-up (2026-12-19)

**What.** `tale-sides` failed on CI for #319 and once locally for #322. The script waited for
`tale.walkup.started` without saying whose walk-up. With 100 cash, a gang near the start
offered protection first (KAR-548, NPC 269: "walks up to the player: tale.racket"). Its walk-up
matched, its racket dialogue opened, and the ask the script waited for (`offer_side_pay`) never
came.

- **Declared test state (rule c024cefd).** New verb `test.tale.rackets off` sets
  `RacketBook.Suspended`: from then on no gang walks up to offer protection or comes to enforce
  it. `TaleManager.ApproachCodeOf` treats a suspended racket like no criminal group, which also
  covers the S5-a opportunity scan. `tale-sides` declares it before setting the cash. The game
  never sets the flag.
- **Walk-ups say why they come.** `tale.walkup.started` and `tale.walkup.talking` now carry
  `<npc>:<kind>` (`racket` or `ask`, `ConfrontEvents.WalkUpCode`). `tale-sides`, `tale-sides-drive`,
  `tale-sides-fight` and `tale-ask` wait for `:ask$`, and `tale-racket` waits for `:racket$`. A
  walk-up of the other kind can no longer satisfy any of them. `tale.walkup.ended` is unchanged
  (`<npc>:<reason>`).
- **Measured.** 10 of 10 paired traced `tale-sides` runs passed (two at a time,
  `JOYCE_DEBUG_CATEGORIES=taleentity`, alongside a full xUnit run). In every run the one walk-up
  was the asker's (`:ask`), and there was no racket walk-up.

**Not fixed.** KAR-606 (`walkNear` reports arrival while the asker is indoors or re-spawned far
away) is a separate cause of `tale-sides` failures. It did not occur in these 10 runs.
