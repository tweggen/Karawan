# TALE Architecture — the Shipped System

> **Status:** living reference · **Last verified:** 2026-10-18 against `8d5e98b5`

This document describes how TALE works today: what each part does, where it
lives, and how the parts connect. It describes code, not intentions. Where the
system is headed is in [CONCEPT.md](CONCEPT.md), the emergent-story concept and
the plan from here to there. The original March 2026 concept (a world state
graph, emotional arcs, motifs, graph rewriting) was never built. It is kept in
[../archive/ARCHITECTURE_CONCEPT_2026-03.md](../archive/ARCHITECTURE_CONCEPT_2026-03.md)
and [../archive/CONCEPT_2026-03.md](../archive/CONCEPT_2026-03.md). The
history of each part is in the [phase docs](phases/).

## 1. In one paragraph

Every NPC in a populated cluster is an `NpcSchedule`. It holds a role, flat
float properties, a trust map and a group id. NPCs move through a day of
**storylets**: small data-defined activities ("work a shift", "eat at a shop",
"demand protection"). Each storylet has preconditions that gate selection and
postconditions that change properties when it ends. Two engines advance the
schedules:
- **`DesSimulation`** is a discrete-event simulation that runs headless (the
  scenario bake, the TALE tests, the Testbed). It also models encounters,
  requests and claims between NPCs, interrupts, and conditional postconditions.
- **`TaleManager.AdvanceNpc`** steps one NPC to its next storylet in the live
  game. It applies only plain postconditions and group verbs.

Social structure is pre-computed at build time by baking DES scenarios
(Phase D). At runtime it keeps evolving from live encounters and periodic
community detection (Phase E). The player meets NPCs through conversations
(Phase C), which read NPC state and change trust.

## 2. Data model

### 2.1 `NpcSchedule` (`JoyceCode/engine/tale/NpcSchedule.cs`)

| Field | Meaning |
|---|---|
| `NpcId`, `ClusterIndex`, `NpcIndex`, `Seed` | Identity. `NpcId = (clusterIndex << 12) \| npcIndex` (`MakeNpcId`, `:130`): 20 bits of cluster, 12 bits of NPC (≤ 4096 per cluster). `Seed = NpcId`. |
| `Role` | One of the population roles (§6.1). |
| `CurrentStorylet`, `CurrentStart`, `CurrentEnd`, `ScheduleStep`, `CurrentLocationId` | What the NPC is doing now, and where. |
| `HomeLocationId`, `WorkplaceLocationId`, `SocialVenueIds` | Locations assigned from the cluster's `SpatialModel`. |
| `HomePosition`, `WorkplacePosition`, `CurrentWorldPosition` | World positions, used for fragment bucketing (`TaleManager.GetNpcsInFragment`). |
| `IsInTransit`, `TransitFrom/ToLocationId`, `TransitStart/End` | The walk between two storylets; `PositionAt` interpolates during it (`:140`). |
| `Properties` | `Dictionary<string,float>`, 0..1: hunger, anger, fatigue, health, wealth, happiness, reputation, morality, fear, … |
| `Trust` | `Dictionary<int,float>` keyed by the other NPC's id; the player is key `-1`. |
| `GroupId` | Faction membership, `-1` = none. |
| `ArcStack`, `LastEncounterPartnerId`, `NextForcedStorylet` | Interrupt support (§4). Not saved. |
| `HasPlayerDeviation`, `IsKnownToPlayer`, `LastConversationTime` | Player engagement: a flagged NPC is saved and skip-masked; a schedule the player has touched is never removed (§6.3). `LastConversationTime` decides nothing since S0 W3. |
| `PreferredTransportationType`, `RoutingPreferences` | Routing inputs for the in-game walker. |

There is no separate narrative-state object. All per-NPC state lives on the
schedule.

### 2.2 `ArcStack` (`ArcStack.cs`)

`enum InterruptScope { Nest, Replace, Cancel }`. The stack holds
`PausedStorylet { StoryletId, RemainingDurationMinutes, PropertiesAtPause }`.
It also holds one pending interrupt, managed with `SetInterrupt`,
`ClearInterrupt`, `Push`, `TryPop` and `HasPendingInterrupt`. The stack holds
storylets, not arcs: there are no arcs, no fork/join and no parallel scope.

## 3. Storylets

### 3.1 Definition (`StoryletDefinition.cs:61`)

Storylets are JSON arrays in `models/tale/*.json`. The parser is
`StoryletLibrary.LoadFromString` (`:247`).

| JSON key | Field | Notes |
|---|---|---|
| `id`, `name`, `weight` (default 1) | `Id`, `Name`, `Weight` | |
| `roles` | `Roles` | Roles that may select the storylet. |
| `location` | `LocationRef` | Where to go: `workplace`, `home`, `current` (default), `nearest_shop_Eat`, … |
| `location_type` | `LocationType` | `workplace`, `home`, `social_venue`, … (`ResolveLocationType`). |
| `duration_minutes` or `duration_minutes_min`/`_max` | `DurationMinutesMin/Max` | |
| `time_of_day` `{min,max}` | `TimeOfDay` | Top-level, not inside `preconditions`. |
| `preconditions` `{prop: {min,max}}` | `PropertyPreconditions` | `desperation_min` and `morality_max` become `DesperationMin`/`MoralityMax`; `in_group` / `not_in_group` test `GroupId`. `group.*` keys go to `GroupPreconditions` / `GroupType` / `GroupHasRival` (S4-a): tested by `StoryletSelector.PassesGroupPreconditions` against the `IGroupView` the rules hold (`GroupAggregateTable`, keyed by cluster and group id; the DES refreshes it each day boundary, live after re-detection and at populate). Malformed values, unknown `group.*` keys and unknown locations are load errors. |
| `postconditions` `{prop: "+0.1" \| "-0.2" \| "=0.5"}` | `Postconditions` | `"group": "form" \| "join" \| "leave"` becomes `GroupAction`; `"request": {…}` becomes `RequestPostcondition`. |
| `postconditions_if` `[{condition, then, storylet_next}]` | `PostconditionsIf` | Conditions on self, or on the encounter partner with a `target_` prefix. |
| `claim_trigger` `{request_type, role_match, interrupt_scope}` | `ClaimTrigger` | §5. |
| `wait_edge` `{signal_type, request_id, timeout_minutes, fallback_storylet}` | `WaitEdge` | |
| `interrupt_priority` (default 1) | `InterruptPriority` | §4. |
| `tags` | `Tags` | Used for conversation script resolution (§7). |
| `conversation_script` | `ConversationScript` | Explicit dialogue override. |

### 3.2 Loading

- **Game:** each file is declared once in `models/nogame.resources.json` as
  `"type": "taleStorylet"` (14 files). `TaleModule` loads them with
  `StoryletLibrary.LoadFromAssets` (`TaleModule.cs:321`), so what ships and
  what loads are one declaration.
- **Headless:** TestRunner, the Chushi scenario bake and the Testbed call
  `LoadFromDirectory("models/tale")`, which reads only the top-level `*.json`.
- **`models/tale/interactions/`** was deleted (KAR-491): it was loaded by
  neither path, and every storylet in it duplicated one in the role files.
- **Fallbacks:** `GetFallback` uses `wander` by day and `rest` by night.

### 3.3 Selection (`StoryletSelector.SelectNext`, `StoryletSelector.cs:69`)

1. Candidates are the storylets for the NPC's role that pass
   `PassesPreconditions`: time window, property ranges, desperation and
   morality limits, group membership.
2. With no candidates, the time-of-day fallback is used.
3. Otherwise a weighted random pick is made with
   `new Random(npc.Seed + npc.ScheduleStep * 7919)` (`:97`). Every NPC's
   sequence is therefore deterministic and independent of the others.

Desperation is derived, not stored (`ComputeDesperation`, `:59`):
`hunger·0.4 + (1−wealth)·0.3 + anger·0.2 + (1−health)·0.1`, clamped to 0..1.

### 3.4 Postconditions

- **`ApplyPostconditions`** runs when a storylet ends. It applies the
  `+`/`-`/`=` changes, plus a background hunger tick (`HungerPerHour = 0.04`)
  unless the storylet sets hunger itself.
