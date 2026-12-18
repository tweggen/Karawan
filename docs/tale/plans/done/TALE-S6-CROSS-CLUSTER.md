# TALE S6 — Beyond one cluster (stage plan)

> Stage S6 of [TALE-EMERGENT-STORIES.md](../proposed/TALE-EMERGENT-STORIES.md) (KAR-445). Depends on S1
> (standing; done), S0 (snapshots on depopulate; done) and S5 (done 2026-12-13; the ticket asks
> to start once S5 is playable).
> **Status:** **done** 2026-12-18; **review GREEN** (Fable, round 4, 2026-12-13; rounds 1-3 YELLOW,
> all findings worked in, §10); owner decisions D1-D6 taken 2026-12-13 (§5); **S6-a built** 2026-12-13
> (KAR-566), **S6-b built** 2026-12-18 (KAR-567); as-built notes in §11 ·
> **Written:** 2026-12-13 · Line references are from `origin/master` at `089dfc07`.

The roadmap's S6 asks for three things (§S6, §9; NPC_STORIES "Geography as Pacing"):
1. the player's standing is **per city**, and a new city starts the player **anonymous**;
2. standing **decays while the player is away**;
3. **groups and their opinion of the player survive** leaving and coming back.

The survey (§1) finds that (1) and (3) already hold by construction. S6 is mostly (2), plus
the tests that prove all three. One question is the owner's (§5, D4): should the old city's
stories keep ticking while the player is away (NPC_STORIES), or stay frozen as they are today?

## 1. What exists (survey)

**Standing is already per cluster.**
- `TaleManager.GetPlayerStanding(clusterIndex, gameNow)` (`TaleManager.cs:1192`) reads only that
  cluster's NPCs and groups (`:1223-1241`).
- `PlayerStandingLevel.Measure` (`PlayerStandingLevel.cs:84-157`) reads these thresholds
  (`:28-50`):

  | level | enters when | stays while |
  |---|---|---|
  | Recognised | 3 NPCs at `Trust[-1]` ≥ 0.30 or ≤ 0.05, or with firm hearsay | 2 at ≥ 0.26 or ≤ 0.08 |
  | Connected | a group with ≥ 2 members who know the player and \|standing\| ≥ 0.15 | 0.10 |
  | Entangled | 2 favour directions and 2 rival groups | 1 and 1 |

- The level cache and its hysteresis are kept per cluster (`_standingCache`, `_standingLevels`,
  `:1181-1182`). They are transient, and a bump of `PlayerTrustVersion` invalidates the cache.
- Group standing is computed on demand from the members (`PlayerStanding.cs:73-74, 107`). A group
  has no saved opinion of its own: its opinion is its members' trust.
- The game reads the level of the cluster under the player (`TaleModule._publishPlayerStanding`,
  `TaleModule.cs:761-779`). Between clusters the last one stays.
- The publish returns early while that cluster is not populated (`:776`). After a return, the
  props keep the previous city's level until the city repopulates.
- Conversation props and the take-sides gate use the NPC's own cluster
  (`TaleNarrationBindings.cs:291`, `PlayerRequests.cs:134`).

**A new city knows nothing of the player.**
- Trust, hearsay and favours live on the NPCs (`Trust[-1]`, `Hearsay`, `player_fact.*`).
- NpcIds are `clusterIndex<<12 | npcIndex` (`NpcSchedule.cs:186`).
- Gossip runs per populated cluster: encounters, and once a game hour each teller's close ties
  (`TaleManager.cs:2206-2240`). The ties are `Trust` keys, built in that cluster's bake.
- Not verified: that no tie ever names an NPC of another cluster. S6-a pins it with a test.

**Nothing about the player decays, except hearsay and group relations.**
- `Trust[-1]` has no decay and no time stamp. `MarkPlayerContact` (`TaleManager.cs:1380-1385`)
  only flags the NPC.
