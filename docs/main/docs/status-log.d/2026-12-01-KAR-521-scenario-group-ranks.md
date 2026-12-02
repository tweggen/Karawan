### 2026-12-01 — KAR-521: baked scenarios exported every NPC ungrouped (regression from KAR-517)

- **What broke:** since S4-b (#228) the DES reconciles each detection to its own stable group ids
  and rewrites `npc.GroupId`. `ScenarioExporter` gave each NPC its group rank by looking
  `npc.GroupId` up among the detector's ids, found none, and wrote every NPC with group rank −1:
  scenario version 2 seeded no group members in the game. The groups themselves (types, member
  lists) were exported correctly.
- **Fix:** an NPC's rank comes from the detected groups' member lists, as before S4-b.
  `BakeVersions.Scenario` 3 re-bakes (publish Chushi first; 2 minutes).
- **Found by** `GossipReachPerfTests` (Perf, not run by CI): after applying a baked medium
  scenario it found no grouped NPC. It passes again after the re-bake (its NPC is in a group of 20).
- **Test:** `ScenarioCompilerTests.CompileInMemory_NpcGroupRanksMatchTheGroupsMembers` — fails
  without the fix. xUnit outside `engine.streets` 1408; TALE 133/133.
- **Rule:** a Perf test that fails is a finding, not noise — check it against master before
  setting it aside.