- **`ApplyConditionalPostconditions`** (`:283`) evaluates `PostconditionsIf`
  against an encounter partner and may force the next storylet
  (`NextForcedStorylet`). Only `DesSimulation` calls it, at an encounter.
- **Group verbs** run through `GroupActions` (§6.4).

## 4. Interrupts

The rules live in `TaleSocialRules` (KAR-486), which `DesSimulation` calls and the live
`TaleManager` is moving to (S2b, `../plans/done/TALE-S2B-LIVE-ESCALATION.md`).

When two NPCs meet in `DesSimulation`, a storylet with `InterruptPriority ≥ 5`
can interrupt the partner's storylet if the partner's priority is lower. The
scope follows from the priority: **≥ 8 → Replace, otherwise Nest**
(`TaleSocialRules.ApplyEncounterConditionals`).
- **Nest** pushes the partner's current storylet onto its `ArcStack` and
  resumes it afterwards (`storylet_resumed`).
- **Replace** discards the partner's current storylet.
- **Cancel** has a branch in `TaleSocialRules.SelectNext`; only a claim trigger with
  `interrupt_scope: cancel` produces it.
- A **claim** starts the claiming storylet as an interrupt with its trigger's scope (KAR-477).

Live (S2b-b, KAR-487): each populated cluster has its own request pool and arrival encounter
model; `_advanceNpc` selects through `TaleSocialRules.SelectNext`, emits requests (not during the
populate warm-up) and claims on arrival in both directions. Since S2b-c (KAR-488) every encounter the social
tick lets happen (`RuntimeSocialEvolver.TickEncounters`) is queued and run a few per frame by
`TaleManager.TickLiveSocial`: claims both ways, conditional postconditions (escalation) and the
interrupts they bring. The same call purges expired requests every frame and resolves the day at
midnight.

Since S2b-d (KAR-489) interrupts reach running NPCs:
- **Tier 3:** the background tick treats a pending interrupt as an ended storylet and steps it at
  the time it was set (`ArcStack.PendingInterruptAt`), not before the last step.
- **Materialised:** `TaleManager.OnInterruptSet` → `TaleSpawnOperator` queues, on the logical
  thread, an `EntityStrategy.InterruptEventPath` event on the NPC's entity; `TaleEntityStrategy`
  ends the walk or stay and advances, which runs the interrupt. It waits while the NPC flees or
  recovers (their return path takes it), in Tier 2 (`ExitTier2Mode` takes it) and while the NPC is
  in a conversation with the player (`TaleNarrationBindings.Session`; the stay's end takes it).
  A route that comes back for a superseded travel is dropped.
- An NPC registered outside a populated cluster still selects in the shared order.

The TALE panel (ImGui, `JoyceCode/ui/Tale.cs`) shows the cluster's open requests (type,
requester, storylet, timeout, claimer) and the NPCs with a pending interrupt or a paused storylet;
the selected NPC shows its pending interrupt (scope, time) and its paused storylets (S2b-e,
KAR-490).

## 5. Interaction pool (DES; live per cluster since S2b-b)

`InteractionPool` (`InteractionPool.cs`) holds `InteractionRequest`s and
`InteractionSignal`s:
1. A storylet's `"request"` postcondition makes the NPC call `EmitRequest`
   (type, location, urgency, timeout).
2. When two NPCs meet, `DesSimulation.CheckAndClaimRequests` looks for a
   request matching one of the claimer's `claim_trigger` storylets and claims
   it (`ClaimRequest`). Where several match (a crime report: `investigate_crime`
   or `investigate_complaint`) one is picked by weight, seeded by request and
   claimer. The claim sets it as the claimer's interrupt with the trigger's
   `interrupt_scope` (nest by default), and a `request_fulfilled` signal is
   emitted (`EmitSignal`). Before KAR-477 the claim ran nothing: these
   storylets happened only because ordinary selection picked them.
   **A `claim_trigger` storylet is never chosen by ordinary selection**
   (`StoryletSelector.SelectNext` skips it). With no preconditions and the
   default weight it used to outweigh the routine: ~40 % of a city fled
   threats nobody made, and the bake drained morality to 0.12, typing 58 of 90
   baked groups criminal.
3. A `wait_edge` (a requester waiting for that signal, `HasSignal`, or a
   fallback on timeout) is parsed but **not implemented**, neither in the DES
   nor live; it is planned with S3.
4. Requests nobody claims are resolved abstractly at the day boundary by any
   matching NPC; the signal source is `-1` (`:525-542`).

## 6. Population, lifecycle and social structure

### 6.1 Population (`TalePopulationGenerator.cs`)

- **Seeding:** each cluster is populated deterministically from
  `ClusterDesc.GetKey()`. Every NPC has its own seed,
  `RandomSource(clusterSeed + "-npc-" + npcIndex)` (`:93`), so skipping a
  deviated index leaves the others unchanged.
- **Count:** 3 NPCs per street point, capped at 4095 (`NpcsPerStreetPoint`,
  `:30`).
- **Roles:** the population draws from 8 roles: worker, merchant, socialite,
  drifter, authority, nightworker, hustler, reveler (`:19`, default weights
  `:24`). `models/nogame.roles.json` defines 13 roles in total; the other five
  are the Phase 8 occupations (factory_worker, factory_worker_eve,
  factory_worker_night, office_worker, service_worker). Character model pools
  per role are covered in [phases/PHASE_8.md](phases/PHASE_8.md).
- **Locations:** home, workplace and venues are assigned from the cluster's
  `SpatialModel` (§8.3).

### 6.2 Cluster lifecycle (`TaleManager.cs`)

