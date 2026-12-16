### On-foot combat plan: GTA-like fights, soulslike logic (2026-12-16)

**Why:** in play, an NPC in a police uniform hit back twice and then ran. The owner found a police
officer running away unrealistic, and asked for fight strategies per group and NPC health on
screen. Their direction: GTA-like fight behaviour in the broadest sense, with soulslike combat
logic so that the respawn after losing is explainable.

**Measured:** the NPC was not a police officer. Drifters and hustlers have no model list, and the
default pool they draw from contains both police rigs. The real police role never fights back.
Every fight ended by fear (+0.25 per landed punch, ceiling 0.5), because NPCs have no fight
health.

**Plan:** `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md`. It folds in
`docs/roadmap/proposed/SOULSLIKE-COMBAT.md`, the 2026-12-07 proposal, committed here with a
pointer to the plan.
- **Stage A:** police and gang members fight. NPC fight health and knock-down, as a
  `FightStrategy` in the existing strategy family. A fight encounter with join policies (gang and
  police backup) and attack tokens. A tactic hook for advanced individual strategies. Health bars
  with names.
- **Stage B:** an attack binding, polytopes as rest points the player wakes at after losing,
  flasks from cubes, stamina.
- **Stage C:** readable combat, planned later.

All owner decisions taken as recommended. Tickets: epic KAR-584 with KAR-583 and KAR-585 to KAR-593.
