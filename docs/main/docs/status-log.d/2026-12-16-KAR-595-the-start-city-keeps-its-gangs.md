### KAR-595: the start city keeps its gangs - group types and the live re-detect (2026-12-16)

**Problem.** In a new game the start city had no gang (owner: "5 social groups and no gang").
KAR-549 makes every bake end with a criminal group, and the city is seeded with it, but the
first live re-detect (19:10, right after start) turned every group social.

**Cause 1 (measured, master 358a1bf8): no hysteresis.** The baked gang "The Neon Serpents"
had 4 members with means 0.25/0.32, just inside the limits (wealth < 0.3, morality < 0.4).
The re-detect moved its police officer into another community; the remaining three averaged
0.33/0.43, and `Reconcile` re-typed the group from scratch.

**Cause 2 (measured after a fix for cause 1): the live re-detect redrew the bake's groups.**
With bake v8, cluster 0 seeds 2 gangs. Both were redrawn at the first re-detect:
- The Burnt Dogs kept 4 of 8 members and gained two rich ones.
- The Crooked Dogs gained 5 merchants and workers with wealth 0.75-1.00.

A detection run right after seeding, before any live encounter, gives the same communities. The
live detector does not reproduce the bake's groups from the bake's own trust:
- Trust is saturated at 1.0, so nearly every top-K choice is a tie.
- The bake breaks ties by how often a pair met (KAR-522); the live game had no such count.
- Every other tie-break reads NPC ids, and the city's ids are not the bake's.

Replayed over the 13 bakes, pair agreement with the bake's groups (all at 1.00 with the
bake's ids and meeting counts):

| condition | recall | precision |
|---|---|---|
| bake ids, no meeting counts | 0.47-0.92 | 0.04-0.52 |
| other ids, meeting counts | 0.40-0.99 | 0.34-0.93 |
| other ids, no meeting counts (the live game) | 0.42-0.91 | 0.04-0.50 |

**Fix.**
- **Group types (owner decisions, 2026-12-16).**
  - Wealth is the members' **median**: a rich boss does not unmake a gang of the broke.
  - Morality is the **ruthless core**, the lower quartile (`GroupTypeRegistry.MoralityCoreQuantile` = 0.25): decent recruits do not unmake a gang with a ruthless core.
  - A group that keeps its identity keeps its type within `TypeHysteresis` = 0.1 of each limit. A type of higher priority that matches outright still wins. A new group is typed strictly.
  - `Reconcile` is shared by the bake and the live game, so both get the same hysteresis.
- **Detection parity.**
  - `NpcSchedule.SocialOrder`: the bake sets it to the NPC's index; `ScenarioApplicator` gives a matched NPC its rank and the others numbers after all ranks.
  - `NpcSchedule.Meetings`: filled from the bake's `InteractionCount`, then counted up by live encounters; saved in the social snapshots as `meetings` (an older save keeps the bake's counts).
  - `CommunityDetector` detects in social-order space when every NPC has an order, and the live re-detect passes the meeting counts as the tie-break.
- `BakeVersions.Scenario` 7 → 8.

**Measured after the fix.**
- **Bakes:** criminal groups went from 20 to 50 of about 215, social from 152 to 124, trade 33 → 35, patrol 6 → 6.
  - Every scenario holds 1-7 gangs; `medium/0` no longer needs a gang retry.
  - Most of the increase comes from the median, not the core rule (49 with a median for both values).
  - Reason: wealth and morality are nearly all exactly 0 or 1, so the mean rule needed more than 70 % of members at 0 and the median rule needs more than half.
- **Live-path replay:** each scenario applied to a city 1.86× its size with other ids, then the live detection. All 13 are redetected exactly (`BakeDetectionReplayTests`, Perf).
- **Headless new game, start city:** seeded with 14 groups (2 criminal). Through the re-detects at 19:10, 21:10 and 23:10, both gangs stayed criminal with their sizes (11 and 8).

**Known, not fixed.**
- **Role mix:** the city cannot match bake NPCs of a role it has too few of (`medium/0` has 15 drifters, the start city 2), and their absence reshapes a group or two. At the first re-detect "The Oasis Friends" became `trade` (11 → 13 members) and "The Late Night Club" dissolved.
- **Value pinning (D5 concern #4):** wealth and morality are nearly all exactly 0 or 1; socialites, revelers and police sit at morality 0. Until that is tuned, every group-type rule mostly counts members at 0.

**Tests.**
- `GroupTypeRegistryTests`: median wealth, the ruthless core, quantile and median arithmetic, hysteresis by wealth and by morality, a patrol unit kept down to 40 % authority, a higher-priority type winning over the kept one.
- `GroupRelationsTests`: `Reconcile` keeps a kept group's type; a new group is typed strictly; a registry without the old type gives the detector's type.
- `GroupDetectionParityTests`: detection is the same under other ids with a social order (and a guard that without one the ids decide); the applicator sets social order and meetings; meetings survive a snapshot and a save.
- `RuntimeSocialEvolverTests`: encounters count meetings on both sides.
- Perf: `BakeDetectionReplayTests`; `ScenarioGangTests` now prints each bake's types (`KAR_SCENARIO_DIR` reads another checkout's bake).