- **Populate:** `PopulateCluster(clusterDesc, spatialModel, gameNow)` (`:95`)
  runs on cluster completion. It is called from `TaleSpawnOperator.cs:81` and
  `TaleModule.cs:130,501`. It:
  1. generates the schedules (each starts at its home's entry position);
  2. warms them up with exactly **two** `AdvanceNpc` calls per NPC — one
     at the game clock ± a per-NPC offset of up to 45 min, one at the game
     clock — not a simulated day. The warm-up fires **no group verbs**: they
     would act on the group table before the snapshots restore `GroupId`,
     and a group formed there would stop step 4 from seeding the bake's
     groups (S0 W4);
  3. applies a baked scenario (§6.4);
  4. seeds the group table — only on a first visit: an existing table or
     existing snapshots (a return visit) win over the bake — and overlays
     the social snapshots.

  Kept NPCs (see Depopulate) are in the skip mask, so they are not
  regenerated; they are the same objects as before.
  `TaleSpawnOperator` populates every cluster that a polled fragment
  intersects (a neighbour only once it is generated), not just the heat
  map's.
- **Background tick (S0 W5, KAR-450):** schedules no entity runs (Tier 3)
  of populated clusters keep living their day.
  `TaleManager.AdvanceAbstractSchedules(now, scanBudget, advanceBudget)`
  runs every logical frame from `TaleModule._onSocialFrame`, a slice at a
  time: a cursor walks the clusters' sorted id index (`GetNpcIdsInCluster`)
  and stops after 512 scanned or 16 advanced. Each schedule steps at the
  **end of its storylets** (event time), never at or before its previous
  step (`NpcSchedule.LastAdvanceTime` + 1 min: a short storylet with
  negative jitter can end before it starts), at most 32 steps; more than a
  day behind, or at the cap, it resyncs with one step at now. A failed
  selection backs that NPC off for 10 game minutes. Because each NPC's
  randomness is per (NPC, step) (W2), the result does not depend on how often
  the tick runs. `CatchUpCluster` (unbudgeted) runs before each encounter
  tick, so encounters see current locations. Materialised NPCs are skipped:
  their entity advances them. Stats (`AbstractTickStats`) are traced once
  per game hour (TaleManager category). Measured at 4095 NPCs: mean 0.023 ms
  per slice, p99.9 0.07 ms; the few calls over 1 ms coincide with a gen-0 GC
  or first-use JIT. Live `AdvanceNpc` rules apply (no forced storylets, arc
  stack or interrupts until S2b), so properties drift under live rules.
- **Advancing:** `AdvanceNpc` is deterministic per NPC: storylet choice,
  duration, time jitter and street choice draw from sources seeded by
  (NPC id, schedule step), so the result does not depend on which other
  NPCs were advanced or in what order. It sets `CurrentWorldPosition` to the
  location's `EntryPositionFor(NpcId)`, where `PositionAt` puts the NPC.
  `TaleManager`'s collections are concurrent because spawn workers call it
  from pool threads; advancing the *same* NPC from two threads at once is
  still a caller error (S0 W2, KAR-446).
- **Depopulate (S0 W4, KAR-434):** there is no cluster-unload event, so
  `TaleClusterResidency` (`TaleManager.Residency`) counts the loaded
  fragments that touch each cluster: the spawn operator's poll reports a
  fragment active for every cluster it intersects, `PurgeFragment` reports
  it gone. Both count only fragments **populated in 3D**: requested in 3D
  within the last 25 s (`KeepFragmentMinTime`), not merely loaded in 3D once
  (`engine.world.FragmentPopulation`, KAR-598).
  A fragment that stays loaded because the map still shows it, in 2D, is
  depopulated as if it was unloaded: `SpawnController.DepopulateFragment`
  dooms the characters spawned for it and calls `PurgeFragment`; the spawn
  controller neither spawns in nor polls a fragment outside its populated
  list. `TaleModule._onSocialFrame` checks once a second and calls
  `DepopulateCluster` for a populated cluster no fragment has touched for
  `DepopulateGraceSeconds` (60 s real time, longer than the loader's
  25 s `KeepFragmentMinTime`, so the entities are gone and a cluster edge
  does not flap). A fragment becoming active cancels it. `DepopulateCluster`:
  - snapshots every NPC's social state (trust, group, five properties) into
    `ClusterSocialState`;
  - keeps every NPC `IsKnownToPlayer` (flag, `Trust[-1]` or any
    `player_fact.*`) as the same object and puts it into the skip mask —
    without that, the next populate would generate the same `NpcId` over it;
  - removes all other schedules, clears the materialised and Tier-2 flags of
    the cluster's NPCs and drops its spatial model.

  Returning repopulates on the next poll: regenerate all but the skip mask,
  warm up, bake (skipped, see above), overlay the snapshots. Test seam:
  `PopulateClusterWith(index, model, now, generate, applyScenario)`
  (`ClusterDepopulateTests`, `TaleClusterResidencyTests`).

### 6.3 Tiers and survival

| Tier | What exists |
|---|---|
| 3 | Only the `NpcSchedule` in `TaleManager`. |
| 2 | An ECS entity whose `TaleEntityStrategy` is frozen (`EnterTier2Mode`, `TaleEntityStrategy.cs:139`). |
| 1 | A fully materialised NPC near the player, spawned by `TaleSpawnOperator`. |

**Despawn follows the entity (S0 W3, KAR-447).** A TALE entity dies when
the fragment that created it (its `Owner`) unloads, or through the wiper
(entities with a behaviour outside the loaded area); TALE NPCs are never
despawned by distance — `SpawnSystem` counts entities by exact behaviour
type, the operator registers `IdleBehavior`, and TALE NPCs carry
`TaleConversationBehavior`, `TaleWalkBehavior` or none, so
`TerminateCharacters` is never called and is an empty member.
- `TaleSpawnOperator` keeps an ownership map npcId → (owner fragment,
  entity) in `engine.tale.TaleEntityOwnership`, written in the entity-setup
  action together with `InCreation--`.
- `PurgeFragment(idx)` dematerialises exactly the NPCs whose entity `idx`
  owns — wherever their schedule now points — records where each
  entity stood (`TaleManager.OnNpcDematerialized`) and dooms the entity
  (an unloaded fragment dooms it anyway; a depopulated one does not, KAR-598). Before W3 it cleared
  the flag for NPCs whose *schedule position* lay in the fragment, which
  left NPCs that never respawned or made a second entity for one NPC.
- Each poll of a fragment drops ownership entries whose entity died while
  the fragment stays loaded (the wiper), and dematerialises those NPCs.
- The spawn status reports the NPCs bucketed in the fragment that have a
  live entity as resident (`SpawnStatus.Dead`), so spawns are queued only
  for missing NPCs instead of `MinCharacters` no-op spawns every poll.
- A spawn whose fragment was purged while it was in creation drops its
  entity at setup instead of leaving an entity no fragment owns.

**The player's NPCs are kept explicitly.** `NpcSchedule.IsKnownToPlayer`
is `HasPlayerDeviation`, a `Trust[-1]` entry or any `player_fact.*`
property. Dematerialising never removes a schedule (the 30-minute
`ForgetSchedule` path is deleted). `TaleManager.MarkPlayerContact` is the
one place that sets `HasPlayerDeviation`, and it also adds the NPC to its
cluster's skip mask; `TaleModule` calls it on `tale.npc.remember` and at
the trust bump at the end of a conversation script, and a saved game's
schedules are flagged on load (`RegisterNpc`). A schedule found known to
the player but unflagged (at dematerialisation or when the save collects
deviated NPCs) is warned about and flagged, so the save cannot miss it.

Tier 2 (a frozen entity kept after despawn) is unused: its only entry was
the dead `TerminateCharacters` path. `EnterTier2Mode`/`ExitTier2Mode`,
`IsTier2` and `ConversationMemorySeconds` remain for a later stage to
remove or revive. `ExitTier2Mode` advances only if the storylet has ended
and otherwise resumes travel, so a schedule cannot advance twice (S0 W5).

### 6.4 Social structure

- **Encounters and trust:**
  - `EncounterResolver` gives the meeting probability per 15-minute quantum
    from the location type: venue 0.07, workplace 0.04, street 0.015,
    transport 0.002. A stay of a given overlap meets with
    `1 − (1 − p)^(overlap/15)` (`EncounterResolver.cs:29-33,110`).
  - `RelationshipTracker.DetermineInteractionType` asks
    `InteractionTypeRegistry.EvaluateConditions` and falls back to `greet`.
    The chosen type's `trustDelta` (from `models/nogame.interactions.json`;
    condition classes in `JoyceCode/engine/tale/conditions/`) changes trust in
    both directions.
  - `RelationshipTierRegistry` maps trust to stranger / acquaintance / friend /
    ally.
- **Bake (Phase D, `JoyceCode/engine/tale/bake/`):**
  - At build time Chushi runs 365-day DES scenarios (`ScenarioCompiler`) for
    the categories in `models/nogame.scenarios.json` (small, medium; large is
    disabled) and writes `sc-{hash}` files.
  - Every scenario ends with at least one `criminal` group (owner, KAR-549): a
    run that ends without one is repeated with the next simulation seed (up to
    `ScenarioCompiler.MaxGangAttempts`). The scenario keeps its requested `Seed`
    (its identity and file name) and records the run's `SimulationSeed`.
    Without this, the variants that ended gang-free left whole cities (the
    start city among them) without a gang or a racket.
  - At runtime `ScenarioLibrary` loads them, falling back to an in-memory
    compile. `ScenarioSelector` picks one per cluster and `ScenarioApplicator`
    maps its trust, properties and groups onto the real NPCs.
  - Detail: [phases/PHASE_D_SOCIAL.md](phases/PHASE_D_SOCIAL.md).
- **Living factions (Phase E):**
  - `CommunityDetector` finds disjoint communities: label propagation over
    mutual top-K trust edges.
  - `ClusterSocialState` holds the per-cluster `RuntimeGroup` table and the
    NPC snapshots; it survives leaving a cluster and goes into the save game.
  - `RuntimeSocialEvolver`, driven by `TaleModule._onSocialFrame`, runs an
    encounter tick every `SocialTickGameMinutes` (10) and re-detects
    communities every `RedetectGameHours` (2).
  - `GroupActions` executes the storylet group verbs form / join / leave.
  - `TaleManager.ResolveSocialVenue` sends grouped NPCs to their group's
    hangout (since S4-b the DES does too; one rule, `GroupAggregates.ModalHangout`).
  - Names come from `nogame.modules.tale.GroupNameGenerator`.
