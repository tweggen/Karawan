### KAR-606: the other `tale-sides` flake was a racket walk-up too, which used up the walk-up allowance (2026-12-19)

**What.** `tale-sides` timed out waiting for the asker's walk-up in 2 of 6 paired runs on master
(76b8ad83). The approach driver logged "nobody to send (0 candidates within 25 m, cash 100)" until
the timeout. The ticket suspected `test.player.walkNear` (it answered within 0.2 s), and the asker
being indoors or re-spawned far away.

- **Measured: those were not it.**
  - `walkNear` answers within 0.2 s by design: the player is placed at the start of a short walk-in
    (KAR-538).
  - The asker's "marked as indoor … spawning in travel" lines come from materialisation, long
    before the war is declared, and they appear in every passing run too.
- **Cause, shown by both traced failures (`pm-4`, `pm-5`).** Right after the script gave the player
  100 cash, a gang's racket offer walked up (NPC 269, `tale.racket`), while the script was still
  waiting on its own verbs. Its `tale.walkup.started` was therefore dropped, not matched
  (KAR-607's variant matched it). The racket's walk-up counts as the one unsolicited walk-up per
  2 game hours (owner D3, `WalkUpRateBook`), so once the standing was raised the asker was no
  longer allowed to ask. It was not a candidate, and the driver had nobody to send.
- **Fixed by KAR-607.** `tale-sides` declares `test.tale.rackets off`. Since then 22 of 22 paired
  traced runs passed: 10 on the KAR-607 branch, 12 on master after it.
- **Here.** When no walk-up is allowed yet, the driver's line now says so: "…, no walk-up before
  HH:mm (one per 2 game hours)" (`WalkUpRateBook.NextAllowed`). The cause no longer hides behind
  "0 candidates".