- `NpcSchedule.LastConversationTime` is wall-clock time and is reset on load.
- `PlayerHearsay.WeightAt` halves every 3 game days (`PlayerHearsay.cs:54-58`).
- `GroupRelations` tension and affinity halve every 7 days (`GroupRelations.cs:11-19`).
- Game-day stamps age on their own: the racket's `protection_day` and the secret's `sided_day`
  (`Racket.cs:34-37`, `TakingSides.cs:28`). Grudges are read live (`Confrontation.cs:114-121`):
  - a hit or run-over counts while trust ≤ 0.05;
  - `sided_against_us` counts while trust < 0.30.

**Depopulate keeps known NPCs in memory, and snapshots everyone.**
- `TaleModule._depopulateLeftClusters` (`TaleModule.cs:644-661`) calls `DepopulateCluster` once no
  fragment of the cluster has been resident for 60 real seconds (`DepopulateGraceSeconds`).
- NPCs the player knows (`IsKnownToPlayer`: a `Trust[-1]` entry, a deviation or any
  `player_fact.*`, `NpcSchedule.cs:91-105`) and NPCs held in the ship (`_heldByPlayer`)
  **stay in memory as the same objects** and enter the skip mask (`TaleManager.cs:496-501`).
  Everyone else is dropped.
- **Every** NPC of the cluster is snapshotted, the known ones too (`:509-525`: "Deviated NPCs are
  snapshotted too"), and again before each save (`SnapshotPopulatedClusters`, `:983-1001`).
  - A snapshot holds the group id, the trust dictionary, five properties and hearsay.
  - So `ClusterSocialState.Snapshots[id].Trust[-1]` is a second, saved copy of a known NPC's trust.
- On return, `generate(skipMask)` regenerates only the others (`:280-281`), and `RestoreNpc`
  overlays their snapshots (`:384-398`). A known NPC is not regenerated, so its snapshot is inert.
- **The exception:** if `TaleDeviations` fails to load while `TaleSocialState` loads (`TaleModule.cs:297-300`
  warns and goes on), the NPC is regenerated and overlaid from its snapshot.
- Groups keep their ids: the table survives in `_socialStates`, and populate runs no detection
  (`:702-719`). Re-detection runs only in populated clusters, every 2 game hours, and keeps a
  group's id when the community overlaps at least half of its roster (`GroupMatching.cs:51`).
- Saves:
  - `GameState.TaleSocialState` holds all clusters' social state as JSON, with null-safe readers
    (`ClusterSocialState.cs:147-191`).
  - `GameState.TaleDeviations` holds the full schedules of known NPCs (`NpcScheduleJson.cs:45-107`;
    `FromJson` sets the deviation flag, `:139`).
  - On load, known NPCs are registered again in memory and in the skip mask (`TaleModule.cs:285-301`,
    `TaleManager.cs:1289-1301`).
  - `ReplaceSocialState` replaces only the clusters present in the save (`TaleManager.cs:1008-1015`).
  - `TaleManager` is built once per session (`TaleModule.cs:387`). A load clears neither its
    schedules nor its states.

**A city the player has left is frozen.**
- The Tier-3 tick, encounters, re-detection and `TickLiveSocial` run only for populated clusters
  (`GetPopulatedClusters`, `TaleManager.cs:560`; the tick at `:2532-2569`). Populated means the
  player's cluster and the neighbours whose fragments are resident, not all 70.
- On return, regenerated NPCs are warmed up at the current time, and nothing of the elapsed time
  is simulated. Only time-based reads move: hearsay weight, relation decay, the racket's and the
  secret's age.
- Game time is restored from the save (`daynite/Controller.cs:149-160`). Time the game was closed
  never counts as time away.

**Where the player is.**
- `builtin.modules.ClusterWatch` pushes `cluster.watch.changed` with `CurrentCluster`, or null
  outside every cluster (`ClusterWatch.cs:32-95`). Only `ClusterMusicModule` listens, as a
  `SharedModule<ClusterWatch>` (`ClusterMusicModule.cs:15, 99`).
  - The watch fires only on change, so a subscriber that starts late misses the first value.
  - It keeps its current cluster across a load.
- TALE polls the position twice on its own: `_standingClusterIndex` and `_playerClusterIndex`, the
  latter for metrics only (`TaleModule.cs:729-779`).
- The shipped world has 70 clusters, 3-10 km apart, joined by 114 intercity lines. The ship runs
  at about 75 m/s in a corridor, so a trip takes 1-2 real minutes.
- Game time runs from the wall clock at 30 real minutes per game day
  (`daynite/Controller.cs:25, 47-108`). It has a setter (`:60-70`) but no test verb.

**Debug and test.**
- The TALE pane already picks a populated cluster and shows its standing, groups and trust list
  (`ui/Tale.cs:37-46, 117-144, 255-258`).
- Test verbs: `test.player.standing` (a global override), `test.player.teleport` (beams the ship,
  `TestVerbsModule.cs:125-158`; no script uses it yet), and `test.tale.know` (one NPC at a time).
- No verb names a cluster or ages time, and no game script visits two cities.

## 2. What S6 must add

| roadmap ask | today | gap |
|---|---|---|
| per city, anonymous in a new one | holds by construction | a test, including no cross-cluster tie |
| decays while away | nothing decays `Trust[-1]` | when the player left a city, and the decay on return |
| groups remember across visits | known members stay in memory; group ids survive | a test across depopulate and populate that a Connected group keeps its id and standing |
| snapshots taken on leaving | taken on depopulate (60 s after the last fragment) and before saves | none for the opinion: the known NPCs carry it; the snapshot copy must follow the decay (§3.2) |

## 3. Approach

### 3.1 One notion of the player's city

`TaleModule` depends on `SharedModule<ClusterWatch>` and keeps `PlayerClusterIndex` (−1 between
cities):
- updated from `cluster.watch.changed`;
- **set without stamping** on module activation and in `_onAfterLoadGame`, from
  `ClusterList.GetClusterAt(GameState.PlayerPosition)`, because the watch fires only on change.

This replaces the two polls (`_standingClusterIndex`, `_playerClusterIndex`). Standing keeps
today's rule that between cities the last city stays.

The leave and return rules:
- The player **leaves** city X when the watch moves from X to any other value (another city, or
  none). Then `ClusterSocialState.PlayerLeftAt` of X is stamped with the game time, creating the
  social state if X has none. If X already carries a stamp (possible only within `AwayMin` of a
  short return, below), the earlier one is kept.
- The player **returns** to X when the watch reports X again.
  - If the stamp is at least `AwayMin` (2 game hours, 2.5 real minutes) old, the decay (§3.2)
    runs and the stamp is cleared.
  - A shorter trip keeps the stamp and remembers the moment of the return (`ReturnedAt`,
    transient in `TaleModule`).
  - If the player leaves X again within `AwayMin` of that return, the earlier stamp is kept.
    Edge-crossing all day therefore counts from the first crossing (review B5).
  - If the player stays inside X for `AwayMin`, the once-a-second tick clears the kept stamp: the
    trip was short and nothing decays. Time spent inside X never counts as away (review R2-1).
- **A load.** Today a load runs only at process start (`AutoSave.cs:747`; the lift-load script
  uses a second process), so no in-memory stamp can predate it. The rules stay as cheap
  insurance:
  - the stamps are the ones in the save, and `_onAfterLoadGame` drops in-memory stamps of
    clusters the save does not carry;
  - `PlayerClusterIndex` is set from the loaded position, without stamping (guarded: the game
    state may be null at activation);
  - loading into city X with a stamp on X counts as a return. The decay waits until a game time
    can be read (`_tryGetGameNow`, set at daynite activation, `Controller.cs:149-150`).

### 3.2 Decay on return

The decay is applied once, at the return. X's stamp is cleared first, so the writes below do
not re-stamp it. Then the decay runs over every NPC of X held in memory that has a `Trust[-1]`
entry and is not held in the ship. Those are the NPCs X remembers the player by
(§1). The decay pulls an opinion toward the first-contact value; it does not erase it:

```
away  = gameNow − PlayerLeftAt          (game days)
trust = FirstContact + (trust − FirstContact) · 0.5^(away / HalfLife)     FirstContact = 0.15
```

- **The write** goes through `ApplyPlayerTrust` with the difference as the delta: the one writer
  (rule 6da1a279) marks the contact and bumps the version.
  - Its side effects are harmless over many NPCs: `PlayerTrust.Apply` adds to the existing entry,
    the clamp cannot bite on a pull toward 0.15, and the skip mask is copied only for an NPC
    not yet in it (`TaleManager.cs:1305-1311`).
  - It runs on the logical thread, in the event handler.
- **The snapshot follows.** After an NPC decays, `social.SnapshotNpc(npc)` (under `_loSocial`)
  rewrites its snapshot, so the saved second copy agrees (§1, review A1).
- **Contact restarts the clock.** `ApplyPlayerTrust` on an NPC whose city carries a stamp
  re-stamps it to `gameNow`. The player is evidently still dealing with that city.
  - It re-stamps only when a time is given (`gameNow != default`). `test.tale.know` and the
    walk-near/know path (`TestVerbsModule.cs:904, 971`) pass none today; they are changed to pass
    `TaleNarrationBindings.GameNow()` (review R2-3).
  - Three cases (review B2):
    - a request quest completes after the ship left the box;
    - a conversation is held just outside the box (dialogue reads the NPC's own city);
    - a passenger from X is dropped off after a long ride.
  - A passenger still in the ship at the return is skipped as well.
- **No entry is removed.** An NPC that once knew the player still knows the player, and S0's
  "never forgotten" stays true.
- **A fully decayed city reads Anonymous.** 0.15 lies between Recognised's bounds (≥ 0.30 liked,
  ≤ 0.05 feared), so the city reads Anonymous while every NPC there still knows the player.
- **Hysteresis applies as usual.** The version bump invalidates X's level cache, so the next
  reading measures again.
- **Pure part:** `PlayerAway.Decay(trust, awayDays, halfLife)` in a new `PlayerAway.cs`, with xUnit.

What the decay moves, in consequence:
- **Group standing** falls with its members' trust, so Connected and Entangled fade too.
- **Grudges:**
  - A hit or run-over grudge (trust near 0) cools once trust climbs above 0.05, after about 4
    game days with the recommended half-life (0.15 · (1 − f) > 0.05 needs f < 2/3). Corrected in
    S6-a (§11): the review's and this plan's earlier "11 days" was wrong.
  - The traitor (`sided_against_us`, trust < 0.30) stays hunted, because 0.15 < 0.30. See D2.

**HalfLife** (D1): recommended 7 game days, which is 3.5 real hours, the same as group
relations. With it, an NPC the player helped once (0.55) needs about 10 game days away
(5 real hours) to stop counting toward Recognised's entry (0.30), and about 13 (6.5 real hours)
to drop below the stay bound (0.26).

### 3.3 What does not decay

- **Favours** (`favour_done`, `favour_owed_player`, …) stay. A debt is remembered. They count
  only toward Entangled, together with rival groups the player has standing with, and that
  standing fades (D3).
- **History facts** (`hit_me`, `helped_me`, …) stay. They are what gossip and grudges read, and
  their effect fades through trust.
- **Hearsay** and **group relations** keep their own half-lives, which already run on game time.

### 3.4 The city while the player is away (D4)

Today the city freezes (§1). NPC_STORIES asks that "stories in the old cluster keep ticking and
may resolve without the player"; the roadmap does not. Simulating the elapsed days on return
means running the DES for the gap over up to 4095 NPCs. That is a new cost on the populate path
(0.04-0.40 s today) and a project of its own.

**Recommended for S6: stay frozen.** The time-based reads already move, and the decay is the
visible part. A catch-up becomes its own ticket if play shows the old city feels static.

### 3.5 News between cities (D5)

**Recommended: none.** A new city knows nothing of the player, as the roadmap and NPC_STORIES
say. Reputation travelling between cities would be a later stage.

### 3.6 Debug views and test verbs

**TALE pane:**
- The cluster combo also lists the cities the player has left that carry a stamp, even when
  depopulated. For those it shows "left at <game time>, away <d> d, would decay ×<f>" and the
  count of known NPCs, read from memory.
- It shows no group table or metrics for a depopulated city: `ComputeSocialMetrics` needs a
  populated one (review B6).
- For the player's city: "here", and the last decay ("away 3.2 d, ×0.73, 14 NPCs").

**Overlay:** nothing new; the trust shown per NPC is the current one.

**Verbs:**
- **`test.tale.away <days> [cluster]`** moves the stamp of the named cluster (default: the last
  one left) back by N game days. This is declared test state (rule c024cefd) and does not touch
  the global clock. Reports `test.tale.awayIs <cluster> <days>`.
- **`test.tale.cluster`** reports `test.tale.clusterIs <index> <level> <populated>`.
  - The level is measured for that cluster (`GetPlayerStanding`), not the published prop.
  - While the city is not populated it reports `<index> - false`, keeping the shape fixed.
  - Scripts match it with `codeMatches` (`ScriptRunner.cs:208-218`) and can wait for
    `true` (rule 64c0a9d0).
- **`test.tale.know <selector> <trust> [count]`** gains an optional count after today's trust
  argument (`TestVerbs.cs:218`, `TestVerbsModule.cs:959-971`).
  - With a count, it makes that many NPCs know the player: first the selected NPC's group (its
    member schedules; a group has at least 2, since it dissolves below 2), then, if the group is
    smaller than the count, the nearest NPCs of the player's city. So the result does not depend
    on group sizes, which differ between runs (rule c024cefd). It reads schedules, not only
    materialised NPCs, so a script can reach Recognised and Connected measured, not overridden.
  - The `known` selector afterwards names the nearest materialised NPC among them. Without one,
    the verb reports failure, because a script walks to it.
  - Reports one `test.tale.knows` per NPC.