- **Groups with aims (S4):**
  - `GroupAggregates` reads each group from its members (size, means, type,
    hangout, highest tension); storylets test it with `group.*` preconditions
    (§3) through the `IGroupView` the rules hold.
  - `GroupRelations` (in `ClusterSocialState`, saved) holds tension and
    affinity per pair of groups. `TaleSocialRules.ApplyEncounterConditionals`
    grows them when members of two groups meet at either group's hangout: a
    hostile encounter (negative trust delta) adds |delta| × the type pair's
    factor (`tension` in `nogame.group-types.json`) to tension, a friendly one
    adds delta to affinity. Both halve every 3 game days, computed from the
    time since the last change. Rival: tension ≥ 0.5.
  - Both drivers keep group ids through re-detection with the same
    `RuntimeSocialEvolver.Reconcile` (GroupMatching; authored groups survive),
    so relations survive it; a dissolved group's relations are dropped.
  - Detail: [phases/PHASE_E_SOCIAL.md](phases/PHASE_E_SOCIAL.md).

## 7. The player: conversations (Phase C)

Player and NPC meet through dialogue, not through the interaction pool.
`TaleConversationBehavior` offers "E to talk" on outdoor NPCs, promotes them
to Tier 1 and starts a narration script. The script is resolved by
`TaleNarrationBindings.ResolveScript` (`:208`), first match wins:
1. `storylet.ConversationScript`;
2. `tale.{storyletId}`;
3. the first `tale.tag.{tag}`;
4. `tale.role.{role}`;
5. `tale.generic`.

Scripts live in `models/tale/conversations/` and are mounted in
`models/nogame.narration.json`.

Before the script runs, `InjectNpcProps` exposes the NPC's state as narration
props:
- its properties: `npc.hunger` … `npc.fear`, `npc.role`;
- the player relationship: `npc.met_player` (the NPC has a `Trust[-1]` entry) and
  `npc.trust_player` (`PlayerTrust.Get`: the entry, or the first-contact value 0.15);
- the faction: `npc.group_id`, `npc.has_group`, `npc.group_type`,
  `npc.group_name`, `npc.group_size`;
- remembered facts: `npc.player_fact.*`.

**Player trust** (S1-a, KAR-454). `Trust[-1]` is the NPC's trust in the player. No entry
means the NPC does not know the player; the first contact starts at
`PlayerTrust.FirstContact = 0.15`, the stranger/acquaintance boundary of
`nogame.relationship-tiers.json` (it used to start at 0.5, already "friend"). The one
writer is `TaleManager.ApplyPlayerTrust(schedule, delta)` (`PlayerStanding.cs`): it creates
the entry, adds, clamps to [0, 1], calls `MarkPlayerContact` and bumps
`PlayerTrustVersion`. Old saves
keep their values; there is no migration (owner, 2026-10-18).

**Player interactions** (S1-b, KAR-455). An interaction type in `nogame.interactions.json`
may carry a `player` block (`PlayerInteractionSpec`): what the type does to an NPC when the
player is the other side — `trustDelta`, `targetProperties`, `targetFact`, `cooldownMinutes`,
`repeatScale`, `wealthPerCash` and a `witness` block. Player-only types (`assault`,
`run_over`, `pay`, `bribe`, `drive`) have no condition class, so NPC pairs never select them;
`chat` and `help` carry player blocks next to their NPC–NPC values.
`TaleManager.ApplyPlayerInteraction(npcId, id, gameNow, cashPaid)` and
`ApplyWitnessedPlayerInteraction(witnessId, victimId, id, gameNow, distance)` go through
`PlayerInteractions`, which:
- scales repeats inside the cooldown by `repeatScale^n`, counted from the last full
  application (in memory only; `assault`/`run_over` use scale 0, so the several contact
  episodes of one punch count once);
- flattens a positive trust change by `(1 − trust)` and writes it through
  `ApplyPlayerTrust`; one `help` from first contact gives 0.49;
- adds the target properties (scaled, clamped) and wealth from cash (cash is never
  rate-limited), and sets `player_fact.<targetFact>`;
- for a witness: strength `factor × (1 − 0.5·d/radius)`, × 1.5 for the victim's
  groupmates, its own cooldown, `player_fact.<witness.fact>`.

`WitnessSelector.Select` (nearest first, ties by id, capped, line of sight only along that
prefix) and `PlayerActionClassifier.Classify(otherLayers)` (player weapon → assault, player
vehicle → run-over, anything else → none) are pure helpers for S1-d, which wires them to
the collision events.

**Group standing** (S1-e, KAR-458). What a group thinks of the player comes from its
members: each member's regard `r = (t − 0.15)/0.15` below first contact and
`(t − 0.15)/0.85` above it (harm weighs more per unit of trust), weighted by the member's
standing inside the group (`0.25 + the others' mean trust in them`, normalised to mean 1),
over the members who know the player: `Σ ŵ·r / (Σ ŵ + 1)` — the 1 is one neutral member's
worth of prior, and the group's size does not dilute it. One `help` from first contact gives
+0.2, one hit −0.5, a chat ≈ +0.01. `PlayerStandingCalculator.ForGroup` (pure) /
`TaleManager.GetGroupStanding`, computed on demand from the group table's roster, nothing
cached or saved. Dialogue reads `npc.group_standing` and `npc.group_known` (other members who
know the player); `ClearNpcProps` resets both to 0. The routine and generic scripts greet a
member who never met the player warmly at ≥ 0.05 and coldly at ≤ −0.15, naming the group.

**Hearsay** (S2, KAR-496..498; plan `../plans/done/TALE-S2-GOSSIP.md`).
- **The record.** What an NPC has *heard* of the player is kept apart from `Trust[-1]`
  (which means "met"): an immutable `NpcSchedule.Hearsay` (`PlayerHearsay`) with regard,
  weight, facts, generation and times. It is carried by the social snapshot and
  `NpcScheduleJson`, and it does not make the NPC known or deviated.
- **How it spreads.** `PlayerGossip.Exchange` runs at every encounter:
  - every telling carries half its source's regard; tellings below 0.15 stay untold;
  - a listener weighs a telling by its trust in the teller;
  - hearsay is retold only after a game day, so there is one generation per day;
  - the weight halves every 3 game days;
  - bribes never travel.
- **What reads it:**
  - the routine and generic scripts greet an NPC who never met the player from hearsay
    (weight ≥ 0.2; ≤ −0.2 "I've heard about you", ≥ 0.15 "helped out"), after the group
    greeting;
  - a first contact starts at `PlayerTrust.StartFor` = 0.15 + 0.2 × regard × weight;
  - the standing level's "recognised" counts heard NPCs (weight and |regard| ≥ 0.2);
  - `HearsayMetrics` and the TALE panel show holders per generation and the selected
    NPC's record.

**Standing level** (S1-f, KAR-460). Per cluster, the player is `anonymous`, `recognised`
(≥ 3 NPCs trust the player ≥ 0.30 or fear them ≤ 0.05 — notoriety counts), `connected`
(a group with ≥ 2 members who know the player holds |standing| ≥ 0.15, either sign) or
`entangled` (favours both ways and standing with rival groups — S3/S4, unreachable in S1).
Each level has a lower stay condition (recognised 2 NPCs at 0.26/0.08, connected 0.10), so it
does not flicker; the level is the highest entered and not left, against the level this
cluster had when last read. `TaleManager.GetPlayerStanding(clusterIndex)` (thresholds in
`StandingThresholds`) caches the reading until a player-trust write or a group-table change;
the remembered levels are transient, so after a load only the enter conditions apply.
`TaleModule` publishes the level of the cluster the player was last inside once a real second,
and a conversation publishes its NPC's cluster when it starts, as `props.player.standing`
(name) and `props.player.standing_rank` (0–3), only on a transition.

