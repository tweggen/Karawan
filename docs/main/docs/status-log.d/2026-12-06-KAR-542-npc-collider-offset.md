### 2026-12-06 — KAR-542: the player's punch can hit an NPC

- **Symptom (found by S4b B-a, KAR-541, measured headless):** the player's punch never reached a
  citizen or TALE NPC. With the player 0.8 m in front of an NPC, the hand - measured per frame,
  0.72 m forward at 1.46 m height - made no contact at all.
- **Cause:** `ModelCache` built the NPC's kinematic cylinder (radius 0.45, height 1.85, from the
  citizen `PhysicsAABB` (-0.3,0,-0.15)-(0.3,1.85,0.15)) at the figure's position with no body
  offset: Bepu centres a shape on its body, so the cylinder spanned 0.925 m below to 0.925 m above
  the feet - half underground, its top at the waist. Vehicles hit low and still registered; the
  punch went over every NPC. So the S1 world action `assault` (trust, fear, anger, `hit_me`,
  `saw_assault` witnesses, the hostile greeting) never happened in play - only xUnit drove it.
- **Fix:** with a `PhysicsAABB` the body sits at the box's centre (`aabbPhysics.Center` as the
  body offset; `MoveKineticsSystem` adds it on every move). Only citizen and niceday NPCs set a
  `PhysicsAABB`; other models keep their behaviour.
- **Evidence:** the same punch, same reach: 0 contacts without the fix, the router's Hit at once
  with it (and the S4b confrontation script passes on it). The game-script set unchanged
  otherwise (vehicle contacts in the lift and food scripts). The regression guard arrives with
  S4b's `tale-confront.json` in CI.
- **Seen on the way:** a one-off failure of the save/load lift pair (not reproduced in 3 reruns,
  not caused by this) - KAR-543.
- **Gates:** xUnit outside `engine.streets` 1482; TALE 133/133; the CI set 9/10 then the pair 3/3.