- **`test.tale.trust <selector>`** reads, and writes nothing: it reports `test.tale.trustIs
  <npc>:<trust>`, or `<npc>:-` for an NPC without an entry. It is the read-only sibling of `know`
  (`TestVerbsModule.cs:957-975`) and needs the NPC materialised.
- **`test.player.teleport <selector>`** also accepts a selector. It beams the ship 40 m from the
  NPC's current world position, read from the schedule, not the entity (the NPC is not
  materialised yet). The 40 m go toward the city's centre, so the ship lands inside the city's
  box and the watch reports the return. The player then walks the rest (KAR-538).

### 3.7 Saves

- One new field, `ClusterSocialState.PlayerLeftAt`, stored as ticks (`long`, 0 = none) like
  `currentStartTicks`. It goes into the JSON already saved in `GameState.TaleSocialState`.
- The readers are null-safe (§1), so an old save lacks the field and reads as "not away". No
  `DbVersion` bump.

## 4. Work packages

| WP | content | done when |
|---|---|---|
| **S6-a** away and decay (KAR-566) | `PlayerClusterIndex` from the watch and at activation and load (replaces the two polls); `PlayerLeftAt` with keep-earliest; `PlayerAway.Decay`; the decay on return through `ApplyPlayerTrust`, skipping held NPCs, mirrored into the snapshot; contact restarts the clock; the load reset; the pane lines; `test.tale.away`, `test.tale.cluster`, `test.tale.trust`, `test.tale.know … count`, `test.player.teleport <selector>` | xUnit, listed below |
| **S6-b** two cities (KAR-567) | an xUnit acceptance test on `TaleManager` with two populated clusters; the game script `tale-two-cities`; first, a teleport step in `test-verbs-smoke` | xUnit and the game script green in CI, listed below |