**Away from a city** (S6-a, KAR-566, and S6-b, KAR-567; plan `../plans/done/TALE-S6-CROSS-CLUSTER.md`). A new
city knows nothing of the player: trust, hearsay and favours live on its NPCs, and the bake writes
trust only between one city's NPCs. While the player is away, what a city's NPCs think of the player
fades, once, when the player comes back.
- `TaleModule._trackPlayerCluster` reads the player's city once a real second (`PlayerClusterIndex`,
  −1 between cities; standing and surfacing keep the last city). It feeds `PlayerAwayTracker`
  (`PlayerAway.cs`, pure).
- Leaving a city stamps `ClusterSocialState.PlayerLeftAt`, the game time, saved.
- A return at least `PlayerAway.AwayMin` (2 game hours) later clears the stamp and calls
  `TaleManager.DecayPlayerTrust`. A shorter return keeps the stamp:
  - a leave within `AwayMin` of it keeps the earlier stamp, so edge-crossing counts from the
    first crossing;
  - a stay of `AwayMin` inside clears it.
- The decay pulls every in-memory NPC of the city that knows the player toward `FirstContact`.
  - The formula is `0.15 + (t − 0.15) · 0.5^(days / 7)` (owner D1, D2: good and bad alike; a hit
    grudge cools after about 4 game days).
  - The write goes through `ApplyPlayerTrust`, without a time. A known NPC is never regenerated,
    so the NPCs in memory are the ones the city remembers the player by.
  - Passengers in the ship are skipped.
  - The NPC's snapshot, the saved second copy, is rewritten.
  - No entry is removed, so a fully decayed city reads `anonymous` while its NPCs still know the
    player.
- **A city decays when it comes back to life** (S6-b). A stamped city that repopulates at least
  `AwayMin` after the stamp decays at the end of `PopulateClusterWith`, before its society resumes,
  and its stamp restarts then. A city repopulates when its fragments come in reach, often before the
  player is inside its box; its first gossip tick used to tell the NPCs' ties the old opinion, fresh,
  and the hearsay kept the city Recognised after the decay. The factors compose
  (`0.5^(a/7) · 0.5^(b/7)`), so the return decays only what remains.
- Favours and facts do not fade (D3). The old city stays frozen (D4).
- `ApplyPlayerTrust` **with** a time re-stamps the NPC's city if it carries a stamp: dealing with a
  city restarts its away clock.
- A load starts the tracker again from the loaded position: a stamp on that city counts as a
  return, and stamps of cities the save does not carry are dropped.
- The TALE pane shows "Away from" (left cities, days away, the would-be factor, how many know the
  player) and the last return.
