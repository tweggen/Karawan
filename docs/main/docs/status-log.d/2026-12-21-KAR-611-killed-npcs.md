### KAR-611: a killed NPC vanishes and never comes back (2026-12-21)

**What.** The owner expects a killed NPC to vanish from the world and not reappear. Before this,
nothing killed an NPC:
- An NPC hit by a vehicle played its death animation (`RecoverStrategy`) for 5 s, then walked on.
- An NPC that lost a fight (fight health 0, KAR-587) lay for 6 s, then got up and resumed its
  routine. The fight plan said a fight ends "in a knock-down, never a killing".

**Owner decisions (2026-12-21):**
- Both being run over and losing a fight kill. This overturns the fight plan's rule.
- A killed TALE NPC is dead for good: it never re-materialises, leaves its group and its schedule,
  and the death is saved. Ambient citizens just despawn: they are anonymous, and the spawner keeps
  the street populated.

**How.**
- **TALE**:
  - `TaleManager.Kill(npcId, cause)` records the death next to the KAR-525 passenger hold, on the
    same path:
    - `NpcSchedule.IsDead` is set and saved (`"dead"` in `NpcScheduleJson`), and the NPC is
      marked deviated, so its cluster never regenerates it from the seed.
    - `RegisterNpc` honours the flag on load, and also a kill recorded before the schedule was
      registered.
    - The dead NPC is left out of `GetNpcIdsInCluster` (no tick, encounter or gossip), out of
      `GetNpcsInFragment` (never spawned) and out of `AdvanceNpc`.
    - It is removed from its group's members (`GroupId` -1), and skipped by the trust decay
      and as a take-sides target.
  - `TaleEntityStrategy` and `FightStrategy`:
    - A crash, or going `down` in a fight, calls `Kill` and pushes `tale.npc.killed`
      (`<npc>:run_over` or `<npc>:fight`).
    - The NPC lies as before (recover 5 s, down 6 s). When that part ends it does not resume:
      `tale.npc.removed` is pushed and `RemoveDeadFromWorld` has the spawn operator take the
      entity out of the world (`OnRemoveDead` → `DematerializeNpc`).
    - A body ignores further hits and crashes.
    - The fight still ends `down` and reports `lost_to_player`. `tale.confront.up` and `resumed`
      no longer follow a down.
- **Ambient citizens** (`EntityStrategy`): when `recover` ends after a crash, the entity is
  doomed instead of walking on.

**Tests.**
- xUnit `KilledNpcTests` covers:
  - out of the world, schedule and group;
  - dead once;
  - the body handed over only on `RemoveDeadFromWorld`;
  - still dead after the city is left and populated again;
  - saved, and honoured on load, including from before registration.
- Game scripts:
  - `tale-fight-down` now expects `killed` → `removed` → `lost_to_player` → `ended :down`
    instead of `up` and `resumed`;
  - `tale-confront` part 2 expects the kill.

**Not here:** what a killing means socially: witnesses, gossip, police, a grudge from the dead
NPC's group. Today the run-over and fight outcome are reported as before (`run_over`,
`lost_to_player`).