**S6-a xUnit:**
- the decay curve;
- one decay per return;
- a return under `AwayMin` keeps the stamp, and a leave soon after it keeps the earliest stamp;
- a short return followed by a long stay, a leave and a return counts away from the second leave;
- a write without a time does not re-stamp, and the decay's own writes do not re-stamp;
- no entry is removed;
- the snapshot copy equals the decayed value;
- a held NPC is skipped;
- `ApplyPlayerTrust` while away re-stamps;
- the stamp survives a save/load round trip, and old JSON without the field reads as none;
- the load drops stale stamps;
- a fully decayed city reads Anonymous while its NPCs still know the player;
- no `Trust` key in any baked cluster names an NPC of another cluster.

**S6-b xUnit:** three NPCs helped in A and two members of one group known in A give
Recognised and Connected in A, and Anonymous in B. Then A is depopulated and repopulated: the
members' trust, the group's id and its standing are unchanged. Then a return after 14 days
away decays them: a helped NPC at 0.55 falls to 0.25, below Recognised's stay bound (0.26), and
the group's standing below Connected's (0.10). The level falls by the table in §1, through the
hysteresis. (Ten days leaves 0.299, which still holds Recognised and Connected, review R2-2.)

**S6-b game script** (green in CI, `SCRIPT_TIMEOUT` raised like `tale-racket`):
1. `test.tale.know <selector> 0.55 3` on one group in A gives measured Recognised and Connected
   (`test.tale.cluster`).
