### 2026-12-06 — KAR-546 (TALE S4b B-c): the player fights back, and TALE remembers the fight

- **What:** a punch at an attacker is **self-defence** (owner D5): judged by a logical test
  (`player.punch` from `WalkController`; the attacker within 1.6 m, ±60° in front), reported as
  `defend_self` - fear +0.25, no new grudge, bystanders note `saw_fight` but do not get to know
  the player. The attacker staggers and, once its fear passes 0.5, **flees away from the player**
  (a straight 30 m route - for anyone the player punches; before, a fixed route from the start
  position, possibly toward the player).
- **Outcomes on the attacker** (S1 pipeline): `beat_player` (anger -0.3, reputation +0.1, wealth
  + the mugged cash - `cashPaid` now reaches `Report`), `lost_to_player` (fear +0.2, reputation
  -0.1), `fight_broken_off` (anger -0.1). The attacker carries `beat_him` / `lost_to_player` and
  tells them as `got_beaten` / `fights_back`; two new greetings ("Heard you can handle yourself.")
  come before the group branches in `tale.generic` and `tale.tag.routine`.
- **Fixed on the way:** the approach converged on 1.3000001 m and never struck (float; measured);
  a trust delta of 0 no longer creates a `Trust[-1]` entry.
- **Tests:** `ConfrontationOutcomeTests` (7: self-defence counts every punch, the bystander, the
  winner's and loser's deltas, the attacker tells - both facts, the gate order in both scripts);
  `tale-confront.json` parts 1-3, 12 of 12 under load; mutation: `assault` instead of
  `defend_self` - part 2 fails.
- **Gates:** xUnit outside `engine.streets` 1522; TALE 133/133; the CI set 11/11 three times
  (~99 s locally).
