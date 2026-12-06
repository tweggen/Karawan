### 2026-12-06 — KAR-543: the save/load lift script is no longer flaky

- **Symptom:** `request-lift-load-verify.json` sometimes timed out at "held again after the load"
  (twice in a few hours, locally), while the save passed and reruns passed.
- **Cause (measured):** the script expected the root scene's `kickoff` first and `tale.npc.held`
  second. Depending on start-up order, the restored request quest holds its passenger *before*
  kickoff (log: the hold at line 580, kickoff at 851) - and ExpectEngine drops every event that
  arrives while it waits for another, so the hold was lost. The game was right; the script's
  order was not.
- **Fix:** the verify script expects the hold first (90 s - it also covers the start-up).
- **Evidence:** the failing order reproduced at the first try with a timestamp at the hold; after
  the fix 8 of 8 pairs pass.
- **Rule** (recorded in thinktank): expect events only in an order the game guarantees - the
  third case of this kind today (`test.tale.provoke` and `test.player.punched` in KAR-541).