- Verbs:
  - `test.tale.away <days> [cluster]` (→ `test.tale.awayIs`) moves a stamp back, and (S6-b) ages
    the city's hearsay of the player by as many days, in memory and in its snapshots
    (`TaleManager.AgePlayerHearsay`): moved alone, the stamp left the hearsay fresh, a city no real
    absence produces;
  - `test.tale.cluster [here|left] [populated|depopulated]` (→ `test.tale.clusterIs "<index> <level>
    true"` or `"<index> - false"`): `left` names the city left last; with a state it waits, polling
    once a second for up to 180 s;
  - `test.tale.trust <selector>` (→ `test.tale.trustIs "<npc>:<trust|->"`);
  - `test.tale.know <selector> <trust> [count]` (the group, then the city's nearest; S6-b: with a
    count of 2 or more, an NPC in no group of two first forms one with its nearest NPC,
    `TaleManager.DeclareGroup`, declared state);
  - `test.player.teleport <selector>` (40 m from the NPC toward its city's centre), or `city:next`
    (20 m above the nearest other city's centre); it reports `test.player.teleported "<cluster>"`
    once the player is there - the beam is a queued action and can land seconds later.
- The game script `tale-two-cities` (S6-b) proves the stage in the headless game: Connected in A,
  Anonymous in B, A depopulates, 14 days away, back near a known NPC at 0.25, A reads Anonymous.

**Taxi fares** (S1-g, KAR-459). A finished taxi run adds `30 + metres/10` to
`GameState.Cash` (`nogame.quests.Taxi.TaxiFare`), the money `tale.pay` spends; the distance
(pickup to destination) is stored in `TaxiQuestData.FareDistance` when the quest starts. The
nearest materialised TALE NPC within 30 m of the pickup becomes the passenger
(`HasPassengerNpc`, `PassengerNpcId`) and takes `drive` (+0.08) on arrival; the passenger
still looks like the taxi cube.

**Conversations** (S1-c, KAR-456). "E to talk" opens a `ConversationSession`
(`TaleNarrationBindings.BeginSession`: npc, script). When that script ends
(`ScriptEndedEvent` with the same name; another script ending changes nothing),
`PlayerConversation.OnEnded` applies the `chat` interaction — rate-limited by its player
block — unless the script applied one itself (`tale.interact`, `tale.pay`) or the player
turned violent. A weapon or vehicle contact on the partner calls
`TaleNarrationBindings.EndByViolence` from `TaleConversationBehavior.OnCollision` (and again
from `TaleEntityStrategy`'s hit/crash handlers, a no-op the second time), which marks the
session and cancels the dialogue before the NPC flees; the assault or run-over itself comes
from the world-action report below (S1-d).
`tale.interact` and `tale.pay` hop to the logical thread and the script awaits them.

**World actions and witnesses** (S1-d, KAR-457). `CitizenCollisionRouter.Dispatch` puts
`Code = "player"` on a Hit or Crash the player caused:
`PlayerActionClassifier.Attribute(otherLayers, PlayerVehicleSpeed.Recent)` — a player weapon
is an assault; the player's ship is a run-over only at ≥ 4 m/s, judged by the higher of the
last two frames' speeds that `HoverModule` records (the contact arrives after the physics
step, when the impact may already have slowed the ship); NPC vehicles and weapons are none.
`TaleEntityStrategy`'s Hit/Crash handlers (before the recover check, so a punch during
recovery counts) call `nogame.modules.tale.PlayerActionReporter`, which runs
`TaleManager.ReportPlayerAction`: the victim takes the interaction; if that counted (the
3-minute cooldown with repeat scale 0 turns one punch's several contact episodes into one),
the materialised TALE NPCs within the witness radius, nearest first, at most 8, take their
share — each after one `RayCastSync` from eye height (1.6 m) to the event (1 m), blocked only
by environment bodies (`WitnessSelector.IsOccluder`; NPCs, the player and vehicles don't
block, terrain has no collider). Witnesses get `player_fact.saw_<…>` and become known to the
player, so they are kept and saved.

**NPCs ask the player** (S3, KAR-504…508; plan `../plans/done/TALE-S3-NPCS-ASK.md`).
The request types the player can answer are data, `models/nogame.player-requests.json`, a
declared resource read through `engine.Assets` (`PlayerRequestRegistry`): `food_delivery` (any
NPC with hunger ≥ 0.35; pick up at the nearest "Eat" diner, deliver home) and `lift_home` (a
walking NPC with fatigue ≥ 0.4; pick it up where it stands, drive it home), and, trust-gated,
`help_request` (a desperate worker or drifter who trusts the player, or whose group does, asks
for a lift to its group's hangout or a bar; refusing costs trust).
`TaleManager.FindPlayerOffer` offers one from the NPC's **need** or from its own open pool
request — a pool request lives 60 game minutes, 75 real seconds, so the need is what makes
offers reachable. An NPC's claim always wins; the player claims with
`InteractionPool.PlayerClaimerId` (−2; −1 means "abstract"/"unclaimed"). Accepting
(`AcceptPlayerOffer`) captures the positions and marks the requester, so completion works
after its cluster is gone. `CompletePlayerRequest` applies the type's success outcome (`help`,
the requester's property changes, a favour `player_fact.favour_done`) and emits
`request_fulfilled` with source −2; `FailPlayerRequest` applies `let_down`; a decline keeps
the NPC quiet for 120 game minutes. Favours owed, by distinct groups, are the standing level's
`FavourDirections`. In the game the conversation offers it (S3-b) and the request quest
`nogame.quests.Request.Quest` fulfils it (S3-c, `docs/main/docs/quest/QUEST_SYSTEM.md`).
Reachability (Ufyo): a visible NPC with a request within 100 m of 80 % of street points from
10:00 to 20:00.

**Opportunities near the player** (S5-a, KAR-554; plan `../plans/done/TALE-S5-SURFACING.md`).
An opportunity is something the player can act on now, traceable to TALE state.
`OpportunityScan.Scan` (pure) takes the NPCs that can be met around a point (visible ones) and
returns those within 100 m, nearest first, each with its source:
- a `request`: `FindPlayerOffer`'s type;
- an `approach`: the approach driver would send the NPC with the racket's offer. The rule is
  `ApproachRules.CodeOf`, through `TaleManager.ApproachCodeOf`, and `TaleModule`'s driver uses it
  too;
- a `situation`: a `PressureRecord` with either side in reach;
- a `hook`: none yet (S5-d).

No request is returned while a request quest runs.

The `PressureBook` (`TaleManager.Pressure`) records whom the society presses, which TALE otherwise
keeps nowhere: aggressor, target, both groups, storylet, time. A record is dropped a game day after
its last stamp and is not saved.
- **Where it is stamped:** `TaleSocialRules.ApplyEncounterConditionals`, when the matched branch of
  `demand_protection`, `offer_protection`, `answer_protection`, `raid_rival` or `contest_territory`
  acts on the partner (a `target_*` key or `target_group`).
- **Who stamps:** only the live rules of a populated cluster get the book. The DES, the orphan
  rules and so the bake record nothing.

In the game, `nogame.modules.tale.OpportunityProbe` runs the scan around the player, over the
materialised entities or over the NPCs their schedules put on the street
(`TaleManager.StreetNpcsBySchedule`). The TALE pane, the overlay, the hourly `talemetrics` line
and the `test.tale.opportunities` verb all read it there.

**The surfacing budget** (S5-b, KAR-555). `SurfacingBudget` (pure, `TaleManager.Surfacing`) chooses
what is shown: at most 3 surfaced within 100 m (owner D1), the rest latent. A latent NPC still asks
when talked to (D2); it just gets no marker.
- **Never a new surfacing while 3 are surfaced within 100 m.** A surfaced opportunity stays until it
  ends (it leaves the scan: done, accepted, declined) or the player is beyond 120 m. It is never
  swapped for a better one. One slot is filled per update, so markers appear one after another.
- **Nothing is surfaced while a request quest runs.** A change of the standing level chooses the
  set again (the mix is the level's; S5-c).
- **The choice:** NPCs the player knows first (`TaleManager.TraitsOf`: a `Trust[-1]` entry, a favour,
  or the group's standing at the connected threshold), then the standing level's mix
  (`SurfacingBudget.Allowed`, `MixRank`), then variety (no second request of one type while another
  type waits), then distance.
- **The mix:** below Connected a trust-gated request or a hook stays latent; from Connected on they
  are chosen first.
- `TaleModule` updates it once a real second through `OpportunityProbe.UpdateSurfacing`, with a scan
  of the materialised NPCs out to 120 m at the player's standing level. `RequestMarkerModule` marks
  only surfaced requests; the overlay prints `S:` or `L:`; the pane lists both sets.
- `TaleManager.StandingOverride` (verb `test.player.standing <level|measured>`) replaces the level
  every standing reading reports, for the dialogue props, the mix and the pane alike. It is never
  saved, and a load clears it and the surfaced set.

**The walk-up with a request** (S5-c, KAR-556). One approach driver (`TaleModule._lookForGrudges`,
once a second) sends every walk-up: a grudge, the racket's fight, the racket's offer and, last, an
NPC asking with its own request (`ApproachCode.Ask`, `ApproachChooser`: the nearest within 25 m, no
fighter preference). `TaleManager.MayAsk` / `AskRules.MayAsk` decide the ask:
- the NPC's request is surfaced (a latent one never walks up), at Recognised or higher;
- the NPC knows the player (`Trust[-1]` ≥ 0.30), or the request is trust-gated and the level is
  Connected;
- no request quest runs, no fight cooldown, and the rate book allows it.
`WalkUpRateBook` (`TaleManager.WalkUps`, in memory, cleared on load) holds owner D3: one unsolicited
walk-up per 2 game hours (the racket's offer is stamped too) and the same NPC once a game day.
`RequestOfferPurpose` (no script: the NPC's own, as for "E to talk") stamps it when the walk-up
starts. Declining is declining the request. Verbs: `test.tale.know <selector> <trust>` and
`test.player.walkNear <selector> <metres>`; game script `tale-ask.json`.

**Names, hooks and rumours** (S5-d, KAR-557).
- **Names** (owner D4). `NpcNames.Of(seedKey, modelFile)` derives a name from the NPC's seed key
  (cluster key + `-npc-` + `NpcIndex`, its own `-name` stream), never saved. The first name follows
  the model's `man_`/`woman_` prefix. The model is one pick, `NpcLooks.ModelFile`, which the
  citizen factory uses too. The game hands `TaleSpawnOperator.NameOf` to `TaleManager.NameProvider`.
  Without a cluster or role it uses the lift passenger's fallback key. Shown as `npc.name` /
  `npc.first_name` in dialogue (an NPC says its name on first contact, a conditional step before the
  `entry` chain), in the dev overlay and in the pane. There is no name tag in play.
- **Hooks** (`HookDetector`, pure; `TaleManager.Hooks`): trouble of someone the player knows
  (`KnowsForHook`: `Trust[-1]` ≥ 0.30, a favour either way, or the group at the connected standing).
  - H1: an open pool request at least half its lifetime old, of a type S3 does not offer.
  - H2: a `PressureBook` record against a known NPC, or else against a group with standing (then the
    group is the subject).
  - H3: a group with standing whose top rival is above `RivalTension`.

  The scan counts a hook as an opportunity on its subject when the subject is within reach (a
  group's hook on its nearest member). It counts one per NPC and kind.
- **Rumours** (`RumourChoice`, `TaleManager.RumourFor`): from Recognised on, a speaker tells one
  hook it knows of. Its subject is in the speaker's group, or the speaker trusts the subject ≥ 0.5
  (for a group's trouble, a member of either side). Pressure comes first, then an unclaimed ask,
  then a war, and never the speaker's own trouble. The props are `npc.rumour.kind / subject / place /
  group`, and the nodes are `rumour_pressure`, `rumour_unclaimed` and `rumour_war`. They are in
  `tale.generic`, every `tale.role.*` and `tale.tag.routine`, after the speaker's own offer and
  before everything else.
- **The place** is `PlacePhrase.Of(location, speakerPosition)`: what the location is (Type/ShopType),
  the compass direction (+Z north) and a distance band ("just round here", "a few streets",
  "across town"). It is the hook's own place, else where the subject's schedule puts it, else a
  group's hangout. The schedule's place can be far from where a walking subject stands right now.
- Verb: `test.tale.pressure <subject> [by <aggressor>] [tell <speaker>]`. It takes the selectors
  `known` and `told`, and `any:`. Game script: `tale-rumour.json`.

**Taking sides** (S5-e1a, KAR-558; plan §11). `PlayerRequests.TakeSidesOffer` runs before the other
offers: the NPC's group A has a rival B (`TaleManager.GetRival`, tension ≥ `RivalTension`), the
player is Entangled, B's standing is ≥ 0.10 with someone in it knowing the player
(`SideRules.StandsWell`), the NPC passes the ask's gate, and A has not asked today (`SideBook`, in
memory). Among the `take_sides` types it can make, `SideRules.Choose` picks one per (NPC, game day).
The kind counts as gated everywhere (`PlayerRequestDefinition.IsGated`: marker colour, walk-up,
refused favour) and is surfaced only at Entangled (`OpportunityTraits.TakeSides`). The only shipped
ask is `side_pay`: `tale.side.pay` takes the cash through `PlayerConversation.Pay` (`fund_war`) and
then `CompleteTakeSides` applies the favour and the war effects (`TaleManager.ApplyWarEffects`:
property deltas on both groups' members and the pair's tension; nothing when B is gone).

**The secret** (S5-e1b, KAR-563; plan §11.5). Paying stamps `player_fact.sided_day` on the asker
(saved). `TaleManager._sideLeak`, in `TickLiveSocial`'s encounter loop beside the gossip: when a
member of a group whose asker holds a secret (within `SideRules.LeakDays`, 7) meets a member of a
group at war with it, the deed leaks with `LeakChance` (0.5; measured by `SideLeakPerfTests`), from
its own seeded source. `TaleManager.FoundOut` gives every rival member who knows the player
`sided_against_us` (−0.25, anger +0.1, fact `sided_against_us`, a day's cooldown), clears the secret
and raises `SideFoundOut` (the game reports `tale.side.foundOut`). The fact is retold as
`takes_sides`; the scripts route it to `sided_against`; and it is a grudge
(`ConfrontationRules.HoldsGrudge`) while the NPC's trust is below 0.30 (owner: the traitor is
hunted). Verbs `test.tale.war <asker> <rival>`, `test.tale.side`, `test.tale.leak`; the pane's
"Secrets" node, the overlay's `secret`. Game script `tale-sides.json`.

**Drive and inform** (S5-e2, KAR-564). `PlayerRequests._sideOfferOf` builds a quest ask's places:
pickup `requester` or `rival_hangout`, destination `rival_hangout` or `own_hangout`, at least
`deliver_min_distance` apart. Accepting fixes the rival in `PlayerRequest.RivalGroupId`, saved as
`RequestQuestData.HasRivalGroup`/`RivalGroupId` (an older save pays the favour only). Completing applies
the war effects, the secret and `on_success.asker_interrupt` through `TaleManager.InterruptNpc` (sets
the interrupt and raises `OnInterruptSet`; only a storylet the role may run). `side_drive`
(`seen_at_delivery`): rival members who see the player at the drop-off (25 m, line of sight,
`PlayerActionReporter.SeenBy`) find out at once. Game script `tale-sides-drive.json`.

**The fight** (S5-e3, KAR-565). `side_fight`'s pickup and destination are `rival_member`:
`TaleManager.SideTargetOf` picks a member of the rival the player knows first, then the one the asker
trusts least, then the lower id. The quest saves it (`RequestQuestData.HasTarget`/`TargetNpcId`); its
leg is `FollowNpcStrategy`, a marker that follows the NPC. `PlayerInteractions.Apply` raises
`TaleManager.PlayerInteracted`; an `assault` or `lost_to_player` on the target
(`SideRules.TeachesALesson`) completes the quest. A target whose schedule is gone *lapses* the quest
(`PlayerRequests.Lapse`: no outcome). Selector `target` (the running quest's), which
`test.player.punch` takes too. Game script `tale-sides-fight.json`. A target staying inside a venue
is hidden and has no behaviour, so a punch there lands on nothing (no hit reaches
`CitizenCollisionRouter`): the player waits for it to come out. The script holds it outdoors first
(`test.tale.hold <selector>`, test state, `TaleEntityStrategy.HoldForTest`; KAR-569). An NPC with
no path to its destination stays outdoors where it stands, never in the destination's indoor stay
(`_stayOutdoorsWhereItStands`, KAR-569).

The narration functions include `npcGroupType()` and `npcGroupName()`.
Dialogue can gate on trust, remember player facts (`tale.npc.remember`) and
trigger quests. History: `../plans/done/PHASE_C-NPC-CONVERSATIONS.md`,
`../plans/done/TALE-NPC-CONVERSATION-SYSTEM-C1-C4.md`.

## 8. The NPC in the game

### 8.1 `TaleEntityStrategy` (`nogameCode/nogame/characters/citizen/TaleEntityStrategy.cs`)

An `AOneOfStrategy` with four states:
- `travel`: `GoToStrategyPart`, walking to the storylet's location;
- `activity`: `StayAtStrategyPart`, staying there, with
  `TaleConversationBehavior` attached;
- `flee` and `recover`: entered on a weapon hit or a vehicle crash; afterwards
  the NPC resumes what it was doing before.

When an activity ends, the strategy calls `TaleManager.AdvanceNpc`
(`TaleEntityStrategy.cs:271`). `AdvanceNpc` (`TaleManager.cs:745`) applies the
finished storylet's postconditions and group verb, selects the next storylet,
resolves its location, and sets the transit window from the spatial model's
travel time.

### 8.2 Routing

The strategy resolves `engine.tale.IRouteGenerator` (`IRouteGenerator.cs`;
`GetRouteAsync(from, to, startPod, preferences, transportType)`). The binding
in `models/nogame.implementations.json` points to
`nogame.characters.citizen.NavMeshRouteGenerator`, which builds a street route
through `StreetRouteBuilder.BuildAsync`. A null route means "walk straight".

### 8.3 `SpatialModel` (`JoyceCode/engine/tale/SpatialModel.cs`)

`SpatialModel.ExtractFrom(cluster, navCluster)` (`:163`) turns a cluster into
TALE `Location`s: homes, workplaces, shops, venues and street junctions.
- Buildings have one entry point on their perimeter, at pavement height.
- Street locations carry up to six `EntryCandidates`, the sidewalk corners
  around the junction. `Location.EntryPositionFor(npcId)` (`:38`) spreads NPCs
  across them, so NPCs don't stack on the junction centre.
- `IsPedestrianReachable` filters out entries that can't be reached on foot.

## 9. Persistence

| Where | What |
|---|---|
| `GameState.TaleDeviations` (`nogameCode/nogame/GameState.cs:62`) | JSON array of deviated schedules (`System.Text.Json` `JsonObject`), written and read by `TaleModule`. |
| `GameState.TaleSocialState` (`:70`) | `ClusterSocialState.ToJson()` per cluster, including player trust. `TaleModule._onBeforeSaveGame` snapshots the populated clusters first; `_onAfterLoadGame` restores with `ReplaceSocialState`. Since S6-a also `playerLeftAt` (ticks, 0 = here or never left). |

## 10. Configuration

| Mix path | File | Registry |
|---|---|---|
| `/roles` | `models/nogame.roles.json` | `RoleRegistry` |
| `/interactions` | `models/nogame.interactions.json` | `InteractionTypeRegistry` |
| `/relationships/tiers` | `models/nogame.relationship-tiers.json` | `RelationshipTierRegistry` |
| `/groups/types` | `models/nogame.group-types.json` | `GroupTypeRegistry` (rule-based: `authority_threshold`, `combined_threshold`, `trader_threshold` - the share of merchants and hustlers, which a trading partnership needs since KAR-477; any other rule type never matches and is warned about once). Mirrored in code by Chushi and TestRunner; `GroupTypeRegistryTests` checks the mirrors, and Chushi re-bakes when the file changes |
| `/scenarios` | `models/nogame.scenarios.json` | scenario bake categories |
| `/resources/list` (`taleStorylet`) | `models/nogame.resources.json` | storylet files |

`TaleModule` reads the registries with `loader.WhenLoaded(...)`
(`TaleModule.cs:400-462`).

## 11. Class map

| Class | File | Role |
|---|---|---|
| `NpcSchedule` | `JoyceCode/engine/tale/NpcSchedule.cs` | Per-NPC state. |
| `ArcStack` | `ArcStack.cs` | Paused storylets and the pending interrupt. |
| `StoryletDefinition`, `StoryletLibrary` | `StoryletDefinition.cs` | Storylet data, parsing, role index, fallbacks. |
| `StoryletSelector` | `StoryletSelector.cs` | Selection, desperation, postconditions. |
| `TaleManager` | `TaleManager.cs` | Schedules, cluster lifecycle, tiers, live advance, group table. |
| `TalePopulationGenerator` | `TalePopulationGenerator.cs` | Seeded population. |
| `DesSimulation`, `EventQueue` | `DesSimulation.cs`, `EventQueue.cs` | Headless discrete-event simulation. |
| `EncounterResolver` | `EncounterResolver.cs` | Encounter probabilities. |
| `RelationshipTracker` | `RelationshipTracker.cs` | Trust per pair, interaction type. |
| `InteractionPool` | `InteractionPool.cs` | Requests, claims, signals. |
| `DetectedGroup`, `GroupDetectionResult` | `GroupDetectionResult.cs` | `CommunityDetector`'s result. The old Bron-Kerbosch `GroupDetector` was removed (KAR-430). |
| `CommunityDetector` | `CommunityDetector.cs` | Faction detection. |
| `ClusterSocialState` | `ClusterSocialState.cs` | Group table and snapshots. |
| `RuntimeSocialEvolver` | `RuntimeSocialEvolver.cs` | Live encounters and re-detection. |
| `GroupActions` | `GroupActions.cs` | form / join / leave. |
| `RoleRegistry`, `InteractionTypeRegistry`, `RelationshipTierRegistry`, `GroupTypeRegistry` | same-named files | Data-driven definitions. |
| `SpatialModel`, `Location` | `SpatialModel.cs` | TALE view of a cluster. |
| `IRouteGenerator` | `IRouteGenerator.cs` | Routing seam. |
| `JsonlEventLogger`, `SimMetrics` | same-named files | DES event log and metrics (Testbed, tests). |
| `SocialMetricsCalculator`, `SocialMetrics`, `SocialMetricsHistory`, `TrustPair`, `SocialBakeInfo` | `SocialMetrics.cs` | Shared social metrics (§13). |
| `GroupMatching` | `GroupMatching.cs` | Which old group a new community continues, by overlap; used by re-detection and churn. |
| `Scenario*` | `bake/` | Phase D bake and apply. |
| `TaleModule`, `TaleNarrationBindings`, `GroupNameGenerator` | `nogameCode/nogame/modules/tale/` | Game wiring, persistence, narration props. |
| `TaleSpawnOperator`, `TaleEntityStrategy`, `NavMeshRouteGenerator`, `TaleConversationBehavior` | `nogameCode/nogame/characters/citizen/` | Materialisation and in-game behaviour. |
| `OpportunityScan`, `PressureBook`, `ApproachRules` | same-named files, `Racket.cs` | S5: what the player could act on near a point, whom the society presses, why an NPC walks up. |
| `SurfacingBudget` | `SurfacingBudget.cs` | S5-b: which of those opportunities are shown (at most 3 within 100 m), and in what order. |
| `WalkUpRateBook`, `AskRules` | `WalkUpAsk.cs` | S5-c: whether an NPC who knows the player walks up with its request, and how often. |
| `HookDetector`, `Hook`, `RumourChoice`, `Rumour` | `Hooks.cs` | S5-d: trouble of people the player knows (H1-H3), and which a speaker tells. |
| `PlacePhrase`; `NpcNames`, `NpcLooks` | same-named files (`NpcNames.cs` holds both) | S5-d: how a speaker names a place; an NPC's generated name and the model it wears. |
| `SideRules`, `SideBook` | `TakingSides.cs` | S5-e: whether the player may be asked to take sides, which ask an NPC makes today, which groups asked today. |
| `TaleOverlayText`, `TaleOverlayModule` | `TaleOverlayText.cs`, `nogameCode/nogame/modules/debugger/` | Per-NPC debug overlay (§13). |
| `TaleDebugSnapshot`, `TaleDebugSnapshotBuilder`, `TaleDebugState`; `joyce.ui.Tale` | `TaleDebugSnapshot*.cs`; `JoyceCode/ui/Tale.cs` | ImGui TALE panel and its snapshot (§13). |

## 12. Testing

TALE scenario tests are JSON scripts in `models/tests/tale/phase*/`. The
TestRunner runs them against a fixed DES world. Commands and tiers are in
[PROCESS_TALE.md](PROCESS_TALE.md). Every script must assert something:
`ScriptRunner` rejects one without an `expect` step (KAR-433), and
`TaleScriptsLoadTests` checks them all in CI. Phase 6 scripts assert
`tale.check` results the setup computes; generation and the save format are
xUnit tests (`TalePopulationGeneratorTests`, `NpcScheduleJsonTests`, KAR-468),
as are the conversation rules (`ConversationRulesTests`). Unit tests for the engine parts are in
`tests/JoyceCode.Tests/engine/tale/`.

## 13. Observability

**Social metrics** (S0 W6, KAR-448). `SocialMetricsCalculator.Compute`
(`JoyceCode/engine/tale/SocialMetrics.cs`) is pure and is the one place
social numbers are computed. Its inputs:
- NPC–NPC trust pairs: `TrustPair.FromSchedules` in the live game,
  `FromTracker` in DES. Player trust (`-1`) is never a pair.
- Group membership, always from `NpcSchedule.GroupId`.
- Optionally: the group table (types and the schedule/roster mismatch), the
  bake result, and a `SocialMetricsHistory`.

It reports:
- Group counts by type, group sizes and the membership share.
- `GroupTableMismatch`.
- Known pairs and trust density (the bake report's `RelationshipDensity`).
- Strong pairs (≥ 0.6, `CommunityDetector`'s threshold).
- Intra- and inter-group trust, and an inter-group matrix.
- Who met the player, and their mean `Trust[-1]`.
- The bake match ratio and coverage.
- Membership churn and group turnover per day.

Callers:
- `TaleManager.ComputeSocialMetrics(i)` (logical thread) for a populated
  cluster. `TaleManager.GetBakeInfo(i)` keeps what `ScenarioApplicator`
  did at the last populate.
- `DesSimulation.ComputeSocialMetrics()` for a DES run; the Testbed's
  `social` block is its `ToDictionary()`.
- With `debug.category.talemetrics` on, `TaleModule` logs `ToLogLine()`
  per populated cluster whenever the game date changes.

**Churn** needs to know that a renumbered group is the same group.
`SocialMetricsHistory` lives on `ClusterSocialState` and is transient:
not in the save JSON, so a loaded game starts a fresh history. At each day
roll it keeps the rosters at the start of the day and matches them to
today's with `GroupMatching.Match`, the rule re-detection uses to keep a
group's identity. It holds 120 daily samples. DES regroups every 30 days
and the live game every 2 hours, so their churn numbers do not compare.

**Per-NPC overlay** (S0 W7, KAR-449). Set the property `debug.tale.overlay`
(F12 → Config → Props) and every materialised TALE NPC carries a label,
visible within 40 m:

```
role | storylet [T2]
g{id} {group name} | trust {Trust[-1]}
```

`[T2]` marks a Tier-2 NPC; `trust -` means the NPC has no `Trust[-1]` entry.
`TaleOverlayModule` (`nogameCode/nogame/modules/debugger/`) refreshes the
labels twice a second on the logical thread from the entities that carry
`TaleNpcId`. It keeps its own npcId → label map and deletes a label once its
NPC entity is gone, because the death paths do not delete children. With the
property off, no label entity exists. The text comes from the pure
`engine.tale.TaleOverlayText.Format`, tested in `TaleOverlayTextTests`.

**ImGui TALE panel** (S0 W8, KAR-451). F12 → TALE shows one populated
cluster (the player's unless another is chosen):
- counts, the overlay switch and the W6 metrics with a churn sparkline;
- groups by size, each with name, type, hangout and its distance, and the
  mean `Trust[-1]` of the members who met the player and the group's standing (S1-e); expandable to members;
  the player's standing level in the cluster and its inputs (S1-f);
- the inter-group trust of the 12 largest groups, read from the W6 metrics;
- every NPC's `Trust[-1]`, highest first;
- the selected NPC: the inspector's entity if it carries `TaleNpcId`, or an
  NPC id typed or clicked in the pane. Shows schedule, location, group,
  flags, properties and its eight strongest trust entries.

ImGui renders on the render thread, so the pane never reads `TaleManager`.
While the editor is open (`engine.editor.isOpen`), `TaleModule._onSocialFrame`
builds a `TaleDebugSnapshot` with the pure `TaleDebugSnapshotBuilder.Build`
at most once a real second, on the logical thread, and publishes it in
`TaleDebugState.Latest`. Everything in the snapshot is a copy, so it stays
as built while the manager changes (`TaleDebugSnapshotTests`). The pane
writes back only `TaleDebugState`'s request fields. A spawn catch-up thread
changing a schedule mid-copy throws; the frame skips that snapshot and tries
again a second later.

Re-detection now runs under `TaleManager`'s social lock
(`TaleManager.RedetectGroups`): it rewrites the group table, which storylet
group verbs change from spawn catch-up threads.