2. Teleport to B, which reads Anonymous.
3. Wait for `populated false` on A (fragments gone plus the 60 s grace).
4. `test.tale.away 14`.
5. Teleport back near the `known` NPC (`test.player.teleport known`; after 14 days the catch-up
   has moved it, `TaleManager.cs:2532-2569`), and wait for `populated true`.
6. `test.tale.trust known` reports the decayed value (0.25), and `test.tale.cluster` reports the
   fallen level.
7. Walk to the NPC (`test.player.walkNear known`, the KAR-538 walk) and talk to it
   (`test.tale.talkTo known`, the click; as in `tale-ask`, it is the only step that places the
   player beside the NPC). Step 6 proves the NPC still knows the player (an entry at 0.25, not
   `-`); step 7 proves it is still there to talk to.

S6-a first; S6-b proves the stage's "done when".

**The teleport exception** (review C1: acceptable). The game script moves the player between
cities with `test.player.teleport`, because the intercity trip is not under test and no
autopilot verb exists. KAR-538 protects how the player reaches an NPC, and the walk to the NPC
stays. Teleporting A→B is one watch change, so the leave rule is exercised. S6-b records this as
a convention with its reason.

## 5. Decisions (owner)

Taken on 2026-12-13:
- **D1 half-life of an opinion while away: 7 game days** (3.5 real hours), like group relations.
  The alternatives were 3 days (like hearsay) and 30 days.
