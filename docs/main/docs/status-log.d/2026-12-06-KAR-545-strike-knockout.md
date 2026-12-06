### 2026-12-06 — KAR-545 (TALE S4b B-b): the attacker strikes, the player can be knocked out

- **What:** a confronting drifter or hustler now **strikes** - within 1.3 m it plays the punch
  clip once and, at the contact moment, a logical hit test (1.6 m, ±60° in front) decides; a hit
  costs the player 100 of 1000 (owner D4; `player.hit`, a red "-100"). At **health 0** the player
  is knocked out (owner D1): 3 s dark screen, attackers break off, the player gets up with 300,
  and on foot the attacker takes 20 % of the cash. Health 0 did nothing before; vehicle crashes
  now knock out too (in the ship nothing is taken).
- **Animation:** `Punch_RightHand.fbx` in every NPC pack (13 of 14 collections re-baked;
  28.8 → 30.8 MB, +7 %); the citizen description names it. Android needs its two builds.
- **New:** `ConfrontationRules.StrikeLands` and the strike/knockout values,
  `ConfrontationBook.ActiveIds`, `KnockoutModule` (root scene), events `player.hit`,
  `player.knockedOut`, reason `knockout`.
- **Tests:** `ConfrontationRulesTests` +2 (the hit geometry; ten strikes knock out, 20 %),
  `AnimationPackCompletenessTests` (a strike clip in every pack); `tale-confront.json` 6 of 6
  headless; mutation: no damage → the knockout never comes, the script fails.
- **Gates:** xUnit outside `engine.streets` 1515; TALE 133/133; the CI set 11/11 twice
  (126 / 139 s locally).
