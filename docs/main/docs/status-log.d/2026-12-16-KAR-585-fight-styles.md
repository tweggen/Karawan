### KAR-585: police and gang members fight - fight styles by group, then role (2026-12-16)

**Why:**
- The owner punched an NPC in a police uniform. It hit back and then ran away, which they found
  unrealistic for a police officer.
- The real Police Officer role never fought back at all (KAR-583 keeps the uniform on officers).
- Owner decisions D1 and D2 of `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md`:
  - members of a gang or a patrol unit fight whatever their role, police officers fight everywhere,
    and drifters and hustlers fight as before;
  - fear stops a fighter from starting a fight, except police.

**Change:**
- `engine.tale.FightStyle` and `FightStyles.For(npc, role, groupType)`: one style, `brawl`, chosen
  by the group's type (`criminal`, `patrol_unit`), then by the role (`authority`, then the roles
  with `onAssault: fight`). Its police variant differs in two flags: `StartsDespiteFear` and no
  `FleesOnFear`.
- `TaleManager.FightStyleOf(npc)` applies it to a live NPC.
- `ConfrontationRules.HitsBack(npc, role)` becomes `Fights(npc, style)`. `HoldsGrudge`,
  `EnforcesRacket` and `ApproachRules.CodeOf` take the style.
- `ConfrontBehavior` breaks off for fear only when `BreaksOffInFear` holds, which it never does
  for police.
- The code is all in `engine.tale`: a JSON include under `nogame.json` would re-bake every
  scenario.
- **Unchanged:**
  - T3 backup: any groupmate, as before; KAR-588 moves it into join policies.
  - Fights still end by fear for every brawler other than police, until KAR-587 gives NPCs fight
    health.
- **Test commands:** "a fighter" in the commands that drive game scripts means a brawler that
  breaks off for fear, so the existing fight scripts keep their outcomes. "Peaceful" means no
  fight style at all.

**Tests:**
- `FightStylesTests`: each D1 and D2 case, the group before the role, and police never break off
  for fear. The rules tests now use styles.
- New game script `tale-police`, also in CI: the player punches a police officer; it hits back,
  takes two landed punches without running (the second would end any other brawler's fight), and
  breaks off only when the player boards the ship. 3 of 3 local runs passed.