- **D2 which opinions fade: good and bad**, toward neutral. Leaving is the pressure valve, and a
  hit grudge cools after about 4 game days (the question to the owner said 11; corrected, §11).
  The traitor from taking sides stays hunted.
- **D3 favours stay.** A debt is remembered.
- **D4 the old city is frozen for S6** (§3.4). A catch-up simulation becomes its own ticket if play
  shows the old city feels static.
- **D5 no news between cities in S6.** A follow-up ticket (KAR-568) is filed for reputation travelling
  slowly between cities, as a later stage.
- **D6 constants:** `HalfLife` and `AwayMin` are constants in `PlayerAway`.

## 6. Verification

- xUnit as in §4.
- Game script `tale-two-cities` in CI, and the teleport step in `test-verbs-smoke`.
- In play: help several people of one group, fly to the next city, stay a while, and come back.
  The pane shows the decay, and the city reads as the roadmap says.

## 7. Risks

- **The watch and fragments disagree.** ClusterWatch uses the cluster's box, while populate uses
  fragment residency. The decay does not depend on populate (§3.2), so their order does not
  matter. Tested by a return before the city repopulates.
- **Border flicker.** Short returns keep the earliest stamp while the player keeps crossing,
  and a stay of `AwayMin` inside clears it (§3.1). A day spent along a city's edge therefore
  decays on the first real return, counting from the first crossing, which includes the short
  spells inside.
- **Trust written while away.** Contact restarts the clock, and held passengers are skipped
  (§3.2). An NPC of X met outside X without any trust write is not tracked, and needs nothing.
- **A failed deviation load.** The snapshot is mirrored (§3.2), so a regenerated known NPC gets
  the decayed value, not the old one.
- **`StandingOverride` is global.** It is a test aid; `tale-two-cities` reads measured levels.
- **Game-script budget.** Two cities are generated and A must depopulate (fragments gone + 60 s).
  The script gets its own timeout. If CI time is too tight, the depopulate wait moves to the
  xUnit acceptance test only.
- **Other readers of a frozen city.** `PressureBook`, `SideBook`, `RacketBook` and cooldowns
  are in memory and time-stamped, and they age as they do today.

## 8. Not in S6

- No catch-up simulation of the old city (D4), unless the owner chooses it.
- No reputation travelling between cities (D5).
- No player-facing standing display (roadmap §7).
- No change to depopulate, the snapshot's contents or the bake.

## 9. Docs to update along the way

- `docs/tale/docs/ARCHITECTURE.md`: per-city standing, the away stamp, the decay.
- The roadmap's S6 section, pointing here.
- `docs/tale/docs/REFERENCE.md`: the verbs `test.tale.away`, `test.tale.cluster`,
  `test.tale.trust`, the count on `test.tale.know`, and the selector on `test.player.teleport`.
- `tests/run-game-scripts-ci.sh` and the script count in CLAUDE.md for `tale-two-cities`;
  `TaleScriptsLoadTests` loads it.
- The teleport convention in thinktank.
- Status fragments per WP.

## 10. Review record

**Round 1 (Fable, 2026-12-13): YELLOW.** Worked in:
- **A1:** known NPCs are snapshotted too. The survey is corrected, and the decay rewrites the
  snapshot (§3.2).
- **A2:** the line range of `GetPopulatedClusters` is corrected.
- **A3:** the publish waits for a populated city. `test.tale.cluster` measures and reports
  `populated` (§3.6).
- **B1:** Recognised needs 3 NPCs and Connected a group of 2 known members. `test.tale.know`
  gets a count, and S6-b asserts the group's id and standing across depopulate (§4).
- **B2:** contact while away restarts the clock, and held passengers are skipped (§3.2).
- **B3:** the watch's state at activation and load, and the load reset of the stamps (§3.1).
- **B4:** the redundant cache drop is removed.
- **B5:** short returns keep the earliest stamp.
- **B6:** the pane for a left city shows the would-be factor, not group tables.
- **B7:** the grudge cooling time is under D2.
- **C1:** the teleport exception is recorded, with the timeout and a smoke step first.
- **C2:** D6 is added.
- **C3:** the stamp is stored as ticks, with a round-trip test with the field absent; closed-game
  time is noted.
- **C4:** §9 is extended.

**Round 2 (Fable, 2026-12-13): YELLOW.** Worked in:
- **R2-1:** keep-earliest counted a long stay inside as away. A stay of `AwayMin` now clears a
  kept stamp, and a leave keeps the earlier stamp only soon after a short return (§3.1).
- **R2-2:** ten days leaves a helped NPC at 0.299, which holds the levels by hysteresis. The
  tests use 14 days (§4).
- **R2-3:** the re-stamp needs a time; the two verbs pass one; the decay clears the stamp first
  (§3.2).
- **R2-4:** the `test.tale.know` count follows the trust argument, reads schedules, and names a
  materialised NPC (§3.6).
- **R2-5:** `test.tale.clusterIs` has a fixed shape and is matched with `codeMatches`.
- **R2-6:** a load runs only at process start; the reset rules stay as insurance, guarded, and
  the decay waits for a game time.
- **R2-7:** the side effects are stated as facts.

**Round 3 (Fable, 2026-12-13): YELLOW.** All round-2 items verified as resolved. Worked in:
- **R3-1:** a read-only `test.tale.trust`, and `test.player.teleport <selector>` to reach the
  NPC after the catch-up has moved it. The script asserts by verb and then walks in (§3.6, §4).
- **R3-2:** the skip-mask wording.
- **R3-3:** keep-earliest is qualified in place.
- **R3-4:** the count tops up from the city when the group is smaller.

**Round 4 (Fable, 2026-12-13): GREEN.** Nits worked in:
- **R4-1:** `test.tale.trust` reports `-` without an entry; step 6 proves knowledge and step 7
  presence.
- **R4-2:** the teleport offset points toward the city's centre, so the ship lands inside the box.

## 11. As built

**S6-a (KAR-566, 2026-12-13):**
- **No ClusterWatch subscription.** `ClusterWatch` is itself a per-frame poll of
  `ClusterList.GetClusterAt`. `TaleModule._trackPlayerCluster` polls the same call once a real
  second, replacing the two old polls. The answer is the same, and no event ordering is needed at
  activation and load (review B3). It begins again on activation and after a load
  (`PlayerAwayTracker.Start`).
- **The verbs stay without a time.** `test.tale.know` and `test.tale.war` still write without a
  game time (§3.2 said they would pass one). With a time, a stranger's first contact would start
  from hearsay, and the trust would not be the one the script asked for. The guard
  `gameNow != default` alone keeps them from re-stamping.
- **The pane.** It shows an "Away from" node and a "last return" line, instead of listing left
  cities in the cluster combo. The combo's views need a populated city (review B6).
- **The grudge figure.** A hit grudge (trust 0) climbs above 0.05 after about 4.1 game days, not 11
  (`PlayerAwayTests`). The figure is corrected in §3.2 and §5.
- **No cross-cluster tie.** `ScenarioApplicator` maps ranks only onto the NPC list it is given, so
  the bake cannot write a tie to another city. The test pins that property.

**S6-b (KAR-567, 2026-12-18):**
- **The xUnit acceptance** (`PlayerAwayTests.TwoCities_…`) is as §4 says. It also asserts the
  hysteresis: after 10 days away (0.299) the city stays Connected, after 14 (0.25) it falls to
  Anonymous.
- **The minimap kept the start city alive** (owner decision, 2026-12-18). The game script first
  failed waiting for A to depopulate: 12 of A's fragments stayed resident for good. In mini mode the
  map module requested its 2D detail around the fullscreen map's centre, which defaults to the world
  origin, where the start city lies. The loader keeps a fragment while any viewer requests it, and a
  fragment's visibility only gains bits, so the spawn controller and TALE kept counting those
  fragments as 3D. Traffic and NPCs went on spawning there, and the start city never depopulated in
  the shipped game.
  - **Measured:** with the map's range cleared, A depopulated 62 s after the beam.
  - **The fix:** in mini mode the range is centred on the player, snapped to the fragment grid
    (`nogame/modules/map/Module._computeAABB`).
  - **Not fixed here, filed as KAR-598:** a 2D-only request still kept a fragment once loaded in 3D
    counted as 3D. The fullscreen map did this while it was open. KAR-598 fixed it: a fragment is
    populated in 3D until it has gone 25 s without a 3D request (`engine.world.FragmentPopulation`).
- **A city decays when it comes back to life.** §7 said the order of the watch and populate did not
  matter; it does.
  - A city repopulates when its fragments come within reach, about a second before the once-a-second
    tracker notices the return. In that second, its first gossip tick told the NPCs' closest ties
    the pre-decay opinion as fresh hearsay, and A read Recognised (14 NPCs who had heard) instead
    of Anonymous.
  - Now a stamped city that repopulates at least `AwayMin` after its stamp decays at the end of
    `PopulateClusterWith`, and its stamp restarts then.
  - The factors compose, so the return decays only the rest, and a repopulate soon after a leave
    decays nothing.
- **`test.tale.away` ages the city's hearsay** by the same days (`TaleManager.AgePlayerHearsay`), in
  memory and in the snapshots. Moving the stamp alone left the hearsay heard before the leave fresh,
  so the city stayed Recognised through NPCs who had only heard of the player. No real absence
  produces that state, because hearsay halves every 3 game days on the clock.
- **`test.tale.know … <count ≥ 2>`** forms a group of the selected NPC and its nearest NPC when the
  selected NPC is in no group of two (`TaleManager.DeclareGroup`, declared state, rule c024cefd).
  Whether a nearby NPC has a group differs between runs.
- **`test.tale.cluster [here|left] [populated|depopulated]`** waits for the state, polling once a
  second for up to 180 s. Its trace names the resident fragments, the level's inputs and the
  hearsay count, which is how both defects above were found.
- **`test.player.teleport city:next`** beams the ship 20 m above the nearest other city's centre.
  Every teleport now reports `test.player.teleported <cluster>` once the player is there. The beam is
  a queued action: behind a new city's NPC spawns (about 118 queued actions), it landed after the
  next verb had already read the old position.
- **Step 7 is a walk, not a talk.** After the trip the known NPC was indoors at its schedule's place
  (a social venue), where no NPC talks. `test.player.walkNear known` reaching its materialised
  entity proves it is still there, and step 6 (`test.tale.trust known` = 0.25) proves it still knows
  the player.
- **Timing:** about 107 s locally; in CI it has `SCRIPT_TIMEOUT=420` in lane B.

